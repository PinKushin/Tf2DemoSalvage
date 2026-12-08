using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **A checkpoint window answers a settle inside its dropped span as the whole timeline does** (B920 round 5), through
/// the production path: `Checkpoints.Walk` trims before `Finish` assigns the window's schedule, so a carry primed under
/// any other schedule than the one the window samples under is never read.
/// </summary>
/// <remarks>
/// The engine decides a settle on the frame that finds nothing more to interpolate (`bNoMoreChanges`, which takes the
/// entity off the list, <c>c_baseentity.cpp:2925-2928</c>), and a variable settled before the delay rises holds until
/// a latch re-arms it
/// (`CheckCLInterpChanged` sets the amount and nothing else, <c>c_baseentity.cpp:6443-6465</c>). A trim deletes
/// history the engine would have pruned anyway; it must not change which frame settled.
/// </remarks>
public sealed class CheckpointSettleCarryConformanceTests
{
    /// <summary>
    /// The prop slides 0 to 10 over ticks 1 to 10, sends nothing to 20, and is restated every second tick from 20 to
    /// 200. Without <paramref name="early"/>, the delay is TF2's default (8 ticks) until it rises to 34 at
    /// <paramref name="rise"/>: the change at 10 settled at 18, before the first restatement, so the origin holds its
    /// target at 10. With it, a ratio of 5 from tick 2 delays 17 ticks and the rise comes at 24, before that change
    /// could settle: nothing holds. Each window keeps one tick of track history, so the change is gone from the later
    /// windows; their origin target must be the whole timeline's at every tick they answer.
    /// Red first, without the fix: 72 and 74 for 10 from 90 (the carry keyed on the trim's schedule instance, never
    /// read). With the carry read but primed under Valve's default schedule: the early case held, 10 for 2 to 5.
    /// </summary>
    /// <param name="early">Whether the delay is raised to 17 ticks at tick 2.</param>
    /// <param name="rise">The tick the delay rises to 34.</param>
    [TestCase(false, 90)]
    [TestCase(true, 24)]
    public void TargetFor_AWindowWhoseTrimDroppedTheChange_AnswersAsTheWholeTimeline(bool early, int rise)
    {
        int velocities = WindowsAnswerAsTheWholeTimeline(
            Rested(early, rise), 1, "whose trim dropped the change at 10", oldest => oldest > 10);

        // Only the late rise holds: the early case compares no velocity by design (round 8, item 6).
        if (!early)
        {
            velocities.ShouldBeGreaterThan(0, "the instrument: velocities compared at the late rise's hold");
        }
    }

    /// <summary>
    /// **A flushed entry kept as the oldest, the change dropped** (B920 round 8, item 1): the late-rise fixture listed
    /// every fourth tick from 20, each listing sent again the tick after, a tick earlier, which flushes the first
    /// (`interpolatedvar.h:709-714`). A window whose oldest kept entry is a flushed one (an even arrival past 10) holds
    /// the target at 10, before every live entry; its bracket is the run's oldest live entry, not index 0. Since the B920
    /// lead's review a trim keeps every entry the engine's list still holds, the live entry at 10 among them, so no window
    /// here keeps a flushed one as its oldest any more, and the case is gone with the defect that made it: a target held
    /// at 10 means the list holds 10. Kept as the re-sent fixture's comparison over every window.
    /// </summary>
    [Test]
    public void SmoothVelocityAt_ReSentListingsAfterAHeldChange_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(Rested(false, 90, every: 4, resent: true), 1, "compared", _ => true)
            .ShouldBeGreaterThan(0, "the instrument: velocities compared at the held target");

    /// <summary>
    /// **A flushed entry kept before the change** (B920 round 8, item 1): listed every twelfth tick, with the change
    /// at 10 arriving at 11 behind an entry stamped 11 that arrived at 10 and that it flushes. A window keeping the
    /// flushed entry as its oldest pairs the change with the next entry, and the whole timeline's spline steps over the
    /// flushed entry to 9 as its third sample (`interpolatedvar.h:846-858`).
    /// </summary>
    [Test]
    public void SmoothVelocityAt_AWindowKeepingAFlushedEntryBeforeTheChange_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(
                Rested(false, 90, every: 12, flushedBeforeChange: true), 1, "keeping the flushed entry at 10",
                oldest => oldest == 10)
            .ShouldBeGreaterThan(0, "the instrument: velocities compared at the held target");

