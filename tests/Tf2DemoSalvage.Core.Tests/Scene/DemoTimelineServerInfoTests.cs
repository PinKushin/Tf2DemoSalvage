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
        timeline.AtTheEnd().LevelName.ShouldBe("cp_process_final");
    }

    private static byte[] Demo(float interval) => SyntheticPlayer.DemoOfInterpolationFrames(
        interval, new SyntheticPlayer.InterpolationSnapshot(0, Updated: true, NoInterp: 0));
}
