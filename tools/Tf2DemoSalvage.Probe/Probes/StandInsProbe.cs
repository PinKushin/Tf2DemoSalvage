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
    public string Summary =>
        "taunt props and Cabers a demo's players hold in a weapon's place; with --play, each such moment and what is drawn: stand-ins [--play] <demo> [demo ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        GameContent game = ProbeInstall.Game(output);

        foreach (string fragment in arguments)
        {
            if (fragment == Play)
            {
                continue;
            }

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

            if (arguments.Contains(Play))
            {
                Moments(output, ProbeInstall.Play(File.ReadAllBytes(path), game));
            }
        }
    }

    private const string Play = "--play";

    /// <summary>Every change of a taunting player's weapon, or of a held Caber: what the host holds and what a view is handed.</summary>
    private static void Moments(TextWriter output, PlayedDemo played)
    {
        const int Stride = 5;
        Dictionary<int, string> last = [];
        List<SceneProp> props = [];

        for (int tick = played.FirstTick; tick <= played.LastTick; tick += Stride)
        {
            if (played.At(tick).Entities is not { } list)
            {
                continue;
            }

            props.Clear();
            played.PropsAt(tick, props);

            foreach (ClientEntity player in list.All.Where(static entity => entity is { IsPlayer: true, IsDormant: false }))
            {
                ClientEntity? weapon = player.ActiveWeapon is { } held ? list.Get(held) : null;
                bool taunts = player.Conditions.Has(PlayerConditions.Taunting);
                if (!taunts && weapon?.ClassName != "CTFStickBomb")
                {
                    last.Remove(player.Index);
                    continue;
                }

                string drawn = props.Where(prop => prop.EntityIndex == weapon?.Index).Select(static prop => prop.ModelPath).FirstOrDefault() ?? "not drawn";
                string said = $"player {player.Index} class {player.PlayerClass} taunts {taunts} index {player.TauntIndex} slot {player.ActiveTauntSlot} "
                    + $"item {player.TauntItemDefIndex}, {weapon?.ClassName} {weapon?.Index} holds '{weapon?.ModelPath}', handed '{drawn}'";
                if (last.GetValueOrDefault(player.Index) != said)
                {
                    output.WriteLine($"   {tick}: {said}");
                    last[player.Index] = said;
                }
            }
        }
    }
}
