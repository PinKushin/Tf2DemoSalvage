using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How many times the viewer's checkpoint walk passes over a demo, and what each pass costs (B920, walk once).
/// </summary>
/// <remarks>
/// The passes are the walk's own record (<c>Checkpoints.Passes</c>), carried from where each was timed, never re-timed
/// here; the total beside them is this probe's stopwatch around the whole call, their control. The walk runs with the
/// install, as the viewer's does, and twice unless asked cold: both are printed, the first labelled cold (it pays the
/// install's first reads and JIT), the second warm.
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class CheckpointWalksProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "checkpoint-walks";

    /// <inheritdoc/>
    public string Summary =>
        "the passes the viewer's checkpoint walk takes over a demo, each with its wall time, and whether the walk covers the settings: checkpoint-walks <demo> [every s=2] [cold, to walk once rather than cold then warm]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("checkpoint-walks <demo> [every seconds=2] [cold]");
            return;
        }

        double every = arguments.Count > 1 ? double.Parse(arguments[1], CultureInfo.InvariantCulture) : TimelineWindows.SpacingSeconds;
        int everyTicks = (int)(every / ScenePropTrack.Tf2TickInterval);
        byte[] demo = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        WindowSettings settings = new(ProbeInstall.Interp());

        // `cold` alone for a demo whose walks take many minutes each.
        string[] runs = arguments.Count > 2 && arguments[2] == "cold" ? ["cold"] : ["cold", "warm"];

        foreach (string run in runs)
        {
            long started = Stopwatch.GetTimestamp();
            DemoTimeline.Checkpoints walked = DemoTimeline.Checkpoints.Walk(
                demo, everyTicks, settings, classes: game.ClassAnimation, models: game.ModelFacts)!;
            TimeSpan total = Stopwatch.GetElapsedTime(started);

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{Path.GetFileName(path)} {run}: {walked.Passes.Count} passes, {total.TotalSeconds:0.00} s in all; reach tracks {walked.Reach.TrackTicks}, output {walked.Reach.OutputTicks}; covers the settings: {walked.Covers(settings)}"));

            foreach ((string pass, TimeSpan took) in walked.Passes)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    {pass,-6} {took.TotalSeconds:0.00} s"));
            }
        }
    }
}
