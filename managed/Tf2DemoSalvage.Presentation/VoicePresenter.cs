using System;
using System.Collections.Generic;
using System.Diagnostics;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Plays a demo's voice as the host hears it, through the engine's voice channels.</summary>
/// <remarks>
/// **The engine's state machine end to end** (finding 118, "Group C, voice: step 3, the ring"). Each pass runs
/// `_Host_RunFrame_Client`'s order over <see cref="VoiceChannels"/>: the mixer's read of every sounding channel since the
/// last pass (`Voice_GetOutputData`, engine.dll x64 `0x180057dc0`), which the channel's streaming sound plays; then each
/// packet the host read in the span (`CClientState::ProcessVoiceData`, `0x1801fa0d0`), decoded into its channel's ring
/// as it arrives; then `Voice_Idle` once (`0x180058090`), which starts a channel whose pad crossed zero and frees one the
/// mixer starved.
///
/// **The sound is <c>VoiceSE_StartChannel</c>'s** (<c>FUN_18005a670</c>): channel <c>8 + index</c>, volume 1, pitch 100; a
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
    /// <summary>The most mixer time one pass may advance, and how far ahead a start's first read is: <c>snd_mixahead</c>'s default, 0.1 s.</summary>
    private const double MostMixedPerPass = 0.1;

    /// <summary>The sound each channel plays, or null for none.</summary>
    private readonly Sounding?[] _sounds = new Sounding?[VoiceChannels.Channels];

    private readonly HashSet<int> _speaking = [];
    private readonly HashSet<int> _speakingAt = [];
    private IReadOnlyList<VoiceSpurt> _plan = [];
    private VoiceChannels? _channels;
    private short[] _read = [];

    /// <summary>The ordinal of the last `svc_VoiceInit` <see cref="Channels"/> has run, taken or refused, or -1 for none.</summary>
    private int _channelsInit = -1;

    private int? _lastTick;

    /// <summary>Whether the last pass's span was the host's; one that is after one that was not is a landing.</summary>
    private bool _covered;

    private double? _wallBefore;
    private double _mixed;

    /// <summary>The engine's five channel records, with their rings and decoders.</summary>
    internal VoiceChannels Channels => _channels ??= new VoiceChannels(Decoders);

    /// <summary>
    /// The demo's voice laid out by <see cref="VoicePlan"/>, for <see cref="SpeakingAt"/> alone: the played path is the
    /// records', which a new plan leaves as they are.
    /// </summary>
    public IReadOnlyList<VoiceSpurt> Plan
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

    /// <summary>Frames a decoder rejected so far, each played as silence, for the caller to log.</summary>
    public int RejectedFrames => _channels?.RejectedFrames ?? 0;

    /// <summary>
    /// `IsPlayerSpeaking` by entity: the speakers whose channel has started and is not freed — `Voice_Idle` reports
    /// `VoiceStatus( ent, 1 )` when the pad drains and 0 at the free (engine.dll 11191711 <c>FUN_180059380</c>,
    /// <c>FUN_180058bb0</c>). Not the pad: speaking starts with the sound (B549). A channel whose sound another start stole
    /// is freed, and stops speaking.
    /// </summary>
    /// <remarks>The live set, refreshed by each <see cref="Update"/>: a reader holds it for one frame.</remarks>
    public IReadOnlySet<int> Speaking => _speaking;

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

        double mixedBefore = _mixed;
        double mixedNow = MixerTime(now);
        float fade = Math.Max(1e-3f, EngineConVars.ByName("voice_fadeouttime").Number);
        VoiceChannels channels = Channels;

        if (!Enabled)
        {
            // `Voice_Idle` ends every channel, and the overdrive is unity. `ProcessVoiceData` drops what is read meanwhile,
            // so the span is passed, not left for a landing to replay.
            SilenceAll(output);
            channels.Clear();
            _lastTick = tick;
            _covered = true;
            output.VoiceIdle(Overdriving, 0, 0f, enabled: false);
            _speaking.Clear();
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

        if (landing || (covered && !_covered))
        {
            Land(output, heard, tick, fade, listener, right, viewEntity, speakerAt);
        }
        else
        {
            // The mixer's read since the last pass; then `CL_ReadPackets` hands on the span (last, tick]; then
            // `Voice_Idle` once. A paused frame's span is empty, and the mixer reads on.
            Mix(output, mixedBefore, mixedNow, fade);

            if (covered && heard is not null)
            {
                Hear(output, heard, last, tick);
            }

            Idle(output, frameTime, fade, listener, right, viewEntity, speakerAt);
        }

        _covered = covered;
        _lastTick = tick;
        output.VoiceIdle(Overdriving, channels.InUse, frameTime);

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
    /// A landing: every channel freed and its sound silenced, then the host's heard packets played at 1x from the first it
    /// holds to <paramref name="tick"/>, the mixer reading a tick's worth each frame, and a sound started for each channel
    /// sounding at the tick (D270, B928: the engine's state per frame comes from stepping it).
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

        if (heard is null)
        {
            return;
        }

        // Counted, not decoded, until the tick: only what the rings still hold reaches the device (`Settle`). Measured on
        // z1800 by the `voice-land` probe: decoding every packet in the host's window cost a jump up to 7.86 ms.
        channels.Deferred = true;

        try
        {
            Replay(output, heard, tick, fade);
        }
        finally
        {
            channels.Deferred = false;
        }

        // The sounds of the channels sounding at the tick, each starting with what the playthrough's device still holds:
        // the last `snd_mixahead` the replay read. Nothing more is read, so the ring is the playthrough's.
        long settling = Stopwatch.GetTimestamp();

        for (int channel = 0; channel < VoiceChannels.Channels; channel++)
        {
            if (channels.EntityOf(channel) >= 0)
            {
                short[] first = channels.Settle(channel, _leads[channel]);

                if (channels.HasStarted(channel) && first.Length > 0)
                {
                    Play(output, channel, first, listener, right, viewEntity, speakerAt);
                }
            }

            _leads[channel] = 0;
        }

        LastSettle = Stopwatch.GetElapsedTime(settling);
    }

    /// <summary>How long the last landing's settle took: its decode of what lands, the rest of it being the replay.</summary>
    public TimeSpan LastSettle { get; private set; }

    /// <summary>The landing's replay: the heard packets at 1x from the first the host holds to the tick, heard by nobody.</summary>
    private void Replay(IAudioSink output, HudHeard heard, int tick, float fade)
    {
        VoiceChannels channels = Channels;
        IReadOnlyList<SceneVoice> voice = heard.Voice;
        int next = 0;
        int frame = heard.CoveredAfter;

        while (true)
        {
            // Frames with no channel in use and no packet do nothing: skipped to the frame before the next packet.
            int upcoming = next < voice.Count && voice[next].Tick <= tick ? voice[next].Tick : int.MaxValue;

            if (channels.InUse == 0)
            {
                frame = Math.Max(frame, Math.Min(upcoming, tick) - 1);
            }

            if (frame >= tick)
            {
                // The inits read by the tick, the frame itself replayed or not.
                InitsReadBy(output, heard, tick);
                break;
            }

            frame++;
            ReadSilently(frame, fade);

            for (; next < voice.Count && voice[next].Tick <= frame; next++)
            {
                Add(output, heard, voice[next]);
            }

            if (frame == tick)
            {
                InitsReadBy(output, heard, tick);
            }

            // Heard by nobody: a free ends no sound, and a start takes its `snd_mixahead` read on its own frame, as playing
            // does, so a short spurt starves and frees on the playthrough's frame.
            foreach (VoiceChannelChange change in channels.Idle(Interval))
            {
                _leads[change.Channel] = 0;

                if (change.Started)
                {
                    int rate = channels.RateOf(change.Channel);
                    Lead(change.Channel, channels.Read(change.Channel, Scratch((int)(MostMixedPerPass * rate)), fade), rate);
                }
            }
        }
    }

    /// <summary>
    /// One replayed frame of the mixer's read of every started channel, heard by nobody: the whole samples a 1x clock of
    /// <see cref="Interval"/> a frame crosses, as <see cref="Mix"/> reads, so the replay does not drift from the playthrough.
    /// </summary>
    private void ReadSilently(int frame, float fade)
    {
        VoiceChannels channels = Channels;

        for (int channel = 0; channel < VoiceChannels.Channels; channel++)
        {
            if (channels.HasStarted(channel))
            {
                int rate = channels.RateOf(channel);
                int read = (int)(Math.Floor((double)frame * Interval * rate) - Math.Floor((double)(frame - 1) * Interval * rate));
                Lead(channel, channels.Read(channel, Scratch(read), fade), rate);
            }
        }
    }

    /// <summary>How many samples a landing's replay read from each channel since its start, to <c>snd_mixahead</c>'s worth.</summary>
    private readonly int[] _leads = new int[VoiceChannels.Channels];

    /// <summary>Counts what a replayed read took from a channel, to the last <c>snd_mixahead</c> of it.</summary>
    private void Lead(int channel, int read, int rate) =>
        _leads[channel] = Math.Min((int)(MostMixedPerPass * rate), _leads[channel] + read);

    /// <summary>
    /// The mixer's read of each channel whose sound plays (`Voice_GetOutputData`): its ring from mixer time
    /// <paramref name="from"/> to <paramref name="to"/>, in whole samples of the clock so no pass drifts, handed to the sound.
    /// A channel whose sound another start took is read by nobody, as the engine's mixer reads only the channels it paints.
    /// </summary>
    private void Mix(IAudioSink output, double from, double to, float fade)
    {
        VoiceChannels channels = Channels;

        for (int channel = 0; channel < VoiceChannels.Channels; channel++)
        {
            if (_sounds[channel] is not { } sounding)
            {
                continue;
            }

            int rate = channels.RateOf(channel);
            int read = (int)(Math.Floor(to * rate) - Math.Floor(from * rate));
            Span<short> samples = Scratch(read);
            _ = channels.Read(channel, samples, fade);

            if (!output.Feed(sounding.Voice, _read.AsMemory(0, read)) && output.HandsOutVoices)
            {
                // Its sound was stolen: the steal deletes the channel's mixer, whose release of `CAudioSourceVoice`
                // (engine.dll x64 `0x18005a520`, the last reference) runs its destructor (`0x18005a3d0`), which frees the
                // voice channel (`0x1800578c0`). Seen here at the next read rather than at the steal.
                _sounds[channel] = null;
                channels.Free(channel);
            }
        }
    }

    /// <summary>`CClientState::ProcessVoiceData` for each packet the host heard in <c>(last, tick]</c>, then the inits read by the tick.</summary>
    private void Hear(IAudioSink output, HudHeard heard, int last, int tick)
    {
        IReadOnlyList<SceneVoice> held = heard.Voice;
        int start = held.Count;
        while (start > 0 && held[start - 1].Tick > last)
        {
            start--;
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
        float fade,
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
                StartSound(output, change.Channel, fade, listener, right, viewEntity, speakerAt);
            }
        }
    }

    /// <summary>
    /// `VoiceSE_StartChannel`: the channel's streaming sound, its first samples the first paint's read, <c>snd_mixahead</c>
    /// ahead; a channel with nothing buffered is starved by that read, for the next `Voice_Idle` to free.
    /// </summary>
    private void StartSound(
        IAudioSink output,
        int slot,
        float fade,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt)
    {
        VoiceChannels channels = Channels;
        int rate = channels.RateOf(slot);
        int read = channels.Read(slot, Scratch((int)(MostMixedPerPass * rate)), fade);

        if (read == 0)
        {
            // A channel run of no samples — Steam Voice's silence records — held its channel through the pad, as the
            // engine's does, and the mixer's first read starves it: there is nothing to hand the device.
            return;
        }

        Play(output, slot, _read.AsSpan(0, read).ToArray(), listener, right, viewEntity, speakerAt);
    }

    /// <summary>The channel's streaming sound, starting with <paramref name="pcm"/>: spatialised and through the steal.</summary>
    private void Play(
        IAudioSink output,
        int slot,
        short[] pcm,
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
        int channel = VoiceChannels.EngineChannel(slot);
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

        if (voice == 0 && output.HandsOutVoices)
        {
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

        _sounds[slot] = new Sounding(voice, entity, channel, first);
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

    /// <summary>The scratch read buffer, at least <paramref name="samples"/> long, as a span of exactly that.</summary>
    private Span<short> Scratch(int samples)
    {
        samples = Math.Max(0, samples);

        if (_read.Length < samples)
        {
            _read = new short[samples];
        }

        return _read.AsSpan(0, samples);
    }

    /// <summary>
    /// Who a playthrough at normal speed hears speaking at <paramref name="tick"/> (D270): each spurt from its start until it
    /// plays out or a `Voice_Init` ends it, for a seek's HUD speaker list (group G moves this to the stepped records).
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The speakers; one set, reused by the next call.</returns>
    public IReadOnlySet<int> SpeakingAt(int tick)
    {
        _speakingAt.Clear();

        foreach (VoiceSpurt spurt in _plan)
        {
            if (spurt.StartTick > tick)
            {
                // In order of first packet, so a later one's start is later still give or take a pad: pads are one length.
                break;
            }

            if ((spurt.EndTick is not { } end || tick < end) && !PlaysOutBy(spurt, tick, Interval))
            {
                _speakingAt.Add(spurt.Entity);
            }
        }

        return _speakingAt;
    }

    /// <summary>Whether a spurt played from its start at normal speed has been read to its end by <paramref name="tick"/>.</summary>
    /// <param name="spurt">The spurt.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>True once the mixer has read everything it keeps.</returns>
    internal static bool PlaysOutBy(VoiceSpurt spurt, int tick, float interval) =>
        (tick - spurt.StartTick) * (double)interval >=
        (double)(VoicePlan.KeptOffset(spurt, spurt.Length) - VoicePlan.KeptOffset(spurt, 0)) / spurt.SampleRate;

    /// <summary>
    /// The mixer's clock: wall time, but advancing at most <see cref="MostMixedPerPass"/> a pass, so a long hitch — a map
    /// load — does not drain every ring at once.
    /// </summary>
    /// <remarks>
    /// **Interpolated, not read**: Source's mixer paints at most <c>snd_mixahead</c> ahead of the device and, after a stall,
    /// resumes from where the device is rather than painting the gap — Quake's <c>S_Update_</c> moves <c>paintedtime</c> up
    /// to <c>soundtime</c>. Listed in findings/31 as ours until <c>S_Update_</c> is read in TF2's engine.dll.
    /// </remarks>
    private double MixerTime(double wall)
    {
        if (_wallBefore is { } before)
        {
            _mixed += Math.Clamp(wall - before, 0d, MostMixedPerPass);
        }

        _wallBefore = wall;
        return _mixed;
    }

    /// <inheritdoc/>
    public void Dispose() => _channels?.Dispose();

    /// <summary>A channel's sound: the sink's handle, the entity and engine channel it plays on, and its first samples, which name it.</summary>
    private sealed record Sounding(int Voice, int Entity, int Channel, SoundSample First);
}
