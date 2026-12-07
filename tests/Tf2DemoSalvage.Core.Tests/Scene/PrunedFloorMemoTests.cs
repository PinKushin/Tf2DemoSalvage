using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The pruned floor's memo and the cached anchored copy answer exactly what the unmemoized replay and a copy built through
/// the tick asked answer (B891 review 12).
/// </summary>
/// <remarks>
/// **A property test, because the memo's claim is a universal one**: the start after each replayed frame depends on the
/// history and the frame alone, so an incremental replay, a scrub back, and a fresh replay agree for every history. The
/// histories are random with fixed seeds: one or two latches a tick, changetimes up to 25 ticks late (so flushes), resets
/// on random ticks, and a delay that steps from 8 to 34 to 61 ticks at random points; the frames' prune flags are random
/// too, since the replay must agree whatever they are.
/// </remarks>
public sealed class PrunedFloorMemoTests
{
    private const int Ticks = 160;

    private const double Extra = 0.05d / 0.015d;

    /// <summary>A random history, its delay by frame and its frames' prune flags.</summary>
    private sealed record Scenario(InterpolatedHistory History, int[] Delay, bool[] Prunes, Random Random)
    {
        public double CutOf(int frame) => frame - Delay[Math.Clamp(frame, 0, Ticks)] - Extra;

        public bool PrunesAt(int frame) => Prunes[Math.Clamp(frame, 0, Ticks)];

        /// <summary>Every latch and listed frame cutting at the frame's cut, as before the latch cut moved to the packet clock.</summary>
        public InterpolatedHistory.PruneRule Rule => FixedCuts.Rule(CutOf, CutOf, PrunesAt);
    }

    private static Scenario Build(int seed, bool resets = true)
    {
        Random random = new(seed);
        InterpolatedHistory history = new(width: 1);

        for (int tick = 0; tick <= Ticks; tick++)
        {
            if (tick > 0 && random.NextDouble() < 0.04d && resets)
            {
                history.Reset(tick, [random.NextSingle()]);
            }

            int latches = random.NextDouble() switch
            {
                < 0.15d => 0,
                < 0.8d => 1,
                _ => 2,
            };

            for (int latch = 0; latch < latches; latch++)
            {
                int late = random.NextDouble() < 0.2d ? random.Next(0, 26) : random.Next(0, 3);
                history.Add(tick - late, tick, [random.NextSingle()]);
            }
        }

        int first = random.Next(20, 80);
        int second = first + random.Next(5, 40);
        int[] delay = new int[Ticks + 1];
        bool[] prunes = new bool[Ticks + 1];

        for (int frame = 0; frame <= Ticks; frame++)
        {
            delay[frame] = frame switch
            {
                _ when frame > second => 61,
                _ when frame > first => 34,
                _ => 8,
            };
            prunes[frame] = random.NextDouble() < 0.7d;
        }

        return new Scenario(history, delay, prunes, random);
    }

    /// <summary>
    /// **A seeded memo answers as the whole generation's replay** (B920 port, part 6): a cold key starts at the seed's
    /// frame, from the list its backward walk finds, instead of the generation's first frame. The seed is the last frame
    /// up to a random one whose cut is the highest so far, as <c>ScenePropTrack.FloorQueryAt</c> picks it; every tick
    /// from it on, in playback order and then forty at random on the same memo, equals an unseeded replay under a fresh
    /// key. The delay steps up, so earlier frames cut higher than later ones and the seed's bound is tested. 200 histories.
    /// </summary>
    /// <param name="seed">The history's seed.</param>
    [Test]
    public void PrunedFloor_SeededAtTheFurthestFrame_EqualsTheWholeReplay([Range(0, 199)] int seed)
    {
        Scenario scenario = Build(seed);
        InterpolatedHistory history = scenario.History;
        int asked = scenario.Random.Next(10, Ticks - 20);
        int cutAt = 0;

        for (int frame = 0; frame <= asked; frame++)
        {
            if (scenario.CutOf(frame) >= scenario.CutOf(cutAt))
            {
                cutAt = frame;
            }
        }

        InterpolatedHistory.FloorSeed floorSeed = new(scenario.CutOf(cutAt), cutAt);
        (object, int, int) key = (new object(), 0, 1);

        void Compare(int tick) =>
            history.PrunedFloor(key, tick - 1, tick, scenario.Rule, carried: null, floorSeed).ShouldBe(
                history.PrunedFloor((new object(), 0, 1), tick - 1, tick, scenario.Rule, carried: null),
                $"seed {seed}, seeded at {cutAt}, tick {tick}");

        for (int tick = cutAt; tick <= Ticks; tick++)
        {
            Compare(tick);
        }

        for (int ask = 0; ask < 40; ask++)
        {
            Compare(scenario.Random.Next(1, Ticks + 1));
        }
    }

