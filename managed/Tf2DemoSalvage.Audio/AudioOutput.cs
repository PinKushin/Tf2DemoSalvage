using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading;

using Microsoft.Extensions.Logging;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Audio;

/// <summary>
/// The engine's mixer: the channels, their volumes, and the paint that sums them (D304). It knows nothing about distance,
/// direction or the world.
/// </summary>
/// <remarks>
/// **The gains arrive already computed.** Valve's spatialisation is <see cref="SoundGain"/>, <see cref="SoundAttenuation"/> and
/// <see cref="SpeakerPan"/>, which whoever starts a sound asks; here a volume an ear is a number to ramp and multiply by.
///
/// **Null when there is no device, rather than throwing.** The same shape as
/// <c>OffscreenTarget.TryCreate</c> and for the same reason: the measurement boxes have no sound
/// card, CI has no sound card, and a viewer on a machine with audio disabled should draw silently
/// rather than refuse to start.
/// </remarks>
public sealed partial class AudioOutput : IAudioSink, IDisposable
{
    /// <summary>The voices held, in the order they started.</summary>
    /// <remarks>
    /// **Keyed by entity and channel as well, because Source's channels are exclusive.** A named
    /// channel plays one sound at a time per entity: a new one replaces what is there, and
    /// <c>SND_STOP</c> silences it. Without that a looping door plays its whole file instead of
    /// being cut when the door arrives — the owner heard exactly that: "gate sounds are either
    /// playing too slow or just playing too long".
    /// </remarks>
    private readonly List<Voice> _playing = [];

    /// <summary>One sound in flight.</summary>
    /// <remarks>
    /// `Sound` names what it plays, as the engine's `ch->sfx` does. `Id` is the voice's own handle, as the engine's channel
    /// index is: two CHAN_AUTO sounds on one entity are two channels (`SND_PickDynamicChannel`, engine.dll FUN_18002a480,
    /// never matches a CHAN_AUTO request to a busy channel). `Source` is where it is in its sound. `Level` is its volumes and
    /// fade, made new by every <see cref="Play"/>, so nothing carries from an earlier sound. `Slot` is its dynamic channel, 0..63, or -1 for a
    /// static one (B730); `FromLocalPlayer` is whether its source is the local player, which the steal spares. `Delayed` is
    /// the channel's flag 0x20 at +0x13c, set by a start with a delay and kept for the channel's life, and `FromServer` its
    /// flag 0x40, `params.fromserver` (B732).
    /// </remarks>
    private readonly record struct Voice(
        VoiceSource Source,
        int Entity,
        int Channel,
        SoundSample Sound,
        int Id,
        Level Level,
        int Slot = -1,
        bool FromLocalPlayer = false,
        bool Delayed = false,
        bool FromServer = false,
        bool Stream = false)
    {
        /// <summary>Whether this voice plays <paramref name="sample"/>'s sfx.</summary>
        /// <remarks>
        /// **By the cache's sfx key** (finding 80): a WAV's float memory is empty, so every WAV matched on memory, and an
        /// evicted sound decodes again to new memory. A sample from no cache has only its memory to go by.
        /// </remarks>
        public bool Plays(SoundSample sample) =>
            Sound.Key is not null || sample.Key is not null
                ? string.Equals(Sound.Key, sample.Key, StringComparison.Ordinal)
                : Sound.Samples.Equals(sample.Samples) && Sound.Pcm16.Equals(sample.Pcm16);
    }

    /// <summary>The next voice handle; 0 is reserved for "nothing started".</summary>
    private int _nextVoice = 1;

    /// <summary>The voices in <see cref="_playing"/> by handle, so a per-voice gain is one lookup, not a scan.</summary>
    private readonly Dictionary<int, Voice> _byId = [];

    /// <summary>One voice's level: each ear's speaker volume, what they are spatialised from, and the voice's fade.</summary>
    /// <remarks>
    /// **A volume for each ear, each its own integer and its own ramp**, as the engine keeps one per speaker
    /// (<c>FUN_1800214a0</c>, <c>FUN_180021670</c>). The target of each is the channel's gain × that ear's share × 255,
    /// so a new gain or a new pan re-aims both.
    /// </remarks>
    private sealed class Level
    {
        public SpeakerVolume Left { get; } = new();

        public SpeakerVolume Right { get; } = new();

        /// <summary>The channel's gain before its mix: the sound's volume × its distance gain × the caller's scales.</summary>
        public float Gain { get; set; }

        /// <summary>Each ear's share, from <see cref="SpeakerPan"/>.</summary>
        public (float Left, float Right) Pan { get; set; }

        /// <summary>The voice mixer's fade, applied to the source's samples, not the channel's volume (FUN_1800590b0).</summary>
        public float Fade { get; set; } = 1f;

        /// <summary>The channel's origin, `ch->origin`, moved as its entity is (<see cref="MoveVoice"/>); null when unsaid.</summary>
        public (float X, float Y, float Z)? Origin { get; set; }

        /// <summary>The channel's mix groups, `ch +0xc0`, decided at its start (<see cref="SoundMixer.GroupsOf"/>, B1019).</summary>
        public int[] Groups { get; private set; } = [];

        /// <summary>How much of it goes through the room, near and far, as the room was when it started (`ch +0x104`'s limits, B1020).</summary>
        public RoomLimits Room { get; init; }

        /// <summary>What <see cref="Groups"/> is decided by, and the `CHAN_*` with it.</summary>
        public (MixSource Source, int Channel) Mixed { get; init; }

        /// <summary>Decides its groups by a mixer, whose ids they are, and takes its mix.</summary>
        /// <param name="mixer">The mixer, or null for none.</param>
        public void Group(SoundMixer? mixer)
        {
            Groups = mixer?.GroupsOf(Mixed.Source, Mixed.Channel) ?? [];
            Remix(mixer);
        }

        /// <summary>What its groups' mix multiplies the gain by, as last spatialised.</summary>
        public float Mix { get; private set; } = 1f;

        /// <summary>
        /// The channel's gain with its mix, 1 at full: `ch +0xe4`, which the groups' ducking adds up (0x18002a2f5-, the last write
        /// of FUN_180029440).
        /// </summary>
        public float LastVolume => Gain * Mix;

        /// <summary>Every speaker's volume and its target at 0: `FUN_180021480( ch, 0 )` (B1023).</summary>
        public bool Silent => Left.Current <= 0f && Right.Current <= 0f && Left.Target <= 0 && Right.Target <= 0;

        /// <summary>Whether its channel, silent, keeps its sample rather than being freed: its wave loops, or its name has a `#`.</summary>
        public bool Standable { get; init; }

        /// <summary>Whether it stands on its sample, silent (<see cref="ListChannels"/>).</summary>
        public bool Stands { get; set; }

        /// <summary>Aims both ears at the gain and pan held: at once before the first frame, ramped after.</summary>
        public void Aim()
        {
            Left.Aim(Spatialised(Pan.Left, LastVolume));
            Right.Aim(Spatialised(Pan.Right, LastVolume));
        }

