using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// B876 part 2, the `ComputeSequences` audit's two divergences: what a seek's skip frames do to a player's main sequence and
/// his gesture layers, each frame being one host frame that runs the anim state once.
/// </summary>
/// <remarks>
/// Engine read (SDK): `CMultiPlayerAnimState::ComputeSequences` runs `ComputeMainSequence` and `UpdateGestureLayer` every
/// frame the anim state updates (`multiplayer_animstate.cpp:1107-1317`). A jump, a landing, an air-walk or a swim edge
/// calls `RestartMainSequence` (`:787-795`: `m_flAnimTime = curtime; SetCycle( 0 )`; `tf_playeranimstate.cpp` 1189, 1452,
/// 1459, 1487, 1494, 1503) on the first frame that sees it, however many ticks that frame's read loop covered.
/// `UpdateGestureLayer` adds `GetSequenceCycleRate × gpGlobals->frametime` (`:1287-1289`), and a skip frame's frame time is
/// the host's — the viewer's own (D267). A backwards `demo_gototick` reloads: every anim state is new (`SkipToTick`,
/// engine.dll `0x180074e10`). **Both answers depend on the path**: which frame sees an edge, and how long each skip frame
/// took, so a seek does not equal a playthrough here, by the engine's own rule; each path is held to its own answer.
/// </remarks>
public sealed class SkipFrameAnimStateConformanceTests
{
    private const float Interval = 0.015f;

    private const float SkipSeconds = 0.004f;

    /// <summary>
    /// **A jump first seen on a frame after a gap restarts the cycle**: standing played at 100, then a frame at 199 (a skip's
    /// read loop, its landing, or a played frame at a low rate) sees him in the air. The run clock steps one tick, as a skip
    /// frame's does, so without the restart the cycle integrates 1.485 s of curtime at one cycle a second: 0.485 past a loop.
    /// </summary>
    [TestCase(true, TestName = "UpdateClientSideAnimations_AJumpFirstSeenOnASkipFrame_RestartsTheCycle")]
    [TestCase(false, TestName = "UpdateClientSideAnimations_AJumpFirstSeenAfterAPlayedGap_RestartsTheCycle")]
    public void UpdateClientSideAnimations_AJumpFirstSeenAfterAGap_RestartsTheCycle(bool skipFrame)
    {
        EntityModelSet models = new();

        Frame(models, Player(jump: null), 100d, run: 1.5d);
        float before = Frame(models, Player(jump: null), 101d, run: 1.515d).Cycle;
        before.ShouldNotBe(0f, "the instrument: standing, the cycle runs");

        models.SimulatesOnly = skipFrame;
        (int sequence, float cycle) = Frame(models, Player(PlayerActivity.Jump, restarts: 2), 200d, run: 1.53d);

        sequence.ShouldBe(JumpSequence, "the instrument: in the air at 200");
        cycle.ShouldBe(0f);
    }

    /// <summary>
    /// **A death in the air and a respawn standing restart nothing** (B876 part 2's new edge): `ClearAnimationState` ends
    /// the jump without `RestartMainSequence` (`multiplayer_animstate.cpp:136-146`), so the anim state's count does not
    /// move, and the first frame back integrates on — 4.485 s of curtime at one cycle a second past the last frame alive,
    /// which holds the one-shot at its end.
    /// The control: the same frame with the count moved, a landing, restarts.
    /// </summary>
    [TestCase(2, TestName = "UpdateClientSideAnimations_ARespawnAfterAMidAirDeath_RestartsNothing")]
    [TestCase(3, TestName = "UpdateClientSideAnimations_ALandingAfterTheSameGap_RestartsTheCycle")]
    public void UpdateClientSideAnimations_TheFirstFrameStandingAfterAJump_RestartsOnlyOnTheAnimStatesCount(int restarts)
    {
        EntityModelSet models = new();

        Frame(models, Player(PlayerActivity.Jump, restarts: 2), 100d, run: 1.5d);
        float before = Frame(models, Player(PlayerActivity.Jump, restarts: 2), 101d, run: 1.515d).Cycle;

        (int sequence, float cycle) = Frame(models, Player(jump: null, restarts), 400d, run: 1.53d);

        sequence.ShouldBe(StandSequence, "the instrument: standing at 400");
        // The synthetic sequences do not loop, so `FrameAdvance` holds a one-shot at ONE (`c_baseanimating.cpp:5533-5544`).
        cycle.ShouldBe(restarts == 2 ? MathF.Min(before + 4.485f, 1f) : 0f, 1e-4f);
    }

