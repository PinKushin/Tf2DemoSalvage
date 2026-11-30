using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **One answer per clock, whatever path reaches it** (D269; B876 review rounds 1-6). The engine is one client running
/// forward; this project samples a built timeline on several paths, so every re-expressed rule must give a clock's frame
/// the same draw whether that frame is reached by a fresh sample, by stepping a timeline already sampled elsewhere, or
/// through a checkpoint window. Review after review found a rule held on the path its finding named and not on a sibling.
/// These sweeps ask all paths at once, on every clock a frame can run on: the playthrough's, a reload's, a forward skip's
/// and a rewind's (`SkipToTick` reloads for a target behind, so a rewind's clock is a reload's).
/// </summary>
/// <remarks>
/// They are consistency checks, not an oracle for any one rule's value: each rule's value on each clock is its own
/// conformance test. What these catch is the class the reviews kept finding — a cache, a trim or a window answering one
/// clock with another clock's state.
/// </remarks>
public sealed class EveryPathConformanceTests
{
    private const string Locker = "models/props_gameplay/resupply_locker.mdl";
    private static readonly string[] Models = ["", Locker];

    /// <summary>A client-side flip at 197 on a server animating every tick: the flip's seed and stamp (R1, R2, R8).</summary>
    [Test]
    public void EveryPath_AFlipToClientSideAnimation_DrawsOneAnswerPerClock() =>
        AllPathsAgree(Flip(197, server => server), 180, 250);

    /// <summary>The same flip with the server jumping 40 ahead at 220: a slam both clocks take after the flip.</summary>
    [Test]
    public void EveryPath_AFlipThenAServerJump_DrawsOneAnswerPerClock() =>
        AllPathsAgree(Flip(197, server => server >= 220 ? server + 40 : server), 180, 250);

    /// <summary>
    /// A sentry's pose parameter ramping while `EF_NODRAW` toggles every 13 ticks: the interpolation list and the latch's
    /// `ShouldInterpolate` (B876 items 7, 10, 12), on every path.
    /// </summary>
    [Test]
    public void EveryPath_AnEffectToggledWhileAPoseRamps_DrawsOneAnswerPerClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        byte[] demo = SyntheticAnimatingProp.EffectsDemo(
            ["", "models/buildables/sentry1.mdl"],
            [.. ticks.Select(tick => (int?)((tick / 13) % 2 == 0 ? 0 : 0x020))],
            [.. ticks.Select(tick => (int?)tick)],
            [.. ticks.Select(tick => (tick, 1, new[] { (tick - 100) / 160f, 0f }, (float?)null, (int?)null))]);

