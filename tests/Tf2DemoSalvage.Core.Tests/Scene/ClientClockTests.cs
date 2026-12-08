using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The engine's playback clock against the demo's (B880 review 10): each packet's <c>net_Tick</c> sets the client tick
/// (<c>CClockDriftMgr::SetServerTick</c>, engine.dll <c>0x180165fa0</c>), so a frame draws at its newest packet's server
/// time plus the ticks since, and every target is moved back by how far that clock has fallen behind the demo's.
/// </summary>
public sealed class ClientClockTests
{
    /// <summary>
    /// **Steps within the drift limit move nothing; a jump past it slams** (B880 review 11). Hand-computed from
    /// <c>SetServerTick</c> (<c>0x180165fa0</c>) at 66.67 Hz, limit <c>(int)(0.15 / 0.015 + 0.5)</c> = 10: the first
    /// <c>net_Tick</c> slams (client tick 0) and fixes the offset −900; offsets −901 and −902 differ by 1 and 2; −875
    /// differs by 25 and slams (lag 25); in the burst at 130 the offsets −876…−885 stay within 10 of −875, −886 differs by
    /// 11 and slams (lag 14); −877 at 140 is 9 from −886 and moves nothing.
    /// </summary>
    [Test]
    public void LagAt_AServerPauseOfThirtyTicks_HoldsTheClientTickAndNeverSlams()
    {
        // **A server pause stops the client tick, not the demo** (B880 review 12b, item 3). `CL_ReadPackets` (engine.dll
        // `0x18008e4f0`) advances the client tick only `if ( !cl.IsPaused() )` (`0x1800a47c0`: `m_bPaused` at +0x1bc, which
        // `svc_SetPause` sets), before the frame's packets are read; the demo player's tick runs on `host_tickcount`. A pause
        // read at 110 and an unpause at 140, server frozen at 1010 between: frames 111 to 140 hold the client at 1010, so
        // the lag grows by one a frame to 30 and every frozen net_Tick matches the client — no slam. Frame 141 runs again.
        ClientClock clock = new();
        clock.Note(100, 1000);

        for (int demo = 101; demo <= 110; demo++)
        {
            clock.Note(demo, 900 + demo);
        }

        clock.Pause(110, paused: true);

        for (int demo = 111; demo <= 140; demo++)
        {
            clock.Note(demo, 1010);
        }

        clock.Pause(140, paused: false);

        for (int demo = 141; demo <= 150; demo++)
        {
            clock.Note(demo, 1011 + (demo - 141));
        }

        (clock.LagAt(110), clock.LagAt(111), clock.LagAt(125), clock.LagAt(140), clock.LagAt(150))
            .ShouldBe((0, 1, 15, 30, 30));
        clock.NextChangeAfter(int.MinValue).ShouldBeNull("the control: no net_Tick slammed the clock");
    }

    /// <summary>
    /// **A clock set ahead lags by nothing** (B920 round 10, `MostLagThrough`): offset −900, then −920 at 110
    /// (20 past the limit of 10, a slam to a lag of −20, the client ahead), then −885 at 130 (35 from −920, a slam
    /// to 15). The most lag through 129 is 0, not −20: a target is never moved forward past its delay. Through 130 it
    /// is 15.
    /// </summary>
    [Test]
    public void MostLagThrough_AClockSetAheadThenBack_CountsOnlyTheLagBehind()
    {
        ClientClock clock = new();
        clock.Note(100, 1000);
        clock.Note(110, 1030);
        clock.Note(130, 1015);

        (clock.LagAt(110), clock.LagAt(130)).ShouldBe((-20, 15));
        (clock.MostLagThrough(129), clock.MostLagThrough(130)).ShouldBe((0, 15));
    }

    /// <summary>
    /// **A slam after a pause adds to the pause's lag** (B920 round 10): paused at 110, server frozen at 1010,
    /// unpaused at 120, so frames 111 to 120 lag 1 to 10. At 130 a `net_Tick` of 1000 is offset −870 against the
    /// client's −890 (−900 and the 10 paused frames): 20 past the limit, a slam to −880, a lag of 20, and 30 with the
    /// pause.
    /// </summary>
    [Test]
    public void MostLagThrough_ASlamAfterAPause_IsTheSlamAndThePause()
    {
        ClientClock clock = new();
        clock.Note(100, 1000);
        clock.Pause(110, paused: true);
        clock.Note(115, 1010);
        clock.Pause(120, paused: false);
        clock.Note(130, 1000);

        (clock.MostLagThrough(119), clock.MostLagThrough(129)).ShouldBe((9, 10));
        (clock.LagAt(130), clock.MostLagThrough(130)).ShouldBe((30, 30));
    }

