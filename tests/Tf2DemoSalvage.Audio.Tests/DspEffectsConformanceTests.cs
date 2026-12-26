using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>
/// The stages of the room effect that no soundscape of TF2's asks for, but a map's own or a config's `dsp_room` can: chorus, pitch,
/// envelope, wave and gate, and the lines of four taps (B1052).
/// </summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23; the answers are hand arithmetic.
///
/// <code>
/// LFO  0x18003bd40  the place moves on before it is read; past 512 it is 513 back. 0x18003b5d0: 512 samples a wave, 0 to 16383
/// CRS  0x1800342f0  a delay alone of depth x 4,410, slid in 5 ms to D - (wave D >> 14) at each change of the wave
/// PTC  0x18003d710  a slice in, and the one before read at the pitch; its length patched over a fade, ((b - a) r + a) >> 12
/// ENV  0x18003a270  four ramps, each a step a sample at most (the ramp's `end at`), in 16,384ths
/// EFO  0x1800398d0  level = ((level - |x|) 2047 >> 11) + |x|; opens at the threshold, shuts 1,000 below
/// DLY  0x1800351d0  5 and 6: the input and four places summed, at a quarter of the gain
/// </code>
/// </remarks>
[TestFixture]
public sealed class DspEffectsConformanceTests
{
    /// <summary>A turn in 512 samples, a step each.</summary>
    private const float AStep = 44100f / 512f;

    /// <summary>Each wave a quarter, a half and three quarters along.</summary>
    [TestCase(0, 8191, 16383, 8191)]
    [TestCase(1, 8191, 16383, 8191)]
    [TestCase(2, 16383, 16383, 0)]
    [TestCase(3, 4095, 8191, 12287)]
    [TestCase(5, 19482, 23169, 27552)]
    [TestCase(6, 27552, 23169, 19482)]
    [TestCase(7, 4095, 8191, 12287)]
    [TestCase(8, 12288, 8192, 4096)]
    [TestCase(20, 12288, 8192, 4096)]
    public void Next_AWave_HasItsShape(int kind, int quarter, int half, int most)
    {
        int[] heard = Run(new DspWave(kind, AStep, once: false, 1f, new UniformRandomStream()), 600, 9999);

        // The first read is a step in, so the place is the index and one.
        (heard[127], heard[255], heard[383]).ShouldBe((quarter, half, most));
    }

    /// <summary>A turn is 513 samples, the last of them silent; and one that is asked for once rests where it was.</summary>
    [Test]
    public void Next_AWaveAtItsEnd_GoesBackOneMoreThanItsLength()
    {
        int[] turns = Run(new DspWave(3, AStep, once: false, 0.5f, new UniformRandomStream()), 600);
        int[] once = Run(new DspWave(3, AStep, once: true, 1f, new UniformRandomStream()), 600);

        (turns[510], turns[511], turns[512], turns[513]).ShouldBe((16351 / 2, 0, 0, 31 / 2));
        (once[509], once[510], once[511], once[599]).ShouldBe((16319, 16351, 16351, 16351));
    }

    /// <summary>
    /// The two waves of <c>LOG</c> go to twice the top, which asks a delay for less than none of its length: the engine reads past its line there, and
    /// here it stays at the line's end.
    /// </summary>
    [TestCase(5)]
    [TestCase(6)]
    public void Next_AChorusSweptPastItsLength_StaysInItsLine(int wave)
    {
        DspChorus chorus = new(wave, AStep, 0.01f, 1f, new UniformRandomStream());

        int[] heard = [.. Enumerable.Range(0, 2000).Select(_ => chorus.Next(1000))];

        heard[^1].ShouldBe(1000);
    }

    /// <summary>
    /// 0.01 is 44 samples. A wave that stands at 0 leaves it there; a square one at its top takes it to 1, in 220 samples.
    /// </summary>
    [TestCase(3, 0f, 44)]
    [TestCase(2, 1f, 1)]
    public void Next_AChorus_DelaysByItsWave(int wave, float rate, int delay)
    {
        DspChorus chorus = new(wave, rate, 0.01f, 1f, new UniformRandomStream());
        _ = Run(chorus, 300);

        List<int> heard = [.. Enumerable.Range(0, 100).Select(at => chorus.Next(at == 0 ? 4096 : 0))];

        (heard.IndexOf(4096), heard.Count(static value => value != 0)).ShouldBe((delay, 1));
    }

    /// <summary>A pitch of 1 is the sound a slice late, 882 samples, less the step the reading is ahead by.</summary>
    [Test]
    public void Next_APitchOfOne_IsASliceLate()
    {
        DspPitch pitch = new(1f, 20f, 20f);
        int[] heard = [.. Enumerable.Range(1, 1800).Select(pitch.Next)];

        heard[..882].ShouldAllBe(static value => value == 0);
        heard[882..890].ShouldBe([2, 3, 4, 5, 6, 7, 8, 9]);
    }

    /// <summary>
    /// An octave up. 20 ms does not fit a move of 20, so a slice is 22 ms, 970 samples, read two at a time as far as 1,940. A steady
    /// sound is lost where the patch is, 79 samples from 891, since what it fades from is shifted away; and past 1,852, where the slice
    /// and its patch end. 39 reads and 45.
    /// </summary>
    [Test]
    public void Next_AnOctaveUp_PatchesEachSlice()
    {
        int[] heard = Run(new DspPitch(2f, 20f, 20f), 970 * 3, 1000)[970..1940];

        (heard.Count(static value => value == 0), heard.Count(static value => value == 1000)).ShouldBe((84, 886));
        heard[444..446].ShouldBe([1000, 0]);
    }

