using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which demos hold a live player whose anim state skips the movement and the aim — a control stun outside a taunt and a
/// kart, `ScenePlayer.AnimStateWritesPose` false while `AnimStateUpdates` holds — the case where a player's pose parameters
/// echo their per-frame latch (B876 session 5k, step 2).
/// </summary>
/// <remarks>
/// **Through `PlayersAt` and the production branch**, so the probe reports what the scene is handed. **The controls**,
/// printed per demo: live player-ticks (must be nonzero for any match), ticks in any `TF_COND_STUNNED` with the stun flags
/// seen (so a movement-only stun is told apart from no stun at all), and taunting ticks.
///
/// <code>
///   control-stun-search tf2-2026-pub-pov-clean auto-20101109-2141-cp_badlands
/// </code>
/// </remarks>
public sealed class ControlStunSearchProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "control-stun-search";

    /// <inheritdoc/>
    public string Summary =>
        "live players whose anim state skips the movement and aim (a control stun, B876 5k): control-stun-search <demo>...";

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

        foreach (string name in arguments)
        {
            if (DemoCorpus.Find(name, output) is { } path)
            {
                Search(output, path);
            }
        }
    }

    private static void Search(TextWriter output, string path)
    {
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        long alive = 0;
        long taunting = 0;
        Dictionary<int, long> stunnedByFlags = [];
        Dictionary<int, (int Start, int End, int Flags)> open = [];
        List<(int Entity, int Start, int End, int Flags)> runs = [];

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick++)
        {
            HashSet<int> seen = [];

            foreach (ScenePlayer player in timeline.PlayersAt(tick))
            {
                if (!player.AnimStateUpdates)
                {
                    continue;
                }

                alive++;

                if (player.Conditions.Has(PlayerConditions.Taunting))
                {
                    taunting++;
                }

                if (player.Conditions.Has(PlayerConditions.Stunned))
                {
                    int flags = player.StunFlags ?? -1;
                    stunnedByFlags[flags] = stunnedByFlags.GetValueOrDefault(flags) + 1;
                }

                if (player.AnimStateWritesPose)
                {
                    continue;
                }

                seen.Add(player.EntityIndex);
                open[player.EntityIndex] = open.TryGetValue(player.EntityIndex, out (int Start, int End, int Flags) run)
                    ? run with { End = tick }
                    : (tick, tick, player.StunFlags ?? -1);
            }

            foreach (int entity in open.Keys.Where(entity => !seen.Contains(entity)).ToList())
            {
                (int start, int end, int flags) = open[entity];
                runs.Add((entity, start, end, flags));
                open.Remove(entity);
            }
        }

        runs.AddRange(open.Select(pair => (pair.Key, pair.Value.Start, pair.Value.End, pair.Value.Flags)));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: ticks {timeline.FirstTick}-{timeline.LastTick}; control, live player-ticks {alive}, " +
            $"taunting {taunting}, stunned by flags [{string.Join(", ", stunnedByFlags.OrderBy(pair => pair.Key).Select(pair => $"{pair.Key}: {pair.Value}"))}]; " +
            $"anim state skipping the movement and aim: {runs.Count} runs, {runs.Sum(run => run.End - run.Start + 1)} ticks"));

        foreach ((int entity, int start, int end, int flags) in runs.Take(10))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  player {entity} ticks {start}-{end} flags {flags}"));
        }
    }
}
