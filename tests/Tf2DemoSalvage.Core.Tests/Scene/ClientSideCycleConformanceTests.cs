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
        ScenePropTrack track,
        int tick,
        float cycle,
        int animationTime,
        bool clientSide,
        int simulationTime = 0,
        float x = 0,
        int sequence = 0)
    {
        // The flag before `Add`, as `DemoTimeline` sets it: `Add` reads the flip (B876 item 12's one owner).
        track.ClientSideAnimated = clientSide;
        track.Add(
            tick,
            new ScenePose { X = x, Cycle = cycle, Sequence = sequence },
            appliedAt: simulationTime,
            animationAppliedAt: animationTime);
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
    /// **A flip back whose latch does not list holds the networked cycle** (Fable, review 14): the entity off the list
    /// since frame 28 (every variable settled); client-side at 31, server-side again at 33 with the animation time
    /// unchanged. The update at 33 latches all the same under B876's `LatchedEachFrameBefore`: with a model, the
    /// client-side frames 31-32 ran `FrameAdvance`, which restamps `m_flAnimTime = curtime`
    /// (`c_baseanimating.cpp:5525`), so the networked 20 differs. (This track holds no model, where `FrameAdvance`
    /// returns before the restamp, `:5466-5468`; the rule asks no model, recorded under B876.) Here
    /// `ShouldInterpolate()` refuses that latch, so `OnLatchInterpolatedVariables` adds nothing to the list
    /// (`c_baseentity.cpp:2832-2836`). (Corrected at the B891 merge forward: the first fixture had no latch at 33,
    /// which the rule rules out.) The flip arms the cycle; the armed cycle waits for a listing
    /// (`ProcessInterpolatedList` interpolates listed entities only, `c_baseentity.cpp:3129-3134`), so at 33 it shows
    /// the networked 0.50 and the
    /// entity stays off the list; a latch at 34 that lists (animation time 21, the cycle unchanged) puts it back, and
    /// frame 34 interpolates at 14: 0.20 + 0.4 × 0.30 = 0.32. **The client-side update states sequence -1** (round 6):
    /// with a sequence, the latches at the end of frames 31 and 32 list the entity (`c_baseanimating.cpp:5137-5143`), so
    /// frame 33 interpolates the flip's arm, 0.29, as the listed case above.
    /// </summary>
    [Test]
    public void At_AClientSideFlipBackWithAnUnlistedLatchAfterARise_HoldsTheNetworkedCycle()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = RiseToTwentyAt(30),
            ShouldInterpolateAt = (arrival, _) => arrival != 33,
        };

        Update(track, 0, 0.20f, 10, clientSide: false);
        Update(track, 20, 0.50f, 20, clientSide: false);
        Update(track, 31, 0.50f, 20, clientSide: true, sequence: -1);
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
    /// made frame 38 (target 30) the furthest pruning frame, cut 26.67, keeping 26, 25, 24: 0.24. The control, the
    /// same updates server-side throughout, interpolates frames 31-38, settles at 38 on the head at 30, and holds
    /// 0.30: the latch at 51 changed nothing.
    /// **A track whose update at 51 restates animation time 30 latches all the same** (corrected at the B891 merge
    /// forward; the first version held it off the list at the networked 0.30) under B876's `LatchedEachFrameBefore`:
    /// with a model, every client-side frame 31-50 ran `FrameAdvance`, which sets `m_flAnimTime = curtime`
    /// (`c_baseanimating.cpp:5525`), so the networked 30 differs from the client's. (No model here, where
    /// `FrameAdvance` returns before the restamp, `:5466-5468`; the rule asks no model, recorded under B876.) The
    /// same 0.17, listed. Both client-side tracks read 0.24 if a client-side frame counts as listed.
    /// </summary>
    [Test]
    public void At_AClientSideStretchBeforeARise_PrunesAtItsLatchesOnly()
    {
        ScenePropTrack advanced = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack restated = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack control = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        foreach (ScenePropTrack track in (ScenePropTrack[])[advanced, restated, control])
        {
            for (int tick = 0; tick <= 30; tick++)
            {
                Update(track, tick, tick / 100f, tick, clientSide: tick >= 30 && track != control);
            }

            Update(track, 51, 0.30f, track == restated ? 30 : 31, clientSide: false);
        }

        InterpolationSchedule schedule = ScheduleAt(advanced, 51);
        schedule.TicksAt(51).ShouldBe(34, "the fixture's delay");

        advanced.At(51, schedule, null)!.Value.Cycle.ShouldBe(0.17f, 1e-5f);
        advanced.Motion(51, blend: true, schedule, null).Changing.ShouldBeTrue();
        restated.At(51, schedule, null)!.Value.Cycle.ShouldBe(0.17f, 1e-5f, "the restated time latched");
        restated.Motion(51, blend: true, schedule, null).Changing.ShouldBeTrue();
        control.At(51, schedule, null)!.Value.Cycle.ShouldBe(0.30f, 1e-5f, "the control: settled at 38 and held");
    }

    /// <summary>
    /// **A client-side frame keeps nothing on the list through the cycle** (the merge forward's review round 2,
    /// item 1): `Interp_Interpolate` loops to `m_nInterpolatedEntries` and ANDs `bNoMoreChanges` over those entries
    /// only (`c_baseentity.cpp:861-893`); an `EXCLUDE_AUTO_INTERPOLATE` cycle sits past that bound (`:6405-6413`), so
    /// it is never interpolated and never holds the entity listed. Every walk that asks whether the cycle settled on a
    /// frame (`LastEntityListedFrameBefore`, a trim's carry, `SettlesFrom`) asks that. Updates 0-30, client-side from
    /// 30, nothing after: frame 52 aims at 18, inside the cycle's entries (16 to 30), in the rise's reach.
    /// Client-side, it settles; the control, the same updates server-side throughout, brackets 18-19 with later
    /// entries and does not.
    /// The origin, moving with the cycle and simulated at each tick, is not the cycle: it brackets 18-19 on both and
    /// does not settle, client-side or not.
    /// </summary>
    [Test]
    public void Settles_AClientSideFrameInARisesReach_IsTrue()
    {
        ScenePropTrack advanced = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack control = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        ScenePropTrack flippedBack = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        foreach (ScenePropTrack track in (ScenePropTrack[])[advanced, control, flippedBack])
        {
            for (int tick = 0; tick <= 30; tick++)
            {
                Update(track, tick, tick / 100f, tick, clientSide: tick >= 30 && track != control, tick, x: tick);
            }
        }

        // Server-side again at 61, after the frame asked: the flag at 52 decides, not the track's current one.
        Update(flippedBack, 61, 0.30f, 61, clientSide: false, 61, x: 30);
        InterpolationSchedule schedule = ScheduleAt(advanced, 52);

        advanced.Settles(advanced.Animation, 52, schedule, ScenePropTrack.CycleVariable).ShouldBeTrue();
        flippedBack.Settles(flippedBack.Animation, 52, schedule, ScenePropTrack.CycleVariable)
            .ShouldBeTrue("flipped back");
        control.Settles(control.Animation, 52, schedule, ScenePropTrack.CycleVariable).ShouldBeFalse("control");
        control.Settles(control.Simulation, 52, schedule, ScenePropTrack.OriginVariable)
            .ShouldBeFalse("origin control");
        advanced.Settles(advanced.Simulation, 52, schedule, ScenePropTrack.OriginVariable).ShouldBeFalse("the origin");
    }

    /// <summary>
    /// **A clock back-step re-arms against the entity's last listed frame** (the merge forward's review rounds 3 and
    /// 5): `ReArmFrameAfter` compares the back-step's curtime with `LastEntityListedFrameBefore`'s. The origin moves
    /// 0-10 server-side and stops at 10; updates at 20, 40 and 60 are client-side. The clock steps back at 60 (lag 0,
    /// then 60 - server).
    ///
    /// **With a sequence the entity is listed every frame** (round 5, the HIGH): `UpdateClientSideAnimations` runs
    /// after `InterpolateServerEntities` each frame (`cdll_client_int.cpp:2156`, `:2189`) and, for an entity with
    /// `GetSequence() != -1`, latches the animation variables (`c_baseanimating.cpp:5137-5143`), whose
    /// `OnLatchInterpolatedVariables` adds the entity to the list whatever `NoteChanged` answered
    /// (`c_baseentity.cpp:2832-2834`). So every frame from 21 runs `Interp_Interpolate` and stores its curtime
    /// (`:873`); frame 59's is 59, and a back-step to 41 or 40 re-arms the origin (`:864`): frame 60 aims at
    /// 60 - 34 - 19 = 7, or 6, and draws it.
    ///
    /// **With sequence -1 nothing latches per frame** (`:5140`): the last listed frame is the update's own latch at 40.
    /// Curtime 41 is not below it and the origin holds 10; 40 equals it, and `currentTime &lt; m_lastInterpolationTime`
    /// does not re-arm on equal either; 39 is below it and draws 60 - 34 - 21 = 5. The client-side cycle itself never
    /// keeps the entity listed (`Settles`, round 3: had it, the entity would be listed to 48 and 41 would draw 7). At
    /// 35 the target is 1, below every kept entry, and the oldest kept, 4, is drawn. That 4 is arithmetic from the
    /// engine: the origin's last interpolation is at frame 18, whose target, 10, reaches the head, so it settles and no
    /// later frame prunes it (`c_baseentity.cpp:879-887`); it pruned below 18 - 8 - 3.33 = 6.67, keeping three older
    /// entries, 6, 5 and 4 (`interpolatedvar.h:41`, `:782-795`, `:1057`), and a target below them all draws the oldest
    /// (`:877-882`).
    ///
    /// **The class and the cycle rate decide the latch too** (round 6, the HIGH): `UpdateClientSideAnimations` skips
    /// an entry whose list flags lack `FCLIENTANIM_SEQUENCE_CYCLE` (`c_baseanimating.cpp:6376-6377`).
    /// `C_BaseAnimating` always returns it (`:5129-5132`), but `C_DynamicProp`, and `C_BasePropDoor` after it, returns 0
    /// when `GetSequenceCycleRate` is 0 (`c_props.cpp:104-117`, `:121`). So a `CDynamicProp` whose sequence has rate 0
    /// latches nothing per frame and draws as sequence -1 does, 10 and 10; with rate 1, 7 and 6. A class without the
    /// override latches whatever the rate.
    /// </summary>
    /// <param name="className">The networked class.</param>
    /// <param name="rate">The model's cycle rate for every sequence.</param>
    /// <param name="sequence">The client-side updates' sequence.</param>
    /// <param name="server">The server tick the clock notes at demo tick 60.</param>
    /// <param name="expected">The origin's X drawn at 60.</param>
    [TestCase("CDynamicProp", 1f, 0, 41, 7f)]
    [TestCase("CDynamicProp", 1f, 0, 40, 6f)]
    [TestCase("CDynamicProp", 0f, 0, 41, 10f)]
    [TestCase("CDynamicProp", 0f, 0, 40, 10f)]
    [TestCase("CBasePropDoor", 0f, 0, 41, 10f)]
    [TestCase("CBaseAnimating", 0f, 0, 41, 7f)]
    [TestCase("CDynamicProp", 1f, -1, 41, 10f)]
    [TestCase("CDynamicProp", 1f, -1, 40, 10f)]
    [TestCase("CDynamicProp", 1f, -1, 39, 5f)]
    [TestCase("CDynamicProp", 1f, -1, 35, 4f)]
    public void At_AClockBackStepAfterClientSideUpdates_DrawsByTheLastListedFrame(
        string className, float rate, int sequence, int server, float expected)
    {
        ScenePropTrack track = BackStepTrack(className, rate, server, refusedFrom: null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10, sequence);
        Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 10, x: 10, sequence);
        Update(track, 60, 0.60f, 60, clientSide: true, simulationTime: 10, x: 10, sequence);

        track.At(60, ScheduleAt(track, 60), null)!.Value.X.ShouldBe(expected);
    }

    /// <summary>
    /// **The cycle rate is the model's at the frame, not the last model's** (D294): `ComputeClientSideAnimationFlags` reads
    /// `GetSequenceCycleRate` from the model the prop has when the flags are computed (`c_props.cpp:104-117`), and a model
    /// changed later has not been read yet. The rate-1 back-step at 41, its model changed at 100 to one whose rate is 0:
    /// frame 60 still latches per frame under rate 1 and draws 7, where the rate-0 model's answer is 10 (the cases above).
    /// </summary>
    [Test]
    public void At_AModelOfRateZeroArrivingAfterTheFrame_DrawsByTheRateOfTheModelThen()
    {
        ScenePropTrack track = BackStepTrack("CDynamicProp", 1f, 41, refusedFrom: null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10, sequence: 0);
        Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 10, x: 10, sequence: 0);
        Update(track, 60, 0.60f, 60, clientSide: true, simulationTime: 10, x: 10, sequence: 0);
        track.OnNewModel(new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => 0f }, 100);

        track.At(60, ScheduleAt(track, 60), null)!.Value.X.ShouldBe(7f);
    }

    /// <summary>
    /// **The per-frame latch asks `ShouldInterpolate()` too** (round 6, item 2): `UpdateClientSideAnimation`'s
    /// `OnLatchInterpolatedVariables` adds the entity only when it answers true (`c_baseentity.cpp:2832-2835`), false
    /// for an entity not `IsVisible()` with no visible move child (`:3029-3053`). The back-step fixture with sequence 0
    /// and rate 1, refused from the update at 40 on, which is how a recording can refuse: visibility is the entity's
    /// own state, changed by an update. The latch at the end of frame 39 still lists it for frame 40, which stores
    /// curtime 40 (`:873`); the arrival's latch and every later frame's are refused. So the last listed frame is 40, and
    /// a back-step to curtime 40 is not below it and holds 10. The control is the same track asked of nothing, listed
    /// through 59: 40 is below 59 and re-arms, 6. Asking the frame before the latch's (`frame - 2`) lists 41 and
    /// draws 6 too.
    /// </summary>
    /// <param name="refused">Whether frames from 40 on are refused.</param>
    /// <param name="expected">The origin's X drawn at 60.</param>
    [TestCase(true, 10f)]
    [TestCase(false, 6f)]
    public void At_AClientSideEntityShouldInterpolateRefuses_IsNotListedPerFrame(bool refused, float expected)
    {
        ScenePropTrack track = BackStepTrack("CDynamicProp", 1f, 40, refusedFrom: refused ? 40 : null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10, sequence: 0);
        Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 10, x: 10, sequence: 0);
        Update(track, 60, 0.60f, 60, clientSide: true, simulationTime: 10, x: 10, sequence: 0);

        track.At(60, ScheduleAt(track, 60), null)!.Value.X.ShouldBe(expected);
    }

    /// <summary>
    /// **The per-frame latch sees the state the frame's updates left** (round 7, the divergence left open): the latch
    /// at the end of frame 40 runs in `UpdateClientSideAnimations`, after every `PostDataUpdate` of the frame
    /// (`cdll_client_int.cpp:2156`, `:2189`), so its `ShouldInterpolate()` reads the render mode the update at 40 set
    /// and the closing `UpdateVisibility` applied (`c_baseentity.cpp:2647-2656`). The arrival's own latch at 40 asks
    /// before that, under the render mode before it, and lists frame 40. The back-step fixture at 41 (curtime 10),
    /// asked through the timeline's own `ShouldInterpolate`: turned `kRenderNone` at 40, frame 41 is not listed and the
    /// origin holds 10; the control stays visible, frame 41 is listed, re-arms and draws the oldest kept entry, 4.
    /// Asking the state before the update lists 41 in both and draws 4. **Leaving the PVS at 40 refuses too**:
    /// `SHOULDTRANSMIT_END` comes after every `PostDataUpdate` and before the latch, and a dormant entity is out of the
    /// leaf system (`c_baseentity.cpp:1422`, `:2116-2122`).
    /// </summary>
    /// <param name="renderMode">The render mode the update at 40 sets.</param>
    /// <param name="outOfPvs">Whether the entity leaves the PVS at 40.</param>
    /// <param name="expected">The origin's X drawn at 41.</param>
    [TestCase(RenderModes.None, false, 10f)]
    [TestCase(RenderModes.Normal, false, 4f)]
    [TestCase(RenderModes.Normal, true, 10f)]
    public void At_AClientSideEntityTurnedInvisibleByAnUpdate_IsNotListedByThatFramesLatch(
        int renderMode, bool outOfPvs, float expected)
    {
        ScenePropTrack track = BackStepTrack("CDynamicProp", 1f, 41, 10, asked: null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10);
        track.Add(
            40,
            new ScenePose { X = 10f, Cycle = 0.40f, RenderMode = renderMode, OutOfPvs = outOfPvs },
            appliedAt: 10,
            animationAppliedAt: 40);
        track.Stamp(40);
        _ = DemoTimeline.ForTracks([track]);

        track.At(41, ScheduleAt(track, 41), null)!.Value.X.ShouldBe(expected);
    }

    /// <summary>
    /// **A player track's per-frame latch asks `C_BasePlayer::ShouldInterpolate()`** (B891 merge forward, lead review
    /// item 4): the local player always (`c_baseplayer.cpp:1426-1430`), anyone else the base answer
    /// (`c_baseentity.cpp:3029-3053`), which a dormant player fails — out of the leaf system (`:1422`) and with no move
    /// child here. `C_TFPlayer` does not override it. A player track holds no model path (his model is the class's,
    /// `DemoTimeline.RecordProp`), yet `C_TFPlayer::ValidateModelIndex` gives him one once he has a class, so the
    /// model clause passes. The back-step fixture of the test above, as entity 3 leaving the PVS or turning
    /// `EF_NODRAW` at 40. A player not the recorder: frame 41 is not listed and the origin holds 10; the control
    /// stays in the PVS, is listed, re-arms and draws 4; the recorder (entity 3) leaving the PVS is listed all the
    /// same and draws 4. **Class controls** (B891 round 21): a model-less `CTFRagdoll` in the list holds no model
    /// (`:3034`), so it holds 10 in the PVS and as the recorder's slot alike, the local clause being a player's; a
    /// model-less `CSpotlightEnd` is always listed (`c_spotlight_end.cpp:87-90`) and draws 4 even out of the PVS.
    /// </summary>
    /// <param name="className">The track's network class.</param>
    /// <param name="outOfPvs">Whether it leaves the PVS at 40.</param>
    /// <param name="hidden">Whether the update at 40 states `EF_NODRAW`.</param>
    /// <param name="recorder">The point-of-view recorder's entity.</param>
    /// <param name="expected">The origin's X drawn at 41.</param>
    [TestCase("CTFPlayer", true, false, 1, 10f)]
    [TestCase("CTFPlayer", false, false, 1, 4f)]
    [TestCase("CTFPlayer", true, false, 3, 4f)]
    [TestCase("CTFPlayer", false, true, 1, 10f)]
    [TestCase("CTFPlayer", false, true, 3, 4f)]
    [TestCase("CTFRagdoll", false, false, 1, 10f)]
    [TestCase("CTFRagdoll", false, false, 3, 10f)]
    [TestCase("CSpotlightEnd", true, false, 1, 4f)]
    public void At_AModelLessTrackAfterAnUpdate_IsListedPerFrameAsItsClassAnswers(
        string className, bool outOfPvs, bool hidden, int recorder, float expected)
    {
        ScenePropTrack track = ModelLessTrack(className, outOfPvs, hidden);
        _ = DemoTimeline.ForPlayerTracks([track], [], recorder);

        track.At(41, ScheduleAt(track, 41), null)!.Value.X.ShouldBe(expected);
    }

    /// <summary>
    /// **The arrival's own latch asks the same overrides** (B891 round 21, Sonnet, Fable, GLM): the update at 40
    /// states `EF_NODRAW`, which the arrival's `ShouldInterpolate` sees (`DemoTimeline.AtTheLatch`), so a player not
    /// the recorder is refused at 40 and the recorder is not (`c_baseplayer.cpp:1426-1430`). A hidden `CSpotlightEnd`
    /// is listed whoever records (`c_spotlight_end.cpp:81-90`, round 23, Fable).
    /// </summary>
    /// <param name="className">The track's network class.</param>
    /// <param name="recorder">The point-of-view recorder's entity.</param>
    /// <param name="expected">The arrival's answer at 40.</param>
    [TestCase("CTFPlayer", 1, false)]
    [TestCase("CTFPlayer", 3, true)]
    [TestCase("CSpotlightEnd", 1, true)]
    public void ShouldInterpolateAt_AHiddenArrival_IsTrueOnlyWhereAnOverrideAnswers(
        string className, int recorder, bool expected)
    {
        ScenePropTrack track = ModelLessTrack(className, outOfPvs: false, hidden: true);
        _ = DemoTimeline.ForPlayerTracks([track], [], recorder);

        track.ShouldInterpolateAt.ShouldNotBeNull()(40, null).ShouldBe(expected);
    }

    /// <summary>The back-step fixture as entity 3 with no model path, its update at 40 as asked.</summary>
    private static ScenePropTrack ModelLessTrack(string className, bool outOfPvs, bool hidden)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(41, 10);
        ScenePropTrack track = new(entityIndex: 3, string.Empty)
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
            Clock = clock,
            ClassName = className,
        };
        track.OnNewModel(
            new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => 1f }, 0);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10);
        track.Add(
            40,
            new ScenePose
            {
                X = 10f, Cycle = 0.40f, RenderMode = RenderModes.Normal, OutOfPvs = outOfPvs, Hidden = hidden,
            },
            appliedAt: 10,
            animationAppliedAt: 40);
        track.Stamp(40);

        return track;
    }

    /// <summary>The back-step fixture's track: a model of one cycle rate, refused from a tick on, the clock stepping at 60.</summary>
    private static ScenePropTrack BackStepTrack(string className, float rate, int server, int? refusedFrom) =>
        BackStepTrack(className, rate, 60, server, refusedFrom is { } from ? (tick, _) => tick < from : null);

    /// <summary>The back-step fixture's track, the clock noting a server tick at a demo tick, asked by a predicate.</summary>
    private static ScenePropTrack BackStepTrack(
        string className, float rate, int stepAt, int server, System.Func<int, ScenePropTrack.ListingLatch?, bool>? asked)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(stepAt, server);
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
            Clock = clock,
            ClassName = className,
            ShouldInterpolateAt = asked,
        };
        track.OnNewModel(new ModelFacts([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => rate }, 0);

        return track;
    }

    /// <summary>
    /// **The per-frame latch asks `ShouldInterpolate()` of the frame it ends** (round 7, survivor 1): the latch at the end
    /// of frame f − 1 lists the entity for f under the state f − 1 left (`c_baseanimating.cpp:5137-5143`,
    /// `c_baseentity.cpp:2832-2835`). The origin rests at 10 from 18, its history pruned to 4 and up; client-side with
    /// sequence 0 from 20; the update at 40 turns it invisible (sequence 1 here, the state that changes) and every latch
    /// from then on is refused. The clock steps back at 41 to curtime 10. Frame 41 is not listed, so nothing interpolates
    /// it and the origin holds 10. The control is never refused: frame 41 is listed, its curtime 10 is below frame 40's,
    /// every variable re-arms (`:864`) and the target 10 − 8 = 2, below every kept entry, draws the oldest, 4
    /// (`interpolatedvar.h:877-882`). Asking the state of frame 39 instead lists 41 and draws 4 too.
    /// </summary>
    /// <param name="refused">Whether latches from 40 on are refused.</param>
    /// <param name="expected">The origin's X drawn at 41.</param>
    [TestCase(true, 10f)]
    [TestCase(false, 4f)]
    public void At_AClockBackStepOnTheFrameAfterARefusal_HoldsTheOrigin(bool refused, float expected)
    {
        ScenePropTrack track = BackStepTrack("CDynamicProp", 1f, 41, 10, refused ? (tick, _) => tick < 40 : null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10);
        Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 10, x: 10, sequence: 1);

        track.At(41, ScheduleAt(track, 41), null)!.Value.X.ShouldBe(expected);
    }

    /// <summary>
    /// **A flip-on without an arrival is listed by its own latch** (round 7, survivor 3; round 6, item 5): the origin
    /// rests at 10 from 18. The clock steps back at 30 to curtime 10. The update at 31 turns client-side animation on
    /// with no new animation or simulation time, so `PostDataUpdate` latches nothing; the per-frame latch at the end of
    /// frame 31 lists the entity for 32 (`c_baseanimating.cpp:5137-5143`). Frame 32's curtime, 12, is below frame 18's,
    /// so every variable re-arms (`c_baseentity.cpp:864`) and the target 12 − 8 = 4 draws the oldest kept entry, 4.
    /// Frame 31, not listed, holds 10.
    /// </summary>
    [Test]
    public void At_AClockBackStepBeforeAFlipOnWithoutAnArrival_ReArmsAtTheLatchedFrame()
    {
        ScenePropTrack track = BackStepTrack("CDynamicProp", 1f, 30, 10, null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 31, 0.10f, 10, clientSide: true, simulationTime: 10, x: 10);

        (track.At(31, ScheduleAt(track, 31), null)!.Value.X, track.At(32, ScheduleAt(track, 32), null)!.Value.X)
            .ShouldBe((10f, 4f));
    }

    /// <summary>
    /// **A move child's visibility lists an invisible parent per frame** (round 7, the move-child ceiling):
    /// `ShouldInterpolate()` returns true for an entity not `IsVisible()` when a move child's `ShouldInterpolate()`
    /// does (`c_baseentity.cpp:3029-3053`), and the per-frame latch asks it (`:2832-2835`). The parent, `kRenderNone`,
    /// is client-side with sequence 0 from 20 and has no update after 40. Its child turns visible at 45 and invisible
    /// at 50; the latch ending a frame runs after that frame's updates (`cdll_client_int.cpp:2156`, `:2189`), so the
    /// latches ending frames 45 to 49 pass, and they list frames 46 to 50. Asked at 60 the last listed frame is 50;
    /// the parent's own state alone says nothing changed after 40. `OnTheListAt` asks the backward walk alone; the
    /// last listed frame takes the later of it and the variables' forward walk. The control's child never turns
    /// visible: nothing lists the parent.
    /// </summary>
    /// <param name="childShows">Whether the child is visible from 45 to 50.</param>
    /// <param name="expected">The parent's last listed frame before 60.</param>
    [TestCase(true, 50)]
    [TestCase(false, null)]
    public void LastEntityListedFrameBefore_AnInvisibleParentWhoseChildShowsAWhile_IsListedThroughIt(
        bool childShows, int? expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        Stated(parent, 40, true, 0.40f, 40, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 45, false, 0f, 0, childShows ? RenderModes.Normal : RenderModes.None, y: 1f);
        Stated(child, 50, false, 0f, 0, RenderModes.None, y: 2f);

        DemoTimeline.ForTracks([parent, child]);
        InterpolationSchedule schedule = ScheduleAt(parent, 60);

        (parent.LastEntityListedFrameBefore(60, schedule), parent.OnTheListAt(55, schedule))
            .ShouldBe((expected, expected is not null));
    }

    /// <summary>
    /// **A player hanging from an invisible parent answers as a player** (B891 round 21, Fable): the move-child clause
    /// calls the CHILD's `ShouldInterpolate` (`c_baseentity.cpp:3045`), which for a player is `C_BasePlayer`'s
    /// (`c_baseplayer.cpp:1426-1437`). The parent, `kRenderNone`, is client-side from 20 with no update after 40; its
    /// child is a model-less `CTFPlayer` track. Visible, the child holds his class's model and lists the parent; under
    /// `EF_NODRAW` he does not, unless he is the local player, whose override answers first. A hidden
    /// `CSpotlightEnd` child lists the parent too, its override being always true (round 23, Fable).
    /// </summary>
    /// <param name="childClass">The child's network class.</param>
    /// <param name="childHidden">Whether the child is `EF_NODRAW`.</param>
    /// <param name="recorder">The point-of-view recorder's entity.</param>
    /// <param name="expected">Whether the parent is on the list at 55.</param>
    [TestCase("CTFPlayer", false, 1, true)]
    [TestCase("CTFPlayer", true, 1, false)]
    [TestCase("CTFPlayer", true, 4, true)]
    [TestCase("CSpotlightEnd", true, 1, true)]
    public void OnTheListAt_AnInvisibleParentWithAModelLessChild_AsksTheChildsOverride(
        string childClass, bool childHidden, int recorder, bool expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, string.Empty) { AttachedTo = 3, ClassName = childClass };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        Stated(parent, 40, true, 0.40f, 40, RenderModes.None);
        child.Add(
            0,
            new ScenePose { RenderMode = RenderModes.Normal, Hidden = childHidden },
            appliedAt: 0,
            animationAppliedAt: 0);
        child.Stamp(0);

        _ = DemoTimeline.ForPlayerTracks([parent, child], [], recorder);

        parent.OnTheListAt(55, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **A model-less parent is refused before its children are asked** (B891 round 22, Gemini): the base returns at
    /// <c>index == 0 || !GetModel()</c> (`c_baseentity.cpp:3034`) before the move-child walk (`:3042-3049`). A
    /// model-less `CTFRagdoll` in the player list with a visible prop hanging from it is not listed; the control
    /// parent holds a model and is listed through the child.
    /// </summary>
    /// <param name="parentModel">The parent's model path; empty for none.</param>
    /// <param name="expected">Whether the parent is on the list at 55.</param>
    [TestCase("", false)]
    [TestCase("models/props_gameplay/door.mdl", true)]
    public void OnTheListAt_AModelLessParentWithAVisibleChild_IsNotListed(string parentModel, bool expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, parentModel) { ClassName = "CTFRagdoll" };
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        Stated(parent, 40, true, 0.40f, 40, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.Normal);

        _ = DemoTimeline.ForPlayerTracks([parent, child], [], 1);

        parent.OnTheListAt(55, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **The forward walk stops at a move child's change too** (round 7, the move-child ceiling): the parent,
    /// `kRenderNone`, moves 0 to 10 server-side while its child is visible, so it is listed and settles at 18 with its
    /// history pruned to 4 and up; it turns client-side at 20, when the child turns invisible. The clock steps back at
    /// 42 to curtime 12. Nothing lists the parent until the child turns visible at 45: the latch ending frame 45 runs
    /// after that update (`cdll_client_int.cpp:2156`, `:2189`) and lists frame 46. Frame 46's curtime, 16, is below the
    /// last listed frame's, so every variable re-arms (`c_baseentity.cpp:864`) and the target 16 − 8 = 8 draws 8. The
    /// control's child stays invisible: nothing re-arms and the origin holds 10.
    /// </summary>
    /// <param name="childShows">Whether the child is visible again from 45.</param>
    /// <param name="expected">The parent's X drawn at 46.</param>
    [TestCase(true, 8f)]
    [TestCase(false, 10f)]
    public void At_ABackStepBeforeAMoveChildShows_ReArmsTheInvisibleParent(bool childShows, float expected)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(42, 12);
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
            Clock = clock,
        };
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        for (int tick = 0; tick <= 10; tick++)
        {
            Stated(parent, tick, false, tick / 100f, tick, RenderModes.None, x: tick, simulationTime: tick);
        }

        Stated(parent, 20, true, 0.20f, 20, RenderModes.None, x: 10, simulationTime: 10);
        Stated(child, 0, false, 0f, 0, RenderModes.Normal);
        Stated(child, 20, false, 0f, 0, RenderModes.None, y: 1f);
        Stated(child, 45, false, 0f, 0, childShows ? RenderModes.Normal : RenderModes.None, y: 2f);

        DemoTimeline.ForTracks([parent, child]);

        parent.At(46, ScheduleAt(parent, 46), null)!.Value.X.ShouldBe(expected);
    }

    /// <summary>
    /// **A dormant move child lists nothing** (round 8): `SHOULDTRANSMIT_END` unlinks it from its parent
    /// (`c_baseentity.cpp:2116-2122`, `:2460-2466`), and it relinks only in its own `PostDataUpdate` (`:2604`). The
    /// parent, `kRenderNone`, client-side with sequence 0 from 20; its child turns visible at 45 and leaves the PVS at
    /// 47 (a leave carries no data: the pose it left stays). The latches ending frames 45 and 46 list 46 and 47; the
    /// one ending 47 sees the child dormant, so the last listed frame before 60 is 47. The control's child stays: 59.
    /// On SourceTV the frame's fixup relinks the dormant child (round 10, <see cref="TrackSlots.SourceTv"/>), but out
    /// of the leaf system (`:1422`) it is not visible: 47 too.
    /// </summary>
    /// <param name="childLeaves">Whether the child leaves the PVS at 47.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="expected">The parent's last listed frame before 60.</param>
    [TestCase(true, false, 47)]
    [TestCase(false, false, 59)]
    [TestCase(true, true, 47)]
    public void LastEntityListedFrameBefore_AVisibleMoveChildLeavingThePvs_StopsListingTheParent(
        bool childLeaves, bool sourceTv, int expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 45, false, 0f, 0, RenderModes.Normal, y: 1f);

        if (childLeaves)
        {
            child.Add(47, new ScenePose { Y = 1f, RenderMode = RenderModes.Normal, OutOfPvs = true });
            child.Stamp(47);
        }

        DemoTimeline.ForTracks([parent, child], sourceTv: sourceTv);

        parent.LastEntityListedFrameBefore(60, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **A dormant parent lists through a child the next packet relinks** (round 9; round 11, Fable):
    /// `SHOULDTRANSMIT_END` unlinked every child below it (`c_baseentity.cpp:2116-2122`, `:2473-2486`), and the next
    /// packet relinks every child still in the PVS — an updated one in its `PostDataUpdate` (`:2604`), every other one
    /// as it is read, `CL_ReadPreserveEnt` (engine.dll `0x1800a4b90`) → `OnDataUnchangedInPVS` (`:2662-2668`) — with
    /// no dormancy test on the parent, so `ShouldInterpolate()` walks it (`:3040-3050`). The parent, `kRenderNone`,
    /// client-side from 20, leaves the PVS at 44; its child turns visible at 30 and is not updated again. With a packet
    /// at 45 the child relinks: the latches ending 45 to 58 list 46 to 59. With none after 44 it stays unlinked: the
    /// last listed frame is 44, from the latch ending 43. **On SourceTV** each frame's `FixupMovmentParents` relinks it
    /// before the latch (round 10, `hltvcamera.cpp:494-517`, <see cref="TrackSlots.SourceTv"/>): 59 either way.
    /// </summary>
    /// <param name="readsAfter">Whether a packet is read after the leave.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="expected">The parent's last listed frame before 60.</param>
    [TestCase(true, false, 59)]
    [TestCase(false, false, 44)]
    [TestCase(false, true, 59)]
    public void LastEntityListedFrameBefore_ADormantParentsChildAPacketAfterTheLeave_ListsTheParent(
        bool readsAfter, bool sourceTv, int expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        parent.Add(44, new ScenePose { Cycle = 0.20f, RenderMode = RenderModes.None, OutOfPvs = true });
        parent.Stamp(44);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        DemoTimeline.ForTracks([parent, child], sourceTv: sourceTv);
        ReadThrough(readsAfter ? 60 : 44, parent, child);

        parent.LastEntityListedFrameBefore(60, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **A grandchild under a child that left is walked once the child is back** (round 10, Gemini; round 11, Fable):
    /// the child's `SHOULDTRANSMIT_END` at 40 unlinked the grandchild (`c_baseentity.cpp:2473-2486`), and the next
    /// packet relinks the grandchild, still in the PVS, under its dormant network parent (`OnDataUnchangedInPVS`,
    /// `:2662-2668`, as it is read). The parent and the child, `kRenderNone`, the parent client-side from 20; the
    /// grandchild visible from 30. The latch ending 39 lists 40; from 40 the child is dormant, so a point-of-view walk
    /// stops at it: 40 while it stays out. Back at 44 it relinks in its `PostDataUpdate` (`:2604`) with the grandchild
    /// below it, updated or not: 59. **On SourceTV** the frame's fixup relinks the dormant child and the grandchild
    /// (<see cref="TrackSlots.SourceTv"/>): the child, out of the leaf system (`:1422`), is not visible, but its
    /// visible grandchild is walked (`:3042-3049`), so the parent stays listed: 59 with the child back at 44 or dormant
    /// through 60.
    /// </summary>
    /// <param name="grandchildUpdates">Whether the grandchild updates at 46, after the child's re-entry.</param>
    /// <param name="childReturns">Whether the child re-enters at 44.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="expected">The parent's last listed frame before 60.</param>
    [TestCase(true, true, false, 59)]
    [TestCase(false, true, false, 59)]
    [TestCase(false, false, false, 40)]
    [TestCase(false, true, true, 59)]
    [TestCase(false, false, true, 59)]
    public void LastEntityListedFrameBefore_AGrandchildUnderAChildThatLeft_IsWalkedOnceTheChildIsBack(
        bool grandchildUpdates, bool childReturns, bool sourceTv, int expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        ScenePropTrack grandchild = new(entityIndex: 5, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 4 };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        child.Add(40, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
        child.Stamp(40);

        if (childReturns)
        {
            Stated(child, 44, false, 0f, 0, RenderModes.None);
        }

        Stated(grandchild, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        if (grandchildUpdates)
        {
            Stated(grandchild, 46, false, 0f, 0, RenderModes.Normal, y: 2f);
        }

        DemoTimeline.ForTracks([parent, child, grandchild], sourceTv: sourceTv);

        parent.LastEntityListedFrameBefore(60, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **A root's leave unlinks its grandchild until a packet is read** (round 11, Sonnet, Fable):
    /// `UnlinkFromHierarchy` recurses into every move child (`c_baseentity.cpp:2473-2486`). The parent, `kRenderNone`,
    /// client-side from 20, leaves the PVS at 40, the child `kRenderNone`, the grandchild visible from 30. The latch
    /// ending 40 follows the leave and finds the subtree unlinked; with no packet after 40 nothing relinks it: 40. With
    /// packets after 40 the first relinks it (`:2662-2668`): 59. On SourceTV the frame's fixup relinks everything: 59.
    /// **The root back at 44** (round 12, Sonnet, Fable; the case round 10's removed test asserted wrongly), with
    /// packets only through 44 and the grandchild never updated: the re-entry's packet relinks it as it is read, 59.
    /// </summary>
    /// <param name="readsAfter">Whether packets are read after the leave.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="expected">The parent's last listed frame before 60.</param>
    /// <param name="rootReturns">Whether the root re-enters the PVS at 44.</param>
    [TestCase(false, false, 40)]
    [TestCase(true, false, 59)]
    [TestCase(false, true, 59)]
    [TestCase(false, false, 59, true)]
    public void LastEntityListedFrameBefore_AGrandchildUnderARootThatLeft_IsWalkedOnlyAfterAPacket(
        bool readsAfter, bool sourceTv, int expected, bool rootReturns = false)
    {
        (ScenePropTrack parent, ScenePropTrack child, ScenePropTrack grandchild) = RootLeavesAt40();

        int last = readsAfter ? 60 : 40;

        if (rootReturns)
        {
            Stated(parent, 44, true, 0.20f, 20, RenderModes.None);
            last = 44;
        }

        DemoTimeline.ForTracks([parent, child, grandchild], sourceTv: sourceTv);
        ReadThrough(last, parent, child, grandchild);

        parent.LastEntityListedFrameBefore(60, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **An ancestor's leave stops at an entity already out of the PVS** (round 13, Fable): `UnlinkFromHierarchy`
    /// recurses through linked move children only (`c_baseentity.cpp:2474-2486`). A root at 3 (`kRenderNone`,
    /// client-side from 20) hangs from 2, which hangs from 1; a child at 4 is visible from 30. Entity 1 leaves at 40,
    /// packets through 40. With 2 in the PVS the leave reaches the child and nothing relinks it: 40. With 2 out since
    /// 30 it does not, and 2's own leave was relinked at 31: 59. Back at 35, 2 is linked again at 40: 40. Back in the
    /// leave's own packet at 40 (round 14, Gemini), it is linked too: every `PostDataUpdate` of a packet runs before
    /// its `SHOULDTRANSMIT_END`s (`CL_ProcessPacketEntities`, engine.dll x64 <c>0x180089550</c>): 40. Control, 1 never
    /// leaving: 59.
    /// </summary>
    /// <param name="grandparentLeaves">Whether entity 1 leaves the PVS at 40.</param>
    /// <param name="middleLeftAt">When entity 2 left the PVS, or null.</param>
    /// <param name="middleReturnsAt">When entity 2 came back, or null.</param>
    /// <param name="expected">The root's last listed frame before 60.</param>
    [TestCase(true, null, null, 40)]
    [TestCase(true, 30, null, 59)]
    [TestCase(true, 30, 35, 40)]
    [TestCase(true, 30, 40, 40)]
    [TestCase(false, null, null, 59)]
    public void LastEntityListedFrameBefore_AnAncestorsLeaveBelowAnEntityOutOfThePvs_DoesNotReachTheChild(
        bool grandparentLeaves, int? middleLeftAt, int? middleReturnsAt, int expected)
    {
        ScenePropTrack grandparent = new(entityIndex: 1, "models/props_gameplay/door.mdl");
        ScenePropTrack middle = new(entityIndex: 2, "models/props_gameplay/door.mdl") { AttachedTo = 1 };
        ScenePropTrack root = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };

        Stated(grandparent, 0, false, 0f, 0, RenderModes.None);
        Stated(middle, 0, false, 0f, 0, RenderModes.None);

        if (middleLeftAt is { } left)
        {
            middle.Add(left, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
            middle.Stamp(left);
        }

        if (middleReturnsAt is { } back)
        {
            Stated(middle, back, false, 0f, 0, RenderModes.None);
        }

        if (grandparentLeaves)
        {
            grandparent.Add(40, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
            grandparent.Stamp(40);
        }

        Stated(root, 0, false, 0.00f, 0, RenderModes.None);
        Stated(root, 20, true, 0.20f, 20, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        DemoTimeline.ForTracks([grandparent, middle, root, child], sourceTv: false);
        ReadThrough(40, grandparent, middle, root, child);

        root.LastEntityListedFrameBefore(60, ScheduleAt(root, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **The packet that relinks is a change the listing walks jump to** (round 11, Sonnet, Fable): it adds no
    /// keyframe, so the cache keys (`TrackSlots`) must name it. The root leaves at 40 over a child and a visible
    /// grandchild that last changed at 30; the next packet is read at 46. The first change after 44 is 46, and the
    /// last by 50 is 46. With no packet after 40 none comes: the root's leave at 40 is the last change, since it
    /// unlinks what hangs below (`c_baseentity.cpp:2473-2486`; round 17, Sonnet: every leave of the hierarchy counts,
    /// the slot's own included, because a leave is filed at its read's grid tick and its keyframe need not be), and
    /// the tracks' open end the next. **Asked of the child** (round 12, Sonnet, Fable), the root is its ancestor, whose
    /// leave is a change of the child's hierarchy no keyframe below it records: 46 and 46 again, and 40 with no packet
    /// after it.
    /// </summary>
    /// <param name="readAt46">Whether a packet is read at 46.</param>
    /// <param name="asked">The slot asked: the root, 3, or the child, 4.</param>
    /// <param name="changesAfter44">The first tick after 44 the hierarchy's listing can change at.</param>
    /// <param name="setBy50">The last tick by 50 it can have changed at.</param>
    [TestCase(true, 3, 46, 46)]
    [TestCase(false, 3, int.MaxValue, 40)]
    [TestCase(true, 4, 46, 46)]
    [TestCase(false, 4, int.MaxValue, 40)]
    public void DescendantsState_ThePacketAfterARootsLeave_IsAChange(
        bool readAt46, int asked, int? changesAfter44, int setBy50)
    {
        (ScenePropTrack parent, ScenePropTrack child, ScenePropTrack grandchild) = RootLeavesAt40();
        TrackSlots slots = new([parent, child, grandchild]);
        ReadThrough(40, parent, child, grandchild);

        if (readAt46)
        {
            Packet(parent.Grid!, 46);
        }

        (slots.DescendantsStateChangesAfter(asked, 44), slots.DescendantsStateSetAt(asked, 50))
            .ShouldBe((changesAfter44, setBy50));
    }

    /// <summary>
    /// A `kRenderNone` root at 3, client-side from 20, leaving the PVS at 40, over a `kRenderNone` child at 4 and a
    /// grandchild at 5 visible from 30.
    /// </summary>
    private static (ScenePropTrack Parent, ScenePropTrack Child, ScenePropTrack Grandchild) RootLeavesAt40()
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        ScenePropTrack grandchild = new(entityIndex: 5, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 4 };

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        parent.Add(40, new ScenePose { Cycle = 0.20f, RenderMode = RenderModes.None, OutOfPvs = true });
        parent.Stamp(40);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        return (parent, child, grandchild);
    }

    /// <summary>
    /// Gives tracks one recording's packet grid: a packet with entities at each tick from 0 through
    /// <paramref name="last"/>.
    /// </summary>
    private static void ReadThrough(int last, params ScenePropTrack[] tracks)
    {
        LocalVisionHistory grid = new();

        for (int tick = 0; tick <= last; tick++)
        {
            Packet(grid, tick);
        }

        foreach (ScenePropTrack track in tracks)
        {
            track.Grid = grid;
        }
    }

    /// <summary>
    /// **A leave in the first of two packets of a tick is relinked by the second** (round 12, Sonnet, Fable): the
    /// dormant parent of
    /// <see cref="LastEntityListedFrameBefore_ADormantParentsChildAPacketAfterTheLeave_ListsTheParent"/> leaves in the
    /// first packet of 44, and no packet follows the tick. The second packet's read relinks the child before the
    /// frame's latch (`c_baseentity.cpp:2662-2668`, `cdll_client_int.cpp:2189`): 59 — but only if it holds an
    /// `svc_PacketEntities`, since only then does `CL_ReadPreserveEnt` run (engine.dll `0x1800a4b90`; a point-of-view
    /// recording holds such packets, `packets-without-entities`). Without one nothing relinks the child: 44.
    /// </summary>
    /// <param name="secondHasEntities">Whether the tick's second packet holds an `svc_PacketEntities`.</param>
    /// <param name="expected">The parent's last listed frame before 60.</param>
    [TestCase(true, 59)]
    [TestCase(false, 44)]
    public void LastEntityListedFrameBefore_ALeaveInTheFirstOfTwoPackets_IsRelinkedByTheSecond(
        bool secondHasEntities, int expected)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        LocalVisionHistory grid = new();
        parent.Grid = grid;
        child.Grid = grid;

        for (int tick = 0; tick <= 43; tick++)
        {
            Packet(grid, tick);
        }

        Stated(parent, 0, false, 0.00f, 0, RenderModes.None);
        Stated(parent, 20, true, 0.20f, 20, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 30, false, 0f, 0, RenderModes.Normal, y: 1f);
        Packet(grid, 44);
        parent.Add(44, new ScenePose { Cycle = 0.20f, RenderMode = RenderModes.None, OutOfPvs = true });
        parent.Stamp(44);
        Packet(grid, 44, secondHasEntities);
        DemoTimeline.ForTracks([parent, child]);

        parent.LastEntityListedFrameBefore(60, ScheduleAt(parent, 60)).ShouldBe(expected);
    }

    /// <summary>
    /// **An arrival in a tick of several packets sees the child as of its own packet** (round 12, Fable, Gemini,
    /// Sonnet): the root at 3 leaves at 40 over a `kRenderNone` child at 4 and a grandchild at 5 visible from 30; no
    /// packet comes until two at 44, A and B. Only the first packet with entities since the leave can find the
    /// grandchild unlinked, and only if it updates it, its `PostDataUpdate` coming after the root's
    /// (`c_baseentity.cpp:2604`): root and grandchild both in A, not listed. The grandchild updated in A and the root
    /// in B: A relinked it, listed. Both in B: A's read preserved it (`:2662-2668`), listed. The root in A and the
    /// grandchild in B only: A preserved it, listed. **A holding no `svc_PacketEntities`** relinks nothing, so B is the
    /// first: both in B, not listed.
    /// </summary>
    /// <param name="rootPacket">The packet of 44 the root arrives in, 0 for A.</param>
    /// <param name="grandchildPacket">The packet of 44 that updates the grandchild, 0 for A.</param>
    /// <param name="expected">Whether the root's latch lists it.</param>
    /// <param name="firstHasEntities">Whether A holds an `svc_PacketEntities`.</param>
    [TestCase(0, 0, false)]
    [TestCase(1, 0, true)]
    [TestCase(1, 1, true)]
    [TestCase(0, 1, true)]
    [TestCase(1, 1, false, false)]
    public void ShouldInterpolateAt_AnArrivalInATickOfSeveralPackets_SeesTheChildAsOfItsPacket(
        int rootPacket, int grandchildPacket, bool expected, bool firstHasEntities = true)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        ScenePropTrack grandchild = new(entityIndex: 5, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 4 };
        LocalVisionHistory grid = new();

        foreach (ScenePropTrack track in (ScenePropTrack[])[parent, child, grandchild])
        {
            track.Grid = grid;
        }

        for (int tick = 0; tick <= 40; tick++)
        {
            Packet(grid, tick);

            if (tick == 0)
            {
                Stated(parent, 0, false, 0f, 0, RenderModes.None);
                Stated(child, 0, false, 0f, 0, RenderModes.None);
                Stated(grandchild, 0, false, 0f, 0, RenderModes.None);
            }
            else if (tick == 30)
            {
                Stated(grandchild, 30, false, 0f, 0, RenderModes.Normal, y: 1f);
            }
        }

        parent.Add(40, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
        parent.Stamp(40);

        for (int packet = 0; packet < 2; packet++)
        {
            Packet(grid, 44, packet == 1 || firstHasEntities);

            if (packet == rootPacket)
            {
                Stated(parent, 44, false, 0f, 0, RenderModes.None, x: 1f);
            }

            if (packet == grandchildPacket)
            {
                Stated(grandchild, 44, false, 0f, 0, RenderModes.Normal, y: 2f);
            }
        }

        DemoTimeline.ForTracks([parent, child, grandchild]);

        parent.ShouldInterpolateAt!(44, null).ShouldBe(expected);
    }

    /// <summary>
    /// **An arrival in a packet whose tick runs backwards is the read playback makes it at** (B891, the lead's review
    /// of round 25): a `kRenderNone` parent at 3 with a child at 4 visible from 30; the child leaves the PVS in a
    /// packet at 100, and the next packet, stamped 98, updates the parent and brings the child back. Playback reads
    /// that packet at 100, the running maximum of the packet ticks (`DemoPlayer.FirstPacketPast`), so the parent's
    /// `PostDataUpdate` latch (`c_baseentity.cpp:2579-2591`) walks a child the leave left dormant and unlinked
    /// (`:2116-2122`) and whose own update comes after it: not listed. Keyed at the parent's own newest tick, 98, the
    /// latch looked before the leave and listed it through the visible child. The control's child does not leave:
    /// listed. *Sabotaged*: the arrival without the grid's tick lists the parent.
    /// </summary>
    /// <param name="childLeaves">Whether the child leaves the PVS in the packet at 100.</param>
    /// <param name="listed">Whether the parent is ever listed.</param>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void LastEntityListedFrameBefore_AnArrivalInAPacketStampedBehindTheLast_IsReadAtTheLast(
        bool childLeaves, bool listed)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        LocalVisionHistory grid = new();
        parent.Grid = grid;
        child.Grid = grid;

        for (int tick = 0; tick <= 40; tick++)
        {
            Packet(grid, tick);

            if (tick == 0)
            {
                Stated(parent, 0, false, 0f, 0, RenderModes.None);
                Stated(child, 0, false, 0f, 0, RenderModes.None);
            }
            else if (tick == 30)
            {
                Stated(child, 30, false, 0f, 0, RenderModes.Normal, y: 1f);
            }
        }

        Packet(grid, 100);

        if (childLeaves)
        {
            child.Add(100, new ScenePose { RenderMode = RenderModes.Normal, Y = 1f, OutOfPvs = true });
            child.Stamp(100);
        }
        else
        {
            Stated(child, 100, false, 0f, 0, RenderModes.Normal, y: 2f);
        }

        Packet(grid, 98);
        Stated(parent, 98, false, 0f, 0, RenderModes.None, x: 1f);
        Stated(child, 98, false, 0f, 0, RenderModes.Normal, y: 3f);
        DemoTimeline.ForTracks([parent, child]);

        (parent.LastEntityListedFrameBefore(130, ScheduleAt(parent, 130)) is not null).ShouldBe(listed);
    }

    /// <summary>Notes a read on a grid, with an `svc_PacketEntities` if <paramref name="entities"/>.</summary>
    private static void Packet(LocalVisionHistory grid, int tick, bool entities = true)
    {
        grid.NoteRead(tick);

        if (entities)
        {
            grid.NoteEntities();
        }
    }

    /// <summary>
    /// **An arrival's latch walks a descendant the leave unlinked once a packet relinked it** (round 10, Sonnet, Fable;
    /// round 11, Fable): the latch in the parent's `PostDataUpdate` (`c_baseentity.cpp:2579-2587`) walks its move
    /// children (`:3040-3050`). A `kRenderNone` parent at 3, a `kRenderNone` child at 4 hanging from it, a visible
    /// grandchild at 5 hanging from the child; one of the first two leaves the PVS at 40 and the parent arrives at 44.
    /// The leave's `UnlinkFromHierarchy` (`:2116-2122`, `:2473-2486`) unlinks the subtree, and on a point-of-view
    /// recording a packet relinks every child still in the PVS: the packets between, or this one as it is read
    /// (`OnDataUnchangedInPVS`, `:2662-2668`), so the parent is listed — unless this packet is the first since and
    /// updates the grandchild, whose `PostDataUpdate` (`:2604`) comes after the parent's, its index being higher: not
    /// listed. At index 2 instead, below the parent's, its `PostDataUpdate` comes first: listed. A child that left is
    /// dormant and stops the walk: not listed. On SourceTV the frames between ran
    /// `FixupMovmentParents` (<see cref="TrackSlots.SourceTv"/>), which relinked everything, through a dormant child if
    /// need be: listed. The control has nothing leave: listed. **Asked of the child** arriving at 44 (round 12, Sonnet,
    /// Fable), the parent at 3 is above it: its leave at 40 unlinked the grandchild as well, so the child's latch in
    /// the first packet since, which updates the grandchild after it, finds it unlinked: not listed; nothing leaving,
    /// listed.
    /// </summary>
    /// <param name="leaver">The entity that leaves the PVS at 40, or null.</param>
    /// <param name="sourceTv">Whether the recording is SourceTV's.</param>
    /// <param name="expected">Whether the asked entity's latch at 44 lists it.</param>
    /// <param name="noReadBetween">Whether no packet is read between the leave and the arrival.</param>
    /// <param name="grandchildUpdates">Whether the arrival's packet updates the grandchild.</param>
    /// <param name="grandchildIndex">The grandchild's entity index.</param>
    /// <param name="askChild">Whether the child, updated at 44, is asked rather than the parent.</param>
    [TestCase(3, false, true)]
    [TestCase(4, false, false)]
    [TestCase(null, false, true)]
    [TestCase(3, true, true)]
    [TestCase(4, true, true)]
    [TestCase(3, false, true, true)]
    [TestCase(3, false, false, true, true)]
    [TestCase(3, false, true, true, true, 2)]
    [TestCase(3, false, true, false, true)]
    [TestCase(3, false, false, true, true, 5, true)]
    [TestCase(null, false, true, true, true, 5, true)]
    public void ShouldInterpolateAt_AnArrivalOverADescendantALeaveUnlinked_WalksItOnceAPacketRelinksIt(
        int? leaver, bool sourceTv, bool expected, bool noReadBetween = false, bool grandchildUpdates = false,
        int grandchildIndex = 5, bool askChild = false)
    {
        ScenePropTrack parent = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        ScenePropTrack grandchild = new(grandchildIndex, "models/props_gameplay/door_slide_door.mdl")
        {
            AttachedTo = 4,
        };

        Stated(parent, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        if (leaver is { } left)
        {
            ScenePropTrack leaving = left == 3 ? parent : child;
            leaving.Add(40, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
            leaving.Stamp(40);
        }

        if (grandchildUpdates)
        {
            Stated(grandchild, 44, false, 0f, 0, RenderModes.Normal, y: 2f);
        }

        if (askChild)
        {
            Stated(child, 44, false, 0f, 0, RenderModes.None, x: 1f);
        }
        else
        {
            Stated(parent, 44, false, 0f, 0, RenderModes.None, x: 1f);
        }

        DemoTimeline.ForTracks([parent, child, grandchild], sourceTv: sourceTv);
        ReadThrough(noReadBetween ? 40 : 44, parent, child, grandchild);

        if (noReadBetween)
        {
            Packet(parent.Grid!, 44);
        }

        (askChild ? child : parent).ShouldInterpolateAt!(44, null).ShouldBe(expected);
    }

    /// <summary>
    /// **A root's leave stops at a child out of the PVS, and an arrival latch can see it** (round 14, Gemini). The root
    /// at 3 leaves at 40; its child at 2 (`kRenderNone`) left at 30; a grandchild at 5 hangs from the child, visible
    /// from 30. The first packet since, at 44, brings the root and the child back and updates the grandchild.
    /// `CL_ProcessPacketEntities` (engine.dll x64 <c>0x180089550</c>) runs the `PostDataUpdate`s in index order: the
    /// child's relinks it to the root (`c_baseentity.cpp:2604`) before the root latches. The root's leave never
    /// reached the grandchild (`UnlinkFromHierarchy` walks linked children only, `:2474-2486`), and the child's own
    /// leave was relinked at 31, so the root's latch walks a linked, visible grandchild: listed. Control, the child in
    /// the PVS throughout: the root's leave unlinked the grandchild, whose `PostDataUpdate` comes after the root's:
    /// not listed. **The child at 4, above the root** (round 15, Sonnet): its `PostDataUpdate` has not run at the
    /// root's latch, so it is still out and unlinked, and the grandchild is not reached: not listed. Two rules give
    /// that answer, the arrival's unlinked-until-its-own-update check and the latch's index order; it reddens only
    /// with both broken.
    /// </summary>
    /// <param name="childOut">Whether the child left the PVS at 30, coming back at 44.</param>
    /// <param name="expected">Whether the root's latch at 44 lists it.</param>
    /// <param name="childIndex">The child's entity index.</param>
    [TestCase(true, true)]
    [TestCase(false, false)]
    [TestCase(true, false, 4)]
    public void ShouldInterpolateAt_AnArrivalOverAChildOutOfThePvsAtTheRootsLeave_WalksTheGrandchild(
        bool childOut, bool expected, int childIndex = 2)
    {
        ScenePropTrack root = new(entityIndex: 3, "models/props_gameplay/door.mdl");
        ScenePropTrack child = new(childIndex, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        ScenePropTrack grandchild = new(entityIndex: 5, "models/props_gameplay/door_slide_door.mdl")
        {
            AttachedTo = childIndex,
        };

        Stated(root, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 0, false, 0f, 0, RenderModes.None);
        Stated(grandchild, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        if (childOut)
        {
            child.Add(30, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
            child.Stamp(30);
            Stated(child, 44, false, 0f, 0, RenderModes.None);
        }

        root.Add(40, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
        root.Stamp(40);
        Stated(grandchild, 44, false, 0f, 0, RenderModes.Normal, y: 2f);
        Stated(root, 44, false, 0f, 0, RenderModes.None, x: 1f);

        DemoTimeline.ForTracks([root, child, grandchild], sourceTv: false);
        ReadThrough(40, root, child, grandchild);
        Packet(root.Grid!, 44);

        root.ShouldInterpolateAt!(44, null).ShouldBe(expected);
    }

    /// <summary>
    /// **A re-entry in a later packet of the leave's tick is still out at the leave** (round 15, Fable). Entity 1
    /// leaves in packet A of 40; the root at 3 hangs from 2, which hangs from 1 and left at 30; a child at 4,
    /// visible from 30, hangs from the root. Packet B of 40 brings 2 back (index 2, below the root, so its
    /// `PostDataUpdate` runs first), the root's update and the child's. At A's `SHOULDTRANSMIT_END` 2 was still out,
    /// so 1's leave never reached the child, relinked since 31: the root's latch in B lists it. Back in A instead, 2
    /// was linked at the leave (`CL_ProcessPacketEntities`, engine.dll x64 <c>0x180089550</c>: every `PostDataUpdate`
    /// before any leave), which unlinked the child; B relinks it only in its own `PostDataUpdate`, after the root's
    /// (`c_baseentity.cpp:2604`): not listed.
    /// </summary>
    /// <param name="backInB">Whether 2 comes back in packet B rather than A.</param>
    /// <param name="expected">Whether the root's latch in B lists it.</param>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void ShouldInterpolateAt_AnArrivalAfterAReEntryInALaterPacketOfTheLeavesTick_SeesTheChildLinked(
        bool backInB, bool expected)
    {
        ScenePropTrack grandparent = new(entityIndex: 1, "models/props_gameplay/door.mdl");
        ScenePropTrack middle = new(entityIndex: 2, "models/props_gameplay/door.mdl") { AttachedTo = 1 };
        ScenePropTrack root = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        LocalVisionHistory grid = new();

        foreach (ScenePropTrack track in new[] { grandparent, middle, root, child })
        {
            track.Grid = grid;
        }

        Packet(grid, 0);
        Stated(grandparent, 0, false, 0f, 0, RenderModes.None);
        Stated(middle, 0, false, 0f, 0, RenderModes.None);
        Stated(root, 0, false, 0f, 0, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);

        for (int tick = 1; tick <= 30; tick++)
        {
            Packet(grid, tick);
        }

        Stated(child, 30, false, 0f, 0, RenderModes.Normal, y: 1f);
        middle.Add(30, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
        middle.Stamp(30);

        for (int tick = 31; tick <= 39; tick++)
        {
            Packet(grid, tick);
        }

        Packet(grid, 40);
        grandparent.Add(40, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
        grandparent.Stamp(40);

        if (!backInB)
        {
            Stated(middle, 40, false, 0f, 0, RenderModes.None);
        }

        Packet(grid, 40);

        if (backInB)
        {
            Stated(middle, 40, false, 0f, 0, RenderModes.None);
        }

        Stated(root, 40, false, 0f, 0, RenderModes.None, x: 1f);
        Stated(child, 40, false, 0f, 0, RenderModes.Normal, y: 2f);
        DemoTimeline.ForTracks([grandparent, middle, root, child]);

        root.ShouldInterpolateAt!(40, null).ShouldBe(expected);
    }

    /// <summary>
    /// **A leave is filed at the tick its packet is read, not at each track's own tick** (round 16, Fable). The root at
    /// 3 hangs from 2, which hangs from 1; a child at 4 is visible from 30. A packet stamped 50 is followed by one
    /// stamped 45, a regression, in which 1 leaves. Playback reads that packet once tick 50 is reached
    /// (`DemoPlayer.FirstPacketPast`; the grid's `NoteRead`), so 1's leave reaches the child at 50 and nothing after
    /// relinks it: 50. Filed at 1's own running maximum it sat at 45, the child unlinked before the packet that unlinks
    /// it was read: 45. With 2 also leaving in the packet stamped 50, 2 was out at 1's leave, which never reached the
    /// child (`c_baseentity.cpp:2474-2486`), relinked by the next read since 2's own leave: 59. That case is context,
    /// not a discriminator: filed per track, 1's leave sorts before 2's and is dominated by it, which gives 59 too.
    /// </summary>
    /// <param name="middleLeaves">Whether 2 leaves in the packet stamped 50.</param>
    /// <param name="expected">The root's last listed frame before 60.</param>
    [TestCase(true, 59)]
    [TestCase(false, 50)]
    public void LastEntityListedFrameBefore_ALeaveInAPacketWhoseTickRegresses_IsOrderedByTheFile(
        bool middleLeaves, int expected)
    {
        ScenePropTrack grandparent = new(entityIndex: 1, "models/props_gameplay/door.mdl");
        ScenePropTrack middle = new(entityIndex: 2, "models/props_gameplay/door.mdl") { AttachedTo = 1 };
        ScenePropTrack root = new(entityIndex: 3, "models/props_gameplay/door.mdl") { AttachedTo = 2 };
        ScenePropTrack child = new(entityIndex: 4, "models/props_gameplay/door_slide_door.mdl") { AttachedTo = 3 };
        LocalVisionHistory grid = new();

        foreach (ScenePropTrack track in new[] { grandparent, middle, root, child })
        {
            track.Grid = grid;
        }

        Packet(grid, 0);
        Stated(grandparent, 0, false, 0f, 0, RenderModes.None);
        Stated(middle, 0, false, 0f, 0, RenderModes.None);
        Stated(root, 0, false, 0.00f, 0, RenderModes.None);
        Stated(child, 0, false, 0f, 0, RenderModes.None);

        for (int tick = 1; tick <= 20; tick++)
        {
            Packet(grid, tick);
        }

        Stated(root, 20, true, 0.20f, 20, RenderModes.None);

        for (int tick = 21; tick <= 30; tick++)
        {
            Packet(grid, tick);
        }

        Stated(child, 30, false, 0f, 0, RenderModes.Normal, y: 1f);

        for (int tick = 31; tick <= 49; tick++)
        {
            Packet(grid, tick);
        }

        Packet(grid, 50);

        if (middleLeaves)
        {
            middle.Add(50, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
            middle.Stamp(50);
        }

        Packet(grid, 45);
        grandparent.Add(45, new ScenePose { RenderMode = RenderModes.None, OutOfPvs = true });
        grandparent.Stamp(45);
        DemoTimeline.ForTracks([grandparent, middle, root, child], sourceTv: false);

        root.LastEntityListedFrameBefore(60, ScheduleAt(root, 60)).ShouldBe(expected);
    }

    /// <summary>States a pose with a render mode at a tick, as `DemoTimeline` does.</summary>
    private static void Stated(
        ScenePropTrack track, int tick, bool clientSide, float cycle, int animationTime, int mode, float x = 0f,
        float y = 0f, int simulationTime = 0)
    {
        track.ClientSideAnimated = clientSide;
        track.Add(
            tick,
            new ScenePose { X = x, Y = y, Cycle = cycle, RenderMode = mode },
            appliedAt: simulationTime,
            animationAppliedAt: animationTime);
        track.Stamp(tick);
    }

    /// <summary>
    /// **A refused arm on the frame a latch lists counts from that frame** (round 7, survivor 2): client-side with
    /// sequence 0 from 20; the update at 40 moves the origin from 10 to 20 at simulation time 40 and sets sequence -1,
    /// and `ShouldInterpolate()` refuses its latch. The latch at the end of frame 39 listed the entity for 40, so the
    /// arm interpolates from 40 (`c_baseentity.cpp:3129-3134`) and the entity stays listed until frame 48, whose target
    /// 48 − 8 = 40 reaches the head. The clock steps back at 55 to curtime 43 (12 ticks: a slam, more than 10 off), and
    /// the update at 55, a new animation time only, lists the entity (`LATCH_ANIMATION_VAR`, the client-side cycle
    /// excluded): 43 is below 48, every variable re-arms (`:864`), and under the delay of 34 from 50 the target 9 draws
    /// the entry at 9, which frame 48's prune below 48 − 8 − 3.33 kept with 8 and 10 (`interpolatedvar.h:782-795`).
    /// Counted from the next listing instead, the arm never interpolates, the last listed frame is 40, nothing re-arms
    /// and the origin holds 20. The control's arrival at 40 is not refused and draws the same.
    /// </summary>
    /// <param name="refused">Whether `ShouldInterpolate()` refuses the arrival at 40.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void At_ABackStepAfterARefusedArmOnALatchedFrame_ReArmsByItsSettleFrame(bool refused)
    {
        ScenePropTrack track = BackStepTrack("CDynamicProp", 1f, 55, 43, refused ? (tick, _) => tick != 40 : null);

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10);
        Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 40, x: 20, sequence: -1);
        Update(track, 55, 0.40f, 55, clientSide: true, simulationTime: 40, x: 20, sequence: -1);

        track.At(55, ScheduleAt(track, 55), null)!.Value.X.ShouldBe(9f);
    }

    /// <summary>
    /// **An arm a refused arrival makes is listed by the frame before's latch** (round 6, item 3): a client-side
    /// entity with a sequence is latched, and listed, at the end of every frame (`c_baseanimating.cpp:5137-5143`,
    /// `c_baseentity.cpp:2832-2835`), so on frame 40 it is on the list when the update at 40 moves its origin from 10
    /// to 20; `ShouldInterpolate()` refuses that arrival's latch, which arms the origin without adding it
    /// (`:2828-2835`), and frame 40 interpolates it all the same (`ProcessInterpolatedList`, `:3129-3134`). So
    /// frame 41 blends, on the list, as the control whose arrival is not refused does. Read from the arrivals alone the
    /// entity was off the list at 40, and the armed origin waited for a listing that never came: the stated 20.
    /// </summary>
    [Test]
    [TestCase(0)]
    [TestCase(-1)]
    public void OnTheListAtAndAt_ARefusedArmOnAClientSideEntity_BlendsAsTheControl(int sequence)
    {
        ScenePropTrack refused = Moved((tick, _) => tick != 40, sequence);
        ScenePropTrack control = Moved(null, sequence);
        InterpolationSchedule schedule = ScheduleAt(control, 41);

        float blended = control.At(41, schedule, null)!.Value.X;
        (blended > 10f && blended < 20f).ShouldBeTrue($"the control blends: {blended}");
        refused.OnTheListAt(41, schedule).ShouldBeTrue();
        refused.At(41, schedule, null)!.Value.X.ShouldBe(blended);

        // Frame 40 itself interpolates the arm: the arm counts from its own frame, not the next latch's.
        InterpolationSchedule arrival = ScheduleAt(control, 40);
        float atArrival = control.At(40, arrival, null)!.Value.X;
        atArrival.ShouldNotBe(20f, "the control interpolates at its arrival");
        refused.At(40, arrival, null)!.Value.X.ShouldBe(atArrival);

        static ScenePropTrack Moved(System.Func<int, ScenePropTrack.ListingLatch?, bool>? asked, int sequence)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
            {
                Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
                ShouldInterpolateAt = asked,
            };

            for (int tick = 0; tick <= 10; tick++)
            {
                Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
            }

            Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10);
            Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 40, x: 20, sequence: sequence);

            return track;
        }
    }

    /// <summary>
    /// **The last listed frame walks back to the last per-frame latch** (round 6, item 4): client-side with sequence 0
    /// from 20, and `ShouldInterpolate()` refuses from the update at 60 on, which changes only the sequence, a value
    /// not interpolated (a refusal follows the entity's own state, so the fixture changes some). The latch at the end
    /// of frame 59 lists the entity for frame 60, which runs `Interp_Interpolate`
    /// (`c_baseentity.cpp:873`); every latch from 60 on is refused (`:2832-2835`). So asked at 70 the last listed frame
    /// is 60, not the arrival at 40 the listings alone give. (The review named 59, the frame of the last latch; the
    /// frame it lists is the one after.) Not a flip back or a sequence change: each arms a variable at 60 that the
    /// latch lists, so the variable's own settle frame answers and the walk is not what is measured (a flip settles
    /// at 68).
    /// </summary>
    [Test]
    public void LastEntityListedFrameBefore_AClientSideStretchEndedByARefusal_IsItsLastLatchedFrame()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            ShouldInterpolateAt = (tick, _) => tick < 60,
        };

        for (int tick = 0; tick <= 10; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false, simulationTime: tick, x: tick);
        }

        Update(track, 20, 0.20f, 20, clientSide: true, simulationTime: 10, x: 10);
        Update(track, 40, 0.40f, 40, clientSide: true, simulationTime: 10, x: 10);
        Update(track, 60, 0.40f, 40, clientSide: true, simulationTime: 10, x: 10, sequence: 1);

        track.LastEntityListedFrameBefore(70, ScheduleAt(track, 70)).ShouldBe(60);
    }

    /// <summary>
    /// **A flip's arm is resolved once, carried across a trim** (the B891 merge forward's review, item 3): the cycle
    /// last changed at 500; updates 580-584 client-side, then 585 server-side, each restating 0.60 at its own time.
    /// The flip back at 585 lists the entity and arms the cycle, interpolated through frame 592, which settles: its
    /// target, 584, pairs the head at 585 with an older entry of the same value (<c>interpolatedvar.h:865-871</c>). The
    /// update at 600 restates it and lists the entity again. Trimmed at 600, the listing at 585 is gone and
    /// the arm's answer is carried (`TrimBefore`, `EffectiveArm`'s carry); resolving that answer a second time without
    /// the carry found no listing at 585 and took the next kept one, 600: a frame 600 that "starts" there, listed. The
    /// untrimmed track is the control: listed at 592, settled there, not listed at 600.
    /// </summary>
    /// <remarks>
    /// **`Listed` is the only reading that can differ here** (round 5, item 12; *measured*): with the second
    /// resolution put back, `Motion(600).Changing` stayed false on both tracks, because every entry holds 0.60, the
    /// schedule never rises (no pruned floor), and 600 is an arrival, which prunes whether or not the cycle is listed.
    /// Frame 600 is the only one the wrong answer reaches (from 601 the pair 585-600 holds one value with the head
    /// newer, so it settles at once, <c>interpolatedvar.h:865-871</c>), so no schedule draws it (*reasoned*).
    /// </remarks>
    [Test]
    public void Listed_AFlipArmWhoseListingATrimDropped_AnswersAsUntrimmed()
    {
        ScenePropTrack whole = FlippedBackThenRestated();
        ScenePropTrack trimmed = FlippedBackThenRestated();
        trimmed.TrimBefore(600);

        whole.Listed(whole.Animation, 592, ScheduleAt(whole, 592), ScenePropTrack.CycleVariable)
            .ShouldBeTrue("the arm at 585");
        whole.Listed(whole.Animation, 600, ScheduleAt(whole, 600), ScenePropTrack.CycleVariable)
            .ShouldBeFalse("control");
        trimmed.Listed(trimmed.Animation, 600, ScheduleAt(trimmed, 600), ScenePropTrack.CycleVariable).ShouldBeFalse();
    }

    /// <summary>
    /// **A carried arm with no listing yet is asked again once one arrives** (B920 lead's review, item 1): the origin
    /// moves 0 to 10 over 0-10 and settles (frame 18), then changes to 20 at 30 while `ShouldInterpolate()` refuses every
    /// latch from 30 to 64, which arms it without listing (<c>c_baseentity.cpp:2832-2835</c>); the latch at 66 lists
    /// the entity, so frame 66 interpolates the origin. Trimmed at 50 mid-build, as a walk trims a checkpoint, the
    /// carry was taken before 66 arrived and answered "no listing", which it kept: the frame answered as never listed.
    /// The control is the untrimmed track.
    /// </summary>
    [Test]
    public void Listed_ACarriedArmWhoseListingArrivesAfterTheTrim_AnswersAsUntrimmed()
    {
        ScenePropTrack whole = Built(trimAt: null);
        ScenePropTrack trimmed = Built(trimAt: 50);

        whole.Listed(whole.Simulation, 66, ScheduleAt(whole, 66), ScenePropTrack.OriginVariable)
            .ShouldBeTrue("the control: the latch at 66 lists the arm at 30");
        trimmed.Listed(trimmed.Simulation, 66, ScheduleAt(trimmed, 66), ScenePropTrack.OriginVariable).ShouldBeTrue();

        static ScenePropTrack Built(int? trimAt)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
            {
                ShouldInterpolateAt = (arrival, _) => arrival is < 30 or > 64,
            };

            for (int tick = 0; tick <= 80; tick += tick < 30 ? 1 : 2)
            {
                if (tick is > 10 and < 30)
                {
                    continue;
                }

                if (tick == 56 && trimAt is { } cut)
                {
                    track.CarryListingAt(cut);
                    track.TrimBefore(cut);
                }

                Update(track, tick, 0f, 0, clientSide: false, simulationTime: tick, x: tick <= 10 ? tick : 20);
            }

            return track;
        }
    }

    /// <summary>
    /// **The last listed frame counts a flip's arm as `Listed` does** (the merge forward's review round 5, item 3): in
    /// the flip fixture the cycle's value has not changed since 500, but the flip back at 585 re-adds it with
    /// `m_bNeedsToInterpolate` (<c>c_baseentity.cpp:6380-6404</c>), and it is interpolated until frame 592, whose
    /// target, 584, brackets the head at 585 with an older entry of the same value, so `pNoMoreChanges`
    /// (<c>interpolatedvar.h:865-871</c>); that frame ran `Interp_Interpolate` too (<c>c_baseentity.cpp:873</c>). So
    /// the last frame before 600 the entity was listed is 592, not the arrival at 585 its last value change would give.
    /// </summary>
    [Test]
    public void LastEntityListedFrameBefore_AFlipArmStillInterpolating_IsItsSettleFrame()
    {
        ScenePropTrack whole = FlippedBackThenRestated();

        whole.Settles(whole.Animation, 592, ScheduleAt(whole, 592), ScenePropTrack.CycleVariable)
            .ShouldBeTrue("the control");
        whole.LastEntityListedFrameBefore(600, ScheduleAt(whole, 600)).ShouldBe(592);
    }

    /// <summary>
    /// **The bone controllers are in the var map** (the merge forward's review round 5, item 4):
    /// `AddBaseAnimatingInterpolatedVars` adds `m_iv_flEncodedController` with the pose parameters and the cycle
    /// (<c>c_baseanimating.cpp:887-897</c>), not excluded, so a controller still interpolating keeps the entity listed
    /// (`bNoMoreChanges = 0`, <c>c_baseentity.cpp:889</c>). Updates every tick 0-10 restating everything, then one at
    /// 30 that changes only the controller: it is interpolated until frame 38's target reaches it. The control is the
    /// same update with no change: listed at its own latch, 30.
    /// </summary>
    /// <param name="controller">The controller's value at 30.</param>
    /// <param name="expected">The last frame before 40 the entity was listed.</param>
    [TestCase(0.5f, 38)]
    [TestCase(0f, 30)]
    public void LastEntityListedFrameBefore_AControllerStillInterpolating_IsItsSettleFrame(
        float controller, int expected)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");

        for (int tick = 0; tick <= 10; tick++)
        {
            track.Add(tick, new ScenePose { BoneControllers = [0f] });
        }

        track.Add(30, new ScenePose { BoneControllers = [controller] });

        track.LastEntityListedFrameBefore(40, ScheduleAt(track, 40)).ShouldBe(expected);
    }

    /// <summary>
    /// **A latch `ShouldInterpolate` refuses arms without listing** (round 5, item 3): the controller's change at 30
    /// sets `m_bNeedsToInterpolate`, but `OnLatchInterpolatedVariables` adds the entity to the list only under
    /// `ShouldInterpolate()` (<c>c_baseentity.cpp:2832-2835</c>), and nothing lists it again by 40. So the last listed
    /// frame is 17, where the latches of 0-10 settle: its target, 9, lies below the head at 10 and brackets it with
    /// an equal neighbour, the newer at the head (<c>interpolatedvar.h:865-871</c>). Read as
    /// listed, the refused arrival would answer 30; read from its change, 38, the frame its target reaches 30.
    /// </summary>
    [Test]
    public void LastEntityListedFrameBefore_ARefusedLatchsChange_IsTheEarlierSettleFrame()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            ShouldInterpolateAt = (arrival, _) => arrival != 30,
        };

        for (int tick = 0; tick <= 10; tick++)
        {
            track.Add(tick, new ScenePose { BoneControllers = [0f] });
        }

        track.Add(30, new ScenePose { BoneControllers = [0.5f] });

        track.LastEntityListedFrameBefore(40, ScheduleAt(track, 40)).ShouldBe(17);
    }

    /// <summary>The fixture of <see cref="Listed_AFlipArmWhoseListingATrimDropped_AnswersAsUntrimmed"/>.</summary>
    private static ScenePropTrack FlippedBackThenRestated()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], 0.015d),
        };

        for (int tick = 0; tick <= 20; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: false);
        }

        Update(track, 500, 0.60f, 500, clientSide: false);

        for (int tick = 580; tick <= 585; tick++)
        {
            Update(track, tick, 0.60f, tick, clientSide: tick < 585);
        }

        Update(track, 600, 0.60f, 600, clientSide: false);

        return track;
    }

    /// <summary>
    /// **An excluded cycle's target is the plain one** (the B891 merge forward's review, item 2): `Interp_Interpolate`
    /// never reaches an `EXCLUDE_AUTO_INTERPOLATE` variable (`c_baseentity.cpp:875-890`, `:6405-6413`), so a frame that
    /// animates it client-side neither holds it nor clamps it onto a pruned floor: no walk of earlier frames has
    /// anything to answer. The stretch above with no update at 51: frame 51 aims at 17. Walked, the cycle's floor is
    /// 16, what the latch at 30 kept; excluded, it has none. The control is the origin, never excluded, whose value
    /// never changed after its first entry at 0 and which is held there: the rise is in reach, where a target walks.
    /// </summary>
    [Test]
    public void TargetsAt_AClientSideFrameAfterARise_IsThePlainTargetForTheCycle()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 30; tick++)
        {
            Update(track, tick, tick / 100f, tick, clientSide: tick >= 30, simulationTime: tick);
        }

        InterpolationSchedule schedule = ScheduleAt(track, 51);

        ScenePropTrack.FrameTargets targets = track.TargetsAt(51, schedule, null);

        (targets.Animation, targets.AnimationFloor, targets.AnimationHeld).ShouldBe((17d, (int?)null, false));
        (targets.Origin, targets.OriginFloor, targets.OriginHeld)
            .ShouldBe((0d, (int?)null, true), "the control: in reach");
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
}
