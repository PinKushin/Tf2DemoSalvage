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
/// Measured with the `latch-drawn` probe (deleted in D283 group H; finding 118 "Group H, probes" says how to restore it) on `z1800`, `PropsAt` stepped every 11 ticks: of 1,512,067 drawn places, 16
/// differ between the re-decoded times (before B880 review 8, `1a074aa16`) and the kept ones (review 8 and 9, identical
/// there — a SourceTV recording's demo and server clocks do not drift). All 16 sit where a still prop starts to move; none
/// of the 87,233 keyframes whose stamp moved is itself a moving one. Entity 739 at 11204 was the largest in the plane:
/// kept, it was drawn at (660.256, -1288.277); re-decoded, 9 and 10 units back at (669.263, -1278.062).
/// **Corrected (B876 review 7)**: entity 739 is a sentry whose "move" at 11202 is a PVS RE-ENTRY (out of the PVS at 10998),
/// and since B876 review 5's B5 a re-entry latches while dormant and is not listed (the test below), so it draws its
/// network origin (660.031, -1288.531) until its next update lists it. The kept-stamp reading this class was written for
/// no longer reaches this entity; it stays a real-bytes regression for the re-entry.
/// </remarks>
public sealed class KeptSimulationTimeCorpusTests
{
    /// <summary>A prop whose move begins under a kept simulation time (z1800).</summary>
    private const int Entity = 739;

    private const int Tick = 11204;

    [Test]
    public void PropsAt_APropReenteringThePvsUnderAKeptTime_IsDrawnAtItsNetworkOrigin()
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

        // **Not interpolated: a PVS re-entry** (B876 review 7; corrected): the sentry's track runs from 1886, it left the PVS
        // before 10998 and re-entered at 11202. `CL_ProcessPacketEntities` (engine.dll x64 `0x180089550`) runs that update's
        // `PostDataUpdate` — whose latch asks `ShouldInterpolate`, `IsVisible()` false while dormant — before
        // `NotifyShouldTransmit( SHOULDTRANSMIT_START )` wakes it (`c_baseentity.cpp:2082-2085`, `:2832-2835`), so it is not
        // listed until its next update (11206) and draws its network origin. 660.256 was the slide from where it was last seen
        // before leaving — what this test asserted until B876 review 5's B5 — and is now the control.
        pose.X.ShouldBe(660.031f, 0.01f, "the re-entry's own origin, uninterpolated");
        pose.Y.ShouldBe(-1288.531f, 0.01f);
        System.Math.Abs(pose.X - 660.256f).ShouldBeGreaterThan(0.1f, "the control: not slid in from where it left the PVS");
    }

    // The POV case (entity 534 at 13,596 on `tf2-2026-pub-pov-clean`, review 10 item 2) is now synthetic, D38:
    // `ClientClockTimelineTests.PropsAt_ADriftInsideTheLimit_DrawsAtTheFirstOffsetsTarget` (B880 review 12d, item 3).
}
