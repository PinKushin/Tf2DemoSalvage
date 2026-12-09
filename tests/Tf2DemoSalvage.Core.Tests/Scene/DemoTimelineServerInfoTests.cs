using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The timeline's `svc_ServerInfo` reader takes the interval only in `ProcessServerInfo`'s range
/// (<see cref="DemoHost.AcceptsTickInterval"/>, finding 118), and reads the map either way.
/// </summary>
public sealed class DemoTimelineServerInfoTests
{
    /// <summary>In range, the interval is the timeline's; out of range (`0.1f` is above the double 0.1), it is not.</summary>
    [TestCase(0.05f, true)]
    [TestCase(0.1f, false)]
    [TestCase(0.0009f, false)]
    public void Build_AServerInfoInterval_IsTakenOnlyInTheEnginesRange(float interval, bool taken)
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(interval));

        (BitConverter.SingleToInt32Bits(timeline.IntervalPerTick) == BitConverter.SingleToInt32Bits(interval)).ShouldBe(taken);
        timeline.LevelName.ShouldBe("cp_process_final");
    }

    /// <summary>
    /// The checkpoint walk's clock pass reads `svc_ServerInfo` too, for the reach's interval: two refused intervals reach
    /// as far as each other, since neither is taken. The control: a taken interval reaches differently, so the reach does
    /// read the interval.
    /// </summary>
    [Test]
    public void Walk_TwoRefusedServerInfoIntervals_ReachAlike()
    {
        WindowReach refused = Reach(0.1f);

        Reach(0.0009f).ShouldBe(refused);
        Reach(0.03f).ShouldNotBe(refused);
    }

    private static WindowReach Reach(float interval) =>
        DemoTimeline.Checkpoints.Walk(Demo(interval), 2, new WindowSettings())!.Reach;

    private static byte[] Demo(float interval) => SyntheticPlayer.DemoOfInterpolationFrames(
        interval, new SyntheticPlayer.InterpolationSnapshot(0, Updated: true, NoInterp: 0));
}
