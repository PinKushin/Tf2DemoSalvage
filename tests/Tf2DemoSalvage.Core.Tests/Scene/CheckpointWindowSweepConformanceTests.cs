using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **The differential sweep** (B920 round 9, D269): generated tracks, every checkpoint window compared with the whole
/// timeline at every frame it answers. Each review round from 5 to 8 found one more reader of state a trim dropped;
/// this instrument looks for all of them at once.
/// </summary>
/// <remarks>
/// The invariant is B920's: a window answers every frame exactly as the whole timeline does. Each seed draws a shape
/// from the cases the reviews found: sparse and dense histories side by side, the client clock stepping back or
/// forward, re-sends stamped below the entry before them (flushes), delay rises early and late, a bone controller,
/// and an overlay whose life begins and ends. Odd seeds add round 10's shapes: a second clock step, a re-send stamped
/// 40 to 110 ticks back, a server pause (`svc_SetPause`), and the prop leaving and entering the PVS.
/// Three walks per seed: the viewer's own reach, where every target, the velocity and the drawn pose must match; a
/// fixed reach of 60; and a reach of one tick, where every carry is exercised and a held target, and the velocity
/// there while the clock has not set back past the reach, must match.
/// The first run, on 086faa0dc, hung (seed 44, a cut moved back), and after that fix found eleven classes; the
/// fixes are listed in `docs/RISKS.md` B920 rounds 9 and 10.
/// </remarks>
public sealed class CheckpointWindowSweepConformanceTests
{
    /// <summary>
    /// A fixed reach past the delay a ratio of 10 sets (34 ticks) but short of it plus the larger clock steps: the
    /// trim drops what a back-step long before the window did, as round 5's and round 8's fixtures do with 60.
    /// </summary>
    private const int MiddleReach = 60;

    /// <summary>How many seeds the sweep draws: past round 9's first failing seed, 76 (round 10).</summary>
    private const int Seeds = 400;

    /// <summary>The last base frame's tick: every server tick stays well inside the timestamps' 8 bits.</summary>
    private const int LastTick = 200;

    /// <summary>How long one seed may take before the sweep calls it a hang (round 9's F1 hung forever).</summary>
    private static readonly TimeSpan SeedTimeout = TimeSpan.FromSeconds(60);

    internal static readonly ModelResetConformanceTests.FixedFacts Facts = new(
        new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
        {
            [SyntheticAnimatingProp.SweptModel] = new([], StaticProp: false, SequenceLoops: null)
            {
                BoneControllers = [new ModelBoneController(0x0001, 0f, 1f, 0)],
            },
        });

    /// <summary>
    /// Every generated track's every checkpoint window answers as the whole timeline at every frame. On a mismatch
    /// each class (walk and member) reports its count and its first case: the seed, the window's start, the frame
    /// and both values.
    /// </summary>
    [Test]
    public void Window_GeneratedTracksAtEveryCheckpoint_AnswerAsTheWholeTimeline()
    {
        Tally tally = new();

        // Each seed tallies on its own and is added once it finishes; the sweep stops at the first that does not, so a
        // hung seed's walk never writes into what the rest found (round 11, Fable).
        for (int seed = 0; seed < Seeds; seed++)
        {
            int current = seed;
            Tally own = new();
            Task.Run(() => Sweep(current, own)).Wait(SeedTimeout)
                .ShouldBeTrue($"seed {seed} finished within {SeedTimeout}: a walk that never ends (round 9, F1)");
            tally.Add(own);
        }

        // The instrument: every walk compared every member, a viewer window's trim dropped entries, and the control
        // below (velocities a reach of one tick cannot answer) differed.
        string[] members =
        [
            "origin target", "cycle target", "controller target", "layer target", "layer life", "velocity",
        ];

        foreach (string walk in (ReadOnlySpan<string>)["viewer reach", "reach 60", "reach 1"])
        {
            foreach (string member in members.Where(member => walk != "reach 1" || member != "layer life"))
            {
                tally.Compared.GetValueOrDefault($"{walk}, {member}")
                    .ShouldBeGreaterThan(0, $"compared: {walk}, {member}");
            }
        }

        tally.Compared.GetValueOrDefault("viewer reach, pose").ShouldBeGreaterThan(0, "compared: viewer reach, pose");
        tally.Trimmed.ShouldBeGreaterThan(0, "viewer windows whose origin history the trim shortened");
        tally.Control.ShouldBeGreaterThan(
            0, "the control: velocities a reach of one tick cannot answer, which must differ");
        tally.HeldAfterAStep.ShouldBeGreaterThan(0, "held targets a reach of one tick compared after a clock step");
        tally.Mismatches.ShouldBeEmpty(string.Join(
            Environment.NewLine,
            tally.Mismatches.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}: {pair.Value.Count}, first {pair.Value.First}")));
    }

    /// <summary>
    /// A back-step re-arms a variable settled at the history's first entry; the frame that would settle it again
    /// aims below every entry the engine's pruning left, so it does not (B920 round 10). The whole timeline held the
    /// first entry's changetime here, read from an entry the engine had deleted; it now answers the pruned floor, as
    /// a window of one tick's reach does. Seeds 76, 100 and 137 were round 9's open reach-1 mismatches.
    /// </summary>
    /// <param name="seed">The sweep's seed.</param>
    /// <param name="start">The window's checkpoint.</param>
    /// <param name="frame">The frame asked.</param>
    /// <param name="member">0 the origin, 1 the cycle, 2 the bone controllers.</param>
    /// <param name="expected">
    /// The target, the pruned floor; the held answer was 1, 9 and 1. Derived, not only pinned (round 12, Fable's low):
    /// it is the oldest entry <see cref="EngineInterpolationModel"/>'s history held when that frame interpolated, after
    /// every latch's and listed frame's `RemoveEntriesPreviousTo` (`interpolatedvar.h:667`, `:1057`, `:782-795`).
    /// </param>
    [TestCase(76, 82, 89, 2, 46d)]
    [TestCase(100, 82, 96, 0, 30d)]
    [TestCase(137, 50, 57, 1, 10d)]
    public void TargetFor_AReArmWhoseSettleFrameAimsBelowThePrunedHistory_IsNotHeld(
        int seed, int start, int frame, int member, double expected)
    {
        byte[] demo = Generate(new Random(seed), extended: false, out int last, out Dictionary<int, int> packets);
        ScenePropTrack whole = Prop(DemoTimeline.Build(demo, models: Facts));
        Dictionary<string, double?[]> oldest = [];
        EngineInterpolationModel.Run(whole, packets, last, oldest: oldest);
        oldest[EngineInterpolationModel.Compared[member]][frame].ShouldBe(expected, "the engine model's oldest entry");

        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 16, 60, 1, models: Facts).ShouldNotBeNull();
        ScenePropTrack windowed = Prop(walk.Window(start, start + 15));

        foreach (ScenePropTrack track in (ReadOnlySpan<ScenePropTrack>)[whole, windowed])
        {
            (InterpolatedHistory history, ScenePropTrack.HistoryVariable variable) = Member(track, member);
            track.TargetFor(history, frame, track.Interpolation, variable).ShouldBe(expected);
        }
    }

