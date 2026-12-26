using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The stages TF2's room effect is made of, over the lines of <see cref="DspPartsConformanceTests"/> (B1020).</summary>
/// <remarks>
/// **Decompiled**, engine.dll of 2026-12-23; the answers are hand arithmetic.
///
/// <code>
/// DFR  0x180034950  all-pass lines in a row of trunc(size * {13,19,26,21,32,36,38,16}) ms, in whole ms
/// RVA  0x18003f3a0  no room given: lengths from size_min up by (size_max - size_min) / n, size_max never reached;
///                   feedback i = feedback ^ (D[i] / D[0])
///      0x18003e570  a room given: three lines a set, longest first, near sides moved apart by 7 ms a set
///      0x18003de60  a feedback below 0 is a delay alone, filtered; no filter in the lines: two over the sum
///      period = T * fmodrate, depth = fmod ms / T, glide = at most 20 ms
/// MDY  0x18003c320  every period + 1 samples a new length from [(1 - depth) D, D], slid to
/// AMP  0x180033a70  clip and mix below a threshold of 4096; every period + 1 samples a slide to the low gain or back
/// </code>
/// </remarks>
[TestFixture]
public sealed class DspStagesConformanceTests
{
    private const int Impulse = 4096;

    /// <summary>With no feedback each line only delays: 573 + 837 + 1146 samples, the 58 ms of the measured spawn room.</summary>
    [Test]
    public void Next_ADiffusorWithoutFeedback_DelaysByItsLinesTogether() =>
        Heard(new DspDiffusor(1f, 3f, 0f, 1f), 3000).ShouldBe([(2556, Impulse)]);

    /// <summary>Half of 13 ms is 6 whole ms: 264 samples, not 286.</summary>
    [Test]
    public void Next_ADiffusorOfHalfSize_KeepsWholeMilliseconds() =>
        Heard(new DspDiffusor(0.5f, 0f, 0f, 0f), 3000).ShouldBe([(264, Impulse)]);

    /// <summary>What goes straight on: -(x * 614 >> 12) three times, each rounded down.</summary>
    [Test]
    public void Next_ADiffusor_LetsLittleStraightThrough() =>
        new DspDiffusor(1f, 3f, 0.15f, 0f).Next(20000).ShouldBe(-68);

    /// <summary>
    /// Metallic S's lengths, 30 to 80 ms in four: 30, 42, 55 and 67 ms, the steps cut to whole ms. At a feedback of a half,
    /// the others' are 0.5 to the 1852 / 1323 and so on: 1552, 1149, 871.
    /// </summary>
    [Test]
    public void Next_AReverbWithoutARoom_SpreadsItsLinesAndFadesThemAlike()
    {
        DspReverb reverb = new(Parameters(80, 30, 4, 0.5f, 1.1f), new UniformRandomStream());

        // gain: trunc(1.1 * 4096 / 4) = 1126 a line.
        Heard(reverb, 2955).ShouldBe(
        [
            (0, 4 * 1126),
            (1323, (2048 * 1126) >> 12),
            (1852, (1552 * 1126) >> 12),
            (2425, (1149 * 1126) >> 12),
            (2646, (1024 * 1126) >> 12),
            (2954, (871 * 1126) >> 12),
        ]);
    }

    /// <summary>
    /// The hall's sides, 7, 20 and 10 ms: sorted 20, 10, 7; the middle moved 4 on to 14, and the first moved by the same 4 to 24.
    /// A feedback below 0 still names its line's, here with no filter to make it a delay alone.
    /// </summary>
    [Test]
    public void Next_AReverbOfARoom_SortsItsSidesAndMovesThemApart()
    {
        DspReverb reverb = new(Parameters(0, 0, 3, 0, 2f, 0, 1, 0, 0, 7, 20, 10, 0.85f, -0.9f, 0.3f), new UniformRandomStream());
        Dictionary<int, int> heard = Heard(reverb, 1059).ToDictionary(static at => at.At, static at => at.Value);

        // 7 ms at 0.85: 3481 of the impulse back at 308, and its gain turned down to 1639; 14 ms at 0.3: 1228 at 617.
        (heard[0], heard[308], heard[617], heard[1058]).ShouldBe(
            (2730 + 1639 + 1090, (3481 * 1639) >> 12, (1228 * 2730) >> 12, (3686 * 1090) >> 12));
        heard.Keys.Order().ShouldBe([0, 308, 616, 617, 924, 1058]);
    }

    /// <summary>With the filter in the lines, one whose feedback is below 0 passes nothing on at once: it is a delay before the echo.</summary>
    [Test]
    public void Next_AFeedbackBelowNothing_IsADelayAlone()
    {
        DspReverb reverb = new(Parameters(0, 0, 3, 0, 2f, 6000, 1, 0, 0, 7, 20, 10, 0.85f, -0.9f, 0.3f), new UniformRandomStream());

        reverb.Next(Impulse).ShouldBe(2730 + 1639);
    }

