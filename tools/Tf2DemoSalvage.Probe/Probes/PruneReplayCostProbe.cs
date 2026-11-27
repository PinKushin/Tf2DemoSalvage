using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What the pruned floor's replay costs a sample inside a delay rise's window, on a synthetic track (B891 reviews 11, 12).
/// </summary>
/// <remarks>
/// **Synthetic because no recording at hand has a rise** (the `same-tick-latch` scan). The track latches every tick with
/// the simulation and animation times 20 behind, and all four interpolated variables move: X = tick, yaw = tick mod 360,
/// the cycle and one pose parameter (tick mod 100)/100. The schedule is `cl_interp_ratio` clamped to 10 at
/// <c>rise</c> and to 18 at <c>rise + 25</c> under the default `cl_updaterate` 20, so 0.5 s and 0.9 s; the delays it
/// prints are read off the schedule itself, not restated. The **control** is the same track under a constant delay.
///
/// **Which samples replay is carried from the code that replays** (B243): <c>InterpolatedHistory.FloorsReplayed</c> is
/// counted where the replay starts, so a sample is "replaying" when that counter moved during it, and the frames walked
/// are <c>FramesReplayed</c>'s. Each sample is timed alone and the means are per class — replaying, not replaying — so
/// no mean mixes the two. Samples run in playback order, a fresh schedule read per tick as the viewer asks once per
/// frame; each path is the best of three runs on a freshly built track. Routes: `At` alone, `Motion` alone, and both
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

        foreach (Route path in (Route[])[Route.At, Route.Motion, Route.Both])
        {
            foreach (bool view in (bool[])[false, true])
            {
                Result risen = Best(ticks, rise, rising, path, view);
                Result flat = Best(ticks, rise, constant, path, view);

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{path,-6} {(view ? "view" : "no view"),-7}: {risen.Replaying} replaying samples, mean " +
                    $"{risen.ReplayingMicros:0.000} us, median {risen.ReplayingMedian:0.000}, max {risen.ReplayingMax:0.000}; " +
                    $"{risen.FramesReplayed} frames replayed, " +
                    $"{risen.CopiesBuilt} copies built; {risen.Quiet} other samples at {risen.QuietMicros:0.000} us; " +
                    $"constant delay {flat.QuietMicros:0.000} us ({flat.Replaying} replaying)"));
            }
        }
    }

    private enum Route
    {
        At,
        Motion,
        Both,
    }

    private readonly record struct Result(
        int Replaying, double ReplayingMicros, double ReplayingMedian, double ReplayingMax, int Quiet, double QuietMicros,
        long FramesReplayed, long CopiesBuilt);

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

    /// <summary>The run with the least time per replaying sample of three, each on a freshly built track.</summary>
    private static Result Best(int ticks, int rise, InterpolationSchedule schedule, Route path, bool view)
    {
        Result? best = null;

        for (int run = 0; run < 3; run++)
        {
            Result result = Run(ticks, rise, schedule, path, view);

            if (best is not { } so || Score(result) < Score(so))
            {
                best = result;
            }
        }

        return best!.Value;

        static double Score(Result result) => result.Replaying > 0 ? result.ReplayingMicros : result.QuietMicros;
    }

    private static Result Run(int ticks, int rise, InterpolationSchedule schedule, Route path, bool view)
    {
        ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = schedule };

        for (int tick = 0; tick <= ticks; tick++)
        {
            float wave = tick % 100 / 100f;
            ScenePose pose = new()
            {
                X = tick,
                Yaw = tick % 360,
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
        List<long> replayingSamples = [];
        double quietTicks = 0d;
        int quiet = 0;

        for (int tick = rise + 1; tick <= rise + 100; tick++)
        {
            InterpolationSchedule frame = schedule.AsOf(ScenePropTrack.UnannouncedRead(tick));
            long floors = InterpolatedHistory.FloorsReplayed;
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

            if (InterpolatedHistory.FloorsReplayed != floors)
            {
                replayingSamples.Add(elapsed);
            }
            else
            {
                quiet++;
                quietTicks += elapsed;
            }
        }

        double micros = 1e6d / Stopwatch.Frequency;
        int replaying = replayingSamples.Count;
        long total = 0;

        foreach (long sample in replayingSamples)
        {
            total += sample;
        }

        replayingSamples.Sort();

        return new Result(
            replaying,
            replaying > 0 ? total * micros / replaying : 0d,
            replaying > 0 ? replayingSamples[replaying / 2] * micros : 0d,
            replaying > 0 ? replayingSamples[^1] * micros : 0d,
            quiet,
            quiet > 0 ? quietTicks * micros / quiet : 0d,
            InterpolatedHistory.FramesReplayed - frames,
            InterpolatedHistory.CopiesBuilt - copies);
    }
}
