using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 part 2: on a seek a player's anim state runs once per skip frame, converging the feet by the viewer's own skip-frame
/// time (D267), from the state a new anim state starts in.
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

    [Test]
    public void Advance_ANewAnimStateFirstUpdatedMoving_ConvergesFromZeroThenPlantsWhenStill()
    {
        // Moving at 90 by 0.01 s: 720 × 0.01 × clamp(90 / 60) = 7.2 from 0. Standing at the next update, the plant has never
        // run (`m_flLastAimTurnTime` is still 0), so goal and feet go under the eyes.
        FeetYaw feet = FeetYaw.Spawned;
        feet.Advance(90f, speed: 300f, deltaSeconds: 0.01f);
        feet.Current.ShouldBe(7.2f, 0.0001f);

        feet.Advance(80f, speed: 0f, deltaSeconds: 0.01f);
        feet.Current.ShouldBe(80f);

        FeetYaw planted = default;
        planted.Advance(90f, speed: 300f, deltaSeconds: 0.01f);
        planted.Current.ShouldBe(90f, "the control: the timeline's feet plant at the first update, moving or not");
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
        landed.ShouldBe(Spawned(SkipSeconds, (0f, 0f), (90f, 0f), (90f, 0f)), 0.0001f);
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

        landed.Yaw.ShouldBe(Spawned(skipSeconds, (eyes[0], 0f), (eyes[1], 0f), (landed.EyeYaw.ShouldNotBeNull(), 0f)), 0.001f);

        PlayerFeet unsaid = new();
        Drawn(timeline, 350d, unsaid).Yaw.ShouldBe(
            timeline.PlayersAt(350).ShouldHaveSingleItem().Yaw, "the control: no frame time plants the timeline's feet");
    }

    private static ScenePlayer Drawn(DemoTimeline timeline, double moment, PlayerFeet feet)
    {
        List<ScenePlayer> players = [];
        timeline.PlayersAt(moment, players, interpolating: true, viewpoint: null, playerFeet: feet);

        return players.ShouldHaveSingleItem();
    }

    /// <summary>A new anim state run over each frame's eyes and travel by one frame time.</summary>
    private static float Spawned(float seconds, params (float Eyes, float Travel)[] frames)
    {
        FeetYaw expected = FeetYaw.Spawned;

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
