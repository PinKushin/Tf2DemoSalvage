using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.GameSystems;

namespace Tf2DemoSalvage.Audio;

/// <summary>Keeps the map's ambience playing as the listener moves through it.</summary>
/// <remarks>
/// **A per-frame system of its own, because that is what the engine makes it.**
/// <c>C_SoundscapeSystem : public CBaseGameSystemPerFrame</c> (<c>c_soundscape.cpp:78</c>) with
/// <c>Update( float frametime )</c> at <c>:530</c> and a named <c>UpdateLoopingSounds</c> at
/// <c>:497</c> — a game system, not something a window does. This lived in <c>MainForm</c> until
/// 2026-08-25, where it could not be tested without one (B188, B184).
///
/// **Nothing here needs a window and nothing here needed a new abstraction**, which is what made
/// the move worth doing rather than merely tidy: <see cref="SoundscapeMixer"/>,
/// <see cref="ActiveLoops"/> and <see cref="SoundscapeCatalog"/> were already in this project, and
/// <c>Tf2DemoSalvage.Audio</c> already referenced <c>Content</c> for
/// <see cref="BspLeafTree"/> and <see cref="BspVisibility"/>.
///
/// **The clock is passed in rather than read.** Valve's <c>Update</c> takes <c>frametime</c> for
/// the same reason a builder is told where the camera is rather than reaching for it: a system that
/// reads its own clock can only be tested in real time.
/// </remarks>
/// <param name="loops">The looping sounds in flight, shared with the rest of playback.</param>
/// <param name="sample">Opens a wave by name, or answers null when the install cannot supply it.</param>
/// <param name="audio">Where this reports what it chose and what it could not open.</param>
public sealed class SoundscapeSystem(
    ActiveLoops loops,
    Func<string, SoundSample?> sample,
    ILogger audio) : IGameSystemPerFrame
{
    /// <inheritdoc/>
    public string Name => "soundscape";

    /// <summary>Whether a wave <c>sample</c> answered null for is still on its way (<see cref="SoundCache.Loading"/>); never, by default.</summary>
    public Func<string, bool> Loading { get; init; } = static _ => false;

    /// <summary>Forgets the level's placements, its tree and everything currently sounding.</summary>
    /// <remarks>
    /// **`LevelShutdownPreEntity` rather than the post half, because these ARE the entity data.**
    /// A placement holds a leaf index into the map it was built from, so carrying one across a load
    /// chooses ambience by the previous map's geometry — which sounds like a bug in the chooser
    /// rather than like stale state. The catalog is NOT cleared here: the engine rebuilds it at the NEXT level's
    /// `LevelInitPreEntity` (`c_soundscape.cpp:99-102`), with that map's own script, and so does `LevelSystems.Load`
    /// (B465).
    /// </remarks>
    public void LevelShutdownPreEntity()
    {
        Placements = null;
        Leaves = null;
        Visibility = null;
        LineOfSight = null;
        Inside = null;

        Clear();
    }

    /// <summary>How often a soundscape is CHOSEN, in seconds.</summary>
    /// <remarks>
    /// **Chosen on a timer, advanced every frame.** The choice traces rays and is slow-moving; the
    /// fade is cheap and has to be smooth, so they run at different rates.
    ///
    /// **0.2 because that is the engine's, and it was 0.25 for no reason until it was checked**
    /// (2026-08-25). The number is the SERVER's: <c>C_SoundscapeSystem::Update</c> does not choose
    /// at all — it only fades loops and picks random sounds — because a live client is TOLD which
    /// soundscape it is in, through <c>audioparams_t</c> in its own private data. Choosing is
    /// <c>CEnvSoundscape</c>'s job, and its player update thinks at
    /// <c>SetNextThink( gpGlobals-&gt;curtime + 0.2 )</c> (<c>soundscape.cpp:534</c>, and again at
    /// <c>:549</c> for the triggerable form).
    ///
    /// So this whole class reproduces a SERVER job, which is why it exists at all: a SourceTV
    /// recording carries no player's audio params, so nothing in the demo says which soundscape
    /// anyone was in (B173).
    /// </remarks>
    private const double ChooseInterval = 0.2;

    /// <summary>The entity index soundscape voices are played under.</summary>
    /// <remarks>
    /// Negative, so it cannot collide with a real entity: the soundscape belongs to the map rather
    /// than to anything in it, and its channels are keyed by voice.
    /// </remarks>
    public const int SoundscapeEntity = -1000;

    private readonly SoundscapeMixer _mixer = new();
    private readonly HashSet<int> _voices = [];

    /// <summary>Each started loop's voice, mono weight and traits, by key, so it is re-panned every pass (B731).</summary>
    private readonly Dictionary<int, Placed> _panned = [];

    /// <summary>What a started loop was decided to be, and what the walls make of it (B1039), asked again where its wave loops.</summary>
    private readonly record struct Placed(int Voice, float Mono, ChannelTraits Traits, WallGain Walls, bool AsksAgain);

    private double _chosenAt;
    private double _advancedAt;
    private bool _reportedNoPlacements;
    private bool _reportedFirstChoice;

    /// <summary>`snd_musicvolume`, read every pass so a change reaches a playing `#` loop at `SNDLVL_NONE` (B545).</summary>
    public Func<float> MusicVolume { get; init; } = static () => 1f;

    /// <summary>An ambient loop's mono weight: soundlevel 0, so 1 (<see cref="SpeakerPan.Mono"/>).</summary>
    private const float MonoShare = 1f;

    /// <summary>Whether the device is headphones (<see cref="SpeakerPan.IsHeadphones"/>), TF2's default (B724).</summary>
    public Func<bool> Headphones { get; init; } = static () => true;

    /// <summary>The map's soundscape scripts, or null before a map is read.</summary>
    public SoundscapeCatalog? Catalog { get; set; }

    /// <summary>Where the map puts its soundscapes, or null before a map is read.</summary>
    public SoundscapePlacements? Placements { get; set; }

    /// <summary>The map's leaf tree, for the cluster the listener stands in.</summary>
    public BspLeafTree? Leaves { get; set; }

    /// <summary>The map's PVS, so a soundscape behind a wall does not reach the listener.</summary>
    public BspVisibility? Visibility { get; set; }

    /// <summary>`MASK_SOLID_BRUSHONLY | MASK_WATER`: what `CEnvSoundscape::UpdateForPlayer` traces with (`soundscape.cpp:271`).</summary>
    /// <remarks>`MASK_SOLID_BRUSHONLY` is `0x400b` and `MASK_WATER` `0x4030` (`bspflags.h`).</remarks>
    public const int LineOfSightMask = 0x400b | 0x4030;

    /// <summary>Whether nothing in <see cref="LineOfSightMask"/> stands between two points, or null before a map is read.</summary>
    /// <remarks>
    /// **Supplied by whoever holds the level**, because the engine's trace meets terrain too, and terrain is not in the
    /// leaf tree. This asked the tree alone, in four-unit samples, until 2026-09-25 — through every hillside, and past
    /// any water surface between a soundscape and the listener.
    /// </remarks>
    public Func<(float X, float Y, float Z), (float X, float Y, float Z), bool>? LineOfSight { get; set; }

    /// <summary>Forgets every voice, for a seek.</summary>
    /// <remarks>
    /// **Necessary because <c>StopAll</c> deletes the sources without telling this.** Leaving it out
    /// was a silent bug: the voice keys survived, so <see cref="Update"/> saw them as already
    /// playing and only ever called <c>SetGain</c> on sources that no longer existed. The map's room
    /// tone died at the first seek and never came back, with nothing reported anywhere.
    /// </remarks>
    public void Clear()
    {
        _voices.Clear();
        _panned.Clear();
        _mixer.Clear();
        _touches.Clear();
    }

    /// <summary>Whether the listener at a point touches a trigger's brush, or null before a map is read.</summary>
    /// <remarks>Supplied by whoever holds the level, like <see cref="LineOfSight"/>: the brush is the map's (B483).</remarks>
    public Func<SoundscapeTrigger, (float X, float Y, float Z), bool>? Inside { get; set; }

    private readonly SoundscapeTouches _touches = new();

    /// <summary>Whether a point is inside a trigger's brush: a point trace from its own head node that starts solid.</summary>
    /// <param name="leaves">The map's tree, which holds every brush model's subtree.</param>
    /// <param name="trigger">The trigger.</param>
    /// <param name="point">The listener.</param>
    /// <returns>Whether it touches.</returns>
    /// <remarks>
    /// The brush model is placed at the trigger's origin and is not rotated, so the point moves into its frame by the
    /// origin alone. Every contents bit counts: a trigger touches whatever its brushes are made of.
    ///
    /// **The engine touches with the player's HULL; this with a point**, because the viewer's listener is a camera with
    /// no body. A real player enters a trigger up to a hull's half-width (24 units) sooner (B483).
    /// </remarks>
    public static bool Touches(BspLeafTree leaves, SoundscapeTrigger trigger, (float X, float Y, float Z) point)
    {
        ArgumentNullException.ThrowIfNull(leaves);

        float x = point.X - trigger.X;
        float y = point.Y - trigger.Y;
        float z = point.Z - trigger.Z;

        return leaves.Trace(x, y, z, x, y, z, 0f, trigger.HeadNode, mask: -1).StartSolid;
    }

    /// <summary>Chooses, fades and plays the map's ambience for one frame.</summary>
    /// <param name="output">The audio device.</param>
    /// <param name="listener">Where the ears are, which is the camera.</param>
    /// <param name="right">The listener's right vector, for the pan.</param>
    /// <param name="now">Seconds on the caller's audio clock.</param>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is null.</exception>
    /// <param name="recorded">
    /// The params the server networked to the listener, when the listener IS the recording's own player — then the
    /// client applies them as <c>UpdateAudioParams</c> does (<c>c_soundscape.cpp:555-576</c>) and nothing is simulated.
    /// Null for a free camera, another player, or a SourceTV recording, which carries nobody's.
    /// </param>
    public void Update(
        IAudioSink output,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        double now,
        SceneSoundscape? recorded = null)
    {
        ArgumentNullException.ThrowIfNull(output);

        if (recorded is { } written)
        {
            // **Every update, not on the choose timer**: the client applies params as they arrive. The touch state
            // belongs to a simulated listener, so it starts afresh when the simulation resumes.
            _touches.Clear();
            SoundscapePlacement? heard = Recorded(written, Catalog);

            _mixer.MoveTo(heard, heard is { } named && Catalog is { } catalog ? catalog.At(named.Index) : null);
            Advance(output, listener, right, now);
            return;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'placements'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (Placements is not { } placements)
        {
            // **Said once, because "no placements" and "none reaches the listener" are different
            // faults and were previously the same silence.** A null choice logs nothing at all when
            // the mixer is also empty — both are null, so the change test is false — so a system
            // that never chose anything looked identical to one that was never asked.
            if (!_reportedNoPlacements)
            {
                _reportedNoPlacements = true;
                audio.LogDebug("{Message}", "no soundscape placements, so none can be chosen");
            }

            return;
        }

        if (now - _chosenAt >= ChooseInterval)
        {
            _chosenAt = now;

            Choose(placements, listener);
        }

        Advance(output, listener, right, now);
    }

    /// <summary>The soundscape the client applies from networked params, or null for <c>entIndex</c> 0.</summary>
    /// <param name="recorded">The params as the demo carries them.</param>
    /// <param name="catalog">The client's list, for the name in the log; null leaves it empty.</param>
    /// <returns>A placement standing for the entity that wrote them.</returns>
    /// <remarks>
    /// **Id is <c>entIndex - 1</c>**, the same numbering <see cref="SoundscapePlacements"/> gives the server's list, so a
    /// change of entity is a change here. A slot is a position only where <c>localBits</c> sets its bit
    /// (<c>c_soundscape.cpp:797-804</c>).
    /// </remarks>
    public static SoundscapePlacement? Recorded(SceneSoundscape recorded, SoundscapeCatalog? catalog)
    {
        if (recorded.EntityIndex <= 0)
        {
            return null;
        }

        (float X, float Y, float Z)?[] positions = new (float X, float Y, float Z)?[8];

        for (int slot = 0; slot < positions.Length && slot < recorded.Positions.Count; slot++)
        {
            positions[slot] = recorded.HasPosition(slot) ? recorded.Positions[slot] : null;
        }

        return new SoundscapePlacement(
            recorded.EntityIndex - 1,
            catalog?.At(recorded.Index)?.Name ?? string.Empty,
            recorded.Index,
            0f,
            0f,
            0f,
            -1f,
            positions);
    }

    /// <summary>What `snd_soundmixer` holds (B1019): as the recorder's client left it, or by the soundscape the listener is in.</summary>
    /// <param name="recorded">
    /// Who last set it on the recorder's client (<see cref="Core.Scene.ClientEntityList.SoundMixer"/>) while the ears are his,
    /// or null for a free camera, whose soundscape is simulated and who is in no freeze cam.
    /// </param>
    /// <returns>The mixer's name.</returns>
    /// <remarks>
    /// *Interpolated:* a recorded index the catalog has not reads as a soundscape with no key, where the engine starts
    /// nothing and leaves the last (`c_soundscape.cpp:562`); no demo here is known to carry one. A free camera that leaves every
    /// trigger keeps the last one's (<see cref="SoundscapeMixer.Started"/>), as the engine does.
    /// </remarks>
    public string MixerName(SoundMixerChoice? recorded)
    {
        if (recorded is { Setter: SoundMixerSetter.FreezeCam })
        {
            return SoundMixer.FreezeCamName;
        }

        Soundscape? started = recorded switch
        {
            { Setter: SoundMixerSetter.Soundscape } choice => Catalog?.At(choice.Soundscape),
            { } => null,
            null => _mixer.Started,
        };

        return started?.SoundMixer ?? SoundMixer.DefaultName;
    }

    /// <summary>`dsp_room` and `dsp_volume` as the soundscapes started so far left them, and how many those are (B1020).</summary>
    public (int? Room, float Volume, int Started) Dsp => (_mixer.Dsp, _mixer.Started?.DspVolume ?? 1f, _mixer.Starts);

    /// <summary>What the mixer is playing: the soundscape the listener's params name, or null for none.</summary>
    public SoundscapePlacement? Current => _mixer.Current;

    /// <summary>Fades, stops and starts the voices for one frame.</summary>
    private void Advance(
        IAudioSink output,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        double now)
    {
        IReadOnlyList<SoundscapeVoice> voices = _mixer.Advance((float)(now - _advancedAt));

        _advancedAt = now;

        // Anything that finished fading is stopped, or the sink holds it for ever at its last
        // volume — a loop only ends when its channel is told to.
        foreach (int ended in SoundscapeMixer.Ended(voices, _voices))
        {
            output.Silence(SoundscapeEntity, ended);
            loops.Forget(SoundscapeEntity, ended);
            _voices.Remove(ended);
            _panned.Remove(ended);
        }

        foreach (SoundscapeVoice voice in voices)
        {
            Start(output, voice, listener, right);
        }
    }

    /// <summary>Picks the soundscape that reaches the listener, and says when it changes.</summary>
    private void Choose(SoundscapePlacements placements, (float X, float Y, float Z) listener)
    {
        // **Touches before the contest, as the server orders them**: trigger touches run in entity physics, and
        // `CSoundscapeSystem::FrameUpdatePostEntityThink` after every entity has thought (`soundscape_system.cpp:296`),
        // starting from whatever the touches wrote (B483).
        SoundscapePlacement? current = Inside is { } inside
            ? placements.Touch(_touches, trigger => inside(trigger, listener), _mixer.Current)
            : _mixer.Current;

        SoundscapePlacement? chosen = placements.Choose(
            listener.X,
            listener.Y,
            listener.Z,
            (from, to) => LineOfSight is not { } clear || clear(from, to),
            current,

            // **The listener is the camera, which is already at eye height** — the engine tests at
            // `EarPosition()` rather than at a player's origin, and a floor-level point resolves
            // into the solid leaf beneath it and reports no cluster at all. Measured while writing
            // the test for this: a captured player origin gave cluster −1, which silently disables
            // the filter rather than failing.
            Leaves?.ClusterAt(listener.X, listener.Y, listener.Z) ?? -1,
            Visibility);

        Soundscape? definition = chosen is { } placed && Catalog is { } catalog
            ? catalog.At(placed.Index)
            : null;

        // **Logged on every change, because a soundscape that is never CHOSEN and one that is
        // chosen and never heard are the same silence.** The loop logging below answers the second;
        // nothing answered the first, so "the outdoor ambience is missing" could not be narrowed
        // without a relaunch. Changes only — this is asked four times a second.
        // **The FIRST choice is always reported, even when it is "none".** The change test below
        // cannot see it: before anything is chosen both `chosen` and `Current` are null, so
        // "nothing reaches the listener, ever" and "never asked" produce identical silence — which
        // is exactly the pair this system's own B173 note says must stay distinguishable.
        if (!_reportedFirstChoice)
        {
            _reportedFirstChoice = true;

            string leaves = Leaves is null ? "MISSING" : "read";
            string pvs = Visibility is null ? "MISSING" : "read";
            int cluster = Leaves?.ClusterAt(listener.X, listener.Y, listener.Z) ?? -1;

            audio.LogInformation(
                "{Message}",
                chosen is { } first
                    ? $"first soundscape: {first.Index.ToString(CultureInfo.InvariantCulture)} " +
                      $"'{first.Name}'"
                    : $"no soundscape reaches the listener from " +
                      $"{placements.Placements.Count.ToString(CultureInfo.InvariantCulture)} " +
                      $"placements; leaves {leaves}, pvs {pvs}, " +
                      $"cluster {cluster.ToString(CultureInfo.InvariantCulture)} at " +
                      $"({listener.X.ToString("0", CultureInfo.InvariantCulture)}," +
                      $"{listener.Y.ToString("0", CultureInfo.InvariantCulture)}," +
                      $"{listener.Z.ToString("0", CultureInfo.InvariantCulture)})");
        }

        if (chosen?.Id != _mixer.Current?.Id || chosen?.Index != _mixer.Current?.Index)
        {
            string loopNames = definition is { } script
                ? $"{script.Looping.Count.ToString(CultureInfo.InvariantCulture)} loops (" +
                    string.Join(
                        ", ",
                        script.Looping.Select(sound =>
                            sound.Position is { } slot
                                ? $"{sound.Wave}@{slot.ToString(CultureInfo.InvariantCulture)}"
                                : sound.Wave)) + ")"
                : "NO DEFINITION in the catalog";

            audio.LogInformation(
                "{Message}",
                chosen is { } next
                    ? $"soundscape {next.Index.ToString(CultureInfo.InvariantCulture)} " +
                      $"'{next.Name}' from placement " +
                      $"{next.Id.ToString(CultureInfo.InvariantCulture)}: {loopNames}"
                    : "no soundscape reaches the listener");
        }

        _mixer.MoveTo(chosen, definition);
    }

    /// <summary>Starts one voice, or re-gains it when it is already playing.</summary>
    private void Start(
        IAudioSink output,
        SoundscapeVoice voice,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right)
    {
        if (_voices.Contains(voice.Key))
        {
            // Already playing: the fade is a gain change, not a restart.
            output.SetGain(SoundscapeEntity, voice.Key, GainOf(voice, listener, MusicVolume()) * Walled(voice, listener));

            // **And re-panned, as `SND_Spatialize` re-pans every channel every frame** (B731), by the device's law now.
            // A positioned loop is SOUND_FROM_WORLD, source 0, which is asked for no model radius (`soundsource != 0`
            // gates it in FUN_180029440), so its mono weight stays the one it started with.
            if (_panned.TryGetValue(voice.Key, out Placed panned))
            {
                (float leftNow, float rightNow) = PanOf(voice, panned.Mono, panned.Traits, listener, right);

                // A loop only ends when told to; one the sink no longer has is forgotten, so the next pass starts it again.
                // Stopped by key first, so a voice the sink still sounds is never doubled by the restart.
                if (!output.SetVoicePan(panned.Voice, leftNow, rightNow))
                {
                    output.Silence(SoundscapeEntity, voice.Key);
                    _panned.Remove(voice.Key);
                    _voices.Remove(voice.Key);
                }
            }

            return;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'opened'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (sample(voice.Wave) is not { } opened)
        {
            // Still loading: not started, so the next pass asks again and the loop starts when it arrives — late, as the
            // engine's channel waits out a mixer that is not ready (engine.dll FUN_18003f2c0, finding 90).
            if (Loading(voice.Wave))
            {
                return;
            }

            // Remembered as started even when it could not be opened, so a missing file is looked
            // up once rather than every frame of a three-second fade.
            audio.LogWarning("{Message}", $"soundscape loop '{voice.Wave}' would not open");
            _voices.Add(voice.Key);
            return;
        }

        audio.LogInformation(
            "{Message}",
            $"soundscape loop '{voice.Wave}' starting at gain " +
            $"{GainOf(voice, listener, MusicVolume()).ToString("0.###", CultureInfo.InvariantCulture)}" +
            (voice.Position is null ? " (at the listener)" : " (positioned)"));

        // A positioned loop is SOUND_FROM_WORLD (c_soundscape.cpp:1177) and pans as any sound does. An ambient one
        // (EmitAmbientSound, :1161) is engine.dll FUN_180017150: a static sound from source -1 at soundlevel 0, so its
        // mono weight is 1 wherever it stands and each ear's share is 0.9 (B724).
        float mono = voice.Position is null
            ? MonoShare
            : SpeakerPan.Mono(voice.SoundLevel, voice.Wave, opened.Channels == 2, local: false);

        // Decided once at the start, as the engine sets the channel's bits once. Never local (the source is the world or
        // -1) and never a speaker's; dry, and so summed, when it is a `#` wave at the soundlevel it is started with (B724).
        ChannelTraits traits = SpeakerPan.Traits(
            SoundscapeEntity,
            viewEntity: null,
            SoundGain.IsDry(voice.Wave, voice.Position is null ? 0 : voice.SoundLevel),
            speaker: false);
        (float left, float rightGain) = PanOf(voice, mono, traits, listener, right);

        // **At the loop's own pitch** — `EmitAmbientSound( pSoundName, 0, pitch )` and `ep.m_nPitch = pitch`
        // (`c_soundscape.cpp:1161,1171`). Every loop played at rate 1 until B462; `Halloween.Outside` is at 50.
        // Gained by key, not handle: the key is a channel on the reserved soundscape entity that the mixer never hands
        // out twice while it sounds, so a key names exactly one voice.
        // Mixed by its wave at the soundlevel it is started with, from the world or no entity: no class (B1019).
        bool walled = SoundObscurance.Applies(voice.SoundLevel, mono, local: false);
        WallGain walls = loops.Walls.First(walled, partway: false, BehindOf(voice, listener));
        int started = output.PlayAt(
            opened,
            left,
            rightGain,
            GainOf(voice, listener, MusicVolume()) * (walled ? walls.Gain : 1f),
            SoundScript.Rate(voice.Pitch),
            SoundscapeEntity,
            voice.Key,

            // **An ambient loop stands at the middle of the map** (`EmitAmbientSound`, I:0x1800171b0), which nothing but its share of the
            // room asks: nearly always as far as can be (B1020).
            new SoundPlace(voice.Position ?? default((float X, float Y, float Z)), listener, FromLocalPlayer: false)
            {
                Mix = new MixSource(voice.Wave, ClassName: null, voice.Position is null ? 0 : voice.SoundLevel),
            });

        // A refused start is remembered as started, as an unopenable file is above, so it is tried once and not
        // every frame of a fade; the reason is the sample's shape, said here because the sink has no log.
        if (started == 0)
        {
            audio.LogWarning(
                "{Message}",
                $"soundscape loop '{voice.Wave}' started no voice: {opened.SampleCount} samples, {opened.SampleRate} Hz, {opened.Channels} channels");
        }
        else
        {
            _panned[voice.Key] = new Placed(started, mono, traits, walls, SoundObscurance.AsksAgain(voice.Wave, opened.Loops));
        }

        _voices.Add(voice.Key);
    }

    /// <summary>What the walls make of a playing loop this pass (B1039).</summary>
    private float Walled(SoundscapeVoice voice, (float X, float Y, float Z) listener)
    {
        if (!_panned.TryGetValue(voice.Key, out Placed held) ||
            !SoundObscurance.Applies(voice.SoundLevel, held.Mono, local: false))
        {
            return 1f;
        }

        WallGain now = loops.Walls.Step(held.Walls, held.AsksAgain, BehindOf(voice, listener));
        _panned[voice.Key] = held with { Walls = now };
        return now.Gain;
    }

    /// <summary>A loop as the walls are asked of it; the world, whose it is, has no model radius.</summary>
    private static WallQuestion BehindOf(SoundscapeVoice voice, (float X, float Y, float Z) listener) =>
        new(voice.Position ?? listener, listener, voice.SoundLevel, Radius: 0f);

    /// <summary>A loop's pan by the device's law: a positioned one from where it stands, an ambient one at the listener.</summary>
    private (float Left, float Right) PanOf(
        SoundscapeVoice voice,
        float mono,
        ChannelTraits traits,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right)
    {
        // `SND_Spatialize` as every channel takes it, with no model radius (a world or ambient source is asked for none).
        (_, float left, float rightEar) = SpeakerPan.Spatialize(
            voice.Position ?? listener, listener, right, mono, traits, radius: 0f, Headphones());

        return (left, rightEar);
    }

    /// <summary>A voice's gain, which is its fade times its distance falloff.</summary>
    /// <param name="voice">The voice.</param>
    /// <param name="listener">Where the ears are.</param>
    /// <param name="musicVolume">`snd_musicvolume`, for a music loop (<see cref="SoundGain.Music"/>, B545).</param>
    /// <returns>The gain to play it at.</returns>
    /// <remarks>
    /// **A positioned loop attenuates and an unpositioned one does not.** A soundscape sound with no
    /// position plays at the listener — it is room tone rather than a thing in the room — so
    /// distance would be zero and the falloff meaningless. One placed at a target is a source in the
    /// world and falls off from it.
    ///
    /// **At the soundlevel the loop was started with** (`ep.m_SoundLevel = soundlevel`, <c>c_soundscape.cpp:1170</c>),
    /// which is 75 when the script names none. A missing <c>attenuation</c> used to read as level 0 — no falloff at
    /// all — and the <c>soundlevel</c> key was not read, so the 79 shipped positioned loops that name a soundlevel and
    /// no attenuation played at full volume at any distance (B462).
    /// </remarks>
    public static float GainOf(SoundscapeVoice voice, (float X, float Y, float Z) listener, float musicVolume)
    {
        // The engine's channel gain applies to a soundscape loop as to any channel (B545). An unpositioned loop goes
        // through `EmitAmbientSound` (`c_soundscape.cpp:1161`), which engine.dll's FUN_180017150 starts at soundlevel 0
        // on CHAN_STATIC whatever the script says; only a positioned one carries the script's soundlevel (`:1173`).
        int startedAt = voice.Position is null ? 0 : voice.SoundLevel;
        float music = SoundGain.Music(SoundGain.IsMusic(voice.Wave, startedAt), musicVolume);

        if (voice.Position is not { } at)
        {
            return SpeakerVolume.Master(voice.Volume) * music;
        }

        float dx = at.X - listener.X;
        float dy = at.Y - listener.Y;
        float dz = at.Z - listener.Z;

        float distance = MathF.Sqrt((dx * dx) + (dy * dy) + (dz * dz));

        return SpeakerVolume.Master(voice.Volume) * SoundGain.AtDistance(voice.SoundLevel, distance) * music;
    }
}