    /// <summary>
    /// **A pause never lifted lags one more every frame** (B920 round 10): paused at 110 with no unpause, the most lag
    /// through 150 is 40, each paused frame's.
    /// </summary>
    [Test]
    public void MostLagThrough_AnUnendedPause_GrowsEveryFrame()
    {
        ClientClock clock = new();
        clock.Note(100, 1000);
        clock.Pause(110, paused: true);

        (clock.MostLagThrough(110), clock.MostLagThrough(150), clock.LagAt(150)).ShouldBe((0, 40, 40));
    }

    [Test]
    public void LagAt_OffsetSteps_MoveTheClockOnlyPastTheDriftLimit()
    {
        ClientClock clock = new();

        clock.Note(100, 1000);
        clock.Note(101, 1002);
        clock.Note(102, 1004);
        clock.Note(130, 1005);

        for (int server = 1006; server <= 1016; server++)
        {
            clock.Note(130, server);
        }

        clock.Note(140, 1017);

        clock.FirstOffset.ShouldBe(-900);
        clock.LagAt(102).ShouldBe(0, "steps of 1 and 2 are within the drift limit");
        clock.LagAt(129.9).ShouldBe(0, "the frame at 129 read no packet of 130");
        clock.LagAt(130).ShouldBe(14, "the burst's last slam, at 1016, is what the frame keeps");
        clock.LagAt(140).ShouldBe(14, "a difference of 9 moves nothing");
        clock.NextChangeAfter(99).ShouldBe(130);
        clock.NextChangeAfter(130).ShouldBeNull();
    }

    /// <summary>
    /// **The engine's own numbers, read live** (B880 review 11): <c>tf2-2026-pub-pov-clean</c>'s 4,506 burst from its
    /// slam at server 10297 to 10330, then 4,553's packet at 10331 (server ticks from the <c>tick-offset</c> probe).
    /// TF2's <c>cl_clock_showdebuginfo</c> printed the client 9 ticks behind 10330 after the burst (<c>ex: -9</c>), and
    /// the 4,553 packet's sample 37 ahead (<c>hi: 37</c>) — the slam back. The rule must put the client at 10321 after the
    /// burst (lag −24 against the 10297 offset −5791) and at 10331 after 4,553 (lag 13).
    /// </summary>
    [Test]
    public void LagAt_PubPovHitchBurst_EndsWhereTheEnginePrintedIt()
    {
        ClientClock clock = new();

        clock.Note(4506, 10297);

        for (int server = 10299; server <= 10327; server += 2)
        {
            clock.Note(4506, server);
        }

        clock.Note(4506, 10328);
        clock.Note(4506, 10329);
        clock.Note(4506, 10330);

        int afterBurst = clock.LagAt(4506);
        int clientAfterBurst = 4506 - (clock.FirstOffset!.Value + afterBurst);

        clientAfterBurst.ShouldBe(10330 - 9, "ex: -9");

        clock.Note(4553, 10331);

        (4553 - (clock.FirstOffset.Value + afterBurst) - 10331).ShouldBe(37, "hi: 37, the sample before the slam");
        clock.LagAt(4553).ShouldBe(13);
    }

    [Test]
    public void LagAt_ThirtyThreeTickInterval_LimitsDriftToFiveTicks()
    {
        ClientClock clock = new() { IntervalPerTick = 0.03f };

        clock.Note(100, 1000);
        clock.Note(105, 1000);
        clock.LagAt(105).ShouldBe(0, "5 ticks is (int)(0.15 / 0.03 + 0.5), within the limit");

        clock.Note(106, 1000);
        clock.LagAt(106).ShouldBe(6);
    }

    /// <summary>
    /// **A lag of twelve ticks draws what the frame twelve ticks earlier drew on an unlagged clock** — the engine's frame
    /// at demo tick d draws at server time <c>d − lag</c> — once both keyframes have arrived. Twelve, past the drift
    /// limit of 10, so the packet at 110 slams the clock (B880 review 11). The control is the same track with no lag,
    /// which must draw a different place.
    /// </summary>
    [Test]
    public void At_AClockTwelveTicksBehind_DrawsTheTargetTwelveTicksEarlier()
    {
        ClientClock clock = new();
        clock.Note(90, 90);
        clock.Note(110, 98);

        ScenePropTrack lagged = Moving();
        lagged.Clock = clock;

        ScenePropTrack control = Moving();

        float laggedX = lagged.At(122d)!.Value.X;

        laggedX.ShouldBe(control.At(110d)!.Value.X);
        laggedX.ShouldNotBe(control.At(122d)!.Value.X, "the control: the unlagged clock draws further along");
    }

