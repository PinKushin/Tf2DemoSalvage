using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Audio;

/// <summary>Which decoder a voice packet needs.</summary>
public enum VoiceKind
{
    /// <summary>Not a codec this viewer decodes.</summary>
    None,

    /// <summary><c>steam</c>: Opus chunks inside Steam Voice.</summary>
    Opus,

    /// <summary><c>vaudio_speex</c> carrying Steam Voice: SILK frames (B441).</summary>
    Silk,

    /// <summary><c>vaudio_speex</c>: raw 28-byte Speex frames.</summary>
    Speex,

    /// <summary><c>vaudio_celt</c>: bare 64-byte CELT frames.</summary>
    Celt,

    /// <summary><c>vaudio_celt_high</c>: <c>vaudio_celt</c> at quality 4, bare 128-byte CELT frames of 1024 samples at 44100 Hz.</summary>
    CeltHigh,
}

/// <summary>How a voice packet is framed: its decoder, its rate, and how many samples it holds — read without decoding.</summary>
/// <param name="Kind">The decoder.</param>
/// <param name="SampleRate">The rate it decodes at.</param>
/// <param name="Samples">How many samples it decodes to.</param>
public readonly record struct VoiceFraming(VoiceKind Kind, int SampleRate, int Samples);

/// <summary>Voice framing and decoding, per codec.</summary>
/// <remarks>
/// **The framing is the probe's and the corpus tests'** (findings/02): <c>steam</c> is Opus chunks inside
/// <see cref="SteamVoicePayload"/>; <c>vaudio_speex</c> is Steam Voice with SILK inside when the body's tail is its own
/// CRC32 (B441), and raw 28-byte Speex frames otherwise; <c>vaudio_celt</c> is bare 64-byte CELT frames, 512 samples
/// each at 22050 Hz.
///
/// **Sample counts are read from the framing, so laying voice out needs no native library.** Speex and CELT are fixed
/// frames; an Opus chunk's count is its TOC byte (RFC 6716 §3.1); a Steam SILK frame is one 20 ms frame at 16 kHz,
/// measured on every SILK frame of the corpus (findings/02), a zero-length one being a concealed frame of the same size.
/// </remarks>
public static class VoiceDecoding
{
    internal const int SpeexFrameBytes = 28;
    private const int SpeexFrameSamples = 160;

    /// <summary>
    /// The most frames of <paramref name="frameSamples"/> a packet decodes to: `Voice_AddIncomingData` (2011 `0x101ac100`,
    /// x64 `0x180056eb0`) hands the codec 0x5800 bytes, and each plugin's `VoiceCodec_Frame::Decompress` (Speex
    /// `0x10011c80`, x64 CELT `0x180001b10`) stops before a decoded frame would not fit: Speex 70, CELT 22, CELT high 11.
    /// </summary>
    internal static int MostFrames(int frameSamples) => 0x5800 / (frameSamples * 2);

    /// <summary><see cref="MostFrames"/> for Speex.</summary>
    internal static readonly int SpeexMostFrames = MostFrames(SpeexFrameSamples);
    private const int SilkFrameSamples = SilkVoiceDecoder.SampleRate / 50;

    private static readonly Dictionary<VoiceKind, string?> Availability = [];
    private static readonly object AvailabilityLock = new();

