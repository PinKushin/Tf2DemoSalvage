using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which version of its map each demo was recorded on, and whether this machine has it (B894): the map, its hash, how many
/// demos carry it, what the viewer would draw, and the recording servers' own download addresses.
/// </summary>
/// <remarks>
/// **The production path for both halves**: <see cref="MapWanted.FromDemo"/> reads what the viewer's load reads, and
/// <see cref="MapProvider"/>'s <c>Installed</c> finds what it finds. Nothing is downloaded. **The control** is a demo on a map
/// known to be installed: it must come back "recorded version here".
/// <code>
///   map-version F:/Tf2DemoSalvage-lcor snakewater
/// </code>
/// </remarks>
public sealed class MapVersionProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "map-version";

    /// <inheritdoc/>
    public string Summary =>
        "the map version each demo recorded, and whether it is on this machine (B894): map-version <demo or folder> [map-name fragment]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1)
        {
            output.WriteLine(Summary);
            return;
        }

        IEnumerable<string> demos = Directory.Exists(arguments[0])
            ? Directory.EnumerateFiles(arguments[0], "*.dem", SearchOption.AllDirectories)
            : new[] { DemoCorpus.Find(arguments[0], output) }.OfType<string>();
        string fragment = arguments.Count > 1 ? arguments[1] : string.Empty;

        using MapProvider maps = MapProvider.Installed();
        List<(string Path, MapWanted Wanted)> read = [];

        foreach (string demo in demos)
        {
            try
            {
                MapWanted wanted = MapWanted.FromDemo(demo);

                if (wanted.Name.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                {
                    read.Add((demo, wanted));
                }
            }
            catch (Exception failure) when (failure is IOException or InvalidDataException)
            {
                output.WriteLine($"{Path.GetFileName(demo)}: {failure.Message}");
            }
        }

        foreach (IGrouping<(string Name, string Hash), (string Path, MapWanted Wanted)> version in read
            .GroupBy(demo => (demo.Wanted.Name, Hash: Convert.ToHexString([.. demo.Wanted.Checksum ?? []])))
            .OrderBy(version => version.Key.Name, StringComparer.Ordinal)
            .ThenByDescending(version => version.Count()))
        {
            string first = version.First().Path;
            MapFetch here = maps.Installed(first);
            string found = here switch
            {
                { Path: null } => "no copy here",
                { Status.Length: > 0 } => "ANOTHER VERSION here",
                _ => "recorded version here",
            };
            string servers = string.Join(
                ' ', version.Select(demo => demo.Wanted.DemoDownloadUrl?.AbsoluteUri).OfType<string>().Distinct(StringComparer.Ordinal));

            output.WriteLine(
                $"{version.Key.Name} {(version.Key.Hash.Length == 0 ? "(no hash)" : version.Key.Hash)} {version.Count()} demos, {found}, e.g. {Path.GetFileName(first)} {servers}");
        }

        output.WriteLine($"{read.Count} demos");
    }
}
