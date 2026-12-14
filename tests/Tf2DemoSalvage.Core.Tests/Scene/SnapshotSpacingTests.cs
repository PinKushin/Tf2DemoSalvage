using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The snapshot spacing picked from the machine (D283 Q6, owner 2026-12-14): memory sets it, never under a second, and a
/// replay fast enough for an instant seek may space it wider.
/// </summary>
public sealed class SnapshotSpacingTests
{
    private const long Megabyte = 1_000_000L;

    [Test]
    public void Seconds_BeforeAnyMeasurement_IsOneSecond() =>
        new SnapshotSpacing(demoSeconds: 1000d, freeBytes: 8_000 * Megabyte).Seconds.ShouldBe(1d);

    /// <remarks>Two snapshots of 1 MB a demo second for 100 s is 200 MB, inside a quarter of 8 GB: every second.</remarks>
    [Test]
    public void Copied_ASnapshotTheBudgetHoldsEverySecondOf_StaysOneSecond()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);

        spacing.Copied(Megabyte);

        spacing.Seconds.ShouldBe(1d);
    }

    /// <remarks>
    /// The walk and the record each hold the demo once: 2 × 1,000 s × 50 MB over a quarter of 4 GB is 100 s.
    /// </remarks>
    [Test]
    public void Copied_ASnapshotTooLargeForEverySecond_SpacesByTheBudget()
    {
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: 4_000 * Megabyte);

        spacing.Copied(50 * Megabyte);

        spacing.Seconds.ShouldBe(100d, 0.000001d);
    }

    /// <remarks>Fifty demo seconds replayed in one second: a tenth of a second's seek replays five.</remarks>
    [Test]
    public void Replayed_FastEnoughForAnInstantSeek_SpacesWider()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);

        spacing.Replayed(demoSeconds: 50d, wallSeconds: 1d);

        spacing.Seconds.ShouldBe(5d, 0.000001d);
    }

    /// <remarks>Five demo seconds a second: a tenth of a second replays half of one, so the second stands.</remarks>
    [Test]
    public void Replayed_TooSlowForAnInstantSeek_StaysOneSecond()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);

        spacing.Replayed(demoSeconds: 5d, wallSeconds: 1d);

        spacing.Seconds.ShouldBe(1d);
    }

    /// <remarks>The wider of the two: memory's 100 s against speed's 5 s.</remarks>
    [Test]
    public void Seconds_MemoryAndSpeedBothMeasured_IsTheWider()
    {
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: 4_000 * Megabyte);

        spacing.Replayed(demoSeconds: 50d, wallSeconds: 1d);
        spacing.Copied(50 * Megabyte);

        spacing.Seconds.ShouldBe(100d, 0.000001d);
    }

    /// <remarks>Replays add up: 10 s in 1 s, then 90 s in 1 s, is 50 a second, so 5 s.</remarks>
    [Test]
    public void Replayed_TwoMeasurements_AreSummed()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);

        spacing.Replayed(demoSeconds: 10d, wallSeconds: 1d);
        spacing.Replayed(demoSeconds: 90d, wallSeconds: 1d);

        spacing.Seconds.ShouldBe(5d, 0.000001d);
    }

    /// <remarks>The largest snapshot copied decides, not the last one.</remarks>
    [Test]
    public void Copied_ASmallerSnapshotAfterALarger_KeepsTheLarger()
    {
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: 4_000 * Megabyte);

        spacing.Copied(50 * Megabyte);
        spacing.Copied(Megabyte);

        spacing.Seconds.ShouldBe(100d, 0.000001d);
    }

    [Test]
    public void Fixed_AfterMeasurements_KeepsItsSpacing()
    {
        SnapshotSpacing spacing = SnapshotSpacing.Fixed(5d);

        spacing.Copied(50_000 * Megabyte);
        spacing.Replayed(demoSeconds: 1000d, wallSeconds: 1d);

        spacing.Seconds.ShouldBe(5d);
    }

    [TestCase(double.NaN)]
    [TestCase(-1d)]
    public void Fixed_NotASpacing_Refuses(double seconds) =>
        Should.Throw<ArgumentOutOfRangeException>(() => SnapshotSpacing.Fixed(seconds));

    /// <remarks>No memory to spare takes no more snapshots, rather than the closest spacing there is.</remarks>
    [TestCase(0L)]
    [TestCase(-1L)]
    public void Copied_WithNoFreeMemory_TakesNoMore(long freeBytes)
    {
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes);

        spacing.Copied(50 * Megabyte);

        spacing.Seconds.ShouldBe(double.PositiveInfinity);
    }

    /// <remarks>
    /// A replay that slows after widening the spacing: 50 demo seconds in 1 s gave 5 s, and nothing more in 10 s brings the
    /// rate to 50 in 11, a speed term of about 0.45 s, under the floor. The next snapshot follows that, a second; with no
    /// gap left at 5 s, nothing is wider than the second.
    /// </remarks>
    [Test]
    public void Replayed_SlowerAfterWideningWithNoGapLeft_NarrowsBoth()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);
        spacing.Replayed(demoSeconds: 50d, wallSeconds: 1d);

        spacing.Replayed(demoSeconds: 0d, wallSeconds: 10d);

        spacing.Seconds.ShouldBe(1d);
        spacing.Widest.ShouldBe(1d);
    }

    /// <remarks>A 5 s gap left, then the spacing back at a second: the next follows the second, the widest is the gap.</remarks>
    [Test]
    public void Left_AGapWiderThanTheSpacingNow_IsTheWidest()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);

        spacing.Left(5d);
        spacing.Left(2d);

        spacing.Seconds.ShouldBe(1d);
        spacing.Widest.ShouldBe(5d);
    }

    /// <remarks>A replay timed at no wall time at all says nothing about speed, so the second stands.</remarks>
    [Test]
    public void Replayed_InNoWallTime_StaysOneSecond()
    {
        SnapshotSpacing spacing = new(demoSeconds: 100d, freeBytes: 8_000 * Megabyte);

        spacing.Replayed(demoSeconds: 50d, wallSeconds: 0d);

        spacing.Seconds.ShouldBe(1d);
    }

    [TestCase(double.NaN)]
    [TestCase(-1d)]
    public void Construct_NotADemoLength_Refuses(double demoSeconds) =>
        Should.Throw<ArgumentOutOfRangeException>(() => new SnapshotSpacing(demoSeconds, 8_000 * Megabyte));

    /// <remarks>The inputs read back together with the spacing they gave: 100 s from the memory term, 50 a second.</remarks>
    [Test]
    public void Inputs_AfterBothMeasurements_AreWhatThePickUsed()
    {
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: 4_000 * Megabyte);

        spacing.Copied(50 * Megabyte);
        spacing.Replayed(demoSeconds: 50d, wallSeconds: 1d);

        spacing.Inputs.ShouldBe((100d, 4_000 * Megabyte, 50 * Megabyte, 50d));
    }

    /// <remarks>
    /// A machine running this test has memory free, so the spacing is picked from a reading rather than from none. Not
    /// compared with a second reading: a collection between the two would move it.
    /// </remarks>
    [Test]
    public void ForMachine_ThisMachine_ReadsSomeFreeMemory() =>
        SnapshotSpacing.ForMachine(1000d).Inputs.FreeBytes.ShouldBeGreaterThan(0L);
}
