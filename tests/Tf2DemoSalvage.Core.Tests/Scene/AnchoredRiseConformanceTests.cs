using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A delay rise (B860) over a cycle history the engine reset where no bone setup saw it (B878): the rise's held target and
/// pruned floor are the engine's list's, not the stored history's (B879).
/// </summary>
/// <remarks>
/// **The engine prunes whichever list the variable holds** — `RemoveEntriesPreviousTo( currentTime − amount −
/// EXTRA_INTERPOLATION_HISTORY_STORED )` at `Interpolate` (`interpolatedvar.h:1057`) and at a latch (`:667`), keeping the
/// first entry older than the cut and two more — and after an unseen `Reset()` that list is three entries at the reset's
/// ARRIVAL holding the value just received (`:740-751`, the seed `:746`), then the later latches. A latch re-arms the
/// variable when it differs from the list's HEAD (`NoteChanged`, `:636`). A target older than everything kept answers
/// the oldest kept (`:877-882`). Fixture: a cycle updated every tick, its animation time the tick unless a test says
/// otherwise; the delay rising from 8 to 34 ticks at 50 (<see cref="InterpolationRiseConformanceTests.RiseAtFifty"/>).
/// The `null` setup each test sets beside is the stored history's own reading (no view), the control; it is not what an
/// engine client that saw every update draws, because these tracks are built by hand and store no reset of their own.
/// </remarks>
public sealed class AnchoredRiseConformanceTests
{
    private static readonly BoneSetup SeenAtTen = new(10, 0, null);

