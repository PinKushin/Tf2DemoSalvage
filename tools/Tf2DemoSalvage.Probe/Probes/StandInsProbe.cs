using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which demos hold a weapon whose model another takes the place of: a taunt's prop, the Caber's own two (B957).</summary>
/// <remarks>
/// The control is the count of weapon and class pairs held, which is never 0 for a match. `weapon-models` then says at which ticks.
/// </remarks>
public sealed class StandInsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "stand-ins";

    /// <inheritdoc/>
    public string Summary => "taunt props and Cabers a demo's players hold in a weapon's place: stand-ins <demo> [demo ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        GameContent game = ProbeInstall.Game(output);

        foreach (string fragment in arguments)
        {
            if (DemoCorpus.Find(fragment, output) is not { } path)
            {
                output.WriteLine($"No demo named '{fragment}'.");
                continue;
            }

            CarriedItems items = ItemLookAhead.Collect(File.ReadAllBytes(path));
            IEnumerable<string> props = items.TauntItems
                .Select(taunt => (taunt, Prop: game.Weapons.TauntProp(taunt.Item, taunt.PlayerClass)))
                .Where(static taunt => taunt.Prop is not null)
                .Select(static taunt => $"{taunt.taunt.Item} class {taunt.taunt.PlayerClass} {taunt.Prop}");

            output.WriteLine(
                $"{Path.GetFileName(path)}: {items.HeldWeapons.Count} held, {items.TauntItems.Count} taunt items, Caber {items.CaberModels.Count > 0}");

            foreach (string prop in props)
            {
                output.WriteLine($"   {prop}");
            }
        }
    }
}
