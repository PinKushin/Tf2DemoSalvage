using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// **What the kept simulation time draws** (B880 review 9, item 1): a prop that starts moving while its simulation time is
/// one an earlier update wrote is latched with that time — `PostDataUpdate` latches on the moved origin and
/// `GetLastChangeTime` stamps it with the kept `m_flSimulationTime` (`c_baseentity.cpp:2570-2590`, `:5964-5991`).
/// </summary>
/// <remarks>
/// Measured with the `latch-drawn` probe on `z1800`, `PropsAt` stepped every 11 ticks: of 1,512,067 drawn places, 16
/// differ between the re-decoded times (before B880 review 8, `1a074aa16`) and the kept ones (review 8 and 9, identical
/// there — a SourceTV recording's demo and server clocks do not drift). All 16 sit where a still prop starts to move; none
/// of the 87,233 keyframes whose stamp moved is itself a moving one. Entity 739 at 11204 is the largest in the plane:
/// kept, it is drawn at (660.256, -1288.277), at its next stop (660.031, -1288.531 at 11215); re-decoded, the stamp of
/// the stationary entry before the move had been dragged to the packet, and it was drawn 9 and 10 units back along the
/// path at (669.263, -1278.062) — the control, which this assertion must not meet.
/// </remarks>
public sealed class KeptSimulationTimeCorpusTests
{
    /// <summary>A prop whose move begins under a kept simulation time (z1800).</summary>
    private const int Entity = 739;

    private const int Tick = 11204;

    [Test]
    public void PropsAt_APropStartingToMoveUnderAKeptTime_IsDrawnWhereTheKeptStampPutsIt()
    {
        if (Corpus.Demo("z1800") is not { } path)
        {
            Assert.Ignore("z1800.dem is not available");
            return;
        }

        DemoTimeline timeline = TimelineCache.For(path);
        List<SceneProp> drawn = [];

        timeline.PropsAt(Tick, drawn);

        ScenePose pose = drawn.SingleOrDefault(prop => prop.EntityIndex == Entity).ShouldNotBeNull($"entity {Entity} drawn at {Tick}").Pose;

        pose.X.ShouldBe(660.256f, 0.01f, "the kept stamp: the move is all but over");
        pose.Y.ShouldBe(-1288.277f, 0.01f);
        System.Math.Abs(pose.X - 669.263f).ShouldBeGreaterThan(1f, "the re-decoded stamp drew it 9 units back along the path");
    }

    // The POV case (entity 534 at 13,596 on `tf2-2026-pub-pov-clean`, review 10 item 2) is now synthetic, D38:
    // `ClientClockTimelineTests.PropsAt_ADriftInsideTheLimit_DrawsAtTheFirstOffsetsTarget` (B880 review 12d, item 3).
}