    /// <summary>
    /// A viewer-reach window whose trim dropped entries (the B920 port onto B891): at the window's first frame the origin
    /// holds the engine's oldest entry, and its exposed bracket has no third sample, so the velocity is 0. Seed 63 (146):
    /// the window keeps nothing live before 138 while the engine still holds 126, so the floor is the trim's carried one,
    /// 126 — its oldest kept gave an inexact floor, none gave 1.8229167. Seed 86 (98): frames since the trim pruned the
    /// dropped entries, three kept ones below the cut, so the floor is the oldest kept, 11 — the carry's 9 gave 14.583334.
    /// </summary>
    /// <param name="seed">The sweep's seed.</param>
    /// <param name="extended">Whether the seed is odd, with round 10's shapes.</param>
    /// <param name="frame">The window's start and the frame asked.</param>
    /// <param name="floor">The engine model's oldest origin entry there, the held target and the floor.</param>
    [TestCase(63, true, 146, 126)]
    [TestCase(86, false, 98, 11)]
    public void TargetFor_AViewerWindowWhoseTrimDroppedEntries_FloorsWhereTheEngineDoes(
        int seed, bool extended, int frame, int floor)
    {
        byte[] demo = Generate(new Random(seed), extended, out int last, out Dictionary<int, int> packets);
        ScenePropTrack whole = Prop(DemoTimeline.Build(demo, models: Facts));
        Dictionary<string, double?[]> oldest = [];
        EngineInterpolationModel.Run(whole, packets, last, oldest: oldest);
        oldest[EngineInterpolationModel.Compared[0]][frame].ShouldBe(floor, "the engine model's oldest entry");

        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 16, new WindowSettings(), models: Facts)
            .ShouldNotBeNull();
        ScenePropTrack windowed = Prop(walk.Window(frame, frame + 15));

