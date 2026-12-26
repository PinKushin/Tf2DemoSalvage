using System;
using System.Linq;

using Tf2DemoSalvage.Audio;

namespace Tf2DemoSalvage.Audio.Tests;

/// <summary>The bottom layer of TF2's room effect: the ramp, the filter and the delay line (B1020).</summary>
/// <remarks>
/// **Decompiled**, x64 engine.dll of 2026-12-23 (<c>I:</c>) and build 1007 (<c>G:</c>). Every value is a 32-bit int, <c>>> 12</c> rounds
/// toward minus infinity, and a float becomes an int by <c>cvttss2si</c>. The answers below are hand arithmetic from these:
///
/// <code>
/// RMP  I:0x18003ddb0, next I:0x18003dd10  step = range / trunc(seconds * 44100) with 20 bits of fraction; the call that would reach
///                                         the range ends it where it stood, so the target is never returned
/// FLT  I:0x18003b140, next I:0x18003aac0  K = 6.283185307 / 44100 / 2 (G:0x180361ec8), all in double; t = tan(fc * K);
///                                         A = (1 - t) / (1 + t); a1 = trunc(-4096 A); low b = trunc(2048 (1 - A)), high trunc(2048 (1 + A))
///                                         v = x - (a1 w >> 12); y = (b0 v + b1 w) >> 12; w = v
/// DLY  G:0x180034550, next I:0x1800351d0  a ring of D + 1; stored gain = clamp(4 trunc(4096 (1 - feedback)), 1024, 4096) of the gain asked
/// </code>
/// </remarks>
[TestFixture]
public sealed class DspPartsConformanceTests
{
    /// <summary>One millisecond is 44 samples: 88 in steps of 2, and the call that would give 88 gives 86 and ends it.</summary>
    [Test]
    public void Next_ARampUp_StopsOneStepShort()
    {
        DspRamp ramp = new(0.001f, 0, 88);

        int[] values = [.. Enumerable.Range(0, 43).Select(_ => ramp.Next())];

        (values[0], values[1], values[42], ramp.Done).ShouldBe((2, 4, 86, false));
        (ramp.Next(), ramp.Done, ramp.Next()).ShouldBe((86, true, 86));
    }

    /// <summary>Down from 100 to 12 is the same ramp taken away.</summary>
    [Test]
    public void Next_ARampDown_CountsAwayFromTheStart()
    {
        DspRamp ramp = new(0.001f, 100, 12);

        (ramp.Next(), ramp.Next()).ShouldBe((98, 96));
        for (int index = 0; index < 60; index++)
        {
            _ = ramp.Next();
        }

        (ramp.Next(), ramp.Done).ShouldBe((14, true));
    }

    /// <summary>A step of 0.5: the fraction is carried in 20 bits, so every second call moves.</summary>
    [Test]
    public void Next_AStepUnderOne_CarriesItsFraction()
    {
        DspRamp ramp = new(0.001f, 0, 22);

        (ramp.Next(), ramp.Next(), ramp.Next(), ramp.Next()).ShouldBe((0, 1, 1, 2));
    }

    /// <summary>No samples: the step is infinite, which <c>cvttss2si</c> makes the least int, and the first call ends it at the start.</summary>
    [Test]
    public void Next_ARampOfNoSamples_EndsWhereItStarted()
    {
        DspRamp ramp = new(0f, 7, 4096);

        (ramp.Next(), ramp.Done).ShouldBe((7, true));
    }

    /// <summary>No distance: over at the first call.</summary>
    [Test]
    public void Next_ARampOfNoRange_EndsAtOnce()
    {
        DspRamp ramp = new(0.1f, 5, 5);

        (ramp.Next(), ramp.Done).ShouldBe((5, true));
    }

    /// <summary>A quarter of the rate: t is a hair under 1, so a1 is 0 and both b are 2047, not 2048.</summary>
    [Test]
    public void Next_ALowPassAtAQuarterOfTheRate_AveragesTwoSamples()
    {
        Run(DspFilter.Design(0f, 11025f, 0f, 0f, 1f), 4096, 0, 0).ShouldBe([2047, 2047, 0]);
        Run(DspFilter.Design(0f, 11025f, 0f, 0f, 1f), -1, 0).ShouldBe([-1, -1]);
    }

    [Test]
    public void Next_AHighPassAtAQuarterOfTheRate_TakesTheDifference() =>
        Run(DspFilter.Design(1f, 11025f, 0f, 0f, 1f), 4096, 0, 0).ShouldBe([2048, -2048, 0]);

    /// <summary>1,800 Hz, the room template's darkest: a1 = -3160, b = 467, worked apart from the port.</summary>
    [Test]
    public void Next_ALowPassWithAPole_RingsByA1()
    {
        // v: 4096, 3160, 2438 (-(-3160 * 3160 >> 12), rounded down before the sign). y: 467; 467 * 7256 >> 12; 467 * 5598 >> 12.
        Run(DspFilter.Design(0f, 1800f, 0f, 0f, 1f), 4096, 0, 0).ShouldBe([467, 827, 638]);
    }