    /// <summary>
    /// **A memo carried past the asked frame between the two looks answers the asked frame** (B920 port, part 6 review,
    /// Fable): a cold ask walks its seed outside the lock, another reader carries the memo to the end meanwhile, and the
    /// ask must not replay from that end. Single-threaded: the other reader runs inside this one's seed walk, which is
    /// the window. Red with the second look's check removed: the ask answered the last tick's floor.
    /// </summary>
    [Test]
    public void PrunedFloor_AMemoCarriedPastTheFrameBetweenTheLooks_AnswersTheAskedFrame()
    {
        int nestedRuns = 0;

        for (int seed = 0; seed < 50; seed++)
        {
            Scenario scenario = Build(seed);
            int asked = scenario.Random.Next(10, Ticks - 20);
            int cutAt = Furthest(scenario, asked);
            InterpolatedHistory.FloorSeed floorSeed = new(scenario.CutOf(cutAt), cutAt);
            (object, int, int) key = (new object(), 0, 1);
            int? expected = scenario.History.PrunedFloor((new object(), 0, 1), asked - 1, asked, scenario.Rule, carried: null);

            // The other reader carries the memo through the first later frame whose drawn floor differs, so a start
            // from the memo's end is likely, not certain, to answer wrong (Sonnet, the fix round's review): the
            // sabotage in the commit is the proof the window is reached; a history whose floor never moves is skipped.
            int later = asked;

            while (later < Ticks &&
                scenario.History.PrunedFloor((new object(), 0, 1), later, later + 1, scenario.Rule, carried: null) == expected)
            {
                later++;
            }

            if (later >= Ticks)
            {
                continue;
            }

            bool nested = false;

            void Nest()
            {
                if (!nested)
                {
                    nested = true;
                    nestedRuns++;
                    scenario.History.PrunedFloor(key, later, later + 1, scenario.Rule, carried: null, floorSeed);
                }
            }

            InterpolatedHistory.PruneRule rule = FixedCuts.Rule(
                frame =>
                {
                    Nest();
                    return scenario.CutOf(frame);
                },
                frame =>
                {
                    Nest();
                    return scenario.CutOf(frame);
                },
                frame =>
                {
                    Nest();
                    return scenario.PrunesAt(frame);
                });

            scenario.History.PrunedFloor(key, asked - 1, asked, rule, carried: null, floorSeed).ShouldBe(
                expected, $"seed {seed}, seeded at {cutAt}, asked {asked}, carried to {later}");
        }

        // Proves the other reader ran during the ask, not that every run fell between the looks: the sabotage proves that.
        nestedRuns.ShouldBeGreaterThan(10, "the control: the other reader ran during the ask");
    }

    /// <summary>
    /// **Incremental, scrubbed back and fresh all equal the unmemoized replay**: for each history, a frame chosen at random,
    /// every tick from it to the end asked in playback order, then forty ticks asked in random order on the same memo,
    /// each compared with an ask on a fresh key, which replays from scratch.
    /// </summary>
    /// <param name="seed">The history's seed.</param>
    [Test]
    public void PrunedFloor_MemoizedAcrossTicksInAnyOrder_EqualsTheUnmemoizedReplay([Range(0, 199)] int seed)
    {
        Scenario scenario = Build(seed);
        InterpolatedHistory history = scenario.History;
        int cutAt = scenario.Random.Next(10, Ticks - 20);
        (object, int, int) key = (new object(), 0, 1);
        int compared = 0;

        void Compare(int tick)
        {
            int? fresh = history.PrunedFloor((new object(), 0, 1), tick - 1, tick, scenario.Rule, carried: null);
            int? memoized = history.PrunedFloor(key, tick - 1, tick, scenario.Rule, carried: null);

            memoized.ShouldBe(fresh, $"seed {seed}, cut at {cutAt}, tick {tick}");
            compared++;
        }

        for (int tick = cutAt; tick <= Ticks; tick++)
        {
            Compare(tick);
        }

        for (int ask = 0; ask < 40; ask++)
        {
            Compare(scenario.Random.Next(cutAt, Ticks + 1));
        }

        compared.ShouldBe(Ticks - cutAt + 1 + 40);
    }