    /// <summary>Frames one packet without decoding it.</summary>
    /// <param name="codec">The codec in force when it arrived.</param>
    /// <param name="body">The <c>svc_VoiceData</c> body.</param>
    /// <returns>Its framing; <see cref="VoiceKind.None"/> for a codec or a body this cannot frame.</returns>
    public static VoiceFraming Frame(string? codec, ReadOnlySpan<byte> body)
    {
        // `Voice_Init` (`0x180058700`) matches the codec name case-insensitively, as `VoiceChannels.Init` does.
        bool speex = Is(codec, "vaudio_speex");

        // **Steam Voice picks its decoder by the payload's own audio record**, not by the init's name: the engine hands the
        // whole payload to Steam (B441), and an init naming `vaudio_speex` has been measured carrying SILK.
        if ((speex || Is(codec, "steam")) && SteamVoicePayload.TryDecode(body, out VoicePacket? steam))
        {
            return steam.Codec switch
            {
                SteamVoiceCodec.Silk => new VoiceFraming(VoiceKind.Silk, SilkVoiceDecoder.SampleRate, steam.Chunks.Count * SilkFrameSamples),
                SteamVoiceCodec.Opus => new VoiceFraming(VoiceKind.Opus, OpusVoiceDecoder.SampleRate, OpusSamples(steam)),

                // A silence record: no audio, so no decoder is asked for anything.
                _ => new VoiceFraming(VoiceKind.Opus, OpusVoiceDecoder.SampleRate, 0),
            };
        }

        if (speex)
        {
            return new VoiceFraming(VoiceKind.Speex, SpeexVoiceDecoder.SampleRate, Math.Min(body.Length / SpeexFrameBytes, SpeexMostFrames) * SpeexFrameSamples);
        }

        if (Is(codec, "vaudio_celt"))
        {
            return new VoiceFraming(
                VoiceKind.Celt,
                CeltVoiceDecoder.SampleRate,
                Math.Min(body.Length / CeltVoiceDecoder.CompressedFrameBytes, MostFrames(NativeCelt.FrameSize)) * NativeCelt.FrameSize);
        }

        // `Voice_Init` (engine.dll x64 `0x180058700`) loads `vaudio_celt` for this name and hands every decoder quality 4, the
        // mode table's entry 4 (findings/02).
        if (Is(codec, "vaudio_celt_high"))
        {
            return new VoiceFraming(
                VoiceKind.CeltHigh,
                CeltVoiceDecoder.HighSampleRate,
                Math.Min(body.Length / CeltVoiceDecoder.HighCompressedFrameBytes, MostFrames(CeltVoiceDecoder.HighFrameSize)) * CeltVoiceDecoder.HighFrameSize);
        }

        // `steam` with no Steam payload, or a codec this cannot frame.
        return default;
    }

    private static bool Is(string? codec, string name) => string.Equals(codec, name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Samples in one Opus packet at 24 kHz, from its TOC byte (RFC 6716 §3.1).</summary>
    /// <param name="packet">The Opus packet.</param>
    /// <returns>Its sample count; 0 for an empty packet.</returns>
    public static int OpusPacketSamples(ReadOnlySpan<byte> packet)
    {
        if (packet.IsEmpty)
        {
            return 0;
        }

        int config = packet[0] >> 3;

        // Frame length in tenths of a millisecond: SILK-only 10/20/40/60, hybrid 10/20, CELT-only 2.5/5/10/20.
        int tenths = config switch
        {
            < 12 => new[] { 100, 200, 400, 600 }[config & 3],
            < 16 => new[] { 100, 200 }[config & 1],
            _ => new[] { 25, 50, 100, 200 }[config & 3],
        };

        int frames = (packet[0] & 3) switch
        {
            0 => 1,
            1 or 2 => 2,
            _ => packet.Length > 1 ? packet[1] & 0x3F : 0,
        };

        return frames * tenths * OpusVoiceDecoder.SampleRate / 10_000;
    }

    /// <summary>Why a decoder cannot be made on this machine, asked once per process; null when it can.</summary>
    /// <param name="kind">The decoder.</param>
    /// <returns>The reason, or null.</returns>
    public static string? Unavailable(VoiceKind kind)
    {
        lock (AvailabilityLock)
        {
            if (!Availability.TryGetValue(kind, out string? why))
            {
                why = Probe(kind);
                Availability[kind] = why;
            }

            return why;
        }
    }

    private static string? Probe(VoiceKind kind)
    {
        try
        {
            using VoiceStreamDecoder probe = new(kind);
            probe.Open();
            return null;
        }
        catch (Exception error) when (error is DllNotFoundException or TypeInitializationException or InvalidOperationException
            or EntryPointNotFoundException or BadImageFormatException)
        {
            return kind + ": " + error.GetType().Name + ": " + error.Message;
        }
    }

    private static int OpusSamples(VoicePacket packet)
    {
        int samples = 0;

        foreach (VoiceChunk chunk in packet.Chunks)
        {
            samples += OpusPacketSamples(chunk.Data.Span);
        }

        return samples;
    }
}

/// <summary>A voice channel's decoder, as <see cref="VoiceChannels.Add"/> uses it.</summary>
public interface IVoiceStreamDecoder : IDisposable
{
    /// <summary>Decodes one packet into exactly its framed sample count.</summary>
    /// <param name="body">The packet.</param>
    /// <param name="into">The packet's samples, overwritten.</param>
    /// <returns>How many frames were rejected and left silent.</returns>
    public int Decode(ReadOnlySpan<byte> body, Span<short> into);
}

/// <summary>One channel's decoder: made fresh for each assignment, as <c>Voice_AssignChannel</c> resets the channel's codec.</summary>
/// <param name="kind">The decoder to make.</param>
public sealed class VoiceStreamDecoder(VoiceKind kind) : IVoiceStreamDecoder
{
    private IDisposable? _decoder;

