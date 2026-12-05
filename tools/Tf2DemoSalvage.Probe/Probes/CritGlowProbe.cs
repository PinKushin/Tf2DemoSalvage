using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every crit-boost glow a demo starts, by the production decision (B903).</summary>
/// <remarks>
/// Walks the timeline's frames forward through <see cref="CritBoostEffects.At"/> — the class the viewer asks — and prints
/// each run the tick it first appears: player, weapon entity, team. Item attributes are not read (`no_crit_boost` answers
/// yes), so a run on a weapon that cannot be boosted is listed. For choosing a tick to look at, not a measurement.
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

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        CritBoostEffects effects = new();
        HashSet<(int Entity, int From)> seen = [];
        int runs = 0;

        output.WriteLine($"recorder {timeline.RecorderEntityIndex?.ToString(CultureInfo.InvariantCulture) ?? "none"}");
        output.WriteLine("no install read: IsCritBoosted's weapon branches and CanBeCritBoosted's no_crit_boost are off");

        foreach (TimelineFrame frame in timeline.Frames)
        {
            foreach (CritBoostRun run in effects.At(
                    frame.Tick, timeline.PlayersAt, timeline.RecorderEntityIndex, static _ => true, null, timeline.FirstTick,
                    then => timeline.ServerTimeAt(then), timeline.Dormancy.DeletedAfter)
                .Where(run => seen.Add((run.Entity, run.From))))
            {
                runs++;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  tick {run.From,7}  player {run.Entity,3}  weapon {run.Weapon,4}  team {run.Team}"));
            }
        }

        // The control: a demo with no glow must still have had players to decide over.
        output.WriteLine($"{runs} runs over {timeline.Frames.Count} frames");
    }
}
