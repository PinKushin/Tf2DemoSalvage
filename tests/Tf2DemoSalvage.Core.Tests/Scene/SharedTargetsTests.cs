using System;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `Motion` and `At` share one computation of the four targets per frame, and each answers bitwise what it answers alone
/// (B891 review 12).
/// </summary>
/// <remarks>
/// **A property test over random tracks**, because the claim is universal: the targets are a function of the track, the
/// tick, the schedule and the view's setup, so the order of the two calls — or whether the other ran at all — cannot
/// change either answer. Each seed builds three identical tracks; on each tick one asks `Motion` then `At`, one asks `At`
/// alone and one `Motion` alone, at whole and half ticks, with and without a view whose unseen reset sends the cycle
/// through the anchored copy. Tracks: an update every tick 0-160, changetimes up to 25 ticks behind or 5 ahead, the
/// origin, yaw, cycle and one pose parameter drawn from small sets (so latches repeat values) and often held, and the
/// sequence parity changing once at 50-60 and at random ticks after 20 (stored as the timeline's reset or not); the delay
/// steps 8 → 34 → 11-61 at 50 and 75.
/// </remarks>
public sealed class SharedTargetsTests
{
    private const int Ticks = 160;

    /// <summary>A random track; <paramref name="resetAt"/> and <paramref name="parityAtReset"/> name its first restart after 45.</summary>
    private static ScenePropTrack Build(int seed, out int? resetAt, out int parityAtReset)
    {
        Random random = new(seed);
        bool stores = random.NextDouble() < 0.5d;
        int parity = 0;
        resetAt = null;
        parityAtReset = 0;

        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = AnchoredRiseConformanceTests.TwoRises(random.Next(11, 19)),
        };

        float x = 0f;
        float yaw = 0f;
        float cycle = 0f;
        float pose = 0f;

        // One restart forced inside the first rise's reach, where a view's unseen reset sends the cycle through the copy.
        int forced = random.Next(50, 61);

        // Rests with no update, so frames with no arrival prune only when the variable is listed.
        int restUntil = -1;

        for (int tick = 0; tick <= Ticks; tick++)
        {
            if (tick > 0 && tick != forced && tick <= restUntil)
            {
                continue;
            }

            if (random.NextDouble() < 0.08d)
            {
                restUntil = tick + random.Next(1, 16);
            }

            if (random.NextDouble() < 0.7d)
            {
                // Values from a small set, so a latch can repeat one held before a reset (B879's first mechanism).
                (x, yaw, cycle, pose) = (random.Next(4) * 10f, random.Next(4) * 90f, random.Next(4) / 10f, random.Next(3) / 4f);
            }

            bool restart = tick == forced || (tick > 20 && random.NextDouble() < 0.05d);
            parity += restart ? 1 : 0;

            if (restart && resetAt is null && tick > 45)
            {
                resetAt = tick;
                parityAtReset = parity % 2;
            }

            int simulationLag = random.NextDouble() < 0.2d ? random.Next(-5, 26) : random.Next(0, 3);
            int animationLag = random.NextDouble() < 0.2d ? random.Next(-5, 26) : random.Next(0, 3);
            ScenePose stated = new()
            {
                X = x,
                Yaw = yaw,
                Cycle = cycle,
                PoseParameters = [pose],
                NewSequenceParity = parity % 2,
            };

            track.Add(tick, stated, appliedAt: tick - simulationLag, animationAppliedAt: tick - animationLag);

            if (restart && stores)
            {
                track.SequenceRestarted(tick);
            }
        }

