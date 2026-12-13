using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Plays a demo's voice as the host hears it, through the engine's voice channels.</summary>
/// <remarks>
/// **The engine's state machine end to end** (finding 118, "Group C, voice: step 3, the ring"). The engine's frame is each
/// packet the host read (`CClientState::ProcessVoiceData`, `0x1801fa0d0`), decoded into its channel's ring as it arrives;
/// then `Voice_Idle` once (`0x180058090`), which starts a channel whose pad crossed zero and frees one the mixer starved;
/// then `S_Update`'s paints (<see cref="SoundPaint"/>), each reading every sounding channel at a pass rate
/// (`Voice_GetOutputData`, engine.dll x64 `0x180057dc0`), which the channel's streaming sound plays. A pass here runs that
/// cycle rotated: the paints first, on the wall time since the last pass, then the span's packets and `Voice_Idle`. Each
/// paint still reads what the previous frame's packets and `Voice_Idle` left, as the engine's does.
///
/// **The sound is <c>VoiceSE_StartChannel</c>'s** (<c>FUN_18005a670</c>): channel <see cref="VoiceChannels.EngineChannel"/>
/// (<c>index + 8</c>, or <c>index + 7</c> on the old client, decided once a demo as <see cref="OldClient"/>), volume 1, pitch 100; a
/// proximity channel at <c>SNDLVL_80dB</c> from the speaker, any other at <c>SNDLVL_60dB</c> with the VIEW entity as its
/// source — at the listener, centred and unattenuated.
///
/// **A landing — the first pass, a jump, a step back, or the first pass the host covers after one it did not — rebuilds
/// the channels by playing the host's heard packets at 1x from the first it holds** (D270: a seek draws the playthrough),
/// silently, then starts a sound for each channel sounding at the tick. The decoders are not host state: they cannot be
/// copied, so a channel assigned before the window the host holds is assigned again by its first packet inside it (group
/// G's open item, finding 118).
/// </remarks>
public sealed class VoicePresenter : IDisposable
{
    /// <summary>The sound each channel plays, or null for none.</summary>
    private readonly Sounding?[] _sounds = new Sounding?[VoiceChannels.Channels];

    private readonly HashSet<int> _speaking = [];
    private readonly HashSet<int> _speakingAt = [];
    private IReadOnlyList<VoiceSpeech> _plan = [];
    private VoiceChannels? _channels;
    private short[] _read = [];

    /// <summary>The ordinal of the last `svc_VoiceInit` <see cref="Channels"/> has run, taken or refused, or -1 for none.</summary>
    private int _channelsInit = -1;

    private int? _lastTick;

    /// <summary>Whether the last pass's span was the host's; one that is after one that was not is a landing.</summary>
    private bool _covered;

    /// <summary>The last tick voice was off for since the last jump, whose packets `ProcessVoiceData` dropped; null for none.</summary>
    private int? _offThrough;

    private double? _wallBefore;

    /// <summary>The mixer's paints on the played path, on the wall clock.</summary>
    private readonly SoundPaint _paint = new();

    private readonly List<int> _paints = [];

    /// <summary>The engine's five channel records, with their rings and decoders.</summary>
    internal VoiceChannels Channels => _channels ??= new VoiceChannels(Decoders);

    /// <summary>
    /// The demo's speakers laid out by <see cref="LaySpeakers"/>, for <see cref="SpeakingAt"/> alone: the played path is the
    /// records', which a new plan leaves as they are.
    /// </summary>
    public IReadOnlyList<VoiceSpeech> Plan
    {
        get => _plan;
        set => _plan = value ?? [];
    }

    /// <summary>
    /// `cl_voice_filter`, which `ProcessVoiceData` asks of each packet the host heard as it is handed on: a speaker whose
    /// name does not contain it (`strstr`, case-sensitive) is dropped before any channel is assigned.
    /// </summary>
    public string Filter { get; set; } = string.Empty;

    /// <summary>Makes a channel's decoder; null for the native one, a fake for a test.</summary>
    public Func<VoiceKind, IVoiceStreamDecoder>? Decoders { get; init; }

    /// <summary>
    /// The demo's seconds per tick: the pads count down by it and a landing steps by it. No default stands in for it: a
    /// pass before it is set throws, rather than padding by another demo's tick.
    /// </summary>
    public float Interval { get; set; }

    /// <summary>
    /// The tick the playthrough starts on, the demo's first: a landing replays the mixer's clock from here a frame a tick, so
    /// its device is where the playthrough's is (D270). No default stands in for it: a pass before it is set throws.
    /// </summary>
    public int? FirstTick { get; set; }

    /// <summary>
    /// Whether the demo plays on the 2011 client, whose mixer paints by end time (`0x1017afa0`), not today's by buffers:
    /// <see cref="IsOldClientsDemo"/>, decided once a demo, since the paint is the client build's and never switches. No
    /// default stands in for it: a pass before it is set throws.
    /// </summary>
    public bool? OldClient { get; set; }