    /// <summary>
    /// **A reload's anim state is new** (`SkipToTick`): its first frame continues nothing from the frames drawn before the
    /// jump back, so it restarts no cycle — it integrates as before, 0.5 + 1.485 at one a second.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_AJumpOnAReloadsFirstFrame_RestartsNothing()
    {
        EntityModelSet models = new();

        Frame(models, Player(jump: null), 100d, run: 1.5d);
        models.FrameReadFrom = double.NegativeInfinity;
        models.SimulatesOnly = true;

        Frame(models, Player(PlayerActivity.Jump, restarts: 2), 200d, run: 1.53d).Cycle.ShouldNotBe(0f);
    }

    /// <summary>
    /// **A gesture playing when a forward skip starts advances by the skip frames' own frame times**: a reload started at run
    /// 1.5 is 0.05 in at the played frame 1.55; three skip frames of 4 ms each (two read loops and the landing) leave it at
    /// 0.062, where the run clock says 0.095; a played frame 15 ms later, 0.077.
    /// </summary>
    [Test]
    public void LayersOf_AGesturePlayingThroughAForwardSkip_AdvancesByEachSkipFramesTime()
    {
        EntityModelSet models = new();

        Gesture(models, startedRun: 1.5d, run: 1.55d, skipSeconds: null).ShouldNotBeNull().ShouldBe(0.05f, 1e-4f, "the control: played, the run clock");
        Gesture(models, 1.5d, run: 1.565d, SkipSeconds);
        Gesture(models, 1.5d, run: 1.58d, SkipSeconds);
        Gesture(models, 1.5d, run: 1.595d, SkipSeconds).ShouldNotBeNull().ShouldBe(0.062f, 1e-4f, "the landing");
        Gesture(models, 1.5d, run: 1.61d, skipSeconds: null).ShouldNotBeNull().ShouldBe(0.077f, 1e-4f, "played on from the landing");
    }

    /// <summary>
    /// **A gesture started during a skip** — first seen on its read loop's frame — is that frame's time in at it: started at
    /// run 1.56, seen at 1.565 and 1.58, landing at 1.595, three skip frames: 0.012, where the run clock says 0.035.
    /// </summary>
    [Test]
    public void LayersOf_AGestureStartedDuringASkip_AdvancesOnlyByTheSkipFramesTimes()
    {
        EntityModelSet models = new();

        Gesture(models, startedRun: 1.5d, run: 1.55d, skipSeconds: null);
        Gesture(models, 1.56d, run: 1.565d, SkipSeconds).ShouldNotBeNull().ShouldBe(SkipSeconds, 1e-4f, "its first frame");
        Gesture(models, 1.56d, run: 1.58d, SkipSeconds);
        Gesture(models, 1.56d, run: 1.595d, SkipSeconds).ShouldNotBeNull().ShouldBe(3f * SkipSeconds, 1e-4f);
    }

