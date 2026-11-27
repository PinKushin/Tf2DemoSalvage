using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What the pruned floor's replay costs a sample inside a delay rise's window, on a synthetic track (B891 review 11).
/// </summary>
/// <remarks>
/// **Synthetic because no recording at hand has a rise**: `same-tick-latch` reports every gcor demo's delay constant, so a
/// `--measure` on a real demo never enters the replay. The track latches every tick with the animation time 20 behind and
/// the cycle tick/100, the shape of `PrunedFloorConformanceTests`; the delay is 8 ticks, rises to 34 at
/// <c>rise</c> and to 61 a window later, so every sample from the first rise to the window's end walks a replay. The
/// **control** is the same track under a constant delay, which never enters it: the difference is the rise machinery,
/// replay included. Each sample is a cold `At` on a fresh schedule read, as the viewer asks once per frame; the time is
/// the mean over the window, best of three runs. Reports and asserts nothing (D126).
/// </remarks>
public sealed class PruneReplayCostProbe : IProbe
{
    private const string Usage = "prune-replay-cost [ticks] [rise]";

    /// <inheritdoc/>
    public string Name => "prune-replay-cost";

    /// <inheritdoc/>
    public string Summary => "the pruned floor's replay cost per sample in a rise window, synthetic, against a constant delay: " + Usage;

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

        // The window: from the rise to where the target passes the furthest frame's again (61 ticks back, then ~70 frames).
        int from = rise + 1;
        int to = rise + 100;

        double risen = Best(ticks, rising, from, to, out int floored);
        double flat = Best(ticks, constant, from, to, out _);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{ticks} entries, samples {from}-{to}: rise {risen:0.000} us/sample, constant {flat:0.000} us/sample, " +
            $"difference {risen - flat:0.000} us ({floored} samples below the furthest frame's target)"));
    }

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

    /// <summary>The best of three runs' mean microseconds per sample, each on a freshly built track.</summary>
    private static double Best(int ticks, InterpolationSchedule schedule, int from, int to, out int inWindow)
    {
        double best = double.MaxValue;
        inWindow = 0;

        for (int run = 0; run < 3; run++)
        {
            ScenePropTrack track = new(entityIndex: 3, "models/props_gameplay/door.mdl") { Interpolation = schedule };

            for (int tick = 0; tick <= ticks; tick++)
            {
                track.Add(tick, new ScenePose { Cycle = tick % 100 / 100f }, appliedAt: 0, animationAppliedAt: tick - 20);
            }

            inWindow = 0;
            Stopwatch clock = Stopwatch.StartNew();

            for (int tick = from; tick <= to; tick++)
            {
                InterpolationSchedule frame = schedule.AsOf(ScenePropTrack.UnannouncedRead(tick));

                if (track.At(tick, frame, null) is not null && tick - frame.TicksAt(tick) < frame.MaxTargetBefore(tick))
                {
                    inWindow++;
                }
            }

            clock.Stop();
            best = Math.Min(best, clock.Elapsed.TotalMicroseconds / (to - from + 1));
        }

        return best;
    }
}
