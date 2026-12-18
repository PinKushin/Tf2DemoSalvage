using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 1: the branches of the layer and controller interpolation the first suite did not reach, the latch rule for
/// an entity that states no animation time, the wire's own sent list, and B887's three parts.
/// </summary>
/// <remarks>
/// Engine read for each: `PostDataUpdate`'s `animTimeChanged` latch (`c_baseentity.cpp:2570-2590`), `AddVar` and
/// `Interp_Interpolate`'s `m_bNeedsToInterpolate` (`:6372-6416`, `:861-893`), `Reset` and `RestoreToLastNetworked`
/// (`interpolatedvar.h:740-751`, `:682-686`), `CheckForLayerChanges` (`c_baseanimatingoverlay.cpp:207-290`), and
/// `Studio_SetController` (`bone_setup.cpp:4994-5044`).
/// </remarks>
public sealed class LayerControllerReviewConformanceTests
{
    private static readonly int Delay = ScenePropTrack.DelayTicksFor(ScenePropTrack.Tf2TickInterval);

    private const int TranslateX = 0x0001;

    private const int RotateX = 0x0008;

    private const int Weight = 3;

    /// <summary>
    /// **No animation time, no latch** (`c_baseentity.cpp:2570`, `:2584-2587`): the layers keep `ResetLatched`'s three
    /// entries of weight 0.4 at 0. They stop interpolating the first frame whose target reaches 0 — tick 7 — and from then
    /// the live value draws: the update at 10 sends 0.8, which draws AT 10, where an interpolated history would still be
    /// on its way. The update at 20 sends nothing, so `PreDataUpdate` restores the last networked value, the reset's 0.4.
    /// </summary>
    [Test]
    public void At_ALayerOfAnEntityStatingNoAnimationTime_DrawsEachUpdatesLiveValueAtOnce()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.4f)), 0, 0, animationTime: null, AnimationSent.Everything, false);
        track.ResetLatched(0);
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.8f)) with { X = 1f }, 10, 10, null, LayerSent(0, Weight), false);
        track.Add(20, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.8f)) with { X = 2f }, 20, 20, null, default, false);

        track.At(9d)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(0.4f);
        track.At(10d)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(0.8f);
        track.At(20d)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(0.4f);
    }

    /// <summary>
    /// **The controllers likewise**: 0.2 at creation, 0.6 sent at 10 with no animation time — drawn at 10, not blended.
    /// </summary>
    [Test]
    public void At_AControllerOfAnEntityStatingNoAnimationTime_DrawsTheLiveValueOnceStopped()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f, 0f, 0f, 0f] }, 0, 0, null, AnimationSent.Everything, false);
        track.ResetLatched(0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.6f, 0f, 0f, 0f] }, 10, 10, null, new AnimationSent(1, 0), false);

        track.At(9d)!.Value.BoneControllers[0].ShouldBe(0.2f);
        track.At(10d)!.Value.BoneControllers[0].ShouldBe(0.6f);
    }

    /// <summary>
    /// **A re-sent equal value is written** (B885's re-entry half; review 1): update 5 sends 0.7 without changing the
    /// animation time, so it is live and unlatched; update 10 latches. If 10's delta carries the controller — 0.7 again —
    /// the latch stores 0.7 and halfway the blend is 0.45; if it does not, `PreDataUpdate` restored the last networked 0.2
    /// and the latch stores 0.2. A compare of the two states says "unchanged" either way, and gave 0.2 for both.
    /// </summary>
    [TestCase(true, 0.45f)]
    [TestCase(false, 0.2f)]
    public void At_AControllerRestatedEqual_LatchesWhatTheWireCarried(bool carried, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f, 0f, 0f, 0f] });
        track.Add(5, new ScenePose { X = 1f, BoneControllers = [0.7f, 0f, 0f, 0f] }, 5, 0, 0, new AnimationSent(1, 0), false);
        track.Add(
            10, new ScenePose { X = 2f, BoneControllers = [0.7f, 0f, 0f, 0f] }, 10, 10, 10,
            new AnimationSent(carried ? 1 : 0, 0) { AnimationTime = true }, false);

        track.At(5d + Delay)!.Value.BoneControllers[0].ShouldBe(expected, 1e-6f);
    }

    /// <summary>The same for a layer's weight: 0.4 at 0, 0.8 unlatched at 5, restated at 10.</summary>
    [TestCase(true, 0.6f)]
    [TestCase(false, 0.4f)]
    public void At_ALayerWeightRestatedEqual_LatchesWhatTheWireCarried(bool carried, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.4f)));
        track.Add(5, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.8f)) with { X = 1f }, 5, 0, 0, LayerSent(0, Weight), false);
        track.Add(
            10, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.8f)) with { X = 2f }, 10, 10, 10,
            (carried ? LayerSent(0, Weight) : default) with { AnimationTime = true }, false);

        track.At(5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(expected, 1e-6f);
    }

    /// <summary>
    /// **The guard's third sample, extrapolated** (`c_baseanimatingoverlay.cpp:250-268`): the pair 3 @10 → 4 @20 with 3 @0
    /// before it. The older becomes the newer's prev cycle 0.1, and the third sample `Lerp( num, 0.1, 0.3 )` with
    /// `num = (0 − 10) / (20 − 10) = −1`, so −0.1: three samples on one line, and a quarter of the way the spline gives 0.15.
    /// Looping (4 loops, prev 0.9 and cycle 0.1): `LoopingLerp( −1, 0.9, 0.1 )` = 0.7, and the curve 0.95.
    /// </summary>
    [TestCase(false, 0.1f, 0.3f, 0.15f)]
    [TestCase(true, 0.9f, 0.1f, 0.95f)]
    public void At_APairPlayingTwoSequencesWithAThirdSample_ExtrapolatesIt(bool loops, float prev, float cycle, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => loops && sequence == 4 }, at: 0);
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 4, cycle, 1f, PrevCycle: prev)) with { X = 2f });

        track.At(12.5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(expected, 1e-5f);
    }

    /// <summary>
    /// **The guard's looping flag is the model's at the tick, not the last model's** (D294): `IsSequenceLooping` reads the
    /// model the entity has when the guard runs (`c_baseanimatingoverlay.cpp:250-268`). The looping case above, its model
    /// changed at 200 to one where nothing loops: the guard at 12.5 still runs under the first model, 0.95, where the
    /// non-looping answer would be built from 0.9 and 0.1 on a line.
    /// </summary>
    [Test]
    public void At_AModelLoopingNothingArrivingLater_GuardsByTheModelThen()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => sequence == 4 }, at: 0);
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f });
        track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: 200);

        track.At(12.5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.95f, 1e-5f);
    }

    /// <summary>
    /// **A frame drawn on a pair an earlier frame guarded keeps that frame's flag** (D294 review 2): the pair 3 @10 → 4 @20
    /// is first bracketed by the frame at 20, which guards it under the model that loops 4 and rewrites the older entry
    /// (`c_baseanimatingoverlay.cpp:243-277`); a model that loops nothing set at 21 does not reach the frame at 19.5 plus the
    /// delay, which runs no guard. The control: that model from the start changes the layer.
    /// </summary>
    [Test]
    public void At_AModelLoopingNothingAfterThePairsGuard_DrawsByTheGuardsFlag()
    {
        static float Cycle(bool loopsAtFirst, bool loopsNothingFrom21)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

            track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
            track.OnNewModel(Facts() with { SequenceLooping = sequence => loopsAtFirst && sequence == 4 }, at: 0);
            track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 1f });
            track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f });

            if (loopsNothingFrom21)
            {
                track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: 21);
            }

            return track.At(19.5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        }

        float unchanged = Cycle(loopsAtFirst: true, loopsNothingFrom21: false);

        Math.Abs(Cycle(loopsAtFirst: false, loopsNothingFrom21: false) - unchanged)
            .ShouldBeGreaterThan(1e-3f, "the control: the flag decides this pair");
        Cycle(loopsAtFirst: true, loopsNothingFrom21: true).ShouldBe(unchanged, 1e-5f);
    }

    /// <summary>
    /// **The guard's frame is its pair's first, even before a later sequence change** (D294 review 3): 3 @0 → 4 @10 is
    /// first bracketed by the frame at 10, under the model that loops 4; 5 @12 is a later change, and the frames from 12 on
    /// still bracket 0 → 10 while the target trails. A model that loops nothing set at 11 does not reach the guard, so the
    /// frame at 9.5 plus the delay draws as with no change. The control: that model from the start changes it.
    /// </summary>
    [Test]
    public void At_AModelChangeBeforeALaterSequenceChange_KeepsTheFirstFramesFlag()
    {
        static float Cycle(bool loopsAtFirst, bool loopsNothingFrom11)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

            track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
            track.OnNewModel(Facts() with { SequenceLooping = sequence => loopsAtFirst && sequence == 4 }, at: 0);
            track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 1f });

            if (loopsNothingFrom11)
            {
                track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: 11);
            }

            track.Add(12, Layered(new SceneAnimationLayer(0, 5, 0.2f, 1f, PrevCycle: 0.1f)) with { X = 2f });

            return track.At(9.5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        }

        float unchanged = Cycle(loopsAtFirst: true, loopsNothingFrom11: false);

        Math.Abs(Cycle(loopsAtFirst: false, loopsNothingFrom11: false) - unchanged)
            .ShouldBeGreaterThan(1e-3f, "the control: the flag decides this pair");
        Cycle(loopsAtFirst: true, loopsNothingFrom11: true).ShouldBe(unchanged, 1e-5f);
    }

    /// <summary>3 @0, 4 @10, 5 @20, 5 @30, under a first model looping <paramref name="loops"/>, then one looping nothing from <paramref name="loopsNothingFrom"/>.</summary>
    private static ScenePropTrack ThreeFourFive(Func<int, bool> loops, int? loopsNothingFrom)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = loops }, at: 0);
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 5, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f });

        if (loopsNothingFrom is { } changed)
        {
            track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: changed);
        }

        track.Add(30, Layered(new SceneAnimationLayer(0, 5, 0.3f, 1f)) with { X = 3f });

        return track;
    }

    /// <summary>
    /// **A view brought back to a pair it guarded before the last runs no guard on it** (D294 review 3): set up at 12 on
    /// 3 @0 → 4 @10 and at 22 on 4 @10 → 5 @20, both under the looping model, then at 28 under a delay twenty ticks long,
    /// whose target is back on the first pair. Its entries were rewritten at 12 (`c_baseanimatingoverlay.cpp:243-248`), so
    /// the flag stays the one 22 set, and a model that loops nothing set at 25 changes nothing drawn at 28.5. The control:
    /// a first model that loops nothing changes it.
    /// </summary>
    [Test]
    public void At_AViewBroughtBackToAnEarlierGuardedPair_KeepsTheLaterGuardsFlag()
    {
        InterpolationSchedule longer = InterpolationSchedule.Constant(ScenePropTrack.Tf2TickInterval, 20 * ScenePropTrack.Tf2TickInterval);

        static float Drawn(ScenePropTrack track, InterpolationSchedule longer)
        {
            BoneSetups view = new();

            view.NoteSetUp(track, 12, InterpolationSchedule.Tf2Default);
            view.NoteSetUp(track, 22, InterpolationSchedule.Tf2Default);
            view.NoteSetUp(track, 28, longer);

            return track.At(28.5d, longer, view.For(track))!.Value.Layers.ShouldHaveSingleItem().Cycle;
        }

        float unchanged = Drawn(ThreeFourFive(sequence => sequence >= 4, loopsNothingFrom: null), longer);

        Math.Abs(Drawn(ThreeFourFive(_ => false, loopsNothingFrom: null), longer) - unchanged)
            .ShouldBeGreaterThan(1e-3f, "the control: the flag decides this pair");
        Drawn(ThreeFourFive(sequence => sequence >= 4, loopsNothingFrom: 25), longer).ShouldBe(unchanged, 1e-5f);
    }

    /// <summary>
    /// **With no view, a delay step back to a pair guarded earlier runs no guard** (D294 review 3): every frame sets up, so
    /// 3 @0 → 4 @10 is guarded at 10 and 4 @10 → 5 @20 at 20, under the looping model; at 26 the watcher's delay rises from
    /// 0.1 s to 20 ⁄ 66 s, so the frames from 27, the first to read it, bracket the first pair again. Its entries were
    /// rewritten at 10, so the flag stays the one 20 set for sequence 5: under a model looping 4 alone, the frame at 28.5
    /// draws as under one looping nothing, where re-running the first pair's guard would loop it. The control: a model
    /// looping 5 too draws otherwise.
    /// </summary>
    [Test]
    public void At_ADelayStepBackToAnEarlierGuardedPair_KeepsTheLaterGuardsFlag()
    {
        ServerConVars wider = new();
        wider.Apply(new SetConVarMessage(
        [
            new KeyValuePair<string, string>("sv_client_min_interp_ratio", "20"),
            new KeyValuePair<string, string>("sv_client_max_interp_ratio", "20"),
        ]));

        InterpolationSchedule stepped = InterpolationSchedule.From(
            new ClientInterp(0.1f, 2f, 66f), new ServerConVars(), [(26, wider)], ScenePropTrack.Tf2TickInterval);

        float Drawn(ScenePropTrack track) => track.At(28.5d, stepped, setup: null)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        float unlooped = Drawn(ThreeFourFive(_ => false, loopsNothingFrom: null));

        Math.Abs(Drawn(ThreeFourFive(sequence => sequence >= 4, loopsNothingFrom: null)) - unlooped)
            .ShouldBeGreaterThan(1e-3f, "the control: the flag decides this pair");
        Drawn(ThreeFourFive(sequence => sequence == 4, loopsNothingFrom: null)).ShouldBe(unlooped, 1e-5f);
    }

    /// <summary>
    /// **A view's record dropped by a seek back takes the no-view rule** (D294 review 3): set up at 22, then at 15, before
    /// it, on 3 @0 → 4 @10, which the frame at 10 first bracketed, under the looping model; a model that loops nothing set at
    /// 13 does not reach that frame. So the view draws at 15.5 what no view draws there.
    /// </summary>
    [Test]
    public void At_AViewSeekingBackOntoAGuardedPair_DrawsAsNoViewDoes()
    {
        ScenePropTrack track = ThreeFourFive(sequence => sequence >= 4, loopsNothingFrom: 13);
        BoneSetups view = new();

        view.NoteSetUp(track, 22, InterpolationSchedule.Tf2Default);
        view.NoteSetUp(track, 15, InterpolationSchedule.Tf2Default);

        float unseen = track.At(15.5d)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        float control = ThreeFourFive(_ => false, loopsNothingFrom: null).At(15.5d)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        Math.Abs(control - unseen).ShouldBeGreaterThan(1e-3f, "the control: the flag decides this pair");
        track.At(15.5d, InterpolationSchedule.Tf2Default, view.For(track))!.Value.Layers.ShouldHaveSingleItem().Cycle
            .ShouldBe(unseen, 1e-5f);
    }

    /// <summary>
    /// **A view's later setup on a guarded pair keeps the first setup's flag** (D294 review 2): the pair above, set up by a
    /// view at 20 under the model that loops 4 and again at 19 plus the delay under the one set at 21 that loops nothing,
    /// draws as with no change of model. The control: a view whose first setup on the pair is the later one guards it under
    /// the model then, and draws otherwise.
    /// </summary>
    [Test]
    public void At_AViewSettingUpAGuardedPairAgain_KeepsTheFirstSetupsFlag()
    {
        static ScenePropTrack Played(bool loopsNothingFrom21)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

            track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
            track.OnNewModel(Facts() with { SequenceLooping = sequence => sequence == 4 }, at: 0);
            track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 1f });
            track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f });

            if (loopsNothingFrom21)
            {
                track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: 21);
            }

            return track;
        }

        static float Drawn(ScenePropTrack track, params double[] setups)
        {
            BoneSetups view = new();

            foreach (double at in setups)
            {
                view.NoteSetUp(track, at, InterpolationSchedule.Tf2Default);
            }

            return track.At(19.5d + Delay, InterpolationSchedule.Tf2Default, view.For(track))!.Value.Layers.ShouldHaveSingleItem().Cycle;
        }

        float unchanged = Drawn(Played(loopsNothingFrom21: false), 20, 19 + Delay);

        Math.Abs(Drawn(Played(loopsNothingFrom21: true), 19 + Delay) - unchanged)
            .ShouldBeGreaterThan(1e-3f, "the control: a first setup under the later model guards by it");
        Drawn(Played(loopsNothingFrom21: true), 20, 19 + Delay).ShouldBe(unchanged, 1e-5f);
    }

    /// <summary>
    /// **The flag a later pair keeps is the one its guard's FIRST frame set** (D294 reviews 1-2): the guard on 3 @0 → 4 @10
    /// runs at the first frame whose target brackets it, 10, under a model that loops 4, and rewrites the older entry to 4
    /// (`c_baseanimatingoverlay.cpp:243-277`), so the later frames bracketing it, up to 10 plus the delay, run none. The pair
    /// 4 @20 → 4 @30 plays one sequence, so it interpolates with that flag. A model that loops nothing, set at 30 after every
    /// such frame or at 13 between them, leaves the layer at 25 plus the delay as with no change. The control: that model
    /// from the start does change it, so the flag is what decides.
    /// </summary>
    /// <param name="loopsNothingFrom">The tick the model that loops nothing is set.</param>
    [TestCase(30)]
    [TestCase(13)]
    public void At_AModelLoopingNothingAfterTheLastGuard_KeepsTheGuardsFlag(int loopsNothingFrom)
    {
        static ScenePropTrack Played(bool loopsAtFirst, int? loopsNothingFrom)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

            track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
            track.OnNewModel(Facts() with { SequenceLooping = sequence => loopsAtFirst && sequence == 4 }, at: 0);
            track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 1f });

            if (loopsNothingFrom is int early && early < 20)
            {
                track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: early);
            }

            track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.9f, 1f)) with { X = 2f });
            track.Add(30, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f)) with { X = 3f });

            if (loopsNothingFrom is int late && late >= 20)
            {
                track.OnNewModel(Facts() with { SequenceLooping = _ => false }, at: late);
            }

            return track;
        }

        float Cycle(ScenePropTrack track) => track.At(25d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        float unchanged = Cycle(Played(loopsAtFirst: true, loopsNothingFrom: null));

        Math.Abs(Cycle(Played(loopsAtFirst: false, loopsNothingFrom: null)) - unchanged)
            .ShouldBeGreaterThan(1e-3f, "the control: the flag decides this pair");
        Cycle(Played(loopsAtFirst: true, loopsNothingFrom)).ShouldBe(unchanged, 1e-5f);
    }

    /// <summary>
    /// **A model with no studio header loops nothing** (`IsSequenceLooping` with no header, `animation.cpp:572-580`; D294 review
    /// 1): the looping model at 0 replaced at 5 by a brush model; the pair 3 @10 → 4 @20 with prev 0.9 and cycle 0.1. Unlooped
    /// the third sample is `Lerp( −1, 0.9, 0.1 )` = 1.7 and the spline a quarter of the way through 1.7, 0.9, 0.1 is
    /// 0.84375 × 0.9 + 0.15625 × 0.1 + 0.140625 × −0.8 − 0.046875 × −0.8 = 0.7; the control keeps the looping model, 0.95
    /// as above, which the earlier model's flag carried over would give.
    /// </summary>
    /// <param name="brush">Whether the model at 5 has no studio header; the control keeps the looping model.</param>
    /// <param name="expected">The layer's cycle at 12.5.</param>
    [TestCase(true, 0.7f)]
    [TestCase(false, 0.95f)]
    public void At_AModelWithNoHeaderAfterALoopingOne_GuardsUnlooped(bool brush, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = _ => true }, at: 0);

        if (brush)
        {
            track.NoStudioHeader(5);
        }

        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f });

        track.At(12.5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(expected, 1e-5f);
    }

    /// <summary>
    /// **A third sample the guard of ITS pair rewrote** (`pPrev1` of 3 @0 → 4 @10, `:243-248`): the later pair 4 @10 → 4 @20
    /// reads it as sequence 4 at the newer's prev cycle 0.1, so 0.1, 0.3, 0.5 on a line and 0.4 halfway. Unrewritten its
    /// 0.9 bends the spline. No view: a frame bracketed (0, 10), so the guard ran.
    /// </summary>
    [Test]
    public void At_AThirdSampleWhoseGuardRan_IsTheRewrittenEntry()
    {
        GuardedEarlier().At(15d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.4f, 1e-5f);
    }

    /// <summary>
    /// **`LayerGuard.Before`**: a view that set up at 12 — the guard on (0, 10) — and at 32 — the guard on (20, 30) — still
    /// reads (0, 10)'s rewrite as the third sample of (10, 20), here reached at 35 through a 0.3 s delay. Without the
    /// earlier guard kept, the stored 0.9 would bend the spline away from 0.4.
    /// </summary>
    [Test]
    public void At_AnEarlierPairAfterALaterGuard_ReadsTheGuardBeforeIt()
    {
        ScenePropTrack track = GuardedEarlier();

        track.Add(30, Layered(new SceneAnimationLayer(0, 5, 0.2f, 1f)) with { X = 3f });
        track.Add(40, Layered(new SceneAnimationLayer(0, 5, 0.4f, 1f)) with { X = 4f });

        BoneSetups view = new();
        view.NoteSetUp(track, 12, InterpolationSchedule.Tf2Default);
        view.NoteSetUp(track, 32, InterpolationSchedule.Tf2Default);

        InterpolationSchedule longer = InterpolationSchedule.Constant(ScenePropTrack.Tf2TickInterval, 20 * ScenePropTrack.Tf2TickInterval);

        // 0.3 s is 21 ticks (`TIME_TO_TICKS` rounds 20 to 20, plus one), so 36 aims at 15.
        track.At(36d, longer, view.For(track))!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.4f, 1e-5f);
    }

    /// <summary>
    /// **A view's guard from a later setup is not believed after a seek back** (review 1, Fable's fixture): the view set up
    /// at 12, where 3 → 4 (looping) ran the guard. Scrubbed back to the pair 3 @−20 → 3 @−10, nothing has run yet, so 0.9 →
    /// 0.1 blends straight to 0.5 — the forward answer — and not the wrapped 0.0 the later flag gives.
    /// </summary>
    [Test]
    public void At_ScrubbedBackBeforeTheViewsGuard_TakesTheForwardFlag()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(-20, Layered(new SceneAnimationLayer(0, 3, 0.9f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => sequence == 4 }, at: -20);
        track.Add(-10, Layered(new SceneAnimationLayer(0, 3, 0.1f, 1f)) with { X = 1f });
        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)) with { X = 2f });
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f)) with { X = 3f });

        BoneSetups seen = new();
        seen.NoteSetUp(track, 12, InterpolationSchedule.Tf2Default);

        track.At(-15d + Delay, InterpolationSchedule.Tf2Default, seen.For(track))!.Value.Layers.ShouldHaveSingleItem().Cycle
            .ShouldBe(0.5f, 1e-5f);
    }

    /// <summary>
    /// **The no-view rule across two changes, scrubbed back** (A → B → C): sampled in the B → B pair, the flag is the
    /// guard on A → B, which no later change has run yet — so it draws exactly as a recording that never reached C. A view
    /// whose record holds C's guard from a later setup draws the same.
    /// </summary>
    [Test]
    public void At_TheMiddlePairOfTwoChanges_IsUnmovedByTheLaterOne()
    {
        ScenePropTrack twice = ThreeFour();
        twice.Add(30, Layered(new SceneAnimationLayer(0, 5, 0.2f, 1f)) with { X = 3f });
        twice.Add(40, Layered(new SceneAnimationLayer(0, 5, 0.6f, 1f)) with { X = 4f });

        float expected = ThreeFour().At(15d + Delay)!.Value.Layers.Single().Cycle;

        BoneSetups later = new();
        later.NoteSetUp(twice, 32, InterpolationSchedule.Tf2Default);

        twice.At(15d + Delay)!.Value.Layers.Single().Cycle.ShouldBe(expected);
        twice.At(15d + Delay, InterpolationSchedule.Tf2Default, later.For(twice))!.Value.Layers.Single().Cycle.ShouldBe(expected);

        // **The control** (review 2): a twin whose later change's guard HAD run at the moment drawn — sampled past 32,
        // where the view's record is believed — draws differently, so the equality above is not two unread flags agreeing.
        twice.At(35d + Delay, InterpolationSchedule.Tf2Default, later.For(twice))!.Value.Layers.Single().Cycle
            .ShouldNotBe(ThreeFour().At(35d + Delay)!.Value.Layers.Single().Cycle);
    }

    /// <summary>
    /// **The setup brackets under the schedule the frame sampled with** (review 1, item 10): at 22 a 0.3 s delay (21 ticks)
    /// aims at 1, inside 3 @0 → 4 @10, so the guard runs and the later pair (0.9 @20, 0.2 @30) splines the looping way,
    /// 0.9875; the track's own 8-tick delay aims at 14, inside 4 → 4, no guard, and 0.7375.
    /// </summary>
    [TestCase(true, 0.9875f)]
    [TestCase(false, 0.7375f)]
    public void At_AViewSetUpUnderItsFramesSchedule_BracketsAsTheFrameDid(bool longer, float expected)
    {
        ScenePropTrack track = ThreeFour();
        track.Add(30, Layered(new SceneAnimationLayer(0, 4, 0.2f, 1f)) with { X = 3f });

        BoneSetups view = new();

        view.NoteSetUp(
            track,
            22,
            longer ? InterpolationSchedule.Constant(ScenePropTrack.Tf2TickInterval, 0.3) : InterpolationSchedule.Tf2Default);

        track.At(25d + Delay, InterpolationSchedule.Tf2Default, view.For(track))!.Value.Layers.Single().Cycle
            .ShouldBe(expected, 1e-5f);
    }

    /// <summary>
    /// **B887 part 2, the no-view rule walks the frames**: 3 @5 → 4 @8 arrives while every frame's target is still short of
    /// 5, and 3 @6, arriving at 9, flushes the 4 (`changetime >= 6`, `interpolatedvar.h:704-719`) before any frame
    /// bracketed it. So no guard ever ran and 3 — which loops — is never flagged; the arithmetic rule ("a change arrived
    /// before the older entry") flagged it. Drawn as the same track with nothing looping, and unlike one whose guard ran.
    /// </summary>
    [Test]
    public void At_ASequenceChangeFlushedBeforeAnyFrame_NeverFiredTheGuard()
    {
        float drawn = Flushed(loops: true).At(25d + Delay)!.Value.Layers.Single().Cycle;

        drawn.ShouldBe(Flushed(loops: false).At(25d + Delay)!.Value.Layers.Single().Cycle);

        // **The control** (review 2): the same change NOT flushed — 3 @6 never arrives — is bracketed by a frame, so its
        // guard runs and the loop flag set from it bends the later pair: the two twins must then differ.
        float guarded = Unflushed(loops: true).At(25d + Delay)!.Value.Layers.Single().Cycle;

        guarded.ShouldNotBe(Unflushed(loops: false).At(25d + Delay)!.Value.Layers.Single().Cycle);
    }

    /// <summary>
    /// **B887 part 3, settled on the rewritten entries** (`COMPARE_HISTORY`, `interpolatedvar.h:862-870`): the guard made
    /// the older entry 3 → 4 the newer's sequence, its prev cycle 0.3 and its weight — the newer exactly, the older's own
    /// prev cycle being 0.3 too — so the layer stops changing. With the newer's prev cycle 0.35 it does not.
    /// </summary>
    [TestCase(0.3f, false)]
    [TestCase(0.35f, true)]
    public void Motion_APairTheGuardMadeEqual_IsSettled(float newerPrev, bool changing)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.9f, 0.5f, PrevCycle: 0.3f)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, newerPrev, 1f, PrevCycle: newerPrev)));

        track.Motion(5d + Delay, blend: true, InterpolationSchedule.Tf2Default).Changing.ShouldBe(changing);
    }

    /// <summary>**The controllers' term**: one controller moving 0.2 → 0.6 and nothing else keeps the track changing.</summary>
    [Test]
    public void Motion_OnlyAControllerMoving_IsChanging()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f, 0f, 0f, 0f] });
        track.OnNewModel(Facts(new ModelBoneController(TranslateX, 0f, 1f, 0)), at: 0);
        track.Add(10, new ScenePose { BoneControllers = [0.6f, 0f, 0f, 0f] });

        track.Motion(5d + Delay, blend: true, InterpolationSchedule.Tf2Default).Changing.ShouldBeTrue();
    }

    /// <summary>**The layers' term**: one layer's weight moving 0.2 → 0.6 and nothing else keeps the track changing.</summary>
    [Test]
    public void Motion_OnlyALayerMoving_IsChanging()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.2f)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.2f, 0.6f)));

        track.Motion(5d + Delay, blend: true, InterpolationSchedule.Tf2Default).Changing.ShouldBeTrue();
    }

    /// <summary>
    /// **An element that shrinks out and back is a new watcher** (`ResizeAnimationLayerCallback`,
    /// `c_baseanimatingoverlay.cpp:91-100`): its history starts at 30, so (0.2 @30, 0.6 @40) blends straight to 0.4; the old
    /// life's 0.9 @10 is not its third sample.
    /// </summary>
    [Test]
    public void At_AnElementThatShrankOutAndBack_StartsANewHistory()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0f, 1f)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.9f, 1f)) with { X = 1f });
        track.Add(20, Layered() with { X = 2f });
        track.Add(30, Layered(new SceneAnimationLayer(0, 3, 0.2f, 1f)) with { X = 3f });
        track.Add(40, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 4f });

        track.At(35d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.4f, 1e-6f);
    }

    /// <summary>
    /// **Two elements claiming one order, after interpolation** (`AccumulateLayers`, `:313-321`): element 0 wins, drawn at
    /// its interpolated weight 0.4; element 1 is not drawn.
    /// </summary>
    [Test]
    public void At_TwoElementsOfOneOrder_DrawsTheLowerInterpolated()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(1, 3, 0f, 0.2f, Element: 0), new SceneAnimationLayer(1, 5, 0f, 0.9f, Element: 1)));
        track.Add(
            10,
            Layered(new SceneAnimationLayer(1, 3, 0f, 0.6f, Element: 0), new SceneAnimationLayer(1, 5, 0f, 0.9f, Element: 1)) with { X = 1f });

        SceneAnimationLayer drawn = track.At(5d + Delay)!.Value.Layers.ShouldHaveSingleItem();

        drawn.Element.ShouldBe(0);
        drawn.Weight.ShouldBe(0.4f, 1e-6f);
    }

    /// <summary>
    /// **`ResetLatched` resets the layers** (`Interp_Reset`, `c_baseentity.cpp:5866-5877`): three entries of the live 0.6 at
    /// 10, so a target of 5 reads 0.6 where the history before the reset gave 0.4.
    /// </summary>
    [Test]
    public void At_ALayerAfterResetLatched_HoldsTheResetValue()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.2f, 1f)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 3, 0.6f, 1f)) with { X = 1f });
        track.ResetLatched(10);

        track.At(5d + Delay)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.6f);
    }

    /// <summary>
    /// **`SetBoneController( i, 0.0 )` finds the controller by INPUT** (`FindController`, `bone_setup.cpp:4975-4985`): the
    /// first declared reads input 1 over −10..30, the second input 0 over −1..1, so element 0 is 0.5 and element 1 is 0.25.
    /// </summary>
    [Test]
    public void At_ControllersDeclaredOutOfInputOrder_EncodeEachInputsOwnZero()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.9f, 0.9f, 0f, 0f] });
        track.OnNewModel(
            Facts(new ModelBoneController(TranslateX, -10f, 30f, 1), new ModelBoneController(TranslateX, -1f, 1f, 0)), at: 0);
        track.ResetLatched(0);

        // Past the first pose, which answers the stated values until the target passes birth.
        track.At(5d + Delay)!.Value.BoneControllers.Take(2).ShouldBe([0.5f, 0.25f]);
    }

    /// <summary>
    /// **A rotating controller's zero wraps by 360 when its range's middle is past ±180** (`bone_setup.cpp:5016-5022`):
    /// 200..400 reads 0 as 360, 0.8; −500..−300 as −360, 0.7; a wrapping 0..720 keeps 0. A translation over 200..400 clamps.
    /// </summary>
    [TestCase(RotateX, 200f, 400f, 0.8f)]
    [TestCase(RotateX, -500f, -300f, 0.7f)]
    [TestCase(RotateX, 0f, 720f, 0f)]
    [TestCase(TranslateX, 200f, 400f, 0f)]
    public void EncodedZero_ARangedController_IsTheEnginesEncoding(int type, float start, float end, float expected)
    {
        ModelBoneController.EncodedZero([new ModelBoneController(type, start, end, 0)], 0).ShouldBe(expected, 1e-6f);
    }

    /// <summary>
    /// **A width of two** (`SetMaxCount( 2 )`): the wipe reseeds from the live 0.2 and 0.4, and the next update's 0.6 and 0.8
    /// blend from them, halfway 0.4 and 0.6.
    /// </summary>
    [Test]
    public void At_ATwoControllerModel_BlendsBothElements()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f, 0.4f, 0.9f, 0.9f] });
        track.OnNewModel(
            Facts(new ModelBoneController(TranslateX, 0f, 1f, 0), new ModelBoneController(TranslateX, 0f, 1f, 1)), at: 0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.6f, 0.8f, 0.9f, 0.9f] });

        float[] drawn = [.. track.At(5d + Delay)!.Value.BoneControllers.Take(2)];

        drawn[0].ShouldBe(0.4f, 1e-6f);
        drawn[1].ShouldBe(0.6f, 1e-6f);
    }

    /// <summary>3 @0 (0.9), then 4 @10 (prev 0.1, cycle 0.3) and 4 @20 (0.5); nothing loops.</summary>
    private static ScenePropTrack GuardedEarlier()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.9f, 1f)));
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.3f, 1f, PrevCycle: 0.1f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.5f, 1f, PrevCycle: 0.4f)) with { X = 2f });

        return track;
    }

    /// <summary>3 @0, then 4 @10 and 4 @20; 4 loops.</summary>
    private static ScenePropTrack ThreeFour()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => sequence == 4 }, at: 0);
        track.Add(10, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 4, 0.9f, 1f)) with { X = 2f });

        return track;
    }

    /// <summary>3 @5, 4 @8, then 3 stamped 6 at 9 — flushing the 4 — and 3 @20, 3 @30; 3 loops when <paramref name="loops"/>.</summary>
    private static ScenePropTrack Flushed(bool loops)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(5, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => loops && sequence == 3 }, at: 5);
        track.Add(8, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f)) with { X = 1f });
        track.Add(9, Layered(new SceneAnimationLayer(0, 3, 0.4f, 1f)) with { X = 2f }, 9, 6);
        track.Add(20, Layered(new SceneAnimationLayer(0, 3, 0.9f, 1f)) with { X = 3f });
        track.Add(30, Layered(new SceneAnimationLayer(0, 3, 0.2f, 1f)) with { X = 4f });

        return track;
    }

    /// <summary><see cref="Flushed"/> without the update that flushes the change: 3 @5, 4 @8, 3 @20, 3 @30.</summary>
    private static ScenePropTrack Unflushed(bool loops)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(5, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)));
        track.OnNewModel(Facts() with { SequenceLooping = sequence => loops && sequence == 3 }, at: 5);
        track.Add(8, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f)) with { X = 1f });
        track.Add(20, Layered(new SceneAnimationLayer(0, 3, 0.9f, 1f)) with { X = 3f });
        track.Add(30, Layered(new SceneAnimationLayer(0, 3, 0.2f, 1f)) with { X = 4f });

        return track;
    }

    /// <summary>A pose whose overlay vector is these elements.</summary>
    private static ScenePose Layered(params SceneAnimationLayer[] elements) =>
        new() { LayerElements = elements, Layers = SceneAnimationLayers.Accumulated(elements) };

    /// <summary>One field of one layer element carried.</summary>
    private static AnimationSent LayerSent(int element, int field) =>
        new(0, UInt128.One << ((element * AnimationSent.LayerFields) + field));

    /// <summary>A model with no pose parameters and these controllers.</summary>
    private static ModelFacts Facts(params ModelBoneController[] controllers) =>
        new([], StaticProp: false, SequenceLoops: null) { BoneControllers = controllers };
}