    /// <summary>
    /// **A second reader extending one key between a replay and its merge** (B891 review 14): readers of one timeline overlap
    /// (a trim never does: <see cref="Trim_AfterTheOutputIsHandedOut_IsRefused"/>), so the merge appends only past what the
    /// list holds by then. The hook runs a shorter ask of the same key inside a longer one's window, so the longer merges
    /// onto a list the shorter already began; every tick asked after equals a fresh replay under a new key. 100 histories.
    /// </summary>
    /// <param name="seed">The history's seed.</param>
    [Test]
    public void PrunedFloor_ASecondReaderBetweenReplayAndMerge_AnswersAsAFreshReplay([Range(0, 99)] int seed)
    {
        Scenario scenario = Build(seed, resets: seed % 2 == 0);
        InterpolatedHistory history = scenario.History;
        int cutAt = scenario.Random.Next(40, Ticks - 20);
        (object, int, int) key = (new object(), 0, 1);
        int middle = (cutAt + Ticks) / 2;

        history.BeforeMemoMerge = () =>
        {
            history.BeforeMemoMerge = null;
            history.PrunedFloor(key, middle - 1, middle, scenario.Rule, carried: null);
        };

        int? interrupted = history.PrunedFloor(key, Ticks - 1, Ticks, scenario.Rule, carried: null);

        interrupted.ShouldBe(history.PrunedFloor(
            (new object(), 0, 1), Ticks - 1, Ticks, scenario.Rule, carried: null));

        for (int tick = cutAt; tick <= Ticks; tick++)
        {
            history.PrunedFloor(key, tick - 1, tick, scenario.Rule, carried: null).ShouldBe(
                history.PrunedFloor((new object(), 0, 1), tick - 1, tick, scenario.Rule, carried: null),
                $"seed {seed}, tick {tick}");
        }
    }

    /// <summary>
    /// **A handed-out timeline refuses a trim** (B891 review 14): `Builder.Trim` begins `lease.Refuse("trim")`, and `Finish`
    /// hands the lease out, so no trim reaches a history any reader holds. Through reflection, the builder being private.
    /// </summary>
    [Test]
    public void Trim_AfterTheOutputIsHandedOut_IsRefused()
    {
        const System.Reflection.BindingFlags Hidden = System.Reflection.BindingFlags.NonPublic;
        Type lease = typeof(DemoTimeline).GetNestedType("Builder", Hidden)!.GetNestedType("OutputLease", Hidden)!;
        object handed = Activator.CreateInstance(lease, nonPublic: true)!;
        object fresh = Activator.CreateInstance(lease, nonPublic: true)!;

        lease.GetMethod("Refuse")!.Invoke(fresh, ["trim"]);
        lease.GetMethod("HandOut")!.Invoke(handed, null);

        Should.Throw<System.Reflection.TargetInvocationException>(() => lease.GetMethod("Refuse")!.Invoke(handed, ["trim"]))
            .InnerException.ShouldBeOfType<InvalidOperationException>();
    }

    /// <summary>
    /// **A copy is built through the tick asked and extended by a new copy** (B891 review 14, item 8): asked at 21, the copy
    /// holds at most 64 entries past its seed, not the generation's ~150; asked at the end, a second copy holds them all,
    /// and the first, which another reader may hold, is unchanged.
    /// </summary>
    [Test]
    public void AnchoredCopy_AskedEarlyThenLate_ExtendsByANewCopy()
    {
        InterpolatedHistory history = Build(3, resets: false).History;
        HistoryAnchor anchor = history.AnchorAt(20, new float[] { 0.5f }) ?? throw new InvalidOperationException("nothing by 20");
        InterpolatedHistory early = history.AnchoredCopy(anchor, 21) ?? throw new InvalidOperationException("no copy");
        int held = early.Count;
        InterpolatedHistory late = history.AnchoredCopy(anchor, Ticks) ?? throw new InvalidOperationException("no copy");

        held.ShouldBeLessThanOrEqualTo(3 + 64, "the reset's three and the first extension");
        late.ShouldNotBeSameAs(early);
        late.Count.ShouldBeGreaterThan(held);
        early.Count.ShouldBe(held, "a published copy is never extended");
        history.AnchoredCopy(anchor, 30).ShouldBeSameAs(late, "an earlier tick reads the copy reaching furthest");
    }