    /// <summary>
    /// Whether a demo is the 2011 client's: recorded by it (protocol 1 to 23, <see cref="VoiceChannels.IsOldClient(int)"/>),
    /// or carrying any `vaudio_speex` init, which today's client cannot play and which follows the old client (D288).
    /// </summary>
    /// <param name="protocol">The demo's network protocol.</param>
    /// <param name="inits">Every voice init of the demo.</param>
    /// <returns>True for the 2011 client.</returns>
    public static bool IsOldClientsDemo(int protocol, IReadOnlyList<SceneVoiceInit> inits)
    {
        ArgumentNullException.ThrowIfNull(inits);
        bool old = VoiceChannels.IsOldClient(protocol);

        for (int index = 0; index < inits.Count && !old; index++)
        {
            old = VoiceChannels.IsSpeex(inits[index]);
        }

        return old;
    }

    private bool PaintsOld => OldClient.GetValueOrDefault();

    /// <summary>The mixer's clock on the played path, for a test to compare with a playthrough's.</summary>
    internal SoundPaint Paint => _paint;

    /// <summary><c>voice_scale</c>, read as each channel is assigned, as <c>Voice_AssignChannel</c> reads it.</summary>
    public float Scale { get; set; } = EngineConVars.ByName("voice_scale").Number;

    /// <summary>Whether the device is headphones (<see cref="SpeakerPan.IsHeadphones"/>), TF2's default (B724).</summary>
    public bool Headphones { get; set; } = true;

    /// <summary>The local player, `svc_ServerInfo`'s player slot + 1, whose voice channel another start's steal spares (B730).</summary>
    public int? LocalPlayer { get; set; }

    /// <summary>`voice_steal`, for the steal a voice channel's start may make (B730); null for its default.</summary>
    public int? VoiceSteal { get; set; }

    /// <summary>
    /// The channels the sound presenter re-spatialises every pass, which a proximity voice joins (B731); null for none.
    /// </summary>
    /// <remarks>
    /// `SND_Spatialize` (engine.dll FUN_180029440) re-pans and re-gains every channel every frame, a voice channel too: it
    /// follows its speaker, takes the speaker's model radius, and the view entity's rule. `ActiveLoops` does all three for
    /// every other channel, at the same `SoundGain.AtDistance` this start uses. A non-proximity voice's source is the view
    /// entity, at the ears, whose pan no turn changes.
    /// </remarks>
    public ActiveLoops? Loops { get; set; }

    /// <summary><c>voice_enable</c>: off, <c>ProcessVoiceData</c> drops every packet and <c>Voice_Idle</c> ends every channel.</summary>
    public bool Enabled { get; set; } = EngineConVars.ByName("voice_enable").Number != 0f;

    /// <summary><c>voice_overdrive</c> and <c>voice_overdrivefadetime</c> (B549).</summary>
    public VoiceOverdriving Overdriving { get; set; } = VoiceOverdriving.Engine;

    /// <summary>Why voice could not be decoded on this machine, for the caller to log; null when nothing was refused.</summary>
    public string? Failure => _channels?.Refusal;

    /// <summary>Frames a decoder rejected on the played path so far, each played as silence, for the caller to log.</summary>
    public int RejectedFrames { get; private set; }

    /// <summary>The packets the last landing's replay handed on, and how long the replay took, the sounds' start aside.</summary>
    public (int Packets, TimeSpan Replay) LastLanding { get; private set; }

    /// <summary>
    /// `IsPlayerSpeaking` by entity: the speakers whose channel has started and is not freed — `Voice_Idle` reports
    /// `VoiceStatus( ent, 1 )` when the pad drains and 0 at the free (engine.dll 11191711 <c>FUN_180059380</c>,
    /// <c>FUN_180058bb0</c>). Not the pad: speaking starts with the sound (B549). A channel whose sound another start stole
    /// is freed, and stops speaking.
    /// </summary>
    /// <remarks>
    /// The live set, refreshed by each <see cref="Update"/>: a reader holds it for one frame. While <see cref="Frozen"/> on one
    /// frame it is that frame's set, though the channels play on.
    /// </remarks>
    public IReadOnlySet<int> Speaking => _speaking;

    /// <summary>
    /// The viewer is paused: <see cref="Speaking"/>, which the HUD and the head labels draw, holds as it was (D279, above
    /// Valve: a paused frame is frozen). The voice itself plays on and drains as in TF2 (finding 118, round 2), and its
    /// channels are freed as they starve. Held only while the paused frame stays put: a pass on another tick, a jump, or
    /// a landing (a seek, a step, the host catching up) shows its own tick's speakers.
    /// </summary>
    public bool Frozen { get; set; }

