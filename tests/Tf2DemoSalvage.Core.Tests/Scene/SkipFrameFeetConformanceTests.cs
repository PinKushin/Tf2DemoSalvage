using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 part 2: on a seek a player's anim state runs once per skip frame, converging the feet by the viewer's own skip-frame
/// time (D267), from feet planted under the eyes at the first update (D268, above Valve).
/// </summary>
/// <remarks>
/// Engine read (SDK): `CMultiPlayerAnimState`'s constructor zeroes `m_flGoalFeetYaw` and `m_flCurrentFeetYaw`
/// (`multiplayer_animstate.cpp:63-64`); `ComputePoseParam_AimYaw` (`:1702-1786`) sets the goal to the eyes while moving
/// (`vecVelocity.Length() > 1.0f`, `:1709`) and, standing, plants goal and feet under the eyes only while
/// `m_PoseParameterData.m_flLastAimTurnTime &lt;= 0` (`:1726-1731`), which only that branch sets; else the goal steps 45 past
/// the allowance (`:1736-1745`); then `ConvergeYawAngles( …, gpGlobals->frametime, … )` (`:1759`). A backwards
/// `demo_gototick` reloads, so every player's anim state is new (`SkipToTick`, engine.dll `0x180074e10`), and each skip frame
/// is one host frame (99 commands, `CDemoPlayer::ReadPacket` `0x1800741e0`) running `UpdateClientSideAnimation` with the
/// host's frame time — the viewer's own (D267). The oracle is <see cref="FeetYaw"/> driven by hand.
/// </remarks>
public sealed class SkipFrameFeetConformanceTests
{
    private const float Interval = 0.015f;

    private const float SkipSeconds = 0.004f;

    /// <summary>
    /// **Above Valve, D268**: TF2's new anim state starts its feet at 0 and, first updated moving, turns them 720 × 0.01 ×
    /// clamp(90 / 60) = 7.2 toward eyes at 90 (`:63-64`, `:1759`). The viewer's starts them under the eyes at the first
    /// update, moving or not, on every path; a seek's replay included (<see cref="PlayerFeet.Replay"/>).
    /// </summary>
    [Test]
    public void Replay_ANewAnimStateFirstUpdatedMoving_StartsUnderTheEyes()
    {
        PlayerFeet feet = new();
        feet.NoteFrame(reload: true, skipping: true, realSeconds: 0.01f);
        feet.ReplaysAt(1, 350d, Interval).ShouldBeTrue();
        feet.Replay(1, 0, [(90f, 300f)]);

        feet.Advance(1, 350d, 90f, 300f, timelineFeet: 30f, Interval).ShouldBe(90f);
    }

    /// <summary>
    /// **D268's equality, the owner's reason for it** ("if you dont do shit right, right now, you are going to fuck up
    /// seeking"): a seek to a tick draws the feet that playing through to it drew — a reload, a forward skip and a rewind,
    /// with and without a frame time — for a player first seen moving, running along X at 300 units a second with his eyes
    /// at 90 from his creation at 100. The control: playing through draws him under his eyes.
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

        PlayerFeet reload = new();
        reload.NoteFrame(reload: true, skipping: true, realSeconds: SkipSeconds);
        Drawn(timeline, Target, reload).Yaw.ShouldBe(playedThrough, 0.001f, "a reload");

        PlayerFeet unsaid = new();
        unsaid.NoteFrame(reload: true, skipping: true, realSeconds: null);
        Drawn(timeline, Target, unsaid).Yaw.ShouldBe(playedThrough, 0.001f, "a reload with no frame time");

        PlayerFeet forward = new();
        Drawn(timeline, 100d, forward);

        foreach (double skipFrame in (double[])[199d, 298d, Target])
        {
            forward.NoteFrame(reload: false, skipping: true, realSeconds: SkipSeconds);
            Drawn(timeline, skipFrame, forward);
        }

        Drawn(timeline, Target, forward).Yaw.ShouldBe(playedThrough, 0.001f, "a forward skip");

