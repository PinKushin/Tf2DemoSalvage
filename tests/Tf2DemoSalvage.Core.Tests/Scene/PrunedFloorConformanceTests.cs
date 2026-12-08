using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The oldest entry a variable still holds after a delay rise is what every pruning frame left, cumulatively (B891).
/// </summary>
/// <remarks>
/// **The engine prunes the list as it stands, every time, and never restores an entry**: `RemoveEntriesPreviousTo(
/// currentTime − amount − EXTRA_INTERPOLATION_HISTORY_STORED )` runs at `Interpolate` on every frame the variable is
/// listed (`interpolatedvar.h:1057`; a settled variable is skipped, `c_baseentity.cpp:879-887`) and at every latch
/// (`NoteChanged`, `:667`), and it keeps the first entry older than the cut and two more (`Truncate( i + 3 )`, `:791`).
/// `AddToHead` flushes every entry newer than a late one (`:707-718`), and a target older than every entry held answers
/// the oldest (`:877-882`). So an entry is gone exactly when some prune at or after its arrival — each latch's own, on the
/// list right after that latch's flush, or a listed frame's with no latch — held three live entries newer than it below
/// that prune's cut, whichever frame aimed furthest.
///
/// Fixture (the second-rise shape of <see cref="AnchoredRiseConformanceTests"/>, by hand): the delay is 8 ticks through
/// 50, 34 from 51 and 61 from 76 (<see cref="AnchoredRiseConformanceTests.TwoRises"/> with ratio 18; frame F aims at
/// <c>F − delay</c> under the schedule its frame start knew, so frame 50 aims at 42 and frame 75 at 41); EXTRA is
/// 0.05 s, 3.33 ticks. An update every tick 0-90, cycle tick/100, its animation time 20 behind, so the entry received at
/// tick t has changetime t − 20. Every frame is listed (the cycle changes every tick).
/// </remarks>
public sealed class PrunedFloorConformanceTests
{
    /// <summary>
    /// The fixture's track. <paramref name="resetAt"/> changes the sequence parity there (the timeline's own reset stored
    /// when <paramref name="storesTheReset"/>); <paramref name="lateAt"/> stamps that tick's update at animation time 20;
    /// <paramref name="originMoves"/> gives the origin X = tick × 10 at simulation time t − 20, else holds it.
    /// </summary>
    private static ScenePropTrack SecondRise(
        int resetAt = int.MaxValue, bool storesTheReset = false, int lateAt = int.MinValue, bool originMoves = false)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(18),
        };

        for (int tick = 0; tick <= 90; tick++)
        {
            ScenePose pose = new()
            {
                Cycle = tick / 100f,
                X = originMoves ? tick * 10f : 0f,
                NewSequenceParity = tick >= resetAt ? 1 : 0,
            };

            track.Add(tick, pose, appliedAt: originMoves ? tick - 20 : 0, animationAppliedAt: tick == lateAt ? 20 : tick - 20);

            if (storesTheReset && tick == resetAt)
            {
                track.SequenceRestarted(resetAt);
            }
        }

        return track;
    }

    private static InterpolationSchedule ScheduleAt(ScenePropTrack track, double tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

    private static ScenePose PoseAt(ScenePropTrack track, double tick, BoneSetup? setup) =>
        track.At(tick, ScheduleAt(track, tick), setup)!.Value;

    /// <summary>
    /// **No reset: the floor is a later frame's, not the furthest-aiming one's** (B891 fixture b). By hand: frame 50 cut
    /// at 38.67 over changetimes ≤ 30 and kept 30, 29, 28; frames 51-74 aim at 17-40 and each cuts the list it holds,
    /// frame 74 at 36.67 keeping 36, 35, 34; frame 75 cuts at 37.67, keeping 37, 36, 35. From 76 the delay is 61, the
    /// target 15-29 lies below every entry and the engine answers the oldest, 35 — the tick-55 update, 0.55 — through 90
    /// (no later frame's cut, at most 25.67, reaches 35). Below every entry `GetInterpolationInfo` returns the last entry
    /// with no `pNoMoreChanges`, so the cycle stays listed: changing. Taking frame 50's cut and counting every later
    /// arrival as held drew 0.48 (B891). **Depends on frames a tick apart** (B860, B869): the replay's last frame is the
    /// one before the drawn tick, and stopping one frame earlier (at 74, keeping 36, 35, 34) draws 0.54 at tick 76 —
    /// sabotaged and seen red (B891 review 11).
    /// </summary>
    [Test]
    public void At_ASecondRiseWithNoReset_HoldsTheLaterFramesCut()
    {
        ScenePropTrack track = SecondRise();

        for (int tick = 76; tick <= 90; tick++)
        {
            PoseAt(track, tick, null).Cycle.ShouldBe(0.55f, $"tick {tick}");
            track.Motion(tick, blend: true, ScheduleAt(track, tick), null).Changing.ShouldBeTrue($"changing, tick {tick}");
        }
    }

    /// <summary>
    /// **A reset on the furthest-aiming frame prunes nothing that matters** (B891 fixture a): the parity changes at 50, so
    /// `Reset()` leaves three entries stamped 50 (`interpolatedvar.h:740-751`), above frame 50's cut of 38.67. The latch
    /// at 51 (changetime 31) flushes all three (`:707-718`), and from there the frames cut as in the no-reset fixture:
    /// frame 74 keeps 36, 35, 34, frame 75 keeps 37, 36, 35, so 0.55 from 76 to 90, changing. On every route: the view that
    /// kept the reset with the timeline's own reset stored (the skip), its twin storing none (the copy), and no view.
    /// Taking frame 50's cut found nothing below it and drew the oldest arrival, 31: 0.51 (B891).
    /// </summary>
    [Test]
    public void At_ASecondRiseAfterAResetOnTheFurthestFrame_HoldsTheLaterFramesCut()
    {
        ScenePropTrack stored = SecondRise(resetAt: 50, storesTheReset: true);
        ScenePropTrack copied = SecondRise(resetAt: 50, storesTheReset: false);
        BoneSetup kept = new(50, 1, 50);

        for (int tick = 76; tick <= 90; tick++)
        {
            InterpolationSchedule schedule = ScheduleAt(stored, tick);

            PoseAt(stored, tick, kept).Cycle.ShouldBe(0.55f, $"skip, tick {tick}");
            PoseAt(copied, tick, kept).Cycle.ShouldBe(0.55f, $"copy, tick {tick}");
            PoseAt(stored, tick, null).Cycle.ShouldBe(0.55f, $"no view, tick {tick}");
            stored.Motion(tick, blend: true, schedule, kept).Changing.ShouldBeTrue($"skip changing, tick {tick}");
            copied.Motion(tick, blend: true, schedule, kept).Changing.ShouldBeTrue($"copy changing, tick {tick}");
            stored.Motion(tick, blend: true, schedule, null).Changing.ShouldBeTrue($"no view changing, tick {tick}");
        }
    }

    /// <summary>
    /// **The origin runs the same floor** (B891, Sonnet): the no-reset fixture with the origin X = tick × 10 at simulation
    /// time t − 20 — the same changetimes, so frame 75 keeps 37, 36, 35 and from 76 the origin answers the entry stamped
    /// 35, X = 550. Frame 50's cut drew 480.
    /// </summary>
    [Test]
    public void At_ASecondRiseWithNoReset_HoldsTheOriginAtTheLaterFramesCut()
    {
        ScenePropTrack track = SecondRise(originMoves: true);

        for (int tick = 76; tick <= 90; tick++)
        {
            PoseAt(track, tick, null).X.ShouldBe(550f, $"tick {tick}");
        }
    }

    /// <summary>
    /// **The furthest-aiming frame binding — the control** (B860's own case, which must keep holding): one rise, ticks
    /// 51-62 of the same fixture. Frame 50 keeps 30, 29, 28; frames 51-61 cut at 13.67-23.67, below every entry left, so
    /// nothing more goes and the target 17-28 answers 28, the tick-48 update: 0.48, changing.
    /// </summary>
    [Test]
    public void At_ARiseWhoseFurthestFrameBinds_HoldsItsCut()
    {
        ScenePropTrack track = SecondRise();

        for (int tick = 51; tick <= 62; tick++)
        {
            PoseAt(track, tick, null).Cycle.ShouldBe(0.48f, $"tick {tick}");
            track.Motion(tick, blend: true, ScheduleAt(track, tick), null).Changing.ShouldBeTrue($"changing, tick {tick}");
        }
    }

    /// <summary>
    /// **An update stamped below the latest cut, arriving after it, is held** (B879 review 10, Fable, Sonnet, the cavecrew
    /// reviewer): the no-reset fixture with the tick-77 update at animation time 20. By frame 75 the floor is 35; the
    /// latch at 77 flushes every entry newer than 20 (`AddToHead`, `interpolatedvar.h:707-718`) and is then the oldest, and
    /// no frame from 77 cuts above 16.67, so nothing prunes it. Targets 16-20 at 77-81 lie at or below it: 0.77. A floor
    /// taken as the maximum of each frame's kept floor (35) would drop it.
    /// </summary>
    [Test]
    public void At_ALateUpdateBelowTheLatestCut_IsHeld()
    {
        ScenePropTrack track = SecondRise(lateAt: 77);

        for (int tick = 77; tick <= 81; tick++)
        {
            PoseAt(track, tick, null).Cycle.ShouldBe(0.77f, $"tick {tick}");
        }
    }

    /// <summary>
    /// **A trimmed generation starts at its first kept entry's arrival, and that frame is a real cutting frame**, not a
    /// `ClearHistory` (B891, Fable): the no-reset fixture trimmed at 58 keeps every entry the engine's list still held
    /// there, from the one received at 48 (the B920 lead's review; `TrimBefore`'s tail alone kept from 50), so its
    /// generation starts at 48 — asserted — and the walk's bound includes the furthest-aiming frame. Its cut keeps only 30 of what the trim left (29 and 28 were dropped), and frames 51-75 then cut
    /// as untrimmed: 0.55 from 76 to 90, as the untrimmed history answers. Frame 50's cut alone drew 0.50.
    /// **What it cannot tell** (B891 review 11): the first kept frame holds one entry of the trimmed generation, and a
    /// prune needs four below its cut, so that frame's own prune removes nothing here and `frame &gt;= cleared` against
    /// `frame &gt; cleared` draws alike — and would on any fixture, because `CutBefore` asks every frame from the third
    /// newer arrival on, not from the walk's bound. That the replay includes its start frame's prune is pinned by
    /// <see cref="At_ARiseWhoseFurthestFrameBinds_HoldsItsCut"/>: starting the replay one frame later reddens it.
    /// </summary>
    [Test]
    public void At_ATrimmedGenerationWhoseFirstKeptFrameCuts_HoldsTheLaterFramesCut()
    {
        ScenePropTrack track = SecondRise();
        track.TrimBefore(58);

        track.Animation.GenerationArrival(76).ShouldBe(48);

        for (int tick = 76; tick <= 90; tick++)
        {
            PoseAt(track, tick, null).Cycle.ShouldBe(0.55f, $"tick {tick}");
        }
    }

    /// <summary>
    /// Changetimes 1-6 received at ticks 1-6, then two latches on tick 10: A stamped 10, B stamped 4 (the cavecrew
    /// reviewer's fixture, B891 review 11).
    /// </summary>
    private static InterpolatedHistory TwoLatchesOnOneTick()
    {
        InterpolatedHistory history = new(width: 1);

        for (int changeTime = 1; changeTime <= 6; changeTime++)
        {
            history.Add(changeTime, changeTime, [changeTime / 100f]);
        }

        history.Add(10, 10, [0.10f]);
        history.Add(4, 10, [0.04f]);

        return history;
    }

    /// <summary>
    /// **Each latch prunes on its own, in arrival order, after its own flush** (B891 review 11, the cavecrew reviewer):
    /// `NoteChanged` is `AddToHead` then `RemoveEntriesPreviousTo` (<c>interpolatedvar.h:649</c>, <c>:667</c>). By hand, cut
    /// 8 on tick 10: A makes the list 10, 6, 5, 4, 3, 2, 1 and its prune finds 6 first below the cut, `Truncate( i + 3 )`
    /// keeping 10, 6, 5, 4; B flushes every entry at or after 4 (<c>:707-718</c>), leaving B alone. The floor is 4. One
    /// prune over the frame's end list (1, 2, 3, B) kept 2, 3, B: 2. Both where the two latches land on the furthest-aiming
    /// frame itself (the replay) and on an earlier frame (the start before it).
    /// </summary>
    [Test]
    public void PrunedFloor_TwoLatchesOnOneTickTheSecondLate_PrunesAfterEachLatch()
    {
        InterpolatedHistory history = TwoLatchesOnOneTick();

        static double OnTen(int frame) => frame == 10 ? 8d : -100d;
        static double FromTen(int frame) => frame >= 10 ? 8d : -100d;

        history.PrunedFloor(
                (new object(), 0, -1), 10, 10, FixedCuts.Rule(OnTen, OnTen, _ => true), carried: null)
            .ShouldBe(4, "the latches on the furthest-aiming frame");
        history.PrunedFloor(
                (new object(), 0, -1), 11, 11, FixedCuts.Rule(FromTen, FromTen, _ => true), carried: null)
            .ShouldBe(4, "the latches on a frame before it");
    }

    /// <summary>
    /// **A frame on which the variable is neither listed nor latched prunes nothing** (B891 review 11, the `prunes` gate):
    /// a settled variable is skipped by `Interp_Interpolate` (<c>c_baseentity.cpp:879-880</c>), so `Interpolate`'s prune
    /// (<c>interpolatedvar.h:1057</c>) never runs for it. By hand: the cycle tick/100 stamped at its tick, 0-30, then
    /// nothing until 52. Frame 38 aims at 30, the head, and settles (<c>:832</c>), pruning at 26.67: the walk finds 26 first
    /// below, `Truncate( i + 3 )` keeping 30 down to 24. Frames 39-51 are unlisted and nothing arrives. The latch at 52
    /// changes the cycle and re-arms it; its cut, 14.67 under the risen delay, removes nothing; the target 18 lies below
    /// every entry, so the oldest answers: 24, 0.24, until frame 58 aims at 24. Pruning frames 39-51 anyway (frame 50
    /// cuts at 38.67) kept 28: 0.28.
    /// </summary>
    [Test]
    public void At_AfterASettledStretchWithNoLatch_HoldsTheSettleFramesCut()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(18),
        };

        for (int tick = 0; tick <= 60; tick++)
        {
            if (tick is > 30 and < 52)
            {
                continue;
            }

            track.Add(tick, new ScenePose { Cycle = tick / 100f }, appliedAt: 0, animationAppliedAt: tick);
        }

        for (int tick = 52; tick <= 57; tick++)
        {
            PoseAt(track, tick, null).Cycle.ShouldBe(0.24f, $"tick {tick}");
        }
    }

    /// <summary>
    /// The no-reset fixture, the cycle held at 0.55 for the updates at 53-55, ending in a late update at 77 stamped 36
    /// with 0.55. <paramref name="clientSide"/> makes the entity client-side-animated.
    /// </summary>
    /// <param name="clientSide">Whether the entity animates client-side.</param>
    /// <param name="controller">Whether the bone controller carries the same values instead of the cycle.</param>
    private static ScenePropTrack ClampedOntoAHeadOfItsValue(bool clientSide, bool controller = false)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(18),
            ClientSideAnimated = clientSide,
        };

        for (int tick = 0; tick <= 76; tick++)
        {
            float value = tick is >= 53 and <= 55 ? 0.55f : tick / 100f;

            track.Add(tick, Valued(value), appliedAt: 0, animationAppliedAt: tick - 20);
        }

        track.Add(77, Valued(0.55f), appliedAt: 0, animationAppliedAt: 36);

        return track;

        ScenePose Valued(float value) => controller ? new ScenePose { BoneControllers = [value] } : new ScenePose { Cycle = value };
    }

    /// <summary>
    /// **The controllers' floor decides as the cycle's does** (the B891 merge forward): the clamped fixture with the
    /// value on the bone controller (`m_iv_flEncodedController`, one engine variable,
    /// <c>c_baseanimating.cpp:887-897</c>) and the entity client-side-animated, so the cycle is never asked. By frame
    /// 75 the controller's list holds 35 and newer; the latch at 77 stamped 36 with 0.55 differs from the head and
    /// flushes 36 and newer: the list is 36, 35. **The per-frame client-side latch adds nothing here**:
    /// `UpdateClientSideAnimation` latches `LATCH_ANIMATION_VAR` only while `GetSequence() != -1`
    /// (`c_baseanimating.cpp:5140-5143`, the controller included, `:889`), which this fixture's sequence 0 passes, at
    /// `m_flAnimTime` (`c_baseentity.cpp:2808`). With no model `FrameAdvance` returns before restamping it
    /// (`c_baseanimating.cpp:5466-5468`, before `:5525`), so each frame's latch re-adds the update's own changetime
    /// with the same value, flushing the entry it replaces and adding itself (`interpolatedvar.h:704-721`). With
    /// sequence -1 nothing latches at all; the per-frame latch of an entity with a model is not modelled (B876's
    /// record). The target 16 lies below both, so `GetInterpolationInfo` answers the oldest with no `pNoMoreChanges`
    /// (<c>interpolatedvar.h:877-882</c>): listed, changing, where the clamped pair alone (35 and 36, both 0.55)
    /// reads settled.
    /// </summary>
    [Test]
    public void Motion_AControllerBelowEveryEntryClampedOntoAnEqualHead_IsChanging()
    {
        ScenePropTrack track = ClampedOntoAHeadOfItsValue(clientSide: true, controller: true);

        track.Motion(77, blend: true, ScheduleAt(track, 77), null).Changing.ShouldBeTrue();
        // The instrument for `BelowEveryEntry`'s argument names the controllers, listed (the review, item 5). The pose
        // parameters carry a floor above their target too since the B920 port's floors, but no latch re-armed them, so `Interp_Interpolate` skips them (`c_baseentity.cpp:879-880`) and they keep nothing listed.
        track.BelowEveryEntryListing(77, ScheduleAt(track, 77), null)
            .ShouldBe([("pose", false, true), ("controllers", true, false)]);
    }

    /// <summary>
    /// **Below every entry, the clause alone decides** (B891 review 11, item 4): by frame 75 the list holds 35 and newer
    /// (the no-reset fixture); the latch at 77, stamped 36 with 0.55, differs from the head (0.76), so it re-arms the
    /// cycle, and flushes 36 and newer (<c>interpolatedvar.h:707-718</c>): the list is 36, 35. The target 16 lies below
    /// both, so `GetInterpolationInfo` answers the oldest, 0.55, with no `pNoMoreChanges` (<c>:877-882</c>): listed,
    /// changing. The clamped pair is 35 and the head 36, both 0.55, with 34 at 0.55 behind them, so `Settled` alone
    /// would say settled; nothing else moves. On the plain route.
    /// </summary>
    [Test]
    public void Motion_ATargetBelowEveryEntryClampedOntoAnEqualHead_IsChanging()
    {
        ScenePropTrack track = ClampedOntoAHeadOfItsValue(clientSide: false);
        InterpolationSchedule schedule = ScheduleAt(track, 77);

        PoseAt(track, 77, null).Cycle.ShouldBe(0.55f);
        track.Motion(77, blend: true, schedule, null).Changing.ShouldBeTrue();
    }

    /// <summary>
    /// **A client-side-animated cycle is outside the settle test** (B891 review 11, item 3): `AddVar` puts an
    /// `EXCLUDE_AUTO_INTERPOLATE` variable past `m_nInterpolatedEntries` (<c>c_baseanimating.cpp:887</c>), the bound
    /// `Interp_Interpolate` loops to (<c>c_baseentity.cpp:875</c>). The fixture above with the entity client-side
    /// animated: the cycle below every entry is never interpolated, the origin and pose parameters are still, so the
    /// entity leaves the list. **The cycle drawn is the client's own** (corrected at the B891 merge forward; the first
    /// version read the wire's 0.55, B276): `PostDataUpdate` puts the client's cycle back over the networked one
    /// (`SetCycle( m_flOldCycle )`, `c_baseanimating.cpp:4689-4692`), from 0 at construction (`:746-747`). The track
    /// holds no model, and `FrameAdvance` returns before advancing anything without a studio header (`:5466-5468`), so
    /// the cycle stays at that 0, which is also the default, so the clock's start is asserted beside it (set only by
    /// the client clock) with no time played: drawn, not the wire's and not never set.
    /// </summary>
    [Test]
    public void Motion_AClientSideCycleBelowEveryEntry_IsSettled()
    {
        ScenePropTrack track = ClampedOntoAHeadOfItsValue(clientSide: true);
        InterpolationSchedule schedule = ScheduleAt(track, 77);
        ScenePose drawn = PoseAt(track, 77, null);

        drawn.Cycle.ShouldBe(0f);
        drawn.ClockStart.ShouldNotBe(ClientClockStart.None, "the client's clock drew it");
        drawn.PlayedSeconds.ShouldBe(0d, "no model: nothing advanced");
        track.Motion(77, blend: true, schedule, null).Changing.ShouldBeFalse();
    }

    /// <summary>
    /// A track under the constant default delay (8 ticks), the origin still at simulation time 0, no pose parameters, and
    /// the cycle latched tick/100 every tick 0-30 at its own tick, then nothing. <paramref name="clientSide"/> makes the
    /// entity client-side-animated.
    /// </summary>
    private static ScenePropTrack CycleStillMovingAtTheHead(bool clientSide)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { ClientSideAnimated = clientSide };

        for (int tick = 0; tick <= 30; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f }, appliedAt: 0, animationAppliedAt: tick);
        }

        return track;
    }

    /// <summary>
    /// **A client-side-animated cycle never keeps the entity listed, with or without a rise** (B891 review 12, two reviewers):
    /// `Interp_Interpolate` loops to `m_nInterpolatedEntries` (<c>c_baseentity.cpp:875</c>) and `AddVar` puts an
    /// `EXCLUDE_AUTO_INTERPOLATE` variable past it (<c>c_baseentity.cpp:6405-6413</c>, flag set at
    /// <c>c_baseanimating.cpp:893-894</c>), so the cycle's `Interpolate` never runs and its history says nothing about
    /// `bNoMoreChanges`. By hand at tick 37: no rise, so no floor and no hold; the target is 29. The origin's every latch
    /// is stamped 0 and flushes the one before (`AddToHead`, <c>interpolatedvar.h:707-718</c>), one entry, the target past
    /// it: settled (<c>:832</c>). The pose parameters share the cycle's latches (29, 30 the head, 28), all equal: settled
    /// (<c>:865-870</c>). The cycle's pair is the same, 0.29 to 0.30, unequal: not settled. So the engine's
    /// `bNoMoreChanges` is true for the client-side entity, which leaves the list, and false for its control, the same
    /// track server-animated. **Why the cycle stops latching at 30**: while latches keep coming every tick, the pose
    /// parameters' `newer` is never the head and they never settle either, client-side or not.
    /// </summary>
    [Test]
    public void Motion_AClientSideCycleStillMovingWithNoRise_IsSettledAndItsServerSideControlIsChanging()
    {
        ScenePropTrack clientSide = CycleStillMovingAtTheHead(clientSide: true);
        ScenePropTrack serverSide = CycleStillMovingAtTheHead(clientSide: false);

        clientSide.Motion(37, blend: true, ScheduleAt(clientSide, 37), null).Changing.ShouldBeFalse("client-side");
        serverSide.Motion(37, blend: true, ScheduleAt(serverSide, 37), null).Changing.ShouldBeTrue("server-side control");
    }

    /// <summary>
    /// Updates at ticks 0-10, 20 and 30 under <see cref="AnchoredRiseConformanceTests.TwoRises"/> (8 ticks through 50, 34
    /// from 51). <paramref name="changing"/> picks the variable that changes at 0-10 (value = tick) and holds at 20 and 30,
    /// while the one beside it changes at 20 and 30 only: X and yaw for the origin, yaw and X for the angles, each at
    /// simulation time = tick; for the cycle, tick/100 at animation time = tick, then 0.10 at 20 and 30, the origin still.
    /// </summary>
    private static ScenePropTrack SettledBeforeTheRise(string changing)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(18),
        };

        foreach (int tick in (int[])[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 20, 30])
        {
            float early = tick > 10 ? 10 : tick;
            float late = tick > 10 ? tick : 0;
            ScenePose pose = changing switch
            {
                "origin" => new ScenePose { X = early, Yaw = late },
                "angles" => new ScenePose { X = late, Yaw = early },
                _ => new ScenePose { Cycle = early / 100f },
            };

            bool simulated = changing != "cycle";
            track.Add(tick, pose, appliedAt: simulated ? tick : 0, animationAppliedAt: simulated ? 0 : tick);
        }

        return track;
    }

    /// <summary>
    /// **A variable that settled before the rise is held, and a held variable does not keep the entity listed** (B891
    /// review 12, Fable's fixtures): `CheckCLInterpChanged` only sets each variable's amount (<c>c_baseentity.cpp:6443-6465</c>)
    /// and `Interp_Interpolate` skips one whose `m_bNeedsToInterpolate` its settle frame cleared (<c>:879-887</c>); a latch
    /// re-arms only the variables it changed (<c>:2828-2829</c>). By hand, origin case: X last changes at 10, so frame 18
    /// (target 10, past the head) settles it; the latches at 20 and 30 change only yaw. Yaw settles at frame 38. At 51 (delay
    /// 34, target 17) neither is interpolated, the cycle and pose parameters (one entry at 0 each) settled long before:
    /// `bNoMoreChanges`, not changing. Asking the origin's history at its held changetime 10 instead finds the pair 10, 20
    /// with 20 not the head (30), no `pNoMoreChanges` (<c>interpolatedvar.h:865</c>): changing. The angles case is the
    /// mirror; the cycle's changes at 10 with its animation time advancing at 20 and 30 on the same value.
    /// </summary>
    /// <param name="changing">Which held variable the fixture is built around.</param>
    [TestCase("origin")]
    [TestCase("angles")]
    [TestCase("cycle")]
    public void Motion_AVariableSettledBeforeTheRiseWithLaterLatchesLeavingIt_IsHeldAndSettled(string changing)
    {
        ScenePropTrack track = SettledBeforeTheRise(changing);

        track.Motion(51, blend: true, ScheduleAt(track, 51), null).Changing.ShouldBeFalse();
    }

    /// <summary>
    /// **The angles and the pose parameters floor as the cycle does** (B891 review 11, item 5): the no-reset fixture with
    /// the yaw tick and the simulation time t − 20, the origin still, and one pose parameter tick/100 — so each is its own
    /// engine variable with the cycle's changetimes. From 76 each answers the entry stamped 35: yaw 55, pose 0.55. The
    /// origin never moves, so naming the angles by the origin's components finds no change since the first entry and
    /// holds instead; a pose-parameter variable naming no component does the same.
    /// </summary>
    [Test]
    public void At_ASecondRiseWithNoReset_HoldsTheAnglesAndPoseParametersAtTheLaterFramesCut()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(18),
        };

        for (int tick = 0; tick <= 90; tick++)
        {
            ScenePose pose = new() { Cycle = tick / 100f, Yaw = tick, PoseParameters = [tick / 100f] };

            track.Add(tick, pose, appliedAt: tick - 20, animationAppliedAt: tick - 20);
        }

        for (int tick = 76; tick <= 90; tick++)
        {
            ScenePose at = PoseAt(track, tick, null);

            at.Yaw.ShouldBe(55f, 1e-3f, $"yaw, tick {tick}");
            at.PoseParameters[0].ShouldBe(0.55f, 1e-6f, $"pose, tick {tick}");
        }
    }

    /// <summary>
    /// **The controllers' pruned floor leaves no third sample** (B891 review round 5, item 12): the no-reset fixture
    /// with one declared controller, 0 through tick 55 and 1 after, at animation time t − 20. Frame 75 kept 37, 36, 35
    /// and no later frame's cut reaches 35 (at most 32.17 by 96.5), so at 96.5 the target 35.5 pairs 35 (0) with 36
    /// (1), and 34 is gone: `Truncate( i + 3 )` left no valid `oldestindex` (`interpolatedvar.h:782-795`, `:851`), so
    /// the blend is linear, 0.5. The stored 34 as a third sample would bend it (`_Interpolate_Hermite`, `:1420-1458`).
    /// </summary>
    [Test]
    public void At_AControllerPairedOnItsPrunedFloor_BlendsLinearly()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(18),
        };

        track.Add(0, new ScenePose { BoneControllers = [0f] }, appliedAt: 0, animationAppliedAt: -20);
        // `STUDIO_X`, a translation controller: no wrap.
        ModelFacts facts = new([], StaticProp: false, SequenceLoops: null)
        {
            BoneControllers = [new ModelBoneController(1, 0f, 1f, 0)],
        };
        track.OnNewModel(facts, at: 0);

        for (int tick = 1; tick <= 100; tick++)
        {
            ScenePose pose = new() { BoneControllers = [tick <= 55 ? 0f : 1f] };
            track.Add(tick, pose, appliedAt: 0, animationAppliedAt: tick - 20);
        }

        PoseAt(track, 96.5d, null).BoneControllers[0].ShouldBe(0.5f, 1e-6f);
    }
}
