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
    /// `vaudio_celt_high` is quality 4 (`Voice_Init`, engine.dll x64 `0x180058700`): the mode table's entry 4, 44100 Hz at
    /// 1024 samples in 128 bytes, which a CUSTOM_MODES build can make; quality 3 is the control.
    /// </summary>
    /// <param name="high">Whether the decoder is `vaudio_celt_high`'s.</param>
    /// <param name="bytes">Its frame's bytes.</param>
    /// <param name="samples">Its frame's samples.</param>
    [TestCase(false, 64, 512)]
    [TestCase(true, 128, 1024)]
    public void Construct_ByQuality_TakesThatModeTableEntry(bool high, int bytes, int samples)
    {
        using CeltVoiceDecoder decoder = new(high);

        (decoder.FrameBytes, decoder.FrameSize).ShouldBe((bytes, samples));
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
