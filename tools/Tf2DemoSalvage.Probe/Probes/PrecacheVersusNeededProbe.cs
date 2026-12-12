using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The models the viewer loads today (<c>DemoModels.Needed</c>, a walk of the timeline) against the models the engine's
/// precache callbacks would load (<c>modelprecache</c> and <c>DynamicModels</c> arrivals, through the production
/// <see cref="PrecacheArrivals"/>), over a whole demo (D283 group D). Measures the gap the port has to close.
/// </summary>
/// <remarks>
/// Control: the gap is only believed when both sets name the demo's own class models (<c>models/player/*.mdl</c>),
/// which every TF2 demo with a player precaches and draws.
/// </remarks>
public sealed class PrecacheVersusNeededProbe : IProbe
{
    private const int Samples = 25;

    /// <inheritdoc/>
    public string Name => "precache-vs-needed";

    /// <inheritdoc/>
    public string Summary => "models the timeline-driven load names vs the precache tables' arrivals: precache-vs-needed <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        // Slashes normalised on both sides: the engine's model names keep whatever the map or server wrote.
        HashSet<string> needed = new(DemoModels.Needed(timeline, game).Select(Slashed), StringComparer.OrdinalIgnoreCase);
        HashSet<string> tables = new(Arrivals(file).Select(arrival => Slashed(arrival.Name)), StringComparer.OrdinalIgnoreCase);

        bool control = needed.Any(IsClassModel) && tables.Any(IsClassModel);
        output.WriteLine($"{Path.GetFileName(path)}: needed {needed.Count}, tables {tables.Count}, both {needed.Count(tables.Contains)}");
        output.WriteLine(control ? "  control: both name a class model" : "  control FAILED: a set names no class model");
        if (!control)
        {
            Environment.ExitCode = 1;
        }

        Report(output, "needed only", needed.Where(name => !tables.Contains(name)));
        Report(output, "tables only", tables.Where(name => !needed.Contains(name)));
    }

    private static string Slashed(string name) => name.Replace('\\', '/');

    private static bool IsClassModel(string name) =>
        name.StartsWith("models/player/", StringComparison.OrdinalIgnoreCase) && name.Count(c => c == '/') == 2;

    private static void Report(TextWriter output, string label, IEnumerable<string> names)
    {
        List<string> sorted = [.. names.Order(StringComparer.OrdinalIgnoreCase)];
        output.WriteLine($"  {label}: {sorted.Count}");

        // Grouped by the first two folders, so a whole family (sprites, gibs, items) shows as one line.
        foreach (IGrouping<string, string> family in sorted.GroupBy(Family, StringComparer.OrdinalIgnoreCase).OrderByDescending(group => group.Count()))
        {
            output.WriteLine($"    {family.Count(),5} {family.Key}  e.g. {string.Join(", ", family.Take(3))}");
        }

        foreach (string name in sorted.Take(Samples))
        {
            output.WriteLine($"      {name}");
        }
    }

    private static string Family(string name)
    {
        if (name.StartsWith('*'))
        {
            return "*N (brush models)";
        }

        string[] parts = name.Split('/');
        return parts.Length > 2 ? $"{parts[0]}/{parts[1]}" : parts[0];
    }

    private static List<PrecacheArrival> Arrivals(byte[] file)
    {
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(file).NetworkProtocol };
        PrecacheArrivals tables = new();
        List<PrecacheArrival> arrived = [];

        foreach (DemoCommand command in DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)))
        {
            // The host's own read of a command's messages (`DemoHost`).
            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (message is CreateStringTableMessage created)
                {
                    arrived.AddRange(tables.Read(created.Name, created.Entries, replace: true, command.Tick));
                }
                else if (message is UpdateStringTableMessage updated && state.StringTableName(updated.TableId) is { } name)
                {
                    arrived.AddRange(tables.Read(name, updated.Entries, replace: false, command.Tick));
                }
            }
        }

        return [.. arrived.Where(arrival => arrival.Table is ModelPrecache.TableName or ModelPrecache.DynamicTableName)];
    }
}
