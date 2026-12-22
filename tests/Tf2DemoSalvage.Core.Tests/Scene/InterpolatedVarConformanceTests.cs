using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `CInterpolatedVarArrayBase` (`interpolatedvar.h`): `NoteChanged` appends whatever the value and flushes newer entries
/// (`:627-671`, `:699-737`), "identical" is `memcmp` (`:22-23`, `:636`), `Reset` seeds three entries (`:740-751`), the prune
/// keeps the first entry older than the cut and two more (`:782-795`), `GetInterpolationInfo` splines only without
/// `INTERPOLATE_LINEAR_ONLY` (`:851`), and `Interpolate` extrapolates only when no packet arrived since the last latch
/// (`:997-1025`, `:1345-1368`).
/// </summary>
public sealed class InterpolatedVarConformanceTests
{
    private static InterpolatedVar Noted(params (float Time, float Value)[] entries)
    {
        InterpolatedVar variable = new(1);
        foreach ((float time, float value) in entries)
        {
            variable.NoteChanged(0f, time, 0f, [value], time);
        }

        return variable;
    }

    /// <summary>
    /// `GetDerivative_SmoothVelocity` (`interpolatedvar.h:1081-1147`) with three entries spaced a second apart, read half way
    /// between the newer two: `_Derivative_Hermite_SmoothVelocity` (`:1491-1506`) lerps the two segments' slopes, 10 and 20.
    /// Its `TimeFixup_Hermite` result is never read, so the oldest entry's raw time is the one divided by.
    /// </summary>
    [Test]
    public void SmoothVelocity_BetweenThreeEntries_LerpsTheTwoSegmentSlopes()
    {
        InterpolatedVar variable = Noted((1f, 0f), (2f, 10f), (3f, 30f));
        float[] velocity = [-1f];

        variable.SmoothVelocity(2.75f, 0.25f, velocity, extrapolation: 0f);

        velocity[0].ShouldBe(15f);
    }

    /// <summary>`_Derivative_Linear` (`:1509-1530`) when only two entries bracket the target.</summary>
    [Test]
    public void SmoothVelocity_BetweenTwoEntries_IsTheSegmentSlope()
    {
        InterpolatedVar variable = Noted((1f, 0f), (3f, 10f));
        float[] velocity = [-1f];

        variable.SmoothVelocity(2.75f, 0.25f, velocity, extrapolation: 0f);

        velocity[0].ShouldBe(5f);
    }

    /// <summary>
    /// Past the newest entry with extrapolation allowed: the last segment's slope, ramped linearly to zero between one and
    /// two `cl_extrapolate_amount`s past the newest entry (`:1124-1141`). Without extrapolation, `_Derivative_Linear` of an
    /// entry with itself is zero.
    /// </summary>
    [TestCase(2.25f, 0f, 10f)]
    [TestCase(2.625f, 0f, 5f)]
    [TestCase(3.25f, 0f, 0f)]
    [TestCase(2.25f, null, 0f)]
    [TestCase(2.25f, 2.1f, 0f)]
    public void SmoothVelocity_PastTheNewestEntry_ExtrapolatesTheLastSlopeAndRampsIt(float currentTime, float? lastTimeStamp, float expected)
    {
        InterpolatedVar variable = Noted((1f, 0f), (2f, 10f));
        float[] velocity = [-1f];

        variable.SmoothVelocity(currentTime, 0.25f, velocity, lastTimeStamp);

        velocity[0].ShouldBe(expected);
    }

    [Test]
    public void NoteChanged_AnEarlierChangeTime_FlushesEveryNewerEntry()
    {
        InterpolatedVar variable = Noted((1f, 1f), (2f, 2f), (3f, 3f));

        variable.NoteChanged(0f, 1.5f, 0f, [9f], null);

        variable.Count.ShouldBe(2);
        variable.ChangeTimeAt(0).ShouldBe(1.5f);
        variable.ChangeTimeAt(1).ShouldBe(1f);
    }

    [Test]
    public void NoteChanged_TheSameValue_SaysIdenticalAndStillAppends()
    {
        InterpolatedVar variable = Noted((1f, 4f));

        variable.NoteChanged(0f, 2f, 0f, [4f], null).ShouldBeFalse();

        variable.Count.ShouldBe(2);
    }

    [Test]
    public void NoteChanged_NegativeZeroAfterZero_Differs()
    {
        InterpolatedVar variable = Noted((1f, 0f));

        variable.NoteChanged(0f, 2f, 0f, [-0f], null).ShouldBeTrue();
    }

