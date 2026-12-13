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
/// **The ring is at the init's rate** (`DAT_1804611bc`, <see cref="RingRate"/>), <see cref="BufferSamples"/> long, and each
/// packet reaches it through the engine's write (<see cref="Stepped"/>, from the carry `+0xac60`, which
/// `Voice_AssignChannel` sets to 0.999). **`vaudio_speex` follows the old 32-bit client** (D288), since today's 64-bit
/// client cannot load it: the 2011 engine's ring of <see cref="SpeexRingSamples"/> at <see cref="SpeexRate"/>, and its
/// fixed pad <see cref="SpeexPadSeconds"/>, through the same write.
/// </remarks>
public sealed class VoiceChannels : IDisposable
{
    /// <summary>Each channel's ring: 0xac44 bytes of 16-bit samples at the output rate (FUN_180002bb0).</summary>
    public const int BufferSamples = 0xac44 / 2;

    /// <summary>
    /// The rate the 2011 engine (build 4604) plays all voice at: its one wave format, static at `0x10387e30`, is 11025 Hz
    /// mono 16-bit, and `Voice_AddIncomingData` (`0x101ac100`) writes at a step of `DAT_10387e34` / 11025 = 1, so a Speex
    /// frame's 160 samples, nominally 8000 Hz, are played at 11025 unresampled (finding 118, measured by pitch).
    /// </summary>
    public const int SpeexRate = 11025;

    /// <summary>The 2011 engine's ring: `FUN_102ad070` makes each of the five with `FUN_101748a0(0x5622)`, 0x5622 bytes.</summary>
    public const int SpeexRingSamples = 0x5622 / 2;

    /// <summary>The 2011 jitter pad: the record reset `FUN_101aa3f0` stores 0.2f at `+0x564c`; that build has no `voice_buffer_ms`.</summary>
    public const float SpeexPadSeconds = 0.2f;

    /// <summary>The engine's voice channels: <c>Voice_AddIncomingData</c> refuses an index above 4.</summary>
    public const int Channels = 5;

    /// <summary><c>CHAN_VOICE_BASE</c>: <c>VoiceSE_StartChannel</c> (FUN_18005a670) starts channel <c>index + 8</c>.</summary>
    public const int ChannelBase = 8;

    /// <summary>The 2011 client's base: its `VoiceSE_StartChannel` (`FUN_101adc50`) starts channel <c>index + 7</c>.</summary>
    public const int SpeexChannelBase = 7;

    /// <summary>The default decoders, so the availability check is asked of the native ones only.</summary>
    private static readonly Func<VoiceKind, IVoiceStreamDecoder> Native = kind => new VoiceStreamDecoder(kind);

    /// <summary>
    /// Decoders that write silence, for a walk that needs only the counts: what a packet writes to the ring and when the
    /// mixer starves it depend on the framing, never on the samples. Asked the availability check as the native ones are,
    /// so a missing library refuses the same packets.
    /// </summary>
    public static readonly Func<VoiceKind, IVoiceStreamDecoder> Counting = _ => new SilentDecoder();

    private readonly Record[] _records = [new(), new(), new(), new(), new()];
    private readonly List<VoiceChannelChange> _changes = [];
    private readonly Func<VoiceKind, IVoiceStreamDecoder> _decoders;
    private short[] _decoded = [];
    private SceneVoiceInit? _init;

    /// <summary>The records, each making its decoders with <paramref name="decoders"/>.</summary>
    /// <param name="decoders">Makes a decoder for a kind; the native one by default, a fake for a test.</param>
    public VoiceChannels(Func<VoiceKind, IVoiceStreamDecoder>? decoders = null) => _decoders = decoders ?? Native;

    /// <summary>Why a decoder cannot be made here (<see cref="VoiceDecoding.Unavailable"/>); a test's machine for a test.</summary>
    internal Func<VoiceKind, string?> Unavailable { get; init; } = VoiceDecoding.Unavailable;