    /// <summary>Silences every voice this started and starts over with no plan, for a demo about to be replaced.</summary>
    /// <param name="output">Where those voices went.</param>
    public void Withdraw(IAudioSink output)
    {
        ArgumentNullException.ThrowIfNull(output);
        SilenceAll(output);
        Plan = [];
        _speaking.Clear();
        _lastTick = null;
        _covered = false;
        _offThrough = null;
        RejectedFrames = 0;
        Channels.Reset();
        _channelsInit = -1;
    }

    /// <summary>Brings voice up to date for one pass.</summary>
    /// <param name="output">Where sound goes.</param>
    /// <param name="tick">The tick being played.</param>
    /// <param name="jumped">Whether playback skipped here.</param>
    /// <param name="listener">Where the ears are.</param>
    /// <param name="right">The listener's right vector.</param>
    /// <param name="now">Seconds on a wall clock, which is the mixer's.</param>
    /// <param name="viewEntity">The view entity, a non-proximity voice's source.</param>
    /// <param name="speakerAt">
    /// Where the client puts an entity's sound now and its model radius (`SoundPresenter.EntityOrigin`), or null; asked at
    /// each start, for the speaker or the view entity.
    /// </param>
    /// <param name="heard">
    /// What the host landed on <paramref name="tick"/> has read (`DemoHost.HudHeard`), or null for none. Its packets in the
    /// span since the last pass reach the channels; a span it does not hold has none.
    /// </param>
    public void Update(
        IAudioSink output,
        int tick,
        bool jumped,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        double now,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt,
        HudHeard? heard = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(speakerAt);

        if (Interval <= 0f)
        {
            throw new InvalidOperationException("VoicePresenter.Interval, the demo's seconds per tick, is set before the first pass.");
        }

        if (FirstTick is null)
        {
            throw new InvalidOperationException("VoicePresenter.FirstTick, the tick the playthrough starts on, is set before the first pass.");
        }

        if (OldClient is null)
        {
            throw new InvalidOperationException("VoicePresenter.OldClient, whether the demo plays on the 2011 client, is set before the first pass.");
        }

        // The wall clock is the mixer's: `S_Update` averages the real frame time, and the device plays on it.
        double wallFrame = _wallBefore is { } before ? Math.Max(0d, now - before) : 0d;
        _wallBefore = now;

        // A paused frame holds who is drawn speaking only while it is the same frame: a seek, a step back or a step on
        // while paused draws its own tick's speakers.
        bool holds = Frozen && !jumped && _lastTick == tick;
        float fade = Math.Max(1e-3f, EngineConVars.ByName("voice_fadeouttime").Number);
        VoiceChannels channels = Channels;

        if (!Enabled)
        {
            // `Voice_Idle` ends every channel, and the overdrive is unity. `ProcessVoiceData` drops what is read meanwhile,
            // so the span is passed, and a landing that follows on without a jump replays nothing read by it.
            SilenceAll(output);
            channels.Clear();

            // The mixer paints on, with no voice to read.
            Mix(output, _paint, wallFrame, fade);
            _lastTick = tick;
            _covered = true;
            _offThrough = tick;
            output.VoiceIdle(Overdriving, 0, 0f, enabled: false);

            if (!holds)
            {
                _speaking.Clear();
            }

            return;
        }

        // The host frame time `Voice_Idle` is passed: demo time, so a stall or a step back advances nothing — nor a jump,
        // which is one frame however far it moves. **Not the client's clock** (B880 review 14): the call at engine.dll x64
        // PE stamp 0x6AC41507, 0x1801a730e, passes `host_frametime` (0x1807571ac), which only `Host_FilterTime`
        // (0x1801a1920) writes, scaled and clamped with no `IsPaused` read, so a server pause runs it on.
        float frameTime = !jumped && _lastTick is { } previous && tick > previous ? (tick - previous) * Interval : 0f;
        int last = _lastTick ?? int.MinValue;
        bool landing = _lastTick is null || jumped || tick < last;
        bool covered = heard is not null && (landing || last >= heard.CoveredAfter);

        if (landing)
        {
            // A jump or a step back lands on the playthrough to the tick (D270), which heard the span voice was off for.
            _offThrough = null;
        }

        if (landing || (covered && !_covered))
        {
            Land(output, heard, tick, fade, listener, right, viewEntity, speakerAt);
            holds = false;
        }
        else
        {
            // Counted on the played path alone: a landing's replay decodes again what was counted when it played.
            int rejected = channels.RejectedFrames;
            Step(output, covered ? heard : null, last, tick, frameTime, _paint, wallFrame, fade, listener, right, viewEntity, speakerAt);
            RejectedFrames += channels.RejectedFrames - rejected;
        }

        _covered = covered;
        _lastTick = tick;
        output.VoiceIdle(Overdriving, channels.InUse, frameTime);

        if (holds)
        {
            return;
        }

        _speaking.Clear();
        for (int channel = 0; channel < VoiceChannels.Channels; channel++)
        {
            if (channels.HasStarted(channel))
            {
                _speaking.Add(channels.EntityOf(channel));
            }
        }
    }

