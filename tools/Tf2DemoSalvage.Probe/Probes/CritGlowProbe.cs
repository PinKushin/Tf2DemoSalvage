using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every crit-boost glow a demo starts, as the host's players make them (B903).</summary>
/// <remarks>
/// Plays the demo on a host and reads <see cref="DemoHost.CritBoostsInto"/> each frame, as the viewer does, printing each
/// glow the tick it was made: player, weapon entity, team. Item attributes are not read (`no_crit_boost` answers yes), so a
/// glow on a weapon that cannot be boosted is listed. For choosing a tick to look at, not a measurement.
/// <code>
///   crit-glow koth_product_final
/// </code>
/// </remarks>
public sealed class CritGlowProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "crit-glow";

    /// <inheritdoc/>
    public string Summary => "every crit-boost weapon glow a demo starts, player, weapon and team: crit-glow <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("crit-glow <demo>");
            return;
        }

        HashSet<(int Entity, int Made)> seen = [];
        List<CritBoostRun> glows = [];
        List<CritPowerLoop> loops = [];
        List<ScenePlayer> players = [];
        int frames = 0;
        int withPlayers = 0;
        int charges = 0;

        output.WriteLine("no weapon rules: IsCritBoosted's weapon branches and CanBeCritBoosted's no_crit_boost are off");

        using IEnumerator<(DemoHost Host, TimelineFrame Frame)> walk = HostTicks.Walk(path);

        while (walk.MoveNext())
        {
            DemoHost host = walk.Current.Host;
            frames++;
            players.Clear();
            host.PlayersInto(players);
            withPlayers += players.Count > 0 ? 1 : 0;
            host.CritBoostsInto(glows, loops);
            charges = host.CritBoosts.ChargeCrits.Count;

            foreach (CritBoostRun run in glows.Where(run => seen.Add((run.Entity, run.Made))))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  tick {run.Made,7}  player {run.Entity,3}  weapon {run.Weapon,4}  team {run.Team}{(run.OnViewModel ? "  view model" : string.Empty)}"));
            }
        }

        // The control: a demo with no glow must still have had players to decide over.
        output.WriteLine($"{seen.Count} glows and {charges} demo charge changes over {frames} frames, {withPlayers} with players");
    }
}
