using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Where `STUDIOHDR_FLAGS_TRANSLUCENT_TWOPASS` matters to an item (B1206).</summary>
/// <remarks>
/// With no argument: every item whose attached model has the flag and it has not, or the other way round; the control is the count of pairs read. With a demo
/// and ticks: the props of the flag that follow another, each drawn whole in both passes; the control is the count of props that follow at all.
/// </remarks>
public sealed class TwoPassProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "two-pass";

    /// <inheritdoc/>
    public string Summary => "items and attached models that differ in $mostlyopaque, or a demo's two-pass followers: two-pass [demo tick...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine("The game folder could not be found.");
            return;
        }

        GameArchives archives = GameArchives.Open(folder).WithoutCustom();
        Dictionary<string, bool?> known = new(StringComparer.OrdinalIgnoreCase);

        if (arguments.Count == 0)
        {
            Items(output, archives, known);
            return;
        }

        if (DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            return;
        }

        PlayedDemo played = ProbeInstall.Play(File.ReadAllBytes(path), output);

        foreach (string asked in arguments.Skip(1))
        {
            int tick = int.Parse(asked, CultureInfo.InvariantCulture);
            List<SceneProp> props = [];
            played.PropsAt(tick, props);
            List<SceneProp> following = [.. props.Where(static prop => prop.Follows)];
            List<SceneProp> twice = [.. following.Where(prop => TwoPass(archives, known, prop.ModelPath) == true)];

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"tick {tick}: {props.Count} props, {following.Count} follow another, {twice.Count} of them two-pass, " +
                $"{twice.Count(static prop => prop.WeaponState is null or 2)} worn or in the hands; " +
                $"{props.Count(static prop => prop is { BoneMerged: true, AttachedTo: not null, Follows: false })} merged with a parent and not following"));

            foreach (IGrouping<string, SceneProp> model in following.GroupBy(static prop => prop.ModelPath).OrderBy(static group => group.Key, StringComparer.Ordinal))
            {
                string flag = TwoPass(archives, known, model.Key) switch { true => "two-pass", false => "one-pass", _ => "NO FILE" };
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {model.Count(),3} {flag} {model.Key}"));
            }
        }
    }

    private static void Items(TextWriter output, GameArchives archives, Dictionary<string, bool?> known)
    {
        if (archives.Read("scripts/items/items_game.txt") is not { } bytes)
        {
            output.WriteLine("No items_game.txt.");
            return;
        }

        ItemSchema schema = ItemSchema.Read(bytes);
        HashSet<(string Item, string Attached)> pairs = [];
        SortedSet<string> differ = new(StringComparer.Ordinal);
        int missing = 0;

        foreach (int definition in schema.DefinitionIndices)
        {
            foreach (int team in new[] { SceneTeams.Red, SceneTeams.Blu })
            {
                List<string> attached = [.. schema.AttachedModelsFor(definition, team, festivized: true).Select(static each => each.Model)];

                if (attached.Count == 0)
                {
                    continue;
                }

                IEnumerable<string> models = Enumerable.Range(1, 9)
                    .Select(playerClass => schema.WorldDisplayModel(definition) ?? schema.PlayerDisplayModel(definition, playerClass, team, null))
                    .OfType<string>();

                foreach (string item in models)
                {
                    foreach (string model in attached.Where(model => pairs.Add((item, model))))
                    {
                        bool? own = TwoPass(archives, known, item);
                        bool? its = TwoPass(archives, known, model);
                        missing += own is null || its is null ? 1 : 0;

                        if (own is not null && its is not null && own != its)
                        {
                            differ.Add($"  item {(own.Value ? "two-pass" : "one-pass")} {item}, attached {(its.Value ? "two-pass" : "one-pass")} {model}");
                        }
                    }
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{pairs.Count} pairs of item model and attached model, {missing} with a file missing, {differ.Count} differ"));

        foreach (string line in differ)
        {
            output.WriteLine(line);
        }
    }

    /// <summary>The model's flag, or null for a file that is no model.</summary>
    private static bool? TwoPass(GameArchives archives, Dictionary<string, bool?> known, string path)
    {
        if (known.TryGetValue(path, out bool? held))
        {
            return held;
        }

        byte[]? bytes = path.EndsWith(".mdl", StringComparison.OrdinalIgnoreCase) ? archives.Read(path) : null;
        bool? flag = bytes is null || bytes.Length < StudioLayout.HeaderFlagsOffset + sizeof(int)
            ? null
            : (BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(StudioLayout.HeaderFlagsOffset)) & StudioModelFlags.TranslucentTwoPass) != 0;
        known[path] = flag;
        return flag;
    }
}