    /// <summary>
    /// **The change kept as the oldest entry** (B920 round 6, item 1): the fixture of the late-rise case, listed every
    /// twelfth tick from 20, so at the checkpoint at 100 the eight entries kept are 10 to 92 and the one before the
    /// change, 9, is dropped. After the rise the origin holds its target at 10, where the whole timeline's spline reads
    /// 9 as its third sample and the window had only the pair. Red (the round-5 carry, taken only for a dropped
    /// change): velocity (0, 0, 0) for (66.67, 0, 0) at 100 to 115.
    /// </summary>
    /// <remarks>
    /// The values (round 7, GLM): the change arrives at 10 with changetime 10 and value 10; the entry before it, 9 at
    /// 9, arrives at 9. A trim to 100 keeps eight entries, the oldest arriving at 10, so the change is kept and 9 is
    /// not; the whole timeline's spline at the held target is (9, 10, 20), fraction 0.
    /// </remarks>
    [Test]
    public void SmoothVelocityAt_AWindowKeepingTheChangeAsItsOldestEntry_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(
                Rested(false, 90, every: 12), 1, "keeping 10 as the oldest", oldest => oldest == 10)
            .ShouldBeGreaterThan(0, "the instrument: velocities compared at the held target");

    /// <summary>
    /// **An animation variable's re-arm inside the dropped span** (B920 round 6, item 3): the back-step fixture with
    /// the cycle changed at 10 and its animation time restated on every frame, so the back-step at 20 re-arms the
    /// cycle and it never settles again; after the rise nothing holds. A window whose trim dropped the re-arm held the
    /// cycle's target at its change's time. Red (no re-arm carried for an animation variable): 5 for 77 at 110 and
    /// 5 for 79 after.
    /// </summary>
    [Test]
    public void TargetFor_AWindowWhoseTrimDroppedACycleReArm_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(
            BackStepped(cycle: true), 60, "whose trim dropped 20", oldest => oldest > 20, Compared.Cycle);

    /// <summary>
    /// **A layer element's settle inside the dropped span** (B920 round 7): an overlay whose weight drops from 0.8 to
    /// 0.4 at 10 settles at 18 and holds after the rise at 90, as the origin of the late-rise case. Every layer
    /// `TargetFor` asks the element's whole entry under the generic settle, so the trim's prime must be keyed so.
    /// Red (keyed by the layer settle's variable, which nothing asks): a target past 10 for 10 from 90.
    /// </summary>
    [Test]
    public void TargetFor_AWindowWhoseTrimDroppedALayerChange_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(
            Layered(0, 90), 1, "whose trim dropped the change at 10", oldest => oldest > 10, Compared.Layer);

    /// <summary>
    /// **A layer element's re-arm inside the dropped span** (B920 round 7): the same overlay with the clock stepping
    /// 15 ticks back at 20, as <see cref="BackStepped"/>, and the rise at 110. Red (the re-arm not carried): 5 for 77
    /// at 110 and 5 for 79 after.
    /// </summary>
    [Test]
    public void TargetFor_AWindowWhoseTrimDroppedALayerReArm_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(
            Layered(15, 110), 60, "whose trim dropped 20", oldest => oldest > 20, Compared.Layer);

    /// <summary>
    /// **A re-arm inside the dropped span is carried** (B920 round 5, item 2): the change at 10 settles at 18; at 20
    /// the server's clock steps 15 ticks back, so the frame there runs with curtime below the last listed frame's and
    /// re-arms every variable (`Interp_Interpolate`, <c>c_baseentity.cpp:861-873</c>). Restated every second tick, its
    /// target never passes the newest entry, so it never settles again, and after the delay rises at 110 nothing holds:
    /// the whole timeline answers the pruned floor, 79 at 120. A window whose trim dropped the re-arm found no re-arm
    /// (its listings are gone) and held at the change's time, 5. Red first: 5 for 77 at 110 and 5 for 79 after.
    /// </summary>
    [Test]
    public void TargetFor_AWindowWhoseTrimDroppedAReArm_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(BackStepped(), 60, "whose trim dropped 20", oldest => oldest > 20);