    /// <summary>
    /// **A reload's frame runs each new anim state over the skip frames before it** (as the feet's replay does, D267: each
    /// taking this frame's time): a gesture started at run 1.5, read by two of the grid frames before the landing at run 3
    /// (the source's count), is three frames in — 0.012. The control: with no frame time the run clock's 1.5 s ended the
    /// auto-killing gesture, so no layer.
    /// </summary>
    [Test]
    public void LayersOf_AGestureOnAReloadsFrame_IsTheGridFramesSinceItTimesTheFrameTime()
    {
        EntityModelSet control = new();
        control.FrameReadFrom = double.NegativeInfinity;
        Gesture(control, startedRun: 1.5d, run: 3d, skipSeconds: null).ShouldBeNull("the control: the run clock ended it");

        EntityModelSet models = new() { SkipFramesSince = started => started <= 1.5d ? 2 : 0 };
        Gesture(models, startedRun: 1.5d, run: 2d, skipSeconds: null);
        models.FrameReadFrom = double.NegativeInfinity;

        Gesture(models, 1.5d, run: 3d, SkipSeconds).ShouldNotBeNull().ShouldBe(3f * SkipSeconds, 1e-4f);
    }

    /// <summary>
    /// **A skip frame that builds no bones still runs the anim state** (`C_BaseAnimating::UpdateClientSideAnimations` walks
    /// every entity on the list, drawn or not, `c_baseanimating.cpp:6368-6381`; `C_TFPlayer::UpdateClientSideAnimation`
    /// updates the anim state, `c_tf_player.cpp:4275-4288`, whose `ComputeGestureSequence` steps every active slot,
    /// `multiplayer_animstate.cpp:1257-1292`): the forward skip of the test above with its three skip frames simulating
    /// only, as production's do — 0.077 a played frame on, where a clock the skip frames never stepped says 0.11.
    /// </summary>
    [Test]
    public void LayersOf_AGestureThroughSkipFramesThatPoseNothing_AdvancesByEachSkipFramesTime()
    {
        EntityModelSet models = new();
        SceneGesture reload = Reload(1.5d);

        Layers(models, [reload], run: 1.55d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.05f, 1e-4f, "the control");
        models.SimulatesOnly = true;
        Layers(models, [reload], run: 1.565d, SkipSeconds);
        Layers(models, [reload], run: 1.58d, SkipSeconds);
        Layers(models, [reload], run: 1.595d, SkipSeconds);
        models.SimulatesOnly = false;

        Layers(models, [reload], run: 1.61d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.077f, 1e-4f);
    }

    /// <summary>
    /// **A voice command asks `IsGestureSlotActive` of the slot as the anim state's last update left it** (`DoAnimationEvent`,
    /// `tf_playeranimstate.cpp:1053-1060`; `m_bActive` cleared only when `UpdateGestureLayer`'s frame-time cycle passes one,
    /// `multiplayer_animstate.cpp:1287-1301`). A reload started at run 1.5 falls behind over three skip frames of 4 ms at runs
    /// 2, 2.5 and 3, so after the one at 2.5 its cycle is 0.058; a command arriving at 2.9, first seen at 3, finds the slot
    /// busy and is dropped — the reload plays on at 0.062. The closed form at 2.9 said 1.4, ended, and the command took the
    /// slot at 0.004.
    /// </summary>
    [Test]
    public void LayersOf_AVoiceCommandOverAReloadBehindTheRunClock_IsDropped()
    {
        EntityModelSet models = new();
        SceneGesture reload = Reload(1.5d);

        Layers(models, [reload], run: 1.55d, skipSeconds: null);
        Layers(models, [reload], run: 2d, SkipSeconds);
        Layers(models, [reload], run: 2.5d, SkipSeconds);

        SceneGesture command = Reload(2.9d) with { OnlyIfSlotIdle = true };

        Layers(models, [reload, command], run: 3d, SkipSeconds).ShouldHaveSingleItem().Cycle.ShouldBe(0.062f, 1e-4f);
    }

    /// <summary>
    /// **A holder with no clock from an earlier frame is read at the command's arrival** (the fallback in
    /// `EntityModelSet.SlotActive`): the reload (1 cycle a second, started at 1.5) and the command (2.9) are first seen
    /// together on a played frame at 3, so the reload is 1.4 cycles in at 2.9 — ended, auto-kill — and the command takes the
    /// slot, drawn at (3 − 2.9) × 1 = 0.1.
    /// </summary>
    [Test]
    public void LayersOf_AVoiceCommandFirstSeenWithItsHolder_ReadsTheHolderAtTheCommandsArrival()
    {
        EntityModelSet models = new();
        SceneGesture command = Reload(2.9d) with { OnlyIfSlotIdle = true };

        Layers(models, [Reload(1.5d), command], run: 3d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.1f, 1e-4f);
    }

