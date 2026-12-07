using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A pruned floor asked again allocates nothing (B920 port, part 3).</summary>
public sealed class PrunedFloorAllocationTests
{
    /// <summary>
    /// The sweep's generated tracks asked for the origin's target and floor at every frame, a pass to warm the memos and
    /// then three measured. Red before the port's part 3 at 70,616 bytes a pass, 104 for each of 679 floors: the replay
    /// start's closure, which `PrunedFloor` built on every call because its lambda captured parameters; the rule's three
    /// capturing delegates were removed beside it. The minimum of the three is asserted (a thread's counter can count the
    /// runtime's own work, `docs/memory/a-thread-allocation-counter-counts-the-runtime.md`): a per-call allocation shows
    /// in each, so the minimum still catches it. The control: floors were asked in the measured passes.
    /// </summary>
    [Test]
    public void TargetFor_AFloorAskedAgain_AllocatesNothing()
    {
        List<(ScenePropTrack Track, int Last)> tracks = [];

        for (int seed = 0; seed < 20; seed++)
        {
            byte[] demo = CheckpointWindowSweepConformanceTests.Generate(
                new Random(seed), seed % 2 == 1, out int last, out Dictionary<int, int> _, false);
            tracks.Add((CheckpointWindowSweepConformanceTests.Prop(
                DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts)), last));
        }

        Pass(tracks);
        long[] readings = new long[3];
        int floors = 0;

        for (int pass = 0; pass < readings.Length; pass++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            floors = Pass(tracks);
            readings[pass] = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        floors.ShouldBe(679, "the control: the floors asked");
        readings.Min().ShouldBe(0L, $"bytes per pass: {string.Join(", ", readings)}");
    }

    private static int Pass(List<(ScenePropTrack Track, int Last)> tracks)
    {
        int floors = 0;

        foreach ((ScenePropTrack track, int last) in tracks)
        {
            for (int tick = 1; tick <= last; tick++)
            {
                track.TargetFor(track.Simulation, tick, track.Interpolation, ScenePropTrack.OriginVariable, out int? floor);
                floors += floor is null ? 0 : 1;
            }
        }

        return floors;
    }
}