        /// <summary>Takes the mixer's mix of this channel's groups now, and re-aims when it moved.</summary>
        /// <param name="mixer">The mixer, or null for 1.</param>
        public void Remix(SoundMixer? mixer)
        {
            float mix = mixer?.Of(Groups) ?? 1f;

            if (mix.CompareTo(Mix) != 0)
            {
                Mix = mix;
                Aim();
            }
        }

        /// <summary>One speaker's volume on the engine's 0..255 scale, before it is made an integer.</summary>
        /// <param name="share">That speaker's share, from <see cref="SpeakerPan"/>.</param>
        /// <param name="gain">The channel's own gain.</param>
        /// <remarks>
        /// Master volume × <c>snd_gain</c> × the distance gain × the mix groups' × the speaker's share, clamped to
        /// 0..255 (engine.dll <c>FUN_18001e0b0</c> at <c>0x18001ee40</c>) and made the speaker's integer target by
        /// <c>FUN_1800214a0</c> (<see cref="SpeakerVolume.Quantize"/>), before the paint ducks it: the ceiling is 255 in
        /// each ear. Master <c>volume</c> is applied after the mix and <c>voice_scale</c> in the voice's samples, so
        /// neither is under it.
        /// </remarks>
        private static float Spatialised(float share, float gain) => gain * share * 255f;
    }

    /// <summary>TF2's mix groups (B1019), or null to play everything at 1.</summary>
    /// <remarks>
    /// Another one groups what is playing afresh, so no voice holds an id of a script no longer read. TF2 reads one a session.
    /// </remarks>
    public SoundMixer? Mixer
    {
        get;
        set
        {
            if (ReferenceEquals(field, value))
            {
                return;
            }

            field = value;
            using Lock.Scope held = Mutex.EnterScope();

            foreach (Voice voice in _playing)
            {
                voice.Level.Group(value);
            }
        }
    }

    /// <inheritdoc/>
    void IAudioSink.MixBy(SoundMixer? mixer) => Mixer = mixer;

    /// <summary>The engine's speech ducker, stepped by <see cref="Update"/> (B719).</summary>
    private SpeechDucker _ducker = new();

    /// <summary>The voice overdrive, stepped by <see cref="VoiceIdle"/> (B549).</summary>
    private VoiceOverdrive _overdrive = new();

    /// <summary>
    /// What a non-voice channel's volume is multiplied by: the smaller of the speech duck's and the overdrive's scales, over
    /// 256 below unity (<c>FUN_180041fb0</c>, <c>0x180042032-0x18004204e</c>), else 1.
    /// </summary>
    private float DuckGain => SpeechDucker.GainOf(Math.Min(_ducker.Scale, _overdrive.Scale));

    /// <summary>
    /// <c>CHAN_AUTO</c>, <c>soundflags.h</c>: the engine allocates a free channel rather than a
    /// named one, so these overlap instead of replacing each other.
    /// </summary>
    private const int AutoChannel = SoundScript.AutoChannel;

    /// <summary><c>CHAN_STATIC</c>: every sound on it gets a slot of its own.</summary>
    private const int StaticChannel = SoundScript.StaticChannel;

    /// <summary>The static slots, 0x40 to `MAX_CHANNELS` 0x80 (engine.dll FUN_18002f4c0).</summary>
    public const int StaticChannels = 64;

    /// <summary>The voice in each dynamic channel, 0 for a free one (B730).</summary>
    private readonly int[] _slots = new int[DynamicChannelPick.Channels];

    /// <summary>The dynamic channels as <see cref="DynamicChannelPick"/> weighs them; reused by every start.</summary>
    private readonly BusyChannel?[] _busy = new BusyChannel?[DynamicChannelPick.Channels];

    /// <summary>The delay-started channels a pick passed over, which the new start frees when it begins; reused (B732).</summary>
    private readonly int[] _waiting = new int[DynamicChannelPick.Channels];

    /// <summary>The engine's mixer rate, `shm->m_rate` (+0x18), which painted time counts in.</summary>
    private const int MixRate = 44100;

    /// <summary>`CLOCK_SYNC_SERVER`'s latch, for starts timed on the server's clock (B732).</summary>
    private readonly ServerSoundClock _serverClock = new();

    /// <summary>Voices waiting out a positive delay, by handle: the painted time each starts at (B732).</summary>
    private readonly Dictionary<int, long> _startAt = [];

    /// <summary>
    /// Delay-started voices a later start on their channel named, by handle: the painted time they are freed at, `ch +0xa8`
    /// (B732); 0 is unset, as the mixer's `!= 0` guard reads it.
    /// </summary>
    private readonly Dictionary<int, long> _freeAt = [];


    private bool _disposed;

    /// <summary>Where a start that is refused is reported.</summary>
    private readonly ILogger _log;

    /// <summary>Where the paint goes, or null for an output that is only rendered from.</summary>
    private readonly SpeakerStream? _speaker;

    private AudioOutput(SpeakerStream? speaker, ILogger log)
    {
        _speaker = speaker;
        _log = log;
    }

    /// <summary>Opens the default output, or answers null when there is none.</summary>
    /// <param name="log">Where what the device refuses is reported.</param>
    /// <returns>The output, or <c>null</c> when no device could be opened.</returns>
    public static AudioOutput? TryCreate(ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        AudioOutput output = new(SpeakerStream.TryCreate(log), log);

        if (output._speaker is not null)
        {
            return output;
        }

        output.Dispose();
        return null;
    }

    /// <summary>An output with no speaker, which paints when it is rendered from: a movie's on a machine without sound, and a test's.</summary>
    /// <param name="log">Where a start that is refused is reported.</param>
    /// <returns>The output.</returns>
    public static AudioOutput InMemory(ILogger log)
    {
        ArgumentNullException.ThrowIfNull(log);

        return new AudioOutput(null, log);
    }

    /// <summary>For a test: an output through a speaker of its own, by its own clock.</summary>
    internal static AudioOutput Through(SpeakerStream speaker, ILogger log, TimeProvider clock) => new(speaker, log) { Clock = clock };

    /// <summary>How many sounds are still playing.</summary>
    public int Playing => _playing.Count;

