using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The walk back to the last frame a latch listed an entity for (B891 merge blocker, 2026-12-06): on f12 it took 4 to
/// 8 s a frame, each call stepping back over every state change since the last arrival `ShouldInterpolate()` accepted
/// (<c>docs/measurements/2026-12-06-b891-advance-regression.md</c>). A finished track remembers its answers, as the
/// engine carries `g_InterpolationList` from frame to frame rather than rebuilding it
/// (<c>c_baseentity.cpp:3123-3137</c>).
/// </summary>
public sealed class ListingWalkTests
{
    private const int Ticks = 1500;

    /// <summary>
    /// A client-side-animated entity whose arrivals `ShouldInterpolate()` accepts only at every 250th tick, listed by
    /// the per-frame latch on the first 60 frames of every 400 (inverted on every fifth of the move child's changes;
    /// <see cref="Refused"/>): a keyframe every third tick, so the unsealed walk steps
    /// back one stretch at a time, and each frame asks it of many earlier frames (51,368,547 steps over 1,500 frames,
    /// measured unsealed on an earlier fixture with a keyframe a tick). A sealed track classifies each stretch once.
    /// Steps count the move-children questions, the one call each client-side stretch makes whichever way it is walked;
    /// a facts-only stretch asks none, so a second classification of one would not show here (round 28, Sonnet).
    /// </summary>
    [Test]
    public void LastEntityListedFrameBefore_ASealedTrackPlayedForward_AsksOnceAClientSideStretch()
    {
        int steps = 0;
        ScenePropTrack track = Refused(() => steps++);
        track.SealListingWalk();

        for (int frame = 2; frame <= Ticks; frame++)
        {
            _ = track.LastEntityListedFrameBefore(frame, ScheduleAt(track, frame));
        }

        // One a client-side stretch: the fixture is deterministic, so a second classification of one shows (round 27,
        // Fable).
        steps.ShouldBe(370);
    }

    /// <summary>
    /// Classified to the end before any frame is asked (B932: the first jump to the end of z1800 classified every track
    /// on the window thread, 3 to 7 s), a sealed track asks nothing more of any frame, and answers as an unsealed one.
    /// </summary>
    [Test]
    public void ClassifyListingsFor_ToTheEndBeforeAnyFrame_LeavesNothingToAskAndAnswersAlike()
    {
        int steps = 0;
        ScenePropTrack plain = Refused(() => { });
        ScenePropTrack classified = Refused(() => steps++);
        classified.SealListingWalk();

        while (!classified.ClassifyListingsFor(DemoTimeline.ListingChunk))
        {
            // To the end, as the timeline's classification leaves it.
        }

        int ahead = steps;
        for (int frame = Ticks; frame >= -3; frame--)
        {
            classified.LastEntityListedFrameBefore(frame, ScheduleAt(classified, frame))
                .ShouldBe(plain.LastEntityListedFrameBefore(frame, ScheduleAt(plain, frame)), $"frame {frame}");
        }

        // The control: classifying asked every client-side stretch, the 370 a walk through the last frame asks, since the
        // fixture's last stretch runs on to the end.
        ahead.ShouldBe(370);
        steps.ShouldBe(ahead);
    }

    /// <summary>
    /// A chunk classifies a sealed track only so far (B933: whole tracks under the sampling lock held a frame up to 1.9 s
    /// on z1800), and chunks to the end ask every client-side stretch once, as one classification does.
    /// </summary>
    [Test]
    public void ClassifyListingsFor_ChunksOfALongTrack_StopShortThenAskEachStretchOnce()
    {
        int steps = 0;
        ScenePropTrack track = Refused(() => steps++);
        track.SealListingWalk();

        track.ClassifyListingsFor(100).ShouldBeFalse();
        track.ListingsClassified.ShouldBeFalse();
        steps.ShouldBeLessThan(370);

        int chunks = 1;
        while (!track.ClassifyListingsFor(100))
        {
            chunks++;
        }

        track.ListingsClassified.ShouldBeTrue();
        // A chunk ends with the stretch it reaches, so long stretches take fewer chunks than frames / 100.
        chunks.ShouldBeGreaterThan(1);
        steps.ShouldBe(370);
    }