        foreach (ScenePropTrack track in (ReadOnlySpan<ScenePropTrack>)[whole, windowed])
        {
            (InterpolatedHistory history, ScenePropTrack.HistoryVariable variable) = Member(track, 0);
            (track.TargetFor(history, frame, track.Interpolation, variable, out int? kept, out double _), kept)
                .ShouldBe(((double)floor, (int?)floor));
            track.SmoothVelocityAt(frame, track.Interpolation).ShouldBe((0f, 0f, 0f));
        }
    }

    /// <summary>
    /// A re-arm's settle asks a pair whose third sample a reach-1 trim dropped (the B920 port onto B891, the sweep's seed
    /// 90): re-armed at 116, the cycle's frame 124 brackets (66, newer) with the engine still holding entries back to 55,
    /// so its third sample differs and the frame does not settle; the window, holding nothing live before 66, read the pair
    /// alone as settled and held 66 at 125. The trim's carried entry before its oldest is that third sample.
    /// </summary>
    [Test]
    public void TargetFor_AReachOneWindowWithoutItsThirdSample_AnswersAsTheWholeTimeline()
    {
        byte[] demo = Generate(new Random(90), extended: false, out int last, out Dictionary<int, int> packets);
        ScenePropTrack whole = Prop(DemoTimeline.Build(demo, models: Facts));
        Dictionary<string, double?[]> oldest = [];
        EngineInterpolationModel.Run(whole, packets, last, oldest: oldest);
        oldest[EngineInterpolationModel.Compared[1]][125].ShouldBe(55d, "the engine model: entries below 66 still held");

        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 16, 60, 1, models: Facts).ShouldNotBeNull();
        ScenePropTrack windowed = Prop(walk.Window(114, 129));

        foreach (ScenePropTrack track in (ReadOnlySpan<ScenePropTrack>)[whole, windowed])
        {
            (InterpolatedHistory history, ScenePropTrack.HistoryVariable variable) = Member(track, 1);
            track.TargetFor(history, 125, track.Interpolation, variable).ShouldBe(67d);
        }
    }

    /// <summary>
    /// A re-send stamped 40 to 110 ticks back flushes the three entries the engine's last prune kept, and its bracket
    /// then has no third sample (B920 round 10): the whole timeline read entries the engine had pruned, as a spline's
    /// third sample, where the viewer's windows had dropped them. Seed 213's re-send at 185 is stamped 68 back, seed
    /// 353's at 135 63 back; their pair is the re-send alone with nothing older held, so the velocity is 0.
    /// Red with `ScenePropTrack.ExposedBelowACut` answering false: 0.15873016 and 21.875002.
    /// </summary>
    /// <param name="seed">The sweep's seed, with round 10's shapes.</param>
    /// <param name="frame">The frame after the re-send.</param>
    [TestCase(213, 186)]
    [TestCase(353, 135)]
    public void SmoothVelocityAt_AfterADeepReStamp_ReadsNoPrunedEntry(int seed, int frame)
    {
        ScenePropTrack whole = Prop(
            DemoTimeline.Build(Generate(new Random(seed), extended: true, out int _), models: Facts));

        whole.SmoothVelocityAt(frame, whole.Interpolation).ShouldBe((0f, 0f, 0f));
    }

    /// <summary>
    /// The drawn origin after a deep re-stamp (B920 round 10, seed 1): the re-send at 139 is stamped 50, and the pair
    /// at frame 142 is 50 and 102, both 0.265625. The engine holds nothing older, so it draws the pair's value; the
    /// whole timeline drew 0.09476727 through the pruned third sample. Red with `ExposedBelowACut` answering false.
    /// </summary>
    [Test]
    public void PropsAt_AfterADeepReStamp_DrawsThePairWithoutAPrunedThirdSample()
    {
        DemoTimeline whole = DemoTimeline.Build(Generate(new Random(1), extended: true, out int _), models: Facts);
        List<SceneProp> drawn = [];
        whole.PropsAt(142, drawn);

        drawn.Single(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex).Pose.X.ShouldBe(0.265625f);
    }

    /// <summary>
    /// Round 9's F1: a reach that grew moved a cut back, and a window's re-arm walk (`HeldChain`) never finished.
    /// Seed 366 is the one that hangs with the cuts not held monotone (round 10, measured; round 9's seed 44 no longer
    /// does). Its three walks and every window's answers end under a timeout and match.
    /// </summary>
    [Test]
    public void Window_ASeedWhoseViewerReachGrows_AnswersWithinTheTimeout()
    {
        Tally tally = new();

        Task.Run(() => Sweep(366, tally)).Wait(SeedTimeout).ShouldBeTrue("seed 366's windows answered");
        tally.Compared.ShouldNotBeEmpty();
        tally.Mismatches.ShouldBeEmpty();
    }

    /// <summary>
    /// A clock slammed back 40 ticks at 100, long after the first checkpoint at 16, is the whole demo's greatest lag, so the
    /// trim must keep it from the first checkpoint on. The walk learns it before decoding (the clock pass) and decodes the
    /// demo once; it walked twice when only the end of a first walk knew the lag (B920, walk once). Every window still
    /// draws as the whole timeline and asks the same origin target at every frame it answers. That comparison is a
    /// guard, not this test's instrument: trimming every checkpoint to its own tick, track and output alike, leaves it
    /// green here (the trim keeps every entry the engine's list holds, and this prop's draws need nothing else), and
    /// only `Window_GeneratedTracksAtEveryCheckpoint_AnswerAsTheWholeTimeline` reddens. The passes and the reach are the
    /// instrument: a clock pass answering no lag walks twice, which fails the passes.
    /// </summary>
    [Test]
    public void Walk_ALagThatGrowsAfterTheFirstCheckpoint_DecodesOnceAndAnswersAsTheWholeTimeline()
    {
        List<SweptFrame> frames = [];

        for (int tick = 2; tick <= LastTick; tick += 2)
        {
            int server = tick - (tick >= 100 ? 40 : 0);
            float x = tick % 64 / 64f;
            frames.Add(new SweptFrame(tick, server, server, x, x, null, null, x, Listed: true));
        }

        byte[] demo = SyntheticAnimatingProp.SweptDemo([], frames, []);
        DemoTimeline whole = DemoTimeline.Build(demo, models: Facts);
        ScenePropTrack all = Prop(whole);
        all.Clock.MostLagThrough(LastTick).ShouldBe(40, "the control: the slam is the demo's lag");

        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 16, new WindowSettings(), models: Facts)
            .ShouldNotBeNull();
        walk.Passes.ConvertAll(pass => pass.Pass).ShouldBe(["clock", "walk"]);
        walk.Covers(new WindowSettings()).ShouldBeTrue("the clock pass's reach is what the walk's end facts need");
        walk.Reach.TrackTicks.ShouldBeGreaterThan(40, "the lag is kept from the first checkpoint on");

        List<string> differ = [];
        int compared = 0;

        foreach (int start in walk.Ticks.Where(tick => tick > 20 && tick + 15 <= LastTick))
        {
            DemoTimeline window = walk.Window(start, start + 15);
            ScenePropTrack windowed = Prop(window);

            // The whole timeline seeks to the window's start as the window does, as the sweep's windows are compared (B921).
            Drawn(whole, LastTick);

            for (int tick = start; tick <= start + 15; tick++)
            {
                compared++;
                string expected = $"{Drawn(whole, tick)} {Target(all, all.Simulation, tick, ScenePropTrack.OriginVariable)}";
                string actual = $"{Drawn(window, tick)} {Target(windowed, windowed.Simulation, tick, ScenePropTrack.OriginVariable)}";

                if (!string.Equals(expected, actual, StringComparison.Ordinal))
                {
                    differ.Add($"window {start}, frame {tick}: {actual} for {expected}");
                }
            }
        }

        compared.ShouldBeGreaterThan(100, "the control: windows compared across the slam");
        differ.ShouldBeEmpty();
    }

    /// <summary>
    /// B921 (OPEN): a seek draws what playing to the same tick draws (D270), bit for bit. The playthrough asks every
    /// frame in order on one timeline; the seeks are the whole timeline asked the last frame first, a fresh one asked
    /// the frame alone, and every viewer-reach window from its checkpoint. Seed 32 is red (round 12, measured): the
    /// window from 146 draws 0.953125 at 147 and 163, the playthrough 0.95312506. Seed 8, round 9's other case, no
    /// longer differs on any of the three routes.
    /// </summary>
    /// <param name="seed">The sweep's seed.</param>
    [Explicit("red: B921 is open, a seek and a playthrough differ by one ulp on a settled origin")]
    [TestCase(32)]
    public void PropsAt_ASeekAndAPlaythroughToEachFrame_DrawAlike(int seed)
    {
        byte[] demo = Generate(new Random(seed), extended: false, out int last);
        DemoTimeline played = DemoTimeline.Build(demo, models: Facts);
        DemoTimeline sought = DemoTimeline.Build(demo, models: Facts);
        DemoTimeline.Checkpoints walk = DemoTimeline.Checkpoints.Walk(demo, 16, new WindowSettings(), models: Facts)
            .ShouldNotBeNull();
        string[] playing = [.. Enumerable.Range(0, last + 1).Select(tick => Drawn(played, tick))];
        List<string> differ = [];

        for (int tick = 1; tick <= last; tick++)
        {
            Drawn(sought, last);
            Note("the whole timeline sought back", tick, Drawn(sought, tick));
            Note("the whole timeline sought forward", tick, Drawn(DemoTimeline.Build(demo, models: Facts), tick));
        }

        foreach (int start in walk.Ticks.Where(tick => tick > 20 && tick + 15 <= last))
        {
            DemoTimeline window = walk.Window(start, start + 15);

            for (int tick = start; tick <= start + 15; tick++)
            {
                Note($"the window from {start}", tick, Drawn(window, tick));
            }
        }

        differ.ShouldBeEmpty();

        void Note(string route, int tick, string drawn)
        {
            if (!string.Equals(playing[tick], drawn, StringComparison.Ordinal))
            {
                differ.Add($"{route}, frame {tick}: {drawn} for the playthrough's {playing[tick]}");
            }
        }
    }

    /// <summary>
    /// The cost of round 12's checks on a lagging and paused track (round 11, Sonnet and Gemini): one dense prop over
    /// a demo of <c>COST_TICKS</c> ticks (default 20000), the clock 30 ticks behind for 150 of every 300, the server
    /// paused 40 ticks in every 1000, written to <c>COST_OUT</c> for the `timeline-windows {demo} 2 60 cost` probe to
    /// walk as the viewer walks it (`docs/RISKS.md` B920 round 12).
    /// </summary>
    [Test]
    [Explicit("writes a demo for a measurement")]
    public void SweptDemo_ALaggingAndPausedTrack_WritesTheDemo()
    {
        int ticks = int.Parse(
            Environment.GetEnvironmentVariable("COST_TICKS") ?? "20000", CultureInfo.InvariantCulture);

        // The control: the same track on time and never paused, so a cost the lag adds shows against it.
        bool plain = Environment.GetEnvironmentVariable("COST_PLAIN") == "1";
        List<SweptFrame> frames = [];
        List<(int, INetMessage)> pauses = [];
        float x = 0f;
        int pausedFor = 0;

        for (int tick = 2; tick <= ticks; tick += 2)
        {
            bool paused = !plain && tick % 1000 is > 500 and <= 540;
            pausedFor += paused ? 2 : 0;
            int server = tick - (!plain && (tick / 150) % 2 == 1 ? 30 : 0) - pausedFor;

            if (!plain && tick % 1000 == 500)
            {
                pauses.Add((tick, new SetPauseMessage(true)));
            }
            else if (!plain && tick % 1000 == 540)
            {
                pauses.Add((tick, new SetPauseMessage(false)));
            }

            x = paused || tick % 100 > 80 ? x : (x + (1 / 64f)) % 1f;
            frames.Add(new SweptFrame(tick, server, server, x, x, null, null, x, !paused));
        }

        byte[] demo = SyntheticAnimatingProp.SweptDemo([], frames, [.. pauses]);
        string path = Environment.GetEnvironmentVariable("COST_OUT") ?? "lagging.dem";

        System.IO.File.WriteAllBytes(path, demo);
        new System.IO.FileInfo(path).Length.ShouldBe(demo.Length);
    }

    /// <summary>
    /// B922 (OPEN), found by round 12's second deep re-stamp: seed 399 re-stamps at 149 to 20, below every entry, and
    /// the clock steps back 12 ticks at 150. The engine re-arms on that back-step (`c_baseentity.cpp:861-873`) and
    /// interpolates at the frame's target, 52, bracketed by 86 and 20 of one value, so it settles there; the whole
    /// timeline answers 52, as the engine model does, and the viewer-reach window from 146 holds 20 (the origin and the
    /// cycle, 13 frames). The drawn pose is the same; the target, and what reads it after, are not.
    /// </summary>
    [Test]
    [Explicit("red: B922 is open, a window holds a deep re-stamp's changetime across a back-step re-arm")]
    public void Window_ASecondDeepReStampBeforeASecondStep_AnswersAsTheWholeTimeline()
    {
        Tally tally = new();

        Sweep(399, tally, secondDeep: true);

        tally.Mismatches.ShouldBeEmpty(string.Join(
            Environment.NewLine,
            tally.Mismatches.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}: {pair.Value.Count}, first {pair.Value.First}")));
    }

    /// <summary>One seed's track under the three walks.</summary>
    private static void Sweep(int seed, Tally tally, bool secondDeep = false)
    {
        byte[] demo = Generate(new Random(seed), extended: seed % 2 == 1, out int last, secondDeep);
        DemoTimeline whole = DemoTimeline.Build(demo, models: Facts);
        ScenePropTrack all = Prop(whole);

        foreach (int reach in (ReadOnlySpan<int>)[0, MiddleReach, 1])
        {
            bool viewer = reach == 0;
            string walked = viewer ? "viewer reach" : $"reach {reach}";
            DemoTimeline.Checkpoints walk = (viewer
                ? DemoTimeline.Checkpoints.Walk(demo, 16, new WindowSettings(), models: Facts)
                : DemoTimeline.Checkpoints.Walk(demo, 16, 60, reach, models: Facts)).ShouldNotBeNull();

            foreach (int start in walk.Ticks.Where(tick => tick > 20 && tick + 15 <= last))
            {
                DemoTimeline window = walk.Window(start, start + 15);
                ScenePropTrack windowed = Prop(window);

                if (viewer && windowed.Simulation.Count < all.Simulation.Count)
                {
                    tally.Trimmed++;
                }

                // The whole timeline seeks to the window's start as the window does: a sample taken after a seek can
                // differ from the playthrough's by itself, by a float's last bit on a settled origin (B921), which is
                // not the window's question.
                Drawn(whole, last);

                for (int tick = start; tick <= start + 15; tick++)
                {
                    string at = $"seed {seed}, window {start}, frame {tick}";

                    // A fixed reach answers every target where it covers the frame's delay and the clock's lag, as the
                    // viewer's does everywhere; past that only a held one.
                    bool covered = viewer ||
                        (reach > 1 && all.Interpolation.TicksAt(tick) + all.Clock.MostLagThrough(tick) <= reach);

                    CompareTarget("origin target", all.Simulation, windowed.Simulation, ScenePropTrack.OriginVariable);
                    CompareTarget(
                        "cycle target", all.AnimationHistory, windowed.AnimationHistory, ScenePropTrack.CycleVariable);
                    CompareTarget(
                        "controller target", all.ControllerHistory, windowed.ControllerHistory,
                        ScenePropTrack.WholeVariable);

                    if (reach != 1)
                    {
                        Note(
                            "layer life", $"{all.LayerHistoryAt(0, tick) is null}",
                            $"{windowed.LayerHistoryAt(0, tick) is null}");
                    }

                    if (all.LayerHistoryAt(0, tick) is { } layer &&
                        windowed.LayerHistoryAt(0, tick) is { } windowedLayer)
                    {
                        CompareTarget("layer target", layer, windowedLayer, ScenePropTrack.WholeVariable);
                    }

                    // The velocity reads entries around the target: with one tick of reach only a held target's is
                    // carried, and a plain target precedes what the window kept. Nor one after the clock set back
                    // further than that tick: its flush makes the third sample an entry older than the one live
                    // entry a trim carries, which a reach covering the lag keeps (the viewer's walk).
                    string expectedVelocity = $"{all.SmoothVelocityAt(tick, all.Interpolation)}";
                    string actualVelocity = $"{windowed.SmoothVelocityAt(tick, windowed.Interpolation)}";

                    if (covered || (Held(all, all.Simulation, ScenePropTrack.OriginVariable, tick) &&
                                    all.Clock.MostLagThrough(tick) <= reach))
                    {
                        Note("velocity", expectedVelocity, actualVelocity);
                    }
                    else if (reach == 1 && !string.Equals(expectedVelocity, actualVelocity, StringComparison.Ordinal))
                    {
                        // The control: entries a reach of one tick dropped, which the comparison must see.
                        tally.Control++;
                    }

                    if (viewer)
                    {
                        Note("pose", Drawn(whole, tick), Drawn(window, tick));
                    }

                    // With one tick of reach a plain target, and a pruned floor, read entries the reach excludes by
                    // design; only a held target is carried, so only that is asked there, from either side.
                    void CompareTarget(
                        string member, InterpolatedHistory wholeHistory, InterpolatedHistory windowedHistory,
                        ScenePropTrack.HistoryVariable variable)
                    {
                        if (covered)
                        {
                            Note(
                                member,
                                Target(all, wholeHistory, tick, variable),
                                Target(windowed, windowedHistory, tick, variable));
                            return;
                        }

                        if (!Held(all, wholeHistory, variable, tick) &&
                            !Held(windowed, windowedHistory, variable, tick))
                        {
                            return;
                        }

                        // No re-arm past a fixed reach is skipped any more (round 12): round 10's seed 380 answers
                        // since the re-arm walk and the held branch's first listing. The control: held targets a
                        // reach of one tick compares after a clock step since the latest change.
                        if (reach == 1 &&
                            wholeHistory.LatestChange(tick, variable.First, variable.Count) is { } latest &&
                            all.Clock.NextChangeAfter(latest) is { } stepped && stepped <= tick)
                        {
                            tally.HeldAfterAStep++;
                        }

                        Note(
                            member,
                            Target(all, wholeHistory, tick, variable),
                            Target(windowed, windowedHistory, tick, variable));
                    }

                    void Note(string member, string expected, string actual)
                    {
                        string key = $"{walked}, {member}";
                        tally.Compared[key] = tally.Compared.GetValueOrDefault(key) + 1;

                        if (string.Equals(expected, actual, StringComparison.Ordinal))
                        {
                            return;
                        }

                        // A long value from its first difference on.
                        int from = 0;

                        while (from < expected.Length && from < actual.Length && expected[from] == actual[from])
                        {
                            from++;
                        }

                        from = from > 40 ? from - 20 : 0;
                        tally.Mismatches.TryGetValue(key, out (int Count, string? First) seen);
                        tally.Mismatches[key] =
                            (seen.Count + 1, seen.First ?? $"{at}: {actual[from..]} for {expected[from..]}");
                    }
                }
            }
        }
    }

    /// <summary>A history's target at a frame, as its track's own schedule asks it, bit for bit.</summary>
    private static string Target(
        ScenePropTrack track, InterpolatedHistory history, int tick, ScenePropTrack.HistoryVariable variable) =>
        track.TargetFor(history, tick, track.Interpolation, variable).ToString("R", CultureInfo.InvariantCulture);

    /// <summary>Whether a track holds a variable's target at its latest change's time.</summary>
    /// <remarks>The plain target is the one `TargetFor` started from, carried, not recomputed here (B243).</remarks>
    private static bool Held(
        ScenePropTrack track, InterpolatedHistory history, ScenePropTrack.HistoryVariable variable, int tick)
    {
        double target = track.TargetFor(history, tick, track.Interpolation, variable, out int? floor, out double plain);

        // A pruned floor reads the entries the rise's pruning left, not a carry.
        return floor is null && BitConverter.DoubleToInt64Bits(target) != BitConverter.DoubleToInt64Bits(plain) &&
            history.LatestChangeTime(tick, variable.First, variable.Count) is { } changed &&
            BitConverter.DoubleToInt64Bits(changed) == BitConverter.DoubleToInt64Bits(target);
    }

    /// <summary>One of the members a pinned case asks.</summary>
    private static (InterpolatedHistory History, ScenePropTrack.HistoryVariable Variable) Member(
        ScenePropTrack track, int member) =>
        member switch
        {
            0 => (track.Simulation, ScenePropTrack.OriginVariable),
            1 => (track.AnimationHistory, ScenePropTrack.CycleVariable),
            _ => (track.ControllerHistory, ScenePropTrack.WholeVariable),
        };

    /// <summary>Everything the prop draws at a frame, bit for bit, or why it is not drawn.</summary>
    private static string Drawn(DemoTimeline timeline, int tick)
    {
        List<SceneProp> drawn = [];
        timeline.PropsAt(tick, drawn);

        if (drawn.FirstOrDefault(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex) is not { } prop)
        {
            return "not drawn";
        }

        ScenePose pose = prop.Pose;

        return string.Join(
            " | ",
            pose.ToString(),
            string.Join(",", pose.PoseParameters.Select(Bits)),
            string.Join(",", pose.BoneControllers.Select(Bits)),
            string.Join(",", pose.Layers),
            string.Join(",", pose.LayerElements));

        static string Bits(float value) => BitConverter.SingleToInt32Bits(value).ToString(CultureInfo.InvariantCulture);
    }

    internal static ScenePropTrack Prop(DemoTimeline timeline) =>
        timeline.Props.Single(track => track.EntityIndex == SyntheticAnimatingProp.EntityIndex);

    /// <summary>
    /// A seeded track: frames every tick to 10 and every second tick to <see cref="LastTick"/>, each a packet so a
    /// checkpoint can fall anywhere, listing the prop every 2, 4 or 12 ticks from 20 with some listings skipped.
    /// </summary>
    /// <param name="random">The seeded source.</param>
    /// <param name="extended">
    /// Whether to add round 10's shapes, drawn from a second source so the round-9 shape of a seed is unchanged.
    /// </param>
    /// <param name="last">The last frame's tick.</param>
    /// <param name="secondDeep">
    /// Whether an extended seed that steps twice may re-stamp deep a second time, before the second step (round 12):
    /// off in the sweep while B922 is open
    /// (<see cref="Window_ASecondDeepReStampBeforeASecondStep_AnswersAsTheWholeTimeline"/>).
    /// </param>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] Generate(Random random, bool extended, out int last, bool secondDeep = false) =>
        Generate(random, extended, out last, out _, secondDeep);

    /// <summary>
    /// <see cref="Generate(Random, bool, out int, bool)"/>, and each packet's `net_Tick` by its demo tick, which the
    /// engine model prunes a latch at (round 14, item 4).
    /// </summary>
    /// <param name="random">The seeded source.</param>
    /// <param name="extended">Whether to add round 10's shapes.</param>
    /// <param name="last">The last frame's tick.</param>
    /// <param name="packets">Each packet's demo tick and `net_Tick`.</param>
    /// <param name="secondDeep">Whether a second deep re-stamp may come.</param>
    /// <returns>The demo's bytes.</returns>
    internal static byte[] Generate(
        Random random, bool extended, out int last, out Dictionary<int, int> packets, bool secondDeep = false)
    {
        int every = Pick(random, 2, 4, 12);
        bool resent = random.Next(3) == 0;

        // The clock: none, or a step of the lag at an even tick (positive is back, below 10 a drift, not a slam).
        int lagStep = random.Next(3) == 0 ? 0 : Pick(random, -20, -6, 6, 15, 40, 60);
        int stepAt = 2 * random.Next(Math.Max(7, (lagStep / 2) + 5), 60);

        // Each variable: absent, sparse (a change at about one listing in eight) or dense until a random tick.
        Shape origin = Shape.Draw(random, mayBeAbsent: false);
        Shape cycle = Shape.Draw(random, mayBeAbsent: true);
        Shape controller = Shape.Draw(random, mayBeAbsent: true);
        Shape weight = Shape.Draw(random, mayBeAbsent: true);

        // The overlay's lives: from a listing to a listing, ended by a length of 0, maybe begun again.
        int born = random.Next(1, 60);
        int dies = born + random.Next(10, 120);
        int reborn = random.Next(2) == 0 ? int.MaxValue : dies + random.Next(4, 60);

        List<(int, SetConVarMessage)> conVars = [];

        if (random.Next(4) == 0)
        {
            conVars.Add((2, Ratio(5)));
        }

        if (random.Next(3) != 0)
        {
            conVars.Add((2 * random.Next(12, 80), Ratio(10)));
        }

        Extras extras = extended ? Extras.Draw(new Random(random.Next()), secondDeep) : Extras.None;
        List<(int, INetMessage)> after = [];

        if (extras.PauseAt != int.MaxValue)
        {
            after.Add((extras.PauseAt, new SetPauseMessage(true)));

            if (extras.UnpauseAt != int.MaxValue)
            {
                after.Add((extras.UnpauseAt, new SetPauseMessage(false)));
            }
        }

        float x = 0f;
        float cycleValue = 0.1f;
        float controllerValue = 0.2f;
        float weightValue = 0.8f;
        bool alive = false;
        bool away = false;
        List<SweptFrame> frames = [];

        foreach (int tick in
                 Enumerable.Range(1, 10).Concat(Enumerable.Range(6, (LastTick / 2) - 5).Select(half => half * 2)))
        {
            // A paused server is frozen: its `net_Tick` holds and it sends nothing, so it resumes behind by the pause.
            bool paused = tick > extras.PauseAt && tick <= extras.UnpauseAt;
            int pausedFor = Math.Max(0, Math.Min(tick, extras.UnpauseAt) - extras.PauseAt);
            int server = tick - (tick >= stepAt ? lagStep : 0) - (tick >= extras.SecondStepAt ? extras.SecondStep : 0) -
                pausedFor;
            bool listed = !paused && (tick <= 20 || ((tick - 20) % every == 0 && random.Next(8) != 0));

            // Leaving the PVS, then entering it again with everything restated.
            EntityUpdateType kind = EntityUpdateType.Delta;

            if (listed && tick == extras.LeavesAt)
            {
                (kind, away) = (EntityUpdateType.Leave, true);
            }
            else if (listed && away && tick >= extras.EntersAt)
            {
                (kind, away) = (EntityUpdateType.Enter, false);
            }
            else if (away)
            {
                listed = false;
            }

            if (listed)
            {
                x = origin.Next(random, tick, x);
                cycleValue = cycle.Next(random, tick, cycleValue);
                controllerValue = controller.Next(random, tick, controllerValue);
                weightValue = weight.Next(random, tick, weightValue);
            }

            bool lives = weight.Present && ((tick >= born && tick < dies) || tick >= reborn);
            int? length = listed && alive && !lives ? 0 : null;
            alive = listed ? lives : alive;

            SweptFrame frame = new(
                tick,
                server,
                server,
                x,
                cycle.Present && listed ? cycleValue : null,
                listed && lives ? weightValue : null,
                length,
                controller.Present && listed ? controllerValue : null,
                listed,
                kind);

            frames.Add(frame);

            // A re-send the tick after, stamped below the frame before it, which flushes it
            // (`interpolatedvar.h:709-714`); or, once, stamped 40 to 110 ticks back, below every entry a trim keeps
            // (round 10). Drawn every frame, so a seed's round-9 shape is unchanged.
            int shallow = server - Pick(random, 1, 2, 6);
            bool deep = tick == extras.DeepAt || tick == extras.SecondDeepAt;
            int stamped = deep ? server - extras.DeepBy : shallow;

            if ((resent || deep) && listed && kind == EntityUpdateType.Delta && tick >= 20 &&
                stamped >= EntityState.NetworkBase(server + 1, SyntheticAnimatingProp.EntityIndex))
            {
                frames.Add(
                    frame with { Tick = tick + 1, ServerTick = server + 1, Simulated = stamped, OverlayLength = null });
            }
        }

        last = frames[^1].Tick;
        packets = Packets(frames);
        return SyntheticAnimatingProp.SweptDemo([.. conVars], frames, [.. after]);
    }

    /// <summary>Each frame's demo tick and its packet's `net_Tick`: every swept frame is one packet.</summary>
    internal static Dictionary<int, int> Packets(IEnumerable<SweptFrame> frames) =>
        frames.ToDictionary(frame => frame.Tick, frame => frame.ServerTick);

    private static int Pick(Random random, params int[] choices) => choices[random.Next(choices.Length)];

    /// <summary>`sv_client_min_interp_ratio` and `sv_client_max_interp_ratio`, which pin the watcher's ratio.</summary>
    internal static SetConVarMessage Ratio(int ratio) => new(
    [
        new KeyValuePair<string, string>("sv_client_min_interp_ratio", $"{ratio}"),
        new KeyValuePair<string, string>("sv_client_max_interp_ratio", $"{ratio}"),
    ]);

    /// <summary>What the sweep compared, how many differed, and its controls.</summary>
    private sealed class Tally
    {
        public Dictionary<string, (int Count, string? First)> Mismatches { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Compared { get; } = new(StringComparer.Ordinal);

        public int Trimmed { get; set; }

        public int Control { get; set; }

        /// <summary>Held targets a reach of one tick compared after a clock step since the latest change.</summary>
        public int HeldAfterAStep { get; set; }

        /// <summary>Adds one seed's tally, which ran on its own so a seed that hangs writes nothing here.</summary>
        public void Add(Tally seed)
        {
            foreach ((string key, (int Count, string? First) value) in seed.Mismatches)
            {
                (int count, string? first) = Mismatches.GetValueOrDefault(key);
                Mismatches[key] = (count + value.Count, first ?? value.First);
            }

            foreach ((string key, int value) in seed.Compared)
            {
                Compared[key] = Compared.GetValueOrDefault(key) + value;
            }

            Trimmed += seed.Trimmed;
            Control += seed.Control;
            HeldAfterAStep += seed.HeldAfterAStep;
        }
    }

    /// <summary>
    /// Round 10's shapes, each drawn or not: a second clock step, one re-send 40 to 110 ticks back, a server pause
    /// (maybe never lifted), and a stay outside the PVS. <see cref="int.MaxValue"/> is never.
    /// </summary>
    private readonly record struct Extras(
        int SecondStepAt, int SecondStep, int DeepAt, int DeepBy, int PauseAt, int UnpauseAt, int LeavesAt,
        int EntersAt, int SecondDeepAt = int.MaxValue)
    {
        public static Extras None { get; } = new(
            int.MaxValue, 0, int.MaxValue, 0, int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);

        public static Extras Draw(Random random, bool secondDeep)
        {
            bool stepTwice = random.Next(2) == 0;
            bool deep = random.Next(2) == 0;
            bool pause = random.Next(3) == 0;
            bool leave = random.Next(3) == 0;
            int pauseAt = 2 * random.Next(30, 85);
            int leavesAt = 20 + (4 * random.Next(5, 30));
            int secondStepAt = stepTwice ? 2 * random.Next(60, 90) : int.MaxValue;
            Extras drawn = new(
                secondStepAt,
                Pick(random, -15, 12, 30),
                deep ? 2 * random.Next(60, 95) : int.MaxValue,
                random.Next(40, 111),
                pause ? pauseAt : int.MaxValue,
                pause && random.Next(4) != 0 ? pauseAt + (2 * random.Next(2, 15)) : int.MaxValue,
                leave ? leavesAt : int.MaxValue,
                leave ? leavesAt + (2 * random.Next(3, 20)) : int.MaxValue);

            // A second deep re-stamp 2 to 20 ticks before the second step (round 12, Fable's low), drawn last so the
            // round-10 shapes of a seed are unchanged.
            return secondDeep && stepTwice && random.Next(2) == 0
                ? drawn with { SecondDeepAt = secondStepAt - (2 * random.Next(1, 11)) }
                : drawn;
        }
    }

    /// <summary>How one variable changes: never sent, sparsely, or at every listing until it rests.</summary>
    private readonly record struct Shape(bool Present, bool Dense, int RestsAt)
    {
        public static Shape Draw(Random random, bool mayBeAbsent) => new(
            !mayBeAbsent || random.Next(3) != 0, random.Next(2) == 0, random.Next(10, 160));

        /// <summary>The value at a listing: a new one at a change, the same otherwise.</summary>
        public float Next(Random random, int tick, float value)
        {
            bool changes = Present && (Dense ? tick < RestsAt : random.Next(8) == 0);

            // Values on a 1/64 grid inside 0 to 1 (or growing, for the origin), so the wire carries them exactly.
            return changes ? (value + ((1 + random.Next(8)) / 64f)) % 1f : value;
        }
    }
}
