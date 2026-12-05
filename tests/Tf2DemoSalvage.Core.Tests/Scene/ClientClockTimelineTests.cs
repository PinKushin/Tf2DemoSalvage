using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The client clock through the production route (B880 review 11, items 3 and 5): a prop on a recording whose server clock
/// stops or jumps, drawn by <c>DemoTimeline.PropsAt</c>.
/// </summary>
/// <remarks>
/// The prop moves one unit a server tick, its simulation time the server tick, so the engine draws X = (target on the
/// stamp axis) − 100 wherever the target is bracketed: stamps are server ticks at the first <c>net_Tick</c>'s offset
/// (−4900), and X = server − 5000.
/// </remarks>
public sealed class ClientClockTimelineTests
{
    /// <summary>
    /// **The packet that slams the clock back moves what is drawn** — the gate for the wiring (`NoteNetTick`, the track's
    /// <c>Clock</c>). Updates every tick to demo 129 (server 5029), none to 144, then server 5030 at demo 145: offset −4885
    /// against −4900, 15 past the drift limit of 10, so the clock is set back 15. At 150 the frame aims at
    /// 150 − delay − 15 on the stamp axis, which the history still holds (frame 144 aimed 136 and kept 127 to 129), so
    /// X = 35 − delay. With no clock the target is 15 ticks later, past every entry: the control.
    /// </summary>
    [Test]
    public void PropsAt_AfterAPacketSetsTheClockBack_DrawsOnTheClientsClock()
    {
        DemoTimeline timeline = DemoTimeline.Build(StoppedServer());
        int delay = timeline.Interpolation.TicksAt(150);

        float x = DrawnX(timeline, 150);

        x.ShouldBe(35f - delay, 0.001f);
        x.ShouldNotBe(35f, "the control: on the demo's clock the frame would aim past the newest entry");
    }

