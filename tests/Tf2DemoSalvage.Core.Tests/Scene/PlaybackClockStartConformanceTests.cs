using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Where a client-side clock starts on the playthrough, the one clock every path draws (D270): the playback halves of the
/// seek-clock tests D270 removed, so the rules they guarded stay guarded.
/// </summary>
public sealed class PlaybackClockStartConformanceTests
{
    private const float Interval = 0.015f;

    /// <summary>
    /// **A frame reset counts from the tick that reads it** (`ResetClientsideFrame` is `SetCycle( 0 )` alone,
    /// <c>c_baseanimating.h:348</c>, run from the deferred `OnDataChanged`, <c>c_baseanimating.cpp:5021-5028</c>; that
    /// frame's `FrameAdvance` then spans back to the frame before's curtime, <c>:5480-5493</c>, <c>:5525</c>). The engine's
    /// answer is the frame rate's: one tick back at 66 fps, nearer the reading tick the faster it runs. The viewer takes the
    /// fast limit — the reading tick — which is deterministic (D270) and within a tick of TF2 at any real frame rate.
    /// Server-animated 100 to 229, flipped client-side at 230, reset at 240: the clock runs from 240.
    /// </summary>
    [Test]
    public void PropsAt_AFrameResetOnThePlaythrough_CountsFromTheTickThatReadsIt()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 230))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)(tick >= 240))],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        pose.ClockStart.ShouldBe(ClientClockStart.FrameReset, "the instrument: the reset owns the clock");
        pose.PlayedAtSeconds.ShouldBe(240 * (double)Interval, 1e-6);
    }

    /// <summary>
    /// **A networked `m_flAnimTime` ahead of the flip frame's curtime holds the seed on the playthrough** (B876 review 6,
    /// R2): `FrameAdvance` returns without advancing or restamping while <c>curtime − m_flAnimTime &lt;= 0.001</c>
    /// (<c>c_baseanimating.cpp:5480-5485</c>). Server-animated 100 to 149, each update stating `m_flAnimTime`
    /// <paramref name="ahead"/> ticks past its packet (a server whose simulation time leads what the client's curtime has
    /// reached); flipped client-side at 150, the last networked time is 149 + ahead: the clock runs from the later of it and
    /// the flip. The control states the packet's own time: measured from the flip.
    /// </summary>
    [TestCase(9, 158)]
    [TestCase(0, 150)]
    public void PropsAt_AFlipBehindItsNetworkedAnimTime_HoldsTheSeedUntilThatTime(int ahead, int from)
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.AnimTimedDemo(
            server => server,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 150))],
            [.. ticks.Select(tick => tick < 150 ? (int?)(tick + ahead) : null)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        List<SceneProp> props = [];

        timeline.PropsAt(170, props);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        pose.ClockStart.ShouldBe(ClientClockStart.Flip, "the instrument: the flip owns the clock");
        pose.FlipAnimTimeSeconds.ShouldBe((149 + ahead) * (double)Interval, 1e-6, "the instrument: the last networked time");
        pose.PlayedAtSeconds.ShouldBe(from * (double)Interval, 1e-6);
    }
}
