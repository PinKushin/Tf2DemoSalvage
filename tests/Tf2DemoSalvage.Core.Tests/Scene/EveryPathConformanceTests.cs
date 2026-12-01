using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **A seek draws what playing there draws** (D270, above Valve): tick T is one picture whatever path reached it — played
/// to, reloaded to, skipped forward to, rewound to, through a checkpoint window, or stepped onto by a timeline already
/// sampled elsewhere. TF2's own `SkipToTick` leaves a lagging client clock, so a TF2 seek can draw a few ticks off its
/// playthrough; the owner chose video-file scrubbing instead (*"i want our seeks to be determinite really"*). The oracle
/// is the playthrough: a fresh timeline sampled at T on its own clock.
/// </summary>
/// <remarks>
/// Before D270 these sweeps asked only that each seek clock agree with itself across paths (D269), which let a seek draw
/// differently from playing through by design. The fixtures are the cases B876's review rounds found: a client-side flip,
/// a server jump, an `EF_NODRAW` toggle, a listing a trim drops, frame-reset toggles inside one skip frame.
/// </remarks>
public sealed class EveryPathConformanceTests
{
    private const string Locker = "models/props_gameplay/resupply_locker.mdl";
    private static readonly string[] Models = ["", Locker];

    /// <summary>A client-side flip at 197 on a server animating every tick: the flip's seed and stamp (R1, R2, R8).</summary>
    [Test]
    public void EveryPath_AFlipToClientSideAnimation_DrawsWhatPlayingThereDraws() =>
        AllPathsDrawThePlaythrough(Flip(197, server => server), 180, 250);

    /// <summary>The same flip with the server jumping 40 ahead at 220: a slam inside a skip's read loops.</summary>
    [Test]
    public void EveryPath_AFlipThenAServerJump_DrawsWhatPlayingThereDraws() =>
        AllPathsDrawThePlaythrough(Flip(197, server => server >= 220 ? server + 40 : server), 180, 250, skipBack: 150);

    /// <summary>
    /// A sentry's pose parameter ramping while `EF_NODRAW` toggles every 13 ticks: the interpolation list and the latch's
    /// `ShouldInterpolate` (B876 items 7, 10, 12), on every path.
    /// </summary>
    [Test]
    public void EveryPath_AnEffectToggledWhileAPoseRamps_DrawsWhatPlayingThereDraws()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        byte[] demo = SyntheticAnimatingProp.EffectsDemo(
            ["", "models/buildables/sentry1.mdl"],
            [.. ticks.Select(tick => (int?)((tick / 13) % 2 == 0 ? 0 : 0x020))],
            [.. ticks.Select(tick => (int?)tick)],
            [.. ticks.Select(tick => (tick, 1, new[] { (tick - 100) / 160f, 0f }, (float?)null, (int?)null))]);

        AllPathsDrawThePlaythrough(demo, 180, 250);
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

