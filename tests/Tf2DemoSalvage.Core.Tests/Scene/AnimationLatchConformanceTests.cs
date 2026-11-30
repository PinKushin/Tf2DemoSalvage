using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 2: one animation latch for the four animation variables, `m_bNeedsToInterpolate` per variable, and the live
/// value drawn once a variable has settled.
/// </summary>
/// <remarks>
/// Engine read for each: `PostDataUpdate`'s latch (`c_baseentity.cpp:2570`, `:2579-2587`: one
/// `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` under `!bPredictable &amp;&amp; !IsClientCreated()`), `NoteChanged`
/// and the re-arm it returns (`interpolatedvar.h:633-639`, `c_baseentity.cpp:2828-2829`), `AddVar` (`:6404`, every entry
/// armed), `Interp_Interpolate` (`:861-893`), `Reset` (`interpolatedvar.h:740-751`, which arms nothing),
/// `ResizeAnimationLayerCallback` (`c_baseanimatingoverlay.cpp:84-108`, which removes and re-adds every surviving watcher),
/// and `PreDataUpdate`'s restore (`c_baseentity.cpp:2164-2167`, `interpolatedvar.h:682-686`).
/// </remarks>
public sealed class AnimationLatchConformanceTests
{
    private static readonly int Delay = ScenePropTrack.DelayTicksFor(ScenePropTrack.Tf2TickInterval);

    private const int TranslateX = 0x0001;

    private const int LayerCycle = 1;

    private const int Weight = 3;

    /// <summary>
    /// **The pose parameters of an entity that states no animation time never latch** — the same `animTimeChanged`
    /// as the controllers. `ResetLatched` at 0 holds 0.2; the history settles at the frame whose target reaches 0
    /// (`0 + Delay`), and from then each update's live value draws at its arrival: 0.6 sent at 10, and at 20 an update
    /// carrying nothing restores the last networked value, the reset's 0.2. Latching on the packet tick, as before, drew
    /// 10's 0.6 a delay late and 20's restated 0.6.
    /// </summary>
    [Test]
    public void At_APoseParameterOfAnEntityStatingNoAnimationTime_DrawsEachUpdatesLiveValueAtOnce()
    {
        ScenePropTrack track = NoAnimationTime(
            (0, new ScenePose { PoseParameters = [0.2f] }, AnimationSent.Everything),
            (10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, PoseSent(0)),
            (20, new ScenePose { X = 2f, PoseParameters = [0.6f] }, default));

        track.At(9d)!.Value.PoseParameters[0].ShouldBe(0.2f);
        track.At(10d)!.Value.PoseParameters[0].ShouldBe(0.6f);
        track.At(20d)!.Value.PoseParameters[0].ShouldBe(0.2f);
    }

    /// <summary>**The cycle likewise** for a server-animated entity: `m_flCycle` 0.5 sent at 10 draws at 10.</summary>
    [Test]
    public void At_ACycleOfAnEntityStatingNoAnimationTime_DrawsTheLiveValueAtOnce()
    {
        ScenePropTrack track = NoAnimationTime(
            (0, new ScenePose { Cycle = 0.1f }, AnimationSent.Everything),
            (10, new ScenePose { X = 1f, Cycle = 0.5f }, new AnimationSent(0, 0) { Cycle = true }),
            (20, new ScenePose { X = 2f, Cycle = 0.5f }, default));

        track.At(10d)!.Value.Cycle.ShouldBe(0.5f);
        track.At(20d)!.Value.Cycle.ShouldBe(0.1f);
    }

    /// <summary>
    /// **A predicted entity never latches** (`!bPredictable`, `c_baseentity.cpp:2579`): the same update — a new animation
    /// time at 10 carrying 0.6 — latches on an unpredicted twin, which draws 0.2 + 0.4 × (10 − Delay) / 10 at 10, while the
    /// predicted one keeps its reset history and draws the live 0.6.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Add_APredictedEntitysNewAnimationTime_LatchesNothing(bool predictable)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable);
        track.ResetLatched(0);

