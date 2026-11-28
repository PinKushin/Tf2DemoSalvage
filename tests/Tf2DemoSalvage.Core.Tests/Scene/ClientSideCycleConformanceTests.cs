using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The cycle's interpolation list membership follows `m_bClientSideAnimation` (B891 review 13): a client-side cycle is
/// latched and pruned by `NoteChanged` but never interpolated or pruned by `Interpolate`, and a change of the flag re-arms
/// it whatever its value did.
/// </summary>
/// <remarks>
/// Engine, *read*: `C_BaseAnimating::PostDataUpdate` latches first (`BaseClass::PostDataUpdate`,
/// `c_baseanimating.cpp:4686`), then adds to or removes from the client-side animation list (`:4689-4697`), each of which
/// returns early unless membership changes and otherwise calls `UpdateRelevantInterpolatedVars` (`:6326`, `:6362`);
/// `AddBaseAnimatingInterpolatedVars` registers the cycle with `EXCLUDE_AUTO_INTERPOLATE` when client-side (`:887-894`),
/// and `AddVar` removes and re-adds a variable whose exclusion differs, with `m_bNeedsToInterpolate = true`
/// (`c_baseentity.cpp:6376-6413`), past `m_nInterpolatedEntries` when excluded. `OnLatchInterpolatedVariables` skips only
/// `EXCLUDE_AUTO_LATCH` (`:2822-2826`), so `NoteChanged` latches and prunes an excluded cycle (`interpolatedvar.h:667`).
/// Delays: `TIME_TO_TICKS` rounds and one is added (`DelayTicksFor`): 0.1 s → 8 ticks, ratio 5.7 under `cl_updaterate` 20
/// (0.285 s) → 20, ratio 10 (0.5 s) → 35 less one for rounding, 34.
/// </remarks>
public sealed class ClientSideCycleConformanceTests
{
    private const double Interval = 0.015d;