    /// <summary>Makes the native decoder now, so a missing library fails here rather than mid-stream.</summary>
    public void Open() => _decoder ??= kind switch
    {
        VoiceKind.Opus => new OpusVoiceDecoder(),
        VoiceKind.Silk => new SilkVoiceDecoder(),
        VoiceKind.Speex => new SpeexVoiceDecoder(),
        VoiceKind.Celt => new CeltVoiceDecoder(),
        VoiceKind.CeltHigh => new CeltVoiceDecoder(high: true),
        _ => throw new InvalidOperationException("no decoder for " + kind),
    };

    /// <summary>Decodes one packet into a buffer, padding or trimming to its framed length, which is what the ring is written.</summary>
    /// <param name="body">The packet.</param>
    /// <param name="into">Exactly the packet's framed sample count.</param>
    /// <returns>How many frames the decoder rejected; their samples are left silent.</returns>
    public int Decode(ReadOnlySpan<byte> body, Span<short> into)
    {
        Open();
        List<short> pcm = [];
        int rejected = 0;

        switch (_decoder)
        {
            case OpusVoiceDecoder opus:
                foreach (VoiceChunk chunk in SteamVoicePayload.Decode(body).Chunks)
                {
                    rejected += Try(() => pcm.AddRange(opus.Decode(chunk.Data.Span)));
                }

                break;

            case SilkVoiceDecoder silk:
                foreach (VoiceChunk chunk in SteamVoicePayload.Decode(body).Chunks)
                {
                    rejected += Try(() => pcm.AddRange(silk.Decode(chunk.Data.Span)));
                }

                break;

            case SpeexVoiceDecoder speex:
                rejected += Frames(
                    body[..Math.Min(body.Length, VoiceDecoding.SpeexMostFrames * VoiceDecoding.SpeexFrameBytes)].ToArray(),
                    VoiceDecoding.SpeexFrameBytes,
                    frame => pcm.AddRange(speex.Decode(frame)));
                break;

            case CeltVoiceDecoder celt:
                rejected += Frames(
                    body[..Math.Min(body.Length, VoiceDecoding.MostFrames(celt.FrameSize) * celt.FrameBytes)].ToArray(),
                    celt.FrameBytes,
                    frame => pcm.AddRange(celt.Decode(frame)));
                break;
        }

        into.Clear();
        System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pcm)[..Math.Min(pcm.Count, into.Length)].CopyTo(into);

        return rejected;
    }

    /// <inheritdoc />
    public void Dispose() => _decoder?.Dispose();

    private delegate void FrameAction(ReadOnlySpan<byte> frame);

    private static int Frames(byte[] body, int width, FrameAction decode)
    {
        int rejected = 0;

        // A trailing partial frame is not a frame: `VoiceCodec_Frame::Decompress` is a bare loop over whole ones.
        for (int at = 0; at + width <= body.Length; at += width)
        {
            int from = at;
            rejected += Try(() => decode(body.AsSpan(from, width)));
        }

        return rejected;
    }

    private static int Try(Action decode)
    {
        try
        {
            decode();
            return 0;
        }
        catch (Exception error) when (error is InvalidOperationException or ArgumentException)
        {
            // The engine's decompress yields no samples for a frame it cannot read: left silent and counted.
            return 1;
        }
    }
}
