using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The clock a seek leaves: the playthrough's (D270, above Valve). TF2's `SkipToTick` leaves the clock its read loops
/// slammed — B876 session 5m reproduced it, and these tests asserted it — so a seek drew a few ticks off its playthrough;
/// the owner chose deterministic scrubbing, and every path now runs the playthrough's clock.
/// </summary>
/// <remarks>
/// The fixture: a prop stating every tick 100 to 400 (<see cref="SyntheticAnimatingProp.SlammedDemo"/>), the server
/// jumping 40 ahead from 300 so the playthrough slams there — a clock whose lag is not zero everywhere, so a seek's own
/// clock (which slammed in its read loops, 244 at 250 for a reload under TF2's rule) would differ from it.
/// </remarks>
public sealed class ClientClockSeekConformanceTests
{
    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

    /// <summary>
    /// **Every path's clock is the playthrough's instance** (D270): a reload from the file's start, a forward skip and a
    /// played frame all run <see cref="DemoTimeline.Clock"/>, so a sample kept under it stays good across a seek. The
    /// control: the playthrough's clock does slam at 300 (curtime 360 at 320), so it is a clock a seek's could differ from.
    /// </summary>
    [TestCase(double.NegativeInfinity, 250d, true)]
    [TestCase(200d, 400d, true)]
    [TestCase(250d, 251d, false)]
    public void ClockAfter_AnyPath_IsThePlaythroughsClock(double frameRead, double tick, bool skipping)
    {
        DemoTimeline timeline = Build(server => server >= 300 ? server + 40 : server);

        timeline.Clock.CurTickAt(320).ShouldBe(360d, "the control: the playthrough's clock slams");
        timeline.ClockAfter(timeline.Clock, frameRead, tick, skipping).ShouldBeSameAs(timeline.Clock);
    }

    private static readonly ModelResetConformanceTests.FixedFacts Facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
    {
        [Models[1]] = new([false], StaticProp: false, SequenceLoops: null),
    });

    private static DemoTimeline Build(Func<int, int> serverTick)
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];

        return DemoTimeline.Build(
            SyntheticAnimatingProp.SlammedDemo(
                serverTick,
                Models,
                [.. ticks.Select(_ => (bool?)null)],
                [.. ticks.Select(_ => (float?)null)],
                [.. ticks.Select(_ => (bool?)null)],
                [.. ticks.Select(_ => (int?)null)],
                [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)null, (int?)null))]),
            models: Facts);
    }
}