        AnimationLatch latched = track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, 10, 10, 10, PoseSent(0), predictable);

        latched.Latched.ShouldBe(!predictable);
        track.At(10d)!.Value.PoseParameters[0].ShouldBe(predictable ? 0.6f : 0.2f + (0.4f * (10 - Delay) / 10f), 1e-6f);
    }

    /// <summary>
    /// **The frames before a client-side entity's update latched it each frame** (B876 item 12): `UpdateClientSideAnimation`
    /// runs `OnLatchInterpolatedVariables( LATCH_ANIMATION_VAR )` and `FrameAdvance` re-stamps `m_flAnimTime = curtime`
    /// (`c_baseanimating.cpp:5134-5146`, `:5525`), so a carried time equal to the last one stated still differs from what
    /// the entity holds and `animTimeChanged` latches (`c_baseentity.cpp:2570`). Both updates state time 10 and the second
    /// writes a pose parameter: the client-side entity latches and counts the write; the server-animated control holds 10,
    /// latches nothing and counts none.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Add_ACarriedUnchangedTimeAfterClientSideFrames_LatchesOnlyAClientSideEntity(bool clientSide)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl") { ClientSideAnimated = clientSide };

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 10, AnimationSent.Everything, false);
        AnimationLatch latched = track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, 10, 10, 10, PoseSent(0), false);

        (latched.Latched, latched.ClientSideWrite, latched.ClientSideCarried).ShouldBe((clientSide, clientSide, clientSide));
    }

    /// <summary>
    /// **B886's widened half, after a latch** (`c_baseentity.cpp:879-887`, `:2828-2829`): 0.2 latched at 0 and 0.6 at 10,
    /// which settles at the frame whose target reaches 10. At 30 an update carries the controller as 0.9 without a new
    /// animation time — no latch — so the live value draws from its arrival, and at 40 one carrying nothing restores the
    /// last networked 0.6. Dropping the write after the first latch drew 0.6 at 30.
    /// </summary>
    [Test]
    public void At_AControllerWrittenAfterItSettled_DrawsLiveUntilTheNextLatch()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f] }, 0, 0, 0, AnimationSent.Everything, false);
        track.OnNewModel(Facts(new ModelBoneController(TranslateX, 0f, 1f, 0)), at: 0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.6f] }, 10, 10, 10, new AnimationSent(1, 0) { AnimationTime = true }, false);
        track.Add(30, new ScenePose { X = 3f, BoneControllers = [0.9f] }, 30, 10, 10, new AnimationSent(1, 0) { AnimationTime = true }, false);
        track.Add(40, new ScenePose { X = 4f, BoneControllers = [0.9f] }, 40, 10, 10, default, false);

        track.At(29d)!.Value.BoneControllers[0].ShouldBe(0.6f);
        track.At(30d)!.Value.BoneControllers[0].ShouldBe(0.9f);
        track.At(40d)!.Value.BoneControllers[0].ShouldBe(0.6f);
    }

    /// <summary>
    /// **A latch that changes nothing does not re-arm** (`NoteChanged` returns false on an equal head,
    /// `interpolatedvar.h:633-639`; only a true sets `m_bNeedsToInterpolate`, `c_baseentity.cpp:2828-2829`): 0.6 settled
    /// at `10 + Delay`, latched again unchanged at 25, then 0.9 carried unlatched at 30 draws at 30. Re-armed at 25, the
    /// variable would interpolate until `25 + Delay` and draw 0.6 at 30.
    /// </summary>
    [Test]
    public void At_AnUnchangedLatchBeforeAnUnlatchedWrite_LeavesTheVariableSettled()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        track.Add(0, new ScenePose { BoneControllers = [0.2f] }, 0, 0, 0, AnimationSent.Everything, false);
        track.OnNewModel(Facts(new ModelBoneController(TranslateX, 0f, 1f, 0)), at: 0);
        track.Add(10, new ScenePose { X = 1f, BoneControllers = [0.6f] }, 10, 10, 10, new AnimationSent(1, 0) { AnimationTime = true }, false);
        track.Add(25, new ScenePose { X = 2f, BoneControllers = [0.6f] }, 25, 25, 25, new AnimationSent(1, 0) { AnimationTime = true }, false);
        track.Add(30, new ScenePose { X = 3f, BoneControllers = [0.9f] }, 30, 25, 25, new AnimationSent(1, 0) { AnimationTime = true }, false);

        track.At(30d)!.Value.BoneControllers[0].ShouldBe(0.9f);
    }

    /// <summary>
    /// **The cycle's `NoteChanged` compares the cycle alone**: 0.6 settled, latched again unchanged at 25 — the sequence
    /// beside it is this project's component, not the engine's value — then 0.9 written unlatched at 30 draws at 30.
    /// </summary>
    [Test]
    public void At_AnUnchangedCycleLatchBeforeAnUnlatchedWrite_LeavesTheCycleSettled()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        AnimationSent cycleSent = new(0, UInt128.Zero) { Cycle = true, AnimationTime = true };

        track.Add(0, new ScenePose { Cycle = 0.2f }, 0, 0, 0, AnimationSent.Everything, false);
        track.Add(10, new ScenePose { X = 1f, Cycle = 0.6f }, 10, 10, 10, cycleSent, false);
        track.Add(25, new ScenePose { X = 2f, Cycle = 0.6f }, 25, 25, 25, cycleSent, false);
        track.Add(30, new ScenePose { X = 3f, Cycle = 0.9f }, 30, 25, 25, cycleSent, false);

        track.At(30d)!.Value.Cycle.ShouldBe(0.9f);
    }

    /// <summary>
    /// **A flip off the client-side animation list re-arms the cycle** (B876 item 12): `PostDataUpdate`'s
    /// `RemoveFromClientSideAnimationList` (`c_baseanimating.cpp:4690-4697`) calls `UpdateRelevantInterpolatedVars`, whose
    /// `AddVar` of `m_iv_flCycle` with a changed `EXCLUDE_AUTO_INTERPOLATE` re-adds it armed (`c_baseentity.cpp:6378-6382`).
    /// Created client-side at 0 with 0.2, the update at 20 turns it server-animated and writes 0.9 with no animation time:
    /// re-armed, the cycle interpolates its history at 20 and draws 0.2. The control is server-animated throughout, settled
    /// long before 20, and draws the live 0.9.
    /// </summary>
    [TestCase(true, 0.2f)]
    [TestCase(false, 0.9f)]
    public void At_AFlipOffTheClientSideListWithAnUnlatchedWrite_ReArmsTheCycle(bool flips, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl") { ClientSideAnimated = flips };

        track.Add(0, new ScenePose { Cycle = 0.2f }, 0, 0, 0, AnimationSent.Everything, false);
        track.Stamp(0);
        track.ClientSideAnimated = false;
        track.Add(20, new ScenePose { X = 1f, Cycle = 0.9f }, 20, 0, 0, new AnimationSent(0, UInt128.Zero) { Cycle = true }, false);
        track.Stamp(20);

        track.At(20d)!.Value.Cycle.ShouldBe(expected);
    }

    /// <summary>
    /// **A flip on an entity holding no model removes the animation variables instead** (B876 item 8):
    /// `UpdateRelevantInterpolatedVars` adds them only while `GetModelPtr()` answers (`c_baseanimating.cpp:872-884`), else
    /// `RemoveBaseAnimatingInterpolatedVars` takes them out of the map — so the cycle is not interpolated and the live 0.9
    /// draws, where the same flip holding a model re-arms and draws 0.2 (the test above).
    /// </summary>
    [Test]
    public void At_AFlipOnAnEntityHoldingNoModel_RemovesTheCycleAndDrawsLive()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl") { ClientSideAnimated = true };

        track.Add(0, new ScenePose { Cycle = 0.2f }, 0, 0, 0, AnimationSent.Everything, false);
        track.Stamp(0);
        track.HeldModel = string.Empty;
        track.ClientSideAnimated = false;
        track.Add(20, new ScenePose { X = 1f, Cycle = 0.9f }, 20, 0, 0, new AnimationSent(0, UInt128.Zero) { Cycle = true }, false);
        track.Stamp(20);

        track.At(20d)!.Value.Cycle.ShouldBe(0.9f);
    }

    /// <summary>
    /// **A model with a header puts them back, armed** (B876 item 8): `OnNewModel` ends in `UpdateRelevantInterpolatedVars`
    /// (`c_baseanimating.cpp:1186`), whose `AddVar` re-adds each with `m_bNeedsToInterpolate = true`
    /// (`c_baseentity.cpp:6396-6404`). Removed by the no-model flip at 20, the model set at 30 re-arms the cycle, so the
    /// update's unlatched 0.5 is overwritten by the history's 0.2 — where left out of the map, the live 0.5 would draw.
    /// </summary>
    [Test]
    public void At_AModelSetAfterANoModelFlip_ReArmsTheCycle()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl") { ClientSideAnimated = true };

        track.Add(0, new ScenePose { Cycle = 0.2f }, 0, 0, 0, AnimationSent.Everything, false);
        track.Stamp(0);
        track.HeldModel = string.Empty;
        track.ClientSideAnimated = false;
        track.Add(20, new ScenePose { X = 1f, Cycle = 0.9f }, 20, 0, 0, new AnimationSent(0, UInt128.Zero) { Cycle = true }, false);
        track.Stamp(20);
        track.HeldModel = "models/buildables/sentry1.mdl";
        track.OnNewModel(new ModelFacts([], StaticProp: false, SequenceLoops: null), 30);
        track.Add(30, new ScenePose { X = 2f, Cycle = 0.5f }, 30, 0, 0, new AnimationSent(0, UInt128.Zero) { Cycle = true }, false);
        track.Stamp(30);

        track.At(30d)!.Value.Cycle.ShouldBe(0.2f);
    }

    /// <summary>
    /// **The layers likewise**: weight 0.4 latched at 0 and 0.6 at 10, settled; 0.9 carried unlatched at 30 draws at 30.
    /// The control is a twin whose update at 30 is not yet settled — sent at 12, where the history still interpolates
    /// toward 10 — and draws the interpolated weight.
    /// </summary>
    [Test]
    public void At_ALayerWrittenAfterItSettled_DrawsLiveAndOnlyOnceSettled()
    {
        ScenePropTrack settled = Weighted(writtenAt: 30);
        ScenePropTrack moving = Weighted(writtenAt: 12);

        settled.At(30d)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(0.9f);
        moving.At(12d)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(0.4f + (0.2f * (12 - Delay) / 10f), 1e-6f);
    }

    /// <summary>
    /// **A second `Reset` does not re-arm** (`interpolatedvar.h:740-751` touches no `m_bNeedsToInterpolate`): the pose
    /// settled at `Delay`; a reset at 12 leaves it settled, so 0.7 sent at 14 draws at 14. Waiting for the target to reach
    /// the second reset — the rule before — drew the reset's 0.6 until 12 + Delay.
    /// </summary>
    [Test]
    public void At_ASecondResetOnASettledVariable_LeavesTheLiveValueDrawn()
    {
        ScenePropTrack track = NoAnimationTime(
            (0, new ScenePose { PoseParameters = [0.2f] }, AnimationSent.Everything),
            (10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, PoseSent(0)));

        track.ResetLatched(12);
        track.Add(14, new ScenePose { X = 2f, PoseParameters = [0.7f] }, 14, 14, null, PoseSent(0), false);

        track.At(14d)!.Value.PoseParameters[0].ShouldBe(0.7f);
    }

    /// <summary>
    /// **A resize re-arms every surviving element** (`ResizeAnimationLayerCallback`, `c_baseanimatingoverlay.cpp:84-108`;
    /// `AddVar`'s `m_bNeedsToInterpolate = true`, `c_baseentity.cpp:6404`): element 0 has settled and draws 10's live 0.8.
    /// At 20 the vector grows to two, so element 0 interpolates again and its history — the reset's 0.4 — writes over the
    /// live value until the next update. The control is the same update without the resize, which stays live.
    /// </summary>
    [TestCase(true, 0.4f)]
    [TestCase(false, 0.8f)]
    public void At_AResizeOfASettledLayer_InterpolatesItAgain(bool grows, float expected)
    {
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        ScenePropTrack track = NoAnimationTime(
            (0, Layered(first with { Weight = 0.4f }), AnimationSent.Everything),
            (10, Layered(first) with { X = 1f }, LayerSent(0, Weight)));

        ScenePose twenty = grows ? Layered(first, new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: 1)) : Layered(first);

        track.Add(20, twenty with { X = 2f }, 20, 20, null, LayerSent(0, Weight), false);

        track.At(20d)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(expected);
    }

    /// <summary>
    /// **Output level, through the timeline** (item 5): an entity the track began on mid-life — no creation, no reset —
    /// restores the last networked value the client held, which is the whole state, not zeros. Its second update carries
    /// only element 0's cycle, so the drawn layer keeps its stated weight 0.7 and order, with the new cycle.
    /// </summary>
    [Test]
    public void PropsAt_ANeverLatchedLayerUpdatedInOneField_KeepsTheFieldsItDidNotCarry()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer stated = new(0, 3, 0.2f, 0.7f, Element: 0, PrevCycle: 0.1f);

        track.Add(0, Layered(stated), 0, 0, null, AnimationSent.Everything, false);
        track.Add(10, Layered(stated with { Cycle = 0.5f }) with { X = 1f }, 10, 10, null, LayerSent(0, LayerCycle), false);

        DemoTimeline timeline = DemoTimeline.ForTracks([track]);
        List<SceneProp> drawn = [];

        timeline.PropsAt(12d, drawn);

        SceneAnimationLayer layer = drawn.ShouldHaveSingleItem().Pose.Layers.ShouldHaveSingleItem();

        layer.Weight.ShouldBe(0.7f);
        layer.Cycle.ShouldBe(0.5f);
        layer.Sequence.ShouldBe(3);
    }

    /// <summary>
    /// **`Motion` wakes at an unlatched write** (B438: stepped must equal cold): at 20 the same pose is restated — the
    /// keyframe collapses and nothing simulates — but carries no pose parameter, so the restore makes the live value the
    /// reset's 0.2 again. Asked at 19, after every other moment has passed, the track must name 20.
    /// </summary>
    [Test]
    public void Motion_AnUnlatchedWriteUnderACollapsedKeyframe_IsAWake()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        ScenePose held = new() { X = 1f, PoseParameters = [0.6f] };

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, null, AnimationSent.Everything, false);
        track.ResetLatched(0);
        track.Add(10, held, 10, 10, null, PoseSent(0), false);
        track.Add(20, held, 10, 20, null, default, false);

        track.Motion(19d, blend: true, InterpolationSchedule.Tf2Default).NextWake.ShouldBe(20d);
        track.At(20d)!.Value.PoseParameters[0].ShouldBe(0.2f);
    }

    /// <summary>
    /// **The cycle's unlatched write is a wake too** (B876 review 3, item 11): the pose case with the cycle — 0.2 reset at 0,
    /// 0.6 carried at 10 with no animation time, and at 20 the collapsed restatement carrying nothing, whose restore makes
    /// the live cycle 0.2 again. Asked at 19 the track names 20, and draws 0.2 there.
    /// </summary>
    [Test]
    public void Motion_AnUnlatchedCycleWriteUnderACollapsedKeyframe_IsAWake()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        ScenePose held = new() { X = 1f, Cycle = 0.6f };

        track.Add(0, new ScenePose { Cycle = 0.2f }, 0, 0, null, AnimationSent.Everything, false);
        track.ResetLatched(0);
        track.Add(10, held, 10, 10, null, new AnimationSent(0, UInt128.Zero) { Cycle = true }, false);
        track.Add(20, held, 10, 20, null, default, false);

        track.Motion(19d, blend: true, InterpolationSchedule.Tf2Default).NextWake.ShouldBe(20d);
        track.At(20d)!.Value.Cycle.ShouldBe(0.2f);
    }

    /// <summary>
    /// **A controller's unlatched write is a wake** (item 11): a declared controller, 0.2 reset at 0, 0.6 carried at 10
    /// with no animation time, and at 20 the collapsed restatement carrying nothing — the restore's 0.2 draws from 20.
    /// </summary>
    [Test]
    public void Motion_AnUnlatchedControllerWriteUnderACollapsedKeyframe_IsAWake()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePose held = new() { X = 1f, BoneControllers = [0.6f] };

        track.Add(0, new ScenePose { BoneControllers = [0.2f] }, 0, 0, null, AnimationSent.Everything, false);
        track.OnNewModel(Facts(new ModelBoneController(TranslateX, 0f, 1f, 0)), at: 0);
        track.ResetLatched(0);
        track.Add(10, held, 10, 10, null, new AnimationSent(1, UInt128.Zero), false);
        track.Add(20, held, 10, 20, null, default, false);

        track.Motion(19d, blend: true, InterpolationSchedule.Tf2Default).NextWake.ShouldBe(20d);
        track.At(20d)!.Value.BoneControllers[0].ShouldBe(0f);
    }

    /// <summary>
    /// **A layer's unlatched write is a wake** (item 11): weight 0.4 at the creation, 0.8 carried at 10 with no animation
    /// time, and at 20 the collapsed restatement carrying nothing — the restore's 0.4 draws from 20.
    /// </summary>
    [Test]
    public void Motion_AnUnlatchedLayerWriteUnderACollapsedKeyframe_IsAWake()
    {
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.4f, Element: 0);
        ScenePose held = Layered(first with { Weight = 0.8f }) with { X = 1f };
        ScenePropTrack track = NoAnimationTime((0, Layered(first), AnimationSent.Everything));

        track.Add(10, held, 10, 10, null, LayerSent(0, Weight), false);
        track.Add(20, held, 10, 20, null, default, false);

        track.Motion(19d, blend: true, InterpolationSchedule.Tf2Default).NextWake.ShouldBe(20d);
        track.At(20d)!.Value.Layers.ShouldHaveSingleItem().Weight.ShouldBe(0.4f);
    }

    /// <summary>
    /// **A width change reseeds the last networked pose from the live one** (item 11; `SetMaxCount` then `Reset`,
    /// `interpolatedvar.h:1291-1295`, `:750`): created [0.2, 0.3], 0.6 carried unlatched at 10, then the model's two
    /// parameters set the width at 10. An update at 20 carrying nothing restores [0.6, 0.3]. With no width change the last
    /// networked value is still the creation's, and the restore draws 0.2.
    /// </summary>
    [TestCase(true, 0.6f)]
    [TestCase(false, 0.2f)]
    public void At_AnUpdateAfterAPoseWidthChange_RestoresTheLiveValueTheResetTook(bool newModel, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f, 0.3f] }, 0, 0, null, AnimationSent.Everything, false);
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f, 0.3f] }, 10, 10, null, PoseSent(0), false);

        if (newModel)
        {
            track.OnNewModel([false, false], at: 10, staticPropModel: false);
        }

        track.Add(20, new ScenePose { X = 2f, PoseParameters = [0.6f, 0.3f] }, 20, 20, null, default, false);

        track.At(20d)!.Value.PoseParameters[0].ShouldBe(expected);
    }

    /// <summary>
    /// **A live value equal to the stated list in its bits draws the stated list itself, once per update** (item 11,
    /// `MergedArray`): a live +0 under a stated +0 hands back the stated reference, and asked twice at that update the same
    /// reference; a live −0 under a stated +0 differs in its bits and draws a new list holding −0.
    /// </summary>
    [TestCase(0f, true)]
    [TestCase(-0f, false)]
    public void At_ALiveValueOverTheStatedList_IsTheStatedListOnlyWhenItsBitsMatch(float live, bool stated)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        float[] statedList = [0f];

        // Created with the live value, which the update at 20 — carrying nothing — restores under a stated +0.
        track.Add(0, new ScenePose { PoseParameters = [live] }, 0, 0, null, AnimationSent.Everything, false);
        track.Add(20, new ScenePose { X = 2f, PoseParameters = statedList }, 20, 20, null, default, false);

        // Past the delay, where the keyframe the frame reads is 20's — whose list, as stored, is the stated one (the store
        // may share a value-equal list from an earlier keyframe, D217, so it is asked of the store).
        IReadOnlyList<float> drawn = track.At(20d + Delay + 1)!.Value.PoseParameters;

        ReferenceEquals(drawn, track.Held(20d + Delay + 1)!.Value.PoseParameters).ShouldBe(stated);
        BitConverter.SingleToInt32Bits(drawn[0]).ShouldBe(BitConverter.SingleToInt32Bits(live));
        track.At(20.5d + Delay + 1)!.Value.PoseParameters.ShouldBeSameAs(drawn);
    }

    /// <summary>
    /// **A trim keeps the last arming and write at or before its cut, and drops the rest before it** (item 11,
    /// `LiveValue.DropBefore`): armed at 0, 10 and 20, written at 10 and 20, cut at 10 — the arming and write at 10 stay,
    /// 0's goes, and 20's are untouched.
    /// </summary>
    [Test]
    public void DropBefore_ACutOnAnArming_KeepsItAndDropsTheOneBefore()
    {
        ScenePropTrack.LiveValue writes = new();

        writes.Armed(0);
        writes.Wrote(0, [0.2f]);
        writes.Armed(10);
        writes.Wrote(10, [0.6f]);
        writes.Armed(20);
        writes.Wrote(20, [0.9f]);

        writes.DropBefore(10);

        writes.ArmedBy(9).ShouldBeNull();
        writes.ArmedBy(10).ShouldBe(10);
        writes.NotedBy(9).ShouldBeFalse();
        writes.LiveAt(15).ShouldBe([0.6f]);
        writes.WriteAfter(10).ShouldBe(20);
        writes.ArmedBy(25).ShouldBe(20);
    }

    /// <summary>
    /// **Output level, through the build** (item 7): a synthetic prop stating no animation time, created at 0 with pose
    /// 0.2, sent 0.6 at 10 and nothing at 20. The build's two arguments decide it: `animationTime` — a constant time
    /// latches every update on the packet tick and draws 10 a delay late — and the decoder's sent list — a constant
    /// "everything" writes the state's 0.6 at 20 where `PreDataUpdate` restored the reset's 0.2.
    /// </summary>
    [Test]
    public void PropsAt_ABuiltPropStatingNoAnimationTime_DrawsWhatEachUpdateLeft()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/door.mdl"],
            (0, 1, [0.2f], null, null),
            (10, 1, [0.6f], null, null),
            (20, 1, [], null, null)));

        Drawn(timeline, 10).PoseParameters[0].ShouldBe(0.6f);
        Drawn(timeline, 20).PoseParameters[0].ShouldBe(0.2f);
    }

    /// <summary>
    /// **The control for the counter above**: the same prop stating an animation time on every update latches every one
    /// on a carried time.
    /// </summary>
    [Test]
    public void Build_APropStatingAnAnimationTimeEachUpdate_LatchesOnlyOnACarriedTime()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/door.mdl"],
            animationLag: 0,
            (0, 1, [0.2f], null, null),
            (10, 1, [0.6f], null, null),
            (20, 1, [0.7f], null, null)));

        timeline.AnimationLatches.ShouldBe(3);
    }

    private static ScenePose Drawn(DemoTimeline timeline, int tick)
    {
        List<SceneProp> drawn = [];

        timeline.PropsAt(tick, drawn);

        return drawn.ShouldHaveSingleItem().Pose;
    }

    /// <summary>Weight 0.4 latched at 0, 0.6 at 10, then 0.9 carried at <paramref name="writtenAt"/> with no new time.</summary>
    private static ScenePropTrack Weighted(int writtenAt)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer layer = new(0, 3, 0.2f, 0.4f, Element: 0);

        track.Add(0, Layered(layer), 0, 0, 0, AnimationSent.Everything, false);
        track.Add(10, Layered(layer with { Weight = 0.6f }) with { X = 1f }, 10, 10, 10, LayerSent(0, Weight), false);
        track.Add(writtenAt, Layered(layer with { Weight = 0.9f }) with { X = 2f }, writtenAt, 10, 10, LayerSent(0, Weight), false);

        return track;
    }

    /// <summary>A track created by the first update, reset as a creation is, then updated stating no animation time.</summary>
    private static ScenePropTrack NoAnimationTime(params (int Tick, ScenePose Pose, AnimationSent Sent)[] updates)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        foreach ((int tick, ScenePose pose, AnimationSent sent) in updates)
        {
            track.Add(tick, pose, tick, tick, animationTime: null, sent, predictable: false);

            if (tick == updates[0].Tick)
            {
                track.ResetLatched(tick);
            }
        }

        return track;
    }

    /// <summary>One pose parameter carried, with the animation time (a time not carried cannot change, review 3).</summary>
    private static AnimationSent PoseSent(int element) =>
        new(0, UInt128.Zero) { PoseParameters = 1 << element, AnimationTime = true };

    /// <summary>One layer field carried, with the animation time.</summary>
    private static AnimationSent LayerSent(int element, int field) =>
        new(0, UInt128.One << ((element * AnimationSent.LayerFields) + field)) { AnimationTime = true };

    private static ScenePose Layered(params SceneAnimationLayer[] elements) =>
        new() { LayerElements = elements, Layers = SceneAnimationLayers.Accumulated(elements) };

    private static ModelFacts Facts(params ModelBoneController[] controllers) =>
        new([], StaticProp: false, SequenceLoops: null) { BoneControllers = controllers };
}