    /// <summary>
    /// A landing: every channel freed and its sound silenced, then the playthrough replayed at 1x from
    /// <see cref="FirstTick"/> to <paramref name="tick"/>, the mixer painting every frame and the host's heard packets
    /// reaching the channels from the first it holds, the played path's mixer clock left where the replay's is, and a sound
    /// started for each channel sounding at the tick (D270, B928: the engine's state per frame comes from stepping it).
    /// </summary>
    private void Land(
        IAudioSink output,
        HudHeard? heard,
        int tick,
        float fade,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt)
    {
        SilenceAll(output);
        VoiceChannels channels = Channels;
        channels.Reset();
        _channelsInit = -1;

        // **The playthrough's own steps, frame by frame, into a device that keeps what it is handed** (B928: a state
        // machine is ported as one). Each frame is a pass at 1x from the playthrough's first: the mixer paints, the frame's
        // packets reach the channels, `Voice_Idle` starts and frees. Whatever the playthrough's steps do — the fade, the
        // pads of silence a read hands on, a short start, an overflow, a channel started on nothing — happens here by the
        // same code, and the mixer's clock ends where the playthrough's is (D270), to the sample.
        long replaying = Stopwatch.GetTimestamp();

        // The playthrough's own mixer, a frame a tick on the demo's clock; its first frame has none before it to time.
        SoundPaint paint = new();
        Tape tape = new(paint);
        ActiveLoops? loops = Loops;
        Loops = null;
        int handedOn = _handedOn;
        IReadOnlyList<SceneVoice> voice = heard?.Voice ?? [];
        int first = FirstTick.GetValueOrDefault();
        int heardFrom = Math.Max(heard?.CoveredAfter ?? int.MaxValue, _offThrough ?? int.MinValue);
        int next = 0;

        try
        {
            for (int frame = first; frame <= tick; frame++)
            {
                double wall = frame == first ? 0d : Interval;

                while (next < voice.Count && voice[next].Tick < frame)
                {
                    next++;
                }

                bool packet = next < voice.Count && voice[next].Tick == frame;

                if (heard is null || frame <= heardFrom || (channels.InUse == 0 && !packet))
                {
                    // Nothing to read and nothing heard: the mixer paints, and the inits read by the frame run.
                    paint.Update((float)wall, wall, MixAhead, PaintsOld, _paints);
                    if (heard is not null)
                    {
                        InitsReadBy(tape, heard, frame);
                    }
                }
                else
                {
                    Step(tape, heard, frame - 1, frame, Interval, paint, wall, fade, listener, right, viewEntity, speakerAt);
                }
            }
        }
        finally
        {
            Loops = loops;
        }

        _paint.CopyFrom(paint);
        LastLanding = heard is null ? (0, TimeSpan.Zero) : (_handedOn - handedOn, Stopwatch.GetElapsedTime(replaying));

        // Each channel sounding at the tick starts with what the playthrough's device still holds: everything it was
        // handed after what it has played, which is what the mixer read since the start.
        for (int slot = 0; slot < VoiceChannels.Channels; slot++)
        {
            if (_sounds[slot] is { } taped)
            {
                _sounds[slot] = null;
                Play(output, slot, tape.Unplayed(taped.Voice), taped.Mixer, listener, right, viewEntity, speakerAt);
            }
        }
    }

    /// <summary>
    /// One pass: the mixer's paints of this frame (<paramref name="paint"/>, <paramref name="wallFrame"/> of its clock); then
    /// `CL_ReadPackets` hands on the span <c>(last, tick]</c> the host heard, null for one it does not cover; then
    /// `Voice_Idle` once. A paused frame's span is empty, and the mixer paints on.
    /// </summary>
    private void Step(
        IAudioSink output,
        HudHeard? heard,
        int last,
        int tick,
        float frameTime,
        SoundPaint paint,
        double wallFrame,
        float fade,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt)
    {
        Mix(output, paint, wallFrame, fade);

        if (heard is not null)
        {
            Hear(output, heard, last, tick);
        }

        Idle(output, frameTime, listener, right, viewEntity, speakerAt);
    }

    /// <summary>Packets handed on to the channels, for <see cref="LastLanding"/>.</summary>
    private int _handedOn;

    /// <summary>`snd_mixahead`, which `S_Update` paints ahead of the device.</summary>
    private static float MixAhead => EngineConVars.ByName("snd_mixahead").Number;