    /// <summary>Plays one sound, already mixed and already attenuated.</summary>
    /// <param name="sample">The decoded sound.</param>
    /// <param name="leftPan">The left ear's share of the image, from <see cref="SpeakerPan"/> by the device's law.</param>
    /// <param name="rightPan">The right ear's share.</param>
    /// <param name="gain">
    /// Valve's distance attenuation, from <see cref="SoundGain.AtDistance"/> times the sound's own
    /// volume. Each ear's speaker volume is gain × that ear's pan × 255; either can change while the
    /// sound plays — <see cref="SetVoiceGain"/>, <see cref="SetVoicePan"/>.
    /// </param>
    /// <param name="pitch">Playback rate, 1 being unshifted.</param>
    /// <param name="entity">Which entity is making it, which with the channel forms the key.</param>
    /// <param name="channel">
    /// The channel from <c>soundflags.h</c>. A named one holds a single sound per entity, so
    /// starting on a busy one replaces what is there; <c>CHAN_AUTO</c> overlaps by design.
    /// </param>
    /// <param name="place">Where it is heard from, for the channel steal (B730); default at the listener.</param>
    /// <returns>The voice's handle, for <see cref="SetVoiceGain"/>; 0 when nothing was started.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    /// <remarks>
    /// A mono source plays in both ears, each at its own volume, which is where the panning happens.
    /// A stereo source's left channel goes to the left ear and its right to the right, each at that
    /// ear's volume, as the engine paints a stereo channel.
    /// </remarks>
    public int Play(
        SoundSample sample,
        float leftPan,
        float rightPan,
        float gain = 1f,
        float pitch = 1f,
        int entity = 0,
        int channel = AutoChannel,
        SoundPlace place = default) =>
        Start(sample, leftPan, rightPan, gain, pitch, entity, channel, place, stream: false);

    /// <inheritdoc cref="IAudioSink.PlayStream"/>
    /// <remarks>
    /// **The voice is a queue of reads**: <see cref="Feed"/> adds each pass's samples behind what plays. Played dry it is silent
    /// until the next, as the engine's mixer reads its ring, or silence; and it is a channel until it is silenced, as the
    /// engine's is until <c>Voice_Idle</c> frees it.
    /// </remarks>
    public int PlayStream(
        SoundSample first,
        float leftPan,
        float rightPan,
        float gain,
        int entity,
        int channel,
        SoundPlace place) =>
        Start(first with { IsVoiceSource = true, Loops = false }, leftPan, rightPan, gain, 1f, entity, channel, place, stream: true);