    /// <summary>
    /// A timeline's classification stops between tracks once cancelled (B932: a demo switch cancels it), and otherwise
    /// classifies every track.
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void ClassifyListings_WithOrWithoutACancel_ClassifiesEveryTrackOrNone(bool cancelled, bool classified)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/door.mdl"],
            (0, 1, [0.2f], null, null),
            (10, 1, [0.6f], null, null)));
        ScenePropTrack[] tracks = [.. timeline.Props, .. timeline.PlayerTracks];
        tracks.ShouldNotBeEmpty();

        timeline.ClassifyListings(new System.Threading.CancellationToken(cancelled)).ShouldBe(classified);

        tracks.ShouldAllBe(track => track.ListingsClassified == classified);
    }

    /// <summary>
    /// The first pass classifies every track past the opening tick and stops there (B933 review 1: the opening's jump to
    /// tick 20000 of z1800 arrived before classification ended and classified on the window thread).
    /// </summary>
    [Test]
    public void ClassifyListingsThrough_AnOpeningTick_ReachesItOnEveryTrackAndNoFurther()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/door.mdl"],
            (0, 1, [0.2f], null, null),
            (10, 1, [0.6f], null, null)));
        // The door's one stretch runs to its end, so a long track beside it is the one a first pass must stop short on.
        ScenePropTrack first = Refused(() => { });
        ScenePropTrack second = Refused(() => { });
        first.SealListingWalk();
        second.SealListingWalk();
        ScenePropTrack[] tracks = [.. timeline.Props, first, second];
        first.ListingsUnclassifiedFrom.ShouldBeLessThanOrEqualTo(600);
        second.ListingsUnclassifiedFrom.ShouldBeLessThanOrEqualTo(600);

        timeline.ClassifyListingsThrough(tracks, 600, System.Threading.CancellationToken.None).ShouldBeTrue();

        tracks.ShouldAllBe(track => track.ListingsUnclassifiedFrom > 600);
        first.ListingsClassified.ShouldBeFalse();
        second.ListingsClassified.ShouldBeFalse();

        // A track standing exactly on the tick has not reached past it (review 2, Fable: `>=` for `>` passed before).
        int standing = first.ListingsUnclassifiedFrom;
        timeline.ClassifyListingsThrough([first], standing, System.Threading.CancellationToken.None).ShouldBeTrue();
        first.ListingsUnclassifiedFrom.ShouldBeGreaterThan(standing);
    }

    /// <summary>
    /// A frame blocked on the sampling lock is counted while it waits and not once it is in (B933), and the classifier gives
    /// way to it: asked with a cancel already set, it still answers that it found a frame waiting. The control: with no frame
    /// near the lock, it finds none.
    /// </summary>
    [Test]
    public void YieldToFrames_WhileAFrameWaitsForTheLock_GivesWayAndTheCountClearsOnceItIsIn()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.Demo(
            ["", "models/props_gameplay/door.mdl"],
            (0, 1, [0.2f], null, null),
            (10, 1, [0.6f], null, null)));
        System.Threading.CancellationToken cancelled = new(true);
        TimeSpan bound = TimeSpan.FromMinutes(1);

        timeline.YieldToFrames(cancelled).ShouldBeFalse();

        using System.Threading.ManualResetEventSlim held = new();
        using System.Threading.ManualResetEventSlim release = new();
        using System.Threading.ManualResetEventSlim inside = new();
        System.Threading.Tasks.Task holder = System.Threading.Tasks.Task.Run(() =>
        {
            using (timeline.EnterForFrame())
            {
                held.Set();
                release.Wait();
            }
        });
        held.Wait(bound).ShouldBeTrue();
        System.Threading.Tasks.Task waiter = System.Threading.Tasks.Task.Run(() =>
        {
            using (timeline.EnterForFrame())
            {
                inside.Set();
            }
        });

        // The bound only fails a hang; the condition is what is waited on.
        System.Threading.SpinWait.SpinUntil(() => timeline.FramesWaiting == 1, bound).ShouldBeTrue();
        timeline.YieldToFrames(cancelled).ShouldBeTrue();

        release.Set();
        inside.Wait(bound).ShouldBeTrue();
        timeline.FramesWaiting.ShouldBe(0);
        System.Threading.Tasks.Task.WaitAll([holder, waiter], bound).ShouldBeTrue();
    }

    /// <summary>A track never sealed is never classified: it walks back at every ask instead.</summary>
    [Test]
    public void ClassifyListingsFor_AnUnsealedTrack_LeavesItUnclassified()
    {
        int steps = 0;
        ScenePropTrack plain = Refused(() => steps++);

        plain.ClassifyListingsFor(int.MaxValue).ShouldBeTrue();

        plain.ListingsClassified.ShouldBeFalse();
        steps.ShouldBe(0);
    }

    /// <summary>The sealed track's answers are the unsealed one's, whatever order the frames are asked in.</summary>
    [TestCase(Order.Forward)]
    [TestCase(Order.Backward)]
    [TestCase(Order.Shuffled)]
    public void LastEntityListedFrameBefore_ASealedTrack_AnswersAsAnUnsealedOne(Order order)
    {
        ScenePropTrack plain = Refused(() => { });
        ScenePropTrack remembered = Refused(() => { });
        remembered.SealListingWalk();
        // From before the first keyframe through past the end.
        List<int> frames = [.. Enumerable.Range(-3, Ticks + 4)];

        if (order == Order.Backward)
        {
            frames.Reverse();
        }
        else if (order == Order.Shuffled)
        {
            new Random(7).Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(frames));
        }

        foreach (int frame in frames)
        {
            remembered.LastEntityListedFrameBefore(frame, ScheduleAt(remembered, frame))
                .ShouldBe(plain.LastEntityListedFrameBefore(frame, ScheduleAt(plain, frame)), $"frame {frame}");
            remembered.OnTheListAt(frame, ScheduleAt(remembered, frame))
                .ShouldBe(plain.OnTheListAt(frame, ScheduleAt(plain, frame)), $"frame {frame}");
        }
    }

    /// <summary>
    /// Forward too: the first frame after each tick and through a later one a latch listed the entity for, sealed and
    /// not. The fixture's runs are many frames long, so a run's first frame and a tick inside it answer differently.
    /// </summary>
    [Test]
    public void NextListingFrameAfter_ASealedTrack_AnswersAsAnUnsealedOne()
    {
        ScenePropTrack plain = Refused(() => { });
        ScenePropTrack remembered = Refused(() => { });
        remembered.SealListingWalk();

        for (int tick = 0; tick <= Ticks; tick += 7)
        {
            foreach (int ahead in (ReadOnlySpan<int>)[0, 1, 30, 120, 600])
            {
                remembered.NextListingFrameAfter(tick, tick + ahead)
                    .ShouldBe(plain.NextListingFrameAfter(tick, tick + ahead), $"after {tick} through {tick + ahead}");
            }

            // Through the last frame there is: `through + 1` must not wrap to the start of time (lead's review).
            int? toTheEnd = remembered.NextListingFrameAfter(tick, int.MaxValue);
            toTheEnd.ShouldBe(plain.NextListingFrameAfter(tick, int.MaxValue), $"after {tick} through the end");
            (toTheEnd is not { } listed || listed > tick).ShouldBeTrue($"after {tick} through the end");
        }
    }

    /// <summary>
    /// Asked through the last frame there is, a sealed track answers (round 27, Sonnet): the classification stops at
    /// `int.MaxValue`, its "classified to the end", where without that check it never returns. A run appended twice
    /// would leave both searches' answers alike, so this test proves the loop ends, not the runs' count (round 28,
    /// Fable).
    /// </summary>
    [Test]
    public void OnTheListAt_ASealedTrackAskedAtTheLastFrame_AnswersAsAnUnsealedOne()
    {
        ScenePropTrack plain = Refused(() => { });
        ScenePropTrack remembered = Refused(() => { });
        remembered.SealListingWalk();
        bool expected = plain.OnTheListAt(int.MaxValue, ScheduleAt(plain, int.MaxValue));

        remembered.OnTheListAt(int.MaxValue, ScheduleAt(remembered, int.MaxValue)).ShouldBe(expected);
        remembered.OnTheListAt(int.MaxValue, ScheduleAt(remembered, int.MaxValue)).ShouldBe(expected);
    }

    /// <summary>The order the frames are asked in.</summary>
    public enum Order
    {
        Forward,
        Backward,
        Shuffled,
    }

    /// <summary>
    /// The track every test walks (round 26, Sonnet and Fable: the first fixture never left the client-side branch,
    /// never ended, and its move children never changed). Client-side animation is off for the last third of every 450
    /// ticks, so the facts-only stretches run; a move child's state changes every 37 ticks and flips the latch's answer
    /// every fifth one; the track ends at <see cref="EndsAt"/>.
    /// </summary>
    private static ScenePropTrack Refused(Action step)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl")
        {
            ShouldInterpolateAt = (at, _) => at % 250 == 0,
            // Of the state the frame's updates left, as `InterpolatesAfterTheFrame` asks: the keyframe and the move
            // child's state in force at the tick, which both walks take as constant through a stretch.
            ShouldInterpolateAfterFrameAt = at => (at - ((at - 1) % 3)) % 400 < 60 != (ChildSetAt(at) / 37 % 5 == 0),
            MoveChildrenStateSetAt = at =>
            {
                step();
                return ChildSetAt(at);
            },
            MoveChildrenStateChangesAfter = at =>
            {
                step();
                int next = at < 0 ? 0 : ChildSetAt(at) + 37;
                return next <= LastChildChange ? next : null;
            },
        };

        // A keyframe every third tick: each stretch is at most three frames long.
        for (int tick = 1; tick <= Ticks; tick += 3)
        {
            track.ClientSideAnimated = tick % 450 < 300;
            track.Add(
                tick,
                new ScenePose { X = tick, Cycle = tick % 10 / 10f, Sequence = 0 },
                appliedAt: tick,
                animationAppliedAt: tick);
            track.Stamp(tick);
        }

        track.End(EndsAt);
        return track;
    }

    private const int EndsAt = 1400;

    /// <summary>The move child's last change: every 37 ticks from zero through 1,480, as a recording ends.</summary>
    private const int LastChildChange = 37 * 40;

    /// <summary>The move child's last change at or before a tick; none before zero, as a recording begins.</summary>
    private static int ChildSetAt(int tick) => tick < 0 ? int.MinValue : Math.Min(tick, LastChildChange) / 37 * 37;

    private static InterpolationSchedule ScheduleAt(ScenePropTrack track, double tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));
}
