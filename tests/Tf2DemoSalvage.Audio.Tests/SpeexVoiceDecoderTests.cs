using System;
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
}