    /// <summary>
    /// **A packet's curtime counts on the frame clock's base** (B903 merge review): the server tick carried by the first
    /// offset, −4,900. At 110 the two agree (the control: no drift, no slam); at 140 the server runs 5 ahead inside the
    /// limit, so the packet reads 145 while the frame clock, never slammed, reads 140. On the server's own base it would be
    /// 5,045 — the base `curtime − m_flLastNoChargeTime` would have compared against the frame's 140.
    /// </summary>
    [TestCase(110, 110d)]
    [TestCase(140, 145d)]
    public void PacketTimeAt_ADriftInsideTheLimit_IsTheServerTickOnTheFrameClocksBase(int tick, double packet)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithMotion(
        [
            .. Enumerable.Range(100, 30).Select(Moving(4900)),
            .. Enumerable.Range(130, 30).Select(Moving(4905)),
        ]));

        (timeline.PacketTimeAt(tick), timeline.CurTickAt(tick)).ShouldBe(((float)(packet * timeline.IntervalPerTick), tick));
    }

    /// <summary>
    /// Past a slam the packet's curtime and the frame's are one again (B903 re-review): the clock is set back 15 at demo 145
    /// (server 5030 against the first offset −4900), so at 150 the packet reads 5035 − 4900 = 135 and the frame 150 − 15.
    /// </summary>
    [Test]
    public void PacketTimeAt_AfterASlam_IsTheFramesCurtime()
    {
        DemoTimeline timeline = DemoTimeline.Build(StoppedServer());

        (timeline.PacketTimeAt(150), timeline.CurTickAt(150)).ShouldBe((135 * timeline.IntervalPerTick, 135d));
    }

    /// <summary>
    /// **A drift inside the limit moves nothing: stamps stay at the first offset and the target at tick − lag − delay**
    /// (B880 review 12d, item 3; written, D38, where `KeptSimulationTimeCorpusTests` asserted entity 534 at 13,596 on an lcor
    /// demo). `CClockDriftMgr::SetServerTick` sets the client clock only when it is more than the drift limit (10 ticks)
    /// off (finding 106), and the target is `curtime − interpolation_amount` (`interpolatedvar.h:810`). Updates every tick
    /// to demo 129 at server tick + 4,900, then from 130 at tick + 4,905: 5 off, no slam, lag 0. Stamps are server ticks
    /// at −4,900, so X = stamp − 100, and frame 150 aims at 150 − delay: X = 50 − delay. Stamped at each packet's own offset
    /// (review 9's rule), the entries from 130 sit 5 ticks earlier on the stamp axis and the frame draws 55 − delay: the
    /// control.
    /// </summary>
    [Test]
    public void PropsAt_ADriftInsideTheLimit_DrawsAtTheFirstOffsetsTarget()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithMotion(
        [
            .. Enumerable.Range(100, 30).Select(Moving(4900)),
            .. Enumerable.Range(130, 30).Select(Moving(4905)),
        ]));
        int delay = timeline.Interpolation.TicksAt(150);

        timeline.Props.Single(track => track.EntityIndex == SyntheticProp.PropEntityIndex).Clock.LagAt(150).ShouldBe(0);
        float x = DrawnX(timeline, 150);

        x.ShouldBe(50f - delay, 0.001f);
        x.ShouldNotBe(55f - delay, "the control: review 9's per-packet stamps");
    }

    /// <summary>
    /// **Sampling forward a tick at a time across a clock step draws what a fresh timeline draws** (B880 review 11 item 3):
    /// across the back-step at 145, the forward jump at 130, and a forward jump that carries no update of the prop.
    /// </summary>
    /// <remarks>
    /// **Regression cover, not a discriminating guard** (B880 review 12): the clock wakes this was written for were removed
    /// in review 11b (the reasoning is beside the wakes in <c>ScenePropTrack</c>) and it stayed green with both cut, so
    /// it cannot say whether a step needs one. It holds that stepped and cold sampling agree on these three shapes. The
    /// third: a prop born at 125 draws its first pose until its target passes birth (133 on an unmoved clock), and the
    /// jump at 130 — a packet that changes nothing of it — moves the target 20 ticks on at once: from 130 it draws its
    /// history's last place, 29, not the first pose's 25.
    /// </remarks>
    /// <param name="recording">Which recording.</param>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void PropsAt_SteppedAcrossAClockStep_MatchesAFreshTimelineEverywhere(int recording)
    {
        byte[] demo = recording switch
        {
            0 => StoppedServer(),
            1 => JumpingServer(),
            _ => SyntheticProp.DemoWithMotion(
            [
                .. Enumerable.Range(125, 5).Select(Moving(4900)),
                .. Enumerable.Range(130, 40).Select(tick => (tick, tick + 4920, (int?)null, (float?)null, false)),
            ]),
        };
        DemoTimeline stepped = DemoTimeline.Build(demo);

        for (int tick = 126; tick <= 165; tick++)
        {
            DrawnX(stepped, tick).ShouldBe(DrawnX(DemoTimeline.Build(demo), tick), $"tick {tick}");
        }

        if (recording == 2)
        {
            DrawnX(DemoTimeline.Build(demo), 131).ShouldBe(29f, "the premise: the jump moved the target past birth");
        }
    }

    /// <summary>
    /// **Birth is the creating packet's <c>curtime</c>, not the clock's lag at its demo tick read later** (item 9). Two
    /// packets at demo 100: the first creates the prop at server 5000 (stamp 100, X 0); the second, server 5020, slams the
    /// clock 20 ticks on and moves it to X 20 (stamp 120). The creation's <c>Reset</c> seeded at 100
    /// (<c>CClientState::ProcessTick</c>, <c>0x1801fb8c0</c>: <c>curtime</c> is the packet's server tick), so the frame at
    /// 100, aiming at 120 − delay, is past birth and draws the history: X = 20 − delay. Read lazily, the lag at demo 100 is
    /// the second packet's and birth was 120, so the first pose's X 0 was drawn.
    /// </summary>
    [Test]
    public void PropsAt_ATwoPacketTickThatSlamsTheClock_KeepsTheCreatingPacketsBirth()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithMotion(
            (100, 5000, 5000, 0f, true), (100, 5020, 5020, 20f, true), (101, 5021, null, null, true)));
        int delay = timeline.Interpolation.TicksAt(100);

        DrawnX(timeline, 100).ShouldBe(20f - delay, 0.001f);
    }

    /// <summary>
    /// **A signon's <c>net_Tick</c> is read before every packet, not at its block tick** (B880 review 11, item 9). The
    /// signons are stamped as the 2008 granary POV stamps them — blocks 3,725 and 3,822 with server ticks 70 and 119, the
    /// second slamming the clock, against a first packet at 0 — and the packets here run from demo 100 at server 5,000. The
    /// first packet slams the clock from there, so at 120 the frame draws X = 20 − delay, as on a recording with no
    /// signon. Filed at the signon's 3,822, the slam held only from 3,822 and every earlier tick aimed thousands of ticks
    /// before the history.
    /// </summary>
    [Test]
    public void PropsAt_ASignonStampedWithTheServersStartTick_DrawsOnThePacketsClock()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithSignonClock(
            [(3725, 70), (3822, 119)], [.. Enumerable.Range(100, 30).Select(Moving(4900))]));
        int delay = timeline.Interpolation.TicksAt(120);

        DrawnX(timeline, 120).ShouldBe(20f - delay, 0.001f);
    }

    /// <summary>
    /// **A server pause draws without interpolation, and holds the client tick for the unpause** (B880 review 12c item 2,
    /// corrected by review 13 item 1; written, D38, where `ServerPauseCorpusTests` needed an lcor demo).
    /// `C_BaseEntity::InterpolateServerEntities` clears <c>s_bInterpolate</c> while <c>engine-&gt;IsPaused()</c>
    /// (<c>c_baseentity.cpp:3226</c>; `cl.IsPaused`, engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800a47c0</c>), so
    /// from the frame that reads the pause until the one that reads the unpause every entity draws its last received
    /// value. `CL_ReadPackets` (<c>0x18008e4f0</c>) advances the client tick only while `!cl.IsPaused()`, before it reads
    /// the frame's packets; the demo's tick runs on. Shaped as SourceTV wrote the gullywash pause: a packet every tick to
    /// demo 20 (server 1,000 + tick, X = tick), `svc_SetPause` true in the packet at 20, nothing until demo 60, whose
    /// packet (server 1,021, X 21) unpauses, then a packet every tick again.
    /// Hand-computed: frames 20, 21 and 40 are paused and draw the last received X, 20; frame 19, before it, aims at
    /// 19 − delay. Frames 21–60 hold the client tick, lag t − 20; the packet at 60 is offset −961 against the held −1,000 +
    /// 40, 1 off, no slam; so frame 60, interpolating again, aims at 20 − delay, and 70 at 30 − delay. Interpolated
    /// through the pause (review 12c), frames 21 and 40 drew 20 − delay.
    /// </summary>
    [Test]
    public void PlayersAt_EveryFrameOfAServerPause_DrawsTheLastReceivedValue()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfAServerPause(
            0.015f,
            [
                .. Enumerable.Range(0, 20).Select(tick => (tick, 1000 + tick, (float)tick, (bool?)null)),
                (20, 1020, 20f, true),
                (60, 1021, 21f, false),
                .. Enumerable.Range(61, 10).Select(tick => (tick, 961 + tick, tick - 39f, (bool?)null)),
            ]));
        ScenePropTrack player = timeline.PlayerTracks.Single();
        int delay = timeline.Interpolation.TicksAt(40);

        (player.Clock.LagAt(20), player.Clock.LagAt(21), player.Clock.LagAt(60), player.Clock.LagAt(70)).ShouldBe((0, 1, 40, 40));
        new[] { 19d, 20d, 21d, 40d, 60d, 70d }.Select(tick => DrawnPlayerX(timeline, tick))
            .ShouldBe([19f - delay, 20f, 20f, 20f, 20f - delay, 30f - delay], 0.001f);
    }

    /// <summary>
    /// **The props take the server pause through the same flag** (B880 review 13, item 1): `PropsAt` as `PlayersAt`. A prop
    /// at X = tick (server 4,900 ahead, stamps on the demo's ticks) to demo 119, whose packet pauses; demo 140's packet
    /// (server 5,020, X 120) unpauses. Hand-computed: 118 aims at 118 − delay; 119 and 130 are paused and draw the last
    /// received X, 119; 140 interpolates again with the lag 21 the pause left (offset −4,880 against the held −4,900 + 21,
    /// 1 off, no slam), aiming at 119 − delay.
    /// </summary>
    [Test]
    public void PropsAt_EveryFrameOfAServerPause_DrawsTheLastReceivedValue()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithMotionAndPauses(
            [(119, true), (140, false)],
            [
                .. Enumerable.Range(100, 20).Select(tick => (tick, 4900 + tick, (int?)null, (float?)tick, true)),
                (140, 5020, null, 120f, true),
            ]));
        int delay = timeline.Interpolation.TicksAt(130);

        new[] { 118d, 119d, 130d, 140d }.Select(tick => DrawnX(timeline, tick))
            .ShouldBe([118f - delay, 119f, 119f, 119f - delay], 0.001f);
    }

    /// <summary>
    /// **A paused frame takes the entity off the interpolation list, and only a latch puts it back** (B880 review 14,
    /// item 4): `BaseInterpolatePart1` on a paused frame calls `MoveToLastReceivedPosition`, returns `INTERPOLATE_STOP` with
    /// `bNoMoreChanges` 1 (<c>c_baseentity.cpp:2841-2849</c>), and `Interpolate` then calls `RemoveFromInterpolationList`
    /// (<c>:2927</c>; <c>c_baseanimating.cpp:4476-4479</c> the same); `AddToInterpolationList` is called again only from
    /// `OnLatchInterpolatedVariables` (<c>:2832-2834</c>). The prop of the test above, last updated at 119 — within the
    /// delay of the pause — but not in the unpause packet at 140, nor until 150 (X 130, server 5,030). Hand-computed:
    /// 140 and 145 draw the last received X, 119, where interpolating would aim at 124 − delay; 150, latched, interpolates
    /// again to 129 − delay.
    /// </summary>
    [Test]
    public void PropsAt_AfterAnUnpauseUntilItsNextUpdate_HoldsTheLastReceivedValue()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithMotionAndPauses(
            [(119, true), (140, false)],
            [
                .. Enumerable.Range(100, 20).Select(tick => (tick, 4900 + tick, (int?)null, (float?)tick, true)),
                .. Enumerable.Range(140, 10).Select(tick => (tick, 4880 + tick, (int?)null, (float?)null, false)),
                (150, 5030, null, 130f, true),
            ]));
        int delay = timeline.Interpolation.TicksAt(150);

        new[] { 140d, 145d, 150d }.Select(tick => DrawnX(timeline, tick)).ShouldBe([119f, 119f, 129f - delay], 0.001f);
    }

    /// <summary>
    /// **The viewer's own pause takes the entity off the list too** (B880 review 15, item 7): `IsPaused` (<c>0x1800a47c0</c>)
    /// is true under `demo_pause`, so a paused frame's `BaseInterpolatePart1` stops and removes it as the server's pause
    /// does. A prop updated every tick to 119 (X = tick) and not again until 150; the viewer resumed at 120. At 121 it draws
    /// its last received X, 119, until the latch at 150 interpolates again; the control, never paused, interpolates at 121
    /// to 121 − delay.
    /// </summary>
    [TestCase(120, 119f)]
    [TestCase(null, null)]
    public void PropsAt_AfterTheViewersResumeUntilItsNextUpdate_HoldsTheLastReceivedValue(int? resumed, float? drawn)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.DemoWithMotion(
            [
                .. Enumerable.Range(100, 20).Select(tick => (tick, 4900 + tick, (int?)null, (float?)tick, true)),
                .. Enumerable.Range(120, 30).Select(tick => (tick, 4900 + tick, (int?)null, (float?)null, false)),
                (150, 5050, null, 130f, true),
            ]));
        int delay = timeline.Interpolation.TicksAt(121);

        timeline.ViewerResumedAt = resumed;

        DrawnX(timeline, 121d).ShouldBe(drawn ?? (121f - delay), 0.001f);
    }

    private static float DrawnPlayerX(DemoTimeline timeline, double tick)
    {
        List<ScenePlayer> drawn = [];
        timeline.PlayersAt(tick, drawn);

        return drawn.Single().X;
    }

    private static float DrawnX(DemoTimeline timeline, double tick)
    {
        List<SceneProp> drawn = [];
        timeline.PropsAt(tick, drawn);

        return drawn.Single(prop => prop.EntityIndex == SyntheticProp.PropEntityIndex).Pose.X;
    }

    /// <summary>The server's clock stops for 15 demo ticks after 129, then runs on: one slam back at 145.</summary>
    private static byte[] StoppedServer() =>
        SyntheticProp.DemoWithMotion(
        [
            .. Enumerable.Range(100, 30).Select(Moving(4900)),
            .. Enumerable.Range(145, 30).Select(Moving(4885)),
        ]);

    /// <summary>The server's clock jumps 20 ticks ahead at demo 130: one slam forward.</summary>
    private static byte[] JumpingServer() =>
        SyntheticProp.DemoWithMotion(
        [
            .. Enumerable.Range(100, 30).Select(Moving(4900)),
            .. Enumerable.Range(130, 45).Select(Moving(4920)),
        ]);

    private static System.Func<int, (int, int, int?, float?, bool)> Moving(int serverAhead) =>
        tick => (tick, tick + serverAhead, tick + serverAhead, tick + serverAhead - 5000f, true);
}
