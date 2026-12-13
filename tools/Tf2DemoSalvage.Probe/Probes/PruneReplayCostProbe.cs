using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What the pruned floor's replay costs a sample inside a delay rise's window, on a synthetic track (B891 reviews 11, 12).
/// </summary>
/// <remarks>
/// **Synthetic because no recording at hand has a rise** (the `same-tick-latch` scan, a probe deleted in D283 group H: finding 118). The track latches every tick with
/// the simulation and animation times 20 behind, and all four interpolated variables move: X = tick, yaw = tick mod 360,
/// the cycle and one pose parameter (tick mod 100)/100. The schedule is `cl_interp_ratio` clamped to 10 at
/// <c>rise</c> and to 18 at <c>rise + 25</c> under the default `cl_updaterate` 20, so 0.5 s and 0.9 s; the delays it
/// prints are read off the schedule itself, not restated. The **control** is the same track under a constant delay.
///
/// **Which samples ask a floor is carried from the code** (B243): <c>InterpolatedHistory.FloorsAsked</c> is counted on
/// entry, so a sample "asks" when it moved; <c>FloorsReplayed</c> counts only memo misses (review 13: until then it was
/// counted before the lookup, and what the figures called "replaying" was "asking"), and the frames walked are
/// <c>FramesReplayed</c>'s. Each sample is timed alone and classed. Samples run in playback order, a fresh schedule read
/// per tick as the viewer asks once per frame; every configuration is warmed up once, then run in six rounds alternating
/// forward and backward, each on a freshly built track, and reported as the median of the rounds' medians with their
/// range (review 13, Fable F6). Routes: `At` alone, `Motion` alone, and both
/// (the viewer runs both per frame), each with no view and with a view whose unseen reset at <c>rise</c> sends the cycle
/// through the anchored copy (<c>CopiesBuilt</c> says how many copies were built). Reports and asserts nothing (D126).
/// </remarks>
public sealed class PruneReplayCostProbe : IProbe
{
    private const string Usage = "prune-replay-cost [ticks] [rise]";

    /// <inheritdoc/>
    public string Name => "prune-replay-cost";

