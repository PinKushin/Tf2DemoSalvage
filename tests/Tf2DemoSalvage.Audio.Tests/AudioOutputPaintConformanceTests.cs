using System;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The engine's paint: how channels become samples (D304).</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23 (I:) and build 1007 (G:):
///
/// <code>
/// I:0x1800432d0  three passes, at 11,025, 22,050 and 44,100, each channel in its own; the first two are doubled after
/// I:0x180046b10  doubled: 2n + 1 is old n, 2n is (old n-1 + old n) >> 1, the last frame kept for the next chunk
/// G:0x18004f0c0  a channel's step is rate * pitch / pass, 28 bits of fraction, or 14 where it interpolates
/// G:0x180040160  it interpolates when its pitch has a fraction
/// the sum        sample * volume >> 8, volumes whole and at most 255
/// the end        clipped at 32,767 either way
/// </code>
/// </remarks>
[TestFixture]
public sealed class AudioOutputPaintConformanceTests
{
    [Test]
    public void Render_AFullSample_IsHeardAt255Of256()
    {
        int[] left = Paint(Sound(44100, 256, -256, 0, 1000), 4);

        // 1000 * 255 >> 8 is 996; -256 rounds to itself less one 256th.
        left.ShouldBe([255, -255, 0, 996]);
    }

    /// <summary>A stereo sound keeps its image: each ear is its own channel at its own volume. 0.5 is a volume of 127.</summary>
    [Test]
    public void Render_AStereoSound_GivesEachEarItsOwnChannel()
    {
        using AudioOutput output = Open();
        output.Play(new SoundSample(44100, 2, ReadOnlyMemory<float>.Empty) { Pcm16 = new short[] { 256, 512, 1024, 2048 } }, 1f, 0.5f);

        Sixteen(output.Render(2)).ShouldBe([255, 254, 1020, 1016]);
    }

    [Test]
    public void Render_ASoundAt22050_IsDoubledByHalfwayPoints()
    {
        // At 255 of 256: 510 and 1020. Even places are half way from the one before, silence at first.
        Paint(Sound(22050, 512, 1024), 4).ShouldBe([255, 510, 765, 1020]);
    }

    /// <summary>The frame before a chunk is the last chunk's last: 512 frames on, the half way point is between the two.</summary>
    [Test]
    public void Render_ASoundAt22050AcrossTwoBlocks_CarriesTheLastFrameOver()
    {
        short[] samples = [.. Enumerable.Repeat((short)512, 256), 1024, 1024];

        Paint(Sound(22050, samples), 516)[510..].ShouldBe([510, 510, 765, 1020, 1020, 1020]);
    }

    [Test]
    public void Render_ASoundAt11025_IsDoubledTwice()
    {
        // 1020 alone: doubled 510, 1020; doubled again 255, 510, 765, 1020.
        Paint(Sound(11025, 1024), 4).ShouldBe([255, 510, 765, 1020]);
    }

    /// <summary>A whole pitch steps from sample to sample, and one with a fraction reads between two.</summary>
    [Test]
    public void Render_APitchedSound_InterpolatesOnlyWhereThePitchHasAFraction()
    {
        SoundSample climb = Sound(44100, 0, 1024, 2048, 3072, 4096, 5120, 6144, 7168);

        Paint(climb, 4, pitch: 2f).ShouldBe([0, 2040, 4080, 6120]);
        Paint(climb, 4, pitch: 1.5f).ShouldBe([0, 1530, 3060, 4590]);
        Paint(climb, 4, pitch: 0.5f).ShouldBe([0, 510, 1020, 1530]);
    }

    /// <summary>A loop goes back to its cue and not to its beginning, from whatever is past the end.</summary>
    [Test]
    public void Render_ALoopWithAStart_GoesBackToIt()
    {
        SoundSample loop = Sound(44100, 256, 512, 768, 1024) with { Loops = true, LoopStart = 2 };

        Paint(loop, 8).ShouldBe([255, 510, 765, 1020, 765, 1020, 765, 1020]);
    }

    /// <summary>Two sounds at once are their sum, and one past the ceiling is held there, the same distance down as up.</summary>
    [Test]
    public void Render_TwoLoudSounds_AreClippedAtTheCeiling()
    {
        using AudioOutput output = Open();
        output.Play(Sound(44100, 256, 30000, -30000), 1f, 1f, entity: 1);
        output.Play(Sound(44100, 256, 30000, -30000), 1f, 1f, entity: 2);

        Left(output.Render(3)).ShouldBe([510, 32767, -32767]);
    }

    /// <summary>Above the engine, which leaves it silent: a sound at a rate no pass has is heard, at its own pitch.</summary>
    [Test]
    public void Render_ASoundAtAnotherRate_IsResampled() =>
        Paint(Sound(88200, 0, 1024, 2048, 3072), 2).ShouldBe([0, 2040]);

    /// <summary>A movie's frame need not be a whole number of the paint's fours: what is over is the next frame's first.</summary>
    [Test]
    public void Render_InPieces_IsTheSameSoundAsInOne()
    {
        short[] samples = [.. Enumerable.Range(1, 3000).Select(static at => (short)(at * 7))];
        using AudioOutput whole = Open();
        using AudioOutput pieces = Open();
        whole.Play(Sound(22050, samples), 1f, 1f);
        pieces.Play(Sound(22050, samples), 1f, 1f);

        float[] one = whole.Render(2205);
        float[] other = [.. pieces.Render(735), .. pieces.Render(1), .. pieces.Render(1469)];

        other.ShouldBe(one);
        one[^2].ShouldNotBe(0f, "the control");
    }

    /// <summary>What was painted and not taken goes with a seek, and so does what a doubling carries over.</summary>
    [Test]
    public void StopAll_WithSamplesPainted_LeavesNothingToHear()
    {
        using AudioOutput output = Open();
        output.Play(Sound(22050, [.. Enumerable.Repeat((short)8192, 100)]), 1f, 1f);
        _ = output.Render(5);

        output.StopAll();

        output.Render(8).ShouldAllBe(static value => value == 0f);
    }

    private static AudioOutput Open() => AudioOutput.InMemory(NullLogger.Instance);

    private static SoundSample Sound(int rate, params short[] samples) =>
        new(rate, 1, ReadOnlyMemory<float>.Empty) { Pcm16 = samples };

    private static int[] Paint(SoundSample sound, int frames, float pitch = 1f)
    {
        using AudioOutput output = Open();
        output.Play(sound, 1f, 1f, pitch: pitch).ShouldNotBe(0);
        return Left(output.Render(frames));
    }

    private static int[] Sixteen(float[] mix) => [.. mix.Select(static value => (int)(value * 32768f))];

    private static int[] Left(float[] mix) => [.. Sixteen(mix).Where(static (_, at) => at % 2 == 0)];
}