    [Test]
    public void NoteChanged_WithAPacketTimestamp_NotesTheLastNetworkedTime()
    {
        InterpolatedVar variable = Noted((1f, 4f));

        variable.NoteChanged(0f, 2f, 0f, [5f], 7.5f);
        variable.NoteChanged(0f, 3f, 0f, [6f], null);

        variable.LastNetworkedTime.ShouldBe(7.5f);
    }

    [Test]
    public void Reset_AnyHistory_LeavesThreeEntriesOfTheValueAtCurtime()
    {
        InterpolatedVar variable = Noted((1f, 1f), (2f, 2f), (3f, 3f), (4f, 4f));

        variable.Reset(10f, [8f]);

        variable.Count.ShouldBe(3);
        for (int index = 0; index < 3; index++)
        {
            variable.ChangeTimeAt(index).ShouldBe(10f);
            variable.ValuesAt(index)[0].ShouldBe(8f);
        }
    }

    [Test]
    public void Interpolate_WithSixEntries_PrunesToTheFirstOlderThanTheCutAndTwoMore()
    {
        InterpolatedVar variable = Noted((1f, 1f), (2f, 2f), (3f, 3f), (4f, 4f), (5f, 5f), (6f, 6f));
        float[] live = [0f];

        // Target 5.5, cut 5.45: entry 5 (index 1) is the first older, so 6, 5, 4 and 3 stay.
        variable.Interpolate(5.6f, 0.1f, live, [], [], null);

        variable.Count.ShouldBe(4);
        variable.ChangeTimeAt(3).ShouldBe(3f);
    }

    [Test]
    public void Interpolate_PastTheNewestWithNoPacketSince_ExtrapolatesFromTheLastTwo()
    {
        InterpolatedVar variable = Noted((1f, 0f), (2f, 10f));
        float[] live = [0f];

        variable.Interpolate(2.2f, 0.1f, live, [], [], extrapolation: 2f);

        live[0].ShouldBe(11f, 0.001f);
    }

    [Test]
    public void Interpolate_PastTheNewestByASecond_ExtrapolatesAQuarterSecondAtMost()
    {
        InterpolatedVar variable = Noted((1f, 0f), (2f, 10f));
        float[] live = [0f];

        // amount = min(2.9 - 2, 0.25); Lerp(1 + amount / (2 - 1), 0, 10) (interpolatedvar.h:1345-1368).
        variable.Interpolate(3f, 0.1f, live, [], [], extrapolation: 2f);

        live[0].ShouldBe(12.5f, 0.001f);
    }

    [Test]
    public void Interpolate_AnglesAcrossTheWrap_SlerpTheShortWayInsteadOfSplining()
    {
        InterpolatedVar variable = new(3) { Angles = true };
        variable.NoteChanged(0f, 0f, 0f, [0f, 340f, 0f], null);
        variable.NoteChanged(0f, 1f, 0f, [0f, 350f, 0f], null);
        variable.NoteChanged(0f, 2f, 0f, [0f, 10f, 0f], null);
        float[] live = new float[3];

        // Three entries would spline a vector; Lerp_Hermite<QAngle> is Lerp<QAngle>, a slerp (lerp_functions.h:103-108).
        variable.Interpolate(1.6f, 0.1f, live, [], [], null);

        MathF.Cos(live[1] * MathF.PI / 180f).ShouldBe(1f, 0.0001f);
        MathF.Abs(live[0]).ShouldBeLessThan(0.001f);
    }

    [Test]
    public void Interpolate_EqualAngles_WritesTheStartExactly()
    {
        InterpolatedVar variable = new(3) { Angles = true };
        variable.NoteChanged(0f, 1f, 0f, [12.3f, 45.6f, 7.8f], null);
        variable.NoteChanged(0f, 2f, 0f, [12.3f, 45.6f, 7.8f], null);
        float[] live = new float[3];

        variable.Interpolate(1.6f, 0.1f, live, [], [], null);

        live.ShouldBe([12.3f, 45.6f, 7.8f]);
    }

    [Test]
    public void RestoreToLastNetworked_AfterALatchWithoutATimestamp_WritesTheLastStampedValue()
    {
        InterpolatedVar variable = Noted((1f, 4f));
        variable.NoteChanged(0f, 2f, 0f, [5f], null);
        float[] live = [99f];

        variable.RestoreToLastNetworked(live);

        live[0].ShouldBe(4f);
    }