        AllPathsAgree(demo, 180, 250);
    }

    /// <summary>
    /// A sentry latched at 40 under 10's state, then written without a new time at 42 and 44, through windows that keep one
    /// tick of history — the trim drops the state the oldest listing's question reads (A4): the listing on every path.
    /// </summary>
    [Test]
    public void EveryPath_AListingWhosePredecessorATrimDrops_StandsOnEveryPath()
    {
        byte[] demo = SyntheticAnimatingProp.EffectsDemo(
            ["", "models/buildables/sentry1.mdl"],
            [0, 0, 0, 0, 0],
            [null, null, 40, 40, 40],
            (10, 1, [0.2f, 0f], null, null),
            (40, 1, [0.6f, 0f], null, null),
            (42, 1, [0.7f, 0f], null, null),
            (44, 1, [0.8f, 0f], null, null),
            (60, 1, [0.8f, 0f], null, null));

        AllPathsAgree(demo, 43, 59, lookback: 1, clocksDiffer: false);
    }

    /// <summary>
    /// A client-side locker whose frame-reset toggle flips at 205 and back at 215, then server-animated from 225 and
    /// toggled at 230 before flipping client-side again at 235: two toggles one skip frame can hold, and a toggle while
    /// server-animated before a flip (B876 review 6, R10) — which resets exist is each clock's own.
    /// </summary>
    [Test]
    public void EveryPath_AFrameResetToggledAndBackAndAcrossAFlip_DrawsOneAnswerPerClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            server => server,
            Models,
            [.. ticks.Select(tick => (bool?)(tick is < 225 or >= 235))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)(tick is (>= 205 and < 215) or >= 230))],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);

        AllPathsAgree(demo, 180, 250);
    }

    /// <summary>
    /// The toggles above with the server jumping 40 ahead at 200, and the forward skip starting 150 ticks back, so it runs
    /// read loops before its landing: each loop draws at its own curtime (R10), which the jump parts from the landing's.
    /// </summary>
    [Test]
    public void EveryPath_AFrameResetAcrossAServerJumpInsideAForwardSkipsLoops_DrawsOneAnswerPerClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            server => server >= 200 ? server + 40 : server,
            Models,
            [.. ticks.Select(tick => (bool?)(tick is < 225 or >= 235))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)(tick is (>= 205 and < 215) or >= 230))],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);

        AllPathsAgree(demo, 250, 259, skipBack: 150);
    }

    private static byte[] Flip(int at, Func<int, int> serverTick)
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];

        return SyntheticAnimatingProp.SlammedDemo(
            serverTick,
            Models,
            [.. ticks.Select(tick => (bool?)(tick >= at))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);
    }

    /// <summary>
    /// For every target from <paramref name="from"/> to <paramref name="through"/>: on each clock a frame at the target can
    /// run on, a fresh timeline's draw is the reference; a timeline stepped there from the playthrough's previous frame,
    /// and a checkpoint window over the target (playthrough and reload clocks: the two a window is asked on), must draw it.
    /// The window's tracks must also stand on the interpolation list as the fresh timeline's do: a listing is not always
    /// visible in a draw (a settled pose), and a trim that loses one draws wrongly only once something moves.
    /// </summary>
    /// <param name="demo">The recording.</param>
    /// <param name="from">The first target.</param>
    /// <param name="through">The last target.</param>
    /// <param name="lookback">The checkpoints' track reach, in ticks: how much history a window's trim keeps.</param>
    /// <param name="clocksDiffer">Whether the fixture is one where some seek's clock must draw unlike the playthrough's (the control).</param>
    /// <param name="skipBack">How far before the target the forward skip starts: past 99 commands it runs read loops.</param>
    private static void AllPathsAgree(byte[] demo, int from, int through, int lookback = 16, bool clocksDiffer = true, int skipBack = 60)
    {
        DemoTimeline stepped = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 2, 16, trackLookbackTicks: lookback).ShouldNotBeNull();
        List<SceneProp> props = [];
        int compared = 0;
        int differing = 0;

        for (int target = from; target <= through; target++)
        {
            List<SceneProp>? played = null;

            foreach ((string path, Func<DemoTimeline, ClientClock> clockOf, bool windowed) in Clocks(target, skipBack))
            {
                DemoTimeline fresh = DemoTimeline.Build(demo);
                fresh.PropsAt(target, props, clock: clockOf(fresh));
                List<SceneProp> expected = [.. props];

                if (played is null)
                {
                    played = expected;
                }
                else if (!played.Zip(expected).All(pair => PoseKeyframes.SameValues(pair.First.Pose, pair.Second.Pose)))
                {
                    differing++;
                }

                stepped.PropsAt(target - 1, props);
                stepped.PropsAt(target, props, clock: clockOf(stepped));
                Same(props, expected, $"{path} at {target}, stepped from the playthrough's frame before");

                if (windowed)
                {
                    DemoTimeline window = walk.Window(target, target + 1);
                    window.PropsAt(target, props, clock: clockOf(window));
                    Same(props, expected, $"{path} at {target}, through a checkpoint window");
                    SameListing(window, fresh, target, $"{path} at {target}, through a checkpoint window");
                }

                compared++;
            }
        }

        compared.ShouldBe((through - from + 1) * 4, "the instrument: every target on every clock");
        if (clocksDiffer)
        {
            differing.ShouldBeGreaterThan(0, "the control: some seek's clock draws differently from the playthrough's");
        }
    }

    private static void SameListing(DemoTimeline window, DemoTimeline fresh, int target, string where)
    {
        int asked = 0;

        foreach (ScenePropTrack track in window.Props.Where(track => track.EndTick > target))
        {
            ScenePropTrack whole = fresh.Props.Single(candidate =>
                candidate.EntityIndex == track.EntityIndex && candidate.SerialNumber == track.SerialNumber && candidate.EndTick == track.EndTick);

            track.OnTheListAt(target, track.Interpolation).ShouldBe(whole.OnTheListAt(target, whole.Interpolation), $"{where}: entity {track.EntityIndex} listed");
            asked++;
        }

        asked.ShouldBeGreaterThan(0, $"the instrument: {where} holds a live track");
    }

    private static IEnumerable<(string Path, Func<DemoTimeline, ClientClock> ClockOf, bool Windowed)> Clocks(int target, int skipBack)
    {
        yield return ("playthrough", timeline => timeline.Clock, true);
        yield return ("reload", timeline => timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, target - 2, skipping: true), true);
        yield return ("forward skip", timeline => timeline.ClockAfter(timeline.Clock, target - skipBack, target - 2, skipping: true), false);
        yield return ("rewind", timeline => timeline.ClockAfter(timeline.Clock, target + 30, target - 2, skipping: true), false);
    }

    private static void Same(List<SceneProp> actual, List<SceneProp> expected, string where)
    {
        actual.Count.ShouldBe(expected.Count, where);

        for (int index = 0; index < expected.Count; index++)
        {
            (actual[index].EntityIndex, actual[index].ModelPath).ShouldBe((expected[index].EntityIndex, expected[index].ModelPath), where);
            PoseKeyframes.SameValues(actual[index].Pose, expected[index].Pose).ShouldBeTrue(
                $"{where}: {actual[index].Pose} drawn, {expected[index].Pose} expected");
        }
    }
}