    /// <summary>
    /// **A kept change's re-arm read through another history's dropped arrivals** (B920 round 8, item 3): the cycle
    /// changes at 60, settles at 68 and has no entry after it, so a trim keeps it; the origin is restated every second
    /// tick from 70, where the clock steps 60 ticks back and re-arms every variable (`Interp_Interpolate`,
    /// <c>c_baseentity.cpp:861-873</c>); the delay rises at 76. A trim past the step drops the origin's arrivals and
    /// the listings around it. Two reads differed. The cycle's arm at 60 asked for its first listing (`EffectiveArm`)
    /// found the dropped listing gone and moved to the first kept one, so the frames after the rise read as unlisted
    /// and the pruned floor was lost: -8 for 54 at 86 and the plain target after. With the arm carried, the re-arm
    /// walk from the settle at 68 read the origin's dropped arrivals around 70 and found no re-arm: 60 for 56 to 59
    /// at 150.
    /// </summary>
    [Test]
    public void TargetFor_AWindowKeepingASparseChangeWhoseReArmReadsDroppedArrivals_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(SparseCycleStepped(), 1, "keeping the cycle's change", oldest => oldest <= 60,
            Compared.Cycle);

    /// <summary>
    /// **A walk under the viewer's settings keeps the clock's lag** (B920 round 9): the frame target is the frame less
    /// the delay less the lag, so after the 15-tick back-step at 20 a target names entries 15 ticks older than the
    /// delay alone reaches. The same motion and rise without the step is the control: its reach is the delay alone.
    /// Red first (the lag left out): a difference of 0 for 15. The windows then answer as the whole timeline.
    /// </summary>
    [Test]
    public void Walk_UnderTheViewersSettingsOverAClockThatStepsBack_KeepsTheLag()
    {
        DemoTimeline.Checkpoints steppedWalk = DemoTimeline.Checkpoints.Walk(BackStepped(), 16, new WindowSettings())
            .ShouldNotBeNull();
        DemoTimeline.Checkpoints levelWalk = DemoTimeline.Checkpoints.Walk(Rested(early: false, rise: 110), 16, new WindowSettings())
            .ShouldNotBeNull();

        (steppedWalk.Reach.TrackTicks - levelWalk.Reach.TrackTicks).ShouldBe(15);

        // **One walk each** (B920, walk once): the clock pass read the rise at 110 and the step at 20 before the walk,
        // so neither walk found its end facts needing further than its trims kept. A clock pass that missed either would
        // still answer correctly, by walking again, and only this shows it. Red with the clock pass's ConVars ignored:
        // three passes for two.
        steppedWalk.Passes.ConvertAll(pass => pass.Pass).ShouldBe(["clock", "walk"], "the step's lag and the rise at 110, read by the clock pass");
        levelWalk.Passes.ConvertAll(pass => pass.Pass).ShouldBe(["clock", "walk"], "the rise's bounds, read by the clock pass");
        WindowsAnswerAsTheWholeTimeline(BackStepped(), 0, "after the back-step", oldest => oldest > 20)
            .ShouldBeGreaterThan(0, "the instrument: velocities compared under the viewer's reach");
    }

    /// <summary>
    /// **A re-send stamped below every entry a window keeps** (B920 round 10; round 9's open `Rested` case): after
    /// the rise at 90 the prop is sent again stamped 9, below the change at 10, which flushes everything after 9.
    /// The engine had pruned the entries before 9 long before (`RemoveEntriesPreviousTo`, `interpolatedvar.h:782-795`),
    /// so its history is the re-send alone and the velocity there has no third sample. The whole timeline kept them and
    /// read 8 as the spline's third sample; a window of 60 ticks' reach had dropped them, and answered the engine's 0.
    /// Red with `ScenePropTrack.ExposedBelowACut` answering false: velocity 0 for 133.34.
    /// </summary>
    /// <param name="restampedAt">The listing the re-send follows.</param>
    [TestCase(100)]
    [TestCase(102)]
    [TestCase(104)]
    [TestCase(106)]
    public void SmoothVelocityAt_AReSendStampedBelowEveryKeptEntry_AnswersAsTheWholeTimeline(int restampedAt) =>
        WindowsAnswerAsTheWholeTimeline(
                Rested(early: false, rise: 90, restampedAt: restampedAt), 60, "after the re-send", _ => true)
            .ShouldBeGreaterThan(0, "the instrument: velocities compared");