    [TestCase(3f)]
    [TestCase(null)]
    public void Interpolate_PastTheNewestAfterAPacketOrWithoutAContext_HoldsTheNewest(float? lastTimeStamp)
    {
        InterpolatedVar variable = Noted((1f, 0f), (2f, 10f));
        float[] live = [0f];

        variable.Interpolate(2.2f, 0.1f, live, [], [], lastTimeStamp);

        live[0].ShouldBe(10f);
    }

    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Info_ThreeSpacedEntries_SplinesUnlessLinearOnly(bool linearOnly, bool hermite)
    {
        InterpolatedVar variable = new(1) { LinearOnly = linearOnly };
        variable.NoteChanged(0f, 1f, 0f, [1f], null);
        variable.NoteChanged(0f, 2f, 0f, [2f], null);
        variable.NoteChanged(0f, 3f, 0f, [3f], null);

        variable.Info(2.5f, out InterpolationInfo info).ShouldBeTrue();

        info.Hermite.ShouldBe(hermite);
        info.Frac.ShouldBe(0.5f);
    }

    /// <remarks>
    /// `CSimpleRingBuffer` (`interpolatedvar.h:304-429`) wraps, grows and is inserted into; whatever its rows do, the entries
    /// are those of a list with the same adds and drops. 2,000 seeded steps: adds at the head and in changetime order, clocks
    /// moved back, prunes and clears. The controls: it grew past its four starting rows, and was emptied and refilled.
    /// </remarks>
    [Test]
    public void AddToHead_ManyAddsDropsAndClears_HoldsWhatAListWould()
    {
#pragma warning disable CA5394 // A seeded sequence of steps, not a secret.
        Random random = new(20261222);
        InterpolatedVar variable = new(2);
        List<(float Time, float A, float B)> list = [];
        InterpolatedVar copy = variable.Copy();
        List<(float Time, float A, float B)> copied = [];
        float now = 1f;
        int most = 0;
        int clears = 0;

        for (int step = 0; step < 2000; step++)
        {
            now += random.NextSingle() * 0.02f;
            float time = random.Next(8) == 0 ? now - (random.NextSingle() * 0.1f) : now;
            (float a, float b) = (random.NextSingle(), random.NextSingle());

            switch (random.Next(40))
            {
                case 0:
                    variable.ClearHistory();
                    list.Clear();
                    clears++;
                    break;

                case < 8:
                    variable.AddToHead(time, [a, b], flushNewer: false);
                    int slot = list.FindIndex(entry => entry.Time <= time);
                    list.Insert(slot < 0 ? list.Count : slot, (time, a, b));
                    break;

                default:
                    variable.NoteChanged(now, time, 0.1f, [a, b], null);
                    list = [(time, a, b), .. list.SkipWhile(newer => newer.Time + 0.0001f > time)];
                    int older = list.FindIndex(entry => entry.Time < now - 0.1f - InterpolatedVar.ExtraHistory);
                    list = older < 0 ? list : [.. list.Take(older + 3)];
                    break;
            }
#pragma warning restore CA5394

            most = Math.Max(most, variable.Count);
            Entries(variable).ShouldBe(list, $"step {step}");

            // A copy, wherever the newest row stands, keeps what it was made with while the original goes on.
            Entries(copy).ShouldBe(copied, $"the copy at step {step}");
            (copy, copied) = (variable.Copy(), [.. list]);
        }

        static IEnumerable<(float Time, float A, float B)> Entries(InterpolatedVar of) =>
            Enumerable.Range(0, of.Count).Select(index => (of.ChangeTimeAt(index), of.ValuesAt(index)[0], of.ValuesAt(index)[1]));

        most.ShouldBeGreaterThan(8, "the control: grown twice");
        clears.ShouldBeGreaterThan(10, "the control");
        Should.Throw<ArgumentOutOfRangeException>(() => variable.ChangeTimeAt(variable.Count));
    }

    [Test]
    public void Copy_ThenNoteChanged_LeavesTheCopyAsItWas()
    {
        InterpolatedVar variable = Noted((1f, 1f), (2f, 2f));
        InterpolatedVar copy = variable.Copy();

        variable.NoteChanged(0f, 3f, 0f, [3f], null);
        variable.ValuesAt(1)[0] = 99f;

        copy.Count.ShouldBe(2);
        copy.ValuesAt(0)[0].ShouldBe(2f);
        copy.LastNetworkedTime.ShouldBe(2f);
    }
}