    /// <summary>
    /// One `S_Update`: the frame's paints (<see cref="SoundPaint"/>), each read from every channel whose sound plays
    /// (`Voice_GetOutputData`), handed to the sound. A paint asks a channel only from the pass at its own rate, so a
    /// channel at any other rate is never read, never starved, and `Voice_Idle` keeps it until a deinit (finding 118, "the
    /// mixer's bottom layer"). A channel whose sound another start took is read by nobody, as the engine's mixer reads only
    /// the channels it paints.
    /// </summary>
    private void Mix(IAudioSink output, SoundPaint paint, double wallFrame, float fade)
    {
        VoiceChannels channels = Channels;
        paint.Update((float)wallFrame, wallFrame, MixAhead, PaintsOld, _paints);
        long end = paint.Painted;

        for (int index = _paints.Count - 1; index >= 0; index--)
        {
            end -= _paints[index];
        }

        foreach (int painted in _paints)
        {
            end += painted;

            output.Painting(end - painted);

            for (int channel = 0; channel < VoiceChannels.Channels; channel++)
            {
                int rate = channels.RateOf(channel);

                if (_sounds[channel] is not { } sounding || !SoundPaint.Paints(rate))
                {
                    continue;
                }

                int read = sounding.Mixer.Paint(channels, channel, SoundPaint.PassSamples(rate, painted), fade, ref _read);

                if (!output.Feed(sounding.Voice, _read.AsMemory(0, read)) && output.HandsOutVoices)
                {
                    // Its sound was stolen: the steal deletes the channel's mixer, whose release of `CAudioSourceVoice`
                    // (engine.dll x64 `0x18005a520`, the last reference) runs its destructor (`0x18005a3d0`), which frees
                    // the voice channel (`0x1800578c0`). Seen here at the next read rather than at the steal.
                    _sounds[channel] = null;
                    channels.Free(channel);
                }
            }
        }
    }

    /// <summary>`CClientState::ProcessVoiceData` for each packet the host heard in <c>(last, tick]</c>, then the inits read by the tick.</summary>
    private void Hear(IAudioSink output, HudHeard heard, int last, int tick)
    {
        // The first packet read after `last`: the packets are in tick order.
        IReadOnlyList<SceneVoice> held = heard.Voice;
        int start = 0;
        int end = held.Count;
        while (start < end)
        {
            int middle = (start + end) >>> 1;

            if (held[middle].Tick > last)
            {
                end = middle;
            }
            else
            {
                start = middle + 1;
            }
        }

        for (int index = start; index < held.Count && held[index].Tick <= tick; index++)
        {
            Add(output, heard, held[index]);
        }

        // An init read after the span's last packet reaches the channels now, not with the next packet.
        InitsReadBy(output, heard, tick);
    }

    /// <summary>
    /// One packet as `ProcessVoiceData` hands it on: every `svc_VoiceInit` read before it, `cl_voice_filter`, then
    /// `Voice_GetChannel` / `Voice_AssignChannel` / `Voice_AddIncomingData` (<see cref="VoiceChannels.Add"/>).
    /// </summary>
    private void Add(IAudioSink output, HudHeard heard, SceneVoice packet)
    {
        InitsThrough(output, heard, packet.Init);
        _handedOn++;

        if (!VoiceChannels.Filtered(Filter, packet.Speaker))
        {
            _ = Channels.Add(packet.Entity, packet.Proximity, packet.Body, Scale);
        }
    }

    /// <summary>
    /// `CClientState::ProcessVoiceInit` (engine.dll x64 `0x1801fa2b0`) for each init up to <paramref name="ordinal"/> not yet
    /// run, in stream order: `Voice_Deinit` ends every channel and `Voice_Init` makes new decoders, or refuses an unknown
    /// codec and changes nothing (`0x180058700`).
    /// </summary>
    private void InitsThrough(IAudioSink output, HudHeard heard, int ordinal)
    {
        while (_channelsInit < ordinal && _channelsInit + 1 < heard.VoiceInits.Count)
        {
            if (Channels.Init(heard.VoiceInits[++_channelsInit]))
            {
                SilenceAll(output);
            }
        }
    }

    /// <summary>Runs every init read by <paramref name="tick"/>, the packets' order aside.</summary>
    private void InitsReadBy(IAudioSink output, HudHeard heard, int tick)
    {
        int ordinal = _channelsInit;
        while (ordinal + 1 < heard.VoiceInits.Count && heard.VoiceInits[ordinal + 1].Tick <= tick)
        {
            ordinal++;
        }

        InitsThrough(output, heard, ordinal);
    }

    /// <summary>`Voice_Idle` once: a channel whose pad crossed zero starts its sound, a starved one is freed and its sound ends.</summary>
    private void Idle(
        IAudioSink output,
        float frameTime,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt)
    {
        foreach (VoiceChannelChange change in Channels.Idle(frameTime))
        {
            if (!change.Started)
            {
                // The free (`0x1800578c0`) ends the channel's sound.
                Silence(output, change.Channel);
            }
            else
            {
                StartSound(output, change.Channel, listener, right, viewEntity, speakerAt);
            }
        }
    }