        PlayerFeet rewound = new();
        Drawn(timeline, 400d, rewound);
        rewound.NoteFrame(reload: false, skipping: true, realSeconds: SkipSeconds);
        Drawn(timeline, Target, rewound).Yaw.ShouldBe(playedThrough, 0.001f, "a rewind");
    }

    [Test]
    public void Advance_ASkipFrame_TurnsByTheSkipFrameTimeNotTheTicksBetween()
    {
        PlayerFeet feet = new();
        feet.Advance(1, 100d, 100f, 0f, timelineFeet: 0f, Interval);

        feet.NoteFrame(reload: false, skipping: true, realSeconds: SkipSeconds);
        feet.Advance(1, 199d, 100f, 0f, 0f, Interval).ShouldBe(PlantedThen(0f, SkipSeconds, 100f), 0.0001f);

        PlayerFeet played = new();
        played.Advance(1, 100d, 100f, 0f, 0f, Interval);
        played.Advance(1, 199d, 100f, 0f, 0f, Interval)
            .ShouldBe(PlantedThen(0f, 99 * Interval, 100f), 0.0001f, "the control: a played frame turns by the ticks it advanced");
    }

    [Test]
    public void Advance_AReload_RunsANewAnimStateOverTheSkipFramesThenThisFrame()
    {
        PlayerFeet feet = new();
        feet.Advance(1, 400d, 100f, 0f, timelineFeet: 60f, Interval);

        feet.NoteFrame(reload: true, skipping: true, realSeconds: SkipSeconds);
        feet.ReplaysAt(1, 350d, Interval).ShouldBeTrue();
        feet.Replay(1, 0, [(0f, 0f), null, (90f, 0f)]);
        float landed = feet.Advance(1, 350d, 90f, 0f, timelineFeet: 30f, Interval);

        // Planted at 0; a frame not updated (dead, say) keeps the feet; 90 steps the goal to 45 and turns 2.16; the landing
        // holds the goal (twist 45) and turns 720 × 0.004 × 42.84 / 60.
        landed.ShouldBe(Replayed(SkipSeconds, (0f, 0f), (90f, 0f), (90f, 0f)), 0.0001f);
        feet.ReplaysAt(1, 350d, Interval).ShouldBeFalse("replayed once a frame");
    }

    [Test]
    public void Advance_AReloadWithNoFrameTime_PlantsTheTimelinesFeetAsBefore()
    {
        PlayerFeet feet = new();
        feet.Advance(1, 400d, 100f, 0f, 60f, Interval);

        feet.NoteFrame(reload: true, skipping: true, realSeconds: null);
        feet.ReplaysAt(1, 350d, Interval).ShouldBeFalse();
        feet.Advance(1, 350d, 90f, 0f, timelineFeet: 30f, Interval).ShouldBe(30f);
    }

    /// <summary>
    /// **The timeline hands each skip frame's inputs** (`DemoTimeline.PlayersAt` with carried feet): a still player looking
    /// at 0 from 100, at 90 from 200, an update a tick to 400. A reload drawing 350 runs his anim state over the grid frames
    /// before it at his eyes then, by the injected skip time, then 350's own frame.
    /// </summary>
    [TestCase(0.004f)]
    [TestCase(0.008f)]
    public void PlayersAt_AReload_TurnsTheFeetOverTheGridFramesByTheSkipFrameTime(float skipSeconds)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfEyesOverTicks(
            Interval, [.. Enumerable.Range(100, 301).Select(tick => (tick, 0f, tick >= 200 ? 90f : 0f, 0f))]));
        List<int> grid = [];

        for (int read = 0; timeline.LocalVision.LoopEndAfter(read) is { } through && through < 350; read += LocalVisionHistory.SkipBatchCommands)
        {
            grid.Add(through);
        }

        grid.ShouldBe([196, 295],"the instrument: the grid frames before 350");
        float[] eyes = [.. grid.Select(through => timeline.PlayerAt(through, 1).ShouldNotBeNull().EyeYaw.ShouldNotBeNull())];
        eyes[0].ShouldBe(0f, 0.1f, "the instrument: looking at 0 at the first frame");
        eyes[1].ShouldBe(90f, 0.1f, "the instrument: at 90 by the second");

        PlayerFeet feet = new();
        feet.NoteFrame(reload: true, skipping: true, realSeconds: skipSeconds);
        ScenePlayer landed = Drawn(timeline, 350d, feet);

        landed.Yaw.ShouldBe(Replayed(skipSeconds, (eyes[0], 0f), (eyes[1], 0f), (landed.EyeYaw.ShouldNotBeNull(), 0f)), 0.001f);

        PlayerFeet unsaid = new();
        Drawn(timeline, 350d, unsaid).Yaw.ShouldBe(
            timeline.PlayersAt(350).ShouldHaveSingleItem().Yaw, "the control: no frame time plants the timeline's feet");
    }

    /// <summary>
    /// **Which of a reload's skip frames read a gesture** (B876 part 2): one started at a run time is read by every grid frame
    /// before the landing whose run time is at or past it, the first being the loop that read its event. The grid before 350
    /// is 196 and 295 (the instrument); a start at 196's run time is read by both, one just after it by 295 alone, one after
    /// 295 by neither, and a landing at 296 sees both.
    /// </summary>
    [Test]
    public void SkipFramesSince_AGestureStart_CountsTheGridFramesBeforeTheFrameThatReadIt()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfEyesOverTicks(
            Interval, [.. Enumerable.Range(100, 301).Select(tick => (tick, 0f, 0f, 0f))]));
        double first = timeline.ClientTickAt(196d) * Interval;
        double second = timeline.ClientTickAt(295d) * Interval;
        second.ShouldBeGreaterThan(first, "the instrument: the run clock moves between the grid frames");

        timeline.SkipFramesSince(first, 350d).ShouldBe(2);
        timeline.SkipFramesSince(first + 0.001d, 350d).ShouldBe(1);
        timeline.SkipFramesSince(second + 0.001d, 350d).ShouldBe(0);
        timeline.SkipFramesSince(first, 296d).ShouldBe(2);
        timeline.SkipFramesSince(first, 295d).ShouldBe(1, "a frame is never before itself");
    }

    /// <summary>
    /// **A landing on a grid frame's own tick is read by that frame** (B876 part 2, task 5): the engine counts the frames by
    /// which read loop took the gesture, not by any clock, so the run time is only an order key and every gesture's start
    /// must be stamped on the route the count reads — `ClientTickAt × interval` in double, as an event's is. A landing's was
    /// rounded to a float (*measured* here: 2.93999982 at 196, where the double is 2.93999993); about half of all ticks round
    /// above instead, and a landing on such a grid tick looked later than the frame that made it, so the count lost that
    /// frame (`docs/memory/a-float-tick-time-misses-a-double-read.md`).
    /// </summary>
    [Test]
    public void SkipFramesSince_ALandingOnAGridFramesOwnTick_CountsThatFrame()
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
        timeline.LocalVision.LoopEndAfter(0).ShouldBe(196, "the instrument: the first grid frame is the landing's tick");

        SceneGesture landing = timeline.PlayersAt(200).ShouldHaveSingleItem().Gestures.ShouldNotBeNull()
            .Single(gesture => gesture.Slot == GestureSlot.Jump);

        landing.StartedSeconds.ShouldBe(timeline.ClientTickAt(196d) * Interval);
        timeline.SkipFramesSince(landing.StartedSeconds, 350d).ShouldBe(2);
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
    /// the landing's third at 200 (`:1500-1503`) — the jump of the landing test above.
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

    /// <summary>
    /// **A point-of-view recorder's skip frames are the local player's** (`c_tf_player.cpp:4279-4284`,
    /// `c_baseentity.cpp:5854-5858`): his anim state is handed `EyeAngles()`, the recorded local view yaw (0.5 a tick from
    /// 0 at 100), and `GetAbsVelocity()`, his networked velocity (zero, so he stands), where his track says eyes 0 and
    /// running at 267 units a second. A reload at 350 runs the grid frames on the view, then the landing's own.
    /// </summary>
    [Test]
    public void PlayersAt_AReloadOfAViewedRecorder_HandsEachSkipFrameTheViewsEyesAndHisVelocity()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfARecorderAndABystander(
            viewed: true, localYawPerTick: 0.5f, lastTick: 400, recorderVelocityY: 0f));
        List<int> grid = [];

        for (int read = 0; timeline.LocalVision.LoopEndAfter(read) is { } through && through < 350; read += LocalVisionHistory.SkipBatchCommands)
        {
            grid.Add(through);
        }

        grid.Count.ShouldBe(2, "the instrument: two grid frames before 350");
        float[] views = [.. grid.Select(through => timeline.RecordedViewAt(through).ShouldNotBeNull().LocalAngles.Yaw)];
        views[0].ShouldBe((grid[0] - 100) * 0.5f, 0.01f, "the instrument: the view turned by the first grid frame");
        timeline.PlayerAt(grid[1], 1).ShouldNotBeNull().EyeYaw.ShouldNotBeNull().ShouldBe(0f, 0.1f, "the instrument: his networked eyes");

        PlayerFeet feet = new();
        feet.NoteFrame(reload: true, skipping: true, realSeconds: SkipSeconds);
        List<ScenePlayer> players = [];
        timeline.PlayersAt(350d, players, interpolating: true, timeline.RecordedViewAt(350).ShouldNotBeNull(), feet);
        ScenePlayer recorder = players.Single(player => player.EntityIndex == 1);

        recorder.Yaw.ShouldBe(
            Replayed(SkipSeconds, (views[0], 0f), (views[1], 0f), (recorder.EyeYaw.ShouldNotBeNull(), 0f)), 0.001f);
    }

    /// <summary>
    /// **A reused slot lends no frames** (B727): slot 1 held a player looking at 0 from 100 to 250 and holds another looking
    /// at 90 from 260. A reload at 350 runs the second's new anim state over the grid frames he occupied, never the first's
    /// — which would plant him at 0, and standing, step his goal only 45 toward his eyes.
    /// </summary>
    [Test]
    public void PlayersAt_AReloadOverAReusedSlot_RunsOnlyItsOccupantsFrames()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfAReusedSlot(
            Interval,
            serial => serial == 1 ? 0f : 90f,
            [.. Enumerable.Range(100, 151).Select(tick => (tick, 0f, 1)), .. Enumerable.Range(260, 141).Select(tick => (tick, 0f, 2))]));
        ScenePropTrack occupant = timeline.TrackFor(1, 350d).ShouldNotBeNull();
        List<int> ours = [];
        int theirs = 0;

        for (int read = 0; timeline.LocalVision.LoopEndAfter(read) is { } through && through < 350; read += LocalVisionHistory.SkipBatchCommands)
        {
            if (ReferenceEquals(timeline.TrackFor(1, through), occupant))
            {
                ours.Add(through);
            }
            else if (timeline.TrackFor(1, through) is not null)
            {
                theirs++;
            }
        }

        theirs.ShouldBePositive("the instrument: a grid frame the earlier occupant held");
        ours.ShouldNotBeEmpty("the instrument: a grid frame the landing's occupant held");

        PlayerFeet feet = new();
        feet.NoteFrame(reload: true, skipping: true, realSeconds: SkipSeconds);
        ScenePlayer landed = Drawn(timeline, 350d, feet);

        landed.Yaw.ShouldBe(
            Replayed(SkipSeconds, [.. ours.Select(through => (timeline.PlayerAt(through, 1).ShouldNotBeNull().EyeYaw.ShouldNotBeNull(), 0f)),
                (landed.EyeYaw.ShouldNotBeNull(), 0f)]),
            0.001f);
        landed.Yaw.ShouldBe(90f, 0.1f, "under his own eyes");
    }

    private static ScenePlayer Drawn(DemoTimeline timeline, double moment, PlayerFeet feet)
    {
        List<ScenePlayer> players = [];
        timeline.PlayersAt(moment, players, interpolating: true, viewpoint: null, playerFeet: feet);

        return players.ShouldHaveSingleItem();
    }

    /// <summary>A new anim state, planted under the eyes at its first update (D268), run over each frame by one frame time.</summary>
    private static float Replayed(float seconds, params (float Eyes, float Travel)[] frames)
    {
        FeetYaw expected = default;

        foreach ((float eyes, float travel) in frames)
        {
            expected.Advance(eyes, travel, seconds);
        }

        return expected.Current;
    }

    /// <summary>Feet planted at <paramref name="feet"/>, advanced once toward <paramref name="eyes"/>.</summary>
    private static float PlantedThen(float feet, float seconds, float eyes)
    {
        FeetYaw expected = FeetYaw.Planted(feet);
        expected.Advance(eyes, 0f, seconds);

        return expected.Current;
    }
}