    /// <summary>
    /// **A taunt's scene and its layer both run on frame time** (`C_SceneEntity::DoThink`: `m_flCurrentTime +=
    /// gpGlobals->frametime`, `c_sceneentity.cpp:986-992`; `StartGestureSceneEvent` sets the layer's cycle from that scene
    /// time, `c_tf_player.cpp:9461-9478`, and `UpdateGestureLayer` steps it by frame time, `multiplayer_animstate.cpp:1287-1289`),
    /// so a taunt playing through a forward skip falls behind the run clock as any gesture does: the skip of the reload
    /// test above, 0.077 a played frame on, where the run clock says 0.11.
    /// </summary>
    [Test]
    public void LayersOf_ATauntThroughSkipFrames_AdvancesByEachSkipFramesTime()
    {
        EntityModelSet models = new();
        SceneGesture taunt = new(GestureSlot.Vcd, null, null, AutoKill: true, 1.5d)
        {
            Taunt = new SceneTaunt([new SceneTauntGesture(0f, "ACT_MP_RELOAD_STAND_PRIMARY")], LoopsFrom: -1f, LoopsAt: -1f),
        };

        Layers(models, [taunt], run: 1.55d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.05f, 1e-4f, "the control");
        models.SimulatesOnly = true;
        Layers(models, [taunt], run: 1.565d, SkipSeconds);
        Layers(models, [taunt], run: 1.58d, SkipSeconds);
        Layers(models, [taunt], run: 1.595d, SkipSeconds);
        models.SimulatesOnly = false;

        Layers(models, [taunt], run: 1.61d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.077f, 1e-4f);
    }

    /// <summary>
    /// **A rewind's landing is a reload, whatever its pre-roll stepped** (`SkipToTick` reloads for a target behind,
    /// engine.dll `0x180074e10`; the pre-roll is this viewer's own posing, D246, and draws nothing): pre-roll frames inside
    /// one host frame (a zero frame time) leave the gesture's clock far behind, and the landing's new anim state runs over
    /// the grid frames by its own frame time all the same — the reload test's 0.012.
    /// </summary>
    [Test]
    public void LayersOf_ARewindsLanding_DiscardsWhatItsPreRollStepped()
    {
        EntityModelSet models = new() { SkipFramesSince = started => started <= 1.5d ? 2 : 0 };
        SceneGesture reload = Reload(1.5d);

        models.FrameReadFrom = double.NegativeInfinity;
        models.SimulatesOnly = true;
        Layers(models, [reload], run: 1.6d, skipSeconds: 0f);
        models.FrameReadFrom = 100d;
        Layers(models, [reload], run: 1.615d, skipSeconds: 0f);
        Layers(models, [reload], run: 1.63d, skipSeconds: 0f);

        models.FrameReadFrom = double.NegativeInfinity;
        models.SimulatesOnly = false;
        Layers(models, [reload], run: 3d, SkipSeconds).ShouldHaveSingleItem().Cycle.ShouldBe(3f * SkipSeconds, 1e-4f);
    }

