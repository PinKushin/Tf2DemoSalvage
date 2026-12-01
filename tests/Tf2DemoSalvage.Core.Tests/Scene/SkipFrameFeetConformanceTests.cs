using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 part 2: a player's anim state as the timeline hands it to the feet — planted under the eyes at the first update
/// (D268, above Valve) — and the anim state's restart count.
/// </summary>
/// <remarks>
/// Engine read (SDK): `CMultiPlayerAnimState`'s constructor zeroes `m_flGoalFeetYaw` and `m_flCurrentFeetYaw`
/// (`multiplayer_animstate.cpp:63-64`); `ComputePoseParam_AimYaw` (`:1702-1786`) sets the goal to the eyes while moving
/// (`vecVelocity.Length() > 1.0f`, `:1709`) and, standing, plants goal and feet under the eyes only while
/// `m_PoseParameterData.m_flLastAimTurnTime &lt;= 0` (`:1726-1731`), which only that branch sets; else the goal steps 45 past
/// the allowance (`:1736-1745`); then `ConvergeYawAngles( …, gpGlobals->frametime, … )` (`:1759`). **D270 (above Valve)
/// superseded the skip-frame half**: TF2's reload runs each new anim state over its skip frames by the host's frame time
/// (D267); this viewer's seek restores the feet from a checkpoint and turns them one frame a tick
/// (`PlayerFeetTests.Restore_*`), and the tests that held TF2's skip-frame values are deleted.
/// </remarks>
public sealed class SkipFrameFeetConformanceTests
{
    private const float Interval = 0.015f;

    /// <summary>
    /// **D268's equality, the owner's reason for it** ("if you dont do shit right, right now, you are going to fuck up
    /// seeking"): a player first seen moving, running along X at 300 units a second with his eyes at 90 from his creation at
    /// 100, is drawn at 350 with the feet playing through drew — by feet that start there, and by feet that drew 400 first
    /// (a move back forgets them). The control: playing through draws him under his eyes.
    /// </summary>
    [Test]
    public void PlayersAt_APlayerFirstSeenMoving_SeekDrawsThePlaythroughsFeet()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfEyesOverTicks(
            Interval, [.. Enumerable.Range(100, 301).Select(tick => (tick, (tick - 100) * 4.5f, 90f, 0f))]));
        const double Target = 350d;

        PlayerFeet played = new();
        ScenePlayer last = Drawn(timeline, 100d, played);

        for (int tick = 101; tick <= Target; tick++)
        {
            last = Drawn(timeline, tick, played);
        }

        float playedThrough = last.Yaw;
        playedThrough.ShouldBe(last.EyeYaw.ShouldNotBeNull(), 0.001f, "the control: playing through draws a runner's feet under his eyes");
        playedThrough.ShouldBe(90f, 0.1f, "the instrument: his eyes, at 90 as sent");

        Drawn(timeline, Target, new PlayerFeet()).Yaw.ShouldBe(playedThrough, 0.001f, "fresh feet");

        PlayerFeet rewound = new();
        Drawn(timeline, 400d, rewound);
        Drawn(timeline, Target, rewound).Yaw.ShouldBe(playedThrough, 0.001f, "a move back");
    }

    /// <summary>
    /// **A landing's start is stamped on the run clock in double** (B876 part 2, task 5): `ClientTickAt × interval`, as an
    /// event's is. A landing's was rounded to a float (*measured*: 2.93999982 at 196, where the double is 2.93999993), and
    /// about half of all ticks round above instead (`docs/memory/a-float-tick-time-misses-a-double-read.md`).
    /// </summary>
    [Test]
    public void PlayersAt_ALandingsGestureStart_IsTheDoubleRunTimeOfItsTick()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfGestures(
            Interval,
            SceneTeams.Red,
            SyntheticPlayer.ScoutClass,
            rules: null,
            alwaysLoser: false,
            [
                new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
                new SyntheticPlayer.GestureSnapshot(101, 1f, 0) { Events = [PlayerAnimEvent.Jump] },
                .. Enumerable.Range(102, 93).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, 10f, 0)),

                // On the ground from 195: the landing is made a tick on, at 196.
                .. Enumerable.Range(195, 206).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, 0f, PlayerActivityState.OnGround)),
            ]));

        SceneGesture landing = timeline.PlayersAt(200).ShouldHaveSingleItem().Gestures.ShouldNotBeNull()
            .Single(gesture => gesture.Slot == GestureSlot.Jump);

        landing.StartedSeconds.ShouldBe(timeline.ClientTickAt(196d) * Interval);
    }

    /// <summary>
    /// **The timeline runs `HandleSwimming` where `CalcMainActivity` reaches it** (`multiplayer_animstate.cpp:869-895`,
    /// `:955-958`): waist deep from 110 restarts once, out at 120 re-arms, in again at 130 restarts again.
    /// </summary>
    [Test]
    public void PlayersAt_InAndOutOfWaistDeepWater_CountsARestartAtEachEntry()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfGestures(
            Interval,
            SceneTeams.Red,
            SyntheticPlayer.ScoutClass,
            rules: null,
            alwaysLoser: false,
            [
                .. Enumerable.Range(100, 40).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, 0f, PlayerActivityState.OnGround)
                {
                    WaterLevel = tick is >= 110 and < 120 or >= 130 ? 2 : 0,
                }),
            ]));

        int[] restarts = [.. new[] { 105, 115, 125, 135 }.Select(tick => timeline.PlayersAt(tick).ShouldHaveSingleItem().MainRestarts)];
        restarts.ShouldBe([0, 1, 1, 2]);
    }

    /// <summary>
    /// **The timeline's players carry the anim state's `RestartMainSequence` count** (B876 part 2): none standing at 100, the
    /// jump's event and first frame in the air at 150 (`multiplayer_animstate.cpp:288-295`, `tf_playeranimstate.cpp:1484-1488`),
    /// the landing's third at 200 (`:1500-1503`).
    /// </summary>
    [Test]
    public void PlayersAt_AJumpAndItsLanding_CarriesTheAnimStatesRestartCount()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfGestures(
            Interval,
            SceneTeams.Red,
            SyntheticPlayer.ScoutClass,
            rules: null,
            alwaysLoser: false,
            [
                new SyntheticPlayer.GestureSnapshot(100, 0f, PlayerActivityState.OnGround),
                new SyntheticPlayer.GestureSnapshot(101, 1f, 0) { Events = [PlayerAnimEvent.Jump] },
                // Held at one unit: a rise past 300 units a second would air-walk instead (`:1446`), whose block shuts the jump's
                // first frame out until it ends — measured at first, (0, 1, 4).
                .. Enumerable.Range(102, 93).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, 1f, 0)),
                .. Enumerable.Range(195, 10).Select(tick => new SyntheticPlayer.GestureSnapshot(tick, 0f, PlayerActivityState.OnGround)),
            ]));

        (timeline.PlayersAt(100).ShouldHaveSingleItem().MainRestarts,
            timeline.PlayersAt(150).ShouldHaveSingleItem().MainRestarts,
            timeline.PlayersAt(200).ShouldHaveSingleItem().MainRestarts).ShouldBe((0, 2, 3));
    }

    private static ScenePlayer Drawn(DemoTimeline timeline, double moment, PlayerFeet feet)
    {
        List<ScenePlayer> players = [];
        timeline.PlayersAt(moment, players, interpolating: true, viewpoint: null, playerFeet: feet);

        return players.ShouldHaveSingleItem();
    }
}