    /// <inheritdoc cref="IAudioSink.Feed"/>
    public bool Feed(int voice, ReadOnlyMemory<short> samples)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_byId.TryGetValue(voice, out Voice found) || !found.Stream)
        {
            return false;
        }

        found.Source.Feed(samples.Span);
        return true;
    }

    /// <summary>
    /// Whether a start's sound is one this device can start at all, before any channel is weighed: channels, and samples
    /// and a rate unless it streams. A stream may start empty: `Voice_Idle` (`0x180058090`) starts a voice channel's sound
    /// whatever its ring holds. And at a rate of 0: `S_StartDynamicSound` (`0x18002dd10`) takes the channel
    /// (`FUN_18002a330`) before it loads the source, and a rate outside 11025, 22050 and 44100 is only a warning ("***
    /// Invalid sample rate"), so the voice holds or steals a channel. It is silent
    /// (`PlayStream_ARateOfZero_HoldsASilentChannel`), and the presenter feeds it nothing, its mixer's step being 0
    /// (`CAudioMixerWave::MixDataToDevice_`,
    /// `0x18004ddd0`).
    /// </summary>
    /// <param name="sample">The sound.</param>
    /// <param name="stream">Whether it streams (<see cref="PlayStream"/>).</param>
    /// <returns>False for a start refused as <see cref="StartRefusal.Unplayable"/>.</returns>
    public static bool Startable(SoundSample sample, bool stream)
    {
        return (stream ? sample.SampleRate >= 0 : sample.SampleCount > 0 && sample.SampleRate > 0) && sample.Channels > 0;
    }

    private int Start(
        SoundSample sample,
        float leftPan,
        float rightPan,
        float gain,
        float pitch,
        int entity,
        int channel,
        SoundPlace place,
        bool stream)
    {
        using Lock.Scope paint = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!Startable(sample, stream))
        {
            return Refuse(StartRefusal.Unplayable);
        }

        // **A dynamic sound takes the channel `SND_PickDynamicChannel` gives it** (B730, engine.dll FUN_18002a480): its own
        // busy (source, channel) slot, which is how the engine cuts a player's previous voice line off with their next and
        // replaces a door's looping move sound rather than layering it; else a free one of 64; else one stolen. CHAN_AUTO
        // never matches, so those overlap. With none to give, nothing starts, as `S_StartDynamicSound` starts nothing.
        //
        // **CHAN_STATIC is exempt, read out of `engine.dll`** (B415): `S_StartStaticSound` takes the first free slot from
        // `MAX_DYNAMIC_CHANNELS` on and never compares the source or the channel. Only an explicit stop ends a static
        // sound. A soundscape loop is static in the engine (`EmitAmbientSound`, and `CHAN_STATIC`, `c_soundscape.cpp:1170`)
        // and keyed here by its own channel, which it replaces.
        int slot = -1;
        bool dynamic = IsDynamic(entity, channel);

        // **A CHAN_STATIC start takes its channel before its wave** (B934): `S_StartStaticSound` (FUN_18002f4c0) scans from
        // 0x40 and returns at 0x80 with none free before it loads the sound (`FUN_18002c9a0`; read from the disassembly in
        // B934's review). Refused here before the wave is converted, which a skip's thousands of static starts paid for every
        // one the cap refused. The mix runs first, as below, so what it would have freed by now is free.
        if (channel == StaticChannel)
        {
            Mix();

            if (StaticChannelsFull())
            {
                return Refuse(StartRefusal.NoStaticChannel);
            }
        }

        // **Before a channel is taken** (a dynamic pick, or a soundscape's own stopped), so a sound with nothing to play
        // steals no one's channel.
        if (sample.FrameCount <= 0 && !stream)
        {
            return Refuse(StartRefusal.Unplayable);
        }

        // The mix has run up to now: what it would have freed or begun by now, it has (B732).
        if (channel != StaticChannel)
        {
            Mix();
        }

        float delay = place.Delay;

        if (dynamic)
        {
            slot = PickSlot(sample, entity, channel, place, delay);

            if (slot < 0)
            {
                return Refuse(StartRefusal.NoDynamicChannel);
            }

            // The channel the pick named is the new sound's, as the engine's is once picked, unless it plays this same loop for this source and channel, which
            // `S_StartDynamicSound` leaves playing and starts nothing (FUN_18002e6e0, 0x18002e8a4-0x18002e8df; B732).
            if (_slots[slot] != 0)
            {
                Voice held = _byId[_slots[slot]];

                if (held.Sound.Loops && held.Entity == entity && held.Channel == channel && held.Plays(sample))
                {
                    return Refuse(StartRefusal.LoopKept);
                }

                Free(_playing.IndexOf(held));
            }
        }
        else
        {
            // A soundscape loop is keyed by its own channel, which it replaces; a CHAN_STATIC start was asked above.
            if (channel != StaticChannel)
            {
                Stop(entity, channel);
            }

            if (channel != StaticChannel && StaticChannelsFull())
            {
                // **Sixty-four static channels, and a start with none free plays nothing** (B550). `S_StartStaticSound`
                // (engine.dll FUN_18002f4c0) takes the first channel from 0x40 whose sfx is null, else grows
                // `total_channels`, and at 0x80 says "total_channels == MAX_CHANNELS" and returns. A soundscape loop is one
                // of them (`EmitAmbientSound` is static). A skip back that replays a long demo's static sounds meets this.
                return Refuse(StartRefusal.NoStaticChannel);
            }
        }

        // **A speaker's start whose wave loops plays nothing, and its channel is already taken** (B724). Both starts test
        // `SND_SPEAKER` (bit 3 of ch +0x13c) with the source's IsLooped only after the channel is theirs and its wave is
        // loaded, and free it: "Speaker ignored looping sound" (FUN_18002e6e0, 0x18002ec0a; FUN_18002f4c0). In the dynamic
        // start that is after `SND_PickDynamicChannel` (FUN_18002a480) and the free of what the picked channel held
        // (FUN_180045cc0, past the loop keep at 0x18002e8a4-0x18002e8df), so what the entity's channel was playing has
        // stopped; a kept loop returned before it. Before the delay, which the engine reads inside the branch this skips.
        if (place.Speaker && sample.Loops)
        {
            return Refuse(StartRefusal.SpeakerLoop);
        }

        // **The delay, in the source's samples** (B732): `S_StartDynamicSound` `(int)(delay × rate)` (FUN_18002e6e0,
        // 0x18002efaa), `S_StartStaticSound` `(int)(pitch × 0.01 × rate × delay)` (FUN_18002f4c0). Above 0 the channel
        // waits that many samples silent at its mix rate; below 0 it starts that far in, wrapped when it loops, and a skip
        // of the whole wave or more starts nothing — after the channel was taken, as the engine frees it then.
        int delaySamples = (int)((dynamic ? 1f : pitch) * sample.SampleRate * delay);
        int skip = 0;

        if (delay < 0f)
        {
            skip = sample.Loops ? -delaySamples % sample.FrameCount : -delaySamples;

            if (skip >= sample.FrameCount)
            {
                return Refuse(StartRefusal.SkippedPastTheEnd);
            }
        }

        // Flag 0x20: any delay on a dynamic channel; only a positive one on a static (0x18002efbc, 0x18002f05d, 0x18002fbf3).
        bool delayed = delay > 0f || (delay < 0f && dynamic);

        // A soundscape's key is no channel of the engine's: its loops are CHAN_STATIC (c_soundscape.cpp:1170).
        Level level = new()
        {
            Gain = gain,
            Pan = (leftPan, rightPan),
            Origin = place.Origin,
            Room = _roomEffect?.Limits(place.Mix.SoundLevel, entity == SoundscapeSystem.SoundscapeEntity) ?? default,
            Mixed = (place.Mix, dynamic ? channel : StaticChannel),
            Standable = sample.Loops || SoundGain.HasDryCharacter(sample.Key ?? string.Empty),
        };
        level.Group(Mixer);
        level.Aim();

        // **A dynamic start nobody would hear is freed, and the channel it took is lost all the same** (B1021):
        // `S_StartDynamicSound` (engine.dll x64 of 2026-12-23, 0x18002f663-0x18002f6bf) after its first spatialise, unless the
        // source loops, has a sentence (vtable +0x88) or streams (+0x68), or the game is a tool's (0x18002f677), which it never is here.
        // A static start is not asked. What falls silent later is
        // `ListChannels`'s, by the paint's rule, which is another: it lets a `#` sound stand and asks nobody whether he streams.
        if (dynamic && level.Silent && !sample.Loops && !sample.HasSentence && !stream && !SoundName.Streams(sample.Key ?? string.Empty))
        {
            return Refuse(StartRefusal.Silent);
        }

        // What stands between, which the start is not weighed by (`snd_defer_trace`, B1039). Held at once: no frame has passed.
        if (place.Walls is { } walls)
        {
            level.Gain = gain * walls;
            level.Aim();
        }

        VoiceSource source = new(sample, pitch, stream);
        source.Skip(skip);

        int id = NextVoice();

        // The wait is `delaySamples` output samples in the pass of the source's own rate (FUN_18004f0c0 pays mixer +0x2c;
        // FUN_180042870 mixes 11025, 22050 and 44100 apart), so delaySamples / rate seconds, painted at 44100. Pitch does not
        // stretch it; a static start's count is already scaled by pitch above, so a static one waits pitch × delay.
        // The voice holds its channel meanwhile, unstarted, and the paint begins it.
        if (delaySamples > 0)
        {
            _startAt[id] = Painted + ((long)delaySamples * MixRate / sample.SampleRate);
        }
        else if (level.Standable && level.Silent)
        {
            level.Stands = true;
        }
        else if (stream && _speaker is not null && !Recording)
        {
            // ponytail: a block behind, because its reader steps by the wall clock and this paint by the device's, and a reader a block
            // short would leave a gap. One clock for both would need the voice presenter to ask this sink what it is about to paint.
            // With the paint's own thread, four more: it can have the queue full, thirteen blocks, where the reader keeps nine ahead.
            _startAt[id] = Painted + (SoundPaint.BufferSamples * (Painting.Apart ? 5 : 1));
        }
        else
        {
            source.Running = true;
        }

        Voice started = new(source, entity, channel, sample, id, level, slot, place.FromLocalPlayer, delayed, place.FromServer, stream);

        _playing.Add(started);
        _byId[id] = started;

        if (slot >= 0)
        {
            _slots[slot] = id;
        }

        Refusal = StartRefusal.None;

        return id;
    }

    /// <summary>Why the last start that answered 0 played nothing (B732).</summary>
    public StartRefusal Refusal { get; private set; }

    /// <summary>Starts nothing, and says why: here, and at Debug.</summary>
    private int Refuse(StartRefusal why)
    {
        Refusal = why;

        // Guarded: a kept loop is a common refusal, and the line is built only when someone reads it.
        if (_log.IsEnabled(LogLevel.Debug))
        {
            _log.LogDebug("{Message}", $"a sound was not started: {why}");
        }

        return 0;
    }

    /// <summary>`paintedtime`: the output samples painted so far, a long so 13.5 hours does not wrap it (B732).</summary>
    internal long Painted { get; private set; }

    /// <summary>
    /// The channel list's latch rule (FUN_180040420), once a host frame from <see cref="Update"/>, `S_Update`'s place: after
    /// the frame's sounds are dispatched, as `_Host_RunFrame` (FUN_1801a5eb0) runs the client step, whose
    /// `CL_DispatchSound` asks the clock, before its "_Host_RunFrame_Sound" scope calls FUN_180030870, whose paint runs this
    /// (B732).
    /// </summary>
    /// <param name="frameTime">The host frame's real length; past 0.1 s it was clamped, which drops the latch.</param>
    private void DropServerLatch(float frameTime)
    {
        if (_serverClock.Latched && (frameTime > 0.1f || !HoldsServerLatch()))
        {
            _serverClock.Reset();
        }
    }

    /// <summary>
    /// What the mix has done by now (B732): frees each delay-started channel a later start named once its time is
    /// reached (`MIX_MixChannelsToPaintbuffer`, FUN_180040ae0 at 0x180040ef1: `ch+0xa8 != 0 &amp;&amp; ch+0xa8 &lt;= the
    /// paint's end`), and begins each voice whose wait is over.
    /// </summary>
    /// <remarks>Removing from a dictionary while enumerating it is allowed from .NET Core 3 on, so nothing is copied.</remarks>
    private void Mix()
    {
        long painted = Painted;
        FreeDue(painted);

        foreach ((int voice, long at) in _startAt)
        {
            if (at <= painted && _byId.TryGetValue(voice, out Voice due))
            {
                // Silent, no paint lists it, so it stands on its first sample.
                due.Level.Stands = due.Level.Standable && due.Level.Silent;
                due.Source.Running = !due.Level.Stands;
                _startAt.Remove(voice);
            }
        }
    }

    /// <summary>Frees each channel a later start named whose time is reached.</summary>
    /// <param name="by">The painted time: the end of the paint about to be made, or now.</param>
    private void FreeDue(long by)
    {
        foreach ((int voice, long at) in _freeAt)
        {
            if (at != 0 && at <= by && _byId.TryGetValue(voice, out Voice due))
            {
                Free(_playing.IndexOf(due));
            }
        }
    }

    /// <summary>
    /// Whether a live channel holds the server clock's latch: one started with a delay (0x20) by the server (0x40), whose
    /// source is not -2 and which is not CHAN_VOICE, CHAN_VOICE2 or a sentence (FUN_180040420, 0x1800407e3-0x18004082f).
    /// </summary>
    /// <remarks>
    /// Sentences never reach this sink. A channel whose mixer is not ready (vtable +0x60, 0x18004064a) is dropped from the
    /// list before this test, so a sound waiting on its data holds nothing. **The frame rule:** the same list drops the
    /// latch when `host_frametime_unbounded &gt; host_frametime` (`comiss`/`ja`, 0x180040911-0x180040920), which
    /// `Host_FilterTime` (FUN_1801a1920) makes so when a real frame runs past 0.1 s, at any timescale.
    /// **Not ported:** the drop while the game is paused (sound services +0x78, the `jnz` at 0x18004090f).
    /// </remarks>
    private bool HoldsServerLatch()
    {
        foreach (Voice voice in _playing)
        {
            if (voice.Delayed && voice.FromServer && voice.Entity != -2 &&
                voice.Channel is not (SoundScript.VoiceChannel or SoundScript.VoiceChannel2) && IsPlaying(voice))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc cref="IAudioSink.DelayFor"/>
    /// <remarks>
    /// <see cref="ServerSoundClock"/> on this mixer's clock, at least 1e-6 (engine.dll FUN_18008caf0,
    /// 0x18008cd92-0x18008cd9c). The latch is as the last frame's <see cref="Update"/> left it.
    /// </remarks>
    public float DelayFor(ServerSoundTime time)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        float delay = _serverClock.Delay(time, Painted, MixRate);

        // 0x358637bd, 1e-6 (0x18008cd9c): no wait, but a delay-started channel.
        return delay <= 0f ? 1e-6f : delay;
    }

    /// <summary>Whether a start takes a dynamic channel: neither CHAN_STATIC nor the soundscape's, which is static.</summary>
    private static bool IsDynamic(int entity, int channel) =>
        channel != StaticChannel && entity != SoundscapeSystem.SoundscapeEntity;

    /// <summary>
    /// The dynamic channel a start takes, <see cref="DynamicChannelPick"/> over the 64 as they are now; -1 for none. A
    /// voice that has ended is a free channel, as the engine's mixer frees a channel it finishes.
    /// </summary>
    private int PickSlot(SoundSample sample, int entity, int channel, SoundPlace place, float delay)
    {
        for (int slot = 0; slot < _slots.Length; slot++)
        {
            // `Find` frees a voice that has ended, which clears its slot.
            if (_slots[slot] == 0 || Find(_slots[slot]) is not { } voice)
            {
                _busy[slot] = null;
                continue;
            }

            _busy[slot] = new BusyChannel(
                voice.Entity,
                voice.Channel,
                voice.Plays(sample),
                voice.FromLocalPlayer,

                // `(int)max(0, the speaker volumes)`: the current ones, ramping, as S_Update's ducker reads them too.
                (int)Math.Max(0f, Math.Max(voice.Level.Left.Current, voice.Level.Right.Current)),
                // A stream's: what is queued and unplayed (*interpolated*: `CAudioSourceVoice`'s count is not read).
                (uint)voice.Source.Left,
                voice.Sound.SampleRate,
                voice.Sound.Loops,
                place.DistanceSquared(voice.Level.Origin),
                voice.Delayed);
        }

        int picked = DynamicChannelPick.Pick(
            _busy,
            new ChannelRequest(entity, channel, place.FromLocalPlayer, sample.Loops, place.DistanceSquared(place.Origin)),
            place.VoiceSteal ?? DefaultVoiceSteal,
            _waiting,
            out int waiting);

        // **Each delay-started channel of the sound's own is freed when the new sound starts** (B732): `ch +0xa8` set to
        // `(uint)(long)(delay × 44100f + (float)paintedtime)` unless it holds an earlier one, compared unsigned
        // (FUN_18002a480, 0x18002a725-0x18002a82f). Kept as a long, whose low 32 bits are the engine's.
        if (waiting > 0)
        {
            long at = (long)((delay * MixRate) + (float)Painted);

            foreach (int held in _waiting.AsSpan(0, waiting))
            {
                int voice = _slots[held];

                if (!_freeAt.TryGetValue(voice, out long was) || was == 0 || (uint)at < (uint)was)
                {
                    _freeAt[voice] = at;
                }
            }
        }

        return picked;
    }

    /// <summary>For a test: the painted time a voice waiting out its delay starts at, or null for one started or gone (B732).</summary>
    internal long? StartsAt(int voice) => _startAt.TryGetValue(voice, out long at) ? at : null;

    /// <summary>For a test: where a voice is in its samples; null for a voice gone.</summary>
    internal int? OffsetOf(int voice) => _byId.TryGetValue(voice, out Voice found) ? found.Source.Offset : null;

    /// <summary>`voice_steal`'s declared default, "2", for a start that names no setting.</summary>
    private static readonly int DefaultVoiceSteal = (int)EngineConVars.ByName("voice_steal").Number;

    /// <summary>Moves a voice's channel to where its entity now is, as `SND_Spatialize` moves `ch->origin` (B730).</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="origin">Where its entity is.</param>
    public void MoveVoice(int voice, (float X, float Y, float Z) origin)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_byId.TryGetValue(voice, out Voice found))
        {
            found.Level.Origin = origin;
        }
    }

    /// <summary>Aims one voice's volumes at a new gain: at once before its first frame, by the frame's ramp after (B724).</summary>
    private static bool Regain(Voice voice, float gain)
    {
        voice.Level.Gain = gain;
        voice.Level.Aim();

        return true;
    }

    /// <summary>
    /// One frame of <c>S_Update</c> over what plays: each channel's volume stepped toward its target (B724), the voice
    /// sources measured, the speech duck stepped (B719), and every voice re-gained.
    /// </summary>
    /// <param name="ducking">The ConVars.</param>
    /// <param name="frameTime">The frame's length in seconds: the real frame time, as the sound services report it.</param>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    /// <remarks>
    /// `S_Update` (engine.dll <c>0x180030ce0-0x180030d69</c>) spatialises every active channel, which steps its volumes
    /// (<see cref="SpeakerVolume.Step"/>), and then, for one whose source is a voice source, counts it and keeps the
    /// largest of its current speaker volumes, <c>(int)max(0, …)</c>: a speech channel being turned down ducks by where
    /// its ramp is, not where it is going. With <c>snd_spatialize_roundrobin</c> at its default "0" every channel is
    /// spatialised every frame; above it, a channel past its first pass only every 2^n frames (<c>0x180030d74-</c>), not
    /// ported. A voice's pan is the device's law (<see cref="SpeakerPan"/>), re-panned each pass (<see cref="SetVoicePan"/>):
    /// every channel the sound presenter follows, proximity voice chat among them, and every soundscape loop (B731). A
    /// non-proximity voice is at the ears, where no turn moves its pan.
    /// </remarks>
    public void Update(SpeechDucking ducking, float frameTime)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        int speech = 0;
        int loudest = 0;

        // The room is measured first (0x1800229e0, called before any channel is spatialised).
        _roomEffect?.Walk(_listener);

        // The paint's latch rule, after the frame's dispatches (B732).
        DropServerLatch(frameTime);

        foreach (Voice voice in _playing)
        {
            SpeakerVolume left = voice.Level.Left;
            SpeakerVolume right = voice.Level.Right;
            voice.Level.Remix(Mixer);
            left.Step(frameTime);
            right.Step(frameTime);

            // maxss over the channel's speaker volumes (0x180030d0e-0x180030d51), then cvttss2si.
            if (voice.Sound.IsVoiceSource && IsPlaying(voice))
            {
                speech++;
                loudest = Math.Max(loudest, (int)Math.Max(0f, Math.Max(left.Current, right.Current)));
            }
        }

        _ducker.Update(ducking, speech, loudest, frameTime);
        ListChannels();

        // `S_Update_Guts` (0x180031510) last: its paint chooses the mix and steps the groups' ducking, for the next frame's
        // spatialise to hear (B1019).
        if (Mixer is { } mixer)
        {
            StepMixer(mixer, ducking);
        }

        PaintAhead(frameTime);
    }

    /// <summary>The paint's choice of a mix and its groups' ducking.</summary>
    private void StepMixer(SoundMixer mixer, SpeechDucking ducking)
    {
        _mixed.Clear();

        foreach (Voice voice in _playing)
        {
            if (IsPlaying(voice))
            {
                _mixed.Add((voice.Level.Groups, voice.Level.LastVolume));
            }
        }

        mixer.Paint(ducking, _ducker.Duck, CollectionsMarshal.AsSpan(_mixed));
    }

    /// <summary>
    /// The paint's channel list for what is silent (engine.dll of 2026-12-23, `0x180040fb5-0x180041007`, B1023): a loop, or a sound whose
    /// name has a `#`, is left out and so stands on its sample until it is heard; one with a sentence is mixed; any other is freed.
    /// </summary>
    /// <remarks>
    /// So a loop faded in from 0 lags one started with it: the flame's by 3,072 samples in TF2's film, which is what makes its crossfade dip.
    /// The sentence is `GetSentence()`, vtable +0x88. A player's voice chat has none and is freed, and nobody is asked whether he streams.
    /// A channel waiting out its delay is asked too, and left out it waits longer, as it is the mixer that counts a delay down. What is
    /// silent when it starts is `Start`'s, by `S_StartDynamicSound`'s rule, which is another (B1021).
    /// </remarks>
    private void ListChannels()
    {
        long painted = Painted;
        long since = painted - _listed;
        _listed = painted;

        for (int index = _playing.Count - 1; index >= 0; index--)
        {
            Voice voice = _playing[index];

            bool silent = voice.Level.Silent;

            if (!voice.Level.Standable)
            {
                if (silent && !voice.Sound.HasSentence)
                {
                    Free(index);
                }

                continue;
            }

            if (_startAt.TryGetValue(voice.Id, out long starts))
            {
                if (silent)
                {
                    _startAt[voice.Id] = starts + since;
                }

                continue;
            }

            if (silent == voice.Level.Stands)
            {
                continue;
            }

            voice.Level.Stands = silent;
            voice.Source.Running = !silent;
        }
    }

    /// <summary>The painted time <see cref="ListChannels"/> last ran at.</summary>
    private long _listed;

    /// <summary>Each channel's groups and its gain as last spatialised, for the frame's paint; reused.</summary>
    private readonly List<(int[] Groups, float Volume)> _mixed = [];

    /// <summary>
    /// One frame of <c>Voice_Idle</c>'s overdrive (B549), stepped by the host frame time; the next paint plays every non-voice
    /// channel under it.
    /// </summary>
    /// <param name="overdriving">The ConVars.</param>
    /// <param name="assigned">How many voice channels are in use, their pad included.</param>
    /// <param name="frameTime">The host frame time: demo time, nothing while paused.</param>
    /// <param name="enabled"><c>voice_enable</c>: off, the scale is unity and the ramp is left where it was.</param>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    public void VoiceIdle(VoiceOverdriving overdriving, int assigned, float frameTime, bool enabled = true)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (enabled)
        {
            _overdrive.Idle(overdriving, assigned, frameTime);
        }
        else
        {
            _overdrive.Disable();
        }
    }

    /// <summary>The voice source's own fade, applied to its samples rather than its channel's volume, so never ramped.</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="fade">The fade, 1 for none.</param>
    /// <returns>Whether that voice is still playing.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    /// <remarks>
    /// The voice mixer fades the last <c>voice_fadeouttime</c> of what is buffered in the samples it hands the channel
    /// (<c>Voice_GetOutputData</c>, engine.dll 11191711 <c>FUN_1800590b0</c>: each 16-bit sample × <c>1 − i / (n − 1)</c>,
    /// <c>n</c> set by <c>Voice_Idle</c> <c>FUN_180059380</c>), so the fade is neither ramped by the channel's volume nor
    /// measured by the ducker, which reads the channel's volumes.
    /// </remarks>
    public bool SetVoiceFade(int voice, float fade)
    {
        using Lock.Scope held = Mutex.EnterScope();

        if (Find(voice) is not { } found)
        {
            return false;
        }

        found.Level.Fade = fade;

        return true;
    }

    /// <summary>The volumes a voice's channel holds and is moving to in each ear, as the last frame left them (B724).</summary>
    internal (SpeakerVolume Left, SpeakerVolume Right) VolumesOf(int voice) => (_byId[voice].Level.Left, _byId[voice].Level.Right);

    /// <summary>Re-pans one voice, as each frame's spatialisation does: both ears re-aimed at the gain held (B724).</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="leftPan">The left ear's share, from <see cref="SpeakerPan"/>.</param>
    /// <param name="rightPan">The right ear's share.</param>
    /// <returns>Whether that voice is still playing.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    public bool SetVoicePan(int voice, float leftPan, float rightPan)
    {
        using Lock.Scope held = Mutex.EnterScope();

        if (Find(voice) is not { } found)
        {
            return false;
        }

        found.Level.Pan = (leftPan, rightPan);
        found.Level.Aim();

        return true;
    }

    /// <summary>The handles of the voices held, finished or not, for an instrument.</summary>
    internal IReadOnlyCollection<int> Voices => _byId.Keys;

    /// <summary>What the paint multiplies a voice's two ears by, over all its buffers, 1 at full: its volumes, its fade and the duck.</summary>
    internal (float Left, float Right) GainsOf(int voice)
    {
        Voice found = _byId[voice];

        return (Scaled(found.Level.Left), Scaled(found.Level.Right));

        float Scaled(SpeakerVolume ear) => Math.Max(0f, ear.Current / 255f * found.Level.Fade * DuckFor(found));
    }

    /// <summary>The louder of a voice's two gains.</summary>
    internal float GainOf(int voice)
    {
        (float left, float right) = GainsOf(voice);

        return Math.Max(left, right);
    }

    /// <summary>Re-gains one voice, as the engine's mixer gains one channel (B545).</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="gain">The gain.</param>
    /// <returns>Whether that voice is still playing.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    public bool SetVoiceGain(int voice, float gain)
    {
        using Lock.Scope held = Mutex.EnterScope();

        return Find(voice) is { } found && Regain(found, gain);
    }

    /// <summary>Changes one voice's rate, as `S_AlterChannel` changes one channel's pitch.</summary>
    /// <param name="voice">The handle <see cref="Play"/> returned.</param>
    /// <param name="pitch">The rate, 1 unshifted.</param>
    /// <returns>Whether that voice is still playing.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    public bool SetVoicePitch(int voice, float pitch)
    {
        using Lock.Scope held = Mutex.EnterScope();

        if (Find(voice) is not { } found)
        {
            return false;
        }

        found.Source.Pitch = pitch;
        return true;
    }

    /// <summary>The next free handle: never 0, which means "nothing started", and never one still sounding after a wrap.</summary>
    private int NextVoice()
    {
        int id;

        do
        {
            id = _nextVoice;
            _nextVoice = _nextVoice == int.MaxValue ? 1 : _nextVoice + 1;
        }
        while (_byId.ContainsKey(id));

        return id;
    }

    /// <summary>A voice still sounding, or null; one that has finished is reaped here, so "alive" means audible.</summary>
    /// <remarks>
    /// A finished source stays in <see cref="_playing"/> until <see cref="Reclaim"/>, and answering for it would make an
    /// `SND_CHANGE_VOL` on ended music alter nothing instead of starting it, as `S_AlterChannel` matching nothing does.
    /// </remarks>
    private Voice? Find(int voice)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (!_byId.TryGetValue(voice, out Voice found))
        {
            return null;
        }

        if (IsPlaying(found))
        {
            return found;
        }

        Free(_playing.IndexOf(found));

        return null;
    }

    /// <summary>
    /// Whether every static channel is taken: by <c>CHAN_STATIC</c> and soundscape voices that have not ended. One found
    /// ended is freed on the way.
    /// </summary>
    /// <remarks>
    /// **One found ended is freed here** (B935): `S_StartStaticSound` (FUN_18002f4c0) takes the first channel from 0x40
    /// whose sfx is null, and a channel whose sound has played out is null by then — *interpolated*: the paint's free of a
    /// finished channel is not read at an address here, only its delayed free (`Mix`, `0x180040ae0`).
    /// </remarks>
    private bool StaticChannelsFull()
    {
        int held = 0;

        foreach (Voice voice in _playing)
        {
            if (!IsDynamic(voice.Entity, voice.Channel))
            {
                held++;
            }
        }

        if (held < StaticChannels)
        {
            return false;
        }

        int taken = 0;

        for (int index = _playing.Count - 1; index >= 0; index--)
        {
            Voice voice = _playing[index];

            if (IsDynamic(voice.Entity, voice.Channel))
            {
                continue;
            }

            if (IsPlaying(voice))
            {
                taken++;
            }
            else
            {
                Free(index);
            }
        }

        return taken >= StaticChannels;
    }

    /// <summary>Whether a voice is still a channel: playing, standing or not yet started. A stream is until it is silenced (`PlayStream`).</summary>
    private static bool IsPlaying(Voice voice) => !voice.Source.Ended;

    /// <summary>Re-attenuates a sound that is already playing.</summary>
    /// <param name="entity">The entity the sound belongs to.</param>
    /// <param name="channel">The channel it is playing on.</param>
    /// <param name="gain">Valve's distance attenuation for the listener's current position.</param>
    /// <returns>Whether a voice was found and updated.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    /// <remarks>
    /// **This is what makes a loop follow the listener, and its absence is what B169 was.** A sound
    /// is spatialised once when it starts, which is correct for a one-shot lasting under a second
    /// and useless for ambience meant to run for a whole match: the owner reported the map's hums
    /// as inaudible, and the reason was that each one kept whatever gain the camera's position
    /// implied at the instant it began.
    ///
    /// **The gain only; the pan is <see cref="SetVoicePan"/>'s**, by handle (B724). A voice gained by
    /// key here keeps the pan it started with.
    /// </remarks>
    public bool SetGain(int entity, int channel, float gain)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool found = false;

        foreach (Voice voice in _playing)
        {
            if (voice.Entity != entity || voice.Channel != channel)
            {
                continue;
            }

            _ = Regain(voice, gain);
            found = true;
        }

        return found;
    }

    /// <summary>Changes a playing sound's rate — `SND_CHANGE_PITCH`, which `S_AlterChannel` applies in place.</summary>
    /// <param name="entity">The entity the sound belongs to.</param>
    /// <param name="channel">The channel it is playing on.</param>
    /// <param name="pitch">The rate, 1 unshifted.</param>
    /// <returns>Whether a voice was found and updated.</returns>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    public bool SetPitch(int entity, int channel, float pitch)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        bool found = false;

        foreach (Voice voice in _playing)
        {
            if (voice.Entity != entity || voice.Channel != channel)
            {
                continue;
            }

            voice.Source.Pitch = pitch;
            found = true;
        }

        return found;
    }

    /// <summary>Silences whatever an entity is playing on a channel.</summary>
    /// <param name="entity">The entity the sound belongs to.</param>
    /// <param name="channel">The channel, from <c>soundflags.h</c>.</param>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    /// <remarks>
    /// **This is <c>SND_STOP</c>, and dropping it is audible.** Measured on
    /// <c>movement-test-pov-cp_process</c>: 15 of its 89 sounds are stops, and they name exactly
    /// the looping ones — <c>doors/door_metal_rusty_move</c> five times against eight starts,
    /// <c>metal_box_scrape_rough_loop</c> four, <c>)ambient/machine_hum</c> six. Those loops are
    /// meant to end when the door stops moving; unstopped they run the length of their file.
    ///
    /// **CHAN_AUTO cannot be stopped BY KEY, and that is Valve's design, not a gap here.** The
    /// engine picked the channel, so no entity/channel key names it afterwards. A stop by NAME
    /// still reaches it (the <see cref="IAudioSink"/> `Silence` overload taking a sample, which has
    /// no such guard), as the engine's patch shutdown stops by name (`soundenvelope.cpp:477-491`).
    /// </remarks>
    public void Stop(int entity, int channel)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (channel == AutoChannel)
        {
            return;
        }

        for (int index = _playing.Count - 1; index >= 0; index--)
        {
            Voice voice = _playing[index];

            if (voice.Entity != entity || voice.Channel != channel)
            {
                continue;
            }

            Free(index);
        }
    }

    /// <summary>Frees anything that has finished playing.</summary>
    /// <returns>How many sounds were reclaimed.</returns>
    /// <remarks>
    /// **Called by the owner rather than on a timer.** A viewer already has a frame loop and that is the natural place; a sound that finishes
    /// between calls simply stays allocated until the next one, which costs a handle and not a
    /// glitch.
    /// </remarks>
    public int Reclaim()
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        Mix();

        int freed = 0;

        for (int index = _playing.Count - 1; index >= 0; index--)
        {
            if (IsPlaying(_playing[index]))
            {
                continue;
            }

            Free(index);
            freed++;
        }

        return freed;
    }

    /// <summary>Stops everything at once, for a seek or a pause.</summary>
    /// <exception cref="ObjectDisposedException">The output has been disposed.</exception>
    /// <remarks>
    /// **A seek has to silence the world, not fade it.** Sounds are scheduled from the demo by
    /// tick, so after a jump the ones in flight belong to a moment the viewer is no longer at.
    /// Letting them finish would play the old place over the new one.
    /// </remarks>
    public void StopAll()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // A demo that opens or closes calls it outside a frame's sounds.
        lock (Mutex)
        {
            _playing.Clear();
            _byId.Clear();
            _startAt.Clear();
            _freeAt.Clear();
            Array.Clear(_slots);
            ClearPaint();
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// **Explicit, so this class keeps the surface it already had.** <see cref="IAudioSink"/> exists
    /// for callers that schedule sound without owning a device (B188); implementing it explicitly
    /// means no existing call site changes, the optional arguments on <see cref="Play"/> stay where
    /// callers expect them, and the interface can avoid CA1716's objection to a member named
    /// <c>Stop</c> without this class having to rename anything.
    /// </remarks>
    int IAudioSink.Play(
        SoundSample sample,
        float leftPan,
        float rightPan,
        float gain,
        float pitch,
        int entity,
        int channel) =>
        Play(sample, leftPan, rightPan, gain, pitch, entity, channel);

    /// <inheritdoc/>
    int IAudioSink.PlayAt(
        SoundSample sample,
        float leftPan,
        float rightPan,
        float gain,
        float pitch,
        int entity,
        int channel,
        SoundPlace place) =>
        Play(sample, leftPan, rightPan, gain, pitch, entity, channel, place);

    /// <inheritdoc/>
    void IAudioSink.MoveVoice(int voice, (float X, float Y, float Z) origin) => MoveVoice(voice, origin);

    /// <inheritdoc/>
    bool IAudioSink.HandsOutVoices => true;

    /// <inheritdoc/>
    bool IAudioSink.SetVoiceGain(int voice, float gain) => SetVoiceGain(voice, gain);

    /// <inheritdoc/>
    bool IAudioSink.SetVoicePitch(int voice, float pitch) => SetVoicePitch(voice, pitch);

    /// <inheritdoc/>
    bool IAudioSink.SetVoicePan(int voice, float leftPan, float rightPan) => SetVoicePan(voice, leftPan, rightPan);

    /// <inheritdoc/>
    bool IAudioSink.SetGain(int entity, int channel, float gain) => SetGain(entity, channel, gain);

    /// <inheritdoc/>
    bool IAudioSink.SetPitch(int entity, int channel, float pitch) => SetPitch(entity, channel, pitch);

    /// <inheritdoc/>
    void IAudioSink.Silence(int entity, int channel) => Stop(entity, channel);

    /// <inheritdoc/>
    int IAudioSink.Silence(int entity, int channel, SoundSample sample)
    {
        using Lock.Scope held = Mutex.EnterScope();
        ObjectDisposedException.ThrowIf(_disposed, this);

        // The first match in start order, and only it — `S_AlterChannel` returns after acting on one channel
        // (FUN_18002aa20: `if ((flags & 0x200) == 0) { result = 1; goto done; }` after the first hit).
        // A voice that has finished is no channel to the engine — its mixer freed it — so it is reaped here, not matched.
        for (int index = 0; index < _playing.Count;)
        {
            Voice voice = _playing[index];

            if (voice.Entity != entity || voice.Channel != channel || !voice.Plays(sample))
            {
                index++;
                continue;
            }

            bool playing = IsPlaying(voice);
            Free(index);

            if (playing)
            {
                return voice.Id;
            }
        }

        return 0;
    }

    /// <summary>Stops a voice and forgets its handle.</summary>
    private void Free(int index)
    {
        Voice voice = _playing[index];

        _playing.RemoveAt(index);
        _byId.Remove(voice.Id);
        _startAt.Remove(voice.Id);
        _freeAt.Remove(voice.Id);

        if (voice.Slot >= 0)
        {
            _slots[voice.Slot] = 0;
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// **Of the finished mix, before it is clipped**, where Quake's `S_TransferPaintBuffer`, which the closed engine descends
    /// from, scales the painted buffer by `volume` (interpolated lineage, not read). It covers sounds already playing.
    /// </remarks>
    public float MasterGain
    {
        get;
        set => field = value < 0f ? 0f : value;
    } = 1f;

    /// <inheritdoc/>
    void IAudioSink.SilenceAll()
    {
        using Lock.Scope held = Mutex.EnterScope();
        StopAll();
        Mixer?.Settle();

        // What the landing starts next keeps the limits of a room (B1051), so the rooms are found now and not at the frame's end.
        _roomEffect?.Land(_listener);
    }

    /// <inheritdoc/>
    int IAudioSink.Reclaim() => Reclaim();

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        lock (Mutex)
        {
            StopPainter();

            // The room is not this output's: the next one plays in it, and a movie's own is closed beside the speakers'.
            _roomEffect = null;
            StopAll();
            _speaker?.Dispose();
            _disposed = true;
        }
    }
}
