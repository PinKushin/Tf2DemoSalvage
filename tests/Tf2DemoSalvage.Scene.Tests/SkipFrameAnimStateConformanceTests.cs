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
        (int sequence, float cycle) = Frame(models, Player(PlayerActivity.Jump), 200d, run: 1.53d);

        sequence.ShouldBe(JumpSequence, "the instrument: in the air at 200");
        cycle.ShouldBe(0f);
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

        Frame(models, Player(PlayerActivity.Jump), 200d, run: 1.53d).Cycle.ShouldNotBe(0f);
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

    /// <summary>One frame of one player: the anim state's update, then the pose; his main sequence and cycle.</summary>
    private static (int Sequence, float Cycle) Frame(EntityModelSet models, SceneProp player, double tick, double run)
    {
        List<SceneProp> drawn = [player];
        models.Add(drawn, _ => Frames());
        models.CurrentTick = tick;
        models.RunSeconds = run;
        models.UpdateClientSideAnimations(drawn);
        models.Instances(drawn, [], seconds: tick * Interval);

        return models.CycleOf(player.EntityIndex).ShouldNotBeNull();
    }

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

    private static SceneProp Player(PlayerActivity? jump) =>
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
            });
}
