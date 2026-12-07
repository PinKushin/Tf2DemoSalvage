using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Every prop's `Motion` and `At` over the 100 ticks after a delay rise imposed at the middle of its life, one line a sample,
/// for diffing two builds on a real recording (B891 review 14, item 12).
/// </summary>
/// <remarks>
/// The rise is `anchored-copy-cost`'s (`cl_interp_ratio` clamped to 10, 8 → 34 ticks), with no view. Each line carries what
/// the code returned (B243): `Motion`'s changing flag and wake, and `At`'s position, angles and cycle, printed round-trip
/// (`R`), so two builds' outputs differ exactly where their answers do. Reports and asserts nothing (D126).
/// </remarks>
public sealed class RiseSamplesProbe : IProbe
{
    private const string Usage = "rise-samples <demo>";

    /// <inheritdoc/>
    public string Name => "rise-samples";

    /// <inheritdoc/>
    public string Summary => "every prop's Motion and At after an imposed delay rise, one line a sample, for diffing builds: " + Usage;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Usage);
            return;
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        ServerConVars raised = new();
        raised.Apply(new SetConVarMessage(
        [
            new KeyValuePair<string, string>("sv_client_min_interp_ratio", "10"),
            new KeyValuePair<string, string>("sv_client_max_interp_ratio", "10"),
        ]));

        foreach (ScenePropTrack track in timeline.Props)
        {
            int first = track.FirstTick;
            int last = Math.Min(track.EndTick, timeline.LastTick) - 1;

            if (last - first < 400)
            {
                continue;
            }

            int rise = (first + last) / 2;
            track.Interpolation = InterpolationSchedule.From(
                new ClientInterp(), new ServerConVars(), [(rise, raised)], timeline.IntervalPerTick);

            for (int tick = rise + 1; tick <= Math.Min(rise + 100, last); tick++)
            {
                InterpolationSchedule frame = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));
                (bool changing, double wake) = track.Motion(tick, blend: true, frame, null);
                ScenePose? pose = track.At(tick, frame, null);

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{track.EntityIndex} {first} {tick} {changing} {wake:R} " +
                    $"{(pose is { } at ? $"{at.X:R} {at.Y:R} {at.Z:R} {at.Pitch:R} {at.Yaw:R} {at.Roll:R} {at.Cycle:R}" : "none")}"));
            }
        }
    }
}
