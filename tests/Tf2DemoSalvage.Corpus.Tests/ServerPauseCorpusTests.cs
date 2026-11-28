using System;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// **A recorded server pause on a real demo** (B880 review 13c, item 3): the 2008 granary POV reads `svc_SetPause` true at
/// demo 15,513 and false at 15,547 (`tick-offset`). `CL_ReadPackets` (engine.dll x64 PE stamp <c>0x6AC41507</c>,
/// <c>0x18008e4f0</c>) does not advance the client tick while `cl.IsPaused()`, so frames 15,514 to 15,547 hold it, one
/// paused tick each; and `InterpolateServerEntities` draws the last received value while paused
/// (<c>c_baseentity.cpp:3226</c>).
/// </summary>
public sealed class ServerPauseCorpusTests
{
    private const string Demo = "tf2-2008-build3420-spec-pov-cp_granary";

    /// <remarks>
    /// **No held-place assertion here, deliberately** (B880 review 13c): one was written (the recorder at 15,513 and
    /// 15,546.5, control 15,400.5 → 15,432.5) and stayed green with the clock hold and the no-interpolation path both
    /// sabotaged — the recorder draws the same place there either way, so it could not fail. The held place is the
    /// synthetic `PlayersAt_EveryFrameOfAServerPause_DrawsTheLastReceivedValue`'s.
    /// </remarks>
    /// <summary>The client tick a cycle is advanced on: one paused tick per frame from 15,514 through 15,547, then 34 for
    /// good; 0 before.</summary>
    [TestCase(15513d, 0)]
    [TestCase(15514d, 1)]
    [TestCase(15546.5, 33)]
    [TestCase(15547d, 34)]
    [TestCase(16000d, 34)]
    public void PausedTicksAt_TheGranaryPause_CountsEachPausedFrame(double tick, int paused) =>
        Timeline().Clock.PausedTicksAt(tick).ShouldBe(paused);

    /// <summary>
    /// **The recorder's drawn place across the back-step at demo 3,231, by the engine's arithmetic** (B880 review 13d, item 7):
    /// the packet there carries a server tick 11 ahead of the client's (lag −1,422 → −1,411, `tick-offset`), more than
    /// `SetServerTick`'s ten, so the client tick is set to it. A frame at whole tick <c>f</c> draws at target
    /// <c>f − 8 + 1,411</c> (the 8-tick interpolation delay; `ScenePropTrack.TargetFor`). The recorder's origin entries change
    /// at 4,630, 4,633 and 4,636, the values that arrived at demo 3,214, 3,217 and 3,220.
    /// <list type="bullet">
    /// <item>Frame 3,233: target 4,636, an entry's own change time, so fraction 0 and the entry itself
    /// (`Lerp_Hermite` at <c>t = 0</c> is <c>p1</c>; <c>interpolatedvar.h:845</c>).</item>
    /// <item>Frame 3,231, the back-step itself: target 4,634, a third of the way from 4,633 to 4,636, Hermite through the three
    /// entries (`_Interpolate_Hermite`, <c>interpolatedvar.h:1421-1457</c>; equal spacing, so `TimeFixup2_Hermite` changes
    /// nothing, <c>:1382</c>).</item>
    /// </list>
    /// On the old clock (lag −1,422) both targets are past the newest entry and draw it held — the keyframe at 3,227.
    /// </summary>
    [Test]
    public void At_TheGranaryRecorderAcrossABackStep_DrawsTheEnginesHermitePlace()
    {
        ScenePropTrack recorder = System.Linq.Enumerable.Single(Timeline().PlayerTracks, track => track.EntityIndex == 2);

        ScenePose oldest = Keyframe(recorder, 3214);
        ScenePose older = Keyframe(recorder, 3217);
        ScenePose newer = Keyframe(recorder, 3220);

        // Fraction 0 two frames after the back-step: the entry that changed at 4,636 exactly.
        ScenePose after = recorder.At(3233d).ShouldNotBeNull();
        (after.X, after.Y, after.Z).ShouldBe((newer.X, newer.Y, newer.Z));

        // At the back-step: `Lerp_Hermite(t, p0, p1, p2)` by hand, per axis, with `t` as `_Interpolate_Hermite` computes
        // it — float times, `( currentTime - older.changetime ) / ( newer.changetime - older.changetime )` (review 14 item 9).
        float interval = Timeline().IntervalPerTick;
        float t = (((3231 - 8 + 1411) * interval) - (4633 * interval)) / ((4636 * interval) - (4633 * interval));
        float Hermite(float p0, float p1, float p2) =>
            (p1 * ((2f * t * t * t) - (3f * t * t) + 1f)) + (p2 * ((-2f * t * t * t) + (3f * t * t))) +
            ((p1 - p0) * ((t * t * t) - (2f * t * t) + t)) + ((p2 - p1) * ((t * t * t) - (t * t)));
        float Lerp(float p1, float p2) => p1 + (t * (p2 - p1));

        ScenePose at = recorder.At(3231d).ShouldNotBeNull();
        (float X, float Y, float Z) hermite = (Hermite(oldest.X, older.X, newer.X), Hermite(oldest.Y, older.Y, newer.Y), Hermite(oldest.Z, older.Z, newer.Z));
        (float X, float Y, float Z) lerp = (Lerp(older.X, newer.X), Lerp(older.Y, newer.Y), Lerp(older.Z, newer.Z));
        float gap = MathF.Max(MathF.Abs(hermite.X - lerp.X), MathF.Max(MathF.Abs(hermite.Y - lerp.Y), MathF.Abs(hermite.Z - lerp.Z)));
        float tolerance = gap / 10f;

        gap.ShouldBeGreaterThan(0.01f, "the control: on these keyframes Hermite and a straight Lerp part by more than the tolerance");
        at.X.ShouldBe(hermite.X, tolerance);
        at.Y.ShouldBe(hermite.Y, tolerance);
        at.Z.ShouldBe(hermite.Z, tolerance);

        // The control: the two places differ from each other and from the newest held before the back-step.
        ScenePose held = Keyframe(recorder, 3227);
        at.X.ShouldNotBe(after.X);
        after.X.ShouldNotBe(held.X);
    }

    private static ScenePose Keyframe(ScenePropTrack track, int tick) =>
        System.Linq.Enumerable.Single(track.Keyframes, frame => frame.Tick == tick).Pose;

    private static DemoTimeline Timeline()
    {
        if (Corpus.Demo(Demo) is { } path)
        {
            return TimelineCache.For(path);
        }

        Assert.Ignore($"{Demo}.dem is not available");
        throw new InvalidOperationException("unreachable: Assert.Ignore throws");
    }
}
