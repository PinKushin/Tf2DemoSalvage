using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Audio;

/// <summary>What <see cref="VoiceChannels.Idle"/> did to one channel: started its sound, or freed it.</summary>
/// <param name="Channel">The voice channel, 0 to 4.</param>
/// <param name="Entity">Its speaker.</param>
/// <param name="Started">True for a start (the pad crossed zero), false for a free (the mixer starved it).</param>
public readonly record struct VoiceChannelChange(int Channel, int Entity, bool Started);

/// <summary>
/// The engine's five voice channel records, with their rings and decoders, driven as packets arrive, frames pass and the
/// mixer reads (D283 group C, voice step 3).
/// </summary>
/// <remarks>
/// Read from TF2's x64 engine.dll (finding 118, "Group C, voice"). Per packet, `CClientState::ProcessVoiceData`
/// (`0x1801fa0d0`) runs `Voice_GetChannel` (`0x180057a60`), `Voice_AssignChannel` (`0x180057350`) when the speaker holds
/// none, and `Voice_AddIncomingData` (`0x180056eb0`), which decodes the packet through the channel's decoder and its
/// `CAutoGain` into the ring: <see cref="Add"/>. Once a frame after the packets, `Voice_Idle` (`0x180058090`):
/// <see cref="Idle"/>. The mixer pulls the ring through `Voice_GetOutputData` (`0x180057dc0`): <see cref="Read"/>.
///
/// **The ring is at the codec's rate**, holding the samples 0xac44 bytes hold at the output rate (<see cref="Capacity"/>):
/// the engine resamples into it (`+0xac60`, `+0xac68`), and here the device resamples (findings/31, item 3).
/// </remarks>
public sealed class VoiceChannels : IDisposable
{
    /// <summary>Each channel's ring: 0xac44 bytes of 16-bit samples at the output rate (FUN_180002bb0).</summary>
    public const int BufferSamples = 0xac44 / 2;

    /// <summary>The engine's voice channels: <c>Voice_AddIncomingData</c> refuses an index above 4.</summary>
    public const int Channels = 5;

    /// <summary><c>CHAN_VOICE_BASE</c>: <c>VoiceSE_StartChannel</c> (FUN_18005a670) starts channel <c>index + 8</c>.</summary>
    public const int ChannelBase = 8;

    /// <summary>The default decoders, so the availability check is asked of the native ones only.</summary>
    private static readonly Func<VoiceKind, IVoiceStreamDecoder> Native = kind => new VoiceStreamDecoder(kind);

    private readonly Record[] _records = [new(), new(), new(), new(), new()];
    private readonly List<VoiceChannelChange> _changes = [];
    private readonly Func<VoiceKind, IVoiceStreamDecoder> _decoders;
    private short[] _decoded = [];
    private SceneVoiceInit? _init;

    /// <summary>The records, each making its decoders with <paramref name="decoders"/>.</summary>
    /// <param name="decoders">Makes a decoder for a kind; the native one by default, a fake for a test.</param>
    public VoiceChannels(Func<VoiceKind, IVoiceStreamDecoder>? decoders = null) => _decoders = decoders ?? Native;

    /// <summary>The <c>entchannel</c> a voice channel's sound plays on.</summary>
    /// <param name="channel">The voice channel index.</param>
    /// <returns><c>index + 8</c>.</returns>
    public static int EngineChannel(int channel) => ChannelBase + channel;

    /// <summary>The jitter pad, <c>clamp(voice_buffer_ms, 1, 5000) × 0.001</c> seconds (FUN_180057350).</summary>
    public static float PadSeconds => Math.Clamp(EngineConVars.ByName("voice_buffer_ms").Number, 1f, 5000f) * 0.001f;

