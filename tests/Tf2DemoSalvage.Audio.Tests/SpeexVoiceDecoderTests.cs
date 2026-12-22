using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>Tests <see cref="SpeexVoiceDecoder"/>'s lifecycle and error handling.</summary>
public sealed class SpeexVoiceDecoderTests
{
    [Test]
    public void Construct_WithTheBundledNativeLibrary_Succeeds()
    {
        using SpeexVoiceDecoder decoder = new();
        decoder.ShouldNotBeNull();
    }

    [Test]
    public void Dispose_CalledTwice_DoesNotThrow()
    {
        SpeexVoiceDecoder decoder = new();
        decoder.Dispose();
        Should.NotThrow(decoder.Dispose);
    }

    [Test]
    public void Decode_AfterDispose_Throws()
    {
        SpeexVoiceDecoder decoder = new();
        decoder.Dispose();

        Should.Throw<ObjectDisposedException>(
            () => decoder.Decode(new byte[28]));
    }

    /// <summary>
    /// `vaudio_speex`'s `DecodeFrame` (`0x10011ea0`) converts by `CVTTSS2SI` and keeps the low 16 bits: toward zero, and
    /// past the range it wraps. libspeex's <c>speex_decode_int</c> would give 2, -2, 32767, 32767 and -32768.
    /// </summary>
    [Test]
    public void ToPcm_FloatsPastAHalfAndPastTheRange_TruncateAndWrap()
    {
        short[] pcm = new short[5];

        SpeexVoiceDecoder.ToPcm([1.7f, -1.7f, 32767.9f, 40000f, -40000f], pcm);

        pcm.ShouldBe([(short)1, (short)-1, (short)32767, (short)-25536, (short)25536]);
    }

    [Test]
    public void Decode_EmptyFrame_Throws()
    {
        using SpeexVoiceDecoder decoder = new();

        Should.Throw<ArgumentException>(() => decoder.Decode([]));
    }

    /// <summary>
    /// Five fixed 28-byte frames through the decoder, against a second narrowband decoder this test drives itself through
    /// its own binding of <c>speex_decode</c>, the float entry `vaudio_speex`'s `DecodeFrame` (`0x10011ea0`) calls, each
    /// float truncated toward zero. A decoder on <c>speex_decode_int</c>, which rounds, a skipped conversion, or a wrong
    /// scale reddens it; the controls show the frames make sound, and that rounding would differ from truncation.
    /// </summary>
    [Test]
    public void Decode_FixedFrames_AreTheFloatDecodeTruncated()
    {
        byte[][] frames = [.. Frames(4604, 5).Chunk(28)];

        using SpeexVoiceDecoder decoder = new();
        short[] decoded = [.. frames.SelectMany(frame => decoder.Decode(frame))];
        float[] floats = SpeexFloatDecode.Frames(frames);

        decoded.ShouldBe([.. floats.Select(f => unchecked((short)(int)f))]);
        decoded.Max(sample => Math.Abs((int)sample)).ShouldBeGreaterThan(100, "the control: the frames make sound");
        floats.Count(f => Math.Abs(f - MathF.Truncate(f)) > 0.5f).ShouldBeGreaterThan(0, "the control: rounding would differ");
    }

    /// <summary>
    /// <paramref name="count"/> seeded 28-byte narrowband frames, each headed by the narrowband bit (0) and submode 4, whose
    /// 220 bits are the most that fit 28 bytes (`speex_decode` refuses a header naming no mode with -2).
    /// </summary>
    internal static byte[] Frames(int seed, int count)
    {
        byte[] bytes = new byte[count * 28];
        new Random(seed).NextBytes(bytes);

        for (int i = 0; i < bytes.Length; i += 28)
        {
            bytes[i] = (byte)(0x20 | (bytes[i] & 0x07));
        }

        return bytes;
    }
}

/// <summary>The Speex packet decode, through <see cref="VoiceStreamDecoder"/>.</summary>
public sealed class SpeexVoiceStreamTests
{
    /// <summary>
    /// A packet past 70 frames decodes 70 (`0x10011c80` stops before a frame would pass the 0x5800 bytes it is handed): the
    /// 71st never reaches the decoder, so the next packet decodes as after a packet of exactly 70.
    /// </summary>
    [Test]
    public void Decode_SeventyOneFrames_LeavesTheDecoderAsAfterSeventy()
    {
        byte[] packet = SpeexVoiceDecoderTests.Frames(11025, 71);
        byte[] next = SpeexVoiceDecoderTests.Frames(8000, 1);

        short[] afterSeventyOne = Next(packet);
        short[] afterSeventy = Next(packet[..(70 * 28)]);

        afterSeventyOne.ShouldBe(afterSeventy);
        afterSeventy.ShouldNotBe(Next(packet[..(69 * 28)]), "the control: one frame more or less changes the next");

        short[] Next(byte[] first)
        {
            using VoiceStreamDecoder decoder = new(VoiceKind.Speex);
            short[] into = new short[11200];
            decoder.Decode(first, into);
            short[] pcm = new short[160];
            decoder.Decode(next, pcm);
            return pcm;
        }
    }
}

/// <summary>
/// The test's own narrowband decoder on the float entry, bound by name from the library beside the tests, so it shares no
/// entry point, state or conversion with <see cref="SpeexVoiceDecoder"/>.
/// </summary>
internal static class SpeexFloatDecode
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint GetMode(int mode);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate nint Init(nint mode);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Destroy(nint state);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Bits(ref SpeexBits bits);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void ReadFrom(ref SpeexBits bits, byte[] bytes, int length);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Decode(nint state, ref SpeexBits bits, float[] pcm);

    /// <summary>Decodes <paramref name="frames"/> in order through one fresh decoder, each to 160 floats.</summary>
    public static float[] Frames(byte[][] frames)
    {
        nint library = NativeLibrary.Load(Path.Combine(AppContext.BaseDirectory, "speex.dll"));

        try
        {
            T Bind<T>(string name) where T : Delegate => Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));

            Bits init = Bind<Bits>("speex_bits_init");
            Bits destroy = Bind<Bits>("speex_bits_destroy");
            ReadFrom read = Bind<ReadFrom>("speex_bits_read_from");
            Decode decode = Bind<Decode>("speex_decode");
            nint state = Bind<Init>("speex_decoder_init")(Bind<GetMode>("speex_lib_get_mode")(0));
            float[] floats = new float[frames.Length * 160];

            for (int i = 0; i < frames.Length; i++)
            {
                SpeexBits bits = default;
                init(ref bits);
                read(ref bits, frames[i], frames[i].Length);
                float[] frame = new float[160];
                decode(state, ref bits, frame).ShouldBe(0);
                frame.CopyTo(floats, i * 160);
                destroy(ref bits);
            }

            Bind<Destroy>("speex_decoder_destroy")(state);
            return floats;
        }
        finally
        {
            NativeLibrary.Free(library);
        }
    }
}
