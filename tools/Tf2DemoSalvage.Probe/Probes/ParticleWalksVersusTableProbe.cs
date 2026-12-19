using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The particle systems the level load lists (<c>LoadedMap.ParticleSystemsUsed</c>, with no tracers) that the demo's own
/// <c>ParticleEffectNames</c> table does not hold (D283 group G 3c): what the client's own lists add beyond the server's
/// precaches. Before 3c this measured the explosion, heal beam and muzzle flash walks, which named nothing beyond the
/// table on a 2017 match and only the two targeted beams on a 2008 SourceTV demo, and so went.
/// </summary>
/// <remarks>
/// Control: the table must hold <c>critgun_weaponmodel_red</c>, which <c>CTFPlayer::Precache</c> precaches for every
/// player (tf_player.cpp:3034-3035); a table without it is a broken read, not an answer.
/// </remarks>
public sealed class ParticleWalksVersusTableProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "particle-walks-vs-table";

    /// <inheritdoc/>
    public string Summary => "particle systems the level load lists beyond the demo's ParticleEffectNames table: particle-walks-vs-table <demo>";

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

        HashSet<string> table = new(
            timeline.Precached.Where(arrival => arrival.Table == PrecacheArrivals.ParticleTableName).Select(arrival => arrival.Name),
            StringComparer.OrdinalIgnoreCase);
        List<string> used = LoadedMap.ParticleSystemsUsed(game, timeline.Precached, ItemLookAhead.Collect(file), []);
        List<string> beyond = [.. used.Distinct(StringComparer.OrdinalIgnoreCase).Where(name => !table.Contains(name)).Order(StringComparer.Ordinal)];

        output.WriteLine($"{Path.GetFileName(path)}: table {table.Count}, listed {used.Count}, beyond the table {beyond.Count}");
        if (!table.Contains("critgun_weaponmodel_red"))
        {
            output.WriteLine("  control FAILED: the table has no critgun_weaponmodel_red");
            Environment.ExitCode = 1;
        }

        foreach (string name in beyond)
        {
            output.WriteLine($"  {name}");
        }
    }
}
