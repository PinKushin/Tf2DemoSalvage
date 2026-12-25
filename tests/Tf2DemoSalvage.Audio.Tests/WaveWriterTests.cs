using System;
using System.IO;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The WAV a recording writes (finding 122): a header with its sizes 0 at the start, filled in when it ends.</summary>
public sealed class WaveWriterTests
{
    /// <remarks>
    /// The engine's own header, field by field (`FUN_180055e20`): `RIFF`, size, `WAVE`, `fmt `, 16, format 1, channels, rate, bytes a
    /// second, bytes a frame, bits, `data`, size. Read back by the reader every sound of the game goes through.
    /// </remarks>
    [Test]
    public void Dispose_AfterTwoWrites_IsAWaveOfEverySampleInOrder()
    {
        using MemoryStream file = new();

        using (WaveWriter wave = new(file, sampleRate: 44100, channels: 2, leaveOpen: true))
        {
            wave.Write([1, -1, 2, -2]);
            wave.Write([short.MaxValue, short.MinValue]);
        }

        byte[] bytes = file.ToArray();
        bytes.Length.ShouldBe(44 + 12);
        BitConverter.ToInt32(bytes, 4).ShouldBe(bytes.Length - 8);
        BitConverter.ToInt32(bytes, 28).ShouldBe(176400, "bytes a second");
        BitConverter.ToInt32(bytes, 40).ShouldBe(12);

        RiffWave read = RiffWave.Read(bytes).ShouldNotBeNull();
        (read.SampleRate, read.Channels, read.BitsPerSample).ShouldBe((44100, 2, 16));
        read.Data.ToArray().ShouldBe([1, 0, 255, 255, 2, 0, 254, 255, 255, 127, 0, 128]);
    }

    /// <remarks>A recording cut off leaves the sizes 0, which is what `movie_fixwave` repairs in TF2; the samples are there.</remarks>
    [Test]
    public void Write_BeforeTheEnd_LeavesTheSizesZero()
    {
        using MemoryStream file = new();
        using WaveWriter wave = new(file, sampleRate: 44100, channels: 2, leaveOpen: true);

        wave.Write([1, 2]);

        byte[] bytes = file.ToArray();
        (BitConverter.ToInt32(bytes, 4), BitConverter.ToInt32(bytes, 40), bytes.Length).ShouldBe((0, 0, 48));
    }
}