    /// <summary>
    /// **A reset seeds with its packet's <c>curtime</c>, the server tick, not the client clock** (B880 review 11, item 9):
    /// the packet at demo 100 carries server time 103 on the stamp axis, 3 ticks of drift the clock does not follow (under
    /// its limit of 10), and <c>CInterpolatedVar::Reset</c> adds three entries at <c>gpGlobals->curtime</c>
    /// (<c>interpolatedvar.h:740-746</c>), which <c>CClientState::ProcessTick</c> set from the <c>net_Tick</c>
    /// (<c>0x1801fb8c0</c>). The client clock's 100 is the control.
    /// </summary>
    [Test]
    public void ResetLatched_UnderDriftTheClockDoesNotFollow_SeedsWithThePacketsServerTime()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props/crate.mdl");

        track.Add(100, new ScenePose { X = 1f }, appliedAt: 103, animationAppliedAt: 103, simulationTime: 103, animationTime: null, curtime: 103);
        track.ResetLatched(100);

        track.Simulation.ChangeTimeAt(track.Simulation.Count - 1).ShouldBe(103);
        track.Simulation.ChangeTimeAt(track.Simulation.Count - 3).ShouldBe(103, "three seeds, none at the clock's 100");
    }

    /// <summary>
    /// **An unseen reset, read frames after its update, seeds with that update's packet <c>curtime</c>** (B880 review 12b,
    /// item 5; the pub POV 4,507-4,552 shape): the client runs 9 ticks behind the packets, under the drift limit, so its
    /// clock never moves and every packet's <c>curtime</c> is its demo tick + 9. Parity 1 arrives at 110 (cycle 0.5, stamp
    /// 119); a setup at 112 saw it and anchored the reset there; 130 brings 0.9 stamped 139. At 132 the target is
    /// 132 − 8 = 124: from the seeds at 119 to 139, a quarter of the way, 0.6. Seeded at the client clock's 110 instead it
    /// draws 0.5 + 0.4 × 14 / 29 ≈ 0.693.
    /// </summary>
    [Test]
    public void At_AnUnseenResetWhileTheClientRunsBehind_SeedsWithItsPacketsCurtime()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], 0.015d),
        };

        foreach ((int tick, int parity, float cycle) in new[] { (100, 0, 0.1f), (110, 1, 0.5f), (130, 1, 0.9f) })
        {
            int stamp = tick + 9;
            track.Add(
                tick, new ScenePose { NewSequenceParity = parity, Cycle = cycle }, stamp, stamp, stamp, stamp, curtime: stamp);
        }

        track.At(132d, track.Interpolation, new BoneSetup(112, 1, 110))!.Value.Cycle.ShouldBe(0.6f, 0.0001f);
    }

    /// <summary>
    /// **`gpGlobals->curtime` is the client tick, which a slam moves** (B880 review 14, item 5). Hand-computed at 66.67 Hz
    /// (limit 10): the first <c>net_Tick</c> fixes offset −900; at 120 the packet's offset −875 differs by 25 and slams
    /// (lag 25), so the frame at 119 drew 119 and the one at 120 draws 95 — a back-step; at 160 offset −890 differs by 15
    /// and slams (lag 10), so 159 drew 134 and 160 draws 150 — a fall. <c>ClientTickAt</c>, the frames the client ran,
    /// sees neither: the control.
    /// </summary>
    [TestCase(119d, 119d, 119d)]
    [TestCase(120d, 95d, 120d)]
    [TestCase(120.5d, 95.5d, 120d)]
    [TestCase(144.9d, 119.9d, 120d)]
    [TestCase(145d, 120d, 120d)]
    [TestCase(150d, 125d, 125d)]
    [TestCase(159.5d, 134.5d, 134.5d)]
    [TestCase(160d, 150d, 150d)]
    public void CurTickAt_ABackStepThenAFall_IsTheSlammedClientTickAndItsHighestHoldsThroughTheStep(
        double tick, double curtime, double highest)
    {
        ClientClock clock = new();
        clock.Note(100, 1000);
        clock.Note(120, 995);
        clock.Note(160, 1050);

        (clock.CurTickAt(tick), clock.HighestCurTickBetween(int.MinValue, tick)).ShouldBe((curtime, highest));
        clock.ClientTickAt(tick).ShouldBe(tick, "the control: the frames the client ran see no slam");
    }

    /// <summary>
    /// **One end for both pauses: the later** (B880 review 16, item 9). The server paused 3 to 7 (end 7); the viewer resumed
    /// at 10, or at 5, or not yet by the frame (12 asked at 9), or never. A resume of 12 counts from its held tick, 11
    /// (review 17, item 4).
    /// </summary>
    [TestCase(10, 12, 10)]
    [TestCase(5, 12, 7)]
    [TestCase(12, 9, 7)]
    [TestCase(12, 11, 12)]
    [TestCase(12, 10, 7)]
    [TestCase(null, 12, 7)]
    [TestCase(null, 6, null)]
    [TestCase(5, 6, 5)]
    public void LastPauseEndAtOrBefore_AServerPauseAndAViewerResume_IsTheLaterThatHasEnded(int? viewer, int frame, int? end)
    {
        ClientClock clock = new();
        clock.Pause(3, paused: true);
        clock.Pause(7, paused: false);

        clock.LastPauseEndAtOrBefore(frame, viewer).ShouldBe(end);
    }

    /// <summary>
    /// **A viewmodel holds at the last paused frame until an update from the end on latches it** (B880 review 16, item 8;
    /// `c_baseentity.cpp:2832-2834, 2841-2849`): a pause ending at 7 held frame 6. An update at 5, inside the pause, does
    /// not latch it back (the next paused frame undid it); one at 7 or later, by the tick drawn, does. No end: nothing held.
    /// </summary>
    [TestCase(new[] { 5 }, 7, 9, 6)]
    [TestCase(new[] { 5, 8 }, 7, 9, null)]
    [TestCase(new[] { 7 }, 7, 9, null)]
    [TestCase(new[] { 8 }, 7, 7, 6)]
    [TestCase(new int[0], 7, 9, 6)]
    [TestCase(new[] { 5 }, null, 9, null)]
    public void HeldAfter_UpdatesAroundAPauseEnd_HoldUntilOneFromTheEndOn(int[] updates, int? end, int tick, int? held) =>
        DemoTimeline.HeldAfter([.. updates], end, tick).ShouldBe(held);

    /// <summary>
    /// **A time first reached after a pause maps to the frame that reached it** (B880 review 16, item 6): paused 3 to 7, a
    /// burst fired at any held frame (3 or 5) fired at client tick 3, and its first whole tick on, client tick 4, is first
    /// drawn at demo 8 — never 7, whose frame still reads 3. Controls: before the pause the clocks agree (2 → 2), and a
    /// held time maps to the frame that read the pause (3 → 3).
    /// </summary>
    [TestCase(3, 1d, 8d)]
    [TestCase(5, 1d, 8d)]
    [TestCase(1, 1d, 2d)]
    [TestCase(3, 0d, 3d)]
    public void DemoTickAt_AWholeTickAfterAFiringInsideAPause_IsTheFrameThatFirstReachesIt(int fired, double since, double demo)
    {
        ClientClock clock = new();
        clock.Pause(3, paused: true);
        clock.Pause(7, paused: false);

        double at = clock.DemoTickAt(clock.ClientTickAt(fired) + since);

        at.ShouldBe(demo);
        clock.ClientTickAt(at).ShouldBe(clock.ClientTickAt(fired) + since, "the control: the inverse round-trips");
    }

    /// <summary>
    /// **A pause and its unpause read at one tick held no frame** (B880 review 15, item 8): `ServerPausedAt` is false at
    /// every frame, so no paused frame took an entity off the interpolation list, and the pause has no end to latch after.
    /// The control: the same pause lifted a tick later held frame 100, and ended at 101.
    /// </summary>
    [TestCase(100, null)]
    [TestCase(101, 101)]
    public void LastPauseEndAtOrBefore_APauseLiftedOnItsOwnTick_EndsNothing(int lifted, int? end)
    {
        ClientClock clock = new();
        clock.Pause(100, paused: true);
        clock.Pause(lifted, paused: false);

        clock.LastPauseEndAtOrBefore(120).ShouldBe(end);
    }

    private static ScenePropTrack Moving()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props/crate.mdl");

        track.Add(90, new ScenePose { X = 1f }, appliedAt: 90, animationAppliedAt: 90, simulationTime: 90, animationTime: null, curtime: 90);
        track.Add(100, new ScenePose { X = 100f }, appliedAt: 100, animationAppliedAt: 100, simulationTime: 100, animationTime: null, curtime: 100);
        track.Add(110, new ScenePose { X = 200f }, appliedAt: 110, animationAppliedAt: 110, simulationTime: 110, animationTime: null, curtime: 110);

        return track;
    }
}