    /// <summary>
    /// **A carried change a kept entry flushed later is not held** (B920 round 9, the sweep): the change at 10 settles,
    /// and a trim that drops it carries its changetime. At 71 the prop is sent again stamped 9, which flushes the
    /// change and everything after it (`interpolatedvar.h:709-714`), so the whole timeline's change is the re-send's.
    /// A window keeping 71 named the flushed change from its carry. Red first (the flush check inverted): 10 for 9
    /// after the rise at 90, and the velocity 131.22 for 133.34. The re-send also flushes the anchor the trim keeps for
    /// the velocity, entry 9; judged live at the cut rather than at the checkpoint, the stale anchor drew 0 for 133.34.
    /// Round 10: 133.34 was the whole timeline reading an entry the engine had pruned; both now answer 0.
    /// </summary>
    [Test]
    public void TargetFor_AWindowKeepingAnEntryThatFlushedTheCarriedChange_AnswersAsTheWholeTimeline() =>
        WindowsAnswerAsTheWholeTimeline(
            Rested(early: false, rise: 90, restampedAt: 70), 60, "keeping 71 and not 10",
            oldest => oldest is > 10 and <= 71);

    /// <summary>Which variable a comparison reads.</summary>
    private enum Compared
    {
        /// <summary>The origin, and its velocity.</summary>
        Origin,

        /// <summary>The cycle.</summary>
        Cycle,

        /// <summary>Overlay element 0, its whole entry.</summary>
        Layer,
    }

    /// <summary>Every counted window answers the variable as the whole timeline.</summary>
    /// <param name="demo">The recording.</param>
    /// <param name="counted">What the counted windows are, for the instrument's message.</param>
    /// <param name="counts">Whether a window counts, from its history's oldest kept arrival.</param>
    /// <param name="compared">The variable compared.</param>
    /// <param name="trackReach">
    /// The track history each checkpoint keeps, in ticks; 0 walks under the viewer's settings. One tick drops the
    /// change while the rise still matters; the back-step needs a reach past the delay (34) and the clock's lag (15),
    /// as a walk under the viewer's settings keeps (B920 round 9), or the window lacks the entries the pruned floor
    /// names.
    /// </param>
    /// <returns>
    /// How many velocities were compared: the origin's only, and with one tick of reach only at the held target. A
    /// caller comparing the cycle or a layer discards it, since it is 0 there by construction.
    /// </returns>
    private static int WindowsAnswerAsTheWholeTimeline(
        byte[] demo, int trackReach, string counted, System.Func<int, bool> counts, Compared compared = Compared.Origin)
    {
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints walk = (trackReach == 0
            ? DemoTimeline.Checkpoints.Walk(demo, 16, new WindowSettings())
            : DemoTimeline.Checkpoints.Walk(demo, 16, 60, trackReach)).ShouldNotBeNull();
        ScenePropTrack all = Prop(whole);
        ScenePropTrack.HistoryVariable variable = compared switch
        {
            Compared.Cycle => ScenePropTrack.CycleVariable,
            Compared.Layer => ScenePropTrack.WholeVariable,
            _ => ScenePropTrack.OriginVariable,
        };
        List<string> differ = [];
        List<int> windows = [];
        int velocities = 0;

        foreach (int start in walk.Ticks.Where(tick => tick > 20 && tick + 15 <= all.EndTick))
        {
            ScenePropTrack windowed = Prop(walk.Window(start, start + 15));

            if (!counts(History(windowed).ArrivalAt(0).Received))
            {
                continue;
            }

            windows.Add(start);

            for (int tick = start; tick <= start + 15; tick++)
            {
                double expected = all.TargetFor(History(all), tick, all.Interpolation, variable);
                double actual = windowed.TargetFor(History(windowed), tick, windowed.Interpolation, variable);

                // Bit-exact: the window must take the whole timeline's branch, not a nearby value.
                if (System.BitConverter.DoubleToInt64Bits(actual) != System.BitConverter.DoubleToInt64Bits(expected))
                {
                    differ.Add($"{tick} (window from {start}): {actual} for {expected}");
                }

                // The held target feeds `EstimateAbsVelocity` too (round 5, item 3), which a player's animation reads.
                // Not with one tick of reach outside a hold: a plain target then precedes what the window kept.
                if (compared != Compared.Origin || (trackReach == 1 && expected is not 10d))
                {
                    continue;
                }

                (float X, float Y, float Z) velocity = windowed.SmoothVelocityAt(tick, windowed.Interpolation);
                (float X, float Y, float Z) wholeVelocity = all.SmoothVelocityAt(tick, all.Interpolation);
                velocities++;

                if (velocity != wholeVelocity)
                {
                    differ.Add($"{tick} (window from {start}): velocity {velocity} for {wholeVelocity}");
                }
            }
        }

        // The instrument: at least one window crosses the case; the starts say which.
        windows.ShouldNotBeEmpty($"the instrument: windows {counted}");
        differ.ShouldBeEmpty($"windows {counted}: {string.Join(", ", windows)}");

        return velocities;

        InterpolatedHistory History(ScenePropTrack track) => compared switch
        {
            Compared.Cycle => track.AnimationHistory,
            Compared.Layer => track.LayerHistory(0).ShouldNotBeNull(),
            _ => track.Simulation,
        };
    }