    /// <summary>
    /// **A dropped voice command is dropped for good** (B876 review 5, B6): `DoAnimationEvent` asks `IsGestureSlotActive`
    /// once, when the command arrives, and a busy slot drops it (<c>tf_playeranimstate.cpp:1053-1060</c>) — nothing asks
    /// again. A reload at 1.5 (one cycle a second) is busy when commands arrive at 1.9 (first seen at 2.0) and 2.05 (at
    /// 2.1); both are dropped, the reload ends at 2.5, and at 2.7 nothing is drawn. One stored answer per player re-asked
    /// the older command once the newer one replaced it, found the reload ended, and drew the 1.9 command at 0.8.
    /// </summary>
    [Test]
    public void LayersOf_TwoVoiceCommandsDroppedBehindAReload_StayDroppedAfterItEnds()
    {
        EntityModelSet models = new();
        SceneGesture reload = Reload(1.5d);
        SceneGesture first = Reload(1.9d) with { OnlyIfSlotIdle = true };
        SceneGesture second = Reload(2.05d) with { OnlyIfSlotIdle = true };

        Layers(models, [reload], run: 1.55d, skipSeconds: null);
        Layers(models, [reload, first], run: 2d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.5f, 1e-4f, "the instrument: the reload holds");
        Layers(models, [reload, first, second], run: 2.1d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.6f, 1e-4f, "the instrument");
        Layers(models, [reload, first, second], run: 2.6d, skipSeconds: null);

        Layers(models, [reload, first, second], run: 2.7d, skipSeconds: null).ShouldBeEmpty();
    }

    /// <summary>
    /// **A command that took the slot keeps it, and its own clock, while an older dropped one waits beside it** (B6): the 1.9
    /// command is dropped behind the reload; the reload ends at 2.5; a command at 2.85, first seen at the played frame 2.9,
    /// finds the slot idle and plays, 0.05 in. A skip frame 15 ms on, 4 ms long, advances it by its frame time: 0.054. Each
    /// command asked once (<c>tf_playeranimstate.cpp:1053-1060</c>). Re-asking the dropped one moved the slot's clock to the
    /// reload's and then dropped the playing command, drawing the reload's layer.
    /// </summary>
    [Test]
    public void LayersOf_ACommandPlayingBesideAnOlderDroppedOne_AdvancesThroughASkipFrame()
    {
        EntityModelSet models = new();
        SceneGesture reload = Reload(1.5d);
        SceneGesture first = Reload(1.9d) with { OnlyIfSlotIdle = true };
        SceneGesture second = Reload(2.85d) with { OnlyIfSlotIdle = true };

        Layers(models, [reload], run: 1.55d, skipSeconds: null);
        Layers(models, [reload, first], run: 2d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.5f, 1e-4f, "the instrument: the reload holds");
        Layers(models, [reload, first], run: 2.6d, skipSeconds: null);
        Layers(models, [reload, first, second], run: 2.9d, skipSeconds: null).ShouldHaveSingleItem().Cycle.ShouldBe(0.05f, 1e-4f, "the instrument: the second plays");

        Layers(models, [reload, first, second], run: 2.915d, SkipSeconds).ShouldHaveSingleItem().Cycle.ShouldBe(0.054f, 1e-4f);
    }

    private static SceneGesture Reload(double startedRun) =>
        new(GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, startedRun);

    /// <summary>One frame of a player holding <paramref name="gestures"/>; his gesture layers.</summary>
    private static IReadOnlyList<PoseLayer> Layers(EntityModelSet models, IReadOnlyList<SceneGesture> gestures, double run, float? skipSeconds)
    {
        SceneProp player = Player(jump: null) with { Pose = Player(jump: null).Pose with { Gestures = gestures } };
        List<SceneProp> drawn = [player];
        models.Add(drawn, _ => Frames());
        models.RunSeconds = run;
        models.SkipFrameSeconds = skipSeconds;
        models.Instances(drawn, [], seconds: run);

        return models.LayersOf(4) ?? [];
    }

    /// <summary>
    /// **A skip frame longer than its run step advances by its frame time** (B876 review 5, B4, Fable 9): `UpdateGestureLayer`
    /// adds `rate × gpGlobals->frametime` (<c>multiplayer_animstate.cpp:1287-1289</c>) with no bound against any other clock,
    /// so a frame that took 0.02 s over a 0.015 s step puts the gesture ahead of the run clock: 0.05 + 0.02 = 0.07, where a
    /// clamp at the run clock drew 0.065. The control is a frame shorter than its step, behind as before.
    /// </summary>
    [TestCase(0.02f, 0.07f)]
    [TestCase(0.01f, 0.06f)]
    public void Gesture_ASkipFrameLongerThanItsRunStep_AdvancesByItsFrameTime(float frameSeconds, float cycle)
    {
        EntityModelSet models = new();

        Gesture(models, startedRun: 1.5d, run: 1.55d, skipSeconds: null).ShouldNotBeNull().ShouldBe(0.05f, 1e-4f, "the control: played");
        Gesture(models, 1.5d, run: 1.565d, frameSeconds).ShouldNotBeNull().ShouldBe(cycle, 1e-4f);
    }