    /// <summary>
    /// Updates every tick from <paramref name="first"/> to <paramref name="last"/>, cycle tick/100, parity 1 from
    /// <paramref name="startsAt"/>.
    /// </summary>
    private static ScenePropTrack Cycling(int last, int startsAt, int lead = 0, int first = 0)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = first; tick <= last; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= startsAt ? 1 : 0 },
                appliedAt: tick, animationAppliedAt: tick + lead);
        }

        return track;
    }

    private static float CycleAt(ScenePropTrack track, double tick, BoneSetup? setup) =>
        track.At(tick, track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick)), setup)!.Value.Cycle;

    /// <summary>
    /// **A kept reset just inside the tail the last old-delay frame cut**: parity starts at 37; the view, last set up at
    /// 10 with parity 0, sets up again at 40 — by then every update from 37 had reset (each differed from 0), so the reset
    /// it keeps is 40's, and from 40 the parity it stored matches and nothing resets again. The frame at 50 (old delay,
    /// target 42) cut at 38.67: the stored history keeps 38, 37 and 36; the engine's list holds nothing older than the
    /// reset at 40, so it keeps all of it. At 55 the new delay aims at 21: the engine answers its oldest, the reset, 0.40.
    /// </summary>
    [Test]
    public void At_ARiseAfterAKeptResetInsideTheKeptTail_HoldsTheReset()
    {
        ScenePropTrack track = Cycling(last: 60, startsAt: 37);

        CycleAt(track, 55, new BoneSetup(40, 1, 40)).ShouldBe(0.40f);
        CycleAt(track, 55, null).ShouldBe(0.36f, "the control: no view, the stored floor");
    }

    /// <summary>
    /// **A kept reset older than the cut leaves the same three latches** (B879 review 1, Fable): parity starts at 30 and the
    /// view keeps the reset at 30. The frame at 50 cut at 38.67, keeping 38, 37 and 36 of the engine's list as of the
    /// stored history: the floor lands INSIDE the engine's list, at 36, and the engine answers 0.36.
    /// </summary>
    [Test]
    public void At_ARiseAfterAKeptResetOlderThanTheCut_FloorsAtTheSameLatch()
    {
        ScenePropTrack track = Cycling(last: 60, startsAt: 30);

        CycleAt(track, 55, new BoneSetup(30, 1, 30)).ShouldBe(0.36f);
    }

    /// <summary>
    /// **A latch after the reset that repeats an older value re-arms against the reset's seed** (B879 review 1, Sonnet):
    /// cycle t/100 to 20; 0.20 again at 25 (latches); at 30 parity 1 and cycle 0.50 with the animation time unchanged, so
    /// `Reset()` seeds 0.50; at 31 0.20 latches. `NoteChanged` compares with the list's head — the seed — so 0.20 differs
    /// and re-arms (`interpolatedvar.h:636`); the frame at 39 aims at 31, past the head, and settles on 0.20, held through
    /// the rise. The stored history saw 0.20 repeat 20's and calls the last change 20, a value the engine's list never
    /// holds after the reset; reading it so held the seed, 0.50. With the view's setup at 30 having kept that reset, the
    /// engine answers 0.20 at 55.
    /// </summary>
    [Test]
    public void At_ARiseAfterALatchThatRepeatsAnOlderValueAfterTheReset_HoldsThatLatch()
    {
        ScenePropTrack track = Cycling(last: 20, startsAt: int.MaxValue);
        track.Add(25, new ScenePose { Cycle = 0.20f }, appliedAt: 25, animationAppliedAt: 25);
        track.Add(30, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 30, animationAppliedAt: 25);
        track.Add(31, new ScenePose { Cycle = 0.20f, NewSequenceParity = 1 }, appliedAt: 31, animationAppliedAt: 31);

        CycleAt(track, 55, new BoneSetup(30, 1, 30)).ShouldBe(0.20f);
    }

    /// <summary>
    /// **A kept reset after the rise** (B879 review 2, Sonnet): parity starts at 52, after the rise at 50; the view kept the
    /// reset at 55. The engine's list is the reset at 55 (0.55) and any latch after it; at 60 the target, 26, is below the
    /// reset, which it holds — whether or not latches follow (to 60, or none after 55).
    /// </summary>
    [Test]
    public void At_AKeptResetAfterTheRise_HoldsTheReset()
    {
        CycleAt(Cycling(last: 60, startsAt: 52), 60, new BoneSetup(55, 1, 55)).ShouldBe(0.55f);
        CycleAt(Cycling(last: 55, startsAt: 52), 60, new BoneSetup(55, 1, 55)).ShouldBe(0.55f, "no latch after the reset");
    }

    /// <summary>
    /// **The same, back to a value the stored history held one tick before** (B879 review 1, Fable): cycle t/100 to 30; at
    /// 33 parity 1 and cycle 0.50 with the animation time unchanged (seed 0.50, the view keeps it); at 34 0.30 latches,
    /// differing from the seed, so it re-arms; the frame at 42 aims at 34 and settles on 0.30. The engine answers 0.30 at
    /// 55; the stored history calls the last change 30 and held the seed.
    /// </summary>
    [Test]
    public void At_ARiseAfterALatchBackToTheValueBeforeARestatedReset_HoldsThatLatch()
    {
        ScenePropTrack track = Cycling(last: 30, startsAt: int.MaxValue);
        track.Add(33, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 33, animationAppliedAt: 30);
        track.Add(34, new ScenePose { Cycle = 0.30f, NewSequenceParity = 1 }, appliedAt: 34, animationAppliedAt: 34);

        CycleAt(track, 55, new BoneSetup(33, 1, 33)).ShouldBe(0.30f);
    }

    /// <summary>
    /// **The reset's entries carry the arrival, a latch its animation time** (B879 review 1, the cavecrew reviewer): the
    /// animation time leads the tick by 10, parity starts at 35, the view keeps the reset at 35. The engine's list is the
    /// reset at 35 (arrival) then latches from changetime 46; the frame at 50 cut at 38.67 and kept the reset's three, so a
    /// target of 21 answers the reset, 0.35. The stored history's floor sits at a changetime above the reset, which clamped
    /// the target past it and blended toward the first latch.
    /// </summary>
    [Test]
    public void At_ARiseAfterAKeptResetWithAnAnimationTimeAhead_HoldsTheReset()
    {
        ScenePropTrack track = Cycling(last: 60, startsAt: 35, lead: 10);

        CycleAt(track, 55, new BoneSetup(35, 1, 35)).ShouldBe(0.35f);
    }

    /// <summary>
    /// **A reset the stored history ran itself answers as the engine's list** (B879 review 3, Sonnet and Fable): the same
    /// fixture as <see cref="At_ARiseAfterAKeptResetWithAnAnimationTimeAhead_HoldsTheReset"/>, with the timeline's own
    /// `SequenceRestarted` at 35 after the update, as `DemoTimeline` stores a seen parity change. The stored generation is
    /// the engine's (three entries at the arrival, then the latches), so the copy is skipped and the answer is the same 0.35.
    /// </summary>
    [Test]
    public void At_ARiseAfterAStoredResetTheViewKept_HoldsTheReset()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 60; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= 35 ? 1 : 0 },
                appliedAt: tick, animationAppliedAt: tick + 10);

            if (tick == 35)
            {
                track.SequenceRestarted(35);
            }
        }

        CycleAt(track, 55, new BoneSetup(35, 1, 35)).ShouldBe(0.35f);
    }

    /// <summary>
    /// **The skip and the copy draw the same through a reset after the rise with latches after it** (B879 review 7, the
    /// cavecrew reviewer against Sonnet): parity starts at 52, after the rise at 50, the view keeping that reset; latches
    /// follow every tick to 70, the animation time leading by <paramref name="lead"/>. One track stores the timeline's own
    /// `SequenceRestarted` at 52 (so `AnchoredCopy` skips and the stored walk answers); its twin stores none (so the copy
    /// answers). Every tick from 52 to 70 must agree.
    /// </summary>
    /// <param name="lead">Ticks the animation time leads the arrival.</param>
    [TestCase(-20)]
    [TestCase(-5)]
    [TestCase(0)]
    [TestCase(2)]
    [TestCase(10)]
    public void At_AResetAfterTheRiseWithLatchesAfter_SkipAndCopyAgree(int lead)
    {
        ScenePropTrack stored = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack copied = Cycling(last: 70, startsAt: 52, lead: lead);

        for (int tick = 0; tick <= 70; tick++)
        {
            stored.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= 52 ? 1 : 0 },
                appliedAt: tick, animationAppliedAt: tick + lead);

            if (tick == 52)
            {
                stored.SequenceRestarted(52);
            }
        }

        BoneSetup kept = new(52, 1, 52);

        for (int tick = 52; tick <= 70; tick++)
        {
            CycleAt(stored, tick, kept).ShouldBe(CycleAt(copied, tick, kept), $"tick {tick}");
        }
    }

    /// <summary>
    /// **The skip and the copy settle alike after a reset after the rise** (B879 review 7, Fable's predicted difference):
    /// parity starts at 52, after the rise at 50, with no latch after it; the view kept the reset. The engine's list is
    /// the reset's three at 52 and the risen target lies below every entry, so `Interpolate` sets no `pNoMoreChanges`
    /// (`interpolatedvar.h:877-882`). Fable read the stored walk's `LastListedTarget` as reaching frame 50 and reporting the
    /// cycle settled; measured through `Motion`, the stored-reset track (skip), its twin with none (copy) and no view all
    /// report it changing at every tick 52-88, with or without that walk bounded at the reset. Pinned here.
    /// </summary>
    [Test]
    public void Motion_AResetAfterTheRiseWithNoLatchAfter_SettlesAsTheEngine()
    {
        // The origin's simulation time held at 0, so its history holds one entry and settles: only the cycle decides.
        ScenePropTrack stored = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack copied = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 55; tick++)
        {
            ScenePose pose = new() { Cycle = tick / 100f, NewSequenceParity = tick >= 52 ? 1 : 0 };
            stored.Add(tick, pose, appliedAt: 0, animationAppliedAt: tick);
            copied.Add(tick, pose, appliedAt: 0, animationAppliedAt: tick);

            if (tick == 52)
            {
                stored.SequenceRestarted(52);
            }
        }

        BoneSetup kept = new(52, 1, 52);

        for (int tick = 52; tick <= 88; tick++)
        {
            InterpolationSchedule schedule = stored.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

            stored.Motion(tick, blend: true, schedule, kept).Changing
                .ShouldBe(copied.Motion(tick, blend: true, schedule, kept).Changing, $"tick {tick}");
        }

        stored.Motion(55, blend: true, stored.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(55)), kept).Changing
            .ShouldBeTrue("the engine's target lies below every entry of the reset's list");
    }

    /// <summary>
    /// **A track's first update is a generation start, not a reset** (B879 review 3, Fable): updates from 35 only, the
    /// animation time 2 ahead, the view keeping the reset at 35. The engine's list is the reset's three at 35 (0.35), then
    /// latches from changetime 38; the frame at 50 cut at 38.67 and kept 38 and the reset, so the target 21 holds 0.35.
    /// The stored first entry sits at changetime 37, so reading the stored history as the engine's floors at 37 and blends
    /// toward 38: about 0.3567.
    /// </summary>
    [Test]
    public void At_ARiseAfterAResetAtTheTracksFirstUpdate_HoldsTheReset()
    {
        CycleAt(Cycling(last: 60, startsAt: 35, lead: 2, first: 35), 55, new BoneSetup(35, 1, 35)).ShouldBe(0.35f);
    }

    /// <summary>
    /// **A view with no setup since the parity changed resets on every update** (B878): from the setup at 10, every update
    /// from 37 differs from its parity, so the engine's list after 55's update is only that update's reset. At 55, under
    /// the risen delay, it answers 0.55 — whatever floor the stored history keeps.
    /// </summary>
    [Test]
    public void At_ARiseWithEveryUpdateUnseen_HoldsTheNewestReset()
    {
        ScenePropTrack track = Cycling(last: 60, startsAt: 37);

        CycleAt(track, 55, SeenAtTen).ShouldBe(0.55f);
    }

    /// <summary>
    /// **A reset from an update that latched nothing, with no latch after it**: updates to 40; at 45 an update states
    /// parity 1 and cycle 0.50 with the animation time unchanged, so no entry latches but `Reset()` seeds 0.50
    /// (`interpolatedvar.h:746`). The engine's variable is armed and unsettled, reading the oldest of the reset's three:
    /// 0.50 at 55; the stored history, settled at 40, holds 0.40 (the control).
    /// </summary>
    [Test]
    public void At_ARiseAfterAResetThatLatchedNothing_HoldsTheResetsSeed()
    {
        ScenePropTrack track = Cycling(last: 40, startsAt: int.MaxValue);
        track.Add(45, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 45, animationAppliedAt: 40);

        CycleAt(track, 55, SeenAtTen).ShouldBe(0.50f);
        CycleAt(track, 55, null).ShouldBe(0.40f, "the control: no view, held where it settled");
    }
}