    /// <summary>
    /// The instrument's control: the whole timeline holds the origin's target at the change's time after the rise in
    /// the late-rise case, and does not in the early one or after the back-step's re-arm, so the comparisons above
    /// cross the held branch both ways. The back-step's clock lags 15 ticks from 20 on. The held velocity is the
    /// spline's older segment at fraction 0, one unit a tick (round 7): 66.67 a second at TF2's 0.015 s tick. The
    /// back-steps answer 79 at 110, the rise's own frame (the oldest entry their latches left, round 14), where an
    /// unknown re-arm holds 5; the layer that settled
    /// holds at 10 as the origin does.
    /// </summary>
    [Test]
    public void TargetFor_TheWholeTimelineAfterTheRise_HoldsOnlyWhenTheChangeSettledFirst()
    {
        ScenePropTrack late = Prop(DemoTimeline.Build(Rested(early: false, rise: 90)));
        ScenePropTrack sparse = Prop(DemoTimeline.Build(Rested(early: false, rise: 90, every: 12)));
        ScenePropTrack early = Prop(DemoTimeline.Build(Rested(early: true, rise: 24)));
        ScenePropTrack stepped = Prop(DemoTimeline.Build(BackStepped()));
        ScenePropTrack layered = Prop(DemoTimeline.Build(Layered(15, 110)));
        ScenePropTrack layerRested = Prop(DemoTimeline.Build(Layered(0, 90)));
        InterpolatedHistory layer = layered.LayerHistory(0).ShouldNotBeNull();
        InterpolatedHistory restedLayer = layerRested.LayerHistory(0).ShouldNotBeNull();

        late.TargetFor(late.Simulation, 100, late.Interpolation, ScenePropTrack.OriginVariable).ShouldBe(10d);
        late.SmoothVelocityAt(100, late.Interpolation).X.ShouldBe(66.67f, 0.01f);
        sparse.SmoothVelocityAt(100, sparse.Interpolation).X.ShouldBe(66.67f, 0.01f);
        early.TargetFor(early.Simulation, 30, early.Interpolation, ScenePropTrack.OriginVariable).ShouldNotBe(10d);
        (stepped.Clock.LagAt(19), stepped.Clock.LagAt(20)).ShouldBe((0, 15));
        // The oldest entry the engine model held at the frame, after its latches pruned (B920 round 16, item 15): 79,
        // where round 12 pinned 77. Round 14 put the change down to the packet clock running 15 ticks ahead of the
        // frame's; it does not, as the slam at 20 sets the frame's clock to the packets'. Frame 110's own latch prunes
        // before its interpolation does, which the floor did not count until round 14.
        double stepOldest = Oldest(BackStepped(), tick => tick < 20 ? tick : tick - 15, "origin", 110);
        double layerOldest = Oldest(Layered(15, 110), tick => tick < 20 ? tick : tick - 15, "layer", 110);
        (stepOldest, layerOldest).ShouldBe((79d, 79d), "the engine model's oldest entries");
        stepped.TargetFor(stepped.Simulation, 110, stepped.Interpolation, ScenePropTrack.OriginVariable)
            .ShouldBe(stepOldest);
        stepped.TargetFor(stepped.Simulation, 120, stepped.Interpolation, ScenePropTrack.OriginVariable)
            .ShouldBe(Oldest(BackStepped(), tick => tick < 20 ? tick : tick - 15, "origin", 120));
        layered.TargetFor(layer, 110, layered.Interpolation, ScenePropTrack.WholeVariable).ShouldBe(layerOldest);
        layerRested.TargetFor(restedLayer, 100, layerRested.Interpolation, ScenePropTrack.WholeVariable)
            .ShouldBe(10d);

        // Round 9 (Gemini, Fable): the round-8 fixtures' whole-timeline answers, pinned.
        ScenePropTrack resent = Prop(DemoTimeline.Build(Rested(false, 90, every: 4, resent: true)));
        ScenePropTrack flushed = Prop(DemoTimeline.Build(Rested(false, 90, every: 12, flushedBeforeChange: true)));
        ScenePropTrack sparseCycle = Prop(DemoTimeline.Build(SparseCycleStepped()));

        resent.SmoothVelocityAt(100, resent.Interpolation).X.ShouldBe(66.67f, 0.01f);
        flushed.SmoothVelocityAt(100, flushed.Interpolation).X.ShouldBe(66.67f, 0.01f);
        sparseCycle.TargetFor(sparseCycle.AnimationHistory, 86, sparseCycle.Interpolation, ScenePropTrack.CycleVariable)
            .ShouldBe(54d);
        sparseCycle.TargetFor(
                sparseCycle.AnimationHistory, 150, sparseCycle.Interpolation, ScenePropTrack.CycleVariable)
            .ShouldBe(56d);

        // Round 10 (Gemini): round 9's re-stamped fixture, the re-send's change held at 9. Its velocity is 0: the
        // engine had pruned every entry before 9 by 70, so the re-send's flush leaves it alone and the pair at 9 has no
        // third sample. Round 9 pinned 133.34 in its commit, the spline through the pruned entry 8.
        ScenePropTrack restamped = Prop(DemoTimeline.Build(Rested(early: false, rise: 90, restampedAt: 70)));

        restamped.TargetFor(restamped.Simulation, 100, restamped.Interpolation, ScenePropTrack.OriginVariable)
            .ShouldBe(9d);
        restamped.SmoothVelocityAt(100, restamped.Interpolation).X.ShouldBe(0f);
    }

