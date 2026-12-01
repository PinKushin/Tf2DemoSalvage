using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **A seek draws what playing there draws** (D270, above Valve), for what a player's anim state accumulates frame by
/// frame: the main sequence's cycle and its restarts, and the gesture layers. The oracle is a model set played one frame a
/// tick from the first tick to the target; a seek is a fresh model set whose first frame is the target, read from the
/// file's start (`FrameReadFrom` negative infinity), as a backwards seek's landing is.
/// </summary>
public sealed class SeekDrawsThePlaythroughTests
{
    private const float Interval = 0.015f;
    private const int First = 100;
    private const int Jump = 150;
    private const int Land = 170;
    private const double ReloadStarted = 160 * Interval;

    private const int Last = 600;
    private const int Hasted = 200;
    private const int Looping = 1;

    /// <summary>A second jump, whose landing is the first tick a seek restored from the checkpoint at 266 poses.</summary>
    private const int SecondJump = 250;
    private const int SecondLand = 267;

    /// <summary>
    /// A scout standing from 100, jumping at 150 (a restart), landing at 170 (another), reloading from 160, played at three
    /// times the rate from 200 to 240, jumping again at 250 and landing at 267: a seek to every
    /// 13th tick from 171 to 600 — a model set that had played elsewhere, restored from the playthrough's checkpoints
    /// (<see cref="SceneCheckpoints"/>) and posed one frame a tick to its target, as a rewind's pre-roll does — draws the main
    /// cycle and the gesture layers playing through drew. From 399 the restore is a checkpoint after the burst, so the
    /// cycle since it is the checkpoint's, which no pre-roll can rebuild; from 400 to 531 the restored 266 is the tick before
    /// the second landing, which the pre-roll's first frame — a jump — must restart as playing through does (D270: TF2's
    /// reload makes every anim state new and restarts nothing there).
    /// </summary>
    [Test]
    public void Seek_ToEachTickAfterAJumpAndAReload_DrawsThePlaythroughsCycleAndLayers()
    {
        EntityModelSet played = new();
        SceneCheckpoints checkpoints = new();
        Dictionary<int, string> drew = [];

        for (int tick = First; tick <= Last; tick++)
        {
            drew[tick] = Drawn(Frame(played, tick, readFrom: tick == First ? double.NegativeInfinity : tick - 1));
            checkpoints.Keep(tick, played, source: null);
        }

        checkpoints.Count.ShouldBe(4, "the control: the playthrough kept 133, 266, 399 and 532");

        // Dirty, as a viewer's set is: it has drawn the last tick before the seek.
        EntityModelSet seeker = new();

        for (int tick = First; tick <= Last; tick++)
        {
            Frame(seeker, tick, readFrom: tick - 1);
        }

        List<string> mismatches = [];

        for (int target = Land + 1; target <= Last; target += 13)
        {
            int from = checkpoints.Restore(target, First, seeker, source: null);
            string sought = string.Empty;

            for (int tick = from; tick <= target; tick++)
            {
                sought = Drawn(Frame(seeker, tick, readFrom: tick == from ? double.NegativeInfinity : tick - 1));
            }

            if (sought != drew[target])
            {
                mismatches.Add($"{target} (from {from}): played {drew[target]} sought {sought}");
            }
        }

        mismatches.ShouldBeEmpty();
    }

    /// <summary>The control for the checkpoint: the seek with nothing kept, posed only over the pre-roll, draws another cycle.</summary>
    [Test]
    public void Seek_PosedOnlyOverThePreRollWithNoCheckpoint_DrawsAnotherCycle()
    {
        EntityModelSet played = new();
        string drew = string.Empty;

        for (int tick = First; tick <= 500; tick++)
        {
            drew = Drawn(Frame(played, tick, readFrom: tick - 1));
        }

        EntityModelSet seeker = new();
        string sought = string.Empty;

        for (int tick = 500 - SceneCheckpoints.PreRollTicks; tick <= 500; tick++)
        {
            sought = Drawn(Frame(seeker, tick, readFrom: tick - 1));
        }

        sought.ShouldNotBe(drew);
    }

    private static string Drawn((int Sequence, float Cycle, IReadOnlyList<PoseLayer> Layers) frame) =>
        $"{frame.Sequence}/{frame.Cycle:F4}/[{string.Join(",", frame.Layers.Select(layer => $"{layer.Sequence}:{layer.Cycle:F4}"))}]";

    private static (int Sequence, float Cycle, IReadOnlyList<PoseLayer> Layers) Frame(EntityModelSet models, int tick, double readFrom)
    {
        SceneProp player = Player(tick);
        List<SceneProp> drawn = [player];
        models.FrameReadFrom = readFrom;
        models.Add(drawn, _ => Frames());
        models.CurrentTick = tick;
        models.RunSeconds = tick * Interval;
        models.UpdateClientSideAnimations(drawn);
        models.Instances(drawn, [], seconds: tick * Interval);
        (int sequence, float cycle) = models.CycleOf(player.EntityIndex).ShouldNotBeNull();

        return (sequence, cycle, models.LayersOf(player.EntityIndex) ?? []);
    }

    private static SceneProp Player(int tick)
    {
        bool airborne = tick is (>= Jump and < Land) or (>= SecondJump and < SecondLand);
        int restarts = (tick >= Jump ? 1 : 0) + (tick >= Land ? 1 : 0) + (tick >= SecondJump ? 1 : 0) + (tick >= SecondLand ? 1 : 0);

        return new(
            4,
            "models/player/scout.mdl",
            ScenePropTrack.Classify("models/player/scout.mdl"),
            new ScenePose
            {
                Sequence = 0,
                Speed = 0f,

                // A burst at three times the rate: the cycle after it is the integral over it, which the closed form at a
                // later tick does not know.
                PlaybackRate = tick is >= Hasted and < Hasted + 40 ? 3f : 1f,
                Flags = airborne ? 0 : PlayerActivityState.OnGround,
                Slot = "PRIMARY",
                JumpActivity = airborne ? PlayerActivity.Jump : null,
                MainRestarts = restarts,
                Gestures = tick >= 160
                    ? [new SceneGesture(GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, ReloadStarted)]
                    : [],
            },
            null,
            ClientSideAnimated: true);
    }

    /// <summary>A stand, a reload gesture and a float, each one cycle a second (sequence 0 is never a gesture).</summary>
    internal static PropModels.ModelFrames Frames() =>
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
            // Looping (`STUDIO_LOOPING`), so the main cycle wraps rather than clamping at 1, where every history agrees.
            Skinned: SyntheticSkinnedModel.WithFlags(
                ("ACT_MP_RUN_PRIMARY", Looping),
                ("ACT_MP_RELOAD_STAND_PRIMARY", 0),
                ("ACT_MP_STAND_PRIMARY", Looping),
                ("ACT_MP_JUMP_FLOAT_PRIMARY", Looping)) with
            {
                Models = [AnimatedStudioBytes.OneSecondLoop(animations: 4)],
            })
        {
            HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f),
        };
}
