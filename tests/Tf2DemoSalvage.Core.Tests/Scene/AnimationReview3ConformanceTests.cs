using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 3: the predicted var-map removal, the live draw after an unchanged latch, one layer settle rule, the guard
/// walk across a delay rise, the trim, the carried animation time and the interpolation list.
/// </summary>
/// <remarks>
/// Engine read for each: `UpdateRelevantInterpolatedVars` and `Remove`/`AddBaseAnimatingInterpolatedVars`
/// (<c>c_baseanimating.cpp:856-912</c>), `PostDataUpdate`'s latch, `OnStoreLastNetworkedValue` and `CheckInitPredictable`
/// (<c>c_baseentity.cpp:2570-2622</c>, <c>:2768-2797</c>, <c>:2674-2713</c>), `CTFWeaponBase::OnDataChanged`'s
/// `ShutdownPredictable` (<c>tf_weaponbase.cpp:3509-3512</c>), `AddVar` (<c>c_baseentity.cpp:6370-6417</c>),
/// `Interp_Interpolate` (<c>:861-893</c>), `OnLatchInterpolatedVariables` (<c>:2806-2836</c>), `BaseInterpolatePart1`
/// (<c>:2838-2873</c>), `GetInterpolationInfo` (<c>interpolatedvar.h:799-879</c>) and `CheckForLayerChanges`
/// (<c>c_baseanimatingoverlay.cpp:207-290</c>).
/// </remarks>
public sealed class AnimationReview3ConformanceTests
{
    private const double Interval = ScenePropTrack.Tf2TickInterval;

    private static readonly int Delay = ScenePropTrack.DelayTicksFor(Interval);