    /// <summary>
    /// `VoiceSE_StartChannel`: the channel's streaming sound, with no samples yet. `Voice_Idle` (`0x180058090`) starts it
    /// when the pad crosses zero whatever the ring holds, and the next paint of the mixer reads from it with every other
    /// sound (<see cref="Mix"/>). A channel with nothing buffered starts on nothing, and that read starves it for the next
    /// `Voice_Idle` to free. A ring at a rate no pass paints, 0 among them, is never read (finding 118, "the mixer's
    /// bottom layer").
    /// </summary>
    private void StartSound(
        IAudioSink output,
        int slot,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt) =>
        Play(output, slot, [], new VoiceMixer(), listener, right, viewEntity, speakerAt);

    /// <summary>The channel's streaming sound, starting with <paramref name="pcm"/>: spatialised and through the steal.</summary>
    private void Play(
        IAudioSink output,
        int slot,
        short[] pcm,
        VoiceMixer mixer,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt)
    {
        VoiceChannels channels = Channels;
        int rate = channels.RateOf(slot);
        bool proximity = channels.ProximityOf(slot);
        int speaker = channels.EntityOf(slot);

        // Proximity: SNDLVL_80dB from the speaker. Otherwise SNDLVL_60dB with the view entity as the source. **A proximity
        // start is spatialised as every later pass re-spatialises it** (B731): the speaker where the client puts it, with its
        // model radius, and the view entity's rule while the ears are its own (`ActiveLoops.ViewEntity`). A non-proximity
        // voice's source is the view entity, which `SND_Spatialize` asks for its model radius too (`soundsource != 0`).
        int entity = proximity ? speaker : viewEntity;
        (float X, float Y, float Z, float Radius) spatial = (listener.X, listener.Y, listener.Z, 0f);

        if (speakerAt(entity) is { } at)
        {
            spatial = proximity ? at : spatial with { Radius = at.Radius };
        }

        (float X, float Y, float Z) source = (spatial.X, spatial.Y, spatial.Z);
        int channel = VoiceChannels.EngineChannel(slot, PaintsOld);
        bool local = proximity ? Loops?.ViewEntity == entity : entity == viewEntity;
        int soundLevel = proximity ? 80 : 60;
        (float distance, float left, float rightGain) = SpeakerPan.Spatialize(
            source,
            listener,
            right,
            SpeakerPan.Mono(soundLevel, string.Empty, stereo: false, local),

            // An unnamed wave at soundlevel 80 or 60 is never dry, and a voice channel carries no `SND_SPEAKER`.
            SpeakerPan.Traits(entity, proximity ? Loops?.ViewEntity : viewEntity, dry: false, speaker: false),
            spatial.Radius,
            Headphones);

        // A voice channel's source is `CAudioSourceVoice`, whose IsVoiceSource is always true (engine.dll 0x180027340): it is
        // what the speech ducker listens for, and it is never ducked itself (B719). Its own copy: the sink matches a stop by it.
        SoundSample first = new(rate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = pcm, IsVoiceSource = true };

        // Through the channel steal as any dynamic start (B730): a voice channel is not CHAN_VOICE, so it can be taken,
        // except from the local player by another source.
        int voice = output.PlayStream(
            first,
            left,
            rightGain,
            SoundGain.AtDistance(soundLevel, distance),
            entity,
            channel,
            new SoundPlace(source, listener, LocalPlayer is { } player && entity == player, VoiceSteal));

        // `S_StartDynamicSound` (`0x18002dd10`) picks the channel (`FUN_18002a330`) before it loads the source and makes its
        // mixer (`FUN_18002c350`), and returns with neither when it gets none. A rate it does not expect is only a warning
        // ("*** Invalid sample rate"), so a rate-0 voice with a channel gets a mixer that no pass paints (`Mix`): the
        // device holds it, silent (`AudioOutput.Startable`), and `Voice_Idle` keeps it until a deinit.
        if (voice == 0 && output.HandsOutVoices)
        {
            // Any other refused start has no mixer, so nothing calls `Voice_GetOutputData` (`0x180057dc0`) on the
            // channel: it is never starved, and `Voice_Idle` keeps it, speaking, until a `Voice_Deinit`.
            return;
        }

        if (proximity)
        {
            Loops?.Track(
                new SceneSound(0, string.Empty, 0, entity, channel, 1f, soundLevel, 100, 0f, source.X, source.Y, source.Z),
                voice,
                stereo: false,
                spatial.Radius);
        }

        _sounds[slot] = new Sounding(voice, entity, channel, first, mixer);
    }

    /// <summary>Ends one channel's sound.</summary>
    private void Silence(IAudioSink output, int slot)
    {
        if (_sounds[slot] is { } sounding)
        {
            // The one voice this started, matched by its own sample, so nothing else on the channel stops (B545).
            _ = output.Silence(sounding.Entity, sounding.Channel, sounding.First);
            _sounds[slot] = null;
        }
    }

