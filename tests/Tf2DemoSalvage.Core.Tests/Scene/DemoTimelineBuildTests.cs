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
        timeline.StopTick.ShouldBe(40);
    }

    /// <remarks>
    /// **A player is sampled from the occupant of his slot AT the tick** (review item 4): slot 1 is one player from 10 to
    /// 30 and another from 40 to 60. At 20.5 the drawn position is the first occupant's interpolated one — not the frame's
    /// raw position, which is what a lookup of the slot's LAST occupant (not alive at 20.5) falls back to.
    /// </remarks>
    [Test]
    public void PlayersAt_InAReusedSlotBeforeItsLastOccupant_SamplesTheOccupantThen()
    {
        DemoTimeline whole = DemoTimeline.Build(SyntheticPlayer.DemoOfAReusedSlot(
            0.015f,
            [
                .. Enumerable.Range(10, 21).Select(tick => (tick, tick * 4f, 1)),
                .. Enumerable.Range(40, 21).Select(tick => (tick, -tick * 4f, 2)),
            ]));
        ScenePose expected = whole.TrackFor(1, 20.5).ShouldNotBeNull("the control: an occupant is alive at 20.5").At(20.5).ShouldNotBeNull();
        whole.PlayerTracks.Count(track => track.EntityIndex == 1).ShouldBe(2, "the control: the slot was reused");

        List<ScenePlayer> players = [];
        whole.PlayersAt(20.5, players);

        players.ShouldHaveSingleItem().X.ShouldBe(expected.X);
        expected.X.ShouldNotBe(whole.PlayersAt(20).Single().X, "the control: interpolated is not the frame's own");
    }
}