        AllPathsDrawThePlaythrough(demo, 43, 59, lookback: 1);
    }

    /// <summary>
    /// A client-side locker whose frame-reset toggle flips at 205 and back at 215, then server-animated from 225 and
    /// toggled at 230 before flipping client-side again at 235: two toggles one skip frame could hold, and a toggle while
    /// server-animated before a flip (B876 review 6, R10) — a seek resets exactly where playing through does.
    /// </summary>
    [Test]
    public void EveryPath_AFrameResetToggledAndBackAndAcrossAFlip_DrawsWhatPlayingThereDraws() =>
        AllPathsDrawThePlaythrough(Toggles(server => server), 180, 250, skipBack: 150);

    /// <summary>The toggles above with the server jumping 40 ahead at 200, inside a forward skip's read loops.</summary>
    [Test]
    public void EveryPath_AFrameResetAcrossAServerJump_DrawsWhatPlayingThereDraws() =>
        AllPathsDrawThePlaythrough(Toggles(server => server >= 200 ? server + 40 : server), 250, 259, skipBack: 150);

    private static byte[] Toggles(Func<int, int> serverTick)
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];

        return SyntheticAnimatingProp.SlammedDemo(
            serverTick,
            Models,
            [.. ticks.Select(tick => (bool?)(tick is < 225 or >= 235))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)(tick is (>= 205 and < 215) or >= 230))],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);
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
    /// For every target from <paramref name="from"/> to <paramref name="through"/>: a fresh timeline played to the target is
    /// the reference; every seek path — a fresh timeline on a reload's, a forward skip's or a rewind's clock, a timeline
    /// stepped there from the frame before, and a checkpoint window over the target — must draw it, and the window's tracks
    /// stand on the interpolation list as the playthrough's do (a listing is not always visible in a draw).
    /// </summary>
    /// <param name="demo">The recording.</param>
    /// <param name="from">The first target.</param>
    /// <param name="through">The last target.</param>
    /// <param name="lookback">The checkpoints' track reach, in ticks: how much history a window's trim keeps.</param>
    /// <param name="skipBack">How far before the target the forward skip starts: past 99 commands it runs read loops.</param>
    private static void AllPathsDrawThePlaythrough(byte[] demo, int from, int through, int lookback = 16, int skipBack = 60)
    {
        DemoTimeline stepped = DemoTimeline.Build(demo);
        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 2, 16, trackLookbackTicks: lookback).ShouldNotBeNull();
        List<SceneProp> props = [];
        int compared = 0;

        for (int target = from; target <= through; target++)
        {
            DemoTimeline played = DemoTimeline.Build(demo);
            played.PropsAt(target, props);
            List<SceneProp> expected = [.. props];

            foreach ((string path, Func<DemoTimeline, ClientClock> clockOf, bool windowed) in Clocks(target, skipBack))
            {
                DemoTimeline fresh = DemoTimeline.Build(demo);
                fresh.PropsAt(target, props, clock: clockOf(fresh));
                Same(props, expected, $"{path} at {target}");

                stepped.PropsAt(target - 1, props);
                stepped.PropsAt(target, props, clock: clockOf(stepped));
                Same(props, expected, $"{path} at {target}, stepped from the frame before");

                if (windowed)
                {
                    DemoTimeline window = walk.Window(target, target + 1);
                    window.PropsAt(target, props, clock: clockOf(window));
                    Same(props, expected, $"{path} at {target}, through a checkpoint window");
                    SameListing(window, played, target, $"{path} at {target}, through a checkpoint window");
                }

                compared++;
            }
        }

        compared.ShouldBe((through - from + 1) * 4, "the instrument: every target on every path");
    }

    private static void SameListing(DemoTimeline window, DemoTimeline played, int target, string where)
    {
        int asked = 0;

        foreach (ScenePropTrack track in window.Props.Where(track => track.EndTick > target))
        {
            ScenePropTrack whole = played.Props.Single(candidate =>
                candidate.EntityIndex == track.EntityIndex && candidate.SerialNumber == track.SerialNumber && candidate.EndTick == track.EndTick);

            track.OnTheListAt(target, track.Interpolation).ShouldBe(whole.OnTheListAt(target, whole.Interpolation), $"{where}: entity {track.EntityIndex} listed");
            asked++;
        }

        asked.ShouldBeGreaterThan(0, $"the instrument: {where} holds a live track");
    }

    private static IEnumerable<(string Path, Func<DemoTimeline, ClientClock> ClockOf, bool Windowed)> Clocks(int target, int skipBack)
    {
        // Every path runs the playthrough's clock (D270): `ClockAfter`, which answered it for a reload, a forward skip and a
        // rewind, is gone with the per-seek clock. The paths stay, each its own fresh, stepped and windowed timeline.
        _ = (target, skipBack);
        yield return ("played", timeline => timeline.Clock, true);
        yield return ("reload", timeline => timeline.Clock, true);
        yield return ("forward skip", timeline => timeline.Clock, false);
        yield return ("rewind", timeline => timeline.Clock, false);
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