    /// <summary>
    /// **Two builds of one anchored copy keep the first** (B891 review 13): the copy is built outside the memo lock, so a
    /// second caller may build it meanwhile. The hook runs a second request between the outer build and its keep; the outer
    /// call then returns the copy the inner one kept, and a later request returns that same copy.
    /// </summary>
    [Test]
    public void AnchoredCopy_BuiltTwiceAtOnce_KeepsTheFirstKept()
    {
        InterpolatedHistory history = Build(3, resets: false).History;
        float[] seed = [0.5f];
        HistoryAnchor anchor = history.AnchorAt(80, seed) ?? throw new InvalidOperationException("nothing arrived by 80");
        InterpolatedHistory? inner = null;

        history.BeforeMemoMerge = () =>
        {
            history.BeforeMemoMerge = null;
            inner = history.AnchoredCopy(anchor, 100);
        };

        InterpolatedHistory? outer = history.AnchoredCopy(anchor, 100);

        inner.ShouldNotBeNull();
        outer.ShouldBeSameAs(inner);
        history.AnchoredCopy(anchor, 120).ShouldBeSameAs(inner);
        history.CopiesKept.ShouldBe(1, "the copy kept, not the one dropped (review 14)");
    }

    /// <summary>
    /// **The replay counter counts misses only** (B891 review 13, Haiku): the same floor asked twice under one key is two
    /// asks and one replay; a third ask one frame further misses again. Before review 13 the counter was taken before the
    /// lookup and read 3 here. Not run beside other tests, since the counters are process-wide.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void FloorsReplayed_AMemoHit_IsNotAReplay()
    {
        Scenario scenario = Build(7);
        InterpolatedHistory history = scenario.History;
        (object, int, int) key = (new object(), 0, 1);
        InterpolatedHistory.CountingCosts = true;
        long asked = InterpolatedHistory.FloorsAsked;
        long replayed = InterpolatedHistory.FloorsReplayed;

        history.PrunedFloor(key, 70, 71, scenario.Rule, carried: null);
        history.PrunedFloor(key, 70, 71, scenario.Rule, carried: null);
        history.PrunedFloor(key, 71, 72, scenario.Rule, carried: null);

        (InterpolatedHistory.FloorsAsked - asked, InterpolatedHistory.FloorsReplayed - replayed).ShouldBe((3L, 2L));
    }

    /// <summary>
    /// **A rewind before a memo's origin re-seeds the memo** (B920 port, part 6 review, Sonnet): the first ask there is one
    /// replay and the same ask again is a hit. Before the review it was answered from its own seed on every ask and kept
    /// nothing, which counted no replay at all: (0, 0) here. Answering it without keeping the new memo would read (1, 1).
    /// Not run beside other tests, since the counters are process-wide.
    /// </summary>
    [Test]
    [NonParallelizable]
    public void PrunedFloor_AskedBeforeTheMemosOrigin_ReplaysOnceThenHits()
    {
        InterpolatedHistory.CountingCosts = true;
        Scenario? found = null;
        int late = 0;

        for (int seed = 0; seed < 50 && found is null; seed++)
        {
            // One generation from the start, so an unseeded ask's origin is before the rewound frame.
            Scenario scenario = Build(seed, resets: false);
            late = Furthest(scenario, Ticks - 10);

            if (late > 20)
            {
                found = scenario;
            }
        }

        Scenario chosen = found.ShouldNotBeNull("a history whose furthest-aiming frame is late");
        InterpolatedHistory history = chosen.History;
        (object, int, int) key = (new object(), 0, 1);
        int rewound = late / 2;

        history.PrunedFloor(key, Ticks - 11, Ticks - 10, chosen.Rule, carried: null, new(chosen.CutOf(late), late));

        // Unseeded, so the rewind's memo starts at the generation's first frame and has frames to replay.
        long before = InterpolatedHistory.FloorsReplayed;
        int? first = history.PrunedFloor(key, rewound - 1, rewound, chosen.Rule, carried: null);
        long afterFirst = InterpolatedHistory.FloorsReplayed;
        int? second = history.PrunedFloor(key, rewound - 1, rewound, chosen.Rule, carried: null);

        (afterFirst - before, InterpolatedHistory.FloorsReplayed - afterFirst).ShouldBe((1L, 0L));
        first.ShouldBe(history.PrunedFloor((new object(), 0, 1), rewound - 1, rewound, chosen.Rule, carried: null));
        second.ShouldBe(first);
    }

    /// <summary>The last frame up to <paramref name="asked"/> whose cut is the highest so far, as `FloorQueryAt` seeds.</summary>
    private static int Furthest(Scenario scenario, int asked)
    {
        int cutAt = 0;

        for (int frame = 0; frame <= asked; frame++)
        {
            if (scenario.CutOf(frame) >= scenario.CutOf(cutAt))
            {
                cutAt = frame;
            }
        }

        return cutAt;
    }