    /// <inheritdoc/>
    public string Summary =>
        "the pruned floor's replay cost per replaying sample in a rise window, synthetic, At/Motion, with and without a view: " +
        Usage;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);
        InterpolatedHistory.CountingCosts = true;

        int ticks = arguments.Count > 0 ? int.Parse(arguments[0], CultureInfo.InvariantCulture) : 20000;
        int rise = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : ticks / 2;

        InterpolationSchedule rising = InterpolationSchedule.From(
            new ClientInterp(), new ServerConVars(), [(rise, Ratio(10)), (rise + 25, Ratio(18))], 0.015d);
        InterpolationSchedule constant = InterpolationSchedule.Constant(0.015d);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{ticks} entries a history; delay {rising.TicksAt(rise - 1)} ticks before {rise}, {rising.TicksAt(rise)} from " +
            $"{rise}, {rising.TicksAt(rise + 25)} from {rise + 25} (a frame draws under the step its frame start knew, so each " +
            $"from the tick after); samples {rise + 1}-{rise + 100}"));

        List<(Route Path, bool View, InterpolationSchedule Schedule, bool Rising)> configurations = [];

        foreach (Route path in (Route[])[Route.At, Route.Motion, Route.Both])
        {
            foreach (bool view in (bool[])[false, true])
            {
                configurations.Add((path, view, rising, true));
                configurations.Add((path, view, constant, false));
            }
        }

        // **Every configuration warmed up once, then measured in rounds whose order alternates** (B891 review 13, Fable F6):
        // a fixed order with no warm-up let the JIT and the caches favour whichever ran later — "both" came out cheaper than
        // either path alone, which cannot be. Each round runs every configuration on a freshly built track; even rounds go
        // forward and odd rounds backward, so each configuration's neighbours differ, and the report is the median of the
        // rounds' medians with the range across rounds beside it.
        const int rounds = 6;

        foreach ((Route path, bool view, InterpolationSchedule schedule, _) in configurations)
        {
            Run(ticks, rise, schedule, path, view);
        }

        List<Result>[] results = [.. configurations.Select(_ => new List<Result>())];

        for (int round = 0; round < rounds; round++)
        {
            for (int step = 0; step < configurations.Count; step++)
            {
                int index = round % 2 == 0 ? step : configurations.Count - 1 - step;
                (Route path, bool view, InterpolationSchedule schedule, _) = configurations[index];
                results[index].Add(Run(ticks, rise, schedule, path, view));
            }
        }

        for (int index = 0; index < configurations.Count; index++)
        {
            (Route path, bool view, _, bool risen) = configurations[index];
            List<Result> runs = results[index];
            double[] medians = [.. runs.Select(run => risen ? run.ReplayingMedian : run.QuietMedian).Order()];
            Result first = runs[0];

            string counts = risen
                ? string.Create(
                    CultureInfo.InvariantCulture,
                    $"{first.Replaying} samples asking a floor ({first.Missed} missed the memo, {first.FramesReplayed} frames replayed, {first.CopiesBuilt} copies built, {first.SettleFloorChecks} settle floor checks); per asking sample")
                : string.Create(CultureInfo.InvariantCulture, $"{first.Quiet} samples;");

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{path,-6} {(view ? "view" : "no view"),-7} {(risen ? "rise" : "constant"),-8}: {counts} median of {rounds} rounds' medians {medians[medians.Length / 2]:0.000} us, range {medians[0]:0.000}-{medians[^1]:0.000}; max sample {runs.Max(run => run.Max):0.000} us"));
        }

        // **The settle floor check, on tracks that reach it** (B891 review 14, item 8): `Motion` alone, no view, the rise,
        // every sample of six rounds after a warm-up, per shape; the floor checks are carried (`SettleFloorChecks`).
        foreach (Shape shape in (Shape[])[Shape.Moving, Shape.Holding, Shape.Armed])
        {
            Run(ticks, rise, rising, Route.Motion, view: false, shape);
            List<double> all = [];
            long checks = 0;

            for (int round = 0; round < rounds; round++)
            {
                Result result = Run(ticks, rise, rising, Route.Motion, view: false, shape);
                all.AddRange(result.Samples);
                checks += result.SettleFloorChecks;
            }

            all.Sort();
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"Motion {shape,-7} rise: {checks / rounds} settle floor checks a run; {all.Count} samples, median {all[all.Count / 2]:0.000} us, p90 {all[all.Count * 9 / 10]:0.000} us, p99 {all[all.Count * 99 / 100]:0.000} us, max {all[^1]:0.000} us"));
        }
    }

    private enum Route
    {
        At,
        Motion,
        Both,
    }

    private readonly record struct Result(
        int Replaying, double ReplayingMedian, int Quiet, double QuietMedian, double Max, long Missed, long FramesReplayed,
        long CopiesBuilt, long SettleFloorChecks, double[] Samples);

    private static ServerConVars Ratio(int value)
    {
        ServerConVars vars = new();
        string text = value.ToString(CultureInfo.InvariantCulture);
        vars.Apply(new SetConVarMessage(
        [
            new KeyValuePair<string, string>("sv_client_min_interp_ratio", text),
            new KeyValuePair<string, string>("sv_client_max_interp_ratio", text),
        ]));
        return vars;
    }

    private static Result Run(int ticks, int rise, InterpolationSchedule schedule, Route path, bool view, Shape shape = Shape.Moving)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = schedule };

        for (int tick = 0; tick <= ticks; tick++)
        {
            // The values move every tick (Moving); stop 40 ticks before the rise, so frames settle and `Settles` asks their
            // floor (Holding); or change once at 100 and then latch unchanged, armed thousands of ticks before the rise and
            // never settled (Armed — B864's unchanged latches keep `newer` short of the head).
            int moved = shape switch
            {
                Shape.Holding => Math.Min(tick, rise - 40),
                Shape.Armed => Math.Min(tick, 100),
                _ => tick,
            };
            float wave = moved % 100 / 100f;
            ScenePose pose = new()
            {
                X = moved,
                Yaw = moved % 360,
                Cycle = wave,
                PoseParameters = [wave],
                NewSequenceParity = view && tick >= rise ? 1 : 0,
            };

            track.Add(tick, pose, appliedAt: tick - 20, animationAppliedAt: tick - 20);
        }

        // A view that set the bones up at the rise and kept that reset as its anchor, the timeline storing none: the copy.
        BoneSetup? setup = view ? new BoneSetup(rise, 1, rise) : null;
        long frames = InterpolatedHistory.FramesReplayed;
        long copies = InterpolatedHistory.CopiesBuilt;
        long missed = InterpolatedHistory.FloorsReplayed;
        long checks = ScenePropTrack.SettleFloorChecks;
        List<long> replayingSamples = [];
        List<long> quietSamples = [];

        for (int tick = rise + 1; tick <= rise + 100; tick++)
        {
            InterpolationSchedule frame = schedule.AsOf(ScenePropTrack.UnannouncedRead(tick));
            long floors = InterpolatedHistory.FloorsAsked;
            long started = Stopwatch.GetTimestamp();

            if (path != Route.At)
            {
                track.Motion(tick, blend: true, frame, setup);
            }

            if (path != Route.Motion)
            {
                track.At(tick, frame, setup);
            }

            long elapsed = Stopwatch.GetTimestamp() - started;

            if (InterpolatedHistory.FloorsAsked != floors)
            {
                replayingSamples.Add(elapsed);
            }
            else
            {
                quietSamples.Add(elapsed);
            }
        }

        double micros = 1e6d / Stopwatch.Frequency;
        replayingSamples.Sort();
        quietSamples.Sort();

        return new Result(
            replayingSamples.Count,
            replayingSamples.Count > 0 ? replayingSamples[replayingSamples.Count / 2] * micros : 0d,
            quietSamples.Count,
            quietSamples.Count > 0 ? quietSamples[quietSamples.Count / 2] * micros : 0d,
            Math.Max(replayingSamples.Count > 0 ? replayingSamples[^1] : 0, quietSamples.Count > 0 ? quietSamples[^1] : 0) * micros,
            InterpolatedHistory.FloorsReplayed - missed,
            InterpolatedHistory.FramesReplayed - frames,
            InterpolatedHistory.CopiesBuilt - copies,
            ScenePropTrack.SettleFloorChecks - checks,
            [.. replayingSamples.Concat(quietSamples).Select(sample => sample * micros)]);
    }

    private enum Shape
    {
        Moving,
        Holding,
        Armed,
    }
}
