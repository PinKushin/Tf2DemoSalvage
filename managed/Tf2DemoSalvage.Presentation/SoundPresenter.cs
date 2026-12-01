using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.GameSystems;

namespace Tf2DemoSalvage.Presentation;

/// <summary>What each phase of a sound update cost, in stopwatch ticks.</summary>
/// <param name="Advance">Advancing the schedule, and a seek's silence.</param>
/// <param name="Reclaim">Releasing voices that had finished.</param>
/// <param name="Loops">Re-attenuating every tracked loop to the listener.</param>
/// <param name="Soundscape">Choosing and fading the map's ambience.</param>
/// <param name="Starting">Playing everything that begins this tick.</param>
/// <param name="Voice">Demo voice: deciding what starts, and decoding what does (<c>VoicePresenter</c>).</param>
/// <remarks>
/// **Returned rather than logged here, because the format is the view's business and the timing is
/// not.** The presenter can see the phase boundaries and the view owns what a slow line looks like;
/// putting both in one place is what made the frame ledger's `sound` bucket a single number for as
/// long as it was (B191).
/// </remarks>
public readonly record struct SoundPhases(
    long Advance,
    long Reclaim,
    long Loops,
    long Soundscape,
    long Starting,
    long Voice = 0);

/// <summary>Decides what should be audible at a tick, and tells a sink to make it so.</summary>
/// <remarks>
/// **A presenter, because that is what this project decided a non-window job is** (D54, D62). It
/// lived in <c>MainForm.PlaySounds</c> until 2026-08-25, where nothing about it could be asserted
/// without an STA, a device and the desktop lock (B188, B184).
///
/// **The engine's split is the same.** <c>CSoundEmitterSystem : CBaseGameSystem</c>
/// (<c>SoundEmitterSystem.cpp:134</c>) decides what to emit and calls through <c>enginesound</c>;
/// the mixer is on the far side of an interface. Ours calls through <see cref="IAudioSink"/> for
/// exactly that reason — a test needs no sound card.
///
/// **Told where the ears are rather than asking.** The listener is the camera, which is view state,
/// so it arrives as an argument. Same lesson as <c>SetupRenderInfo_t</c>, which carries the render
/// origin rather than letting the builder reach for it (<c>clientleafsystem.h:75</c>).
/// </remarks>
/// <param name="soundscape">The map's ambience, updated as part of each pass.</param>
/// <param name="loops">The looping sounds in flight, shared with the soundscape.</param>
/// <param name="sample">Opens a sound by name, or answers null.</param>
/// <param name="audio">Where this reports loops starting and crossing into silence.</param>
public sealed partial class SoundPresenter(
    SoundscapeSystem soundscape,
    ActiveLoops loops,
    Func<string, SoundSample?> sample,
    ILogger audio) : IGameSystem
{
    /// <summary>Whether a sound <c>sample</c> answered null for is still on its way (<c>SoundCache.Loading</c>); never, by default.</summary>
    public Func<string, bool> Loading { get; init; } = static _ => false;

    /// <summary>What a stop asks for: a sample already held, loading nothing (<c>SoundCache.HeldSample</c>); nothing is held by default.</summary>
    /// <remarks>Never the opening delegate: a stop loads nothing, as `S_AlterChannel` finds the sfx and reads no data.</remarks>
    public Func<string, SoundSample?> Held { get; init; } = static _ => null;

    /// <summary>Sounds started while their sample was loading, started again each pass until it arrives (finding 90).</summary>
    /// <remarks>
    /// **Late, not lost, because the engine's channel is.** `S_StartSound` made the channel; each mix pass leaves a channel
    /// whose mixer is not ready out of that pass's list without freeing it or skipping its samples (engine.dll
    /// FUN_18003f2c0, mixer slot +0x60), so it plays from its first sample, with the parameters it started with, from the
    /// pass its data arrives. A reload stops every channel, so it empties this too.
    /// </remarks>
    private readonly List<SceneSound> _late = [];

    /// <summary>Where the last <see cref="Start"/> ended, set at the branch that decided it.</summary>
    private StartOutcome _outcome;

    /// <summary>True while the late sounds are being started again, so their first wait is logged once.</summary>
    private bool _retrying;

    private enum StartOutcome
    {
        Started,
        Stop,
        NotOpened,
        Waiting,
        Silenced,
        Refused,
    }

    /// <summary>`snd_musicvolume`, asked every pass: the engine recomputes each channel's gain every mix (FUN_1800292f0, B545).</summary>
    public Func<float> MusicVolume { get; init; } = static () => 1f;

    /// <summary>Whether the device is headphones (<see cref="SpeakerPan.IsHeadphones"/>), asked every pass (B724).</summary>
    public Func<bool> Headphones { get; init; } = static () => true;

    /// <summary>Where an entity's sounds are now, or null to leave them where they were (B724).</summary>
    /// <remarks>
    /// `SND_Spatialize` asks the client for each channel's origin every frame (`C_BaseEntity::GetSoundSpatialization`,
    /// `c_baseentity.cpp:1864`: the abs origin, a brush model's centre added; nothing while dormant), for every channel
    /// started with `bUpdatePositions` from a nonzero source, as every network sound is (`CL_DispatchSound`,
    /// engine.dll FUN_18008caf0).
    /// </remarks>
    public Func<int, double, (float X, float Y, float Z, float Radius)?> EntityOrigin { get; set; } = static (_, _) => null;

    /// <summary>The view entity, whose own sounds play ahead of the listener and in both ears (<see cref="SpeakerPan.Spatialize"/>).</summary>
    /// <remarks>A demo views from its recorder: `svc_ServerInfo`'s player slot + 1.</remarks>
    public int? ViewEntity
    {
        get => loops.ViewEntity;
        set => loops.ViewEntity = value;
    }

    /// <summary>The local player, `svc_ServerInfo`'s player slot + 1, whatever the eyes (B730).</summary>
    /// <remarks>
    /// The sound services' +0x48 (engine.dll FUN_180018f30) is `source == player slot + 1`, which SourceTV has too; it is
    /// not the view entity, which follows the eyes.
    /// </remarks>
    public int? LocalPlayer { get; set; }

    /// <summary>`voice_steal`, read at each start as `SND_PickDynamicChannel` reads it (B730).</summary>
    public Func<int>? VoiceSteal { get; init; }

    /// <summary>`snd_delay_sound_shift`, read at each server-timed start as `S_ComputeDelayForSoundtime` reads it (B732).</summary>
    public Func<float>? DelaySoundShift { get; set; }

    /// <summary>The demo's tick interval, which times a `SND_DELAY` start on the server's clock (B732), asked of its owner.</summary>
    public Func<float> SecondsPerTick { get; set; } = static () => PlaybackClock.DefaultIntervalPerTick;

    /// <summary>The tick the last <see cref="Update"/> was at, which a skip's frames follow the listener at.</summary>
    private int _originTick;

    /// <summary><see cref="EntityOrigin"/> at <see cref="_originTick"/>, made once so a pass allocates no delegate.</summary>
    private Func<int, (float X, float Y, float Z, float Radius)?>? _originNow;

    /// <summary>How many sounds actually reached the output.</summary>
    private int _submitted;

    /// <summary>How many one-shots were dropped for coming out silent.</summary>
    private int _silenced;

    /// <summary>How many reports have been written, to bound them.</summary>
    private int _audioReports;

    /// <summary>Says what the sound path is actually DOING, at widening intervals.</summary>
    /// <remarks>
    /// **The one number that distinguishes "no sound" from "a healthy sound system".** Reported at
    /// 1, 10, 100, 1000 … so a run that submits nothing says so immediately and a run that works
    /// says it once and then goes quiet. Both counts, because "submitted 0, silenced 4,000" and
    /// "submitted 0, silenced 0" are completely different faults — a wrong gain curve against
    /// nothing being scheduled at all — and the log could previously tell them apart not at all.
    /// </remarks>
    private void ReportAudioOutput()
    {
        int total = _submitted + _silenced;

        // 1, 10, 100, 1000, ... — dense where a fault shows and silent once it is working.
        if (total <= 0 || total % (int)Math.Pow(10, Math.Min(4, _audioReports)) != 0)
        {
            return;
        }

        _audioReports++;

        audio.LogDebug(
            "{Message}",
            $"sound output: {_submitted} submitted, {_silenced} dropped for zero gain");
    }

    /// <inheritdoc/>
    public string Name => "soundemitter";

    // **`LevelShutdownPreEntity() => Schedule = null` was here, and it silenced the viewer
    // entirely** — removed 2026-08-29 (B228).
    //
    // `MainForm.Apply` opens the demo and THEN reads the map: `DemoSystems.Open` set the schedule,
    // `LoadMap` called `ClearMap` called `LevelSystems.Shutdown()`, and this nulled it again before
    // a single frame was drawn. `Update` then returned at its first guard for the rest of the
    // session. Measured on cp_process_f12: 23,772 sounds on the timeline, 542 precached, 110 frames
    // drawn, and not one sound submitted.
    //
    // **The lifetime is Valve's answer rather than a preference.** `CSoundEmitterSystem` does not
    // implement `LevelShutdownPreEntity` at all; its `LevelShutdownPostEntity`
    // (`SoundEmitterSystem.cpp:333`) clears `soundemitterbase->ClearSoundOverrides()`, which is
    // map-scoped SCRIPT data. `C_SoundscapeSystem::LevelShutdownPreEntity` (`c_soundscape.cpp:120`)
    // is literally `{}`, and its voices are stopped post-entity by `OnStopAllSounds()`. Neither
    // clears anything resembling a play queue — a live client has none, because it receives sounds
    // as events.
    //
    // **A schedule is a cursor into one DEMO's sound list**, so its owner is the demo.
    // `DemoSystems.Open` already holds both ends: it builds one for a timeline that decoded and
    // nulls it for one that did not. The old note here was right that carrying a schedule across a
    // load would index the previous demo's sounds — and that is exactly what `Open` prevents, on
    // the path that actually knows a demo changed.
    //
    // **The per-frame split it also documented is unchanged and still Valve's**: deciding what to
    // emit is `CBaseGameSystem` (`SoundEmitterSystem.cpp:134`), driven from events, while
    // `C_SoundscapeSystem` next door IS per-frame because a soundscape fades and re-chooses on a
    // timer.

    /// <summary>Below this a loop is treated as silent, for the crossing log only.</summary>
    /// <remarks>
    /// Valve's own <c>MIN_AUDIBLE_VOLUME</c> is <c>1.01e-3</c> (<c>sound.cpp:314</c>), the threshold
    /// the engine uses when computing how far an <c>ambient_generic</c> carries. Reused so "audible"
    /// means the same thing in the log as it does to the engine.
    /// </remarks>
    private const float InaudibleGain = 1.01e-3f;

    /// <summary>Whether each tracked loop was audible last pass, so only crossings are logged.</summary>
    /// <remarks>
    /// Rebuilt each pass from the loops the pass gained (<see cref="_audibleNext"/>, swapped at its end), so a channel no
    /// longer followed — stopped, replaced on its channel, forgotten — drops out on its own, whichever path let it go.
    /// </remarks>
    private Dictionary<(int Entity, int Channel), bool> _audible = [];

    /// <summary>This pass's <see cref="_audible"/>, being filled.</summary>
    private Dictionary<(int Entity, int Channel), bool> _audibleNext = [];

    /// <summary>How many channels the crossing log holds a state for, so a test can see it does not grow.</summary>
    internal int CrossingStates => _audible.Count;

    /// <summary>Which sounds are due as playback moves, or null before a demo is opened.</summary>
    public SoundSchedule? Schedule
    {
        get => _schedule;
        set
        {
            // A new demo plays from its start. The deck is NOT cleared: its flags live in soundemittersystem.dll for the
            // life of the process, across demos and maps alike (B504).
            _schedule = value;
            _playedTo = null;
            _skipReads.Clear();
            _walk = null;
        }
    }

    private SoundSchedule? _schedule;

    /// <summary>The last tick a pass reached, or null before the first pass of a schedule.</summary>
    private int? _playedTo;

    /// <summary>A skip's frames read since the last pass, each with whether a reload came before it (B550).</summary>
    private readonly List<(int Through, bool Reload)> _skipReads = [];

    /// <summary>What the frames of the skip under way have dispatched: through which tick (null: none yet, from the start), and whether one reloaded.</summary>
    private (int? DispatchedTo, bool Reloaded)? _walk;

    /// <summary>Whether the last <see cref="Update"/> landed a reload: every channel was stopped, here or by the skip's frames (B550).</summary>
    public bool Reloaded { get; private set; }

    /// <summary>A frame of a skip has read its batch, through a tick; its sounds start at the next pass (B550).</summary>
    /// <param name="through">The batch's last tick.</param>
    /// <param name="reload">Whether the walk reloaded the demo before this batch.</param>
    public void SkipFrameRead(int through, bool reload) => _skipReads.Add((through, reload));

    /// <summary>
    /// A frame drawn during a skip: the batches it read dispatch their static sounds and stops, after a reload's stop of everything, and then
    /// the playing sounds follow the listener (B550).
    /// </summary>
    /// <param name="output">Where sound goes.</param>
    /// <param name="listener">Where the ears are.</param>
    /// <param name="right">The listener's right vector, for the pan.</param>
    /// <remarks>
    /// **In the frame that read them, so the mixer runs between batches**: `CL_DispatchSound` (engine.dll FUN_18008caf0) runs as each packet
    /// is read, and a skip's batches are a frame each (<see cref="DemoSkip"/>). A one-shot that ends between two frames frees its static
    /// channel for the next; dispatched all at the landing, f12's 7,782 static one-shots would fill the 64 channels with the oldest and
    /// leave no channel for the map's hums (`static-sounds` probe).
    /// </remarks>
    public void PlaySkipFrames(IAudioSink output, (float X, float Y, float Z) listener, (float X, float Y, float Z) right)
    {
        ArgumentNullException.ThrowIfNull(output);

        StopLevelPatches(output, listener, right);
        DispatchSkipReads(output, listener, right);
        FollowListener(output, listener, right);
    }

    /// <summary>A skip was abandoned (a rewind, a new demo): what its frames read and did is no landing's.</summary>
    public void DropSkip()
    {
        _skipReads.Clear();
        _walk = null;
    }

    /// <summary>Starts what the batches read since the last pass dispatch, each after its reload's stop of everything.</summary>
    /// <remarks>
    /// *Interpolated:* a frame that reads several batches (`DemoSkip.BatchesThisFrame`) dispatches them back to back here, as the engine's
    /// read loop does within one frame; the mixer runs only between frames, so this matches it at one batch a frame and is no worse above.
    /// </remarks>
    private void DispatchSkipReads(IAudioSink output, (float X, float Y, float Z) listener, (float X, float Y, float Z) right)
    {
        if (Schedule is { } schedule)
        {
            foreach ((int through, bool reload) in _skipReads)
            {
                if (reload)
                {
                    StopForReload(output);
                    _walk = (null, true);
                }

                (int? dispatchedTo, bool reloaded) = _walk ?? (_playedTo, false);

                // The batch's own tick, so its channels start, and the frame follows, where its entities are then (B724).
                _originTick = through;

                foreach (SceneSound sound in SkipDispatched(schedule, dispatchedTo, through))
                {
                    if (InRange(sound, listener))
                    {
                        Start(output, sound, listener, right);
                    }
                }

                _walk = (through, reloaded);
            }
        }

        _skipReads.Clear();
    }

    /// <summary>`S_StopAllSounds( true )`, as `StartPlayback` begins (B550): every channel and those followed, the soundscape, the late.</summary>
    private void StopForReload(IAudioSink output)
    {
        output.SilenceAll();
        loops.Clear();
        _audible.Clear();

        // **The soundscape has to be forgotten too, and leaving it out was a silent bug.**
        // Silencing everything deletes the soundscape's sources as well, but its voice keys
        // survived — so it saw them as already playing and only ever changed the gain of sources
        // that no longer existed. The map's room tone died at the first seek and never came
        // back, with nothing reported anywhere.
        soundscape.Clear();
        _late.Clear();

        ForgetPatches();
    }

    /// <summary>
    /// Every patch ended — by a reload's `S_StopAllSounds` (B550), or a level change's `CSoundControllerImp::SystemReset`
    /// (`soundenvelope.cpp:862-878`) and its release of the client entity list (`cdll_client_int.cpp:1734-1735`), whose
    /// ragdolls' destructors free their slots (`C_TFRagdoll::~C_TFRagdoll` → `PhysCleanupFrictionSounds` →
    /// `ShutdownFriction`, `c_tf_player.cpp:590-593`, `physics.cpp:711-717, 1024-1031`; that `Release` reaches the
    /// destructor is inferred, B782 review round 3): the deck forgets them, so nothing
    /// names one again, and the scrape slots go with their patches, so no change names a patch nothing holds. The wave
    /// flags stay (B504).
    /// </summary>
    /// <param name="ended">Where to add each forgotten patch's entity, channel and wave when the caller has not already
    /// silenced everything; null after `SilenceAll`.</param>
    private void ForgetPatches(List<(int Entity, int Channel, string Wave)>? ended = null)
    {
        _deck.ForgetPlaying(ended);
        _frictionSounds.Clear();
    }

    /// <summary>The patches a level change ended, stopped at the next pass — the first that reaches the sink.</summary>
    private readonly List<(int Entity, int Channel, string Wave)> _levelStops = [];

    /// <summary>
    /// Stops what a level change ended: `ShutdownFriction` → `SoundDestroy` (`physics.cpp:711-717`) and `SystemReset` →
    /// `Shutdown` (`soundenvelope.cpp:862-878`) STOP each patch, they do not only forget it.
    /// </summary>
    /// <remarks>
    /// **Each through the stop every named stop takes** (<see cref="Start"/>, B416): by its wave, so only the patch's own
    /// voice goes — not another sound on the key, a voice line the voice presenter started there included — on any channel,
    /// <c>CHAN_AUTO</c> too (the by-name stop has no auto-channel guard); the loop tracking is told; and a patch still
    /// waiting for its wave is dropped from the late starts (finding 90), so it never starts when its data arrives. First
    /// in the pass, before anything it starts: the stop belongs to the level change, which came before them. So its tick, which
    /// only a "stopped while loading" log line reads, is whatever tick the last pass left set — after a skip frame, its last batch's; after a landing, the landing's — on
    /// every path: <see cref="Update"/> and <see cref="PlaySkipFrames"/> set theirs only after the stops, and
    /// <see cref="FollowListener"/> sets none.
    /// </remarks>
    private void StopLevelPatches(IAudioSink output, (float X, float Y, float Z) listener, (float X, float Y, float Z) right)
    {
        foreach ((int entity, int channel, string wave) in _levelStops)
        {
            Start(
                output,
                new SceneSound(_originTick, wave, ExplosionSounds.NotPrecached, entity, channel, 0f, 0, 0, 0f, 0f, 0f, 0f) { IsStop = true },
                listener,
                right);
        }

        _levelStops.Clear();
    }

    /// <summary>The last <see cref="FrameSkip"/> the sound took.</summary>
    private (int Generation, int Skips) _moveTaken;

    /// <summary>Marks the frame's moves seen without acting on them — a frame the sound sat out (D221).</summary>
    /// <param name="move">The frame's skip decision, or null.</param>
    public void Pass(FrameSkip? move)
    {
        if (move is { } seen)
        {
            _moveTaken = (seen.Generation, seen.Skips);
        }
    }

    /// <summary>The soundscripts the game loaded, or null until an install is opened.</summary>
    /// <remarks>
    /// **The emitter's own table** — `soundemitterbase` in the engine. `svc_Sounds` arrive already resolved to a
    /// wave, but a sound the CLIENT emits by script name, an explosion's, is resolved against this (B415).
    ///
    /// **Set when an install opens (`LevelSystems.Publish`) and again for each map (`LevelSystems.Load`)** — twice for the
    /// first level — and a level change ends every patch and scrape loop (<see cref="ForgetPatches"/>) and STOPS them at
    /// the next pass, which is the first to reach the sink. In this viewer both setters run while a demo opens
    /// (`ViewerPresenter`'s map read and demo load), and that demo's new <see cref="Schedule"/> makes its first pass a
    /// reload that silences everything; the stops here do not rely on it, as the engine stops the patches at the level
    /// change itself. Its wave flags stay. *Not read from source:* whether the engine's flags survive a level
    /// change — `CSoundEmitterSystem::LevelShutdownPostEntity` calls `ClearSoundOverrides`, which ships closed in
    /// soundemittersystem.dll and was not disassembled; keeping them is this port's reading, not an observation.
    /// </remarks>
    public SoundScriptCatalog? Scripts
    {
        get;
        set
        {
            field = value;
            ForgetPatches(_levelStops);
        }
    }

    /// <summary>Sounds the client emitted since the last pass, started by the next.</summary>
    private readonly List<SceneSound> _emitted = [];

    /// <summary>Every script's wave flags, as the sounds played so far left them (B503), and what each draw was dealt (B782).</summary>
    private readonly ScriptWaveDeck _deck = new();

    /// <summary>How many patches the deck holds for a later stop or change (B782 review).</summary>
    internal int PatchesHeld => _deck.PatchesHeld;

    /// <summary>Plays a sound the client decides as playback reaches it, such as its own bullet's impact (B415).</summary>
    /// <param name="sound">The sound, started at the next <see cref="Update"/> if its camera gate allows.</param>
    /// <remarks>A seek before that pass drops it, as it silences everything in flight.</remarks>
    public void Emit(SceneSound sound) => _emitted.Add(sound);

    /// <summary>The frames of a skip go on with what is playing: every channel follows the ears and its entity, and nothing starts (B708, B724).</summary>
    /// <param name="output">Where sound goes.</param>
    /// <param name="listener">Where the ears are.</param>
    /// <param name="right">The listener's right vector, for the pan.</param>
    /// <remarks>
    /// `_Host_RunFrame_Sound` (engine.dll FUN_18002fbe0) has no skip test, so the mixer runs through a skip. What this leaves out is every start:
    /// a skip's sounds deal at its landing, unplayed (B504). The frame's <see cref="FrameSkip"/> is not taken here: the landing's update takes it.
    /// </remarks>
    public void FollowListener(IAudioSink output, (float X, float Y, float Z) listener, (float X, float Y, float Z) right)
    {
        ArgumentNullException.ThrowIfNull(output);

        StopLevelPatches(output, listener, right);
        output.Reclaim();
        Attenuate(output, listener, right);
    }

    /// <summary>Hands over what the client made during a skip, for the next <see cref="Update"/> at its tick to deal (B504).</summary>
    /// <param name="skip">The skip's frames.</param>
    public void Skipped(SoundSkip skip) => _skip = skip;

    /// <summary>The waves the last skip dealt, in order, hashed — logged so two builds' skips can be compared exactly.</summary>
    private ulong _skipDealt;

    /// <summary>The frames of the skip the next update lands on, or null.</summary>
    private SoundSkip? _skip;

    /// <summary>Whether a sound's own camera gate lets it start — <see cref="SceneSound.AudibleWithin"/>, strictly within.</summary>
    /// <param name="sound">The sound.</param>
    /// <param name="listener">The camera.</param>
    /// <returns>True for a sound with no gate, or one nearer than its gate.</returns>
    public static bool InRange(SceneSound sound, (float X, float Y, float Z) listener)
    {
        if (sound.AudibleWithin <= 0f)
        {
            return true;
        }

        float x = listener.X - sound.OriginX;
        float y = listener.Y - sound.OriginY;
        float z = listener.Z - sound.OriginZ;

        return (x * x) + (y * y) + (z * z) < sound.AudibleWithin * sound.AudibleWithin;
    }

    /// <summary>The soundscape params the recording networked, when the ears are the recorder's own; else null.</summary>
    /// <param name="timeline">The demo.</param>
    /// <param name="tick">The tick being played.</param>
    /// <param name="firstPersonEntity">Whose eyes the camera is in, or null for a free camera.</param>
    /// <returns>The recorder's <c>m_audio</c> at the tick, or null to simulate.</returns>
    /// <remarks>
    /// **The recorder's client heard exactly its own <c>m_audio</c>** — <c>C_SoundscapeSystem::UpdateAudioParams</c>
    /// (<c>c_soundscape.cpp:555-576</c>) — so in its eyes there is nothing to simulate. A free camera, another player
    /// and a SourceTV recording (whose <see cref="DemoTimeline.Soundscapes"/> is empty) fall to the simulation (B483).
    /// </remarks>
    public static SceneSoundscape? RecordedSoundscape(DemoTimeline timeline, int tick, int? firstPersonEntity)
    {
        ArgumentNullException.ThrowIfNull(timeline);

        return firstPersonEntity is { } entity && entity == timeline.RecorderEntityIndex
            ? timeline.SoundscapeAt(tick)
            : null;
    }

    /// <summary>Brings the audible world up to date for one tick.</summary>
    /// <param name="output">Where sound goes.</param>
    /// <param name="tick">The tick being played.</param>
    /// <param name="listener">Where the ears are, which is the camera.</param>
    /// <param name="right">The listener's right vector, for the pan.</param>
    /// <param name="now">Seconds on the caller's audio clock, for the soundscape fade.</param>
    /// <param name="recorded">The recorder's networked soundscape when the ears are its own — <see cref="RecordedSoundscape"/>.</param>
    /// <param name="move">The frame's skip decision, or null to let the schedule decide.</param>
    /// <returns>What each phase cost, for the caller's own ledger.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="output"/> is null.</exception>
    public SoundPhases Update(
        IAudioSink output,
        int tick,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        double now,
        SceneSoundscape? recorded = null,
        FrameSkip? move = null)
    {
        ArgumentNullException.ThrowIfNull(output);

        long began = Stopwatch.GetTimestamp();
        StopLevelPatches(output, listener, right);
        _originTick = tick;
        loops.Headphones = Headphones();

        if (Schedule is not { } schedule)
        {
            Pass(move);

            return default;
        }

        // The frame's one skip decision when it is about this tick (D221); the schedule's own rule otherwise, and then
        // the cursor is brought up to date so a skip it did not act on is not taken later, in the middle of play.
        bool? skipped = null;

        if (move is { } moved && moved.Tick == tick)
        {
            skipped = moved.Take(ref _moveTaken);
        }
        else
        {
            Pass(move);
        }

        IReadOnlyList<SceneSound> starting = schedule.Advance(tick, skipped);

        // **A seek whose pre-roll dealt the deck lands here** (B876): its frame's deals are made silently, once, and no skip
        // batch deals on top of the playthrough's deck.
        bool landsARebuild = DealRebuiltLanding(schedule, tick);

        if (landsARebuild && !schedule.Repositioned)
        {
            starting = [];
        }

        // **The engine cannot seek; it skips, and only a skip back reloads** (B550). `CDemoPlayer::SkipToTick` (engine.dll
        // FUN_180074e10) reloads the demo through `StartPlayback` (FUN_180074ed0) when the target is behind, and only sets
        // the skip tick when it is ahead. Opening a demo is a `StartPlayback` too. A reload read before a later one (B708)
        // reads from the start as well. A skip whose frames already ran (`PlaySkipFrames`) has dispatched, and stopped, up to
        // where they read: the landing goes on from there.
        // Batches read in the frame that lands, or with no ears to hear them, start here, before the landing goes on from them.
        if (schedule.Repositioned)
        {
            DispatchSkipReads(output, listener, right);

            // Each batch started, and the frame followed, at its own tick; the landing goes on at its own (B793).
            _originTick = tick;
        }

        _skipReads.Clear();

        (int? DispatchedTo, bool Reloaded)? walked = schedule.Repositioned ? _walk : null;
        int? from = walked is { } walk ? walk.DispatchedTo : _playedTo;

        // A skip handed over is this landing's only when it reached here from where playback was, as `DealSkip` takes it.
        bool reloads = schedule.Repositioned &&
            (from is not { } was
                ? walked is null
                : tick < was || (walked is null && _skip is { Reloaded.Count: > 0 } skip && skip.To <= tick && skip.To > was));

        if (schedule.Repositioned && !landsARebuild)
        {
            Skip(schedule, _playedTo, tick);
        }
        else if (landsARebuild)
        {
            // A forward skip's frames handed over: the pre-roll's deck stands for them.
            _skip = null;
        }

        _playedTo = tick;

        // Frames that stopped everything stopped it whatever this pass is; a voice must not go on following what they ended.
        Reloaded = reloads || _walk is { Reloaded: true };
        _walk = null;

        // **A reload silences what is in flight; a skip ahead does not.** `StartPlayback` opens with
        // `SCR_BeginLoadingPlaque` (FUN_1800e9ba0), which calls `S_StopAllSounds( true )` (FUN_18002ffb0, "Stopped sound
        // %s"); nothing on the way ahead stops anything, so what was playing keeps playing.
        if (reloads)
        {
            StopForReload(output);
        }

        long advanced = Stopwatch.GetTimestamp();

        output.Reclaim();

        long reclaimed = Stopwatch.GetTimestamp();

        // **Every pass, before the early exit below, because this is the whole of B169.** A loop is
        // started once and runs for the match, so its attenuation has to follow the listener or it
        // keeps whatever the camera implied at the instant it began — which made the map's ambience
        // inaudible. Ordering matters: this must not sit after the `starting.Count == 0` return, or
        // loops would only be re-attenuated on the passes something else happened to start, which is
        // most obviously wrong exactly when the map is quiet.
        Attenuate(output, listener, right);

        long looped = Stopwatch.GetTimestamp();

        soundscape.Update(output, listener, right, now, recorded);

        long soundscaped = Stopwatch.GetTimestamp();

        // The late ones first: they were started on an earlier pass than anything below.
        if (_late.Count > 0)
        {
            SceneSound[] waiting = [.. _late];
            _late.Clear();

            _retrying = true;

            foreach (SceneSound sound in waiting)
            {
                Start(output, sound, listener, right);

                // The outcome Start reached, carried from where it decided (B243), not re-derived here.
                string? said = _outcome switch
                {
                    StartOutcome.Started => "late start",
                    StartOutcome.NotOpened => "late sound did not arrive; not started",
                    StartOutcome.Silenced => "late sound silent at its distance; not started",
                    StartOutcome.Refused => $"late sound refused by the sink ({output.Refusal}); not started",
                    _ => null,
                };

                if (said is not null)
                {
                    audio.LogInformation(
                        "{Message}",
                        $"{said} '{sound.Name}' (tick {sound.Tick.ToString(CultureInfo.InvariantCulture)}) at tick {tick.ToString(CultureInfo.InvariantCulture)}");
                }
            }

            _retrying = false;
        }

        // **What a skip still starts: the static sounds and the stops, nothing else** (B550). `CL_DispatchSound` (engine.dll
        // FUN_18008caf0) drops a sound while the demo player says it is skipping unless it is `CHAN_STATIC` or carries
        // `SND_STOP`. So cp_process's six `)ambient/machine_hum.wav`, static and started at tick 4, are running after any
        // skip past it, a static one-shot in the skipped ticks plays at the landing, a stop in them ends what it names —
        // and a dynamic sound in them, a loop included, never plays.
        bool skipping = schedule.Repositioned;

        if (skipping)
        {
            starting = SkipDispatched(schedule, reloads ? null : from, tick);
        }

        // **Scheduled and emitted sounds are dealt in ONE order, the frame's**, because a script's waves are one deck whoever
        // emits them (B503) — and before the camera gate, since `GetParametersForSoundEx` deals in `EmitSoundByHandle`
        // before the engine decides anything about audibility. The scheduled go first on a tie.
        List<SceneSound> emitted = schedule.Jumped ? [] : _emitted;

        foreach ((SceneSound next, bool scheduled) in InFrameOrder(starting, emitted))
        {
            if (scheduled)
            {
                // A skip dispatches only `svc_Sounds`, which name their wave (`SkipDispatched`): nothing to deal.
                if ((skipping ? next : Dealt(next)) is not { } sound)
                {
                    NotInCatalog(next);
                }
                else if (InRange(sound, listener))
                {
                    Start(output, sound, listener, right);
                }

                continue;
            }

            if (Dealt(next) is not { } live)
            {
                NotInCatalog(next);
                continue;
            }

            if (InRange(live, listener))
            {
                Start(output, live, listener, right);
            }
            else if (audio.IsEnabled(LogLevel.Debug))
            {
                // Beyond its own camera gate — `ImpactCallback`'s 1024 — so it never starts at all.
                audio.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"sound out of range tick {live.Tick} {live.Name} at ({live.OriginX:0} {live.OriginY:0} {live.OriginZ:0}), " +
                        $"listener ({listener.X:0} {listener.Y:0} {listener.Z:0})"));
            }
        }

        _emitted.Clear();

        return new SoundPhases(
            advanced - began,
            reclaimed - advanced,
            looped - reclaimed,
            soundscaped - looped,
            Stopwatch.GetTimestamp() - soundscaped);
    }

    /// <summary>One frame's sounds in the order the client makes them: phase first, then tick, then place (B505).</summary>
    /// <param name="scheduled">The schedule's sounds this frame crossed, in tick order.</param>
    /// <param name="emitted">The sounds the client emitted this frame, in tick order.</param>
    /// <returns>Each sound, and whether it came from the schedule; a scheduled one first on a tie.</returns>
    /// <remarks>
    /// **A frame that crosses several ticks parses every one of them before it renders once.** `_Host_RunFrame` (engine.dll
    /// FUN_1801a4570) calls `_Host_RunFrame_Client` (FUN_1801a5860) → `CL_ReadPackets` once per tick it crossed, and each
    /// parse fires its game events then and queues its temp entities; `_Host_RunFrame_Render` (FUN_1801a5d30) runs once
    /// after the loop, and in it `OnRenderStart` simulates and then `FireEvents` (FUN_1800905d0) fires the whole queue. So
    /// a later tick's HUD sound precedes an earlier tick's blast, and the phase outranks the tick. With one tick per frame
    /// this is the tick order it replaced.
    /// </remarks>
    private static IEnumerable<(SceneSound Sound, bool Scheduled)> InFrameOrder(IReadOnlyList<SceneSound> scheduled, List<SceneSound> emitted)
    {
        List<(SceneSound Sound, bool Scheduled)> frame = new(scheduled.Count + emitted.Count);

        foreach (SceneSound sound in scheduled)
        {
            frame.Add((sound, true));
        }

        foreach (SceneSound sound in emitted)
        {
            frame.Add((sound, false));
        }

        // `OrderBy` is stable, so a tie keeps the schedule first. *Interpolated, and untested:* a true tie is two sounds of
        // one phase on one tick — a server sound and a HUD sound, both during the parse — whose real order is the packet's,
        // which neither list carries.
        return frame.OrderBy(static entry => (entry.Sound.Order.Phase, entry.Sound.Tick, entry.Sound.Order.TempEntity, entry.Sound.Order.Within));
    }

    /// <summary>What `demo_gototick` does to the deck: deals the scheduled sounds its skip still fires (B504).</summary>
    /// <param name="schedule">The demo's sounds.</param>
    /// <param name="from">Where playback was, or null when it was nowhere (the demo just opened).</param>
    /// <param name="to">The tick sought to.</param>
    /// <remarks>
    /// **The engine cannot seek; it skips.** `CDemoPlayer::SkipToTick` (engine.dll FUN_180073b10) reads ahead from where
    /// it is, and a target behind it first RELOADS the demo and reads ahead from its start. While it skips,
    /// `svc_TempEntities` queueing (FUN_1801f9bc0) drops every UNRELIABLE message before queueing it — the demo player's
    /// skip test, vtable +0x48, the slot `CDemoPlayer::ReadPacket` asks of itself — so an explosion or an impact in the
    /// skipped ticks never fires and never deals. A reliable one (a zero count) is queued, and `CL_FireEvents`
    /// (FUN_1800905d0) fires it with no skipping test; `EmitSoundByHandle` → `GetParametersForSoundEx`
    /// (`SoundEmitterSystem.cpp:465`) has none either. Nothing resets the flags: they live in soundemittersystem.dll,
    /// which a demo reload does not touch, so a skip back deals the start's reliable sounds AGAIN on top of whatever
    /// playing dealt. A read deals nothing a later pick could see, so it is not replayed. **And the client renders while it
    /// skips** — a frame per batch of packets — so the HUD and animation-event sounds the view made in each frame
    /// (<see cref="Skipped"/>) deal with that frame's temp entities, in the frame's order (<see cref="InFrameOrder"/>).
    /// </remarks>
    private void Skip(SoundSchedule schedule, int? from, int to)
    {
        SoundSkip? skip = _skip;

        _skip = null;
        _skipDealt = SequenceHash.Empty;

        // What it read before a reload dealt first, as those frames ran first; and each reload then reads from the start (B708).
        foreach (SoundSkip reloaded in skip?.Reloaded ?? [])
        {
            DealSkip(schedule, from, reloaded.To, reloaded, closes: false);
            from = null;
        }

        DealSkip(schedule, from, to, skip, closes: true);
    }

    /// <summary>Deals one read of the demo: its temp entities' sounds and its frames, each frame after the sounds before it.</summary>
    /// <param name="schedule">The demo's sounds.</param>
    /// <param name="from">Where the read began, or null from the start.</param>
    /// <param name="to">The last tick it read.</param>
    /// <param name="skip">The client's frames during it, or null.</param>
    /// <param name="closes">Whether this read lands: the landing frame then closes the list.</param>
    private void DealSkip(SoundSchedule schedule, int? from, int to, SoundSkip? skip, bool closes)
    {
        long began = Stopwatch.GetTimestamp();
        int after = from is { } at && at <= to ? at : int.MinValue;
        int dealt = 0;

        // The client's frames during the skip, handed over by the view as it built the moment — which this update may reach a
        // tick or two later; one beyond it, or behind where playback was, is not this skip's. Without them, one frame.
        // The landing frame — the batch that reaches the target — closes the list; its own sounds come through `Emit`.
        List<SkipFrame> frames = skip is not null && skip.To <= to && skip.To > after ? [.. skip.Frames] : [];

        if (closes && (frames.Count == 0 || frames[^1].Through < to))
        {
            frames.Add(new SkipFrame(to, []));
        }

        List<SceneSound> fired = [];
        int frame = 0;

        foreach (SceneSound sound in schedule.Through(to))
        {
            if (sound.Tick <= after || !sound.DealtBySkip || sound.WaveDraw is not { Emitted: true } || !Deals(sound))
            {
                continue;
            }

            // Every frame this sound's batch comes after renders first.
            while (frame < frames.Count - 1 && sound.Tick > frames[frame].Through)
            {
                dealt += DealFrame(fired, frames[frame++]);
            }

            fired.Add(sound);
        }

        while (frame < frames.Count)
        {
            dealt += DealFrame(fired, frames[frame++]);
        }

        audio.LogInformation(
            "{Message}",
            string.Create(
                CultureInfo.InvariantCulture,
                $"wave deck: a skip to tick {to} from {(after == int.MinValue ? "the start" : after.ToString(CultureInfo.InvariantCulture))} " +
                $"over {frames.Count} frames dealt {dealt} script sounds (sequence {_skipDealt:x16}) in {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0.0} ms"));
    }

    /// <summary>Deals one skip frame: its temp entities' sounds and the sounds the client made in it, in the frame's order.</summary>
    /// <param name="fired">The temp entities' sounds the frame fires; emptied.</param>
    /// <param name="frame">The frame.</param>
    /// <returns>How many were dealt.</returns>
    private int DealFrame(List<SceneSound> fired, SkipFrame frame)
    {
        int dealt = 0;

        foreach ((SceneSound sound, _) in InFrameOrder(fired, [.. frame.Live]))
        {
            if (sound.WaveDraw is { Emitted: true } && Deals(sound) && Dealt(sound) is { } played)
            {
                _skipDealt = SequenceHash.Add(_skipDealt, played.Name);
                dealt++;
            }
        }

        fired.Clear();

        return dealt;
    }

    /// <summary>The sounds a skip's ticks still dispatch, in order: the server's `CHAN_STATIC` sounds and `SND_STOP`s (B550).</summary>
    /// <param name="schedule">The demo's sounds.</param>
    /// <param name="after">The last tick already played, or null when the skip read from the start.</param>
    /// <param name="to">The tick skipped to.</param>
    /// <remarks>
    /// `CL_DispatchSound` (engine.dll FUN_18008caf0): `if ( !staticsound &amp;&amp; demoplayer->IsSkipping() &amp;&amp;
    /// !( flags &amp; SND_STOP ) ) return;`, where `staticsound` is `channel == CHAN_STATIC`. That is the dispatch of `svc_Sounds`; a
    /// sound the client emits by script name (one with a <see cref="SceneSound.WaveDraw"/>, a temp entity's) does not pass through
    /// it, and is left to the deck's own skip rule (<see cref="Skip"/>).
    /// </remarks>
    private static List<SceneSound> SkipDispatched(SoundSchedule schedule, int? after, int to)
    {
        List<SceneSound> dispatched = [];

        foreach (SceneSound sound in schedule.Through(to))
        {
            if ((after is not { } played || sound.Tick > played) && sound.WaveDraw is null &&
                (sound.Channel == SoundScript.StaticChannel || sound.IsStop))
            {
                dispatched.Add(sound);
            }
        }

        return dispatched;
    }

    /// <summary>Whether a sound picks a wave when it plays — a start — rather than naming one its start picked.</summary>
    private static bool Deals(SceneSound sound) => !sound.IsStop && !sound.ChangesVolume && !sound.ChangesPitch;

    /// <summary>Logs a sound <see cref="Dealt"/> dropped: its script is not in the level's catalog, so `EmitSoundByHandle` emits nothing (B789).</summary>
    private void NotInCatalog(SceneSound sound)
    {
        if (audio.IsEnabled(LogLevel.Debug))
        {
            string kind = Deals(sound) ? "a start" : "a change";

            audio.LogDebug(
                "{Message}",
                $"'{sound.WaveDraw?.Script}' is not in the catalog: dropped, {(sound.IsStop ? "a stop" : kind)} (tick {sound.Tick.ToString(CultureInfo.InvariantCulture)})");
        }
    }

    /// <summary>
    /// A script sound with what the deck deals it now — or null, nothing to play, when the catalog lacks its script (B789);
    /// a stop or change named as its start was dealt; anything else as it is.
    /// </summary>
    private SceneSound? Dealt(SceneSound sound)
    {
        if (!Deals(sound))
        {
            // A change or stop of a patch whose script the catalog lacks: its start played nothing (B789), so a change must
            // not fall through to a start of its own, and a stop, which would name the producer's wave, must not stop
            // another voice playing it. The engine's patch keeps the script name (`soundenvelope.cpp:374-383`), and its
            // `Shutdown` stops by that name (`:480-487`), which `StopSound` cannot resolve and so stops nothing
            // (`SoundEmitterSystem.cpp:894-907`, `:882-888`).
            if (Scripts is { } catalog && sound.WaveDraw is { } draw && !ScriptWaveDeck.Declares(draw, catalog.Entries, out _))
            {
                return null;
            }

            return _deck.Named(sound);
        }

        return Scripts is { } scripts ? _deck.Deal(sound, scripts.Entries) : sound;
    }

    /// <summary>
    /// `SND_Spatialize` over every followed channel (B724): each moved to where its entity now is, then re-gained and
    /// re-panned from where the listener stands and faces.
    /// </summary>
    private void Attenuate(IAudioSink output, (float X, float Y, float Z) listener, (float X, float Y, float Z) right)
    {
        float musicVolume = MusicVolume();

        loops.Follow(_originNow ??= entity => EntityOrigin(entity, _originTick));

        // Where each channel now is, which the next start's channel steal measures (B730).
        foreach ((int voice, (float X, float Y, float Z) origin) in loops.Origins())
        {
            output.MoveVoice(voice, origin);
        }

        foreach ((int entity, int channel, int voice, float gain) in
            loops.GainsAt(listener.X, listener.Y, listener.Z, musicVolume))
        {
            // A voice the sink no longer has — replaced on its channel, or ended — is no longer followed, so a later
            // change to it falls through to a start as `S_AlterChannel` matching nothing does.
            // Keyed by voice where there is one, so two CHAN_AUTO voices on one entity cross on their own.
            (int, int) key = voice != 0 ? (voice, int.MinValue) : (entity, channel);

            if (voice != 0 && !output.SetVoiceGain(voice, gain))
            {
                loops.ForgetVoice(voice);
                continue;
            }

            if (voice == 0)
            {
                output.SetGain(entity, channel, gain);
            }

            // **Logged only when a channel crosses between silent and audible**, which is the question
            // a listener actually has: "I walked up to the machine and heard nothing". Per-pass
            // logging would be sixty lines a second per channel and unreadable; the crossing is a
            // handful of lines for a whole match and says whether the gain ever came up at all.
            if (!audio.IsEnabled(LogLevel.Debug))
            {
                continue;
            }

            bool audible = gain > InaudibleGain;
            _audibleNext[key] = audible;

            if (_audible.TryGetValue(key, out bool was) && was == audible)
            {
                continue;
            }

            audio.LogDebug(
                "{Message}",
                $"channel entity {entity.ToString(CultureInfo.InvariantCulture)} chan " +
                $"{channel.ToString(CultureInfo.InvariantCulture)} is now " +
                $"{(audible ? "audible" : "silent")} at gain " +
                $"{gain.ToString("0.####", CultureInfo.InvariantCulture)}");
        }

        (_audible, _audibleNext) = (_audibleNext, _audible);
        _audibleNext.Clear();

        // **And re-panned, as `SND_Spatialize` re-pans every channel every frame** (B724): after the gains, which forget
        // a voice that has gone.
        foreach ((int voice, float left, float rightEar) in loops.PansAt(listener, right))
        {
            _ = output.SetVoicePan(voice, left, rightEar);
        }
    }

    /// <summary>Applies a change to the channel `S_AlterChannel` matched; false when its voice has gone.</summary>
    private bool AlterLoop(IAudioSink output, SceneSound sound, (float X, float Y, float Z) listener, int voice)
    {
        float rate = SoundScript.Rate(sound.Pitch);

        bool alive = true;

        // Without a handle the key is what answers: false from the sink means nothing plays there any more.
        if (voice == 0)
        {
            if (sound.ChangesVolume && loops.GainAt(sound.EntityIndex, sound.Channel, listener, MusicVolume()) is { } keyed)
            {
                alive = output.SetGain(sound.EntityIndex, sound.Channel, keyed);
            }

            if (alive && sound.ChangesPitch)
            {
                alive = output.SetPitch(sound.EntityIndex, sound.Channel, rate);
            }

            return alive;
        }

        if (sound.ChangesVolume && loops.GainOfVoice(voice, listener, MusicVolume()) is { } altered)
        {
            alive = output.SetVoiceGain(voice, altered);
        }

        if (alive && sound.ChangesPitch)
        {
            alive = output.SetVoicePitch(voice, rate);
        }

        return alive;
    }

    /// <summary>
    /// The sound as `CL_DispatchSound` hands it on (B732): a `SND_DELAY` delay above -0.1f mapped onto the sink's mixer
    /// clock (engine.dll FUN_18008caf0, 0x18008cd57-0x18008cd9c), as a plain delay from then on; any other as sent.
    /// </summary>
    /// <remarks>
    /// The server time is `(delay + tick time) − (ticks this frame − 1) × interval`, the tick time the tick count × the
    /// interval (written at 0x180141771). **Ticks this frame is 1 here:** `_Host_RunFrame` (FUN_1801a5eb0) sets
    /// `DAT_180472a74` to 1 on its single-threaded path (0x1801a62c3) and to the last frame's count only on the threaded
    /// one, which `FUN_1801a4860` chooses only for an active local server of more than one client — never for a demo.
    /// **Asked once, at dispatch,** as the engine asks: a sound waiting on its wave (`_late`) carries the delay it got,
    /// whose wait the engine's mixer pays only once the channel mixes.
    /// </remarks>
    private SceneSound Dispatched(IAudioSink output, SceneSound sound)
    {
        if (!sound.ServerTimed || sound.DelaySeconds <= -0.1f)
        {
            return sound;
        }

        float interval = SecondsPerTick();
        float delay = output.DelayFor(new ServerSoundTime(sound.DelaySeconds + (sound.Tick * interval), interval, DelaySoundShift?.Invoke()));

        return sound with { DelaySeconds = delay, ServerTimed = false };
    }

    /// <summary>Plays, or silences, one sound the schedule produced.</summary>
    private void Start(
        IAudioSink output,
        SceneSound received,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right)
    {
        SceneSound sound = Dispatched(output, received);

        // Every branch that does not start the sound overwrites this.
        _outcome = StartOutcome.Started;

        // **A stop silences a channel rather than starting anything, and dropping it is audible.**
        // Measured: 15 of movement-test-pov-cp_process's 89 sounds are stops, and they name the
        // looping ones — doors/door_metal_rusty_move five times against eight starts,
        // metal_box_scrape_rough_loop four, )ambient/machine_hum six. Unhonoured, each loop runs the
        // length of its file, which the owner heard as "gate sounds are either playing too slow or
        // just playing too long".
        // **`SND_CHANGE_VOL` / `SND_CHANGE_PITCH` alter the sound where it plays** — `S_StartSound` hands them to
        // `S_AlterChannel`, which matches entity, channel and sound — and only fall through to a start when nothing matched.
        // Started afresh, a server's scrape or door loop restarted from its first sample on every volume update.
        // A music one-shot is altered in place too, keeping its new volume for the per-pass re-gain (B545).
        // A voice that has already ended matches nothing, so the entry goes and the sound falls through to a start, as
        // `S_AlterChannel` returning 0 does (FUN_18002aa20).
        // A matched voice found gone is forgotten and the match is tried again, because `S_AlterChannel` walks every
        // channel and acts on the first that still plays the sound; only when none does is the sound started.
        bool altering = !sound.IsStop && (sound.ChangesVolume || sound.ChangesPitch);

        while (altering && loops.Alter(sound, out int loopVoice))
        {
            if (AlterLoop(output, sound, listener, loopVoice))
            {
                return;
            }

            // The exact entry Alter matched: by handle, or — without one — the first on the key playing the sound, which
            // is the same search Alter made. Either way one entry goes per turn, so the retry ends.
            if (loopVoice != 0)
            {
                loops.ForgetVoice(loopVoice);
            }
            else
            {
                loops.Forget(sound.EntityIndex, sound.Channel, sound.Name);
            }
        }

        // **A stop names its sound** (B416): `S_AlterChannel` stops the first channel playing THAT sound on the entity and
        // channel, so a stop naming another sound, or one that cannot load, stops nothing.
        if (sound.IsStop)
        {
            _outcome = StartOutcome.Stop;

            if (sound.Name.Length == 0)
            {
                return;
            }

            // **The stop matches the SFX, not its data.** A channel holds its `CSfxTable` and `S_AlterChannel` matches
            // `ch->sfx` (FUN_18002aa20, B416) whether or not the wave is resident, and loads nothing. The sink matches by
            // `SoundSample.Key`, the sfx key (B545), so a sound the cap let go while it plays is stopped by a key-only
            // sample instead of being read again.
            SoundSample named = Held(sound.Name) ?? new SoundSample(0, 0, Array.Empty<float>()) { Key = SoundName.SfxKey(sound.Name) };

            // **One channel, the first in start order** — `S_AlterChannel` returns after its first hit (FUN_18002aa20). A
            // voice playing started before any start still waiting for its data, so the sink is asked first. The sink
            // names the voice it stopped; one without handles answers 0, and the stop is matched here by name instead.
            int stopped = output.Silence(sound.EntityIndex, sound.Channel, named);
            bool hit = stopped != 0;

            if (hit)
            {
                loops.ForgetVoice(stopped);
            }
            else if (!output.HandsOutVoices)
            {
                hit = loops.Forget(sound.EntityIndex, sound.Channel, sound.Name);
            }

            // **A channel still waiting for its data is a channel too**: it stays in the engine's active set
            // (FUN_18003f2c0), so when nothing playing matched, the stop frees the first waiting one (finding 90).
            int waiting = hit
                ? -1
                : _late.FindIndex(late => late.EntityIndex == sound.EntityIndex && late.Channel == sound.Channel &&
                    SoundName.SameSfx(late.Name, sound.Name));

            if (waiting >= 0)
            {
                _late.RemoveAt(waiting);
                audio.LogInformation(
                    "{Message}",
                    $"stopped while loading '{sound.Name}' (tick {sound.Tick.ToString(CultureInfo.InvariantCulture)})");
            }

            return;
        }

        // Stryker disable once : a mutant that empties the guard body leaves 'opened'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (sound.Name.Length == 0 || sample(sound.Name) is not { } opened)
        {
            _outcome = StartOutcome.NotOpened;

            if (sound.Name.Length > 0 && Loading(sound.Name))
            {
                _outcome = StartOutcome.Waiting;

                if (!_retrying)
                {
                    audio.LogInformation(
                        "{Message}",
                        $"waiting for '{sound.Name}' (tick {sound.Tick.ToString(CultureInfo.InvariantCulture)})");
                }

                _late.Add(sound);
            }

            return;
        }

        // The first spatialisation asks the client too: the channel follows its entity from its start (B724).
        (float X, float Y, float Z, float Radius) spatial =
            (sound.EntityIndex != 0 ? EntityOrigin(sound.EntityIndex, _originTick) : null) ??
            (sound.OriginX, sound.OriginY, sound.OriginZ, 0f);
        (float X, float Y, float Z) source = (spatial.X, spatial.Y, spatial.Z);

        // What `SND_Spatialize` knows the channel to be (B724): the view entity's own is local, a `#` sound with no
        // distance is dry instead, and `SND_SPEAKER` keeps either out of the sum.
        bool music = SoundGain.IsMusic(sound.Name, sound.SoundLevel);
        ChannelTraits traits = SpeakerPan.Traits(
            sound.EntityIndex, loops.ViewEntity, SoundGain.IsDry(sound.Name, sound.SoundLevel), sound.ThroughSpeaker);
        bool local = traits.HasFlag(ChannelTraits.Local);

        float distance = SpeakerPan.Distance(source, listener, local);

        // **Attenuation comes from the SOUNDLEVEL, for every sound, with no special case.**
        //
        // This first read `bIsAmbient` as "plays at full volume everywhere", and the owner heard
        // exactly what that produces: "the ambient sounds were way way too loud compared to
        // everything else, and started playing at the start of the demo even though i was in free
        // cam and no one was in the spawn room".
        //
        // It was invented. `bIsAmbient` is written and read on the wire (`soundinfo.h:185`) and **no
        // published client or engine code reads it for gain** — it is a routing hint for the ambient
        // channel. What Valve actually uses is the soundlevel, and `AtDistance` already implements
        // the one case that matters: SNDLVL_NONE means no attenuation, so a genuinely global sound
        // is global because its own data says so.
        //
        // The general lesson is D80's, one layer up: a special case that makes something audible is
        // indistinguishable from a working feature until somebody listens.
        // One formula with every later pass's re-gain (`ActiveLoops`), so a start and its first re-gain cannot differ.
        float gain = SoundGain.OfChannel(sound.Volume, sound.SoundLevel, distance, local, sound.Channel, music, MusicVolume());

        // **A loop is started even when it is currently inaudible, and a one-shot is not.** Silence
        // now is permanent for a one-shot, so skipping it saves a buffer nobody hears. A loop that
        // is out of range at the moment it starts is the ordinary case — the map's ambience begins
        // on the first tick, wherever the camera happens to be — and refusing it would mean the
        // sound never exists to be turned up when the listener walks over.
        // Music is not dropped for being silent: `snd_musicvolume 0` mutes a playing channel, and raising it again
        // brings that channel back (B545).
        if (gain <= 0f && !opened.Loops && !music)
        {
            // **The audio subsystem had no output-level instrument at all**, which is why "we lost
            // sound at some point in the past 2 days" could not be placed. Every audio line in a run
            // is setup — output opened, N sounds on the timeline, N precached — and all of those are
            // CAPABILITIES. None of them says a sound was ever submitted, so total silence and a
            // healthy subsystem produce identical logs. See
            // `docs/memory/measure-the-output-not-the-capability.md`, which this is a textbook case
            // of and which was written about a different subsystem.
            //
            // This is the drop that can silence everything: a one-shot whose gain came out zero is
            // discarded here, so a wrong gain curve removes nearly all sound and reports nothing.
            _silenced++;
            _outcome = StartOutcome.Silenced;
            ReportAudioOutput();

            if (audio.IsEnabled(LogLevel.Debug))
            {
                audio.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"sound silenced tick {sound.Tick} {sound.Name} : src {sound.EntityIndex} : {distance:0} away at soundlevel {sound.SoundLevel}"));
            }

            return;
        }

        (_, float left, float rightGain) = SpeakerPan.Spatialize(
            source,
            listener,
            right,
            SpeakerPan.Mono(sound.SoundLevel, sound.Name, opened.Channels == 2, sound.EntityIndex == loops.ViewEntity),
            traits,
            spatial.Radius,
            loops.Headphones);

        // **Pan and gain go separately**, each ear's volume their product (B724); every followed channel
        // is re-gained and re-panned every pass (Attenuate), as the engine re-spatialises every frame.
        _submitted++;
        ReportAudioOutput();

        // **`snd_showstart`, the engine's own instrument** — one line per sound started, so a stretch of a demo can be
        // compared with the same stretch in TF2 (`snd_showstart 1` with `developer 1` prints each start to the console).
        if (audio.IsEnabled(LogLevel.Debug))
        {
            audio.LogDebug(
                "{Message}",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"sound start tick {sound.Tick} {sound.Name} : src {sound.EntityIndex} : channel {sound.Channel} : gain {gain:0.###}"));
        }

        int started = output.PlayAt(
            opened,
            left,
            rightGain,
            gain,

            // TF2 sends a percentage where 100 is unshifted. Measured across a real match: 100
            // dominates with a spread of 95..99 around it, which is the engine's own random
            // variation and not a decode fault.
            SoundScript.Rate(sound.Pitch),

            // **The channel is what makes a stop possible and a voice line replace itself.** Passed
            // through rather than defaulted, because CHAN_AUTO is a real value with its own meaning
            // — the engine picks the channel and the sound is meant to overlap.
            sound.EntityIndex,
            sound.Channel,

            // What `SND_PickDynamicChannel` weighs when it must steal: the start's origin, the listener, and whether the
            // source is the local player, whose channels another source's start passes over (B730). And its delay (B732).
            new SoundPlace(
                source,
                listener,
                LocalPlayer is { } player && sound.EntityIndex == player,
                VoiceSteal?.Invoke(),
                sound.DelaySeconds,
                sound.FromServer)
            {
                // `SND_SPEAKER`: the sink plays nothing when the wave loops, after its channel is taken (B724).
                Speaker = sound.ThroughSpeaker,
            });

        // Followed as its own voice: a sound that replaces it on a named channel ends that voice in the sink, and one
        // that overlaps it on CHAN_AUTO is another voice, so nothing else here needs to forget it.
        // A sink that hands out voices and answered 0 played nothing, and says why (`IAudioSink.Refusal`): an unplayable
        // sample, no channel, the same loop kept playing, a skip past the end. This line names it, and the sound beside it.
        if (started == 0 && output.HandsOutVoices)
        {
            _outcome = StartOutcome.Refused;

            if (audio.IsEnabled(LogLevel.Debug))
            {
                audio.LogDebug(
                    "{Message}",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"sound started no voice ({output.Refusal}) tick {sound.Tick} {sound.Name} : {opened.SampleCount} samples, {opened.SampleRate} Hz, {opened.Channels} channels"));
            }
        }

        // **Every channel with a voice is followed** (B724): `SND_Spatialize` re-gains and re-pans every channel every
        // frame, and `S_AlterChannel` matches any channel playing the sound, one-shot or loop, music or not. A sink with
        // no handles cannot say when a one-shot ends, so it follows loops only, by key, below. Followed from the origin it
        // started at, the client's, so an entity that goes dormant next frame leaves it there, as the engine keeps the last
        // origin it took.
        SceneSound placed = sound with { OriginX = source.X, OriginY = source.Y, OriginZ = source.Z };

        if (started != 0)
        {
            loops.Track(placed, started, opened.Channels == 2, spatial.Radius);
        }

        if (!opened.Loops)
        {
            return;
        }

        // **Every looping sound is logged as it starts, because a loop is the only kind whose
        // silence can be a defect rather than an event.** A one-shot that never plays is gone in a
        // second; a loop that never plays is a piece of the map missing for the whole recording, and
        // from the speakers "never started", "started at gain zero and never came up" and "started
        // and was stopped again" are the same silence.
        audio.LogDebug(
            "{Message}",
            $"loop '{sound.Name}' entity " +
            $"{sound.EntityIndex.ToString(CultureInfo.InvariantCulture)} chan " +
            $"{sound.Channel.ToString(CultureInfo.InvariantCulture)} at tick " +
            $"{sound.Tick.ToString(CultureInfo.InvariantCulture)}: " +
            $"{distance.ToString("0", CultureInfo.InvariantCulture)} units away, " +
            $"sndlvl {sound.SoundLevel.ToString(CultureInfo.InvariantCulture)}, " +
            $"gain {gain.ToString("0.###", CultureInfo.InvariantCulture)}");

        // A sink without handles follows a loop by its key. A refused start on a sink with handles plays nothing, so
        // there is nothing to follow; tracking it would add a key-addressed entry whose replacement rule drops the live
        // CHAN_AUTO loops on the entity (B545 review).
        if (started == 0 && !output.HandsOutVoices)
        {
            loops.Track(placed, 0, opened.Channels == 2, spatial.Radius);
        }
    }
}