    /// <summary>Quality 1 is two filters in a row, and only the first has the gain.</summary>
    [Test]
    public void Next_TwoFiltersInARow_GiveTheGainToTheFirst()
    {
        Run(DspFilter.Design(0f, 11025f, 0f, 1f, 1f), 4096, 0, 0, 0).ShouldBe([1023, 2046, 1023, 0]);
        Run(DspFilter.Design(0f, 11025f, 0f, 1f, 2f), 4096, 0, 0, 0).ShouldBe([2046, 4092, 2046, 0]);
    }

    /// <summary>A width makes a band whatever the type says, of two filters at least: a high pass at the cutoff, a low pass above it.</summary>
    [Test]
    public void Design_AWidth_IsABandOfTwoAtLeast()
    {
        // The high pass at 11,025 gives 2048, -2048; the low pass at 22,050 passes both on: t is huge, A = -1, a1 = 4095, b = 4095.
        int[] band = Run(DspFilter.Design(0f, 11025f, 11025f, 0f, 1f), 4096, 0, 0);
        int[] low = Run(DspFilter.Design(0f, 22050f, 0f, 0f, 1f), 2048, -2048, 0);

        band.ShouldBe(low);
        band[0].ShouldBe(2047);
    }

    /// <summary>Type 2 with no width is a low pass: the engine asks only for 1 (I:0x18003b2a6).</summary>
    [Test]
    public void Design_ABandOfNoWidth_IsALowPass() =>
        Run(DspFilter.Design(2f, 11025f, 0f, 0f, 1f), 4096, 0).ShouldBe([2047, 2047]);

    [Test]
    public void Next_APlainLine_PassesTheInputAndRepeatsByItsFeedback() =>
        Run(new DspDelay(DspDelayKind.Plain, 2, 2048, 4096), 4096, 0, 0, 0, 0).ShouldBe([4096, 0, 2048, 0, 1024]);

    [Test]
    public void Next_AnAllPassLine_FeedsForwardAndBack() =>
        Run(new DspDelay(DspDelayKind.AllPass, 2, 2048, 4096), 4096, 0, 0, 0, 0).ShouldBe([-2048, 0, 3072, 0, 1536]);

    /// <summary>The filter's own b carry the feedback: trunc(2047 * 0.5) = 1023.</summary>
    [Test]
    public void Next_ALowPassLine_FiltersWhatItFeedsBack() =>
        Run(new DspDelay(DspDelayKind.LowPass, 1, 2048, 4096, cutoff: 11025f), 4096, 0, 0).ShouldBe([4096, 1023, 1278]);

    /// <summary>A linear line's gain is not asked (it is stored as 1), and no input passes at once.</summary>
    [Test]
    public void Next_ALinearLine_OnlyDelays() =>
        Run(new DspDelay(DspDelayKind.Linear, 2, 2048, 1024), 4096, 0, 0, 0, 0).ShouldBe([0, 0, 4096, 0, 0]);

    [Test]
    public void Next_AFilteredLinearLine_DelaysAndFiltersOnce() =>
        Run(new DspDelay(DspDelayKind.FilteredLinear, 1, 2048, 1024, cutoff: 11025f), 4096, 0, 0, 0).ShouldBe([0, 1023, 1023, 0]);

    /// <summary>
    /// A feedback of 0.9 stores a gain of 4 * 409, where 4096 - 3686 is 410: the engine divides by 1 / (1 - feedback) made a float, in
    /// double, and cuts what falls short. Past 0.94 the floor of a quarter holds; at three quarters and under it is as asked.
    /// </summary>
    /// <param name="feedback">In 4096ths.</param>
    /// <param name="gain">In 4096ths.</param>
    /// <param name="expected">What an impulse of 4,096 gives at once.</param>
    [TestCase(3686, 4096, 1636)]
    [TestCase(3481, 4096, 2460)]
    [TestCase(3973, 4096, 1024)]
    [TestCase(3072, 2048, 2048)]
    [TestCase(3686, 0, 1636)]
    public void Next_ALongTail_IsTurnedDown(int feedback, int gain, int expected) =>
        Run(new DspDelay(DspDelayKind.Plain, 2, feedback, gain), 4096)[0].ShouldBe(expected);

    /// <summary>A ring of one: what was written last call, so no delay is a delay of one.</summary>
    [Test]
    public void Next_ALineOfNoDelay_IsALineOfOne() =>
        Run(new DspDelay(DspDelayKind.Plain, 0, 2048, 4096), 4096, 0, 0).ShouldBe([4096, 2048, 1024]);

    private static int[] Run(IDspProcessor processor, params int[] input) => Array.ConvertAll(input, processor.Next);
}
