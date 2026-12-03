using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The decode's progress reports run during it, and an exception from one stops it (B876 review 7: the checkpoint pass
/// cancels its own decode through them, so a demo switch does not keep a second timeline decoding for up to 103 s).
/// </summary>
public sealed class DemoTimelineBuildProgressTests
{
    /// <summary>
    /// A prop stating every tick 100-400: the reports climb before the end, and a report that throws ends the decode there,
    /// with no further report. The control: an uninterrupted decode reports its whole climb to 1.
    /// </summary>
    [Test]
    public void Build_AProgressReportThatThrows_StopsTheDecodeThere()
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)null)],
            [.. ticks.Select(_ => (float?)null)],
            [.. ticks.Select(_ => (bool?)null)],
            [.. ticks.Select(_ => (int?)null)],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)null, (int?)null))]);
        List<double> whole = [];
        DemoTimeline.Build(demo, whole.Add);
        whole.Where(fraction => fraction is > 0d and < 1d).ShouldNotBeEmpty("the control: reports run during the decode");

        List<double> cut = [];

        Should.Throw<OperationCanceledException>(() => DemoTimeline.Build(demo, fraction =>
        {
            cut.Add(fraction);

            if (fraction > 0d)
            {
                throw new OperationCanceledException();
            }
        }));

        cut.ShouldNotContain(1d);
    }
}
