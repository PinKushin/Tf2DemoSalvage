using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What a straight build of a demo answers. Moved here from the checkpoint window tests when the windows went (D283 group G):
/// these two were about the build, not about a window.
/// </summary>
public sealed class DemoTimelineBuildTests
{
    /// <summary>A demo with no `dem_datatables` decodes nothing, but the demo player still reads it to `dem_stop` (B937 review 4).</summary>
    [Test]
    public void Build_ADemoWithoutDataTables_StillReportsItsStopTick()
    {
        byte[] walk = SyntheticPlayer.DemoOverTicks(0.015f, (10, 0f, 0f));
        byte[] demo = DemoWriter.Write(
            DemoHeader.Parse(walk.AsSpan(0, DemoHeader.SizeBytes)),
            [
                new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty),
                new DemoCommand(DemoCommandType.ConsoleCmd, 40, "echo\0"u8.ToArray()),
                new DemoCommand(DemoCommandType.Stop, 40, ReadOnlyMemory<byte>.Empty),
            ]);

        DemoTimeline timeline = DemoTimeline.Build(demo);

        timeline.LastTick.ShouldBe(0, "the control: nothing decoded");
        timeline.PreRead.StopTick.ShouldBe(40);
    }
}
