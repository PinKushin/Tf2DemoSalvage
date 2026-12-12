using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Plays a demo's voice as playback reaches it, the way the engine's voice channels sound.</summary>
/// <remarks>
/// **The sound is <c>VoiceSE_StartChannel</c>'s** (engine.dll x64 <c>FUN_18005a670</c>): channel <c>8 + index</c>, volume 1,
/// pitch 100; a proximity channel at <c>SNDLVL_80dB</c> from the speaker, any other at <c>SNDLVL_60dB</c> with the VIEW
/// entity as its source — at the listener, centred and unattenuated.
///
/// **Timing follows the engine's buffer, which holds only what has arrived.** The pad drains on demo time, because
/// <c>Voice_Idle</c> is passed the host frame time, which demo playback scales; so a pause holds a pending start, and a
/// step that overshoots it starts part-way in, as the mixer would have. While the demo is stalled nothing arrives, so a
/// playing voice is silenced once the audio that HAD arrived has been played. After a jump, a step back, or a starve,
/// speech resumes at the next packet that arrives, behind a fresh pad and a fresh gain and decoder.
/// </remarks>
public sealed class VoicePresenter : IDisposable
{
    private readonly List<Pending> _pending = [];
    private readonly List<Playing> _playing = [];
    private readonly List<(VoiceSpurt Spurt, int NextPacket)> _starved = [];
    private IReadOnlyList<VoiceSpurt> _plan = [];
    private int _next;
    private int? _lastTick;

    /// <summary>The engine's five channel records, driven by what the landed host heard (D283 group C, voice step 2).</summary>
    private readonly VoiceChannels _channels = new();

    /// <summary>The ordinal of the last `svc_VoiceInit` <see cref="_channels"/> has run, taken or refused, or -1 for none.</summary>
    private int _channelsInit = -1;

    /// <summary>The init whose decoders are in force (the last `Voice_Init` took), or null after a deinit or before any.</summary>
    private SceneVoiceInit? _init;

    /// <summary>Whether the last pass's span was the host's, so the next one that is takes up the plan's holds.</summary>
    private bool _covered;

    /// <summary>Each plan packet by speaker and tick: the samples a channel's start renders (the sink takes whole runs).</summary>
    private readonly Dictionary<(int Entity, int Tick), (VoiceSpurt Spurt, int Packet)> _byArrival = [];

    /// <summary>The channel records, for a test.</summary>
    internal VoiceChannels Channels => _channels;

    /// <summary>The demo's voice, laid out by <see cref="VoicePlan"/>, in order of first packet; setting it starts over.</summary>
    public IReadOnlyList<VoiceSpurt> Plan
    {
        get => _plan;
        set
        {
            _plan = value ?? [];
            _pending.Clear();
            _playing.Clear();
            _starved.Clear();
            _speaking.Clear();
            ClearRenders();
            _next = 0;
            _lastTick = null;
            _channels.Clear();
            _channelsInit = -1;
            _init = null;
            _covered = false;
            _byArrival.Clear();

            foreach (VoiceSpurt spurt in _plan)
            {
                for (int packet = 0; packet < spurt.Packets.Count; packet++)
                {
                    _byArrival.TryAdd((spurt.Entity, spurt.Packets[packet].Tick), (spurt, packet));
                }
            }
        }
    }

    /// <summary>
    /// `cl_voice_filter`, which `ProcessVoiceData` asks of each packet the host heard as it is handed on: a speaker whose
    /// name does not contain it (`strstr`, case-sensitive) is dropped before any channel is assigned.
    /// </summary>
    public string Filter { get; set; } = string.Empty;

    /// <summary>Silences every voice this started, then drops the plan, for a plan about to be laid out again.</summary>
    /// <param name="output">Where those voices went.</param>
    public void Withdraw(IAudioSink output)
    {
        ArgumentNullException.ThrowIfNull(output);
        SilencePlaying(output);
        Plan = [];
    }

    /// <summary>Makes a fresh decoder per start; replaceable so a test needs no native library.</summary>
    public Func<VoiceKind, IVoiceStreamDecoder> Decoders { get; init; } = kind => new VoiceStreamDecoder(kind);

    /// <summary>Seconds per tick, for how far a step overshot a start.</summary>
    public float Interval { get; set; } = 0.015f;

    /// <summary><c>voice_scale</c>, read as each spurt starts, as <c>Voice_AssignChannel</c> reads it.</summary>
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
    /// follows its speaker (`GetSoundSpatialization` of the source), takes the speaker's model radius, and the view
    /// entity's rule. `ActiveLoops` does all three for every other channel, and its gain is the same `SoundGain.AtDistance`
    /// at the channel's soundlevel this start uses, so a proximity voice is followed there. A non-proximity voice's source
    /// is the view entity, at the ears, whose pan no turn changes.
    /// </remarks>
    public ActiveLoops? Loops { get; set; }

    /// <summary><c>voice_enable</c>: off, <c>ProcessVoiceData</c> drops every packet and <c>Voice_Idle</c> ends every channel.</summary>
    public bool Enabled { get; set; } = EngineConVars.ByName("voice_enable").Number != 0f;