        return track;
    }

    private static InterpolationSchedule ScheduleAt(ScenePropTrack track, double tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));

    private static void ShouldBeBitwise(ScenePose? actual, ScenePose? expected, string at)
    {
        actual.HasValue.ShouldBe(expected.HasValue, at);

        if (actual is not { } a || expected is not { } e)
        {
            return;
        }

        float[] left = [a.X, a.Y, a.Z, a.Pitch, a.Yaw, a.Roll, a.Cycle];
        float[] right = [e.X, e.Y, e.Z, e.Pitch, e.Yaw, e.Roll, e.Cycle];

        for (int index = 0; index < left.Length; index++)
        {
            BitConverter.SingleToInt32Bits(left[index]).ShouldBe(BitConverter.SingleToInt32Bits(right[index]), $"{at}, field {index}");
        }

        a.PoseParameters.Count.ShouldBe(e.PoseParameters.Count, at);

        for (int index = 0; index < a.PoseParameters.Count; index++)
        {
            BitConverter.SingleToInt32Bits(a.PoseParameters[index])
                .ShouldBe(BitConverter.SingleToInt32Bits(e.PoseParameters[index]), $"{at}, pose {index}");
        }
    }

    /// <summary>Each path's answer with the other run first equals its answer alone, bitwise, on every sampled tick.</summary>
    /// <param name="seed">The track's seed.</param>
    [Test]
    public void MotionAndAt_SharingTheFramesTargets_AnswerBitwiseAsEachAlone([Range(0, 199)] int seed)
    {
        ScenePropTrack both = Build(seed, out int? resetAt, out int parity);

        // A view that kept the reset as its anchor, as `AnchoredRiseConformanceTests` builds one: the copy or the skip.
        BoneSetup?[] views = resetAt is { } reset ? [null, new BoneSetup(reset, parity, reset)] : [null];

        // The shared track is asked under every view each tick; each view's control tracks only ever under that view, `At`
        // alone on one and `Motion` alone on the other, so a sharing keyed on less than the view's setup shows.
        ScenePropTrack[] atAlone = [.. views.Select(view => Build(seed, out _, out _))];
        ScenePropTrack[] motionAlone = [.. views.Select(view => Build(seed, out _, out _))];
        int compared = 0;

        for (double tick = 1d; tick <= Ticks; tick += 0.5d)
        {
            for (int index = 0; index < views.Length; index++)
            {
                BoneSetup? view = views[index];
                string at = $"seed {seed}, tick {tick}, view {view}";
                InterpolationSchedule schedule = ScheduleAt(both, tick);

                (bool Changing, double NextWake) shared = both.Motion(tick, blend: true, schedule, view);
                ScenePose? sharedPose = both.At(tick, schedule, view);
                ScenePose? alonePose = atAlone[index].At(tick, ScheduleAt(atAlone[index], tick), view);
                (bool Changing, double NextWake) aloneMotion =
                    motionAlone[index].Motion(tick, blend: true, ScheduleAt(motionAlone[index], tick), view);

                ShouldBeBitwise(sharedPose, alonePose, at);
                shared.Changing.ShouldBe(aloneMotion.Changing, at);
                BitConverter.DoubleToInt64Bits(shared.NextWake).ShouldBe(BitConverter.DoubleToInt64Bits(aloneMotion.NextWake), at);
                compared++;
            }
        }

        compared.ShouldBeGreaterThan(0);
    }

    /// <summary>
    /// **A trim just after a view's unseen reset draws what the untrimmed track draws** (B920 lead's review, item 3): under
    /// the view the cycle is bracketed on the list `Reset()` left, seeded with the networked cycle and sequence of the
    /// update at the reset, so the trim must carry that update's networked cycle and sequence (a run-length reset seed)
    /// while a kept entry arrived by it. Trimmed two ticks after the reset, asked from the cut plus the widest delay on, as
    /// a window asks, under no view and the view's reset. Without the seed, seeds 113 and 184 failed: the whole track drew the post-reset pair linearly
    /// (`interpolatedvar.h:740-751`) and the trimmed one splined through an entry received before the reset.
    /// </summary>
    /// <param name="seed">The track's seed.</param>
    [Test]
    public void At_ATrimAfterAViewsUnseenReset_DrawsAsUntrimmed([Range(0, 199)] int seed)
    {
        ScenePropTrack whole = Build(seed, out int? resetAt, out int parity);

        if (resetAt is not { } reset)
        {
            Assert.Ignore("no restart after 45");
            return;
        }

        ScenePropTrack trimmed = Build(seed, out _, out _);
        int cut = reset + 2;
        trimmed.TrimBefore(cut);

        foreach (BoneSetup? view in (BoneSetup?[])[null, new BoneSetup(reset, parity, reset)])
        {
            for (double tick = cut + 62; tick <= Ticks; tick += 0.5d)
            {
                ShouldBeBitwise(
                    trimmed.At(tick, ScheduleAt(trimmed, tick), view), whole.At(tick, ScheduleAt(whole, tick), view),
                    $"seed {seed}, tick {tick}, view {view is not null}");
            }
        }
    }

    /// <summary>
    /// **A kept reset at a restatement seeds from the last keyframe before it, after a trim dropped that keyframe** (B920
    /// lead's review, fix round 5, Sonnet's H): the cycle steps every tick to 0.20 at 20, then restates it every tick to 99,
    /// which stores no keyframe; 0.50 at 100 and 0.51 restated from 101. Every update states parity 1, so each one after a
    /// setup at parity 0 resets the cycle history (`c_baseanimating.cpp:4738-4747`); the view kept the one at 95 and set up
    /// again at 160. Its seed is keyframe 20's networked cycle. The trim at 102 drops keyframes 0 to 20 and keeps the
    /// entries from 95 the engine's list still holds, so the seed must be carried though 20 is older than the oldest kept
    /// entry: the next keyframe, 100, is past it. Red before the fix: the trimmed track had no anchor. The draws compared
    /// agree either way here, because a restatement's seed equals every entry since its keyframe: the anchor is asserted
    /// for what `CycleSettled`, `Motion` and the kept frame targets read from it.
    /// </summary>
    [Test]
    public void At_AKeptResetAtARestatementAfterATrim_SeedsFromTheLastKeyframeBeforeIt()
    {
        ScenePropTrack Track()
        {
            ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl");
            ScenePose restated = default;

            for (int tick = 0; tick <= Ticks; tick++)
            {
                if (tick <= 20 || tick is 100 or 101)
                {
                    restated = new ScenePose { Cycle = tick <= 20 ? tick / 100f : (tick - 50) / 100f, NewSequenceParity = 1 };
                }

                track.Add(tick, restated, appliedAt: tick, animationAppliedAt: tick);
            }

            return track;
        }

        ScenePropTrack whole = Track();
        ScenePropTrack trimmed = Track();
        const int cut = 102;
        trimmed.TrimBefore(cut);
        BoneSetup view = new(Ticks, 1, 95);

        whole.CycleAnchor(cut, view)!.Value.Values.Span[0].ShouldBe(0.20f, "the control: keyframe 20 seeds the reset at 95");
        trimmed.Animation.ArrivalAt(0).Received.ShouldBeGreaterThan(20, "the control: the trim keeps no entry from 20");

        for (double tick = cut; tick <= Ticks; tick += 0.5d)
        {
            trimmed.CycleAnchor(tick, view).ShouldNotBeNull($"tick {tick}: the reset at 95 is seeded").Values.Span[0].ShouldBe(whole.CycleAnchor(tick, view)!.Value.Values.Span[0], $"tick {tick}");
            ShouldBeBitwise(
                trimmed.At(tick, ScheduleAt(trimmed, tick), view), whole.At(tick, ScheduleAt(whole, tick), view), $"tick {tick}");
        }
    }

    /// <summary>
    /// **An unlisted variable below every entry has a floor from outside a rise's reach** (B891 review 13's claim, narrowed
    /// by the B920 port): on 200 random tracks, at every half tick under no view and the view's unseen reset, a floor a
    /// rise's reach gives a variable `TargetFor` did not hold always belongs to one the frame lists, as review 13 measured.
    /// B920's floors — a latch cut on the packet's clock, an entry stamped below an earlier cut, a held variable's — can
    /// belong to one it does not (a latch prunes a variable it did not re-arm, `interpolatedvar.h:667`), which is why
    /// `Motion` asks `Listed` again.
    /// </summary>
    /// <param name="seed">The track's seed.</param>
    [Test]
    public void BelowEveryEntry_AnUnlistedVariable_HasAFloorOutsideTheRisesReach([Range(0, 199)] int seed)
    {
        ScenePropTrack track = Build(seed, out int? resetAt, out int parity);
        BoneSetup?[] views = resetAt is { } reset ? [null, new BoneSetup(reset, parity, reset)] : [null];
        // Not every seed's rise reaches below an entry; the 200 together must, or the claim was never tested — the control is
        // `BelowEveryEntry_AcrossTheSeeds_IsReached`.
        foreach (BoneSetup? view in views)
        {
            for (double tick = 1d; tick <= Ticks; tick += 0.5d)
            {
                foreach ((string name, bool listed, bool outside) in
                    track.BelowEveryEntryListing(tick, ScheduleAt(track, tick), view))
                {
                    (listed || outside).ShouldBeTrue($"seed {seed}, tick {tick}, view {view}, {name}");
                }
            }
        }
    }

    /// <summary>The control for <see cref="BelowEveryEntry_AnUnlistedVariable_HasAFloorOutsideTheRisesReach"/>: its seeds met the case.</summary>
    [Test]
    public void BelowEveryEntry_AcrossTheSeeds_IsReached()
    {
        int below = 0;

        for (int seed = 0; seed < 200; seed++)
        {
            ScenePropTrack track = Build(seed, out int? resetAt, out int parity);
            BoneSetup?[] views = resetAt is { } reset ? [null, new BoneSetup(reset, parity, reset)] : [null];

            foreach (BoneSetup? view in views)
            {
                for (double tick = 1d; tick <= Ticks; tick += 0.5d)
                {
                    below += track.BelowEveryEntryListing(tick, ScheduleAt(track, tick), view).Count();
                }
            }
        }

        below.ShouldBeGreaterThan(0, "no target fell below a floor, so the gate was never exercised");
        TestContext.Out.WriteLine($"below-every-entry cases across 200 seeds: {below}");
    }

    /// <summary>
    /// **A trim, an append and a stamp each drop the kept frame** (B891 review 13, Sonnet F3): the kept targets were read off
    /// the histories and facts each of them changes, as the histories' memos were, which a trim clears. Kept at 55 inside
    /// the rise's reach; dropped by each, and kept again by the next sample.
    /// </summary>
    [Test]
    public void TargetsAt_ATrimAnAppendOrAStamp_DropsTheKeptFrame()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 60; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f }, appliedAt: tick, animationAppliedAt: tick);
        }

        void Sample() => track.At(55, ScheduleAt(track, 55), null);

        Sample();
        track.KeepsFrameTargets.ShouldBeTrue("the control: 55 is inside the rise's reach");
        track.TrimBefore(10);
        track.KeepsFrameTargets.ShouldBeFalse("a trim");
        Sample();
        track.Add(61, new ScenePose { Cycle = 0.61f }, appliedAt: 61, animationAppliedAt: 61);
        track.KeepsFrameTargets.ShouldBeFalse("an append");
        Sample();
        track.Stamp(61);
        track.KeepsFrameTargets.ShouldBeFalse("a stamp");

        // **And every other mutator the timeline runs after `Add`** (B891 review 14, Sonnet; `DemoTimeline`'s build).
        Sample();
        track.OnNewModel([false, false], 61, staticPropModel: false);
        track.KeepsFrameTargets.ShouldBeFalse("a model");
        Sample();
        track.ResetLatched(61);
        track.KeepsFrameTargets.ShouldBeFalse("a reset of every history");
        Sample();
        track.KeepsFrameTargets.ShouldBeTrue("the control, again");
        track.SequenceRestarted(61);
        track.KeepsFrameTargets.ShouldBeFalse("a sequence restart");
    }

    /// <summary>
    /// **A kept frame's reset does not alias the next lookup's** (B891 review 13, the cavecrew reviewer): the cycle updated
    /// every tick 0-99 at tick/100, parity 1 from 37, then at 100 parity 0 and cycle 0.90 — a second restart. The view set
    /// up at 40 with parity 1, so at 55 (the delay risen 8 → 34 at 50, target 21, inside the rise's reach) its reset is
    /// 40's and the engine answers that reset's seed, 0.40 (`At_ARiseAfterAKeptResetInsideTheKeptTail_HoldsTheReset`). At
    /// 100, out of reach, the reset is 100's, seeded 0.90. Asked again at 55 — the kept frame — the answer is still 0.40:
    /// the kept anchor's values were not overwritten by the lookup at 100.
    /// </summary>
    [Test]
    public void At_AKeptFrameAfterAnotherResetsLookup_KeepsItsOwnSeed()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 99; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= 37 ? 1 : 0 },
                appliedAt: tick, animationAppliedAt: tick);
        }

        track.Add(100, new ScenePose { Cycle = 0.90f, NewSequenceParity = 0 }, appliedAt: 100, animationAppliedAt: 100);

        BoneSetup view = new(40, 1, 40);

        float CycleAt(double tick) => track.At(tick, ScheduleAt(track, tick), view)!.Value.Cycle;

        CycleAt(55).ShouldBe(0.40f, "t0, in the rise's reach");
        track.Motion(100, blend: true, ScheduleAt(track, 100), view);
        CycleAt(100).ShouldBe(0.90f, "t1, out of reach: target 66 lies below the reset's three entries at 100, the seed");
        CycleAt(55).ShouldBe(0.40f, "t0 again, the kept frame");
    }

    /// <summary>
    /// **Each anchor owns its seed** (B891 review 14; Fable, Sonnet, the cavecrew reviewer, Beam): the previous fixture's two
    /// unseen resets, looked up one after the other and then from many threads at once. A track-wide scratch made the
    /// first anchor read the second's seed, and two samplers tear each other's.
    /// </summary>
    [Test]
    public void CycleAnchor_TwoResetsLookedUpOnOneTrack_KeepTheirOwnSeeds()
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationRiseConformanceTests.RiseAtFifty(),
        };

        for (int tick = 0; tick <= 99; tick++)
        {
            track.Add(tick, new ScenePose { Cycle = tick / 100f, NewSequenceParity = tick >= 37 ? 1 : 0 },
                appliedAt: tick, animationAppliedAt: tick);
        }

        track.Add(100, new ScenePose { Cycle = 0.90f, NewSequenceParity = 0 }, appliedAt: 100, animationAppliedAt: 100);

        BoneSetup view = new(40, 1, 40);
        HistoryAnchor first = track.CycleAnchor(55, view)!.Value;
        float firstSeed = first.Values.Span[0];
        HistoryAnchor second = track.CycleAnchor(100, view)!.Value;
        float secondSeed = second.Values.Span[0];

        secondSeed.ShouldNotBe(firstSeed, "the fixture's two resets seed differently");
        first.Values.Span[0].ShouldBe(firstSeed, "a later lookup leaves an earlier anchor alone");

        System.Threading.Tasks.Parallel.For(0, 20_000, index =>
        {
            bool early = index % 2 == 0;
            HistoryAnchor anchor = track.CycleAnchor(early ? 55 : 100, view)!.Value;

            anchor.Values.Span[0].ShouldBe(early ? firstSeed : secondSeed);
        });
    }

    /// <summary>
    /// **The kept furthest-aiming pruning frame, extended a frame at a time, is the walk back's frame** (B891 review 12): on
    /// each random track's origin, angles and cycle, `LastListedTarget` asked at every half tick in playback order — so
    /// each call extends the kept answer — against `WalkBack` from the same frame, which walks afresh. Asked at every tick,
    /// not only inside a rise's reach, so frames that aim further than the kept best keep arriving and each one's prune
    /// test (an arrival on it, or the variable listed) decides; the rests in the generator give frames with no arrival.
    /// </summary>
    /// <param name="seed">The track's seed.</param>
    [Test]
    public void LastListedTarget_ExtendedFrameByFrame_IsTheWalkBacksFrame([Range(0, 199)] int seed)
    {
        ScenePropTrack track = Build(seed, out _, out _);
        (InterpolatedHistory History, ScenePropTrack.HistoryVariable Variable, string Name)[] variables =
        [
            (track.Simulation, ScenePropTrack.OriginVariable, "origin"),
            (track.Simulation, ScenePropTrack.AnglesVariable, "angles"),
            (track.Animation, ScenePropTrack.CycleVariable, "cycle"),
        ];
        int found = 0;

        foreach ((InterpolatedHistory history, ScenePropTrack.HistoryVariable variable, string name) in variables)
        {
            for (double tick = 1d; tick <= Ticks; tick += 0.5d)
            {
                InterpolationSchedule schedule = ScheduleAt(track, tick);
                int cleared = history.GenerationArrival((int)Math.Floor(tick)) ?? int.MinValue;
                (double Target, int Frame)? walked =
                    track.WalkBack(history, (int)Math.Ceiling(tick) - 1, cleared, schedule, variable);

                track.LastListedTarget(history, tick, schedule, variable).ShouldBe(walked, $"seed {seed}, {name}, tick {tick}");
                found += walked is null ? 0 : 1;
            }
        }

        found.ShouldBeGreaterThan(0, "nothing pruned, so nothing was compared");
    }

    /// <summary>
    /// **The furthest-aiming frame extended frame by frame equals the walk back** (B891 review 12): one track per view is
    /// sampled in playback order, extending the kept answer a frame at a time; its twin is sampled in reverse, where every
    /// tick is a scrub back and walks afresh. `At` and `Motion` agree bitwise at every tick.
    /// </summary>
    /// <param name="seed">The track's seed.</param>
    [Test]
    public void MotionAndAt_SampledForwardOrBackward_AnswerBitwiseAlike([Range(0, 199)] int seed)
    {
        Build(seed, out int? resetAt, out int parity);
        BoneSetup?[] views = resetAt is { } reset ? [null, new BoneSetup(reset, parity, reset)] : [null];
        int count = (Ticks * 2) - 1;

        foreach (BoneSetup? view in views)
        {
            ScenePropTrack forward = Build(seed, out _, out _);
            ScenePropTrack backward = Build(seed, out _, out _);
            ScenePose?[] poses = new ScenePose?[count];
            (bool Changing, double NextWake)[] motions = new (bool, double)[count];

            for (int step = 0; step < count; step++)
            {
                double tick = 1d + (step * 0.5d);
                InterpolationSchedule schedule = ScheduleAt(forward, tick);
                motions[step] = forward.Motion(tick, blend: true, schedule, view);
                poses[step] = forward.At(tick, schedule, view);
            }

            for (int step = count - 1; step >= 0; step--)
            {
                double tick = 1d + (step * 0.5d);
                string at = $"seed {seed}, tick {tick}, view {view}";
                InterpolationSchedule schedule = ScheduleAt(backward, tick);
                (bool Changing, double NextWake) motion = backward.Motion(tick, blend: true, schedule, view);

                ShouldBeBitwise(backward.At(tick, schedule, view), poses[step], at);
                motion.Changing.ShouldBe(motions[step].Changing, at);
                BitConverter.DoubleToInt64Bits(motion.NextWake).ShouldBe(BitConverter.DoubleToInt64Bits(motions[step].NextWake), at);
            }
        }
    }
}