    /// <summary>
    /// **A landing while culled restarts the cycle at the landing's frame** (B876 review 5, B3, Fable 8): the anim state runs
    /// for every entity on the client-side animation list each frame, drawn or not (<c>c_baseanimating.cpp:6368-6381</c>),
    /// so `RestartMainSequence`'s `SetCycle( 0 )` (<c>multiplayer_animstate.cpp:787-795</c>) lands at 130 and `FrameAdvance`
    /// runs on from there: posed again at 140, ten ticks at one cycle a second, 0.15 — not 0 at the first posed frame.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_ALandingWhileCulled_RestartsAtTheLanding()
    {
        EntityModelSet models = new();

        Frame(models, Player(jump: null), 100d, run: 1.5d);
        Frame(models, Player(jump: null), 101d, run: 1.515d);
        Frame(models, Player(PlayerActivity.Jump, restarts: 2), 110d, run: 1.65d, culled: true);
        models.Posed.ShouldBe(0, "the instrument: culled, nothing reached SetupBones");
        Frame(models, Player(PlayerActivity.Jump, restarts: 2), 120d, run: 1.8d, culled: true);
        Frame(models, Player(jump: null, restarts: 3), 130d, run: 1.95d, culled: true);

        (int sequence, float cycle) = Frame(models, Player(jump: null, restarts: 3), 140d, run: 2.1d);

        sequence.ShouldBe(StandSequence, "the instrument: standing at 140");
        cycle.ShouldBe(10f * Interval, 1e-4f);
    }

    /// <summary>
    /// **A decal replay's players-only show at an earlier tick moves no anim state** (B876 review 5, B3's open half): the
    /// replay is no frame the engine renders (`MomentPresenter`'s players-only show; the engine runs `UpdateClientSideAnimations`
    /// once per rendered frame, <c>c_baseanimating.cpp:6368-6381</c>), so the restart the culled frame at 130 consumed is
    /// not seen again. A replay at 125 (restart count 2, a reload's read) between 130 and 140: 140 still draws ten ticks
    /// from the restart, 0.15. Kept as the replay's tick and count, the frame at 140 saw the count move and restarted
    /// again: 0. The control is no replay.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void UpdateClientSideAnimations_ADecalReplayBehindACulledLanding_RestartsOnlyAtTheLanding(bool replay)
    {
        EntityModelSet models = new();

        Frame(models, Player(jump: null), 100d, run: 1.5d);
        Frame(models, Player(jump: null), 101d, run: 1.515d);
        Frame(models, Player(PlayerActivity.Jump, restarts: 2), 120d, run: 1.8d, culled: true);
        Frame(models, Player(jump: null, restarts: 3), 130d, run: 1.95d, culled: true);

        if (replay)
        {
            models.PlayersOnly = true;
            models.FrameReadFrom = double.NegativeInfinity;
            Frame(models, Player(PlayerActivity.Jump, restarts: 2), 125d, run: 1.875d, culled: true);
            models.PlayersOnly = false;
            models.FrameReadFrom = 130d;
        }

        Frame(models, Player(jump: null, restarts: 3), 140d, run: 2.1d).Cycle.ShouldBe(10f * Interval, 1e-4f);
    }

