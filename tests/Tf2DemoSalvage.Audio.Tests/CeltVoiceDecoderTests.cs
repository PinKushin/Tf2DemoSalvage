using System;
using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// Tests <see cref="CeltVoiceDecoder"/>'s lifecycle and error handling.
/// </summary>
/// <remarks>
/// As with <see cref="OpusVoiceDecoderTests"/>, real CELT frames are not hand-built here. The
/// corpus's real 64/128/192-byte frames from <c>z1800.dem</c> are the decisive test, in
/// <c>Tf2DemoSalvage.Corpus.Tests</c>.
/// </remarks>
public sealed class CeltVoiceDecoderTests
{
    [Test]
    public void Construct_WithTheBundledNativeLibrary_Succeeds()
    {
        using CeltVoiceDecoder decoder = new();
        decoder.ShouldNotBeNull();
    }

    /// <summary>
    /// `Voice_Init` (engine.dll x64 `0x180058700`) passes quality 3 for `vaudio_celt` and 4 for `vaudio_celt_high`, whose
    /// mode table entries are <c>{ 22050, 512, 64 }</c> and <c>{ 44100, 1024, 128 }</c>: a frame of that many bytes decodes
    /// to that many samples. The decode is the observation, so a frame size that disagreed with the mode would show.
    /// </summary>
    [TestCase(false, 64, 512)]
    [TestCase(true, 128, 1024)]
    public void Decode_AFrameAtEachQuality_IsThatModeTableEntrysSize(bool high, int bytes, int samples)
    {
        using CeltVoiceDecoder decoder = new(high);

        short[] pcm = decoder.Decode(new byte[decoder.FrameBytes]);

        (decoder.FrameBytes, pcm.Length).ShouldBe((bytes, samples));
    }

    /// <summary>
    /// A frame libcelt itself encodes at entry 4 (44100 Hz, 1024 samples, 128 bytes) decodes on `vaudio_celt_high`'s decoder
    /// to the tone it carried: 440 Hz over 1024 samples at 44100 Hz crosses zero about 20 times, at the level encoded. A
    /// decoder on entry 3's mode takes the 1024-sample frame too, but decodes it at under a third of the level.
    /// </summary>
    [Test]
    public void Decode_AFrameEncodedAtEntry4_IsTheToneItCarried()
    {
        nint mode = NativeCelt.ModeCreate(CeltVoiceDecoder.HighSampleRate, CeltVoiceDecoder.HighFrameSize, out int error);
        error.ShouldBe(NativeCelt.Ok);
        nint encoder = CeltEncoder.CreateCustom(mode, 1, out error);
        error.ShouldBe(NativeCelt.Ok);
        using CeltVoiceDecoder decoder = new(high: true);
        short[] decoded = [];

        try
        {
            for (int frame = 0; frame < 4; frame++)
            {
                short[] tone = new short[CeltVoiceDecoder.HighFrameSize];
                for (int i = 0; i < tone.Length; i++)
                {
                    int sample = (frame * tone.Length) + i;
                    tone[i] = (short)(8000d * Math.Sin(2d * Math.PI * 440d * sample / CeltVoiceDecoder.HighSampleRate));
                }

                byte[] compressed = new byte[CeltVoiceDecoder.HighCompressedFrameBytes];
                CeltEncoder.Encode(encoder, tone, tone.Length, compressed, compressed.Length).ShouldBe(compressed.Length);
                decoded = decoder.Decode(compressed);
            }
        }
        finally
        {
            CeltEncoder.Destroy(encoder);
            NativeCelt.ModeDestroy(mode);
        }

        int crossings = 0;
        for (int i = 1; i < decoded.Length; i++)
        {
            crossings += (decoded[i - 1] < 0) != (decoded[i] < 0) ? 1 : 0;
        }

        double energy = 0d;
        foreach (short sample in decoded)
        {
            energy += (double)sample * sample;
        }

        // Measured 2026-12-12: 21 crossings at 5513 RMS on entry 4's decoder, against 8000 / sqrt(2) = 5657 encoded; entry 3's
        // mode decodes the same frames to 20 crossings at 1778, so the level is what tells the modes apart, not the pitch.
        decoded.Length.ShouldBe(CeltVoiceDecoder.HighFrameSize);
        crossings.ShouldBeInRange(18, 23, "440 Hz is 20.4 crossings in 1024 samples at 44100 Hz");
        Math.Sqrt(energy / decoded.Length).ShouldBeInRange(5000d, 6300d, "within a tenth of the 5657 RMS encoded");
    }

    /// <summary>A channel's `vaudio_celt_high` decoder splits a packet into 128-byte frames, the 64-byte split the control.</summary>
    /// <param name="kind">The decoder.</param>
    /// <param name="frames">The frames 256 bytes hold.</param>
    [TestCase(VoiceKind.CeltHigh, 2)]
    [TestCase(VoiceKind.Celt, 4)]
    public void Decode_GarbageByKind_RejectsEachFrameOfItsWidth(VoiceKind kind, int frames)
    {
        byte[] garbage = new byte[256];
        Array.Fill(garbage, (byte)0xFF);
        using VoiceStreamDecoder decoder = new(kind);

        decoder.Decode(garbage, new short[4096]).ShouldBe(frames);
    }

    [Test]
    public void Dispose_CalledTwice_DoesNotThrow()
    {
        CeltVoiceDecoder decoder = new();
        decoder.Dispose();
        Should.NotThrow(decoder.Dispose);
    }

    [Test]
    public void Decode_AfterDispose_Throws()
    {
        CeltVoiceDecoder decoder = new();
        decoder.Dispose();

        Should.Throw<ObjectDisposedException>(() => decoder.Decode([0x18, 0x01, 0x02]));
    }

    [Test]
    public void Decode_EmptyFrame_Throws()
    {
        using CeltVoiceDecoder decoder = new();

        Should.Throw<ArgumentException>(() => decoder.Decode([]));
    }

    [Test]
    public void Decode_GarbageBytes_ThrowsRatherThanCrashing()
    {
        using CeltVoiceDecoder decoder = new();

        byte[] garbage = [0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF];

        Should.Throw<InvalidOperationException>(() => decoder.Decode(garbage));
    }
}
