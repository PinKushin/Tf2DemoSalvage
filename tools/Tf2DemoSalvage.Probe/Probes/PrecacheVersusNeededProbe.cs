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
    public string Summary => "models the load names vs the precache tables' arrivals, and its item models from pairs vs the timeline: precache-vs-needed <demo>";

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
        CarriedItems items = ItemLookAhead.Collect(file);
        HashSet<string> fromPairs = DemoModels.Needed(timeline.Precached, items, game);

        // The pairs alone against the timeline's tracks: the wire models and entity lists are the look-ahead's, which no
        // track pair carries.
        CarriedItems plainPairs = [.. items];
        ComparePairsWithTimeline(output, timeline, plainPairs, game, DemoModels.Needed(timeline.Precached, plainPairs, game));
        output.WriteLine($"  wire models the look-ahead saw on item entities: {items.WireModels.Count}");

        // Slashes normalised on both sides: the engine's model names keep whatever the map or server wrote.
        HashSet<string> needed = new(fromPairs.Select(Slashed), StringComparer.OrdinalIgnoreCase);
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

        // The engine preloads `modelprecache` entries with RES_PRELOAD and loads the rest, and every `DynamicModels` entry, on
        // first use: which of those does nothing else on the list (the items, the panels, the preloaded entries) cover?
        List<PrecacheArrival> arrivals = Arrivals(file);
        HashSet<string> preloaded = new(
            arrivals.Where(arrival => arrival.Table == ModelPrecache.TableName && arrival.Preload).Select(arrival => Slashed(arrival.Name)),
            StringComparer.OrdinalIgnoreCase);
        HashSet<string> itemModels = new(
            game.Weapons.AllWornIn(items).Concat(game.Weapons.AllAttachmentsIn(items)).Concat(items.WireModels).Select(Slashed),
            StringComparer.OrdinalIgnoreCase);
        List<string> onFirstUse = [.. arrivals.Where(arrival => !(arrival.Table == ModelPrecache.TableName && arrival.Preload))
            .Select(arrival => Slashed(arrival.Name))
            .Where(name => ScenePropTrack.Classify(name) == SceneModelKind.Studio)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
        output.WriteLine(
            $"  first-use entries (no RES_PRELOAD, or DynamicModels), studio: {onFirstUse.Count}; " +
            $"covered by the items {onFirstUse.Count(itemModels.Contains)}, by a preloaded entry {onFirstUse.Count(preloaded.Contains)}");
        List<string> uncovered = [.. onFirstUse.Where(name => !itemModels.Contains(name) && !preloaded.Contains(name))];
        Report(output, "first-use entries nothing else covers", uncovered);

        // The engine loads a first-use entry only when an entity names it, so the misses that matter are the ones a track
        // draws. Control: a track names a first-use entry the items cover (a worn prop's model), or an empty answer says
        // nothing. A player is not a prop track, so a class model cannot be the control.
        HashSet<string> drawn = new(
            timeline.Props.SelectMany(track => track.Keyframes.Select(keyframe => track.FactsAt(keyframe.Tick).ModelPath))
                .OfType<string>().Select(Slashed),
            StringComparer.OrdinalIgnoreCase);
        int drawnCovered = onFirstUse.Count(name => itemModels.Contains(name) && drawn.Contains(name));
        output.WriteLine(drawnCovered > 0
            ? $"  tracks control: tracks name {drawnCovered} first-use entries the items cover"
            : "  tracks control FAILED: no track names a first-use entry");
        Report(output, "first-use entries nothing else covers that a track names", uncovered.Where(drawn.Contains));
    }

    /// <summary>
    /// D287's consumer held to the timeline: the load lists built from the look-ahead's pairs (production) against the same
    /// lists built from the timeline's tracks (<see cref="WeaponModels.ItemsOf"/>). Every other source is shared, so any
    /// difference is the pairs'. Control: the lists hold a worn model at all, or an equality would say nothing.
    /// </summary>
    private static void ComparePairsWithTimeline(
        TextWriter output, DemoTimeline timeline, CarriedItems items, GameContent game, HashSet<string> fromPairs)
    {
        CarriedItems tracked = [.. WeaponModels.ItemsOf(timeline)];
        HashSet<string> fromTimeline = DemoModels.Needed(timeline.Precached, tracked, game);
        tracked.AttachedModels.UnionWith(items.AttachedModels);
        HashSet<string> wornFromPairs = DemoModels.Worn(items, game);
        HashSet<string> wornFromTimeline = DemoModels.Worn(tracked, game);
        int itemModels = game.Weapons.AllWornIn(items).Concat(game.Weapons.AllAttachmentsIn(items))
            .Distinct(StringComparer.OrdinalIgnoreCase).Count();

        output.WriteLine(
            $"  pairs {items.Count}, timeline pairs {tracked.Distinct().Count()}; item models {itemModels}; " +
            $"needed from pairs {fromPairs.Count}, from timeline {fromTimeline.Count}; " +
            $"worn from pairs {wornFromPairs.Count}, from timeline {wornFromTimeline.Count}");
        Report(output, "needed, pairs only", fromPairs.Where(name => !fromTimeline.Contains(name)));
        Report(output, "needed, timeline only", fromTimeline.Where(name => !fromPairs.Contains(name)));
        Report(output, "worn, pairs only", wornFromPairs.Where(name => !wornFromTimeline.Contains(name)));
        Report(output, "worn, timeline only", wornFromTimeline.Where(name => !wornFromPairs.Contains(name)));

        if (itemModels == 0 || !fromPairs.SetEquals(fromTimeline) || !wornFromPairs.SetEquals(wornFromTimeline))
        {
            output.WriteLine("  pairs control FAILED: no item model, or the pairs' lists differ from the timeline's");
            Environment.ExitCode = 1;
        }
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