    /// <summary>A channel's ring in samples at the codec's rate: 0xac44 bytes of 16-bit samples at the output rate.</summary>
    /// <param name="codecRate">The codec's rate.</param>
    /// <param name="outputRate">The output rate the init set, or 0 for the codec's own.</param>
    /// <returns>The samples it holds.</returns>
    public static int Capacity(int codecRate, int outputRate) =>
        (int)((long)BufferSamples * codecRate / (outputRate > 0 ? outputRate : Math.Max(1, codecRate)));

    /// <summary>
    /// The output rate <c>Voice_Init</c> (FUN_180058700) sets: 44100 for <c>steam</c> with no rate, otherwise the rate
    /// the init carried. With neither, the codec's own rate — ours, since such an init sends none to read.
    /// </summary>
    /// <param name="init">The init in force.</param>
    /// <param name="codecRate">The codec's decode rate.</param>
    /// <returns>Samples per second.</returns>
    public static int OutputRate(SceneVoiceInit? init, int codecRate) =>
        init switch
        {
            { SampleRate: null or 0 } when string.Equals(init.Codec, "steam", StringComparison.OrdinalIgnoreCase) => 44100,
            { SampleRate: > 0 and int rate } => rate,
            _ => codecRate,
        };

    /// <summary>
    /// `cl_voice_filter`: when not empty, a packet whose speaker's name does not contain it — `strstr`, case-sensitive
    /// (engine.dll FUN_18031b9dc), against `GetPlayerInfo`'s name — is dropped by `ProcessVoiceData` before any channel is
    /// assigned. A speaker with no player info is read as no name (`ProcessVoiceData` `strstr`s an uninitialised buffer then).
    /// </summary>
    /// <param name="filter">The filter.</param>
    /// <param name="speaker">The speaker's name, or null.</param>
    /// <returns>True when the packet is dropped.</returns>
    public static bool Filtered(string? filter, string? speaker) =>
        filter is { Length: > 0 } && !(speaker ?? string.Empty).Contains(filter, StringComparison.Ordinal);

