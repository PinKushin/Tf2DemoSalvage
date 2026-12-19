using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The demo's <c>soundprecache</c> table against the sounds the look-ahead lists as played (<c>PlayedSounds</c>), each
/// decoded into its own uncapped <c>SoundCache</c>: what precaching the whole table, as the client's table callback does,
/// would hold against the 512 MB cap (D283 group G 3c).
/// </summary>
/// <remarks>Control: the played list must decode something, or the cache read nothing and both sizes mean nothing.</remarks>
public sealed class SoundTableVersusPlayedProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "sound-table-vs-played";

    /// <inheritdoc/>
    public string Summary => "soundprecache table against the played sounds, decoded sizes: sound-table-vs-played <demo>";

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

        List<string> table = [.. timeline.Precached.Where(arrival => arrival.Table == SoundNames.TableName)
            .Select(arrival => arrival.Name).Where(name => name.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        List<string> played = [.. ItemLookAhead.Collect(file).PlayedSounds];
        List<string> recorded = [.. timeline.Sounds.Where(sound => !sound.IsStop && sound.Name.Length > 0)
            .Select(sound => sound.Name).Distinct(StringComparer.OrdinalIgnoreCase)];
        HashSet<string> inTable = new(table, StringComparer.OrdinalIgnoreCase);

        // The look-ahead's list against the timeline's record of the same messages, in first-played order.
        output.WriteLine($"  look-ahead list equals the timeline's: {played.SequenceEqual(recorded, StringComparer.OrdinalIgnoreCase)} ({played.Count} against {recorded.Count})");

        SoundCacheHeld tableHeld = Held(table, game);
        SoundCacheHeld playedHeld = Held(played, game);

        output.WriteLine($"{Path.GetFileName(path)}: table {table.Count}, played {played.Count}, played not in table {played.Count(name => !inTable.Contains(name))}");
        output.WriteLine($"  table:  {tableHeld.Sounds} decoded, {(tableHeld.WaveBytes + tableHeld.Mp3Bytes) / 1048576d:0.0} MB, {tableHeld.Misses} missing");
        output.WriteLine($"  played: {playedHeld.Sounds} decoded, {(playedHeld.WaveBytes + playedHeld.Mp3Bytes) / 1048576d:0.0} MB, {playedHeld.Misses} missing");
        if (playedHeld.Sounds == 0)
        {
            output.WriteLine("  control FAILED: the played list decoded nothing");
            Environment.ExitCode = 1;
        }

        foreach (string name in played.Where(name => !inTable.Contains(name)).Take(20))
        {
            output.WriteLine($"  played only: {name}");
        }
    }

    private static SoundCacheHeld Held(IEnumerable<string> names, GameContent game)
    {
        SoundCache cache = new(NullLogger.Instance, long.MaxValue);
        cache.Level(game.Archives.Read);
        cache.Precache(names);
        return cache.Held;
    }
}
