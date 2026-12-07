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
    /// the per-frame latch on the first 60 frames of every 400: a keyframe every third tick, so the unsealed walk steps
    /// back one stretch at a time, and each frame asks it of many earlier frames (51,368,547 steps over 1,500 frames
    /// with a keyframe a tick, measured unsealed). A sealed track classifies each stretch once. Steps count the
    /// move-children questions, the one call each stretch makes whichever way it is walked.
    /// </summary>
    [Test]
    public void LastEntityListedFrameBefore_ASealedTrackPlayedForward_StepsAboutOnceAFrame()
    {
        int steps = 0;
        ScenePropTrack track = Refused(() => steps++);
        track.SealListingWalk();

        for (int frame = 2; frame <= Ticks; frame++)
        {
            _ = track.LastEntityListedFrameBefore(frame, ScheduleAt(track, frame));
        }

        steps.ShouldBeLessThan(4 * Ticks);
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
        List<int> frames = [.. Enumerable.Range(2, Ticks - 1)];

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
        }
    }

    /// <summary>The order the frames are asked in.</summary>
    public enum Order
    {
        Forward,
        Backward,
        Shuffled,
    }

    private static ScenePropTrack Refused(Action step)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/buildables/sentry1.mdl")
        {
            ShouldInterpolateAt = (at, _) => at % 250 == 0,
            // Of the state the frame's updates left, as `InterpolatesAfterTheFrame` asks: the keyframe in force at the
            // tick, which both walks take as constant through a stretch.
            ShouldInterpolateAfterFrameAt = at => (at - ((at - 1) % 3)) % 400 < 60,
            MoveChildrenStateSetAt = _ =>
            {
                step();
                return int.MinValue;
            },
            MoveChildrenStateChangesAfter = _ =>
            {
                step();
                return null;
            },
        };

        // A keyframe every third tick: each stretch is three frames long.
        for (int tick = 1; tick <= Ticks; tick += 3)
        {
            track.ClientSideAnimated = true;
            track.Add(
                tick,
                new ScenePose { X = tick, Cycle = tick % 10 / 10f, Sequence = 0 },
                appliedAt: tick,
                animationAppliedAt: tick);
            track.Stamp(tick);
        }

        return track;
    }

    private static InterpolationSchedule ScheduleAt(ScenePropTrack track, double tick) =>
        track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));
}