    private void SilenceAll(IAudioSink output)
    {
        for (int slot = 0; slot < VoiceChannels.Channels; slot++)
        {
            Silence(output, slot);
        }
    }

    /// <summary>
    /// Who a playthrough at normal speed hears speaking at <paramref name="tick"/> (D270), for a seek's HUD speaker list:
    /// the <see cref="Speaking"/> a pass at that tick would leave, from <see cref="Plan"/>.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The speakers; one set, reused by the next call.</returns>
    public IReadOnlySet<int> SpeakingAt(int tick)
    {
        _speakingAt.Clear();

        foreach (VoiceSpeech speech in _plan)
        {
            if (speech.StartTick > tick)
            {
                // In order of start.
                break;
            }

            if (tick < speech.EndTick)
            {
                _speakingAt.Add(speech.Entity);
            }
        }

        return _speakingAt;
    }

    /// <summary>
    /// The demo's speakers as a playthrough at 1x from its start has them (D270, B928: one state machine): this presenter's
    /// own passes, one a tick, over every packet the host would hear, into a device that takes every start. Who speaks
    /// depends only on what each packet writes to the ring and what the mixer reads, never on the samples, so the
    /// decoders write silence (<see cref="VoiceChannels.Counting"/>).
    /// </summary>
    /// <param name="inits">Every voice init of the demo, in stream order.</param>
    /// <param name="voice">Every voice packet of the demo, in stream order.</param>
    /// <param name="interval">The demo's seconds per tick.</param>
    /// <param name="firstTick">The tick the playthrough starts on (<see cref="FirstTick"/>).</param>
    /// <param name="protocol">The demo's network protocol (<see cref="IsOldClientsDemo"/>).</param>
    /// <param name="filter">`cl_voice_filter`.</param>
    /// <param name="cancel">Abandons the walk.</param>
    /// <param name="decoders">The decoders; <see cref="VoiceChannels.Counting"/> by default, a test's own to compare a run.</param>
    /// <returns>Each speaker's spans, in order of start, and the channels' refusal if any.</returns>
    public static VoiceSpeakers LaySpeakers(
        IReadOnlyList<SceneVoiceInit> inits,
        IReadOnlyList<SceneVoice> voice,
        float interval,
        int firstTick,
        int protocol,
        string filter = "",
        Func<VoiceKind, IVoiceStreamDecoder>? decoders = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(inits);
        ArgumentNullException.ThrowIfNull(voice);
        List<VoiceSpeech> speech = [];

        if (voice.Count == 0)
        {
            return new VoiceSpeakers(speech, null);
        }

        HudHeard heard = HudHeard.OfVoice(inits, voice);
        using VoicePresenter run = new()
        {
            Decoders = decoders ?? VoiceChannels.Counting,
            Interval = interval,
            FirstTick = firstTick,
            OldClient = IsOldClientsDemo(protocol, inits),
            Filter = filter,
            Enabled = true,
        };
        Tape tape = new(run._paint);
        Dictionary<int, int> since = [];
        List<int> ended = [];

        // After the last packet and the last init, a channel that will be freed is freed within the longest pad and the
        // time a full ring takes to drain at the slowest pass rate, 11025, plus the frame that sees it starve. One that is
        // never freed (a ring no pass paints, or a start the device refused, held until a deinit) ends the walk there.
        int lastEvent = Math.Max(voice[^1].Tick, inits.Count > 0 ? inits[^1].Tick : int.MinValue);
        double drain = Math.Max(VoiceChannels.PadSeconds, VoiceChannels.SpeexPadSeconds) + (VoiceChannels.BufferSamples / 11025d);
        int bound = lastEvent + (int)Math.Ceiling(drain / interval) + 2;

        // Every tick is a pass, as the playthrough's, from its own first pass, so the walk is the playthrough; it ends once no
        // channel is in use after the last packet and init. Its clock, `tick × interval` with the float interval widened, is
        // exact below 2^29 ticks (24 bits times 29), so each pass's difference is the interval a landing's replay passes.
        for (int tick = firstTick; tick <= bound && (tick <= lastEvent || run.Channels.InUse != 0); tick++)
        {
            cancel.ThrowIfCancellationRequested();
            run.Update(tape, tick, jumped: false, default, default, tick * (double)interval, 0, _ => null, heard);
            IReadOnlySet<int> speaking = run.Speaking;

            foreach (int entity in speaking)
            {
                since.TryAdd(entity, tick);
            }

            ended.Clear();
            foreach (KeyValuePair<int, int> open in since)
            {
                if (!speaking.Contains(open.Key))
                {
                    speech.Add(new VoiceSpeech(open.Key, open.Value, tick));
                    ended.Add(open.Key);
                }
            }

            foreach (int entity in ended)
            {
                since.Remove(entity);
            }
        }

        foreach (KeyValuePair<int, int> open in since)
        {
            speech.Add(new VoiceSpeech(open.Key, open.Value, int.MaxValue));
        }

        speech.Sort((a, b) => a.StartTick != b.StartTick ? a.StartTick.CompareTo(b.StartTick) : a.Entity.CompareTo(b.Entity));
        return new VoiceSpeakers(speech, run.Failure);
    }

