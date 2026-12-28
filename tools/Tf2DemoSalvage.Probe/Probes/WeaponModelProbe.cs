using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Every weapon a player carries, and whether anything names a model for it.
/// </summary>
/// <remarks>
/// **The question the owner keeps asking in different words:** *"there is one medigun still not
/// drawing, it has to be something like the kritz or quick"*, then *"you never did fix the
/// medigun"*. The medigun itself draws now — a weapon's model comes from its ITEM
/// (<c>CEconEntity::SetModel</c> → <c>GetPlayerDisplayModel</c>, <c>econ_entity.cpp:1167</c>) and
/// that is implemented — so what is left is whichever weapons the item lookup ALSO fails to name.
///
/// **The model is the host's**, chosen by the weapon's own `UpdateModelIndex` (B957), so this is what the viewer draws.
///
/// **A weapon with no model here is a weapon that does not draw.** The report is each distinct (class, item, owner class,
/// model), which ended with an empty path, and which hold another model than the item's plain one: a style's, a taunt's prop,
/// a disguise's weapon, a broken Caber. <c>WIRE</c> is a weapon with no item, or one the host could not name. <c>UNINDEX</c> is one
/// TF2 would leave undrawn, since the demo indexes no such model, and the viewer draws by its name.
/// </remarks>
public sealed class WeaponModelProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "weapon-models";

    /// <inheritdoc/>
    public string Summary =>
        "weapons with no model, or another than their item's own: weapon-models [demo] [tick stride]";

    private const string DefaultDemo = "tf2-2026-pub-pov-clean";

    private const int DefaultStride = 100;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        string fragment = arguments.Count > 0 ? arguments[0] : DefaultDemo;
        int stride = arguments.Count > 1
            ? int.Parse(arguments[1], CultureInfo.InvariantCulture)
            : DefaultStride;

        string? path = DemoCorpus.Find(fragment, output);
        if (path is null)
        {
            output.WriteLine($"No demo named '{fragment}'.");
            return;
        }

        string? folder = ProbeInstall.Folder(output);

        output.WriteLine($"{Path.GetFileName(path)} stride {stride}");
        output.WriteLine($"game folder: {folder ?? "NOT FOUND — every lookup will answer null"}");

        GameContent game = ProbeInstall.Game(output);
        PlayedDemo played = ProbeInstall.Play(File.ReadAllBytes(path), game);

        // Reporting per tick would print the same weapon a thousand times.
        Dictionary<string, (string Verdict, string Own, int First, int Samples, int Held)> seen = new(StringComparer.Ordinal);

        List<ScenePlayer> players = [];
        List<SceneProp> props = [];

        for (int tick = played.FirstTick; tick <= played.LastTick; tick += stride)
        {
            players.Clear();
            played.PlayersAt(tick, players);

            props.Clear();
            played.PropsAt(tick, props);

            foreach (SceneProp prop in props.Where(static prop => prop.WeaponState is not null))
            {
                int? owner = prop.AttachedTo ?? prop.OwnedBy;
                // `ScenePlayer` is a struct, so `FirstOrDefault(...)?.PlayerClass` does not
                // compile — and would be wrong if it did, since a default struct is not "no
                // player". Selecting the nullable field says absent when there is none.
                int? ownerClass = players
                    .Where(player => player.EntityIndex == owner)
                    .Select(player => player.PlayerClass)
                    .FirstOrDefault();

                string key = string.Create(
                    CultureInfo.InvariantCulture,
                    $"{prop.ClassName} item {prop.ItemDefinitionIndex} class {ownerClass} model '{prop.ModelPath}'");

                string? own = prop.ItemDefinitionIndex is { } item
                    ? game.Weapons.WorldDisplayModel(item) ?? game.Weapons.For(item, prop.ClassName, ownerClass)
                    : null;

                string verdict = "ok      ";
                string? host = played.At(tick).Entities?.Get(prop.EntityIndex)?.ClientModelIndex;

                if (prop.ModelPath.Length == 0)
                {
                    verdict = NoModel;
                }
                else if (host is { Length: 0 })
                {
                    verdict = Unindexed;
                }
                else if (own is null || host is null)
                {
                    // No item, so the script's model as the server indexed it; or a weapon the host could not name.
                    verdict = Wire;
                }
                else if (!string.Equals(own, prop.ModelPath, StringComparison.OrdinalIgnoreCase))
                {
                    verdict = Another;
                }

                (string Verdict, string Own, int First, int Samples, int Held) held =
                    seen.TryGetValue(key, out (string Verdict, string Own, int First, int Samples, int Held) before)
                        ? before
                        : (verdict, own ?? string.Empty, tick, 0, 0);
                seen[key] = held with
                {
                    Samples = held.Samples + 1,
                    Held = held.Held + (prop.WeaponState == EntityState.WeaponActive ? 1 : 0),
                };
            }
        }

        foreach ((string key, (string Verdict, string Own, int First, int Samples, int Held) weapon) in seen
            .OrderBy(static pair => pair.Value.Verdict, StringComparer.Ordinal).ThenBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{weapon.Verdict} {key} item's own '{weapon.Own}' first at {weapon.First}, {weapon.Samples} samples, {weapon.Held} in hand"));
        }

        int Count(string verdict) => seen.Values.Count(weapon => weapon.Verdict == verdict);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"WEAPONS {seen.Count} distinct, {Count(NoModel)} with no model, {Count(Another)} with another than their item's own, {Count(Wire)} the wire's, {Count(Unindexed)} the demo never indexed"));
    }

    private const string Unindexed = "UNINDEX ";

    private const string Wire = "WIRE    ";

    private const string NoModel = "NO MODEL";

    private const string Another = "ANOTHER ";
}
