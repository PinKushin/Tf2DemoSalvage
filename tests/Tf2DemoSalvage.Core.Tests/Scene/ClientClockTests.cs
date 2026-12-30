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
    /// **`gpGlobals->curtime` is the client tick, which a slam moves** (B880 review 14, item 5). Hand-computed at 66.67 Hz
    /// (limit 10): the first <c>net_Tick</c> fixes offset −900; at 120 the packet's offset −875 differs by 25 and slams
    /// (lag 25), so the frame at 119 drew 1,019 and the one at 120 draws 995, the packet's own — a back-step; at 160 offset −890
    /// differs by 15 and slams (lag 10), so 159 drew 1,034 and 160 draws 1,050 — a fall. <c>ClientTickAt</c>, the frames the
    /// client ran, sees neither: the control. On the server's count throughout (B1267).
    /// </summary>
    [TestCase(119d, 1019d, 1019d)]
    [TestCase(120d, 995d, 1020d)]
    [TestCase(120.5d, 995.5d, 1020d)]
    [TestCase(144.9d, 1019.9d, 1020d)]
    [TestCase(145d, 1020d, 1020d)]
    [TestCase(150d, 1025d, 1025d)]
    [TestCase(159.5d, 1034.5d, 1034.5d)]
    [TestCase(160d, 1050d, 1050d)]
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

    /// <remarks>
    /// `bagel.dem`'s own `net_Tick`s, against what TF2 printed while it played (B1267): `demo_debug 1` the tick of each packet it read, and
    /// `r_sequence_debug` the `gpGlobals->curtime` of the frame drawn next. That frame is up to a tick past the packet, so its time is in the tick
    /// that begins at the packet's.
    /// </remarks>
    [TestCase(27, 6.6889d)]
    [TestCase(267, 10.2889d)]
    [TestCase(1041, 21.8889d)]
    public void CurTickAt_ADemoThatTf2Played_IsWhatItPrinted(int packet, double printed)
    {
        ClientClock clock = new();
        clock.Note(int.MinValue, 218);
        clock.Note(0, 403);
        clock.Note(4, 422);

        ((printed / 0.015d) - clock.CurTickAt(packet)).ShouldBeInRange(0d, 1d);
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
}