    /// <summary>
    /// **An animation variable's settle is carried too** (B920 round 5, item 1; B876's `CarriesAt`): the cycle changes
    /// from 0.2 to 0.6 at 10, with a new animation time, and settles 8 ticks later. Latches restating 0.6 every tick
    /// from 40 to 48 re-list the prop and change nothing; 0.9 written at 50 with no new time latches nothing, so the
    /// settled cycle draws it live. Round 6's window whose trim dropped 10 kept only the eight entries 41 to 48, and a
    /// settle scanned again from 10 against those settled after 50: 0.6 drew. Since the B920 lead's review a trim keeps
    /// every entry the engine's list still holds, and with nothing else latched that list holds 10 at every cut, so the
    /// fixture also restates 0.6 at 20 to 24 and 30 to 34: the latch at 48 prunes below 36.67 and keeps only the three
    /// newest below it (`interpolatedvar.h:782-795`), so the engine itself drops 10 and the windows compared are those
    /// whose trim dropped it. The prop sends nothing after 50: a later packet would list it again and interpolate the
    /// write away in both. The control: the whole timeline draws 0.9 from 50 on. Red by sabotage with the primed answers'
    /// read inverted (`SettleFrame`'s `own &amp;&amp; read.Primed`). Skipping only the trim's animation prime leaves it green
    /// (the kept entries alone settle the change before 50) and reddens the two cycle re-arm tests in this class.
    /// </summary>
    [Test]
    public void PropsAt_AWindowWhoseTrimDroppedACycleChange_DrawsTheWholeTimelinesCycle()
    {
        Dictionary<int, float> cycles = new() { [1] = 0.2f, [10] = 0.6f, [50] = 0.9f };
        Dictionary<int, int> animTimes = new() { [1] = 1, [10] = 10 };
        IEnumerable<int> ticks =
            [1, 10, 20, 22, 24, 30, 32, 34, .. Enumerable.Range(40, 11), .. Enumerable.Range(26, 50).Select(step => step * 2)];

        foreach (int tick in (int[])[20, 22, 24, 30, 32, 34, .. Enumerable.Range(40, 9)])
        {
            cycles[tick] = 0.6f;
            animTimes[tick] = tick;
        }

        byte[] demo = SyntheticProp.DemoWithCycles(
            [], cycles, animTimes, [.. ticks.Select(tick => (tick, tick, (int?)null, (float?)null, tick <= 50))]);
        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 16, 60, 1).ShouldNotBeNull();
        List<string> differ = [];
        List<int> windows = [];