    /// <inheritdoc/>
    public void Dispose() => _channels?.Dispose();

    /// <summary>
    /// A channel's sound: the sink's handle, the entity and engine channel it plays on, its first samples, which name it, and
    /// its mixer's reads.
    /// </summary>
    private sealed record Sounding(int Voice, int Entity, int Channel, SoundSample First, VoiceMixer Mixer);

    /// <summary>
    /// A landing's device, heard by nobody: it takes every start and keeps each voice's stream from the output sample its
    /// first paint began at, until the device has played it (<see cref="SoundPaint.Played"/>).
    /// </summary>
    /// <remarks>
    /// It refuses what the device refuses before weighing a channel (<see cref="AudioOutput.Startable"/>), and grants the
    /// rest: a refusal for want of a channel or a source, and a steal, come from the other sounds' starts, which the
    /// landing does not replay (finding 118, "step 3 review, round 3").
    /// </remarks>
    private sealed class Tape(SoundPaint paint) : IAudioSink
    {
        private readonly List<Stream> _held = [];
        private long _from;

        public float MasterGain { get; set; } = 1f;

        public bool HandsOutVoices => true;

        /// <summary>Why the last refused start played nothing: only ever what the device refuses before a channel.</summary>
        public StartRefusal Refusal { get; private set; }

        /// <summary>The first output sample the feeds that follow cover.</summary>
        public void Painting(long first) => _from = first;

        /// <summary>
        /// What the device holds of a voice and has not played: every source sample after the last one it has wholly
        /// played. A pass at the voice's rate paints each source sample over <c>44100 / rate</c> output samples
        /// (<see cref="SoundPaint.PassSamples"/>), in order from the voice's first paint, so the stream, not each paint, is
        /// cut: a read after the first starts one sample ahead of its own paint (`VoiceMixer`'s first read), and its
        /// first sample is played in the paint before.
        /// </summary>
        public short[] Unplayed(int voice)
        {
            Stream stream = _held[voice - 1];
            int skip = (int)Math.Min(stream.Samples.Count, Math.Max(0L, stream.WhollyPlayed(paint.Played) - stream.Dropped));
            return [.. stream.Samples.GetRange(skip, stream.Samples.Count - skip)];
        }

        public int PlayStream(SoundSample first, float leftPan, float rightPan, float gain, int entity, int channel, SoundPlace place)
        {
            if (!AudioOutput.Startable(first, stream: true))
            {
                Refusal = StartRefusal.Unplayable;
                return 0;
            }

            // A rate no pass paints is never fed, so its step is never asked for.
            _held.Add(new Stream(SoundPaint.OutputRate / (SoundPaint.Paints(first.SampleRate) ? first.SampleRate : SoundPaint.OutputRate)));
            return _held.Count;
        }

        public bool Feed(int voice, ReadOnlyMemory<short> samples)
        {
            Stream stream = _held[voice - 1];
            stream.First ??= _from;

            // What the device has wholly played is dropped from the front, so the stream holds about snd_mixahead.
            int played = (int)Math.Min(stream.Samples.Count, Math.Max(0L, stream.WhollyPlayed(paint.Played) - stream.Dropped));
            stream.Samples.RemoveRange(0, played);
            stream.Dropped += played;
            stream.Samples.AddRange(samples.Span);
            return true;
        }

        public int Play(SoundSample sample, float leftPan, float rightPan, float gain, float pitch, int entity, int channel) => 0;

        public bool SetGain(int entity, int channel, float gain) => false;

        public bool SetVoiceGain(int voice, float gain) => false;

        public bool SetVoicePitch(int voice, float pitch) => false;

        public bool SetPitch(int entity, int channel, float pitch) => false;

        public void SilenceAll()
        {
            // A voice silenced is never asked for again: what it kept is left to the collector.
        }

        public int Reclaim() => 0;

        public void Silence(int entity, int channel)
        {
            // As SilenceAll.
        }

        public int Silence(int entity, int channel, SoundSample sample) => 0;

        /// <summary>One voice's samples as fed, from its first paint's first output sample, less what was dropped.</summary>
        private sealed class Stream(long step)
        {
            /// <summary>The output sample the voice's first paint began at; null before its first feed.</summary>
            public long? First { get; set; }

            /// <summary>Source samples dropped from the front, wholly played.</summary>
            public long Dropped { get; set; }

            public List<short> Samples { get; } = [];

            /// <summary>The source samples the device has wholly played at output sample <paramref name="played"/>.</summary>
            public long WhollyPlayed(long played) => First is { } first ? Math.Max(0L, (played - first) / step) : 0L;
        }
    }
}