    /// <summary>The <c>entchannel</c> a voice channel's sound plays on.</summary>
    /// <param name="channel">The voice channel index.</param>
    /// <returns>
    /// <c>index + 7</c>, the 2011 client's (`FUN_101adc50`, which tests no codec), under `vaudio_speex` at any protocol
    /// (D288) and under any codec the old client loaded (<see cref="IsOldClient(int)"/>); else <c>index + 8</c>.
    /// </returns>
    public int EngineChannel(int channel) => (FollowsOldClient ? SpeexChannelBase : ChannelBase) + channel;

    /// <summary>
    /// Whether the init in force plays as the 2011 client played it: `vaudio_speex` at any protocol (D288), or any codec
    /// the old client loaded (<see cref="IsOldClient(int)"/>). Its entchannel is the 2011 client's; the mixer's paints are
    /// the demo's client's, decided once a demo (`VoicePresenter.OldClient`).
    /// </summary>
    public bool FollowsOldClient => _init is { } init && (IsSpeex(init) || IsOldClient(init));

    /// <summary>The jitter pad, <c>clamp(voice_buffer_ms, 1, 5000) × 0.001</c> seconds (FUN_180057350).</summary>
    public static float PadSeconds => Math.Clamp(EngineConVars.ByName("voice_buffer_ms").Number, 1f, 5000f) * 0.001f;

    /// <summary>The pad under an init: the 2011 client's fixed one for `vaudio_speex`, else <see cref="PadSeconds"/>.</summary>
    /// <param name="init">The init in force.</param>
    /// <returns>Seconds.</returns>
    public static float PadOf(SceneVoiceInit? init) => IsSpeex(init) ? SpeexPadSeconds : PadSeconds;

    /// <summary>A channel's ring under an init: the 2011 client's for `vaudio_speex`, else <see cref="BufferSamples"/>.</summary>
    /// <param name="init">The init in force.</param>
    /// <returns>Samples.</returns>
    public static int RingSamples(SceneVoiceInit? init) => IsSpeex(init) ? SpeexRingSamples : BufferSamples;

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
    /// The first network protocol whose demos are read under today's `Voice_Init` (`0x180058700`) and its list of names.
    /// Measured: the 2007, 2011 (protocol 16) and March 2013 (build 1729296, protocol 24) engines have no list, and the
    /// live x86 and x64 ones have it ("Voice_Init Failed: invalid voice codec"). Protocols 17–23 lie between two measured
    /// list-less builds; protocol 24 holds both clients and a demo cannot tell them apart, so it takes today's (finding 118).
    /// </summary>
    public const int ListedInitProtocol = 24;

    /// <summary>
    /// Whether an init was recorded by a client older than <see cref="ListedInitProtocol"/>. Protocol 0 is a demo with no
    /// `svc_ServerInfo` (a synthetic one), which names no client, so it reads as today's.
    /// </summary>
    /// <param name="init">The init.</param>
    /// <returns>True under the old client.</returns>
    internal static bool IsOldClient(SceneVoiceInit init) => IsOldClient(init.Protocol);

    /// <summary>Whether a demo of <paramref name="protocol"/> was recorded by the 2011 client: 1 to 23; 0 and 24 on are today's.</summary>
    /// <param name="protocol">The demo's network protocol.</param>
    /// <returns>True under the old client.</returns>
    public static bool IsOldClient(int protocol) => protocol is > 0 and < ListedInitProtocol;

    /// <summary>
    /// Whether a `svc_VoiceInit` changes anything: an empty name deinits (`ProcessVoiceInit`, `0x1801fa2b0`), and
    /// `Voice_Init` (`0x180058700`) takes only the four names it compares (`FUN_180282b10`, case-insensitive), refusing any
    /// other before its deinit. **A demo older than <see cref="ListedInitProtocol"/> was recorded by the old client**,
    /// whose `Voice_Init` (2011, `0x101abc50`) has no list: it deinits (`FUN_101ab840`) and then loads the codec by name, so
    /// every init takes effect.
    /// </summary>
    /// <param name="init">The init, carrying the demo's protocol.</param>
    /// <returns>True for an empty name, any name under the old client, or one today's `Voice_Init` takes.</returns>
    public static bool TakesEffect(SceneVoiceInit init)
    {
        ArgumentNullException.ThrowIfNull(init);
        return init.Codec.Length == 0 || IsOldClient(init) || Known(init.Codec);
    }

