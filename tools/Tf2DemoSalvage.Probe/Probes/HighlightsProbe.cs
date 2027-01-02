using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>A demo's moments as the viewer lists them (<see cref="CarriedItems.Highlights"/>, D300 step 2).</summary>
/// <remarks>The counts are the control: the deaths are the demo's own `player_death`, which the text output counts by another route.</remarks>
public sealed class HighlightsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "highlights";

    /// <inheritdoc/>
    public string Summary => "a demo's airshots, streaks, medic picks and lives: highlights <demo> [how many of each=8]";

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

        int most = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 8;
        IReadOnlyList<Highlight> found = ItemLookAhead.Collect(File.ReadAllBytes(path)).Highlights;
        output.WriteLine($"{found.Count(static one => one.Victim is not null)} deaths");

        foreach (HighlightKinds kind in Enum.GetValues<HighlightKinds>().Where(static kind => kind != HighlightKinds.None))
        {
            List<Highlight> these = [.. found.Where(one => one.Kinds.HasFlag(kind))];
            output.WriteLine($"{kind}: {these.Count}");

            foreach (Highlight one in these.Take(most))
            {
                output.WriteLine($"  {one.Tick}-{one.End} {one.Name} > {one.Victim} with {one.Weapon}, {one.Kills} kills, charge {one.Charge}, {one.Kinds}");
            }
        }
    }
}
