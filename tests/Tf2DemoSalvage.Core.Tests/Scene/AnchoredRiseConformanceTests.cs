using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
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
    /// **A clock set back reads the kept reset's list as a delay rise does** (the B891 merge forward; B897, B880
    /// review 11): the next test's fixture with the delay a constant 8 and, in place of its rise at 50, the packet at
    /// 50 setting the client clock 26 ticks back (server 24, past the drift limit of 10, a slam). Frame 49 aimed at
    /// 41; frame 55 aims at 55 − 8 − 26 = 21, the rise's target, below what frame 49 reached — so the reach is open on
    /// the engine's clock, the target less the lag, and the cycle's held target is read off the engine's list: 0.20,
    /// the latch at 31 that re-armed against the reset's seed and settled at frame 39. Reading the stored history
    /// instead holds the seed, 0.50.
    /// The ramp is t/200 so that no entry before the reset reads 0.20 but the one at 25 the latch repeats; the repeat
    /// is the case: the latch at 31 returns to a value the stored history held before the reset (review of the merge
    /// forward, item 9).
    /// </summary>
    [Test]
    public void At_AClockSetBackAfterALatchThatRepeatsAnOlderValueAfterTheReset_HoldsThatLatch()
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Note(50, 24);
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], 0.015d),
            Clock = clock,
        };

        for (int tick = 0; tick <= 20; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 200f }, appliedAt: tick, animationAppliedAt: tick);
        }

        track.Add(25, new ScenePose { Cycle = 0.20f }, appliedAt: 25, animationAppliedAt: 25);
        track.Add(30, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 30, animationAppliedAt: 25);
        track.Add(31, new ScenePose { Cycle = 0.20f, NewSequenceParity = 1 }, appliedAt: 31, animationAppliedAt: 31);

        CycleAt(track, 55, new BoneSetup(30, 1, 30)).ShouldBe(0.20f);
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

    /// <summary>The grid of B879 review 8: resets at, just after and late after the rise; dense and sparse latches; leads.</summary>
    private static IEnumerable<TestCaseData> ResetsAfterTheRise()
    {
        foreach (int resetAt in new[] { 51, 52, 60, 70 })
        {
            foreach (int stride in new[] { 1, 5 })
            {
                foreach (int lead in new[] { -20, 0, 10 })
                {
                    yield return new TestCaseData(resetAt, stride, lead);
                }
            }
        }
    }

    /// <summary>
    /// A track updated at every <paramref name="stride"/>th tick and at <paramref name="resetAt"/>, to 85, cycle tick/100,
    /// parity 1 from the reset; the origin's simulation time held at 0 so only the cycle decides `Motion`.
    /// </summary>
    private static ScenePropTrack Updated(int resetAt, int stride, int lead, bool storesTheReset)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 85; tick++)
        {
            if (tick % stride != 0 && tick != resetAt)
            {
                continue;
            }

            track.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= resetAt ? 1 : 0 },
                appliedAt: 0, animationAppliedAt: tick + lead);

            if (storesTheReset && tick == resetAt)
            {
                track.SequenceRestarted(resetAt);
            }
        }

        return track;
    }

    /// <summary>
    /// **The skip, the copy and the engine's own client agree through a reset after the rise** (B879 reviews 7-8: the
    /// cavecrew reviewer, Sonnet and Fable disagreed on whether the stored walk, whose `LastListedTarget` reaches frames
    /// before the reset, draws or settles otherwise). One track stores the timeline's own `SequenceRestarted` at the reset,
    /// so `AnchoredCopy` answers null — asserted — and the stored walk answers for the view that kept that reset; its twin
    /// stores none, so the copy is built — asserted — and answers; and the stored track with no view is the client that saw
    /// every update. From the reset to 75, the end of the rise's reach, every tick's drawn cycle and `Motion`'s answer
    /// agree across the three.
    /// </summary>
    /// <param name="resetAt">The tick the parity changes.</param>
    /// <param name="stride">Ticks between updates.</param>
    /// <param name="lead">Ticks the animation time leads the arrival.</param>
    [TestCaseSource(nameof(ResetsAfterTheRise))]
    public void At_AResetAfterTheRise_SkipCopyAndNoViewAgree(int resetAt, int stride, int lead)
    {
        ScenePropTrack stored = Updated(resetAt, stride, lead, storesTheReset: true);
        ScenePropTrack copied = Updated(resetAt, stride, lead, storesTheReset: false);
        BoneSetup kept = new(resetAt, 1, resetAt);
        float[] seed = [resetAt / 100f, 0f];

        stored.Animation.AnchoredCopy(stored.Animation.AnchorAt(resetAt, seed)!.Value, 75).ShouldBeNull("the skip is taken");
        copied.Animation.AnchoredCopy(copied.Animation.AnchorAt(resetAt, seed)!.Value, 75).ShouldNotBeNull("the copy is built");

        for (int tick = resetAt; tick <= 75; tick++)
        {
            InterpolationSchedule schedule = stored.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));
            float skip = CycleAt(stored, tick, kept);

            CycleAt(copied, tick, kept).ShouldBe(skip, $"copy, tick {tick}");
            CycleAt(stored, tick, null).ShouldBe(skip, $"no view, tick {tick}");

            bool changing = stored.Motion(tick, blend: true, schedule, kept).Changing;
            copied.Motion(tick, blend: true, schedule, kept).Changing.ShouldBe(changing, $"copy settles, tick {tick}");
            stored.Motion(tick, blend: true, schedule, null).Changing.ShouldBe(changing, $"no view settles, tick {tick}");
        }
    }

    /// <summary>
    /// **A reset after the rise, with nothing after it, stays unsettled through every route** (B879 review 8, Fable's
    /// fixture): origin held; the animation time 0 to 49, then 50 for 50-52 — the cycle latches at 0 and 50 and the pose
    /// history settles; the parity changes at 52 with no latch. The engine's list after the reset is its three at 52 and
    /// the risen target lies below every entry, so nothing settles (`interpolatedvar.h:877-882`). A walk that reached
    /// frame 50 across the reset clamped the target up to 52 and settled the skip and no view, where the copy did not.
    /// </summary>
    [Test]
    public void Motion_AResetAfterTheRiseAfterASteppedAnimationTime_StaysUnsettledThroughEveryRoute()
    {
        ScenePropTrack stored = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack copied = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 52; tick++)
        {
            ScenePose pose = new() { Cycle = tick / 100f, NewSequenceParity = tick >= 52 ? 1 : 0 };
            int animated = tick < 50 ? 0 : 50;
            stored.Add(tick, pose, appliedAt: 0, animationAppliedAt: animated);
            copied.Add(tick, pose, appliedAt: 0, animationAppliedAt: animated);

            if (tick == 52)
            {
                stored.SequenceRestarted(52);
            }
        }

        BoneSetup kept = new(52, 1, 52);

        for (int tick = 52; tick <= 75; tick++)
        {
            InterpolationSchedule schedule = stored.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

            copied.Motion(tick, blend: true, schedule, kept).Changing.ShouldBeTrue($"copy, tick {tick}");
            stored.Motion(tick, blend: true, schedule, kept).Changing.ShouldBeTrue($"skip, tick {tick}");
            stored.Motion(tick, blend: true, schedule, null).Changing.ShouldBeTrue($"no view, tick {tick}");
        }
    }

    /// <summary>A delay of 8 until 50, then 34 (ratio 10), then the ratio <paramref name="ratio"/> from 75.</summary>
    internal static InterpolationSchedule TwoRises(int ratio)
    {
        static ServerConVars Ratio(int value)
        {
            ServerConVars vars = new();
            string text = value.ToString(System.Globalization.CultureInfo.InvariantCulture);
            vars.Apply(new SetConVarMessage(
            [
                new KeyValuePair<string, string>("sv_client_min_interp_ratio", text),
                new KeyValuePair<string, string>("sv_client_max_interp_ratio", text),
            ]));
            return vars;
        }

        return InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [(50, Ratio(10)), (75, Ratio(ratio))], 0.015d);
    }

    /// <summary>
    /// **A second rise inside the first's window draws the engine's cut** (B879 review 8, Fable's fixture): a reset at 52
    /// kept by the view, latches every tick to 90 with the animation time 20 behind, the delay rising again at 75. The
    /// engine, by hand: frame 75 runs under delay 34 and cuts at 37.67, keeping changetimes 37, 36, 35; from 76 the target
    /// lies below all of them, so it holds 35 — the tick-55 latch, 0.55. A walk across the reset let frame 50's cut set the
    /// floor at 33 and drew 0.53, on the skip and on no view alike (B860's walk); the copy drew 0.55.
    /// </summary>
    /// <param name="ratio">The second rise's interp ratio.</param>
    /// <param name="through">The last tick the hand reading covers.</param>
    [TestCase(18, 90)]
    [TestCase(14, 81)]
    public void At_ASecondRiseInsideTheFirstsWindow_HoldsTheEnginesCut(int ratio, int through)
    {
        ScenePropTrack stored = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = TwoRises(ratio) };
        ScenePropTrack copied = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = TwoRises(ratio) };

        for (int tick = 0; tick <= 90; tick++)
        {
            ScenePose pose = new() { Cycle = tick / 100f, NewSequenceParity = tick >= 52 ? 1 : 0 };
            stored.Add(tick, pose, appliedAt: tick, animationAppliedAt: tick - 20);
            copied.Add(tick, pose, appliedAt: tick, animationAppliedAt: tick - 20);

            if (tick == 52)
            {
                stored.SequenceRestarted(52);
            }
        }

        BoneSetup kept = new(52, 1, 52);

        for (int tick = 76; tick <= through; tick++)
        {
            CycleAt(copied, tick, kept).ShouldBe(0.55f, $"copy, tick {tick}");
            CycleAt(stored, tick, kept).ShouldBe(0.55f, $"skip, tick {tick}");
            CycleAt(stored, tick, null).ShouldBe(0.55f, $"no view, tick {tick}");
        }
    }

    /// <summary>
    /// **No latch after a reset after the rise: unsettled, as the engine** (B879 review 7, Fable's predicted difference;
    /// review 8 made it a real no-latch case). Updates every tick to 52, the parity changing at 52, nothing after; the view
    /// kept the reset. The engine's list is the reset's three at 52 and the risen target lies below every entry, so
    /// `Interpolate` sets no `pNoMoreChanges` (`interpolatedvar.h:877-882`): the skip, the copy and no view all report the
    /// cycle changing at every tick 52-75, the rise's reach.
    /// </summary>
    [Test]
    public void Motion_AResetAfterTheRiseWithNoLatchAfter_StaysUnsettledAsTheEngine()
    {
        ScenePropTrack stored = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };
        ScenePropTrack copied = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 52; tick++)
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

        for (int tick = 52; tick <= 75; tick++)
        {
            InterpolationSchedule schedule = stored.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

            stored.Motion(tick, blend: true, schedule, kept).Changing.ShouldBeTrue($"skip, tick {tick}");
            copied.Motion(tick, blend: true, schedule, kept).Changing.ShouldBeTrue($"copy, tick {tick}");
            stored.Motion(tick, blend: true, schedule, null).Changing.ShouldBeTrue($"no view, tick {tick}");
        }
    }

    /// <summary>
    /// **A reset at the head's value arms nothing** (B891 review 13, Sonnet F1): `Reset()` is `ClearHistory` and three
    /// `AddToHead`s with no `NoteChanged` (`interpolatedvar.h:740-752`), and only a `NoteChanged` returning true sets
    /// `m_bNeedsToInterpolate` (`c_baseentity.cpp:2828-2829`); the update's own latch runs first, in `BaseClass::
    /// PostDataUpdate`, before `m_iv_flCycle.Reset()` (`c_baseanimating.cpp:4686`, `:4747`), and compares with the head
    /// before the reset. Fixture: every variable 0 at updates 0-20 (the animation and simulation times the tick), none
    /// 21-54, then one at 55 with the parity changed, which the view (set up at 10, parity 0) did not see; the delay rises
    /// 8 → 34 at 50. Every variable settled at frame 29, once its target passed the head at 20 (`interpolatedvar.h:865`);
    /// the latch at 55 met a head of 0 and armed nothing, and the reset armed nothing, so at 56 the engine holds every
    /// variable off the frame and the entity is not interpolating — on the copy route (the view) and with no view. (Latching
    /// every tick cannot show it: the pair's newer is then never the head, and nothing settles.)
    /// </summary>
    [Test]
    public void Motion_AnUnseenResetAtTheHeadsValueInsideTheRise_IsSettled()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        foreach (int tick in Enumerable.Range(0, 21).Append(55))
        {
            track.Add(tick, new ScenePose { NewSequenceParity = tick >= 55 ? 1 : 0 }, appliedAt: tick, animationAppliedAt: tick);
        }

        InterpolationSchedule schedule = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(56));

        track.Motion(56, blend: true, schedule, SeenAtTen).Changing.ShouldBeFalse("the copy: the reset armed nothing");
        track.Motion(56, blend: true, schedule, null).Changing.ShouldBeFalse("no view");
    }

    /// <summary>
    /// **A latch after the reset at its own tick compares with the reset's seed** (B891 review 14; Fable, the cavecrew
    /// reviewer): the cycle 0.20 latched at 0-20 and settled; at 55, update A restates (no new animation time) with a parity
    /// change and the cycle 0.50, so `Reset()` seeds 0.50 (`interpolatedvar.h:740-752`); update B, also at 55, latches 0.50
    /// with a new animation time, and `NoteChanged` compares it with the head, the seed (`:633-649`): equal, nothing armed.
    /// (B resets again — the parity still differs from the setup's — leaving three 0.50s.) The view set up at 10 kept
    /// neither reset. So at 56 the cycle is off the list; the source history's latch at 55, compared with 0.20, read armed.
    /// </summary>
    [Test]
    public void Motion_ALatchAfterAnUnseenResetAtItsTick_ArmsNothing()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        // The control: the same two updates the other way round. A's latch comes before its reset and compares with the
        // stored head, 0.20, so it arms at 55, and frame 56's target 22 lies below the reset's three entries: listed.
        ScenePropTrack control = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        foreach (ScenePropTrack each in (ScenePropTrack[])[track, control])
        {
            for (int tick = 0; tick <= 20; tick++)
            {
                each.Add(tick, new ScenePose { Cycle = 0.20f }, appliedAt: 20, animationAppliedAt: tick);
            }
        }

        track.Add(55, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 20, animationAppliedAt: 20);
        track.Add(55, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 20, animationAppliedAt: 55);
        control.Add(55, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 20, animationAppliedAt: 55);
        control.Add(55, new ScenePose { Cycle = 0.50f, NewSequenceParity = 1 }, appliedAt: 20, animationAppliedAt: 55);

        InterpolationSchedule schedule = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(56));

        track.Motion(56, blend: true, schedule, SeenAtTen).Changing.ShouldBeFalse("the copy: B's latch met the seed");
        control.Motion(56, blend: true, schedule, SeenAtTen).Changing.ShouldBeTrue("the control: A's latch armed it");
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