    /// <summary>The four names today's `Voice_Init` (`0x180058700`) compares (`FUN_180282b10`, case-insensitive).</summary>
    private static bool Known(string codec) =>
        codec.Equals("vaudio_speex", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_celt", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_celt_high", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("steam", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The names the old client can load: its `Voice_Init` (`0x101abc50`) loads `&lt;name&gt;.dll` from `bin`
    /// (`FUN_1003cbd0`), and the 2011 and March 2013 installs ship only `vaudio_speex.dll` and `vaudio_miles.dll`.
    /// </summary>
    private static bool OldClientLoads(string codec) =>
        codec.Equals("vaudio_speex", StringComparison.OrdinalIgnoreCase) ||
        codec.Equals("vaudio_miles", StringComparison.OrdinalIgnoreCase);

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

    /// <summary>Samples handed to the rings so far, by every write, as the write counted them (the probes' instrument).</summary>
    public long SamplesWritten { get; private set; }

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
    public int Buffered(int channel) => _records[channel].Count;

    /// <summary>The rate a channel's ring holds, set by its first decoded packet or its start on nothing; 0 before either.</summary>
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

        if (!TakesEffect(init))
        {
            return false;
        }

        Clear();
        _init = After(init);
        return true;
    }

    /// <summary>
    /// The init in force after <paramref name="init"/> takes effect: none for a deinit, and none under the old client for
    /// a name it cannot load (<see cref="OldClientLoads"/>), which its `Voice_Init` (`0x101abc50`) fails to load after its
    /// deinit ("Unable to load voice codec"), leaving voice off. `vaudio_miles` loads there and is in force, but no
    /// decoder for it exists here, so its bodies frame to nothing (finding 118: no demo is known to carry it).
    /// </summary>
    /// <param name="init">An init that takes effect (<see cref="TakesEffect"/>).</param>
    /// <returns>The init now in force, or null.</returns>
    public static SceneVoiceInit? After(SceneVoiceInit init)
    {
        ArgumentNullException.ThrowIfNull(init);
        bool loads = IsOldClient(init) ? OldClientLoads(init.Codec) : Known(init.Codec);
        return loads ? init : null;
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

            _records[channel].Reset(entity, proximity, scale, PadOf(_init));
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

        if ((ReferenceEquals(_decoders, Native) || ReferenceEquals(_decoders, Counting)) && Unavailable(framing.Kind) is { } why)
        {
            Refusal = why;
            return (channel, assigned);
        }

        if (_decoded.Length < framing.Samples)
        {
            _decoded = new short[framing.Samples];
        }

        Span<short> decoded = _decoded.AsSpan(0, framing.Samples);

        RejectedFrames += record.Decoder(framing.Kind, _decoders).Decode(body.Span, decoded);

        // Steam hands SILK and Opus over at the ring's rate. Under `vaudio_speex` that is the 2011 route for a Steam payload
        // (B441): `DecompressVoice` with no rate argument, which in that Steamworks gave 11025 (*published, not read*).
        SamplesWritten += record.WriteEngine(
            decoded,
            framing.SampleRate,
            RingRate(_init, framing.SampleRate),
            framing.Kind is VoiceKind.Opus or VoiceKind.Silk,
            RingSamples(_init));
        return (channel, assigned);
    }

    /// <summary>
    /// *Interpolated, Steam's resampler being closed:* Steam's `DecompressVoice` (vtable +0x58) is asked for the ring's rate
    /// and resamples itself. Here, linear interpolation over the speaker's whole stream, truncated, at <paramref name="step"/>
    /// = codec rate / ring rate. Positions count from the previous packet's last sample (<paramref name="last"/>, position
    /// 0), so a packet of <c>n</c> yields about <c>n / step</c> and the stream keeps its length. A fresh channel
    /// (<paramref name="at"/> a NaN) starts on the packet's first sample.
    /// </summary>
    /// <param name="samples">The decoded samples, at least one.</param>
    /// <param name="step">Codec rate over ring rate.</param>
    /// <param name="at">The position carried from the last packet, or a NaN for none; updated.</param>
    /// <param name="last">The last packet's last sample; updated.</param>
    /// <param name="into">Room for <c>n / step + 2</c> samples.</param>
    /// <returns>How many were written to the start of <paramref name="into"/>.</returns>
    internal static int Resampled(ReadOnlySpan<short> samples, double step, ref double at, ref short last, Span<short> into)
    {
        int written = 0;
        double p = double.IsNaN(at) ? 1 : at;

        for (; p < samples.Length; p += step)
        {
            int i = (int)p;
            double low = i == 0 ? last : samples[i - 1];
            into[written++] = (short)(int)(((p - i) * (samples[i] - low)) + low);
        }

        at = p - samples.Length;
        last = samples[^1];
        return written;
    }

    /// <summary>
    /// `Voice_AddIncomingData`'s write (`0x180056eb0`, the loop at `0x18005705a`): from the carried position <c>p</c>, while
    /// <c>p &lt; n - 1</c>, the sample linear between <c>s[floor p]</c> and <c>s[floor p + 1]</c>, truncated to a short,
    /// then <c>p += step</c>; the fraction left is carried (`+0xac60`). `Voice_AssignChannel` (`0x180057350`, the store at
    /// `0x180057451`; `0x180059362` in build 11336148) starts it at <see cref="AssignCarry"/>, so at a step of 1 each
    /// packet writes <c>(int)(0.999 × (s[k+1] - s[k]) + s[k])</c> for <c>k</c> = 0 to <c>n - 2</c>.
    /// </summary>
    /// <param name="samples">The decoded samples.</param>
    /// <param name="step">The step.</param>
    /// <param name="carry">The carried fraction, updated.</param>
    /// <param name="into">Room for the samples written.</param>
    /// <returns>How many were written to the start of <paramref name="into"/>.</returns>
    internal static int Stepped(ReadOnlySpan<short> samples, double step, ref double carry, Span<short> into)
    {
        int written = 0;
        double p = carry;

        for (; p < samples.Length - 1; p += step)
        {
            int at = (int)p;
            double low = samples[at];
            into[written++] = (short)(int)(((p - Math.Floor(p)) * (samples[at + 1] - low)) + low);
        }

        carry = p - Math.Floor(p);
        return written;
    }

    /// <summary>
    /// The write's carry at assignment: `Voice_AssignChannel` and `FUN_180055600` store `0x3feff7ced916872b` at
    /// `+0xac60`, the only stores besides the write's own.
    /// </summary>
    internal const double AssignCarry = 0.999;

    internal static Span<short> Scratch(ref short[] buffer, int length)
    {
        if (buffer.Length < length)
        {
            buffer = new short[length];
        }

        return buffer.AsSpan(0, length);
    }

    /// <summary>Whether an init names `vaudio_speex`, as `Voice_Init` matches a codec: case-insensitively.</summary>
    /// <param name="init">The init, or null for none.</param>
    /// <returns>True for `vaudio_speex`.</returns>
    public static bool IsSpeex(SceneVoiceInit? init) => string.Equals(init?.Codec, "vaudio_speex", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The ring's rate, `DAT_1804611bc` as `Voice_Init` (`0x180058700`) sets it: 44100 for `steam` with no rate, else the
    /// init's rate, 0 included. An init carrying no rate (a legacy quality) takes the codec's rate here: the engine's
    /// reader fills one in, and that fill is not yet read. `vaudio_speex` is the 2011 client's <see cref="SpeexRate"/>,
    /// whose `Voice_Init` (`0x101abc50`) reads no rate.
    /// </summary>
    internal static int RingRate(SceneVoiceInit? init, int codecRate)
    {
        if (IsSpeex(init))
        {
            return SpeexRate;
        }

        return init is { SampleRate: not (null or 0) } || string.Equals(init?.Codec, "steam", StringComparison.OrdinalIgnoreCase)
            ? OutputRate(init, codecRate)
            : init?.SampleRate ?? codecRate;
    }

    /// <summary>
    /// `Voice_GetOutputData` (`0x180057dc0`), the mixer's read of a started channel: what the ring holds, up to what is
    /// asked, each sample read while the ring holds <c>N = max(2, rate × voice_fadeouttime)</c> or fewer faded by
    /// <c>1 - k / (N - 1)</c>, <c>k</c> being how many short of <c>N</c> it holds. A short read is padded as both clients
    /// pad it (`0x180057dc0`, and the 2011 `FUN_101aa470`): a copy of its own last <c>min(read, short)</c> samples, faded
    /// as they were, then silence. The ring empty after the read starves the channel, for the next <see cref="Idle"/>.
    /// </summary>
    /// <param name="channel">The channel.</param>
    /// <param name="into">The samples asked for, overwritten.</param>
    /// <param name="fadeSeconds">`voice_fadeouttime`.</param>
    /// <returns>
    /// As the engine's: for a started channel all that was asked, read or padded, up to <see cref="MostReadSamples"/>;
    /// 0 for any other. Past that, `0x18005a4a0` zeroes from a byte offset of the count, which no voice reaches: one
    /// pass asks at most 1021 samples, a 2011 chunk of <see cref="SoundPaint.OldMostChunk"/> at 44100 plus the first read's
    /// one.
    /// </returns>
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

        // The source's buffer is 0x1000 bytes (`0x18005a4a0`, 2011 `0x101ad9b3`), halved to 2048, and that count caps the
        // BYTES read: at most 1024 samples a call, and at most 2048 returned.
        int read = Math.Min(Math.Min(record.Count, into.Length), MostReadSamples / 2);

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

        if (read == into.Length)
        {
            return read;
        }

        int asked = Math.Min(into.Length, MostReadSamples);
        int copy = Math.Min(read, asked - read);
        into.Slice(read - copy, copy).CopyTo(into[read..]);
        return asked;
    }

    /// <summary>The samples a voice source's buffer holds: <c>0x1000 / 2</c> (`0x18005a4a0`).</summary>
    public const int MostReadSamples = 0x1000 / 2;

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
                    // `CAudioSourceVoice` takes its rate from `Voice_Init` (FUN_18005a750 asks FUN_180058e80 for
                    // `DAT_1804611bc`), never from a packet, so a channel that started on nothing still has one: the ring's
                    // rate (`RingRate`).
                    if (!record.Begun)
                    {
                        record.Begin(RingRate(_init, VoiceDecoding.Frame(_init?.Codec, default).SampleRate), RingSamples(_init));
                    }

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

    /// <summary><see cref="Counting"/>'s decoder: every packet decodes to silence, nothing rejected.</summary>
    private sealed class SilentDecoder : IVoiceStreamDecoder
    {
        public int Decode(ReadOnlySpan<byte> body, Span<short> into)
        {
            into.Clear();
            return 0;
        }

        public void Dispose()
        {
            // Holds nothing.
        }
    }

    private sealed class Record
    {
        private readonly Dictionary<VoiceKind, IVoiceStreamDecoder> _decoders = [];
        private short[] _ring = [];
        private int _readAt;

        /// <summary>`+0xac60` and the Steam resampler's state, fresh at each assignment.</summary>
        private VoiceRingWrite _write = new();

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
        public void Reset(int entity, bool proximity, float scale, float pad)
        {
            Free();
            Entity = entity;
            Proximity = proximity;
            Pad = pad;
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
            Begun = false;
            _write = new VoiceRingWrite();

            foreach (IVoiceStreamDecoder decoder in _decoders.Values)
            {
                decoder.Dispose();
            }

            _decoders.Clear();
        }

        /// <summary>
        /// The ring's write, which always lands: on overflow the read point jumps to it, so the OLDEST unread samples are
        /// lost (`FUN_180016fd0`: `param_1[1] = param_1[2]; *param_1 = param_1[3]`).
        /// </summary>
        private void Write(ReadOnlySpan<short> samples)
        {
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

        /// <summary>
        /// A packet through <see cref="VoiceRingWrite"/> and the channel's gain into a ring at the init's rate, fixed by the
        /// channel's first write or start (<paramref name="ringRate"/> is read only then); how many it wrote.
        /// </summary>
        public int WriteEngine(Span<short> decoded, int codecRate, int ringRate, bool resample, int capacity)
        {
            if (!Begun)
            {
                Begin(ringRate, capacity);
            }

            ReadOnlySpan<short> written = _write.Write(decoded, codecRate, Rate, resample, Gain);
            Write(written);
            return written.Length;
        }

        /// <summary>Whether the ring has its rate and length: set by the first write, or by a start on nothing.</summary>
        public bool Begun { get; private set; }

        /// <summary>Fixes the ring's rate and its length at that rate, empty.</summary>
        public void Begin(int rate, int capacity)
        {
            Begun = true;
            Rate = rate;
            _ring = _ring.Length == Math.Max(1, capacity) ? _ring : new short[Math.Max(1, capacity)];
            _readAt = 0;
            Count = 0;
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

/// <summary>
/// One channel's write state from assignment on: the engine's carry (`+0xac60`, from <see cref="VoiceChannels.AssignCarry"/>)
/// and, for SILK and Opus under Steam, the interpolated resampler's position.
/// </summary>
internal sealed class VoiceRingWrite
{
    private const int SteamMostSamples = 0x5800 / 2;
    private double _carry = VoiceChannels.AssignCarry;
    private double _resampleAt = double.NaN;
    private short _last;
    private short[] _resampled = [];
    private short[] _stepped = [];

    /// <summary>
    /// What one packet writes to the ring, in `Voice_AddIncomingData`'s (`0x180056eb0`) order: resampled to the ring's rate
    /// when <paramref name="resample"/> and the rates differ (<see cref="VoiceChannels.Resampled"/>, Steam's
    /// `DecompressVoice`, vtable +0x58, being asked for the ring's rate), then the channel's `CAutoGain` (`FUN_180058fe0`),
    /// then the engine's write at <c>FUN_18021eaa0(rate) / rate</c>, which is 1 in playback and a NaN at a rate of 0.
    /// </summary>
    /// <param name="decoded">The decoded samples, which a gain may rewrite.</param>
    /// <param name="codecRate">Their rate.</param>
    /// <param name="ringRate">The ring's.</param>
    /// <param name="resample">Whether Steam hands them over resampled: SILK and Opus.</param>
    /// <param name="gain">The channel's gain.</param>
    /// <returns>The samples written, valid until the next call.</returns>
    public ReadOnlySpan<short> Write(Span<short> decoded, int codecRate, int ringRate, bool resample, VoiceAutoGain gain)
    {
        Span<short> atRing = decoded;

        if (decoded.IsEmpty)
        {
            return decoded;
        }

        if (resample && ringRate > 0 && codecRate != ringRate)
        {
            Span<short> into = VoiceChannels.Scratch(ref _resampled, (int)((long)decoded.Length * ringRate / codecRate) + 2);
            atRing = into[..VoiceChannels.Resampled(decoded, (double)codecRate / ringRate, ref _resampleAt, ref _last, into)];
        }

        // Steam's cap: `Voice_AddIncomingData` (`0x180056eb0`) hands `DecompressVoice` 0x5800 bytes, and steamclient64's
        // `FUN_1380d5750` (the voice singleton's +0x58) decodes and resamples the whole payload first, then returns 4,
        // `k_EVoiceResultBufferTooSmall`, copying nothing when it is over. A nonzero result is 0 samples to the engine, so
        // the packet is lost whole while the decoder and the resampler have moved on.
        if (resample && atRing.Length > SteamMostSamples)
        {
            return [];
        }

        gain.Process(atRing);

        Span<short> stepped = VoiceChannels.Scratch(ref _stepped, atRing.Length);
        return stepped[..VoiceChannels.Stepped(atRing, (double)ringRate / ringRate, ref _carry, stepped)];
    }
}