    /// <summary>
    /// **A predicted entity's variables are out of the var map, so nothing restores them** (item 1, Fable): pose 0.2 at 0,
    /// 0.6 carried at 10, and at 20 an update carrying nothing. `Interp_RestoreToLastNetworked` walks only the map
    /// (<c>c_baseentity.cpp:816-835</c>), so the live 0.6 persists and draws. Restored from the last networked value — the
    /// reset's 0.2 — the old model drew 0.2.
    /// </summary>
    [Test]
    public void At_APredictedEntityUpdatedWithNothing_KeepsItsLiveValue()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/weapons/w_models/w_rocketlauncher.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable: true);
        track.ResetLatched(0);
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, 10, 10, 10, PoseSent(0), predictable: true);
        track.Add(20, new ScenePose { X = 2f, PoseParameters = [0.6f] }, 20, 20, 20, default, predictable: true);

        track.At(20d)!.Value.PoseParameters[0].ShouldBe(0.6f);
    }

    /// <summary>
    /// **A POV recorder's weapon, made predictable by the update that created it** (item 1, Sonnet): created at 0 with the
    /// cycle 0.2, then `SetPredictable` (`CheckInitPredictable` at the end of that `PostDataUpdate`). 0.6 carried at 10 draws
    /// at 10 — no history writes it — and 20 omits the cycle and keeps 0.6. Each value is the live one at its arrival.
    /// </summary>
    [Test]
    public void At_AWeaponPredictedFromItsCreation_DrawsEachUpdatesLiveCycle()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/weapons/w_models/w_rocketlauncher.mdl");
        AnimationSent cycle = new(0, UInt128.Zero) { Cycle = true, AnimationTime = true };

        track.Add(0, new ScenePose { Cycle = 0.2f }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.SetPredictable(true);
        track.Add(10, new ScenePose { X = 1f, Cycle = 0.6f }, 10, 10, 10, cycle, predictable: true);
        track.Add(20, new ScenePose { X = 2f, Cycle = 0.6f }, 20, 20, 20, default, predictable: true);

        track.At(9d)!.Value.Cycle.ShouldBe(0.2f);
        track.At(10d)!.Value.Cycle.ShouldBe(0.6f);
        track.At(20d)!.Value.Cycle.ShouldBe(0.6f);
    }

    /// <summary>
    /// **Removed mid-interpolation, the live value draws at once**: 0.2 @0 and 0.6 @10 latched, the second update making
    /// the weapon predicted. The engine's `RemoveVar` takes `m_iv_flPoseParameter` out of the list `Interp_Interpolate`
    /// walks, so from 10 the live 0.6 stands, where the history would still be blending 0.2 → 0.6 until `10 + Delay`.
    /// </summary>
    [Test]
    public void At_AnEntityPredictedWhileInterpolating_DrawsTheLiveValueFromThatUpdate()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/weapons/w_models/w_rocketlauncher.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, 10, 10, 10, PoseSent(0), predictable: false);
        track.SetPredictable(true);

        track.At(9d)!.Value.PoseParameters[0].ShouldNotBe(0.6f);
        track.At(12d)!.Value.PoseParameters[0].ShouldBe(0.6f);
    }

    /// <summary>
    /// **Per parameter** (item 1, the cavecrew reviewer): pose [0.2, 0.3] predicted, 10 carries parameter 0 as 0.6, 20
    /// carries parameter 1 as 0.9 — the live array is [0.6, 0.9]. A restore before 20 put parameter 0 back to 0.2.
    /// </summary>
    [Test]
    public void At_APredictedEntitysPoseUpdatedOneParameterAtATime_KeepsEachLiveParameter()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/weapons/w_models/w_rocketlauncher.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f, 0.3f] }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.SetPredictable(true);
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f, 0.3f] }, 10, 10, 10, PoseSent(0), predictable: true);
        track.Add(20, new ScenePose { X = 2f, PoseParameters = [0.6f, 0.9f] }, 20, 20, 20, PoseSent(1), predictable: true);

        track.At(20d)!.Value.PoseParameters.ShouldBe([0.6f, 0.9f]);
    }

    /// <summary>
    /// **Prediction ending puts the variables back** (item 1): `ShutdownPredictable` → `AddVar`, with the histories and
    /// the last networked value they had before — the reset's 0.2 @0. At 40 a new time carries 0.8: restored from 0.2,
    /// written 0.8, latched, and interpolated from the reset toward it — `0.2 + 0.6 × (40 − Delay) / 40` at 40. Still
    /// removed, the live 0.8 would draw.
    /// </summary>
    [Test]
    public void At_APredictionThatEnded_InterpolatesFromTheHistoryItKept()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/weapons/w_models/w_rocketlauncher.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.SetPredictable(true);
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, 10, 10, 10, PoseSent(0), predictable: true);
        track.Add(30, new ScenePose { X = 3f, PoseParameters = [0.6f] }, 30, 30, 30, default, predictable: true);
        track.SetPredictable(false);
        track.Add(40, new ScenePose { X = 4f, PoseParameters = [0.8f] }, 40, 40, 40, PoseSent(0), predictable: false);

        track.At(40d)!.Value.PoseParameters[0].ShouldBe(0.2f + (0.6f * (40 - Delay) / 40f), 1e-6f);
    }

    /// <summary>
    /// **An unchanged latch leaves a settled variable drawing its live value** (item 2, Fable): 0.2 @0, 0.6 @10 — settled
    /// on the frame whose target reaches 10 — and 0.6 latched again @25, which `NoteChanged` finds equal and arms nothing
    /// (`interpolatedvar.h:633-639`). At 26 the engine draws the live 0.6; sampling the history bent a spline from 0.2
    /// through the two 0.6s, about 0.67.
    /// </summary>
    [Test]
    public void At_AnUnchangedLatchOnASettledVariable_DrawsTheHead()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f] });
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] });
        track.Add(25, new ScenePose { X = 2f, PoseParameters = [0.6f] });

        track.At(26d)!.Value.PoseParameters[0].ShouldBe(0.6f);
    }

    /// <summary>
    /// **The latch compares `m_flAnimTime` as the wire holds it, and only a carried one can change** (item 6, Fable): the
    /// time held at network tick 4990 while the packet's demo-to-network offset moves, so its demo-axis stamp goes 990 →
    /// 991. Not carried, or carried equal (a re-entry re-sends it), nothing latches; the control carries a new time.
    /// </summary>
    [TestCase(false, 4990, false)]
    [TestCase(false, 4991, false)]
    [TestCase(true, 4990, false)]
    [TestCase(true, 4991, true)]
    public void Add_AnAnimationTimeWhoseDemoStampDrifts_LatchesOnlyWhenTheWiresChanged(bool carried, int wire, bool latches)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(1000, new ScenePose { PoseParameters = [0.2f] }, 1000, 990, 4990, AnimationSent.Everything, predictable: false);

        AnimationLatch latch = track.Add(
            1002, new ScenePose { X = 1f, PoseParameters = [0.2f] }, 1002, 991, wire,
            new AnimationSent(0, UInt128.Zero) { AnimationTime = carried }, predictable: false);

        latch.ShouldBe(new AnimationLatch(latches, carried));
    }

    /// <summary>
    /// **A trim does not move the settle frame** (item 5, Fable, B438): 0.6 latched changed at 500 — the arming — then
    /// unchanged latches every tick 600-608, then 0.9 written without a new time at 610. Untrimmed, the variable settled at
    /// `500 + Delay` and 610's live 0.9 draws. A trim at 1000 keeps the arm (the last before the cut) but only eight
    /// entries before it, 601-608; a rescan from 500 against those settles at `608 + Delay`, after 610, and drew 0.6. The
    /// trimmed track must draw what the untrimmed one does.
    /// </summary>
    [Test]
    public void At_AfterATrimPastAnOldArm_DrawsWhatTheUntrimmedTrackDraws()
    {
        ScenePropTrack untrimmed = ArmedLongAgo();
        ScenePropTrack trimmed = ArmedLongAgo();

        trimmed.TrimBefore(1000);

        untrimmed.At(1000d)!.Value.PoseParameters[0].ShouldBe(0.9f);
        trimmed.At(1000d)!.Value.PoseParameters[0].ShouldBe(untrimmed.At(1000d)!.Value.PoseParameters[0]);
    }

    /// <summary>
    /// **A trim under the predicted schedule** (item 5(d), B860). Not the only other schedule — review 4 (item 2) found every
    /// step but the last of a multi-step schedule samples under its own `AsOf` instance, tested in
    /// <see cref="AnimationReview4ConformanceTests.At_AfterATrimUnderAMultiStepSchedule_DrawsWhatTheUntrimmedTrackDraws"/>.
    /// The predicted one is what `ScheduleFor` hands a weapon its class predicts, owned by the recorder, with `cl_predict` on —
    /// the same three terms `PredictedFor` gives `SetPredictable`, so the weapon's cycle, pose parameters and controllers
    /// are out of the var map (`RemoveBaseAnimatingInterpolatedVars`, <c>c_baseanimating.cpp:898-912</c>) and draw live,
    /// whatever the trim kept. Armed at 500 with unchanged latches 600-609, 0.9 written without a time at 610; predicted
    /// from 610. Trimmed at 1000 and sampled at 1000 under the predicted schedule, the weapon draws its live 0.9 trimmed
    /// or not. The control is the combination the timeline never makes — the predicted schedule on a track still in the
    /// var map — where the trimmed track's rescan settles on another frame and draws the 0.6 the untrimmed one does not.
    /// </summary>
    [TestCase(true, 0.9f, 0.9f)]
    [TestCase(false, 0.9f, 0.6f)]
    public void At_ATrimSampledUnderThePredictedSchedule_DrawsWhatTheUntrimmedTrackDraws(
        bool predicted, float untrimmedDraws, float trimmedDraws)
    {
        InterpolationSchedule schedule = InterpolationSchedule.Predicted(Interval);
        ScenePropTrack untrimmed = ArmedLongAgo(lastLatch: 609, predicted);
        ScenePropTrack trimmed = ArmedLongAgo(lastLatch: 609, predicted);

        trimmed.TrimBefore(1000);

        float[] drawn = [untrimmed.At(1000d, schedule)!.Value.PoseParameters[0], trimmed.At(1000d, schedule)!.Value.PoseParameters[0]];

        drawn.ShouldBe([untrimmedDraws, trimmedDraws]);
    }

    internal static ScenePropTrack ArmedLongAgo(int lastLatch = 608, bool predicted = false)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");

        track.Add(0, new ScenePose { PoseParameters = [0.2f] });
        track.Add(500, new ScenePose { X = 1f, PoseParameters = [0.6f] });

        for (int tick = 600; tick <= lastLatch; tick++)
        {
            track.Add(tick, new ScenePose { X = tick, PoseParameters = [0.6f] });
        }

        track.Add(610, new ScenePose { X = 610f, PoseParameters = [0.9f] }, 610, lastLatch, lastLatch, PoseSent(0), predictable: false);
        track.SetPredictable(predicted);

        return track;
    }

    /// <summary>
    /// **A layer settles by the entries the guard rewrote** (item 3, the cavecrew reviewer): sequence 5 @0 and 7 @10, each
    /// cycle 0.5, prev cycle 0.5, weight 1. The frame at 10 brackets the pair; its bone setup runs `CheckForLayerChanges`,
    /// making the older entry sequence 7, cycle 0.5 (the newer's prev cycle) and weight 1 — the newer exactly. So the frame
    /// at 11 finds no more changes (`COMPARE_HISTORY`, <c>interpolatedvar.h:862-870</c>), and a cycle of 0.8 written at 12
    /// without a new time draws. Settling on the stored entries waits for the target to reach 10, at 18, and drew 0.5.
    /// </summary>
    [Test]
    public void At_ALayerTheGuardMadeEqual_DrawsAWriteAfterItSettled()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer five = new(0, 5, 0.5f, 1f, Element: 0, PrevCycle: 0.5f);

        track.Add(0, Layered(five));
        track.Add(10, Layered(five with { Sequence = 7 }) with { X = 1f });
        track.Add(
            12, Layered(five with { Sequence = 7, Cycle = 0.8f }) with { X = 2f }, 12, 10, 10,
            new AnimationSent(0, UInt128.One << 1) { AnimationTime = true }, predictable: false);

        track.At(12d)!.Value.Layers.ShouldHaveSingleItem().Cycle.ShouldBe(0.8f);
    }

    /// <summary>
    /// **A settled layered prop's answer is reused while its elements hold the same bits** (item 10): two frames drawing
    /// one live update share one list. A later update writing the weight as −0 where it was +0 — equal as floats, not as
    /// bits — gets a new answer carrying the −0, as the engine's `memcmp` would tell the two apart.
    /// </summary>
    [Test]
    public void At_ASettledLayeredProp_ReusesItsAnswerOnlyForTheSameBits()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer layer = new(0, 3, 0.2f, 0.5f, Element: 0);
        AnimationSent weight = new(0, UInt128.One << 3) { AnimationTime = true };

        track.Add(0, Layered(layer));
        track.Add(10, Layered(layer with { Weight = 0f }) with { X = 1f }, 10, 0, 0, weight, predictable: false);
        // 20 carries nothing while its state says 0.9: the restore leaves the creation's 0.5 live, unlike what is stated, so
        // the drawn list is assembled — and kept for the next frame drawing the same update.
        track.Add(20, Layered(layer with { Weight = 0.9f }) with { X = 1.5f }, 20, 0, 0, default, predictable: false);
        track.Add(30, Layered(layer with { Weight = -0f }) with { X = 2f }, 30, 0, 0, weight, predictable: false);

        BitConverter.SingleToInt32Bits(track.At(12d)!.Value.Layers.ShouldHaveSingleItem().Weight).ShouldBe(0);

        IReadOnlyList<SceneAnimationLayer> first = track.At(21d)!.Value.Layers;
        IReadOnlyList<SceneAnimationLayer> second = track.At(22d)!.Value.Layers;
        float negative = track.At(31d)!.Value.Layers.ShouldHaveSingleItem().Weight;

        first.ShouldHaveSingleItem().Weight.ShouldBe(0.5f);
        second.ShouldBeSameAs(first);
        BitConverter.SingleToInt32Bits(negative).ShouldBe(BitConverter.SingleToInt32Bits(-0f));
    }

    /// <summary>
    /// **A client-side-animated cycle never takes the wire's, across a latch change** (item 8): 0.3 at creation and 0.7
    /// latched at 10 on a new time. `PreDataUpdate` saves the client's cycle (<c>c_baseanimating.cpp:4648</c>) and
    /// `PostDataUpdate` puts it back (<c>:4689-4692</c>), from 0 at construction (<c>:746-747</c>), so the seed handed to the
    /// client's advance is 0 before, at and after the latch. The server-animated twin draws the wire's cycles.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void At_AClientSideAnimatedCycleAcrossALatchChange_IsNeverTheWires(bool clientSide)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/resupply_locker.mdl")
        {
            ClientSideAnimated = clientSide,
        };

        track.Stamp(0);
        track.Add(0, new ScenePose { Cycle = 0.3f });
        track.Add(10, new ScenePose { X = 1f, Cycle = 0.7f });

        float[] drawn = [track.At(5d)!.Value.Cycle, track.At(12d)!.Value.Cycle, track.At(30d)!.Value.Cycle];

        drawn.ShouldBe(clientSide ? [0f, 0f, 0f] : [0.3f, 0.3f + (0.4f * (12 - Delay) / 10f), 0.7f], tolerance: 1e-6f);
    }

    /// <summary>
    /// **Its clock starts at its creation** (item 8): a client-side-animated prop created at tick 100 of a recording
    /// advances from 0 there (`FrameAdvance` from the constructed 0, <c>:5476-5546</c>), so the start the timeline hands
    /// the client's advance is tick 100's time, and a later update stating another cycle moves neither it nor the seed.
    /// Stamped at the recording's start (0, the old default), a prop that entered late drew a phase it never had.
    /// </summary>
    [Test]
    public void PropsAt_AClientSideAnimatedPropCreatedLate_ClocksItsCycleFromItsCreation()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/resupply_locker.mdl"],
            clientSideAnimated: true,
            (100, 1, [], 0.3f, null),
            (110, 1, [], 0.7f, null)));

        // The control: the build read the flag, and the first keyframe is the creation at 100.
        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();
        (track.FactsAt(105).ClientSideAnimated, track.FirstTick).ShouldBe((true, 100));

        ScenePose early = Drawn(timeline, 105);
        ScenePose late = Drawn(timeline, 112);

        early.AnimationStartSeconds.ShouldBe(100 * Interval, 1e-4);
        late.AnimationStartSeconds.ShouldBe(early.AnimationStartSeconds);
        (early.Cycle, late.Cycle).ShouldBe((0f, 0f));
    }

    /// <summary>
    /// **A flip to client-side animation keeps the cycle the client held** (item 8(a)): server-animated at 100 (0.3) and
    /// 116 (0.7), flipped at 120. `PreDataUpdate` saves `m_flOldCycle` (<c>c_baseanimating.cpp:4648</c>), the cycle drawn
    /// the frame before, and the flip's `PostDataUpdate` puts it back (<c>:4689-4692</c>); `FrameAdvance` reads
    /// <c>curtime − m_flAnimTime</c> (<c>:5480</c>) from the last time the server sent, not the flip's (review 4 item 5(a);
    /// the stamp is <c>:5525</c>). **A cold seek reads all three updates in the skip's first read loop** (B876 session 5m,
    /// open part (a)): no frame runs between them, and each update restores and unpacks `m_flCycle`
    /// (<c>c_baseentity.cpp:2164-2167</c>), so the flip finds 116's 0.7 — not the blend a stepped frame before 120 drew,
    /// 0.3 + 0.4 × (20 − delay) / 16, which this asserted until then. The control stays server-animated and draws the wire's
    /// blend between 116 and 120, with no integrated clock.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PropsAt_AFlipToClientSideAnimation_KeepsTheCycleDrawnTheFrameBefore(bool flips)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [false, false, flips],
            [null, null, null],
            (100, 1, [], 0.3f, null),
            (116, 1, [], 0.7f, null),
            (120, 1, [], 0.9f, null)));

        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();
        (track.FactsAt(119).ClientSideAnimated, track.FactsAt(125).ClientSideAnimated).ShouldBe((false, flips));

        static float Wire(double target) => target <= 116d
            ? 0.3f + (0.4f * (float)((target - 100d) / 16d))
            : 0.7f + (0.2f * (float)((target - 116d) / 4d));

        ScenePose drawn = Drawn(timeline, 125);

        if (flips)
        {
            timeline.LocalVision.LoopEndAfter(0).ShouldBeNull("the instrument: one read loop holds the whole file");
            drawn.Cycle.ShouldBe(0.7f, 1e-3f);
            AnimationReview4ConformanceTests.PlayedBy(drawn, 125 * Interval).ShouldBe(5 * Interval, 1e-6);
            Math.Abs(Wire(120 - Delay) - 0.7f).ShouldBeGreaterThan(1e-2f, "the control: the stepped frame before drew another cycle");
        }
        else
        {
            // The wire's blend between 116 and 120 (Hermite there, with 100 before it), not the seed.
            drawn.Cycle.ShouldBeInRange(0.7f, 0.9f);
            drawn.PlayedSeconds.ShouldBeNull();
        }
    }

    /// <summary>
    /// **A playback-rate change mid-sequence bends the cycle where it arrived** (item 8(b)): client-side animated from 100
    /// at rate 1, rate 2 stated at 110. `FrameAdvance` adds `flInterval * cyclerate * m_flPlaybackRate` per frame with the
    /// rate last received (<c>c_baseanimating.cpp:5492-5493</c>). **This is the cold seek's clock, so its frames are the skip
    /// grid's** (B876, the grid step): the padding ends the first read loop at 100, where the frame stamps; the frame drawing
    /// 115 reads the change and applies rate 2 to its whole interval: 30 rate-weighted ticks. A viewer stepping a frame a
    /// tick plays 10 at 1 and 5 at 2, 20 — the scene's per-frame rule, not this. The control keeps rate 1: 15.
    /// </summary>
    [TestCase(2f, 30)]
    [TestCase(1f, 15)]
    public void PropsAt_ARateChangeMidSequence_IntegratesTheRateThatWasInForce(float later, int playedTicks)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.PaddedDemo(
            AnimationReview4ConformanceTests.CreationClosesTheFirstLoop,
            0,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [true, true],
            [1f, later],
            (100, 1, [], 0.3f, null),
            (110, 1, [], 0.3f, null)));

        ScenePose drawn = Drawn(timeline, 115);

        drawn.PlaybackRate.ShouldBe(later, 1e-4f);
        drawn.AnimationStartSeconds.ShouldBe(100 * Interval, 1e-4);
        AnimationReview4ConformanceTests.PlayedBy(drawn, 115 * Interval).ShouldBe(playedTicks * Interval, 1e-6);
    }

    private static ScenePose Drawn(DemoTimeline timeline, int tick)
    {
        List<SceneProp> drawn = [];

        timeline.PropsAt(tick, drawn);

        return drawn.ShouldHaveSingleItem().Pose;
    }

    /// <summary>
    /// **A resize arms; only a listing interpolates** (item 7, Fable): element 0 settled, drawing 10's live 0.8. At 20 the
    /// vector grows, re-arming it (`AddVar`, <c>c_baseentity.cpp:6404</c>). If the update also moves the entity, its
    /// simulation latch lists it (<c>:2832-2835</c>) and the reset's 0.4 is interpolated again; if it neither moves nor
    /// changes its simulation time, nothing lists it, `Interp_Interpolate` never runs, and the live 0.8 stays drawn.
    /// </summary>
    [TestCase(true, 0.4f)]
    [TestCase(false, 0.8f)]
    public void At_AResizeOfASettledLayer_InterpolatesOnlyIfTheEntityIsListed(bool moves, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        AnimationSent weight = new(0, UInt128.One << 3);

        track.Add(0, Layered(first with { Weight = 0.4f }), 0, 0, null, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(10, Layered(first) with { X = 1f }, 10, 10, null, weight, predictable: false);
        track.Add(
            20, Layered(first, new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: 1)) with { X = moves ? 2f : 1f },
            moves ? 20 : 10, 20, null, weight, predictable: false);

        track.At(20d)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(expected);
    }

    /// <summary>
    /// **An origin still interpolating keeps the entity listed** (item 11, session 5l): `BaseInterpolatePart1` leaves the
    /// entity on `g_InterpolationList` while any var-map entry reports changes (<c>c_baseentity.cpp:2925-2928</c>), the
    /// origin and angles among them. The prop moves at 18 with no animation latch, so its origin is interpolating on the
    /// frame before the resize at 20, which lists nothing itself: still listed, the re-armed element 0 interpolates from
    /// the reset's 0.4. The control moves nothing at 18, so nothing was interpolating at 19 and the live 0.8 stays drawn.
    /// </summary>
    [TestCase(true, 0.4f)]
    [TestCase(false, 0.8f)]
    public void At_AnUnlistedResizeWhileTheOriginInterpolates_InterpolatesTheLayer(bool movedBefore, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        AnimationSent weight = new(0, UInt128.One << 3);

        track.Add(0, Layered(first with { Weight = 0.4f }), 0, 0, null, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(10, Layered(first) with { X = 1f }, 10, 10, null, weight, predictable: false);
        track.Add(18, Layered(first) with { X = movedBefore ? 2f : 1f }, movedBefore ? 18 : 10, 10, null, weight, predictable: false);
        track.Add(
            20, Layered(first, new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: 1)) with { X = movedBefore ? 2f : 1f },
            movedBefore ? 18 : 10, 20, null, weight, predictable: false);

        track.At(20d)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(expected);
    }

    /// <summary>
    /// **Under the watcher's `cl_interp_all` a listed entity stays listed** (item 5): `BaseInterpolatePart1` clears
    /// `bNoMoreChanges` every frame (<c>c_baseentity.cpp:2869-2870</c>), so the entity listed at 0 never left, and the
    /// resize at 20 that lists nothing interpolates element 0 from the reset's 0.4. At Valve's 0 the live 0.8 stays.
    /// </summary>
    [TestCase(true, 0.4f)]
    [TestCase(false, 0.8f)]
    public void At_AnUnlistedResizeUnderClInterpAll_InterpolatesAgain(bool all, float expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        AnimationSent weight = new(0, UInt128.One << 3);
        InterpolationSchedule schedule = InterpolationSchedule.From(new ClientInterp(All: all), new ServerConVars(), [], Interval);

        track.Add(0, Layered(first with { Weight = 0.4f }), 0, 0, null, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(10, Layered(first) with { X = 1f }, 10, 10, null, weight, predictable: false);
        track.Add(20, Layered(first, new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: 1)) with { X = 1f }, 10, 20, null, weight, predictable: false);

        track.At(20d, schedule)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(expected);
    }

    /// <summary>
    /// **A chain of unlisted resizes asks each listing once** (item 10, cost): listed at 0 and 10, then the layer vector
    /// grows on every tick from 20 to 31 with nothing moving, so no resize lists. Whether the entity is still listed at each
    /// resize asks whether anything interpolated on the frame before — every element re-armed by the previous resize, each
    /// asking the same of the frame before that. Nothing ever was, so the live 0.8 draws. The only listing any level asks
    /// about is the first (every level's `FirstListing`; no listing follows an arm) and the origin's latch at 10 (B876
    /// review 5, B1), so `ShouldInterpolate` is asked once at each, however long the chain. Unmemoised, this chain took 8 min 31 s and asked it more than 2^31 times.
    /// </summary>
    [Test]
    public void At_AChainOfUnlistedResizes_AsksEachListingOnce()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        AnimationSent weight = new(0, UInt128.One << 3);
        List<SceneAnimationLayer> elements = [first];
        List<int> asked = [];

        track.Add(0, Layered(first with { Weight = 0.4f }), 0, 0, null, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(10, Layered(first) with { X = 1f }, 10, 10, null, weight, predictable: false);

        for (int tick = 20; tick < 32; tick++)
        {
            elements.Add(new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: elements.Count));
            track.Add(tick, Layered([.. elements]) with { X = 1f }, 10, tick, null, weight, predictable: false);
        }

        track.ShouldInterpolateAt = (at, _) =>
        {
            asked.Add(at);
            return true;
        };

        track.At(31d)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(0.8f);

        // And 10, once: the origin 10 changed is interpolated only if 10's latch listed it (B876 review 5, B1).
        asked.ShouldBe([0, 10]);
    }

    /// <summary>
    /// **A rebound `ShouldInterpolate` forgets the answers of the last** (item 10): the resize at 20 of
    /// <see cref="At_AResizeOfASettledLayer_InterpolatesOnlyIfTheEntityIsListed"/>, moved, so its latch lists it and the
    /// reset's 0.4 interpolates. Rebound to refuse every listing, the same sample draws the live 0.8: a memo kept across the
    /// rebinding would answer from the first predicate.
    /// </summary>
    [Test]
    public void At_ARebindingThatRefusesTheListing_DrawsTheLiveValue()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        SceneAnimationLayer first = new(0, 3, 0.2f, 0.8f, Element: 0);
        AnimationSent weight = new(0, UInt128.One << 3);

        track.Add(0, Layered(first with { Weight = 0.4f }), 0, 0, null, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(10, Layered(first) with { X = 1f }, 10, 10, null, weight, predictable: false);
        track.Add(
            20, Layered(first, new SceneAnimationLayer(1, 5, 0f, 0.5f, Element: 1)) with { X = 2f }, 20, 20, null, weight,
            predictable: false);

        track.ShouldInterpolateAt = (_, _) => true;
        track.At(20d)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(0.4f);

        track.ShouldInterpolateAt = (_, _) => false;
        track.At(20d)!.Value.Layers.Single(layer => layer.Element == 0).Weight.ShouldBe(0.8f);
    }

    /// <summary>
    /// **A latch lists only under `ShouldInterpolate()`** (item 5; `c_baseentity.cpp:2832-2835`, `:3029-3053`): pose 0.2 at 0,
    /// and at 40 a new animation time latching 0.6 on an update that leaves the entity `EF_NODRAW` — not in the leaf system, so
    /// `IsVisible()` is false and nothing lists it. At 41 it is drawn again, restating the same time and position, so nothing
    /// lists it then either: `Interp_Interpolate` never runs and the live 0.6 draws. Visible at 40, the latch lists it, and
    /// at 41 the pose is still blending from 0.2.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PropsAt_ALatchOnAnUpdateThatHidTheEntity_ListsNothing(bool hidden)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl");
        ScenePose latched = new() { X = 1f, PoseParameters = [0.6f] };

        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.ResetLatched(0);
        track.Add(40, latched with { Hidden = hidden }, 40, 40, 40, PoseSent(0), predictable: false);
        track.Add(41, latched, 40, 40, 40, default, predictable: false);

        float drawn = Drawn(DemoTimeline.ForTracks([track]), 41).PoseParameters[0];

        if (hidden)
        {
            drawn.ShouldBe(0.6f);
        }
        else
        {
            drawn.ShouldBeLessThan(0.6f);
        }
    }

    /// <summary>
    /// **A follower is never interpolated** (item 7): `BaseInterpolatePart1` returns `INTERPOLATE_STOP` for a bone-merged
    /// entity with a move parent before `Interp_Interpolate` (<c>c_baseentity.cpp:2845-2850</c>), so 0.6 latched at 10
    /// draws at once. The same track unparented blends toward it for a delay — and so does a bone-merged, parented one whose
    /// wire move type is not `MOVETYPE_NONE` (the third term of `IsFollowingEntity`, <c>:3176-3179</c>; item 5): 8 is
    /// `MOVETYPE_NOCLIP`.
    /// </summary>
    [TestCase(true, 0, true)]
    [TestCase(false, 0, false)]
    [TestCase(true, 8, false)]
    public void At_ABoneMergedFollower_DrawsItsLiveValue(bool merged, int moveType, bool follows)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/weapons/c_models/c_shotgun/c_shotgun.mdl");

        if (merged)
        {
            track.BoneMerged = true;
            track.AttachedTo = 1;
        }

        track.MoveType = moveType;
        track.Stamp(0);
        track.Add(0, new ScenePose { PoseParameters = [0.2f] }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        track.Add(10, new ScenePose { X = 1f, PoseParameters = [0.6f] }, 10, 10, 10, PoseSent(0), predictable: false);

        float drawn = track.At(12d)!.Value.PoseParameters[0];

        if (follows)
        {
            drawn.ShouldBe(0.6f);
        }
        else
        {
            drawn.ShouldBeLessThan(0.6f);
        }
    }

    /// <summary>
    /// **The guard runs for whichever pair a frame brackets, after a delay rise too** (item 4, the cavecrew reviewer):
    /// sequence 3 @100 and 4 @104, the 4 arriving at 112 under a one-tick delay — every frame from its arrival aims past
    /// 104, so no frame before the rise brackets (100, 104). The delay rises to 14 at 113, so the frame at 114 aims at 100,
    /// brackets the pair, runs the guard and sets the element's looping flag from sequence 4. The later pair 4 @104 →
    /// 4 @113 (0.9 → 0.1) then blends the looping way. Stopping the walk at the newer entry never sees frame 114, and the
    /// looping and non-looping models draw alike.
    /// </summary>
    [Test]
    public void At_ADelayRiseBringingTheTargetBackToAPair_RunsItsGuard()
    {
        // The instrument first: the schedule is the one described.
        InterpolationSchedule schedule = Stepped(initial: 0f, (113, 3.9f));
        schedule.TicksAt(112).ShouldBe(1);
        schedule.TicksAt(113).ShouldBe(14);

        float looping = RiseAfterPassing(loops: true).At(120d)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        float straight = RiseAfterPassing(loops: false).At(120d)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        looping.ShouldNotBe(straight);
    }

    /// <summary>
    /// **The walk reads the CALLER's schedule** (item 4, Sonnet): the same track on the default 8-tick schedule, sampled
    /// under the stepped one. Under its own schedule no frame brackets (100, 104) — the frame at 112 aims exactly at 104 —
    /// so only a walk under the schedule passed in finds frame 114's guard and tells the looping model apart.
    /// </summary>
    [Test]
    public void At_SampledUnderAnotherSchedule_WalksTheGuardsFramesUnderIt()
    {
        InterpolationSchedule stepped = Stepped(initial: 0f, (113, 3.9f));

        float looping = RiseAfterPassing(loops: true, InterpolationSchedule.Tf2Default)
            .At(120d, stepped)!.Value.Layers.ShouldHaveSingleItem().Cycle;
        float straight = RiseAfterPassing(loops: false, InterpolationSchedule.Tf2Default)
            .At(120d, stepped)!.Value.Layers.ShouldHaveSingleItem().Cycle;

        looping.ShouldNotBe(straight);
    }

    private static ScenePropTrack RiseAfterPassing(bool loops, InterpolationSchedule? own = null)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl")
        {
            Interpolation = own ?? Stepped(initial: 0f, (113, 3.9f)),
        };

        track.Add(100, Layered(new SceneAnimationLayer(0, 3, 0.5f, 1f)), 100, 100);
        track.OnNewModel(new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceLooping = s => loops && s == 4 }, at: 100);
        track.Add(112, Layered(new SceneAnimationLayer(0, 4, 0.9f, 1f, PrevCycle: 0.8f)) with { X = 1f }, 112, 104);
        track.Add(113, Layered(new SceneAnimationLayer(0, 4, 0.1f, 1f, PrevCycle: 0.9f)) with { X = 2f }, 113, 113);

        return track;
    }

    /// <summary>
    /// A schedule of delays set by the server's interp-ratio bounds: a client at `cl_interp 0`, ratio 0 and 20 updates a
    /// second, so each step's amount is its ratio / 20 and its delay `TIME_TO_TICKS( amount ) + 1`.
    /// </summary>
    internal static InterpolationSchedule Stepped(float initial, params (int Tick, float Ratio)[] steps)
    {
        ClientInterp client = new(Interp: 0f, Ratio: 0f, UpdateRate: 20f);

        return InterpolationSchedule.From(
            client, Bounded(initial), [.. steps.Select(step => (step.Tick, Bounded(step.Ratio)))], Interval);

        static ServerConVars Bounded(float ratio)
        {
            ServerConVars server = new();
            string value = ratio.ToString(System.Globalization.CultureInfo.InvariantCulture);

            server.Apply(new SetConVarMessage(
            [
                new KeyValuePair<string, string>("sv_client_min_interp_ratio", value),
                new KeyValuePair<string, string>("sv_client_max_interp_ratio", value),
            ]));

            return server;
        }
    }

    private static AnimationSent PoseSent(int element) =>
        new(0, UInt128.Zero) { PoseParameters = 1 << element, AnimationTime = true };

    internal static ScenePose Layered(params SceneAnimationLayer[] elements) =>
        new() { LayerElements = elements, Layers = SceneAnimationLayers.Accumulated(elements) };
}
