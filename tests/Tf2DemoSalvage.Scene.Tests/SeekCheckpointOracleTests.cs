using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **A seek draws what playing there draws** (D270) for each state <see cref="EntityModelSet.Save"/> keeps beside the
/// player's main cycle (`SeekDrawsThePlaythroughTests`): a client-side prop's integrated cycle and a minigun's barrel.
/// Each is played one frame a tick with a checkpoint kept every <see cref="SceneCheckpoints.PreRollTicks"/>; a model set
/// that played elsewhere then restores the checkpoint for each target and poses every tick to it, as a seek does. A control
/// per case poses only the pre-roll with nothing restored and must draw differently — the state has a memory longer than
/// the pre-roll, so only the checkpoint can carry it.
/// </summary>
public sealed class SeekCheckpointOracleTests
{
    private const float Interval = 0.015f;
    private const int First = 100;
    private const int Last = 600;

    /// <summary>
    /// A client-side locker created at 0 on a one-second loop, its rate stated 1 except a 3× burst from 200 to 240: the
    /// frame-by-frame integral (`FrameAdvance`, `c_baseanimating.cpp:5492-5493`) carries the burst forever after.
    /// </summary>
    [Test]
    public void Seek_APropWhoseRateBurst_DrawsThePlaythroughsCycle() =>
        Oracle(
            tick => Prop(tick),
            path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) },
            (models, prop) => models.ShadowAnimation(prop).Item2.ToString("F4", CultureInfo.InvariantCulture));

    /// <summary>
    /// A minigun spinning from 150 to 300 and idle after, spinning again from 450, **drawn only in each target's window**
    /// (B876 review 7 A): the barrel turns only where its bones are set up (`CTFMinigun::StandardBlendingRules`,
    /// `tf_weapon_minigun.cpp:1068-1074`), so its spin is the camera's, kept by no checkpoint and rebuilt over the window —
    /// the lead's call: a camera's path before the window is not part of the picture at T. No control: the pre-roll alone is
    /// now the whole answer.
    /// </summary>
    [Test]
    public void Seek_AMinigunDrawnInTheWindow_DrawsThePlaythroughsAngle() =>
        Oracle(
            tick => MinigunBarrelWiringTests.Minigun(tick is (>= 150 and < 300) or >= 450 ? 2 : 0),
            _ => MinigunBarrelWiringTests.Frames(barrel: true),
            Barrel,
            controlDiffers: false,
            drawnAt: static (target, tick) => tick >= target - SceneCheckpoints.PreRollTicks);

    /// <summary>The same minigun culled on every frame: its barrel is never set up, on either side.</summary>
    [Test]
    public void Seek_AMinigunCulledThroughout_DrawsNoSpin() =>
        Oracle(
            tick => MinigunBarrelWiringTests.Minigun(tick is (>= 150 and < 300) or >= 450 ? 2 : 0),
            _ => MinigunBarrelWiringTests.Frames(barrel: true),
            Barrel,
            controlDiffers: false,
            drawnAt: static (_, _) => false);

    private static string Barrel(EntityModelSet models, SceneProp prop) =>
        models.BarrelSpinOf(prop.EntityIndex) is { } spin
            ? string.Create(CultureInfo.InvariantCulture, $"{spin.Velocity:F4}/{spin.Angle:F4}")
            : "none";

    /// <summary>
    /// The locker at rate 1, its wire sequence 1 from 200 on, a sequence its one-sequence model lacks: the first frame
    /// reading it advances at `SequenceDuration`'s 0.1 s (`c_baseanimating.cpp:5604-5608`), its bones reset the client's
    /// sequence to 0 (`StandardBlendingRules`, `:1967-1970`) and every frame after runs at sequence 0's rate. **The reset is
    /// a bone setup's** (B876 review 7 A), so it is the camera's: drawn only in each target's window, the playthrough and the
    /// seek both reset at the window's first drawn frame; the integral before it is the camera-free pass's.
    /// </summary>
    /// <param name="inWindow">Whether the window draws the prop; false culls it throughout.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Seek_AWireSequenceTheModelLacks_DrawsThePlaythroughsCycle(bool inWindow) =>
        Oracle(
            tick => Prop(tick) with { Pose = Prop(tick).Pose with { PlaybackRate = 1f, Sequence = tick >= 200 ? 1 : 0 } },
            path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new StudioBox(-16f, -16f, 0f, 16f, 16f, 64f) },
            (models, prop) => models.ShadowAnimation(prop).Item2.ToString("F4", CultureInfo.InvariantCulture),
            drawnAt: (target, tick) => inWindow && tick >= target - SceneCheckpoints.PreRollTicks);

    /// <summary>
    /// A scout reloading (auto-kill, one cycle a second) from 160, and a voice command arriving at 200 that waits on the
    /// slot: `IsGestureSlotActive` is asked once, on the first frame that sees it (`tf_playeranimstate.cpp:1053-1060`), and
    /// the reload holds the slot then, so the command is dropped for good. **No control**: the pre-roll alone draws the
    /// same — a holder first seen with the command is read at the command's arrival (`EntityModelSet.SlotActive`'s
    /// fallback) on the gesture's closed form, so the answer is rebuilt and the checkpoint's copy of it is redundant here.
    /// Kept as the equivalence guard for that fallback.
    /// </summary>
    [Test]
    public void Seek_AVoiceCommandDroppedBehindABusySlot_StaysDropped() =>
        Oracle(
            tick => Scout(tick),
            _ => SeekDrawsThePlaythroughTests.Frames(),
            (models, prop) => string.Join(",", (models.LayersOf(prop.EntityIndex) ?? []).Select(layer =>
                string.Create(CultureInfo.InvariantCulture, $"{layer.Sequence}:{layer.Cycle:F4}"))),
            controlDiffers: false);

    private static SceneProp Scout(int tick)
    {
        SceneGesture reload = new(GestureSlot.AttackAndReload, "ACT_MP_RELOAD_STAND", null, AutoKill: true, 160 * Interval);
        SceneGesture command = reload with { StartedSeconds = 200 * Interval, OnlyIfSlotIdle = true };

        return new(
            4,
            "models/player/scout.mdl",
            ScenePropTrack.Classify("models/player/scout.mdl"),
            new ScenePose
            {
                Sequence = 0,
                Speed = 0f,
                Flags = PlayerActivityState.OnGround,
                Slot = "PRIMARY",
                Gestures = tick switch
                {
                    < 160 => [],
                    < 200 => [reload],
                    _ => [reload, command],
                },
            },
            null,
            ClientSideAnimated: true);
    }

    private static SceneProp Prop(int tick)
    {
        bool hasted = tick is >= 200 and < 240;

        return new(
            7,
            "models/props_gameplay/resupply_locker.mdl",
            SceneModelKind.Studio,
            new ScenePose
            {
                X = 100f, Cycle = 0f, PlaybackRate = hasted ? 3f : 1f, PlayedSeconds = 0d, PlayedAtSeconds = 0d,
                ClockStart = ClientClockStart.Creation, ClockStartSeconds = 0d,
            },
            null,
            ClientSideAnimated: true);
    }

    /// <summary>
    /// **Production against production** (B876 review 7 A): the checkpoints are kept by a camera-free pass of light frames
    /// (only simulating, under the view that sees nothing); for every 13th target, the playthrough is played frames from
    /// <see cref="First"/> under the target's camera (<paramref name="drawnAt"/>: whether a tick's frame draws the entity), and
    /// the seek is a dirty set that restores the checkpoint, steps light to the window and poses the window's frames under the
    /// same camera. Compares what <paramref name="drawn"/> reads at the target. A null <paramref name="drawnAt"/> draws the
    /// entity on every frame.
    /// </summary>
    private static void Oracle(
        Func<int, SceneProp> at,
        Func<string, PropModels.ModelFrames> frames,
        Func<EntityModelSet, SceneProp, string> drawn,
        bool controlDiffers = true,
        Func<int, int, bool>? drawnAt = null)
    {
        drawnAt ??= static (_, _) => true;

        EntityModelSet pass = new() { Geometry = path => frames(path) };
        SceneCheckpoints checkpoints = new();

        for (int tick = First; tick <= Last; tick++)
        {
            Frame(pass, at(tick), tick, frames, drawn, light: true);
            checkpoints.Keep(tick, pass, source: null);
        }

        checkpoints.Count.ShouldBeGreaterThan(2, "the instrument: the pass kept checkpoints");

        EntityModelSet seeker = new() { Geometry = path => frames(path) };

        for (int tick = First; tick <= Last; tick++)
        {
            Frame(seeker, at(tick), tick, frames, drawn);
        }

        List<string> mismatches = [];
        int controlsDiffer = 0;

        for (int target = First + SceneCheckpoints.PreRollTicks + 1; target <= Last; target += 13)
        {
            EntityModelSet played = new() { Geometry = path => frames(path) };
            string expected = string.Empty;

            for (int tick = First; tick <= target; tick++)
            {
                expected = Frame(played, at(tick), tick, frames, drawn, draws: drawnAt(target, tick));
            }

            int window = target - SceneCheckpoints.PreRollTicks;
            int from = checkpoints.Restore(target, First, seeker, source: null);
            string sought = string.Empty;

            for (int tick = from; tick <= target; tick++)
            {
                sought = Frame(seeker, at(tick), tick, frames, drawn, light: tick < window, draws: drawnAt(target, tick));
            }

            if (sought != expected)
            {
                mismatches.Add($"{target} (from {from}): played {expected} sought {sought}");
            }

            EntityModelSet bare = new() { Geometry = path => frames(path) };
            string control = string.Empty;

            for (int tick = window; tick <= target; tick++)
            {
                control = Frame(bare, at(tick), tick, frames, drawn, draws: drawnAt(target, tick));
            }

            controlsDiffer += control == expected ? 0 : 1;
        }

        if (controlDiffers)
        {
            controlsDiffer.ShouldBeGreaterThan(0, "the control: the pre-roll alone draws another state somewhere");
        }

        mismatches.ShouldBeEmpty();
    }

    /// <summary>One frame: a played one, drawing the entity or culling it; or a light one, simulating only.</summary>
    private static string Frame(
        EntityModelSet models,
        SceneProp prop,
        int tick,
        Func<string, PropModels.ModelFrames> frames,
        Func<EntityModelSet, SceneProp, string> drawn,
        bool light = false,
        bool draws = true)
    {
        List<SceneProp> props = [prop];
        models.Add(props, path => frames(path));
        models.SimulatesOnly = light;
        models.CurrentTick = tick;
        models.RunSeconds = tick * Interval;
        models.UpdateClientSideAnimations(props);
        models.Instances(props, [], seconds: tick * Interval, frustum: light || !draws ? ViewFrustum.Nothing : default);

        return drawn(models, prop);
    }
}
