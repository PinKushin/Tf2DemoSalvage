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
/// the oldest (`:877-882`). So an entry is gone exactly when some pruning frame at or after its arrival held three live
/// entries newer than it below that frame's cut — whichever frame aimed furthest.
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
    /// arrival as held drew 0.48 (B891).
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
    /// `ClearHistory` (B891, Fable): the no-reset fixture trimmed at 58 keeps the eight entries received from 50
    /// (`TrimBefore`'s tail), so its generation starts at 50 — asserted — and the walk's bound includes frame 50, the
    /// furthest-aiming one. Its cut keeps only 30 of what the trim left (29 and 28 were dropped), and frames 51-75 then cut
    /// as untrimmed: 0.55 from 76 to 90, as the untrimmed history answers. Frame 50's cut alone drew 0.50.
    /// </summary>
    [Test]
    public void At_ATrimmedGenerationWhoseFirstKeptFrameCuts_HoldsTheLaterFramesCut()
    {
        ScenePropTrack track = SecondRise();
        track.TrimBefore(58);

        track.Animation.GenerationArrival(76).ShouldBe(50);

        for (int tick = 76; tick <= 90; tick++)
        {
            PoseAt(track, tick, null).Cycle.ShouldBe(0.55f, $"tick {tick}");
        }
    }
}
