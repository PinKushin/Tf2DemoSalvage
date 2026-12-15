using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// B876 part 2, the `ComputeSequences` audit: a player's main sequence and his gesture layers frame by frame, each frame
/// running the anim state once.
/// </summary>
/// <remarks>
/// Engine read (SDK): `CMultiPlayerAnimState::ComputeSequences` runs `ComputeMainSequence` and `UpdateGestureLayer` every
/// frame the anim state updates (`multiplayer_animstate.cpp:1107-1317`). A jump, a landing, an air-walk or a swim edge
/// calls `RestartMainSequence` (`:787-795`: `m_flAnimTime = curtime; SetCycle( 0 )`; `tf_playeranimstate.cpp` 1189, 1452,
/// 1459, 1487, 1494, 1503) on the first frame that sees it, however many ticks that frame covered. **D270 (above Valve)
/// superseded the skip-frame half**: TF2's skip frames take the host's frame time and a reload makes every anim state new,
/// so its seek draws other gestures and restarts than its playthrough; this viewer's seek restores a checkpoint and poses
/// one frame a tick (<c>SeekDrawsThePlaythroughTests</c>), and the tests that held TF2's skip-frame values are deleted.
/// </remarks>
public sealed class SkipFrameAnimStateConformanceTests
{
    private const float Interval = 0.015f;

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

        Layers(models, [Reload(1.5d), command], run: 3d).ShouldHaveSingleItem().Cycle.ShouldBe(0.1f, 1e-4f);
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

        Layers(models, [reload], run: 1.55d);
        Layers(models, [reload, first], run: 2d).ShouldHaveSingleItem().Cycle.ShouldBe(0.5f, 1e-4f, "the instrument: the reload holds");
        Layers(models, [reload, first, second], run: 2.1d).ShouldHaveSingleItem().Cycle.ShouldBe(0.6f, 1e-4f, "the instrument");
        Layers(models, [reload, first, second], run: 2.6d);

        Layers(models, [reload, first, second], run: 2.7d).ShouldBeEmpty();
    }

    /// <summary>
    /// **A command that took the slot keeps it, and its own clock, while an older dropped one waits beside it** (B6): the 1.9
    /// command is dropped behind the reload; the reload ends at 2.5; a command at 2.85, first seen at the played frame 2.9,
    /// finds the slot idle and plays, 0.05 in; a frame 15 ms on, 0.065. Each command asked once
    /// (<c>tf_playeranimstate.cpp:1053-1060</c>). Re-asking the dropped one moved the slot's clock to the reload's and then
    /// dropped the playing command, drawing the reload's layer. (The next frame was a skip frame of 4 ms, 0.054, until D270.)
    /// </summary>
    [Test]
    public void LayersOf_ACommandPlayingBesideAnOlderDroppedOne_KeepsTheSlotAFrameOn()
    {
        EntityModelSet models = new();
        SceneGesture reload = Reload(1.5d);
        SceneGesture first = Reload(1.9d) with { OnlyIfSlotIdle = true };
        SceneGesture second = Reload(2.85d) with { OnlyIfSlotIdle = true };

        Layers(models, [reload], run: 1.55d);
        Layers(models, [reload, first], run: 2d).ShouldHaveSingleItem().Cycle.ShouldBe(0.5f, 1e-4f, "the instrument: the reload holds");
        Layers(models, [reload, first], run: 2.6d);
        Layers(models, [reload, first, second], run: 2.9d).ShouldHaveSingleItem().Cycle.ShouldBe(0.05f, 1e-4f, "the instrument: the second plays");

        Layers(models, [reload, first, second], run: 2.915d).ShouldHaveSingleItem().Cycle.ShouldBe(0.065f, 1e-4f);
    }

    private static SceneGesture Reload(double startedRun) =>
        new(GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, startedRun);

    /// <summary>One frame of a player holding <paramref name="gestures"/>; his gesture layers.</summary>
    private static IReadOnlyList<PoseLayer> Layers(EntityModelSet models, IReadOnlyList<SceneGesture> gestures, double run)
    {
        SceneProp player = Player(jump: null) with { Pose = Player(jump: null).Pose with { Gestures = gestures } };
        List<SceneProp> drawn = [player];
        models.Add(drawn, _ => Frames());
        models.RunSeconds = run;
        models.Instances(drawn, [], seconds: run);

        return models.LayersOf(4) ?? [];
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

    /// <summary>
    /// **A decal replay holds its own main sequence from tick to tick** (B938): the replay writes nothing a drawn frame reads
    /// (B3), so before B938 every replayed tick compared with the last DRAWN frame, 2,899 ticks behind here, failed the hold
    /// and recovered the roll with <c>ActivityBegan</c>'s 2,048-tick walk of the timeline: 6,144 asks for three ticks, and
    /// 43 s for z1800's seek to 20000 (<c>docs/measurements/2026-12-14-b938-decal-replay-profile.md</c>). Held from the
    /// replay's own previous tick, as a played frame holds from the one before (`multiplayer_animstate.cpp:1168`), only the
    /// first replayed tick walks back: 2,048, and the same sequence on each tick. The control is the drawn frame's.
    /// </summary>
    [Test]
    public void UpdateClientSideAnimations_ADecalReplayOverConsecutiveTicks_WalksTheTimelineOnceAndHoldsTheSequence()
    {
        EntityModelSet models = new();
        int asks = 0;
        models.PlayerPropAt = (_, _) =>
        {
            asks++;

            return Player(jump: null);
        };

        int drawn = Frame(models, Player(jump: null), 100d, run: 1.5d).Sequence;
        Frame(models, Player(jump: null), 101d, run: 1.515d);
        asks = 0;

        models.PlayersOnly = true;
        models.FrameReadFrom = 101d;
        int[] replayed =
        [
            Frame(models, Player(jump: null), 3000d, run: 45d, culled: true).Sequence,
            Frame(models, Player(jump: null), 3001d, run: 45.015d, culled: true).Sequence,
            Frame(models, Player(jump: null), 3002d, run: 45.03d, culled: true).Sequence,
        ];
        models.PlayersOnly = false;

        asks.ShouldBe(EntityModelSet.ActivityScanTicks);
        replayed.ShouldAllBe(sequence => sequence == drawn);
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