    /// <summary>The delay 8 ticks, then 20 from <paramref name="at"/> (`cl_interp_ratio` 5.7).</summary>
    private static InterpolationSchedule RiseToTwentyAt(int at)
    {
        ServerConVars raised = new();
        raised.Apply(new SetConVarMessage(
        [
            new KeyValuePair<string, string>("sv_client_min_interp_ratio", "5.7"),
            new KeyValuePair<string, string>("sv_client_max_interp_ratio", "5.7"),
        ]));

        return InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [(at, raised)], Interval);
    }

    private static InterpolationSchedule ScheduleAt(ScenePropTrack track, double tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

    /// <summary>One update: the flag as given, stamped; only a changed time latches its history.</summary>
    private static void Update(
        ScenePropTrack track, int tick, float cycle, int animationTime, bool clientSide, int simulationTime = 0)
    {
        track.Add(tick, new ScenePose { Cycle = cycle }, appliedAt: simulationTime, animationAppliedAt: animationTime);
        track.ClientSideAnimated = clientSide;
        track.Stamp(tick);
    }

    /// <summary>
    /// **A client-side flip back arms the cycle, and a latch lists it** (Fable F1, review 14): delay 8, rising to 20 at
    /// 30; the cycle 0.20 at animation time 10 and 0.50 at 20, server-side; client-side at 31 and server-side again at 33.
    /// Frame 28 aimed at 20, the head, and settled the cycle before the rise. `AddVar` re-adds it armed at 33
    /// (`c_baseentity.cpp:6404`) but lists nothing; the update at 33 carries a new simulation time, whose latch ends
    /// with `AddToInterpolationList` (`:2834-2836`) whatever its origin did. So frame 33 interpolates at 33 − 20 = 13,
    /// between 10 and 20 (no third entry: linear): 0.20 + 0.3 × 0.30 = 0.29, still listed. The control, no flip, holds
    /// 0.50 and is settled.
    /// </summary>
    [Test]
    public void At_AClientSideFlipBackWithALatchAfterARise_ListsTheCycle()
    {
        ScenePropTrack flipped = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(30) };
        ScenePropTrack control = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(30) };

        foreach (ScenePropTrack track in (ScenePropTrack[])[flipped, control])
        {
            Update(track, 0, 0.20f, 10, clientSide: false);
            Update(track, 20, 0.50f, 20, clientSide: false);
            Update(track, 31, 0.50f, 20, clientSide: track == flipped);
            Update(track, 33, 0.50f, 20, clientSide: false, simulationTime: 33);
        }

        InterpolationSchedule schedule = ScheduleAt(flipped, 33);
        schedule.TicksAt(33).ShouldBe(20, "the fixture's delay");

        flipped.At(33, schedule, null)!.Value.Cycle.ShouldBe(0.29f, 1e-5f);
        flipped.Motion(33, blend: true, schedule, null).Changing.ShouldBeTrue("listed and short of the head");
        control.At(33, ScheduleAt(control, 33), null)!.Value.Cycle.ShouldBe(0.50f, "the control: held since frame 28");
    }

    /// <summary>
    /// **A flip back with no latch lists nothing** (Fable, review 14): the previous fixture with no latch at 33 (neither
    /// time changes) and the entity off the list since frame 28 (every variable settled). The armed cycle waits for a
    /// latch (`ProcessInterpolatedList` interpolates listed entities only, `c_baseentity.cpp:3129-3134`), so it shows the
    /// networked 0.50 and the entity stays off the list; a latch at 34 (animation time 21, the cycle unchanged) lists it,
    /// and frame 34 interpolates at 14: 0.20 + 0.4 × 0.30 = 0.32.
    /// </summary>
    [Test]
    public void At_AClientSideFlipBackWithNoLatchAfterARise_HoldsTheNetworkedCycle()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(30) };

        Update(track, 0, 0.20f, 10, clientSide: false);
        Update(track, 20, 0.50f, 20, clientSide: false);
        Update(track, 31, 0.50f, 20, clientSide: true);
        Update(track, 33, 0.50f, 20, clientSide: false);

        InterpolationSchedule schedule = ScheduleAt(track, 33);

        track.At(33, schedule, null)!.Value.Cycle.ShouldBe(0.50f, "armed, but off the list");
        track.Motion(33, blend: true, schedule, null).Changing.ShouldBeFalse("off the list");

        Update(track, 34, 0.50f, 21, clientSide: false);

        track.At(34, ScheduleAt(track, 34), null)!.Value.Cycle.ShouldBe(0.32f, 1e-5f);
    }

    /// <summary>
    /// **A client-side cycle is pruned by its latches only** (the cavecrew reviewer): delay 8 rising to 34 at 50; the cycle
    /// t/100 at every tick 0-30 (animation time t), server-side, then client-side from the update at 30 (which latches
    /// 0.30), no update 31-50, server-side again at 51 with a latch that leaves the cycle alone (animation time 31), which
    /// lists the armed cycle (review 14). Frame 29 pruned at 29 − 8 − 3.33 = 17.67, keeping 17, 16, 15 and newer; the
    /// latch at 30 at 18.67, keeping 18, 17, 16 and newer; frames 30-50 never interpolate it, so nothing else prunes.
    /// Frame 51 aims at 51 − 34 = 17, inside the list (16 … 31): 0.17, listed. Counting the client-side frames as listed
    /// made frame 38 (target 30) the furthest pruning frame, cut 26.67, keeping 26, 25, 24: 0.24. With no latch at 51 the
    /// entity stays off the list and the cycle shows the networked 0.30.
    /// </summary>
    [Test]
    public void At_AClientSideStretchBeforeARise_PrunesAtItsLatchesOnly()
    {
        ScenePropTrack latched = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack unlatched = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        foreach (ScenePropTrack track in (ScenePropTrack[])[latched, unlatched])
        {
            for (int tick = 0; tick <= 30; tick++)
            {
                Update(track, tick, tick / 100f, tick, clientSide: tick >= 30);
            }

            Update(track, 51, 0.30f, track == latched ? 31 : 30, clientSide: false);
        }

        InterpolationSchedule schedule = ScheduleAt(latched, 51);
        schedule.TicksAt(51).ShouldBe(34, "the fixture's delay");

        latched.At(51, schedule, null)!.Value.Cycle.ShouldBe(0.17f, 1e-5f);
        latched.Motion(51, blend: true, schedule, null).Changing.ShouldBeTrue();
        unlatched.At(51, ScheduleAt(unlatched, 51), null)!.Value.Cycle.ShouldBe(0.30f, "armed, off the list");
        unlatched.Motion(51, blend: true, ScheduleAt(unlatched, 51), null).Changing.ShouldBeFalse();
    }

    /// <summary>
    /// **A client-side cycle is never held** (Gemini, review 14): delay 8 rising to 20 at 20; client-side throughout; the
    /// cycle 0.05 at animation time 0 and 0.10 at 10. Frame 18 aimed at the head, 10, but never interpolated the cycle
    /// (`EXCLUDE_AUTO_INTERPOLATE`, `c_baseanimating.cpp:892-896`; `c_baseentity.cpp:875-890`), so nothing settled it and
    /// nothing holds it at 10. At 25 the target is 5, and only the latches pruned (the one at 10 cut at 2 − 3.33): `At`
    /// draws a client-side cycle at the older entry its target brackets (B276), 0, so 0.05. Held, it read 0.10.
    /// </summary>
    [Test]
    public void At_AClientSideCycleAfterARise_IsNotHeld()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(20) };

        Update(track, 0, 0.05f, 0, clientSide: true);
        Update(track, 10, 0.10f, 10, clientSide: true);

        InterpolationSchedule schedule = ScheduleAt(track, 25);
        schedule.TicksAt(25).ShouldBe(20, "the fixture's delay");

        track.At(25, schedule, null)!.Value.Cycle.ShouldBe(0.05f);
    }

    /// <summary>
    /// **A flip at a regressing arrival is recorded where `_facts` keeps it** (B548; Gemini, Sonnet, the cavecrew reviewer,
    /// review 14): server-side at 10, client-side at 40, server-side again in an update received 35, which `_facts.Set`
    /// clamps to 40 (and, reverting, removes the stamp at 40), then client-side at 45. Both flips of the pair are at 40,
    /// where `FactsAt` has them; recorded at 35, the list read 40, 35, 45 — not ascending, which the binary search in
    /// `ClientSideFlipAtOrBefore` needs — and named frames 35-39 as after a flip `FactsAt` never saw.
    /// </summary>
    [Test]
    public void Stamp_AFlipAtARegressingArrival_IsRecordedAtTheClampedTick()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(1) };

        Update(track, 10, 0.10f, 10, clientSide: false);
        Update(track, 40, 0.40f, 40, clientSide: true);
        Update(track, 35, 0.40f, 40, clientSide: false);
        Update(track, 45, 0.40f, 41, clientSide: true);

        track.FactsAt(44).ClientSideAnimated.ShouldBeFalse("the clamped flip back");
        track.ClientSideFlips.ShouldBe([40, 40, 45]);
    }

    /// <summary>
    /// **The timeline wakes when a client-side cycle's drawn entry moves** (Fable F2): `At` draws a client-side cycle at
    /// the older entry its target brackets, and late entries move that before the head's changetime is reached. Delay 20
    /// throughout (rising at 1); client-side from the first update; the cycle 0.10 at animation time 10 (update 10), then
    /// late latches received 35 stamped 17 (0.17) and received 36 stamped 19 (0.19); the simulation time held. `At` alone
    /// draws 0.10 at 36 (target 16) and 0.17 at 37. A timeline that samples `At` only while `Motion` says changing or at its
    /// wake must draw what `At` alone draws at every tick 10-45; `Motion` at 36 wakes at 37, where the next entry is reached,
    /// not at 39, the head's. **Only the wake assertion can redden today**: with the wake removed it reads 39, but the
    /// timeline loop still passes, because the pose-parameter history latches at 35 and 36 with unchanged values and its
    /// pair's newer is not the head, so `Motion` reports the entity changing and the loop samples every tick — where the
    /// engine would hold the pose parameters unarmed (`NoteChanged` returning false). That gap is B864's.
    /// </summary>
    [Test]
    public void Motion_AClientSideCycleWithLateEntries_WakesWhereAtsDrawnEntryMoves()
    {
        ScenePropTrack timeline = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(1) };
        ScenePropTrack alone = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = RiseToTwentyAt(1) };

        foreach (ScenePropTrack track in (ScenePropTrack[])[timeline, alone])
        {
            Update(track, 10, 0.10f, 10, clientSide: true);
            Update(track, 35, 0.17f, 17, clientSide: true);
            Update(track, 36, 0.19f, 19, clientSide: true);
        }

        ScheduleAt(timeline, 37).TicksAt(37).ShouldBe(20, "the fixture's delay");

        float? kept = null;
        double wake = double.MinValue;
        bool changing = true;

        for (int tick = 10; tick <= 45; tick++)
        {
            InterpolationSchedule schedule = ScheduleAt(timeline, tick);

            if (kept is null || changing || tick >= wake)
            {
                kept = timeline.At(tick, schedule, null)!.Value.Cycle;
                (changing, wake) = timeline.Motion(tick, blend: true, schedule, null);
            }

            kept.ShouldBe(alone.At(tick, ScheduleAt(alone, tick), null)!.Value.Cycle, $"tick {tick}");
        }

        alone.Motion(36, blend: true, ScheduleAt(alone, 36), null).NextWake.ShouldBe(37d);
    }
}
