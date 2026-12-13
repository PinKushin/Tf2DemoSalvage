using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The viewer's background corpse record (D181) run headless over a whole demo: how far it reaches, and what stopped it (B911).
/// </summary>
/// <remarks>
/// **Through the production path**: the map read by <c>LoadedMap.Read</c>, the models bound by <c>LevelSystems.Bind</c> and
/// packed by <c>DemoModels.Precache</c>, a <c>TimelineMoments</c> given the suppliers <c>DemoSystems.Bind</c> and
/// <c>ViewerPresenter</c> give it, the world from <c>IvpMapWorld.Factory</c> as <c>ReadMap</c> builds it, then
/// <c>RecordedCorpses</c> and <c>CorpseRecord.Run</c> as <c>StartCorpseRecord</c> runs them. An optional tick window keeps only
/// the corpses that die inside it, for a faster repro.
/// <code>
///   corpse-record z1800
///   corpse-record z1800 20000 21200
/// </code>
/// </remarks>
public sealed class CorpseRecordProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "corpse-record";

    /// <inheritdoc/>
    public string Summary => "B911: the background corpse record over a demo, its reached tick and any failure: corpse-record <demo> [first death tick] [last death tick]";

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

        int from = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MinValue;
        int to = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : int.MaxValue;
        byte[] file = File.ReadAllBytes(path);
        DemoTimeline timeline = ProbeInstall.Timeline(file, output);
        string mapName = Core.Container.DemoHeader.Parse(file).MapName;

        if (mapName.Length == 0 || ProbeInstall.Map(mapName) is not { } mapPath || ProbeInstall.Game(output) is not { Archives.IsEmpty: false } game)
        {
            output.WriteLine("The demo's map or the game could not be found.");
            return;
        }

        byte[] mapBytes = File.ReadAllBytes(mapPath);
        IReadOnlySet<(string ClassName, int Item)> items = ItemLookAhead.Collect(file);
        LoadedMap map = LoadedMap.Read(mapBytes, game, timeline, items, 0, NullLoggerFactory.Instance, mapPath);
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        PlayerAppearances appearances = new(NullLogger.Instance) { Timeline = timeline };

        LevelSystems.Bind(moment, models, map, LevelLighting.Unlit(NullLogger.Instance));
        LevelSystems.BindGame(moment, appearances, game);
        DemoModels.Precache(models, timeline, items, game, NullLogger.Instance);

        TimelineMoments source = new(timeline)
        {
            ClassModels = () => appearances.Game?.Classes is { } classes ? classes.Model : null,
            Items = () => appearances.Game?.Weapons.Items,
            Gibs = model => DemoModels.BreakPiecesOf(model, game),
            Appearance = () => moment.Appearance,
            Bodygroups = () => models,
        };

        List<RecordedCorpse> corpses = [.. source.RecordedCorpses().Where(c => c.Corpse.FirstTick >= from && c.Corpse.FirstTick <= to)];
        VphysicsSurfaceProps surfaces = game.Surfaces ?? new VphysicsSurfaceProps([]);
        CorpseRecord record = new(corpses);
        Stopwatch taken = Stopwatch.StartNew();
        string failed = "no";

        try
        {
            record.Run(models.Geometry, IvpMapWorld.Factory(mapBytes, game, surfaces, NullLogger.Instance), surfaces, timeline.IntervalPerTick, CancellationToken.None, timeline.Clock);
        }
        catch (Exception failure) when (failure is InvalidOperationException or AggregateException)
        {
            failed = failure.ToString();
        }

        int last = corpses.Count > 0 ? corpses.Max(c => c.LastTick) : int.MinValue;

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {corpses.Count} bodies, last corpse tick {last}; reached {record.Reached} in {taken.Elapsed.TotalSeconds:F1} s; failed: {failed}"));
    }
}
