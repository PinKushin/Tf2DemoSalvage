using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **What the timeline draws against a model of the engine** (B920 round 12, D269; round 14 compares the drawn
/// values): the sweep's seeds played through, every frame, the value <see cref="EngineInterpolationModel"/> computes
/// for each variable against the one <see cref="DemoTimeline.PropsAt"/> drew, bit for bit. The checkpoint sweep can
/// only see a window differ from the whole timeline; this sees the timeline differ from the engine.
/// </summary>
public sealed class EngineInterpolationOracleConformanceTests
{
    private const int Seeds = 400;

    /// <summary>The first seed generated with a second deep re-stamp.</summary>
    private const int SecondDeepSeeds = 1000;

    /// <summary>
    /// A filed and open class: a settled origin re-blended after a latch that changed nothing (B864, OPEN). The
    /// cycle and the controllers draw their live value there (`ScenePropTrack.LiveDrawn`); the origin has no such path.
    /// </summary>
    private static readonly string B864 =
        "origin, engine not interpolating, " + EngineInterpolationModel.QuietKey("origin");

    /// <summary>The other filed and open class: the engine extrapolates past the head where the timeline holds it.</summary>
    private const string B866 = "B866";

    /// <summary>
    /// The third: a back-step after a frame the overlay alone kept listed re-arms what the timeline, which lists an
    /// entity only for its origin, angles, cycle and pose parameters, holds (B924, OPEN).
    /// </summary>
    private const string B924 = "B924";

    /// <summary>
    /// The fourth: a settled variable one ulp from the engine's (B925, OPEN). The engine holds what its settle frame
    /// wrote, a spline or lerp of equal values that need not be exact (`interpolatedvar.h:1420-1458`); the timeline
    /// draws the entry. Keyed by the size of the difference on a frame the engine is not interpolating, which is a
    /// ceiling: a different mechanism one ulp apart there would be filed with it.
    /// </summary>
    private const string B925 = "B925";

    /// <summary>The control on the model's input: each latch's packet clock as the timeline carried it.</summary>
    private const string PacketClock = "packet clock";

    /// <summary>A frame drawn between two ticks, no packet read: compared, and named in a mismatch's key.</summary>
    private const string BetweenTicks = "between ticks";

    /// <summary>
    /// Every generated track draws every compared variable at every frame as the engine model does, but for the
    /// filed classes (<see cref="B864"/>, <see cref="B866"/>, <see cref="B924"/>), which are counted, not compared.
    /// </summary>
    [Test]
    public void PropsAt_GeneratedTracksAtEveryFrame_DrawWhatTheEngineModelDraws()
    {
        Tally tally = Sweep();

        // The instrument's controls: every member compared, frames refused by their latch and paused, every latch's
        // packet clock, and every shape the model
        // must meet — a back-step re-arm, a pause, frames off the list after one, a deep flush, a spline, an
        // extrapolation, and a frame only the overlay kept listed.
        foreach (string name in EngineInterpolationModel.Compared.Append(EngineInterpolationModel.Refused)
                     .Append(EngineInterpolationModel.Paused).Append(PacketClock))
        {
            tally.Compared.GetValueOrDefault(name).ShouldBeGreaterThan(0, $"compared: {name}");
        }

        foreach (string happened in (ReadOnlySpan<string>)
                 [
                     "re-arm", EngineInterpolationModel.Paused, EngineInterpolationModel.OffSincePause, "deep flush",
                     "hermite", "extrapolated", "listed by a layer", EngineInterpolationModel.LatchInAPause,
                 ])
        {
            tally.Events.GetValueOrDefault(happened).ShouldBeGreaterThan(0, $"the model met: {happened}");
        }

        // The filed classes, each bound to its variable and pinned to its count (B920 round 16, item 10): an excuse
        // that grows, moves to another variable or vanishes is a change to explain, and nothing else differs.
        // The B920 port onto B891 carried these from the model's own tally, every class at or below B920's: the cycle's
        // one B925 frame after a latch that changed nothing and 2 + 17 of the origin's now draw what the engine draws
        // (which of the port's rules each owes is not attributed).
        TestContext.Out.WriteLine(Describe(tally.Mismatches));
        tally.Mismatches.Select(pair => $"{pair.Key}: {pair.Value.Count}").Order(StringComparer.Ordinal).ShouldBe(
        [
            "controller, B924: 6",
            "controller, engine not interpolating, B866: 101",
            "controller, engine not interpolating, B925: 7",
            "controller, engine not interpolating, paused, B866: 6",
            "cycle, engine not interpolating, B866: 87",
            "cycle, engine not interpolating, B925: 20",
            "origin, B924: 8",
            "origin, engine not interpolating, B866: 79",
            "origin, engine not interpolating, B925: 26",
            "origin, engine not interpolating, origin after a latch that changed nothing, B925: 338",
            "origin, engine not interpolating, origin after a latch that changed nothing: 911",
            "origin, engine not interpolating, paused, B866: 6",
        ]);
        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// The seeds that first showed each class the oracle found, one case each, so a regression names its class.
    /// Round 12: 147, a listed frame's cut after the cut a rise is measured from (the floor took one frame's three);
    /// 183, frames paused and off the list after a pause pruned nothing; 301, a change `ShouldInterpolate` refused
    /// settles from its first listing; 11, a back-step re-arms a settled cycle and controllers. Round 14: 3, a created
    /// entity's controllers draw the history's zeroed seed; 13, a latch prunes on its packet's clock; 7, a server-paused
    /// frame keeps the last interpolated animation members; 93, the drawn frame's own latch and a latch cut above it.
    /// Round 16, with the refused latches' frames compared: 1085, a PVS entry's refused latch after a pause leaves the
    /// entity off the list; 11 again, the next listed frame is the entity's, not the next listing's.
    /// </summary>
    /// <param name="seed">The sweep's seed.</param>
    [TestCase(1085)]
    [TestCase(147)]
    [TestCase(183)]
    [TestCase(301)]
    [TestCase(11)]
    [TestCase(3)]
    [TestCase(13)]
    [TestCase(7)]
    [TestCase(93)]
    public void PropsAt_AnOracleSeed_DrawsWhatTheEngineModelDraws(int seed)
    {
        Tally tally = new();

        Compare(seed, tally);

        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// B864 (OPEN): the engine draws what a settled origin settled on after a latch that changed nothing.
    /// </summary>
    [Test]
    [Explicit("red: B864 is open, a settled origin re-blends after a latch that changed nothing")]
    public void PropsAt_SettledOriginAfterALatchThatChangedNothing_DrawsWhatItSettledOn() =>
        Sweep().Filed(B864).ShouldBe(0);

    /// <summary>
    /// **A frame between ticks, drawn from the state its tick left** (B920 port, part 3): the sweep at two frames a
    /// tick, each half-tick frame against the model's value from the list the whole tick left, its own prune, settle
    /// and write then forgotten (the instrument's <c>betweenTicksKept: false</c>). Every mismatch there is a filed class,
    /// pinned from the model's tally. The engine keeps them, which the timeline cannot (B928,
    /// <see cref="Run_AFrameBetweenTicksThatKeepsItsPrune_MovesLaterWholeFrames"/>).
    /// </summary>
    [Test]
    public void PropsAt_GeneratedTracksBetweenTicks_DrawWhatTheEngineModelDrawsFromTheTicksList()
    {
        Tally tally = Sweep(2, betweenTicksKept: false);

        tally.Compared.GetValueOrDefault(BetweenTicks).ShouldBeGreaterThan(0, "compared: frames between ticks");
        TestContext.Out.WriteLine(Describe(tally.Mismatches));
        tally.Mismatches.Where(pair => pair.Key.Contains(BetweenTicks, StringComparison.Ordinal))
            .Select(pair => $"{pair.Key}: {pair.Value.Count}").Order(StringComparer.Ordinal).ShouldBe(
            [
                "controller, between ticks, B924: 6",
                "controller, engine not interpolating, between ticks, B866: 101",
                "controller, engine not interpolating, between ticks, B925: 3",
                "controller, engine not interpolating, between ticks, paused, B866: 6",
                "cycle, between ticks, B924: 1",
                "cycle, engine not interpolating, between ticks, B866: 87",
                "cycle, engine not interpolating, between ticks, B925: 10",
                "origin, between ticks, B924: 8",
                "origin, engine not interpolating, between ticks, B866: 79",
                "origin, engine not interpolating, between ticks, B925: 18",
                "origin, engine not interpolating, between ticks, origin after a latch that changed nothing, B925: 243",
                "origin, engine not interpolating, between ticks, origin after a latch that changed nothing: 907",
                "origin, engine not interpolating, between ticks, paused, B866: 6",
            ]);
        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// **The engine's frames between ticks change what later frames draw** (B928, OPEN): the model at two frames a
    /// tick, each keeping what it did as the engine's does (`Interpolate` prunes after computing the value,
    /// `interpolatedvar.h:1057`; it settles and writes the member, which a paused frame later shows), against the model
    /// at one, on the whole ticks. A cut at <c>n + f</c> sits <c>f</c> ticks above frame <c>n</c>'s, so a later
    /// frame whose target falls below it (a clock set back, a rise) reads the oldest entry one sooner; a paused frame
    /// draws what the last frame before it interpolated, the half tick's. So what the engine draws depends on the frame
    /// rate, and the timeline, a function of the tick alone, draws the one-frame-a-tick answer. Pinned from the model.
    /// </summary>
    [Test]
    public void Run_AFrameBetweenTicksThatKeepsItsPrune_MovesLaterWholeFrames()
    {
        int moved = 0;
        string first = "";

        foreach (int seed in Enumerable.Range(0, Seeds).Concat(Enumerable.Range(SecondDeepSeeds, Seeds / 4)))
        {
            byte[] demo = CheckpointWindowSweepConformanceTests.Generate(
                new Random(seed), seed % 2 == 1, out int last, out Dictionary<int, int> packets, seed >= SecondDeepSeeds);
            ScenePropTrack track = CheckpointWindowSweepConformanceTests.Prop(
                DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts));
            EngineInterpolationModel.Result one = EngineInterpolationModel.Run(track, packets, last);
            EngineInterpolationModel.Result two = EngineInterpolationModel.Run(track, packets, last, steps: 2);
            EngineInterpolationModel.Result forgotten = EngineInterpolationModel.Run(
                track, packets, last, steps: 2, betweenTicksKept: false);

            for (int frame = 0; frame <= last; frame++)
            {
                foreach (string name in EngineInterpolationModel.Compared)
                {
                    // The control: frames between ticks that keep nothing leave every whole frame as it was.
                    Same(one.Drawn[name][frame], forgotten.Drawn[name][frame * 2])
                        .ShouldBe(one.Drawn[name][frame] is not null, $"seed {seed} frame {frame} {name}: the control");

                    if (one.Drawn[name][frame] is not null && !Same(one.Drawn[name][frame], two.Drawn[name][frame * 2]))
                    {
                        moved++;
                        first = first.Length > 0 ? first : $"seed {seed} frame {frame} {name}";
                    }
                }
            }
        }

        TestContext.Out.WriteLine($"moved {moved}, first {first}");
        (moved, first).ShouldBe((613, "seed 7 frame 162 cycle"));
    }

    /// <summary>B928 (OPEN): the timeline at two frames a tick against the engine model that keeps each frame's work.</summary>
    [Test]
    [Explicit("red: B928 is open, a frame between ticks changes what later frames draw and the timeline cannot see it")]
    public void PropsAt_GeneratedTracksBetweenTicks_DrawWhatTheEngineModelDraws()
    {
        Tally tally = Sweep(2);

        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    private static Tally Sweep(int steps = 1, bool betweenTicksKept = true)
    {
        Tally tally = new();

        for (int seed = 0; seed < Seeds; seed++)
        {
            Compare(seed, tally, steps, betweenTicksKept);
        }

        for (int seed = SecondDeepSeeds; seed < SecondDeepSeeds + Seeds / 4; seed++)
        {
            Compare(seed, tally, steps, betweenTicksKept);
        }

        return tally;
    }

    private static string Describe(Dictionary<string, (int Count, string First)> mismatches) =>
        string.Join(
            Environment.NewLine,
            mismatches.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => $"{pair.Key}: {pair.Value.Count}, first {pair.Value.First}"));

    /// <summary>
    /// A diagnostic: one seed's model trace beside what the timeline drew, to the file <c>ORACLE_OUT</c> names.
    /// <c>ORACLE_SEED</c> picks the seed (default 7); <c>ORACLE_SECOND_DEEP</c> 1 adds round 12's second deep
    /// re-stamp.
    /// </summary>
    [Test]
    [Explicit("a diagnostic: writes a trace and asserts nothing")]
    public void Run_OneSeedTraced_WritesTheTrace()
    {
        int seed = int.Parse(
            Environment.GetEnvironmentVariable("ORACLE_SEED") ?? "7", CultureInfo.InvariantCulture);
        bool secondDeep = Environment.GetEnvironmentVariable("ORACLE_SECOND_DEEP") == "1";
        byte[] demo = CheckpointWindowSweepConformanceTests.Generate(
            new Random(seed), seed % 2 == 1, out int last, out Dictionary<int, int> packets, secondDeep);
        DemoTimeline timeline = DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts);
        ScenePropTrack track = CheckpointWindowSweepConformanceTests.Prop(timeline);
        List<string> trace = [];
        List<string> lines = [];

        EngineInterpolationModel.Result engine = EngineInterpolationModel.Run(track, packets, last, trace);

        foreach ((string label, InterpolatedHistory history) in new[]
        {
            ("simulation", track.Simulation), ("animation", track.AnimationHistory),
            ("controllers", track.ControllerHistory),
        })
        {
            for (int index = 0; index < history.Count; index++)
            {
                (int received, int flushedAt) = history.ArrivalAt(index);
                string values = string.Join(",", history.ValuesAt(index).ToArray());
                lines.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{label} {index}: ct {history.ChangeTimeAt(index)} received {received} flushed {flushedAt} " +
                    $"generation {history.GenerationStartAt(index)} values {values}"));
            }
        }

        foreach (string line in trace)
        {
            int frame = int.Parse(
                line[..line.IndexOf(':', StringComparison.Ordinal)], CultureInfo.InvariantCulture);
            lines.Add(line);
            Dictionary<string, float[]>? drawn = Drawn(timeline, frame);

            foreach (string name in EngineInterpolationModel.Compared)
            {
                float[]? expected = engine.Drawn[name][frame];
                float[]? actual = drawn?[name];
                string mark = Same(expected, actual) ? "  " : "XX";
                lines.Add(
                    $"   {mark} {name}: engine {EngineInterpolationModel.Describe(expected)} " +
                    $"timeline {EngineInterpolationModel.Describe(actual)}");
            }
        }

        System.IO.File.WriteAllLines(Environment.GetEnvironmentVariable("ORACLE_OUT") ?? "oracle.txt", lines);
        lines.ShouldNotBeEmpty();
    }

    /// <summary>
    /// Fable's round-11 shape (B920 round 12, R1): every variable changes at every listing to a rest, then rests
    /// listed every second tick, so the frames between listings interpolate and prune above the last latch's cut;
    /// the clock steps back 14 ticks two ticks after the rest and re-arms; a re-send 4 ticks back carries the same
    /// value. Red with the drawn floor counting the latches alone: frame 32 drew 0.25 for the engine's 0.265625, on
    /// the origin, the cycle and the controller alike.
    /// </summary>
    [Test]
    public void PropsAt_DenseThenRestingWithABackStepAndAnEqualReSend_DrawsWhatTheEngineModelDraws()
    {
        FableShape(30, 2, 14, -6, 4, 2, rise: false, out bool resent).ShouldBeEmpty();
        resent.ShouldBeTrue("the shape's re-send is in the demo");
    }

    /// <summary>
    /// An entity created and updated inside a server pause (B920 round 16, item 2, Gemini and Sonnet): the creation's
    /// `OnNewModel` writes the controllers' encoded zero after the unpack (`c_baseanimating.cpp:1148`) and no frame
    /// interpolates until the pause ends, so the creating frame draws the encoded zero, not the wire's 0.5. Each later
    /// update here restates the controller, which its unpack writes over the restored value, so from frame 2 the wire's
    /// value is the member. Red with the round-16 branch off: frame 1 drew the stated 0.5 for the engine's 0.
    /// </summary>
    /// <param name="pauseFor">How many frames the pause read at 1 holds.</param>
    [TestCase(4)]
    [TestCase(9)]
    public void PropsAt_AnEntityCreatedAndUpdatedInsideAServerPause_DrawsWhatTheEngineModelDraws(int pauseFor)
    {
        List<SweptFrame> frames =
        [
            .. Enumerable.Range(1, 30).Select(tick =>
                new SweptFrame(tick, tick, tick, tick / 64f, (tick % 8) / 8f, null, null, 0.5f, true)),
        ];
        byte[] demo = SyntheticAnimatingProp.SweptDemo(
            [], frames, [(1, new SetPauseMessage(true)), (1 + pauseFor, new SetPauseMessage(false))]);
        Tally tally = new();

        Compare("created in a pause", demo, CheckpointWindowSweepConformanceTests.Packets(frames), 30, tally);

        tally.Events.GetValueOrDefault(EngineInterpolationModel.LatchInAPause).ShouldBeGreaterThan(0, "latches paused");
        tally.Compared.GetValueOrDefault(EngineInterpolationModel.Paused).ShouldBeGreaterThan(0, "paused frames");
        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// Two server pauses with no latch between them (B920 round 16, item 3, Fable): the frames between ran unpaused but
    /// the first pause had taken the entity off the list, so nothing interpolated it there, and the second pause keeps
    /// what the frame before the first one wrote. The entity moves and animates every tick to 19, is absent from the
    /// packets from 20 to 45, and the pauses are read at 20 and 30 and lifted at 25 and 35. Red before round 16: frames
    /// 30 to 45 drew the cycle and controller at 0, sampled at frame 29, for the engine's 0.375 and 0.75.
    /// </summary>
    [Test]
    public void PropsAt_TwoServerPausesWithNoLatchBetween_DrawsWhatTheEngineModelDraws()
    {
        List<SweptFrame> frames =
        [
            .. Enumerable.Range(1, 60).Select(tick =>
                new SweptFrame(tick, tick, tick, tick / 64f, (tick % 8) / 8f, null, null, (tick % 4) / 4f,
                    tick < 20 || tick > 45)),
        ];
        byte[] demo = SyntheticAnimatingProp.SweptDemo(
            [],
            frames,
            [
                (20, new SetPauseMessage(true)), (25, new SetPauseMessage(false)),
                (30, new SetPauseMessage(true)), (35, new SetPauseMessage(false)),
            ]);
        Tally tally = new();

        Compare("two pauses", demo, CheckpointWindowSweepConformanceTests.Packets(frames), 60, tally);

        tally.Compared.GetValueOrDefault(EngineInterpolationModel.Paused).ShouldBeGreaterThan(5, "both pauses compared");
        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// The sample is rebuilt where the viewer's pause gives way to the server's in one step (B920 round 16, item 4,
    /// Sonnet): both arrive as a frame not interpolating, so a key on that alone kept the viewer-paused frame's sample,
    /// the stated pose, where a server-paused frame draws the last interpolated frame's members. The frame after the
    /// viewer's pause must draw what a timeline asked that frame first draws. Red before round 16's key on the pause.
    /// </summary>
    [Test]
    public void PropsAt_AViewerPauseThenAServerPausedFrame_DrawsAsAFreshSample()
    {
        List<SweptFrame> frames =
        [
            .. Enumerable.Range(1, 40).Select(tick =>
                new SweptFrame(tick, tick, tick, tick / 64f, tick / 64f, null, null, tick / 64f, tick < 20 || tick > 30)),
        ];
        byte[] demo = SyntheticAnimatingProp.SweptDemo(
            [], frames, [(20, new SetPauseMessage(true)), (25, new SetPauseMessage(false))]);
        DemoTimeline played = DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts);
        DemoTimeline fresh = DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts);
        List<SceneProp> props = [];

        for (int frame = 0; frame < 20; frame++)
        {
            played.PropsAt(frame, props);
        }

        played.PropsAt(19.5, props, interpolating: false);
        float viewerPaused = props.Single(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex).Pose.Cycle;
        Dictionary<string, float[]> afterViewerPause = Drawn(played, 21).ShouldNotBeNull();
        Dictionary<string, float[]> control = Drawn(fresh, 21).ShouldNotBeNull();

        played.ServerPausedAt(21).ShouldBeTrue("the instrument: frame 21 is server-paused");
        viewerPaused.ShouldNotBe(control["cycle"][0], "the control: a kept viewer-paused sample would differ");
        foreach (string name in EngineInterpolationModel.Compared)
        {
            Same(afterViewerPause[name], control[name]).ShouldBeTrue(
                $"{name}: {EngineInterpolationModel.Describe(afterViewerPause[name])} for " +
                EngineInterpolationModel.Describe(control[name]));
        }
    }

    /// <summary>
    /// **A variable re-armed by a back-step after it settled, while another kept the entity listed** (B920 round 16,
    /// item 9; B924's items 7 and 8, read and not reproduced): `Listed` answers from the change's settle and does not
    /// walk `ReArmFrameAfter`, and a settle scan started at a re-arm counts the frames between the change and the
    /// re-arm only if they latched. The origin stops at <paramref name="originStop"/>, the cycle at
    /// <paramref name="cycleStop"/>, and the server steps fifteen ticks back at <paramref name="firstSlam"/> and again
    /// at <paramref name="secondSlam"/>, on frames the prop is not listed, so the clock alone re-arms.
    /// </summary>
    /// <remarks>
    /// **A guard: neither reading reproduced.** The model meets a settled watcher re-armed in every case (the
    /// control), and the timeline draws what it draws, with the settle scan's frames between the change and the re-arm
    /// counted or not (reading `Listed` there was tried and turned no test of these cases, the sweep, or the window
    /// suites red, so it was not kept). With the entity listed only for the four `VarMap` variables, a re-armed one cannot keep it
    /// listed past the others: every watcher re-arms on the same back-step, and the one that had settled has the
    /// oldest newest entry, so it settles again first. Only a watcher outside `VarMap` can, which is B924.
    /// Slams on a listed frame re-stamp and latch instead, and a cycle still changing at the slam left no watcher
    /// settled; both were tried and fail the control.
    /// </remarks>
    /// <param name="originStop">The origin's last change.</param>
    /// <param name="cycleStop">The cycle's last change.</param>
    /// <param name="firstSlam">The first back-step.</param>
    /// <param name="secondSlam">The second back-step.</param>
    /// <param name="every">The listing interval after tick 5.</param>
    /// <param name="stamped">
    /// Whether the simulation time follows the server's back, re-stamping and flushing; otherwise it keeps the demo
    /// tick, and only the clock steps back.
    /// </param>
    [TestCase(20, 32, 31, 42, 5, false)]
    [TestCase(20, 32, 31, 42, 5, true)]
    [TestCase(20, 30, 31, 41, 5, false)]
    public void PropsAt_AVariableReArmedAfterItSettled_DrawsWhatTheEngineModelDraws(
        int originStop, int cycleStop, int firstSlam, int secondSlam, int every, bool stamped)
    {
        List<SweptFrame> frames =
        [
            .. Enumerable.Range(1, 100).Select(tick =>
            {
                int back = (tick >= firstSlam ? 15 : 0) + (tick >= secondSlam ? 15 : 0);
                int server = tick - back;

                return new SweptFrame(
                    tick, server, stamped ? server : tick, Math.Min(tick, originStop) / 64f,
                    Math.Min(tick, cycleStop) / 64f, null, null, null, tick <= 5 || tick % every == 0);
            }),
        ];
        byte[] demo = SyntheticAnimatingProp.SweptDemo([], frames, []);
        DemoTimeline timeline = DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts);
        ScenePropTrack track = CheckpointWindowSweepConformanceTests.Prop(timeline);
        Tally tally = new();

        (track.Clock.LagAt(firstSlam - 1), track.Clock.LagAt(secondSlam)).ShouldBe(
            (0, 30), "the instrument: two slams back");
        Compare("re-armed after a settle", demo, CheckpointWindowSweepConformanceTests.Packets(frames), 100, tally);

        tally.Events.GetValueOrDefault("re-arm").ShouldBeGreaterThan(0, "the instrument: a settled watcher re-armed");
        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// A client clock ahead of the frames by more than the delay, with packets then leading it (B920 round 16, item 7,
    /// Fable): `LatchCutAbove` walked arrivals down to the target on the demo-tick axis, and with the lag at or below
    /// minus the delay every arrival is below the target, so it stopped at once and never asked a latch whose cut, on
    /// the packet clock, is above the target. The server steps 20 ticks ahead at 10, a slam, then drifts
    /// <paramref name="lead"/> more at 30, inside the drift limit; the prop moves and animates every tick. Red before
    /// round 16 at leads 6 and 9: up to 42 frames from 30 drew a bracket below entries the engine's latches had cut.
    /// </summary>
    /// <param name="lead">How far the packets lead the slammed clock from 30.</param>
    /// <param name="every">The listing interval.</param>
    [TestCase(4, 1)]
    [TestCase(6, 1)]
    [TestCase(9, 1)]
    [TestCase(6, 2)]
    [TestCase(9, 2)]
    public void PropsAt_AClockAheadPastTheDelayWithPacketsLeading_DrawsWhatTheEngineModelDraws(int lead, int every)
    {
        List<SweptFrame> frames =
        [
            .. Enumerable.Range(1, 80).Select(tick =>
            {
                int server = tick + (tick >= 10 ? 20 : 0) + (tick >= 30 ? lead : 0);
                bool listed = tick <= 10 || tick % every == 0;

                return new SweptFrame(tick, server, server, tick / 64f, tick / 64f, null, null, tick / 64f, listed);
            }),
        ];
        byte[] demo = SyntheticAnimatingProp.SweptDemo([], frames, []);
        DemoTimeline timeline = DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts);
        ScenePropTrack track = CheckpointWindowSweepConformanceTests.Prop(timeline);
        Tally tally = new();

        (track.Clock.LagAt(20), track.Clock.LagAt(40)).ShouldBe((-20, -20), "the instrument: one slam, then a drift");
        track.Interpolation.TicksAt(40).ShouldBeLessThan(20, "the instrument: the lag is past the delay");
        Compare("clock ahead", demo, CheckpointWindowSweepConformanceTests.Packets(frames), 80, tally);

        tally.Unfiled.ShouldBeEmpty(Describe(tally.Unfiled));
    }

    /// <summary>
    /// The same shape over 16,128 tracks: rests of 2 to 20 ticks, back-steps of 10 to 30, re-sends 4 to 40 ticks back
    /// from 6 before the step to 8 after it, listings every 2, 4 or 8 ticks, and the ratio at 1 or 10. A re-send comes
    /// only where its frame is a listing, so fewer tracks than that carry one; the search counts them (round 14,
    /// item 5). A search, not a test: a minute or two (B920 round 12, the verdict on R1 in `docs/RISKS.md`).
    /// </summary>
    [Test]
    [Explicit("a search of a minute or two: 16,128 generated tracks against the engine model")]
    public void PropsAt_EveryDenseThenRestingShape_DrawsWhatTheEngineModelDraws()
    {
        int resent = 0;
        List<string> found = [];

        foreach ((int rest, int restFor, int stepBy, int stepAfter, int back, int every, bool rise) in
                 from rest in new[] { 30, 40 }
                 from restFor in new[] { 2, 4, 6, 8, 10, 14, 20 }
                 from stepBy in new[] { 10, 14, 18, 22, 26, 30 }
                 from stepAfter in new[] { -6, 0, 4, 8 }
                 from back in new[] { 4, 8, 12, 16, 20, 25, 30, 40 }
                 from every in new[] { 2, 4, 8 }
                 from rise in new[] { false, true }
                 select (rest, restFor, stepBy, stepAfter, back, every, rise))
        {
            string mismatches = FableShape(rest, restFor, stepBy, stepAfter, back, every, rise, out bool withResend);
            resent += withResend ? 1 : 0;

            if (mismatches.Length > 0)
            {
                found.Add($"{rest} {restFor} {stepBy} {stepAfter} {back} {every} {rise}: {mismatches}");
            }
        }

        TestContext.Out.WriteLine($"{resent} of 16128 tracks carry the re-send");
        resent.ShouldBeGreaterThan(0, "tracks of the shape with its re-send");
        found.ShouldBeEmpty();
    }

    /// <summary>
    /// One track of Fable's shape against the engine model: what differs, or empty.
    /// </summary>
    /// <param name="rest">The tick the variables stop changing at.</param>
    /// <param name="restFor">How many ticks after the rest the clock steps back.</param>
    /// <param name="stepBy">How far the clock steps back.</param>
    /// <param name="stepAfter">How many ticks after the step the re-send comes.</param>
    /// <param name="back">How far below its frame the re-send is stamped.</param>
    /// <param name="every">The listing interval after the dense listings.</param>
    /// <param name="rise">Whether the ratio is 10 from tick 2 instead of 1.</param>
    /// <param name="resent">Whether the re-send is in the demo: only where its frame is a listing.</param>
    private static string FableShape(
        int rest, int restFor, int stepBy, int stepAfter, int back, int every, bool rise, out bool resent)
    {
        List<SweptFrame> frames = [];
        float x = 0f;
        int stepAt = rest + restFor;
        int resendAt = stepAt + stepAfter;
        resent = false;

        foreach (int tick in Enumerable.Range(1, resendAt + 60).Where(tick => tick != resendAt + 1))
        {
            bool listed = tick <= rest || tick % every == 0;
            int server = tick - (tick >= stepAt ? stepBy : 0);

            if (listed && tick < rest)
            {
                x = (x + (1 / 64f)) % 1f;
            }

            SweptFrame frame = new(tick, server, server, x, listed ? x : null, null, null, listed ? x : null, listed);
            frames.Add(frame);

            if (tick == resendAt && listed &&
                server - back >= EntityState.NetworkBase(server + 1, SyntheticAnimatingProp.EntityIndex))
            {
                frames.Add(frame with { Tick = tick + 1, ServerTick = server + 1, Simulated = server - back });
                resent = true;
            }
        }

        byte[] demo = SyntheticAnimatingProp.SweptDemo(
            rise ? [(2, CheckpointWindowSweepConformanceTests.Ratio(10))] : [], frames, []);
        Tally tally = new();

        Compare(
            "Fable's shape", demo, CheckpointWindowSweepConformanceTests.Packets(frames), frames[^1].Tick, tally);

        return Describe(tally.Unfiled);
    }

    /// <summary>One seed's frames, every compared variable.</summary>
    /// <remarks>
    /// Seeds from <see cref="SecondDeepSeeds"/> on add the generator's second deep re-stamp (B920 round 14, item 20),
    /// which the window sweep leaves off while B922 is open; the whole timeline against the model has no such gap.
    /// </remarks>
    private static void Compare(int seed, Tally tally, int steps = 1, bool betweenTicksKept = true)
    {
        byte[] demo = CheckpointWindowSweepConformanceTests.Generate(
            new Random(seed), seed % 2 == 1, out int last, out Dictionary<int, int> packets, seed >= SecondDeepSeeds);
        Compare($"seed {seed}", demo, packets, last, tally, steps, betweenTicksKept);
    }

    /// <summary>
    /// One demo played through, every frame in order on one timeline (D270's oracle is the playthrough), each compared
    /// variable's drawn value against the engine model's.
    /// </summary>
    private static void Compare(
        string label, byte[] demo, Dictionary<int, int> packets, int last, Tally tally, int steps = 1,
        bool betweenTicksKept = true)
    {
        DemoTimeline timeline = DemoTimeline.Build(demo, models: CheckpointWindowSweepConformanceTests.Facts);
        ScenePropTrack track = CheckpointWindowSweepConformanceTests.Prop(timeline);
        EngineInterpolationModel.Result engine = EngineInterpolationModel.Run(
            track, packets, last, steps: steps, betweenTicksKept: betweenTicksKept);
        Dictionary<string, bool[]> arms = engine.Arms;

        foreach ((string happened, int count) in engine.Events)
        {
            tally.Events[happened] = tally.Events.GetValueOrDefault(happened) + count;
        }

        for (int index = 0; index < (last + 1) * steps; index++)
        {
            int whole = index / steps;
            double frame = whole + ((double)(index % steps) / steps);
            Dictionary<string, float[]>? drawn = Drawn(timeline, frame);

            if (index % steps != 0)
            {
                tally.Count(BetweenTicks);
            }

            // A control on the model's input: a latch's packet `curtime` as the timeline carried it is the
            // `net_Tick` the model prunes at, so the two stand on one axis. Counted, so a run that met no latch
            // cannot pass it (round 16, item 13).
            if (index % steps == 0 && track.Simulation.LatestArrival(whole) == whole &&
                packets.TryGetValue(whole, out int stamp))
            {
                tally.Count(PacketClock);

                if (stamp != track.PacketCurtime(whole))
                {
                    tally.Note(PacketClock, label, frame, $"{track.PacketCurtime(whole)} for {stamp}");
                }
            }

            foreach (string name in EngineInterpolationModel.Compared)
            {
                if (engine.Drawn[name][index] is not { } expected)
                {
                    continue;
                }

                // A frame after a latch `ShouldInterpolate` refused is compared like any other (round 16, item 11): the
                // refusals generated are a creation's and a PVS entry's, and both entities are drawn
                // (`EngineInterpolationModel.Refused`). Counted, so the sweep shows it met them.
                if (arms[EngineInterpolationModel.Refused][index])
                {
                    tally.Count(EngineInterpolationModel.Refused);
                }

                // Nor of a dormant one, out of the PVS (`SetDormant`, `c_baseentity.cpp:4015-4024`), which the
                // stated pose carries; nor a controller the wire never stated, which draws nothing.
                ScenePose? stated = track.StatedAt(whole);

                if (drawn is null && stated is { OutOfPvs: true })
                {
                    tally.Count("dormant");
                    continue;
                }

                if (name == "controller" && stated is { BoneControllers.Count: 0 })
                {
                    tally.Count("controller not stated");
                    continue;
                }

                tally.Count(name);

                if (arms[EngineInterpolationModel.Paused][index])
                {
                    tally.Count(EngineInterpolationModel.Paused);
                }

                float[]? actual = drawn?[name];

                if (Same(expected, actual))
                {
                    continue;
                }

                string key = $"{name}{(arms[name][index] ? "" : ", engine not interpolating")}" +
                    (index % steps != 0 ? ", " + BetweenTicks : "") +
                    (arms[EngineInterpolationModel.Paused][index] ? ", paused" : "") +
                    (arms[EngineInterpolationModel.OffSincePause][index] ? ", off the list since a pause" : "") +
                    (arms[EngineInterpolationModel.QuietKey(name)][index]
                        ? ", " + EngineInterpolationModel.QuietKey(name)
                        : "") +
                    (arms[EngineInterpolationModel.BelowKey(name)][index] ? ", below every entry" : "") +
                    Excuse(engine, EngineInterpolationModel.ExtrapolatedKey(name), index, actual, B866) +
                    Excuse(engine, EngineInterpolationModel.LayerReArmKey(name), index, actual, B924) +
                    (!arms[name][index] && OneUlpApart(expected, actual) ? ", " + B925 : "");
                tally.Note(
                    key,
                    label,
                    frame,
                    $"{EngineInterpolationModel.Describe(actual)} for the engine's " +
                    EngineInterpolationModel.Describe(expected));
            }
        }
    }

    /// <summary>What the timeline drew of each compared variable at a frame, or null when the prop is not drawn.</summary>
    private static Dictionary<string, float[]>? Drawn(DemoTimeline timeline, double frame)
    {
        List<SceneProp> props = [];
        timeline.PropsAt(frame, props);

        if (props.FirstOrDefault(prop => prop.EntityIndex == SyntheticAnimatingProp.EntityIndex) is not { } prop)
        {
            return null;
        }

        ScenePose pose = prop.Pose;

        return new Dictionary<string, float[]>(StringComparer.Ordinal)
        {
            ["origin"] = [pose.X, pose.Y, pose.Z],
            ["cycle"] = [pose.Cycle],
            ["controller"] = pose.BoneControllers.Count > 0 ? [pose.BoneControllers[0]] : [],
        };
    }

    private static bool Same(float[]? left, float[]? right) =>
        left is not null && right is not null &&
        left.Select(BitConverter.SingleToInt32Bits).SequenceEqual(right.Select(BitConverter.SingleToInt32Bits));

    /// <summary>
    /// A filed class's tag, only where the timeline drew the value that class draws (round 16, item 10); where the frame
    /// is of the class but the timeline drew anything else, a tag that files nothing.
    /// </summary>
    private static string Excuse(
        EngineInterpolationModel.Result engine, string key, int frame, float[]? actual, string filed)
    {
        if (!engine.Arms[key][frame])
        {
            return "";
        }

        return Same(engine.Excused[key][frame], actual) ? ", " + filed : $", {key}, not the filed class's value";
    }

    /// <summary>Whether two values differ by at most one ulp in every component (B925's class).</summary>
    /// <remarks>
    /// On the floats' order, not their bits (round 16, item 12): +0 and −0 are adjacent, where their bits' difference
    /// is 2³¹ and overflowed an <see cref="int"/>.
    /// </remarks>
    private static bool OneUlpApart(float[] left, float[]? right) =>
        right is not null && left.Length == right.Length &&
        left.Zip(right).All(pair => Math.Abs(Ordered(pair.First) - Ordered(pair.Second)) <= 1L);

    /// <summary>A float's place in the floats' order, +0 and −0 at one place.</summary>
    private static long Ordered(float value)
    {
        int bits = BitConverter.SingleToInt32Bits(value);

        return bits < 0 ? -(long)(bits & int.MaxValue) : bits;
    }

    /// <summary>What a run compared, what differed, and what the model met.</summary>
    private sealed class Tally
    {
        public Dictionary<string, (int Count, string First)> Mismatches { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Compared { get; } = new(StringComparer.Ordinal);

        public Dictionary<string, int> Events { get; } = new(StringComparer.Ordinal);

        /// <summary>The mismatches outside the filed classes.</summary>
        public Dictionary<string, (int Count, string First)> Unfiled =>
            Mismatches.Where(pair => pair.Key.Replace(", " + BetweenTicks, "", StringComparison.Ordinal) != B864 &&
                    !pair.Key.Contains(B866, StringComparison.Ordinal) &&
                    !pair.Key.Contains(B924, StringComparison.Ordinal) && !pair.Key.Contains(B925, StringComparison.Ordinal))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        /// <summary>How many frames a filed class covers: its key, or every key naming it.</summary>
        public int Filed(string filed) =>
            Mismatches.Where(pair => pair.Key == filed || pair.Key.Contains(filed, StringComparison.Ordinal))
                .Sum(pair => pair.Value.Count);

        public void Count(string name) => Compared[name] = Compared.GetValueOrDefault(name) + 1;

        public void Note(string key, string label, double frame, string what)
        {
            (int count, string first) = Mismatches.GetValueOrDefault(key, (0, ""));
            Mismatches[key] = (count + 1, count > 0 ? first : $"{label}, frame {frame}: {what}");
        }
    }
}
