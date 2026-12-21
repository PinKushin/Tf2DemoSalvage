using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a demo's level load costs on the CPU side: its model list, the time, and the managed heap it leaves (D283 group D).</summary>
/// <remarks>
/// **The production path**, as <c>CorpseRecordProbe</c> runs it: <c>LoadedMap.Read</c> with the demo's timeline and D287's
/// pairs, <c>LevelSystems.Bind</c>, then <c>DemoModels.Precache</c>. The timeline is built before the clock starts, so the
/// time is the level load alone. The heap is read after full collections, with the map and the packed models alive.
///
/// **The control** is a class model (<c>models/player/*.mdl</c>) among the loaded entity models and a packed count above
/// zero: a load that read nothing would report a cheap load. What this cannot see: GPU uploads and native memory.
/// </remarks>
public sealed class LevelLoadProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "level-load";

    /// <inheritdoc/>
    public string Summary => "a demo's level load on the CPU side: models listed and loaded, time, managed heap left: level-load <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        DemoTimeline timeline = ProbeInstall.Timeline(file, output);
        string mapName = Core.Container.DemoHeader.Parse(file).MapName;

        if (mapName.Length == 0 || ProbeInstall.Map(mapName) is not { } mapPath || ProbeInstall.Game(output) is not { Archives.IsEmpty: false } game)
        {
            output.WriteLine("The demo's map or the game could not be found.");
            return;
        }

        byte[] mapBytes = File.ReadAllBytes(mapPath);
        CarriedItems items = ItemLookAhead.Collect(file);
        int listed = DemoModels.Needed(timeline.Precached, items, game).Count;
        int sprites = DemoModels.Sprites(timeline.Precached, items).Count;

        long before = Settled();
        Stopwatch taken = Stopwatch.StartNew();
        LoadedMap map = LoadedMap.Read(mapBytes, game, timeline.Precached, items, 0, NullLoggerFactory.Instance, mapPath);
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        LevelSystems.Bind(moment, models, map, LevelLighting.Unlit(NullLogger.Instance));
        DemoModels.Precache(models, timeline.Precached, items, game, NullLogger.Instance);
        double seconds = taken.Elapsed.TotalSeconds;
        long after = Settled();

        IReadOnlyCollection<string> loaded = map.Assets is { } assets ? [.. assets.EntityModels.Keys] : [];
        bool control = models.Count > 0 && loaded.Any(model =>
            model.StartsWith("models/player/", StringComparison.OrdinalIgnoreCase) && model.Count(c => c == '/') == 2);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: listed {listed} models and {sprites} sprites; loaded {loaded.Count} entity models; packed {models.Count} " +
            $"({models.Vertices.Count} vertices); load {seconds:F1} s; managed heap left {(after - before) / 1048576.0:F0} MB"));
        output.WriteLine(control ? "  control: a class model loaded and models packed" : "  control FAILED: no class model loaded or nothing packed");

        if (!control)
        {
            Environment.ExitCode = 1;
        }

        GC.KeepAlive(map);
        GC.KeepAlive(moment);
    }

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S1215:\"GC.Collect\" should not be called",
        Justification = "The measurement is the heap a load leaves live: a full collection before each reading.")]
    private static long Settled()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        return GC.GetTotalMemory(forceFullCollection: true);
    }
}