    /// <summary>
    /// Whether a `svc_VoiceInit` changes anything: an empty name deinits (`ProcessVoiceInit`, `0x1801fa2b0`), and
    /// `Voice_Init` (`0x180058700`) takes only the four names it compares (`FUN_180282b10`, case-insensitive), refusing any
    /// other before its deinit.
    /// </summary>
    /// <param name="codec">The codec name.</param>
    /// <returns>True for an empty name or one `Voice_Init` takes.</returns>
    public static bool TakesEffect(string? codec) =>
        string.IsNullOrEmpty(codec) ||
        codec.Equals("vaudio_speex", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_celt", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_celt_high", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("steam", StringComparison.OrdinalIgnoreCase);

    /// <summary>The channels assigned to a speaker.</summary>
    public int InUse
    {
        get
        {
            int count = 0;
            foreach (Record record in _records)
            {
                count += record.Entity >= 0 ? 1 : 0;
            }

            return count;
        }
    }

    /// <summary>`Voice_AssignChannel` calls so far, each a fresh ring, pad, gain and decoder state.</summary>
    internal int Assignments { get; private set; }

    /// <summary>The init whose decoders are in force (the last `Voice_Init` took), or null after a deinit or before any.</summary>
    internal SceneVoiceInit? InForce => _init;

    /// <summary>Why a packet could not be decoded on this machine, or null: a missing native library.</summary>
    public string? Refusal { get; private set; }

    /// <summary>Frames a decoder rejected so far, each left silent as the engine's decompress leaves it.</summary>
    public int RejectedFrames { get; private set; }

    /// <summary>The speaker on a channel, or -1 when free.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The entity.</returns>
    public int EntityOf(int channel) => _records[channel].Entity;

    /// <summary>Whether a channel's speaker is heard from where they stand: the proximity byte its assignment set (`+0xacb0`).</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True for proximity.</returns>
    public bool ProximityOf(int channel) => _records[channel].Proximity;

    /// <summary>`Voice_GetChannel` (`0x180057a60`): the channel a speaker holds, or -1.</summary>
    /// <param name="entity">The speaker.</param>
    /// <returns>The channel.</returns>
    public int ChannelOf(int entity) => Array.FindIndex(_records, record => record.Entity == entity);

    /// <summary>Whether a channel's sound has started.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>True once its pad crossed zero.</returns>
    public bool HasStarted(int channel) => _records[channel].Started;

    /// <summary>The pad left on a channel, seconds.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The pad.</returns>
    internal float Pad(int channel) => _records[channel].Pad;

    /// <summary>Samples in a channel's ring the mixer has not read.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>The count.</returns>
    internal int Buffered(int channel) => _records[channel].Count;

    /// <summary>The codec rate a channel's ring holds, or 0 before its first decoded packet.</summary>
    /// <param name="channel">The channel.</param>
    /// <returns>Samples per second.</returns>
    public int RateOf(int channel) => _records[channel].Rate;

    /// <summary>
    /// `ProcessVoiceInit` (`0x1801fa2b0`): `Voice_Deinit` (`0x180057510`) alone for an empty codec, else `Voice_Init`
    /// (`0x180058700`), which deinits first and makes all five decoders afresh. `Voice_Init` refuses a codec other than
    /// `vaudio_speex`, `vaudio_celt`, `vaudio_celt_high` or `steam` before its deinit ("Voice_Init Failed: invalid voice
    /// codec"), so such an init changes nothing.
    /// </summary>
    /// <param name="init">The init.</param>
    /// <returns>Whether the init took effect: false for a codec `Voice_Init` refuses.</returns>
    public bool Init(SceneVoiceInit init)
    {
        ArgumentNullException.ThrowIfNull(init);

        if (!TakesEffect(init.Codec))
        {
            return false;
        }

        Clear();
        _init = init.Codec.Length > 0 ? init : null;
        return true;
    }

    /// <summary>One packet, as `ProcessVoiceData` hands it on: assigned, decoded and written to the ring.</summary>
    /// <param name="entity">The speaker, `client + 1`.</param>
    /// <param name="proximity">Whether it is spatialised from the speaker, which an assignment keeps.</param>
    /// <param name="body">The `svc_VoiceData` body.</param>
    /// <param name="scale">`voice_scale`, which an assignment's `CAutoGain` reset reads.</param>
    /// <returns>Its channel, or -1 when dropped; and whether this packet assigned it.</returns>
    public (int Channel, bool Assigned) Add(int entity, bool proximity, ReadOnlyMemory<byte> body, float scale)
    {
        int channel = ChannelOf(entity);
        bool assigned = false;

        if (channel < 0)
        {
            // The first free record, while an init's decoders are in force; with none, the packet is dropped before any decode.
            // `Voice_AssignChannel` takes the first free record that HAS a decoder; `Voice_Init` makes one for all five, so
            // with an init in force every free record has one. Here a record's decoder is made at its first packet instead,
            // and a decoder that cannot be made is a refusal (`Refusal`), not a record skipped.
            channel = _init is not null ? Array.FindIndex(_records, record => record.Entity < 0) : -1;

            if (channel < 0)
            {
                return (-1, false);
            }

            _records[channel].Reset(entity, proximity, scale);
            Assignments++;
            assigned = true;
        }

        // `Voice_AddIncomingData`: the starved flag cleared, whatever the decode yields.
        Record record = _records[channel];
        record.Starved = false;

        VoiceFraming framing = VoiceDecoding.Frame(_init?.Codec, body.Span);

        if (framing.Kind == VoiceKind.None || framing.Samples <= 0)
        {
            // Nothing decoded: nothing written, no pointer moved.
            return (channel, assigned);
        }

        if (ReferenceEquals(_decoders, Native) && VoiceDecoding.Unavailable(framing.Kind) is { } why)
        {
            Refusal = why;
            return (channel, assigned);
        }

        if (_decoded.Length < framing.Samples)
        {
            _decoded = new short[framing.Samples];
        }

        Span<short> decoded = _decoded.AsSpan(0, framing.Samples);

        if (Deferred)
        {
            // Counted, not decoded: `Settle` decodes what the ring still holds.
            decoded.Clear();
            record.Since.Add((body, framing.Kind, framing.Samples));
        }
        else
        {
            RejectedFrames += record.Decoder(framing.Kind, _decoders).Decode(body.Span, decoded);
            record.Gain.Process(decoded);
        }

        record.Write(decoded, framing.SampleRate, Capacity(framing.SampleRate, OutputRate(_init, framing.SampleRate)));

        return (channel, assigned);
    }

    /// <summary>
    /// Whether packets are counted rather than decoded, for a landing's replay: the ring, its pointers, the pads and the
    /// frees move exactly as decoding them would move them, as all of those read only the framing's sample counts; the
    /// samples are silence until <see cref="Settle"/> decodes the packets they came from.
    /// </summary>
    public bool Deferred { get; set; }

    /// <summary>
    /// Decodes, through the channel's decoder and gain, every packet written since its assignment, and puts the last
    /// samples in the ring: what it holds, and the <paramref name="lead"/> samples read just before them.
    /// </summary>
    /// <remarks>
    /// **The ring holds a suffix of what was written since the assignment**: a write appends, a read takes the oldest, and
    /// an overflow drops the oldest, so the unread samples are the last <c>Count</c> written. A packet before that suffix
    /// still reaches them through the decoder's and the gain's state, which the engine resets only in
    /// `Voice_AssignChannel` (`0x180057350`: the decoder's vtable `+0x28`, `CAutoGain` by `FUN_1800591d0`);
    /// `Voice_AddIncomingData` (`0x180056eb0`) decodes (vtable `+0x20`) and gains packet by packet with no reset. So the
    /// decode starts at the assignment, packet by packet, and the samples land as the playthrough's.
    /// </remarks>
    /// <param name="channel">The channel.</param>
    /// <param name="lead">How many samples read just before the ring's to return, for the sound the device still holds.</param>
    /// <returns>Those samples, oldest first; fewer when fewer were written.</returns>
    public short[] Settle(int channel, int lead)
    {
        Record record = _records[channel];
        List<(ReadOnlyMemory<byte> Body, VoiceKind Kind, int Samples)> since = record.Since;
        int written = 0;

        foreach ((ReadOnlyMemory<byte> _, VoiceKind _, int samples) in since)
        {
            written += samples;
        }

        // Every packet since the assignment, decoded and gained one by one as `Voice_AddIncomingData` does, since the
        // decoder and the gain carry their state from it; only the last `Count + lead` samples are kept.
        int keepFrom = Math.Max(0, written - record.Count - lead);
        short[] decoded = new short[written - keepFrom];
        int at = 0;

        foreach ((ReadOnlyMemory<byte> body, VoiceKind kind, int samples) in since)
        {
            if (_decoded.Length < samples)
            {
                _decoded = new short[samples];
            }

            Span<short> packet = _decoded.AsSpan(0, samples);
            RejectedFrames += record.Decoder(kind, _decoders).Decode(body.Span, packet);
            record.Gain.Process(packet);
            int skip = Math.Max(0, keepFrom - at);

            if (skip < samples)
            {
                packet[skip..].CopyTo(decoded.AsSpan(at + skip - keepFrom));
            }

            at += samples;
        }

        since.Clear();
        int covered = decoded.Length;
        int ringFrom = Math.Max(0, covered - record.Count);
        record.Overwrite(decoded.AsSpan(ringFrom));

        return decoded[Math.Max(0, ringFrom - lead)..ringFrom];
    }

    /// <summary>
    /// `Voice_GetOutputData` (`0x180057dc0`), the mixer's read of a started channel: what the ring holds, up to what is
    /// asked, each sample read while the ring holds <c>N = max(2, rate × voice_fadeouttime)</c> or fewer faded by
    /// <c>1 - k / (N - 1)</c>, <c>k</c> being how many short of <c>N</c> it holds, and silence for the rest. The ring empty
    /// after the read starves the channel, for the next <see cref="Idle"/>; an empty read moves nothing.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="into">The samples asked for, overwritten.</param>
    /// <param name="fadeSeconds">`voice_fadeouttime`.</param>
    /// <returns>How many came from the ring.</returns>
    public int Read(int channel, Span<short> into, float fadeSeconds)
    {
        Record record = _records[channel];
        into.Clear();

        if (record is not { Entity: >= 0, Started: true })
        {
            return 0;
        }

        int fade = Math.Max(2, (int)(record.Rate * fadeSeconds));
        float step = 1f / (fade - 1);
        int read = Math.Min(record.Count, into.Length);

        // Read whole while the ring holds more than the fade window (k < 0), then sample by sample through it.
        int whole = Math.Clamp(record.Count - fade, 0, read);
        record.TakeWhole(into[..whole]);

        for (int i = whole; i < read; i++)
        {
            int k = fade - record.Count;
            short sample = record.Take();
            into[i] = k < 0 ? sample : (short)(int)((1f - (k * step)) * sample);
        }

        if (record.Count == 0)
        {
            record.Starved = true;
        }

        return read;
    }

    /// <summary>`Voice_Idle`, once a frame after the frame's packets: counts the pads, starts sounds, frees starved channels.</summary>
    /// <param name="frameTime">`host_frametime`, seconds.</param>
    /// <returns>What changed, in channel order; one list, reused by the next call.</returns>
    public IReadOnlyList<VoiceChannelChange> Idle(float frameTime)
    {
        _changes.Clear();

        for (int channel = 0; channel < _records.Length; channel++)
        {
            Record record = _records[channel];

            if (record.Entity < 0)
            {
                continue;
            }

            if (record.Starved)
            {
                _changes.Add(new VoiceChannelChange(channel, record.Entity, Started: false));
                record.Free();
                continue;
            }

            if (record.Pad > 0f)
            {
                record.Pad -= frameTime;

                if (record.Pad <= 0f)
                {
                    record.Started = true;
                    _changes.Add(new VoiceChannelChange(channel, record.Entity, Started: true));
                }
            }
        }

        return _changes;
    }

    /// <summary>The free (`0x1800578c0`) of one channel, as `CAudioSourceVoice`'s destructor (`0x18005a3d0`) calls it.</summary>
    /// <param name="channel">The channel.</param>
    public void Free(int channel) => _records[channel].Free();

    /// <summary>Frees every channel; the init in force stays.</summary>
    public void Clear()
    {
        foreach (Record record in _records)
        {
            record.Free();
        }
    }

    /// <summary>Frees every channel and forgets the init, as before the first: the next init is run afresh.</summary>
    public void Reset()
    {
        Clear();
        _init = null;
    }

    /// <inheritdoc/>
    public void Dispose() => Clear();

    private sealed class Record
    {
        private readonly Dictionary<VoiceKind, IVoiceStreamDecoder> _decoders = [];
        private short[] _ring = [];
        private int _readAt;

        public int Entity { get; private set; } = -1;

        public bool Proximity { get; private set; }

        public float Pad { get; set; } = PadSeconds;

        public bool Started { get; set; }

        public bool Starved { get; set; }

        /// <summary>Unread samples in the ring.</summary>
        public int Count { get; private set; }

        public int Rate { get; private set; }

        /// <summary>The channel's `CAutoGain`, reset by each assignment.</summary>
        public VoiceAutoGain Gain { get; private set; } = new(1f);

        /// <summary>The channel's decoder for a kind, made at its first packet of that kind since the assignment.</summary>
        public IVoiceStreamDecoder Decoder(VoiceKind kind, Func<VoiceKind, IVoiceStreamDecoder> make)
        {
            if (!_decoders.TryGetValue(kind, out IVoiceStreamDecoder? decoder))
            {
                decoder = make(kind);
                _decoders[kind] = decoder;
            }

            return decoder;
        }

        /// <summary>
        /// `Voice_AssignChannel`'s reset: a fresh ring, pad and flags, `CAutoGain::Reset` with `voice_scale`, and the
        /// decoder's `ResetState`, a fresh decoder here, ours having no reset (*interpolated*: the two agree).
        /// </summary>
        public void Reset(int entity, bool proximity, float scale)
        {
            Free();
            Entity = entity;
            Proximity = proximity;
            Gain = new VoiceAutoGain(scale);
        }

        /// <summary>The free (`0x1800578c0`): the record is empty and its decoders released.</summary>
        public void Free()
        {
            Entity = -1;
            Proximity = false;
            Pad = PadSeconds;
            Started = false;
            Starved = false;
            Count = 0;
            _readAt = 0;
            Rate = 0;

            foreach (IVoiceStreamDecoder decoder in _decoders.Values)
            {
                decoder.Dispose();
            }

            _decoders.Clear();
            Since.Clear();
        }

        /// <summary>
        /// The ring's write, which always lands: on overflow the read point jumps to it, so the OLDEST unread samples are
        /// lost (`FUN_180016fd0`: `param_1[1] = param_1[2]; *param_1 = param_1[3]`).
        /// </summary>
        public void Write(ReadOnlySpan<short> samples, int rate, int capacity)
        {
            if (Rate == 0)
            {
                // ponytail: the ring takes its first packet's rate; a run whose codec changes mid-stream keeps it.
                Rate = rate;
                _ring = _ring.Length == Math.Max(1, capacity) ? _ring : new short[Math.Max(1, capacity)];
                _readAt = 0;
                Count = 0;
            }

            int length = _ring.Length;

            if (samples.Length >= length)
            {
                // Everything unread and all but the last ring's worth of these are overwritten.
                samples[^length..].CopyTo(_ring);
                _readAt = 0;
                Count = length;
                return;
            }

            int over = Count + samples.Length - length;

            if (over > 0)
            {
                _readAt = (_readAt + over) % length;
                Count -= over;
            }

            int write = (_readAt + Count) % length;
            int first = Math.Min(samples.Length, length - write);
            samples[..first].CopyTo(_ring.AsSpan(write));
            samples[first..].CopyTo(_ring);
            Count += samples.Length;
        }

        /// <summary>The next unread samples, as many as <paramref name="into"/> holds; the caller asks no more than <see cref="Count"/>.</summary>
        public void TakeWhole(Span<short> into)
        {
            if (into.IsEmpty)
            {
                // A ring that took no packet has no length to wrap by.
                return;
            }

            int first = Math.Min(into.Length, _ring.Length - _readAt);
            _ring.AsSpan(_readAt, first).CopyTo(into);
            _ring.AsSpan(0, into.Length - first).CopyTo(into[first..]);
            _readAt = (_readAt + into.Length) % _ring.Length;
            Count -= into.Length;
        }

        /// <summary>The packets written while <see cref="Deferred"/>, since the assignment, for <see cref="Settle"/>.</summary>
        public List<(ReadOnlyMemory<byte> Body, VoiceKind Kind, int Samples)> Since { get; } = [];

        /// <summary>Replaces the last <paramref name="samples"/>.Length unread samples, the pointers unmoved.</summary>
        public void Overwrite(ReadOnlySpan<short> samples)
        {
            int skip = Count - samples.Length;

            for (int i = 0; i < samples.Length; i++)
            {
                _ring[(_readAt + skip + i) % _ring.Length] = samples[i];
            }
        }

        /// <summary>The next unread sample.</summary>
        public short Take()
        {
            short sample = _ring[_readAt];
            _readAt = (_readAt + 1) % _ring.Length;
            Count--;
            return sample;
        }
    }
}