    /// <summary>
    /// **A decal replay ahead of the last drawn frame leaves the restart to the next one** (B3, as above): the replay at 123,
    /// reading on from 120 and seeing the landing's count, is no frame, so the culled frame at 130 is the first to run the
    /// restart and 140 draws 0.15. Kept as the replay's, 130 saw no change and 140 drew from 123: 0.255.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_ADecalReplayAheadOfTheLanding_LeavesTheRestartToTheNextFrame()
    {
        EntityModelSet models = new();

        Frame(models, Player(jump: null), 100d, run: 1.5d);
        Frame(models, Player(jump: null), 101d, run: 1.515d);
        Frame(models, Player(PlayerActivity.Jump, restarts: 2), 120d, run: 1.8d, culled: true);
        models.PlayersOnly = true;
        models.FrameReadFrom = 120d;
        Frame(models, Player(PlayerActivity.Jump, restarts: 3), 123d, run: 1.845d, culled: true);
        models.PlayersOnly = false;
        Frame(models, Player(jump: null, restarts: 3), 130d, run: 1.95d, culled: true);

        Frame(models, Player(jump: null, restarts: 3), 140d, run: 2.1d).Cycle.ShouldBe(10f * Interval, 1e-4f);
    }

    /// <summary>One frame of one player: the anim state's update, then the pose; his main sequence and cycle.</summary>
    private static (int Sequence, float Cycle) Frame(EntityModelSet models, SceneProp player, double tick, double run, bool culled = false)
    {
        List<SceneProp> drawn = [player];
        models.Add(drawn, _ => Frames());
        models.CurrentTick = tick;
        models.RunSeconds = run;
        models.UpdateClientSideAnimations(drawn);

        if (culled)
        {
            models.Instances(drawn, [], seconds: tick * Interval, frustum: LookingAway());
        }
        else
        {
            models.Instances(drawn, [], seconds: tick * Interval);
        }

        return models.CycleOf(player.EntityIndex).ShouldNotBeNull();
    }

    private static ViewFrustum LookingAway() =>
        ViewFrustum.PerspectiveFromAspect(
            origin: (200f, 0f, 0f), forward: (1f, 0f, 0f), right: (0f, -1f, 0f), up: (0f, 0f, 1f),
            nearZ: 7f, farZ: 1000f, fovX: 90f, aspect: 1f);

    /// <summary>One frame of a player reloading since <paramref name="startedRun"/>; the gesture layer's cycle, or null for none.</summary>
    private static float? Gesture(EntityModelSet models, double startedRun, double run, float? skipSeconds)
    {
        SceneProp player = Player(jump: null) with
        {
            Pose = Player(jump: null).Pose with
            {
                Gestures = [new SceneGesture(GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, startedRun)],
            },
        };
        List<SceneProp> drawn = [player];
        models.Add(drawn, _ => Frames());
        models.RunSeconds = run;
        models.SkipFrameSeconds = skipSeconds;
        models.Instances(drawn, [], seconds: run);

        IReadOnlyList<PoseLayer> layers = models.LayersOf(4).ShouldNotBeNull();

        return layers.Count == 0 ? null : layers.ShouldHaveSingleItem().Cycle;
    }

    private const int JumpSequence = 3;

    private const int StandSequence = 2;

    private static SceneProp Player(PlayerActivity? jump, int restarts = 0) =>
        new(
            4,
            "models/player/scout.mdl",
            ScenePropTrack.Classify("models/player/scout.mdl"),
            new ScenePose
            {
                Sequence = 0,
                Speed = 0f,
                Flags = jump is null ? PlayerActivityState.OnGround : 0,
                Slot = "PRIMARY",
                JumpActivity = jump,
                MainRestarts = restarts,
            },
            null,
            ClientSideAnimated: true);

    /// <summary>A stand, a reload gesture and a float, each one cycle a second (sequence 0 is never a gesture).</summary>
    private static PropModels.ModelFrames Frames() =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.With(
                "ACT_MP_RUN_PRIMARY", "ACT_MP_RELOAD_STAND_PRIMARY", "ACT_MP_STAND_PRIMARY", "ACT_MP_JUMP_FLOAT_PRIMARY") with
            {
                Models = [AnimatedStudioBytes.OneSecondLoop(animations: 4)],
            })
        {
            // Render bounds, so a frustum can judge it (the culled landing); with none the cull draws it.
            HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        };
}
