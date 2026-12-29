using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a demo says of its map's occluders at a tick: which are switched, by which area bits they count, the two sizes (B1229).</summary>
public sealed class OccludersProbe : IProbe
{
    private const int Areas = 256;

    /// <inheritdoc/>
    public string Name => "occluders";

    /// <inheritdoc/>
    public string Summary =>
        "a demo's occluders switched, its local player's area bits, and the two sizes: occluders <demo> <tick>; or how many each installed map has: occluders maps";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments is ["maps"])
        {
            Maps(output);
            return;
        }

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path ||
            !int.TryParse(arguments[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tick))
        {
            output.WriteLine("Give a demo and a tick: occluders <demo> <tick>");
            return;
        }

        using IEnumerator<(DemoHost Host, HostFrame Frame)> walk = HostTicks.Walk(path);
        if (HostTicks.WalkTo(walk, tick) is not { } host)
        {
            output.WriteLine("The demo has no frame.");
            return;
        }

        OccluderState state = host.Occluders;
        string areas = state.Areas is { } bits ? string.Join(' ', Enumerable.Range(0, Areas).Where(bits.HasArea)) : "never sent";
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"tick {host.PlaybackTick}, map {host.LevelName}: {state.Switched.Count} occluders, {state.Switched.Values.Count(static on => on)} on; the largest thing asked {state.MaxOccludeeArea}, the least occluder {state.MinOccluderArea}"));
        output.WriteLine($"areas: {areas}");
    }

    private static void Maps(TextWriter output)
    {
        if (ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine("No game folder.");
            return;
        }

        (int Maps, int With, int Occluders) total = default;

        // The game's own, and those a server gave.
        IEnumerable<string> maps = new[] { "maps", Path.Combine("download", "maps") }
            .Select(name => Path.Combine(folder, name))
            .Where(Directory.Exists)
            .SelectMany(static name => Directory.EnumerateFiles(name, "*.bsp", SearchOption.AllDirectories));

        foreach (string map in maps.Order(StringComparer.Ordinal))
        {
            int count = BspOccluders.Read(File.ReadAllBytes(map)).Count;
            total = (total.Maps + 1, total.With + (count > 0 ? 1 : 0), total.Occluders + count);
            output.WriteLine($"{count,5} {Path.GetFileName(map)}");
        }

        output.WriteLine($"{total.With} of {total.Maps} maps have occluders, {total.Occluders} in all");
    }
}