        // 0.9 as the wire's cycle quantizes it.
        SyntheticProp.PoseAt(whole, 60).Cycle.ShouldBe(0.9f, 0.001f, "the control: settled before the write, it draws");

        foreach (int start in walk.Ticks.Where(tick => tick > 50 && tick + 15 <= 150))
        {
            DemoTimeline window = walk.Window(start, start + 15);

            // Only a window whose trim dropped the change at 10 crosses the case (round 6, item 6).
            if (Prop(window).AnimationHistory.ArrivalAt(0).Received <= 10)
            {
                continue;
            }

            windows.Add(start);

            for (int tick = start; tick <= start + 15; tick++)
            {
                float expected = SyntheticProp.PoseAt(whole, tick).Cycle;
                float actual = SyntheticProp.PoseAt(window, tick).Cycle;

                if (System.BitConverter.SingleToInt32Bits(actual) != System.BitConverter.SingleToInt32Bits(expected))
                {
                    differ.Add($"{tick} (window from {start}): {actual} for {expected}");
                }
            }
        }

        windows.ShouldNotBeEmpty("the instrument: windows whose trim dropped the change at 10");
        differ.ShouldBeEmpty($"windows from {string.Join(", ", windows)}");
    }

    /// <summary>
    /// The changetime of the oldest entry <see cref="EngineInterpolationModel"/> held of a watcher at a frame, after the
    /// frame's latches pruned; every packet of these fixtures is a frame of the 1-to-10, then even, ticks.
    /// </summary>
    private static double Oldest(byte[] demo, Func<int, int> server, string watcher, int frame)
    {
        ScenePropTrack track = Prop(DemoTimeline.Build(demo));
        Dictionary<int, int> packets = Enumerable.Range(1, 10).Concat(Enumerable.Range(10, 71).Select(step => step * 2))
            .Distinct().ToDictionary(tick => tick, server);
        Dictionary<string, double?[]> oldest = [];

        EngineInterpolationModel.Run(track, packets, 160, oldest: oldest);

        return oldest[watcher][frame].ShouldNotBeNull();
    }

    private static ScenePropTrack Prop(DemoTimeline timeline) =>
        timeline.Props.Single(track =>
            track.EntityIndex is SyntheticProp.PropEntityIndex or SyntheticAnimatingProp.EntityIndex);

    /// <summary>The prop sliding to 10 by tick 10, then listed every <paramref name="every"/> ticks to 200.</summary>
    /// <param name="early">Whether a ratio of 5 is in force from tick 2.</param>
    /// <param name="rise">The tick a ratio of 10 comes in.</param>
    /// <param name="every">The restatements' spacing.</param>
    /// <param name="resent">
    /// Whether each listing from 20 on is sent again the tick after with a simulation time one tick earlier, which
    /// flushes the first (round 8): every other entry is flushed, so a trim keeps a flushed entry as its oldest in some
    /// windows. A re-send at the same time would latch nothing (`PostDataUpdate` latches on a new simulation time).
    /// </param>
    /// <param name="flushedBeforeChange">
    /// Whether the change at 10 arrives a tick late, at 11, behind an entry stamped 11 that arrived at 10 with the old
    /// value: the change flushes it, so the change's live predecessor is 9, two entries back.
    /// </param>
    /// <param name="restampedAt">
    /// A listing after which the prop is sent again the tick after stamped 9, below the change at 10, which flushes the
    /// change and every entry after it (round 9).
    /// </param>
    private static byte[] Rested(
        bool early, int rise, int every = 2, bool resent = false, bool flushedBeforeChange = false,
        int? restampedAt = null)
    {
        List<(int Tick, SetConVarMessage Message)> conVars = [(rise, Ratio(10))];

        if (early)
        {
            conVars.Insert(0, (2, Ratio(5)));
        }

        // Every second tick a packet, so a checkpoint can fall anywhere; only every `every`th lists the prop.
        IEnumerable<int> ticks = Enumerable.Range(1, 10).Concat(Enumerable.Range(10, 91).Select(index => index * 2));

        return SyntheticProp.DemoWithMotionAndConVars(
            [.. conVars],
            [
                .. ticks.SelectMany(tick => Frames(tick, tick <= 10 || (tick - 20) % every == 0)),
            ]);

        IEnumerable<(int, int, int?, float?, bool)> Frames(int tick, bool listed)
        {
            if (flushedBeforeChange && tick == 10)
            {
                yield return (10, 10, 11, 9, true);
                yield return (11, 11, 10, 10, true);
                yield break;
            }

            yield return (tick, tick, tick, System.Math.Min(tick, 10), listed);

            if (resent && listed && tick >= 20)
            {
                yield return (tick + 1, tick + 1, tick - 1, 10, true);
            }

            if (tick == restampedAt)
            {
                yield return (tick + 1, tick + 1, 9, 10, true);
            }
        }
    }

    /// <summary>The prop's clock stepping 15 ticks back at 20, restated every 2 ticks; the rise at 110.</summary>
    /// <param name="cycle">Whether the cycle changes at 10 and every frame restates the animation time.</param>
    private static byte[] BackStepped(bool cycle = false)
    {
        IEnumerable<int> ticks = Enumerable.Range(1, 10).Concat(Enumerable.Range(10, 71).Select(step => step * 2));
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames =
        [
            .. ticks.Select(tick => (tick, tick < 20 ? tick : tick - 15, (int?)(tick < 20 ? tick : tick - 15),
                (float?)System.Math.Min(tick, 10), true)),
        ];

        return SyntheticProp.DemoWithCycles(
            [(110, Ratio(10))],
            cycle ? new Dictionary<int, float> { [1] = 0.2f, [10] = 0.6f } : [],
            cycle ? frames.ToDictionary(frame => frame.Tick, frame => frame.ServerTick) : [],
            frames);
    }

    /// <summary>
    /// An overlay element whose weight drops from 0.8 to 0.4 at 10, restated every second tick from 20 to 160, the
    /// simulation and animation times on the server's clock, which steps <paramref name="step"/> ticks back at 20.
    /// </summary>
    /// <param name="step">How far the clock steps back at 20.</param>
    /// <param name="rise">The tick a ratio of 10 comes in.</param>
    private static byte[] Layered(int step, int rise)
    {
        int[] ticks = [.. Enumerable.Range(1, 10), .. Enumerable.Range(10, 71).Select(index => index * 2)];

        return SyntheticAnimatingProp.SteppedOverlayDemo(
            tick => tick < 20 ? tick : tick - step,
            [(rise, Ratio(10))],
            [.. ticks.Select(tick => (float?)(tick < 10 ? 0.8f : 0.4f))],
            [.. ticks.Select(tick => (tick, 1, new[] { 0f, 0f }, (float?)null, (int?)null))]);
    }

    /// <summary>
    /// A back-step fixture from 51 to 220 with the cycle's animation time sent only from 51 to 60 (the change at 60),
    /// so its history stops there while the origin is restated every second tick from 70; the clock steps 60 ticks
    /// back at 70 and the delay rises at 76.
    /// </summary>
    private static byte[] SparseCycleStepped()
    {
        IEnumerable<int> ticks = Enumerable.Range(51, 10).Concat(Enumerable.Range(35, 76).Select(step => step * 2));
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames =
        [
            .. ticks.Select(tick => (tick, tick < 70 ? tick : tick - 60, (int?)(tick < 70 ? tick : tick - 60),
                (float?)System.Math.Min(tick, 60), true)),
        ];

        return SyntheticProp.DemoWithCycles(
            [(76, Ratio(10))],
            new Dictionary<int, float> { [51] = 0.2f, [60] = 0.6f },
            Enumerable.Range(51, 10).ToDictionary(tick => tick),
            frames);
    }

    /// <summary>`sv_client_min_interp_ratio` and `sv_client_max_interp_ratio`, which pin the watcher's ratio.</summary>
    private static SetConVarMessage Ratio(int ratio) => new(
    [
        new KeyValuePair<string, string>("sv_client_min_interp_ratio", $"{ratio}"),
        new KeyValuePair<string, string>("sv_client_max_interp_ratio", $"{ratio}"),
    ]);
}
