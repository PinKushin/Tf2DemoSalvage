using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What decals a demo's server sent, by name, as the host heard them (B1230).</summary>
/// <remarks>The scorches are the control: every match has them.</remarks>
public sealed class DecalEventsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "decal-events";

    /// <inheritdoc/>
    public string Summary => "the decals a server sent, by name, and where one name's lie: decal-events <demo> [toTick] [name substring]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine(Summary);
            return;
        }

        int last = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        DemoHost? heard = null;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            heard = host;

            if (host.PlaybackTick >= last)
            {
                break;
            }
        }

        if (heard is null)
        {
            return;
        }

        DecalFeed feed = heard.Effects.Decals;

        foreach (IGrouping<string, SceneDecal> named in feed.All.GroupBy(decal => feed.Names.Name(decal.Index) ?? $"#{decal.Index}").OrderByDescending(static group => group.Count()))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{named.Count(),6} {named.Key}: {string.Join(", ", named.GroupBy(static decal => decal.Kind).Select(static kind => $"{kind.Key} {kind.Count()}"))}"));

            if (arguments.Count > 2 && named.Key.Contains(arguments[2], StringComparison.OrdinalIgnoreCase))
            {
                foreach (SceneDecal decal in named)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"       tick {decal.Tick} at {decal.Origin.X:F0} {decal.Origin.Y:F0} {decal.Origin.Z:F0} entity {decal.Entity} hitbox {decal.Hitbox}"));
                }
            }
        }
    }
}
