using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The loose props each installed map gives the client, which of them it keeps, and why the others go (B1037).</summary>
/// <remarks>
/// Read by <see cref="MapClientProps"/>, the viewer's own. **The control** is the count of `prop_physics_multiplayer` in the lump beside those
/// answered for, and itemtest's cone, which TF2's films show.
/// </remarks>
public sealed class ClientPropsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "client-props";

    /// <inheritdoc/>
    public string Summary => "the loose props installed maps give the client, kept and refused: client-props [map substring] [list]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Folder(output) is not { } folder)
        {
            return;
        }

        string filter = arguments.Count > 0 ? arguments[0] : string.Empty;
        bool list = arguments.Count > 1;
        GameArchives archives = GameArchives.Open(folder);
        PropData data = PropData.Read(archives.Read);
        Dictionary<ClientPropRefusal, int> total = [];
        Dictionary<string, int> kept = [];
        (int Maps, int WithAny, int WithKept, int Zones, int Breaks, int Asleep, int Still, int Bleeds) sum = default;

        foreach (string map in Directory.EnumerateFiles(Path.Combine(folder, "maps"), "*.bsp").Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileNameWithoutExtension(map);
            if (!name.Contains(filter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            byte[] bytes = File.ReadAllBytes(map);
            PakFile pak = PakFile.ReadFrom(bytes);
            Dictionary<string, ClientPropModel?> models = [];
            IReadOnlyList<BspEntity> entities = BspEntities.ReadFrom(bytes);
            ImmutableArray<ClientPropSpawn> props = MapClientProps.Read(entities, ModelOf, data);

            ClientPropModel? ModelOf(string path)
            {
                if (!models.TryGetValue(path, out ClientPropModel? known))
                {
                    known = ClientPropModel.Read(path, file => pak.ReadFile(file) ?? archives.Read(file), NullLogger.Instance);
                    models[path] = known;
                }

                return known;
            }

            int zones = MapClientProps.Zones(entities).Length;

            sum.Maps++;
            sum.Zones += zones;
            sum.WithAny += props.Length > 0 ? 1 : 0;

            foreach (ClientPropSpawn prop in props)
            {
                total[prop.Refusal] = total.GetValueOrDefault(prop.Refusal) + 1;
                if (prop.Refusal != ClientPropRefusal.None)
                {
                    continue;
                }

                kept[prop.Model] = kept.GetValueOrDefault(prop.Model) + 1;
                sum.Breaks += prop.Settings.Health != 0 ? 1 : 0;
                sum.Asleep += (prop.SpawnFlags & MapClientProps.StartAsleep) != 0 ? 1 : 0;
                sum.Still += (prop.SpawnFlags & MapClientProps.MotionDisabled) != 0 ? 1 : 0;
                sum.Bleeds += (prop.Settings.Interactions & (1 << PropData.WorldBloodsplat)) != 0 ? 1 : 0;
            }

            int stays = props.Count(static prop => prop.Refusal == ClientPropRefusal.None);
            sum.WithKept += stays > 0 ? 1 : 0;

            if (props.Length + zones > 0)
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"{name}: {stays} kept of {props.Length}, {zones} respawn zones"));
            }

            foreach (ClientPropSpawn prop in list ? props : [])
            {
                ClientPropModel? model = models[prop.Model];
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  {prop.Refusal,-16} {prop.Model} at {prop.Origin} angles {prop.Angles} mode {prop.Settings.PhysicsMode} health {prop.Settings.Health} flags 0x{prop.SpawnFlags:x} size {model?.Size} mass {model?.Mass} fade {prop.FadeMinDist}..{prop.FadeMaxDist} pieces {model?.Pieces.Count} / {prop.Settings.BreakableModel} {prop.Settings.BreakableCount}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{sum.Maps} maps, {sum.WithAny} with any, {sum.WithKept} with one kept, {sum.Zones} respawn zones"));
        output.WriteLine(string.Join(", ", total.OrderBy(static pair => pair.Key).Select(static pair => $"{pair.Key} {pair.Value}")));
        output.WriteLine($"of those kept: {sum.Breaks} can break, {sum.Asleep} start asleep, {sum.Still} never move, {sum.Bleeds} leave blood");
        foreach ((string model, int count) in kept.OrderByDescending(static pair => pair.Value).Take(25))
        {
            output.WriteLine($"  {count,5} {model}");
        }
    }
}
