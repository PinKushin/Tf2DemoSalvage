using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The demo's `svc_ServerInfo` reader takes the interval only in `ProcessServerInfo`'s range
/// (<see cref="DemoHost.AcceptsTickInterval"/>, finding 118), and reads the map either way.
/// </summary>
public sealed class TickIntervalServerInfoTests
{
    /// <summary>In range, the interval is the demo's; out of range (`0.1f` is above the double 0.1), it is not.</summary>
    [TestCase(0.05f, true)]
    [TestCase(0.1f, false)]
    [TestCase(0.0009f, false)]
    public void Build_AServerInfoInterval_IsTakenOnlyInTheEnginesRange(float interval, bool taken)
    {
        // The played host's own: `PlayedDemo.IntervalPerTick` is the pre-read's, which has its own test.
        DemoHost host = PlayedDemo.Build(Demo(interval)).AtTheEnd();

        (BitConverter.SingleToInt32Bits(host.IntervalPerTick) == BitConverter.SingleToInt32Bits(interval)).ShouldBe(taken);
        host.LevelName.ShouldBe("cp_process_final");
    }

    private static byte[] Demo(float interval) => SyntheticPlayer.DemoOfInterpolationFrames(
        interval, new SyntheticPlayer.InterpolationSnapshot(0, Updated: true, NoInterp: 0));
}
