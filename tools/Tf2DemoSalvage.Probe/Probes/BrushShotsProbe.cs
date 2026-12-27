using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which bullets a map's own moving and switched pieces stopped, by class, and where to look for one (B1068).</summary>
/// <remarks>The doors are the control: they stopped bullets before B1068 too. Production's own `ClientShots`, over the installed map.</remarks>
public sealed class BrushShotsProbe : IProbe
{
    private const int Shown = 6;

    /// <inheritdoc/>
    public string Name => "brush-shots";

    /// <inheritdoc/>
    public string Summary => "bullets that a brush entity stopped, by its class, with the first of each: brush-shots <demo> [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine("brush-shots <demo> [toTick]");
            return;
        }

        int last = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        Dictionary<string, List<string>> stopped = new(StringComparer.Ordinal);
        int read = 0;
        int all = 0;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            IReadOnlyList<ShotImpact> impacts = rig.Shots.Impacts;
            read = Math.Min(read, impacts.Count);

            for (; read < impacts.Count; read++)
            {
                all++;
                ShotImpact impact = impacts[read];

                if (impact.BrushEntity < 0)
                {
                    continue;
                }

                ClientEntity? entity = host.Entities?.Get(impact.BrushEntity);
                string name = $"{entity?.ClassName ?? "?"} drawn {(impact.Brush is { Drawn: true } ? "yes" : "no")}";

                if (!stopped.TryGetValue(name, out List<string>? found))
                {
                    stopped[name] = found = [];
                }

                found.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {impact.Tick} entity {impact.BrushEntity} {entity?.ModelPath} at {impact.End.X:F0} {impact.End.Y:F0} {impact.End.Z:F0} from {impact.Start.X:F0} {impact.Start.Y:F0} {impact.Start.Z:F0}"));
            }

            if (host.PlaybackTick >= last)
            {
                break;
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}: {all} impacts, {stopped.Values.Sum(static found => found.Count)} on a brush entity"));

        foreach ((string name, List<string> found) in stopped.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {name}: {found.Count}"));

            foreach (string line in found.Take(Shown))
            {
                output.WriteLine("    " + line);
            }
        }
    }
}