    /// <summary>
    /// **The hand-run two-latch table** (Fable, B891 review 12): changetimes 1-6 received 1-6, then latch A then latch B on
    /// tick 10, cut 8 on frame 10; each latch flushes entries at or after its changetime (`AddToHead`,
    /// <c>interpolatedvar.h:707-718</c>) and then prunes, keeping the newest entry below the cut and two more (<c>:791</c>).
    /// A10/B4: A's prune keeps 10, 6, 5, 4; B flushes all four, leaving B: 4. A10/B6: B flushes 10 and 6, leaving 6, 5, 4
    /// after its own prune: 4. A7/B3: A's prune keeps 7, 6, 5; B flushes them: 3. A9/B10: A's prune keeps 9, 6, 5, 4; B
    /// flushes nothing and its prune keeps the same four below it: 4. Both overloads.
    /// </summary>
    /// <param name="a">Latch A's changetime.</param>
    /// <param name="b">Latch B's changetime.</param>
    /// <param name="floor">The floor, by hand.</param>
    [TestCase(10, 4, 4)]
    [TestCase(10, 6, 4)]
    [TestCase(7, 3, 3)]
    [TestCase(9, 10, 4)]
    public void PrunedFloor_TwoLatchesOnOneTick_MatchesTheHandRunTable(int a, int b, int floor)
    {
        InterpolatedHistory history = new(width: 1);

        for (int changeTime = 1; changeTime <= 6; changeTime++)
        {
            history.Add(changeTime, changeTime, [changeTime / 100f]);
        }

        history.Add(a, 10, [a / 100f]);
        history.Add(b, 10, [b / 100f]);

        (object, int, int) key = (new object(), 0, 1);
        static double Cut(int frame) => frame == 10 ? 8d : -100d;
        InterpolatedHistory.PruneRule rule = FixedCuts.Rule(Cut, Cut, _ => true);
        history.PrunedFloor(key,10, 10, rule, carried: null).ShouldBe(floor, "fresh");
        history.PrunedFloor(key,10, 10, rule, carried: null).ShouldBe(floor, "memoized: the same key again, a hit");
    }

    /// <summary>
    /// **The cached anchored copy answers as a copy built through the tick asked**: for each history and a reset anchored at
    /// a random tick with a random seed value, every later tick's copy (where one is needed) is compared with one built by
    /// hand from the anchor's `Reset()` and every entry received after its seed by that tick — the bracket at three targets,
    /// the latest change, the generation's arrival, and the unmemoized floor.
    /// </summary>
    /// <param name="seed">The history's seed.</param>
    [Test]
    public void AnchoredCopy_CachedAcrossTicks_AnswersAsACopyBuiltThroughTheTick([Range(0, 99)] int seed)
    {
        Scenario scenario = Build(seed);
        InterpolatedHistory history = scenario.History;
        int time = scenario.Random.Next(20, Ticks - 40);
        float[] values = [scenario.Random.NextSingle()];
        int compared = 0;

        if (history.AnchorAt(time, values) is not { } anchor)
        {
            Assert.Ignore($"seed {seed}: nothing received by {time}");
            return;
        }

        for (int tick = time; tick <= Ticks; tick++)
        {
            if (history.AnchoredCopy(anchor, tick) is not { } cached)
            {
                continue;
            }

            InterpolatedHistory built = new(width: 1);
            built.Reset(anchor.Time, values);

            for (int index = anchor.Seed + 1; index < history.Count && history.ArrivalAt(index).Received <= tick; index++)
            {
                built.Add(history.ChangeTimeAt(index), history.ArrivalAt(index).Received, history.ValuesAt(index));
            }

            string at = $"seed {seed}, anchor {time}, tick {tick}";

            foreach (double target in (double[])[tick - 8.5d, tick - 34d, tick - 61.25d])
            {
                cached.BracketVariable(target, tick, 0, 1).ShouldBe(built.BracketVariable(target, tick, 0, 1), $"{at}, {target}");
            }

            // With no re-arming latch since the reset the copy answers its source's change through the reset (B891 review 13).
            cached.LatestChange(tick, 0, 1).ShouldBe(built.LatestChange(tick, 0, 1) ?? history.LatestChange(time, 0, 1), at);
            cached.GenerationArrival(tick).ShouldBe(built.GenerationArrival(tick), at);

                cached.PrunedFloor((new object(), 0, 1), tick - 1, tick, scenario.Rule, carried: null)
                .ShouldBe(built.PrunedFloor((new object(), 0, 1), tick - 1, tick, scenario.Rule, carried: null), at);
            compared++;
        }

        compared.ShouldBeGreaterThan(0, $"seed {seed}: the copy was never needed, so nothing was compared");
    }
}