    /// <summary>Brings voice up to date for one pass.</summary>
    /// <param name="output">Where sound goes.</param>
    /// <param name="tick">The tick being played.</param>
    /// <param name="jumped">Whether playback skipped here.</param>
    /// <param name="listener">Where the ears are.</param>
    /// <param name="right">The listener's right vector.</param>
    /// <param name="now">Seconds on a wall clock, which is the mixer's.</param>
    /// <param name="viewEntity">The view entity, a non-proximity voice's source.</param>
    /// <param name="speakerAt">
    /// Where the client puts an entity's sound now and its model radius (`SoundPresenter.EntityOrigin`, which every later
    /// pass follows too), or null; asked at each start, for the speaker or the view entity.
    /// </param>
    /// <param name="stopped">
    /// Whether a jump's reload already stopped every channel (`S_StopAllSounds`, B550). A skip ahead stops nothing, so its voices play on
    /// and are still followed.
    /// </param>
    /// <param name="heard">
    /// What the host landed on <paramref name="tick"/> has read (`DemoHost.HudHeard`), or null for none. While it still holds
    /// the span since the last pass, that span's packets drive the channels as they arrive; otherwise, and on a jump, the
    /// plan is played (group G's fallback).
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
        bool stopped = true,
        HudHeard? heard = null)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(speakerAt);

        now = MixerTime(now);
        _fadeSeconds = Math.Max(1e-3, EngineConVars.ByName("voice_fadeouttime").Number);

        if (!Enabled)
        {
            // `Voice_Idle` ends every channel; nothing queued survives (`Voice_Deinit`), and the overdrive is unity.
            SilencePlaying(output);
            _pending.Clear();
            _starved.Clear();
            _channels.Clear();
            Prune();
            _lastTick = null;
            output.VoiceIdle(Overdriving, 0, 0f, enabled: false);
            _speaking.Clear();
            return;
        }

        // The host frame time `Voice_Idle` is passed: demo time, so a stall or a step back advances nothing — nor a jump,
        // which is one frame however far it moves, not the span it skipped. **Not the client's clock** (B880 review 14):
        // the call at engine.dll x64 PE stamp 0x6AC41507, 0x1801a730e, passes `host_frametime` (0x1807571ac), which only
        // `Host_FilterTime` (0x1801a1920) writes, scaled and clamped with no `IsPaused` read, so a server pause runs it on.
        float frameTime = !jumped && _lastTick is { } previous && tick > previous ? (tick - previous) * Interval : 0f;
        bool host = false;
        bool covered = false;

        if (_lastTick is not { } last || jumped || tick < last)
        {
            if (!jumped)
            {
                // A step back the schedule did not call a jump: nothing silenced it yet.
                SilencePlaying(output);
                _playing.Clear();
            }
            else if (stopped)
            {
                _playing.Clear();
            }

            Resume(tick);
        }
        else
        {
            // `_Host_RunFrame_Client`'s order: the mixer's read since the last pass, then `CL_ReadPackets` hands on the span
            // (last, tick] (`ProcessVoiceData` per packet), then `Voice_Idle` once. A paused frame's span is empty, and the
            // mixer reads on. The records' per-frame half runs on every frame; only where the packets come from differs:
            // the host's while it covers the span, else the plan's (group G's fallback).
            HudHeard? span = heard is not null && last >= heard.CoveredAfter ? heard : null;
            covered = span is not null;
            StarveChannels(output, now);

            if (span is not null && !_covered)
            {
                // Into the host's cover from the plan: the records take up what the plan holds, as a resume does.
                InitsReadBy(output, span, last);
                HoldPlan();
            }

            if (span is not null)
            {
                host = true;
                Hear(output, span, last, tick, now);
            }
            else if (tick > last)
            {
                // The plan supplies the span: its starts hold their channels, then every packet reaches the records, as
                // `ProcessVoiceData` adds each one whichever path supplies the samples.
                Arrive(last, tick);
                HoldPlan();
                AddPlanned(last, tick, now);
                ReslotPlan();
            }

            IdleChannels(output, frameTime, tick, now);
            Starve(output, tick, now);
        }

        _covered = covered;
        EndDeinited(output, tick, covered);
        _lastTick = tick;

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            Pending due = _pending[i];

            if (due.AtTick > tick || !due.Sound.IsCompleted)
            {
                // Not due, or still decoding: a late decode starts part-way in, as the mixer would have read on.
                continue;
            }

            _pending.RemoveAt(i);

            if (!due.Sound.IsCompletedSuccessfully)
            {
                // Recorded for the caller's log rather than thrown on the frame; forgotten so a resume decodes it again.
                Failure = due.Sound.Exception?.GetBaseException().Message;
                Prune();
                continue;
            }

            int skip = (int)Math.Round((tick - due.AtTick) * (double)Interval * due.Spurt.SampleRate);
            Start(output, due, due.Sound.Result, skip, now, listener, right, viewEntity, speakerAt);
        }

        output.VoiceIdle(Overdriving, host ? _channels.InUse : Assigned(tick, now), frameTime);
        UpdateSpeaking(now);
    }

    /// <summary>
    /// `IsPlayerSpeaking` by entity: the speakers whose channel sounds now — `Voice_Idle` reports `VoiceStatus( ent, 1 )`
    /// when the pad drains and the sound starts, and the channel free reports 0 (engine.dll 11191711 <c>FUN_180059380</c>,
    /// <c>FUN_180058bb0</c>). Not the pad: speaking starts with the sound (B549).
    /// </summary>
    /// <remarks>
    /// The live set, refreshed by each <see cref="Update"/> and emptied by a new <see cref="Plan"/>: a reader holds it for
    /// one frame. A channel whose sound another start stole stays speaking, as `Voice_Idle` frees it only when its buffer
    /// runs dry, not when its sound stops.
    /// </remarks>
    public IReadOnlySet<int> Speaking => _speaking;

    private readonly HashSet<int> _speaking = [];

    private void UpdateSpeaking(double now)
    {
        _speaking.Clear();

        foreach (Playing playing in _playing)
        {
            if (Sounding(playing, now))
            {
                _speaking.Add(playing.Spurt.Entity);
            }
        }

        // And every channel the records started and have not freed (`VoiceStatus( ent, 1 )` to `( ent, 0 )`), a run with
        // no sound to play included; a held one is its plan voice's, counted above.
        for (int channel = 0; channel < VoicePlan.Channels; channel++)
        {
            if (_channels.HasStarted(channel) && !_channels.IsHeld(channel) && _channels.EntityOf(channel) >= 0)
            {
                _speaking.Add(_channels.EntityOf(channel));
            }
        }
    }

    /// <summary>Whether a started voice's buffer still holds samples the mixer has not read: until then its channel is in use.</summary>
    private static bool Sounding(Playing playing, double now)
    {
        double length = (double)(VoicePlan.KeptOffset(playing.Spurt, playing.Spurt.Length) -
            VoicePlan.KeptOffset(playing.Spurt, playing.FirstSample)) / playing.Spurt.SampleRate;

        return now - playing.StartedAt < length;
    }

    /// <summary>
    /// Ends every spurt whose <see cref="VoiceSpurt.EndTick"/> has come: <c>Voice_Init</c> calls <c>Voice_Deinit</c>
    /// (FUN_180057510) first, so a playing voice stops at once, what it had buffered unheard included, and a pad still
    /// draining never starts (B549 item 5). After the pass's arrivals and on every branch, so a pass that reads past an
    /// init, or a jump over one, ends what was before it. On a frame the host covers, a voice the records drive is ended by
    /// the init itself as it is read (<see cref="InitsThrough"/>), which also knows an init `Voice_Init` refused.
    /// </summary>
    private void EndDeinited(IAudioSink output, int tick, bool covered)
    {
        bool Ends(VoiceSpurt spurt, bool channeled) => spurt.EndTick <= tick && !(covered && channeled);
        bool ended = false;

        for (int i = _playing.Count - 1; i >= 0; i--)
        {
            Playing playing = _playing[i];

            if (Ends(playing.Spurt, playing.Channeled))
            {
                output.Silence(playing.Entity, playing.Channel, playing.Sample);
                _playing.RemoveAt(i);
                FreeHeld(playing.Slot, playing.Spurt.Entity);
            }
        }

        for (int i = _pending.Count - 1; i >= 0; i--)
        {
            Pending pending = _pending[i];

            if (Ends(pending.Spurt, pending.Channeled))
            {
                _pending.RemoveAt(i);
                FreeHeld(pending.Slot, pending.Spurt.Entity);
                ended = true;
            }
        }

        if (_starved.RemoveAll(starved => starved.Spurt.EndTick <= tick) > 0 || ended)
        {
            Prune();
        }
    }

    /// <summary><c>voice_overdrive</c> and <c>voice_overdrivefadetime</c> (B549).</summary>
    public VoiceOverdriving Overdriving { get; set; } = VoiceOverdriving.Engine;

    /// <summary>
    /// The voice channels in use, as <c>Voice_Idle</c> counts them for the overdrive (B549): assigned by an arrived packet,
    /// through the pad, until the buffer runs dry — a queued start whose packet has not arrived is not yet assigned, and a
    /// starved one is freed.
    /// </summary>
    private int Assigned(int tick, double now)
    {
        int assigned = 0;

        foreach (Pending pending in _pending)
        {
            if (pending.Spurt.Packets[pending.Packet].Tick <= tick)
            {
                assigned++;
            }
        }

        foreach (Playing playing in _playing)
        {
            if (Sounding(playing, now))
            {
                assigned++;
            }
        }

        return assigned;
    }

    /// <summary>The last decode that failed, for the caller to log; null when none has. Written from the decode's own thread too.</summary>
    public string? Failure
    {
        get => System.Threading.Volatile.Read(ref _failure);
        private set => System.Threading.Volatile.Write(ref _failure, value);
    }

    private string? _failure;

    /// <summary>Runs a start's decode; off the frame by default, inline for a test.</summary>
    public Func<Func<SoundSample>, Task<SoundSample>> Renderer { get; init; } = Task.Run;

    /// <summary>
    /// Queues a start and begins decoding it now, from the packet that assigns the channel, with a fresh decoder and gain —
    /// as <c>Voice_AssignChannel</c> resets both and reads <c>voice_scale</c> — off the frame, so the pad's lead hides it.
    /// </summary>
    /// <remarks>
    /// **A decode not finished when the pad drains starts late, part-way in.** The engine has no such case: it decodes
    /// each packet as it arrives (<c>Voice_AddIncomingData</c>), so by the pad's end the buffer holds what arrived, and the
    /// mixer reads from its start. Skipping what the mixer would have read since is the nearest match.
    /// A queued decode that nothing will play — superseded by a jump — is cancelled.
    /// </remarks>
    /// <param name="spurt">The plan's spurt holding the samples.</param>
    /// <param name="packet">The packet the channel was assigned at.</param>
    /// <param name="atTick">The tick it starts; <see cref="int.MaxValue"/> for a channel whose `Voice_Idle` start is to come.</param>
    /// <param name="slot">The voice channel <see cref="_channels"/> assigned, or -1 for the plan's own.</param>
    private void Queue(VoiceSpurt spurt, int packet, int atTick, int slot = -1)
    {
        // Keyed with the scale too: each start reads `voice_scale` afresh, as `Voice_AssignChannel` does.
        float scale = Scale;

        if (!_renders.TryGetValue((spurt, packet, scale), out Rendering? rendering))
        {
            Func<VoiceKind, IVoiceStreamDecoder> decoders = Decoders;
            // CA2000 is a false positive: ownership moves into `_renders`, and `Prune` cancels and disposes it.
#pragma warning disable CA2000
            System.Threading.CancellationTokenSource cancel = new();
#pragma warning restore CA2000
            System.Threading.CancellationToken token = cancel.Token;
            Task<SoundSample> sound;

            try
            {
                sound = Renderer(() => VoicePlan.Render(spurt, packet, 0, scale, decoders, token));
            }
            catch
            {
                // A renderer that throws before handing back a task leaves the source with nobody to dispose it.
                cancel.Dispose();
                throw;
            }

            // Observed even when nothing reaches its start, so a fault is reported rather than unobserved.
            _ = sound.ContinueWith(
                faulted => Failure = faulted.Exception?.GetBaseException().Message,
                System.Threading.CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted,
                TaskScheduler.Default);

            rendering = new Rendering(sound, cancel);
            _renders[(spurt, packet, scale)] = rendering;
        }

        _pending.Add(new Pending(spurt, packet, atTick, rendering.Sound, scale, slot < 0 ? spurt.Channel : slot, slot >= 0));
    }

    /// <summary>Cancels and drops the decodes nothing pending still needs; a started sound holds its own samples.</summary>
    private void Prune()
    {
        foreach ((VoiceSpurt, int, float) key in new List<(VoiceSpurt, int, float)>(_renders.Keys))
        {
            // A failed decode is kept, so a jump every frame does not decode a known-bad run again every frame; it holds no
            // samples, and goes with the plan.
            if (!_renders[key].Sound.IsFaulted && !_pending.Exists(pending =>
                ReferenceEquals(pending.Spurt, key.Item1) && pending.Packet == key.Item2 &&
                BitConverter.SingleToInt32Bits(pending.Scale) == BitConverter.SingleToInt32Bits(key.Item3)))
            {
                _renders[key].Cancel.Cancel();
                _renders[key].Cancel.Dispose();
                _renders.Remove(key);
            }
        }
    }

    private readonly Dictionary<(VoiceSpurt, int, float), Rendering> _renders = [];

    private sealed record Rendering(Task<SoundSample> Sound, System.Threading.CancellationTokenSource Cancel);

    /// <summary>Playback moved forward: packets in <c>(last, tick]</c> arrive.</summary>
    private void Arrive(int last, int tick)
    {
        while (_next < _plan.Count && _plan[_next].Packets[0].Tick <= tick)
        {
            VoiceSpurt spurt = _plan[_next++];

            if (spurt.Packets[0].Tick > last)
            {
                Queue(spurt, 0, spurt.StartTick);
            }
        }

        // A starved channel is assigned afresh by its next packet.
        for (int i = _starved.Count - 1; i >= 0; i--)
        {
            (VoiceSpurt spurt, int next) = _starved[i];
            VoiceSpurtPacket packet = spurt.Packets[next];

            if (packet.Tick <= last)
            {
                // It arrived on a frame the host covered, whose records took it.
                _starved.RemoveAt(i);
            }
            else if (packet.Tick <= tick)
            {
                _starved.RemoveAt(i);
                Queue(spurt, next, packet.Tick + spurt.PadTicks);
            }
        }
    }

    /// <summary>
    /// The mixer reads in real time and packets arrive in demo time: a voice that has played everything that has arrived is
    /// starved and ended (<c>Voice_Idle</c>), stalled or not — so slow playback stutters, as the engine's does.
    /// </summary>
    private void Starve(IAudioSink output, int tick, double now)
    {
        for (int i = _playing.Count - 1; i >= 0; i--)
        {
            Playing playing = _playing[i];

            if (playing.Channeled)
            {
                // The channel record's own starve (StarveChannels).
                continue;
            }

            int next = NextPacket(playing.Spurt, tick + 1);

            if (next < 0)
            {
                // Everything arrived; the sound plays out and ends of itself, and its channel with it.
                if (!Sounding(playing, now))
                {
                    // Played out: its channel goes once, and so does the voice, so a later record on the slot is not freed.
                    _playing.RemoveAt(i);
                    FreeHeld(playing.Slot, playing.Spurt.Entity);
                }

                continue;
            }

            // In samples the buffer kept: what it overwrote never reaches the mixer.
            double arrived = (double)(VoicePlan.KeptOffset(playing.Spurt, playing.Spurt.Packets[next].Offset) -
                VoicePlan.KeptOffset(playing.Spurt, playing.FirstSample)) / playing.Spurt.SampleRate;

            double left = arrived - (now - playing.StartedAt);

            // The mixer fades the last `voice_fadeouttime` of what is buffered (FUN_180057dc0): followed per voice as the
            // read closes on the end of what arrived, and lifted again if more arrives first. In the samples, so not through
            // the channel volume's ramp (B724).
            if (playing.Voice != 0 && left > 0d)
            {
                output.SetVoiceFade(playing.Voice, (float)Math.Min(1d, left / FadeSeconds));
            }

            if (left <= 0d)
            {
                output.Silence(playing.Entity, playing.Channel, playing.Sample);
                _playing.RemoveAt(i);
                _starved.Add((playing.Spurt, next));
                FreeHeld(playing.Slot, playing.Spurt.Entity);
            }
        }
    }

    /// <summary>Frees the channel record a plan voice held, once that voice has ended; a record the speaker holds otherwise is its own.</summary>
    private void FreeHeld(int slot, int entity)
    {
        if (_channels.IsHeld(slot) && _channels.EntityOf(slot) == entity &&
            !_pending.Exists(pending => pending.Slot == slot && pending.Spurt.Entity == entity) &&
            !_playing.Exists(other => other.Slot == slot && other.Spurt.Entity == entity))
        {
            _channels.Free(slot);
        }
    }

    /// <summary>
    /// The mixer's read of each channel record since the last pass (`Voice_GetOutputData`, engine.dll x64 `0x180057dc0`):
    /// a started channel whose ring is read empty is starved, for `Voice_Idle` to free unless a packet arrives first, with
    /// or without a sound playing it (<see cref="VoiceChannels.Drain"/>). The fade over the end of what arrived follows
    /// each sound, as <see cref="Starve"/>'s does.
    /// </summary>
    private void StarveChannels(IAudioSink output, double now)
    {
        foreach (Playing playing in _playing)
        {
            if (!playing.Channeled || playing.Voice == 0 || _channels.EntityOf(playing.Slot) != playing.Spurt.Entity)
            {
                continue;
            }

            double left = _channels.Left(playing.Slot, now);

            if (left > 0d)
            {
                output.SetVoiceFade(playing.Voice, (float)Math.Min(1d, left / FadeSeconds));
            }
        }

        _channels.Drain(now);
    }

    /// <summary>
    /// `CClientState::ProcessVoiceData` (engine.dll x64 `0x1801fa0d0`) for each packet the host heard in <c>(last, tick]</c>,
    /// in the order read: `cl_voice_filter`, then the init it arrived under, then `Voice_GetChannel` /
    /// `Voice_AssignChannel` / `Voice_AddIncomingData` (<see cref="VoiceChannels.Add"/>). A fresh assignment queues the
    /// channel's start for `Voice_Idle`; its samples are the plan's from that packet on, because the sink takes whole runs
    /// (finding 118, voice step 3).
    /// </summary>
    private void Hear(IAudioSink output, HudHeard heard, int last, int tick, double now)
    {
        IReadOnlyList<SceneVoice> held = heard.Voice;
        int start = held.Count;
        while (start > 0 && held[start - 1].Tick > last)
        {
            start--;
        }

        for (int index = start; index < held.Count && held[index].Tick <= tick; index++)
        {
            SceneVoice packet = held[index];

            // Every `svc_VoiceInit` read before this packet, whoever it is from: `ProcessVoiceInit` runs as each is read.
            InitsThrough(output, heard, packet.Init);

            if (VoicePlan.Filtered(Filter, packet.Speaker))
            {
                continue;
            }

            // `Voice_AssignChannel` runs before the decode, so a packet that decodes to nothing still holds a channel through
            // its pad, starts and is starved by the first read: added with no samples.
            VoiceFraming framing = VoiceDecoding.Frame(_init?.Codec, packet.Body.Span);
            (int slot, bool assigned) = _channels.Add(
                packet.Entity, framing.Samples, framing.SampleRate, VoicePlan.OutputRate(_init, framing.SampleRate), now);

            if (slot < 0 || framing.Kind == VoiceKind.None || !_byArrival.TryGetValue((packet.Entity, packet.Tick), out (VoiceSpurt Spurt, int Packet) planned) ||
                Sounds(planned.Spurt))
            {
                // Dropped; or no plan samples for it, held silent as the engine holds it and starved by what arrived; or the
                // run is already in hand.
                continue;
            }

            if (assigned)
            {
                Queue(planned.Spurt, planned.Packet, int.MaxValue, slot);
            }
            else if (planned.Packet == 0)
            {
                // ponytail: the plan opened a new run where this channel held on, so the sound in hand ends with the samples it
                // rendered; the new run starts at once rather than going unheard, its ring read from here. Goes with the
                // streaming source (step 3).
                _channels.Restart(slot, framing.Samples, now);

                // A start still waiting on the pad the restart just emptied would never be promoted.
                _pending.RemoveAll(pending => pending.Channeled && pending.Slot == slot && pending.AtTick == int.MaxValue);
                Queue(planned.Spurt, 0, tick, slot);
                Prune();
            }
        }

        // An init read after the span's last packet reaches the channels now, not with the next packet.
        InitsReadBy(output, heard, tick);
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
            SceneVoiceInit init = heard.VoiceInits[++_channelsInit];

            if (_channels.Init(init.Codec))
            {
                _init = init.Codec.Length > 0 ? init : null;
                EndChanneled(output, _ => true);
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

    /// <summary>Whether a run's start or sound is already in hand, on any channel.</summary>
    private bool Sounds(VoiceSpurt spurt) =>
        _pending.Exists(pending => ReferenceEquals(pending.Spurt, spurt)) ||
        _playing.Exists(playing => ReferenceEquals(playing.Spurt, spurt));

    /// <summary>`Voice_Idle` (engine.dll x64 `0x180058090`) once, after the frame's packets: starts a channel whose pad crossed zero, frees a starved one.</summary>
    private void IdleChannels(IAudioSink output, float frameTime, int tick, double now)
    {
        foreach (VoiceChannelChange change in _channels.Idle(frameTime, now))
        {
            if (change.Started)
            {
                for (int i = 0; i < _pending.Count; i++)
                {
                    if (_pending[i].Channeled && _pending[i].Slot == change.Channel && _pending[i].AtTick == int.MaxValue)
                    {
                        _pending[i] = _pending[i] with { AtTick = tick };
                    }
                }
            }
            else
            {
                // The free (`0x1800578c0`) ends the channel's sound.
                EndChanneled(output, slot => slot == change.Channel);
            }
        }
    }

    /// <summary>Ends the channel-driven voices and starts on the slots chosen.</summary>
    private void EndChanneled(IAudioSink output, Func<int, bool> slots)
    {
        for (int i = _playing.Count - 1; i >= 0; i--)
        {
            Playing playing = _playing[i];

            if (playing.Channeled && slots(playing.Slot))
            {
                output.Silence(playing.Entity, playing.Channel, playing.Sample);
                _playing.RemoveAt(i);
            }
        }

        if (_pending.RemoveAll(pending => pending.Channeled && slots(pending.Slot)) > 0)
        {
            Prune();
        }
    }

    /// <summary>Queues every spurt with packets still to arrive at or after the tick, from the next one, behind a fresh pad.</summary>
    private void Resume(int tick)
    {
        _pending.Clear();
        _starved.Clear();
        _next = 0;

        while (_next < _plan.Count && _plan[_next].Packets[0].Tick <= tick)
        {
            VoiceSpurt spurt = _plan[_next++];

            // A spurt still playing across a skip ahead goes on as it is (B550): queued again, it would start a second voice.
            if (spurt.EndTick <= tick || _playing.Exists(playing => ReferenceEquals(playing.Spurt, spurt)))
            {
                continue;
            }

            // **The playthrough's channel at this tick** (D270, above Valve; B876 review 10, GLM F1): the plan's spurt is the
            // channel playing at normal speed assigns at its start and plays out (`VoicePlan.Build` closes a channel where it
            // drains, so one spurt never starves in time), so a jump into it starts it part-way in, or waits out its pad —
            // the voice heard, the HUD's speaker and the head label the playthrough's, not a fresh start at the next packet as
            // `demo_gototick`'s reload leaves them. One already played out is left alone: nothing decodes it again.
            if (PlaysOutBy(spurt, tick, Interval))
            {
                continue;
            }

            Queue(spurt, 0, spurt.StartTick);
        }

        // A voice the records drove before the skip goes on as the plan's. The inits are run again from the first at the next
        // host frame (`InitsReadBy`), so a jump back across one has the codec in force at the tick, not the later one.
        _channels.Clear();
        _channelsInit = -1;
        _init = null;
        for (int i = 0; i < _playing.Count; i++)
        {
            _playing[i] = _playing[i] with { Channeled = false };
        }

        HoldPlan();
        Prune();
    }

    /// <summary>
    /// The channel records the playthrough holds (group G's fallback): each plan voice kept or queued holds its channel, so
    /// its speaker's next packet the host hears lands on it rather than on a second channel. A record already in use is
    /// left to its own speaker.
    /// </summary>
    private void HoldPlan()
    {
        foreach (Playing playing in _playing)
        {
            if (!playing.Channeled)
            {
                _channels.Hold(playing.Slot, playing.Spurt.Entity);
            }
        }

        foreach (Pending pending in _pending)
        {
            if (!pending.Channeled)
            {
                _channels.Hold(pending.Slot, pending.Spurt.Entity);
            }
        }
    }

    /// <summary>
    /// A plan start whose channel the records gave another speaker takes the channel they gave its own (the `Add` of its
    /// packet), so it does not start on the other's engine channel and cut it.
    /// </summary>
    private void ReslotPlan()
    {
        for (int i = 0; i < _pending.Count; i++)
        {
            Pending pending = _pending[i];
            int own = _channels.ChannelOf(pending.Spurt.Entity);

            if (!pending.Channeled && own >= 0 && _channels.EntityOf(pending.Slot) != pending.Spurt.Entity)
            {
                _pending[i] = pending with { Slot = own };
            }
        }
    }

    /// <summary>The starts queued, for a test.</summary>
    internal int PendingCount => _pending.Count;

    /// <summary>
    /// Each plan packet in <c>(last, tick]</c>, in tick order, into the records (`Voice_AddIncomingData`), for a span the host
    /// does not cover. Only the packets the plan framed and kept: a packet the plan refused is not in it.
    /// </summary>
    private void AddPlanned(int last, int tick, double now)
    {
        _planned.Clear();

        // ponytail: walks every spurt begun so far, each frame the host does not cover; a cursor of live spurts if that shows.
        for (int i = 0; i < _next; i++)
        {
            VoiceSpurt spurt = _plan[i];

            if (spurt.Packets[^1].Tick <= last)
            {
                continue;
            }

            foreach (VoiceSpurtPacket packet in spurt.Packets)
            {
                if (packet.Tick > last && packet.Tick <= tick)
                {
                    _planned.Add((packet.Tick, spurt, packet.Samples));
                }
            }
        }

        // Stable, so packets of one tick keep the plan's order.
        foreach ((int _, VoiceSpurt spurt, int samples) in _planned.OrderBy(packet => packet.Tick))
        {
            _channels.Add(spurt.Entity, samples, spurt.SampleRate, spurt.OutputRate, now);
        }
    }

    private readonly List<(int Tick, VoiceSpurt Spurt, int Samples)> _planned = [];

    /// <summary>
    /// Who a playthrough at normal speed hears speaking at <paramref name="tick"/> (D270): each spurt from its start until it
    /// plays out or a `Voice_Init` ends it — the plan's channels, which never starve in time — for a seek's HUD speaker list.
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

    private readonly HashSet<int> _speakingAt = [];

    /// <summary>Whether a spurt played from its start at normal speed has been read to its end by <paramref name="tick"/>.</summary>
    /// <param name="spurt">The spurt.</param>
    /// <param name="tick">The tick.</param>
    /// <param name="interval">Seconds per tick.</param>
    /// <returns>True once the mixer has read everything it keeps.</returns>
    internal static bool PlaysOutBy(VoiceSpurt spurt, int tick, float interval) =>
        (tick - spurt.StartTick) * (double)interval >=
        (double)(VoicePlan.KeptOffset(spurt, spurt.Length) - VoicePlan.KeptOffset(spurt, 0)) / spurt.SampleRate;

    /// <summary>The first packet arriving at or after a tick, or -1.</summary>
    private static int NextPacket(VoiceSpurt spurt, int tick)
    {
        for (int i = 0; i < spurt.Packets.Count; i++)
        {
            if (spurt.Packets[i].Tick >= tick)
            {
                return i;
            }
        }

        return -1;
    }

    private void SilencePlaying(IAudioSink output)
    {
        foreach (Playing playing in _playing)
        {
            // The one voice this started, matched by its own sample, so nothing else on the channel stops (B545).
            output.Silence(playing.Entity, playing.Channel, playing.Sample);
        }

        _playing.Clear();
    }

    private void Start(
        IAudioSink output,
        Pending due,
        SoundSample rendered,
        int skip,
        double now,
        (float X, float Y, float Z) listener,
        (float X, float Y, float Z) right,
        int viewEntity,
        Func<int, (float X, float Y, float Z, float Radius)?> speakerAt)
    {
        VoiceSpurt spurt = due.Spurt;

        // Proximity: SNDLVL_80dB from the speaker. Otherwise SNDLVL_60dB with the view entity as the source.
        // **A proximity start is spatialised as every later pass re-spatialises it** (B731): the speaker where the client
        // puts it, with its model radius, and the view entity's rule while the ears are its own (`ActiveLoops.ViewEntity`),
        // so the first pan and gain are the ones `ActiveLoops` keeps.
        // A non-proximity voice's source is the view entity, which `SND_Spatialize` asks for its model radius too
        // (`soundsource != 0`); inside it, 12 units ahead, the view entity's sound is mono, 0.9 in each ear.
        int entity = spurt.Proximity ? spurt.Entity : viewEntity;
        (float X, float Y, float Z, float Radius) spatial = (listener.X, listener.Y, listener.Z, 0f);

        if (speakerAt(entity) is { } at)
        {
            spatial = spurt.Proximity ? at : spatial with { Radius = at.Radius };
        }
        (float X, float Y, float Z) source = (spatial.X, spatial.Y, spatial.Z);
        int channel = VoicePlan.EngineChannel(due.Slot);
        bool local = spurt.Proximity ? Loops?.ViewEntity == entity : entity == viewEntity;

        // A voice channel's wave is mono and unnamed, at a soundlevel of 80 or 60.
        int soundLevel = spurt.Proximity ? 80 : 60;
        (float distance, float left, float rightGain) = SpeakerPan.Spatialize(
            source,
            listener,
            right,
            SpeakerPan.Mono(soundLevel, string.Empty, stereo: false, local),

            // An unnamed wave at soundlevel 80 or 60 is never dry, and a voice channel carries no `SND_SPEAKER`.
            SpeakerPan.Traits(entity, spurt.Proximity ? Loops?.ViewEntity : viewEntity, dry: false, speaker: false),
            spatial.Radius,
            Headphones);

        // Rendered from the packet the channel was assigned at; what the mixer had already read is sliced off.
        int from = Math.Min(skip, rendered.Samples.Length);
        // A voice channel's source is `CAudioSourceVoice`, whose IsVoiceSource is always true (engine.dll 0x180027340): it
        // is what the speech ducker listens for, and it is never ducked itself (B719).
        SoundSample sample = rendered with { Samples = rendered.Samples[from..], IsVoiceSource = true };

        if (sample.Samples.IsEmpty)
        {
            // A channel run of no samples — Steam Voice's silence records — held its channel through the pad, as the
            // engine's does, and the mixer's first read starves it: there is nothing to hand the device.
            return;
        }

        float gain = SoundGain.AtDistance(soundLevel, distance);
        // Through the channel steal as any dynamic start (B730): a voice channel is not CHAN_VOICE, so it can be taken,
        // except from the local player by another source; a non-proximity spurt plays from the view entity, at the ears.
        int voice = output.PlayAt(
            sample,
            left,
            rightGain,
            gain,
            1f,
            entity,
            channel,
            new SoundPlace(source, listener, LocalPlayer is { } player && entity == player, VoiceSteal));

        if (voice != 0 && spurt.Proximity)
        {
            Loops?.Track(
                new SceneSound(0, string.Empty, 0, entity, channel, 1f, soundLevel, 100, 0f, source.X, source.Y, source.Z),
                voice,
                stereo: false,
                spatial.Radius);
        }

        // A channel holds one spurt at a time, so whatever last played on it has ended.
        _playing.RemoveAll(playing => playing.Channel == channel);
        _playing.Add(new Playing(
            spurt, entity, channel, sample, now - ((double)skip / spurt.SampleRate), spurt.Packets[due.Packet].Offset, voice, due.Slot, due.Channeled));
        Prune();
    }

    /// <summary>A start to come: <c>Slot</c> is its voice channel, <c>Channeled</c> whether <see cref="_channels"/> assigned it rather than the plan.</summary>
    private readonly record struct Pending(VoiceSpurt Spurt, int Packet, int AtTick, Task<SoundSample> Sound, float Scale, int Slot, bool Channeled);

    /// <summary>A started voice: <c>Slot</c> is its voice channel, <c>Channeled</c> whether <see cref="_channels"/> assigned it rather than the plan.</summary>
    private readonly record struct Playing(
        VoiceSpurt Spurt, int Entity, int Channel, SoundSample Sample, double StartedAt, int FirstSample, int Voice, int Slot, bool Channeled);

    /// <summary><c>voice_fadeouttime</c>, the mixer's fade over the end of what is buffered, read once per pass.</summary>
    private double FadeSeconds => _fadeSeconds;

    private double _fadeSeconds = 0.1;

    /// <summary>The most mixer time one pass may advance: <c>snd_mixahead</c>'s default, 0.1 s.</summary>
    private const double MostMixedPerPass = 0.1;

    private double? _wallBefore;
    private double _mixed;

    /// <summary>
    /// The mixer's clock: wall time, but advancing at most <see cref="MostMixedPerPass"/> a pass, so a long hitch — a map
    /// load — does not drain every voice buffer at once.
    /// </summary>
    /// <remarks>
    /// **Interpolated, not read** (the binary was not available for this pass): Source's mixer paints at most
    /// <c>snd_mixahead</c> ahead of the device and, after a stall, resumes from where the device is rather than painting the
    /// gap — Quake's <c>S_Update_</c> moves <c>paintedtime</c> up to <c>soundtime</c> — so a voice channel's buffer is read
    /// only by what is painted. Listed in findings/31 as ours until <c>S_Update_</c> is read in TF2's engine.dll.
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
    public void Dispose() => ClearRenders();

    /// <summary>Cancels and drops every decode, failed ones included.</summary>
    private void ClearRenders()
    {
        foreach (Rendering rendering in _renders.Values)
        {
            rendering.Cancel.Cancel();
            rendering.Cancel.Dispose();
        }

        _renders.Clear();
    }
}
