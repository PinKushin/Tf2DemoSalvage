using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which worn items' networked model is not what the item resolve names for any class (D283 group D): the server set the
/// wire from the wearer's backpack style (<c>CEconWearable::InternalSetPlayerDisplayModel</c>, <c>econ_wearable.cpp:66-99</c>),
/// and the client draws that index (<c>CTFWearable::GetWorldModelIndex</c>, <c>tf_item_wearable.cpp:453-509</c>).
/// </summary>
/// <remarks>
/// A track counts as differing only when its wire model matches the production <see cref="WeaponModels.For(int?, string?, int?)"/>
/// for no class 0..9, so a per-class answer is never miscounted. Control: wearables whose wire DOES match, which every match
/// with stock cosmetics has; without them a difference would say nothing.
/// </remarks>
public sealed class WearableWireProbe : IProbe
{
    private const int Samples = 15;

    /// <inheritdoc/>
    public string Name => "wearable-wire";

    /// <inheritdoc/>
    public string Summary => "worn items whose networked model differs from the item resolve for every class: wearable-wire <demo>";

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
        HashSet<(int Item, string Wire)> differs = [];
        HashSet<(int Item, string Wire)> matches = [];

        foreach (ScenePropTrack track in timeline.Props)
        {
            if (track.ItemDefinitionIndex is not { } item || !IsWearable(track.ClassName))
            {
                continue;
            }

            HashSet<string?> resolved = new(
                Enumerable.Range(0, 10).Select(playerClass => game.Weapons.For(item, track.ClassName, playerClass)),
                StringComparer.OrdinalIgnoreCase);

            foreach ((int tick, ScenePose _) in track.Keyframes)
            {
                if (track.FactsAt(tick).ModelPath is { Length: > 0 } wire)
                {
                    (resolved.Contains(wire) ? matches : differs).Add((item, wire));
                }
            }
        }

        // A resolve that names nothing leaves the wire drawn already; the ones that name another model were drawn over it.
        int overdrawn = differs.Count(pair => game.Weapons.For(pair.Item, null, 0) is { Length: > 0 });
        output.WriteLine(
            $"{Path.GetFileName(path)}: worn (item, wire model) pairs matching the item resolve {matches.Count}, differing {differs.Count}, " +
            $"of which the resolve names another model {overdrawn}");
        output.WriteLine(matches.Count > 0 ? "  control: wearables whose wire matches" : "  control FAILED: no wearable wire matches");
        if (matches.Count == 0)
        {
            Environment.ExitCode = 1;
        }

        foreach ((int item, string wire) in differs.Where(pair => game.Weapons.For(pair.Item, null, 0) is { Length: > 0 })
            .OrderBy(pair => pair.Wire, StringComparer.OrdinalIgnoreCase).Take(Samples))
        {
            output.WriteLine($"    item {item}: wire {wire}; resolve {game.Weapons.For(item, null, 0)}");
        }
    }

    /// <summary>`CEconWearable`'s networked classes, which draw the wire (`tf_item_wearable.cpp:453`).</summary>
    private static bool IsWearable(string className) =>
        className.Contains("Wearable", StringComparison.Ordinal) || className.Contains("PowerupBottle", StringComparison.Ordinal);
}