    /// <summary>No feedback for any side: one for all, to the power of each side over the shortest: 0.5, 0.25, 0.0625 of 40, 20 and 10 ms.</summary>
    [Test]
    public void Next_ARoomWithoutFeedbacks_FadesItsSidesAlike()
    {
        DspReverb reverb = new(Parameters(0, 0, 3, 0.5f, 1f, 0, 0, 0, 0, 10, 20, 40), new UniformRandomStream());
        Dictionary<int, int> heard = Heard(reverb, 1765).ToDictionary(static at => at.At, static at => at.Value);

        // 1365 a line. At 1764 all three give 256 of the impulse; at 882 two give 1024.
        (heard[441], heard[882], heard[1764]).ShouldBe(((2048 * 1365) >> 12, 2 * ((1024 * 1365) >> 12), 3 * ((256 * 1365) >> 12)));
    }

    /// <summary>Four lines are made six: the second set is each side and 7 ms more. The gain is shared by six.</summary>
    [Test]
    public void Next_FourLinesOfARoom_AreTwoSets()
    {
        DspReverb reverb = new(Parameters(0, 0, 4, 0.5f, 1f, 0, 0, 0, 0, 10, 20, 40), new UniformRandomStream());
        Dictionary<int, int> heard = Heard(reverb, 2073).ToDictionary(static at => at.At, static at => at.Value);

        // Sides 40, 24 (moved from 20) and 10 ms; again 47, 31 and 17.
        (heard[749], heard[1058], heard[1367]).ShouldBe(((2048 * 682) >> 12, (1024 * 682) >> 12, (1024 * 682) >> 12));
        heard.ShouldContainKey(2072);
    }

    /// <summary>A cutoff with the lines not filtering: the sum goes through the same low pass twice, the second time over its own answer.</summary>
    [Test]
    public void Next_AReverbFilteredAtItsEnd_FiltersTheSumTwice()
    {
        DspReverb reverb = new(Parameters(80, 30, 1, 0.5f, 1f, 11025), new UniformRandomStream());

        (reverb.Next(Impulse), reverb.Next(0), reverb.Next(0), reverb.Next(0)).ShouldBe((1023, 2046, 1023, 0));
    }

    /// <summary>A ramp of tens through a delay alone reads the delay: 100 for the first 1,001 samples, then the length picked, from half of it up.</summary>
    [Test]
    public void Next_AModulatedDelay_SlidesToALengthItPicks()
    {
        UniformRandomStream same = new();
        same.SetSeed(7);
        UniformRandomStream random = new();
        random.SetSeed(7);
        int picked = same.RandomInt(50, 100);
        DspModulatedDelay delay = new(new DspDelay(DspDelayKind.Linear, 100, 0, 0), 1000, 0.5f, 0.001f, 4096, random);

        int[] heard = [.. Enumerable.Range(0, 1500).Select(at => delay.Next(at * 10))];

        picked.ShouldNotBe(100);
        (heard[1000], heard[1001], heard[1400]).ShouldBe((9000, 9010, (1400 - picked) * 10));

        // Half way along 44 samples of glide, 22 steps of 93.09 in (a float, a hair over 4096 / 44), it reads between the two.
        heard[1023].ShouldBe(9230 + (((100 - picked) * 10 * 2048) >> 12));
    }

    [Test]
    public void Next_AModulatedDelayHalfMixed_IsHalfItsInput()
    {
        DspModulatedDelay delay = new(new DspDelay(DspDelayKind.Linear, 1, 0, 0), 0, 0f, 0f, 2048, new UniformRandomStream());

        (delay.Next(100), delay.Next(0)).ShouldBe((50, 50));
    }

    /// <summary>
    /// Water's amplifier: 4,410 samples at 1, then 80 ms down to 0.4, where it rests at 1640, a step short of 1639. So the next turn
    /// goes down again and not up: it fades once and stays.
    /// </summary>
    [Test]
    public void Next_WatersAmplifier_FadesOnceAndStays()
    {
        DspAmplifier amplifier = new(Parameters(1, 0, 0, 0, 10, 0.6f, 80), new UniformRandomStream());

        int[] heard = [.. Enumerable.Range(0, 44100).Select(_ => amplifier.Next(Impulse))];

        (heard[4411], heard[4413] < Impulse, heard[8100], heard[20000], heard[44099]).ShouldBe((4096, true, 1640, 1640, 1640));
    }

    [Test]
    public void Next_AnAmplifierWithAThreshold_ClipsAndMixes()
    {
        DspAmplifier clipped = new(Parameters(1, 0.01f, 1), new UniformRandomStream());
        DspAmplifier half = new(Parameters(1, 0.01f, 0.5f), new UniformRandomStream());
        DspAmplifier high = new(Parameters(1, 0.126f, 1), new UniformRandomStream());

        (clipped.Next(5000), clipped.Next(-5000), half.Next(5000), high.Next(5000)).ShouldBe((327, -327, 2663, 5000));
    }

    private static float[] Parameters(params float[] numbers)
    {
        Array.Resize(ref numbers, 16);
        return numbers;
    }

    /// <summary>Every sample an impulse is heard at.</summary>
    private static List<(int At, int Value)> Heard(IDspProcessor processor, int samples) =>
        [.. Enumerable.Range(0, samples).Select(at => (At: at, Value: processor.Next(at == 0 ? Impulse : 0))).Where(static at => at.Value != 0)];
}