    /// <summary>An octave down is read a step in two: 1, 1, 2, 2 of the slice before.</summary>
    [Test]
    public void Next_AnOctaveDown_ReadsEachTwice()
    {
        DspPitch pitch = new(0.5f, 20f, 1f);
        int[] heard = [.. Enumerable.Range(0, 2000).Select(pitch.Next)];

        heard[882..889].ShouldBe([0, 1, 1, 2, 2, 3, 3]);
    }

    /// <summary>
    /// A millisecond to all of it, which is 44 samples and so 44 of 16,384, a step each; then the level itself, twice; then down again
    /// as slowly, and nothing after.
    /// </summary>
    [TestCase(false, 1, 44, 16383)]
    [TestCase(true, 0, 0, 16382)]
    public void Next_AnEnvelope_MovesAStepASample(bool squared, int first, int last, int down)
    {
        int[] heard = Run(new DspEnvelope([1f, 1f, 1f], [1f, 1f, 1f, 1f], squared), 200, 16384);

        (heard[0], heard[43], heard[44], heard[45], heard[46], heard[90], heard[199]).ShouldBe((first, last, 16384, 16384, down, 0, 0));
    }

    /// <summary>No threshold: how loud it has been, which a sample of 20,000 raises by 9; one of 1,000 is rounded away.</summary>
    [Test]
    public void Next_AFollowerWithNoThreshold_GivesTheLevel()
    {
        DspFollower follower = new(0f, 0f, 0f, squared: false);

        (follower.Next(1000), follower.Next(-20000), follower.Next(-20000)).ShouldBe((0, 9, 18));
    }

    /// <summary>
    /// -20 dB is 3,276, which a steady 20,000 reaches at sample 387, and the level then rests at 17,953; a steady 100 brings it under 2,276 in
    /// 3,616 more (each counted by a second program). It moves two samples on: a slide of no time still takes the call it starts in and one more.
    /// </summary>
    [Test]
    public void Next_AGate_OpensAndShutsByTheLevel()
    {
        DspFollower gate = new(-20f, 0f, 0f, squared: false);

        int[] loud = Run(gate, 30000, 20000);
        int[] quiet = Run(gate, 6000, 100);

        int opened = Array.IndexOf(loud, 20000);
        opened.ShouldBe(389);
        loud[..opened].ShouldAllBe(static value => value == 0);
        loud[opened..].ShouldAllBe(static value => value == 20000);

        int shut = Array.IndexOf(quiet, 0);
        shut.ShouldBe(3618);
        quiet[(shut + 1)..].ShouldAllBe(static value => value == 0);
    }

    /// <summary>It opens over its attack, from nothing: 4,096 / 441 a sample over 10 ms. And shuts by the square where that is asked.</summary>
    [Test]
    public void Next_AGateWithTimes_SlidesOpenAndShut()
    {
        DspFollower gate = new(-20f, 10f, 10f, squared: true);
        int[] loud = Run(gate, 30000, 4096 * 4);
        int first = Array.FindIndex(loud, static value => value != 0);

        (loud[first], loud[first + 1]).ShouldBe((4 * 9, 4 * 18));

        // 4,087 and 4,078 of 4,096, twice each: 997 and then 994, 995 and then 990.
        int[] quiet = Run(gate, 8000, 1000);
        int shutting = Array.FindIndex(quiet, static value => value != 1000);
        (quiet[shutting], quiet[shutting + 1]).ShouldBe((994, 990));
        quiet[shutting + 445].ShouldBe(0);
    }

    /// <summary>The input and each of the four places as loud, a quarter; then half as loud again, fed back from the last.</summary>
    [Test]
    public void Next_AFourTapLine_IsHeardAtEachPlace()
    {
        DspDelay plain = new(DspDelayKind.PlainFourTap, 4, 2048, 4096, taps: [3, 1, 2]);
        DspDelay filtered = new(DspDelayKind.LowPassFourTap, 4, 2048, 4096, cutoff: 11025f, taps: [1, 2, 3]);

        Impulse(plain, 6).ShouldBe([1024, 1024, 1024, 1024, 1024, 512]);
        Impulse(filtered, 6).ShouldBe([1024, 1024, 1024, 1024, 1024, 256]);
    }

    /// <summary>A place past the line's end is its end.</summary>
    [Test]
    public void Next_AFourTapLineWithAPlacePastItsEnd_TakesItsEnd() =>
        Impulse(new DspDelay(DspDelayKind.PlainFourTap, 2, 0, 4096, taps: [1, 9, 9]), 4).ShouldBe([1024, 1024, 3 * 1024, 0]);

    /// <summary>`ftaps` 0.333 of a line of 4,410: 0.679 of it, 0.435 of it, and what would be under 0 at the least, 220.</summary>
    [Test]
    public void Next_AReverbWithTaps_HearsEachLineFourTimes()
    {
        float[] numbers = new float[16];
        (numbers[0], numbers[1], numbers[2], numbers[4], numbers[15]) = (100f, 100f, 1f, 1f, 0.333f);

        int[] heard = Impulse(new DspReverb(numbers, new UniformRandomStream()), 4500);

        Enumerable.Range(0, heard.Length).Where(at => heard[at] != 0).ShouldBe([0, 220, 1917, 2995, 4410]);
    }

    private static int[] Run(IDspProcessor processor, int samples, int input = 0) =>
        [.. Enumerable.Range(0, samples).Select(_ => processor.Next(input))];

    private static int[] Impulse(IDspProcessor processor, int samples) =>
        [.. Enumerable.Range(0, samples).Select(at => processor.Next(at == 0 ? 4096 : 0))];
}
