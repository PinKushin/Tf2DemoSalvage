using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What stops a demo's client bullets: the world, a player, or a solid entity and which (B964).</summary>
/// <remarks>Its control is the census beside it: which classes were ever solid with a studio model, hit or not.</remarks>
public sealed class SolidHitProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "solidhits";

    /// <inheritdoc/>
    public string Summary => "what stops a demo's bullets, the solid entities struck with their surfaces, and every class that was solid: solidhits <demo> [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path ||
            ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: solidhits <demo> [toTick], with TF2 installed");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        int to = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;

        if (ProbeInstall.Map(DemoHeader.Parse(file).MapName) is not { } mapPath)
        {
            output.WriteLine("The demo's map is not installed.");
            return;
        }

        byte[] map = File.ReadAllBytes(mapPath);
        CarriedItems items = ItemLookAhead.Collect(file);
        MapAssets assets = MapAssets.Load(
            map, archives, 16, DemoModels.Needed(DemoPreRead.Read(file).Precached, items, game), DemoModels.Worn(items, game));
        IPlayerAppearance appearance = DemoAppearance.Ensure(DemoAppearance.None, demo: null, game, NullLogger.Instance);
        Dictionary<int, string> surfaces = [];
        ShotWorld world = new(MapLevel.Read(map, NullLogger.Instance), new HitscanTracers(archives.Read), BspMaterials.ReadTexinfo(map))
        {
            Bodies = new HostBodies(assets.Geometry),
            SurfaceIndex = name =>
            {
                int index = game.Surfaces?.GetSurfaceIndex(name) ?? -1;
                surfaces[index] = name;
                return index;
            },
            Collide = model => IvpMapWorld.ModelCollide(model, game, NullLogger.Instance),
        };
        ClientShots shots = new(() => world, () => appearance);
        SortedDictionary<string, int> solid = new(StringComparer.Ordinal);
        SortedDictionary<string, int> struck = new(StringComparer.Ordinal);
        SortedDictionary<string, int> within = new(StringComparer.Ordinal);
        (int read, int players, int onWorld) = (0, 0, 0);

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(
            file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp(), effects: shots, players: (game, appearance)))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            if (host.PlaybackTick % 66 == 0)
            {
                List<SceneProp> props = [];
                host.PropsInto(props);
                ShotPoses poses = ShotPoses.Of(host, appearance);
                foreach ((SceneProp prop, System.Numerics.Vector3 min, System.Numerics.Vector3 max) in BulletSolids.Of(props, shooter: -1, spared: null))
                {
                    string key = $"{prop.ClassName} type {prop.Collision?.SolidType} flags {prop.Collision?.SolidFlags} group {prop.Collision?.CollisionGroup} {Path.GetFileName(prop.ModelPath)}";
                    if (!solid.ContainsKey(key))
                    {
                        PropModels.ModelFrames? model = assets.Geometry(prop.ModelPath);
                        output.WriteLine(
                            $"solid {key} at {prop.Pose.X:F0} {prop.Pose.Y:F0} {prop.Pose.Z:F0}: " +
                            $"{(model is null ? "not loaded" : "loaded")}, hitboxes {string.Join(" ", model?.Hitboxes is { Count: > 0 } sets ? sets[0].Select(static box => $"[{box.Min} {box.Max} contents {box.Contents:x} {box.SurfaceProp}]") : ["none"])}, " +
                            $"collide {(world.Collide(prop.ModelPath) is null ? "none" : "read")}, box {prop.Collision?.Mins} {prop.Collision?.Maxs}, bones {model?.Skinned is not null}");

                        // The control for "never struck": a line down through its middle, which its own hull must stop.
                        System.Numerics.Vector3 middle = (min + max) * 0.5f;
                        System.Numerics.Vector3 over = middle with { Z = max.Z + 50f };
                        System.Numerics.Vector3 down = middle with { Z = min.Z - 50f };
                        (float Fraction, System.Numerics.Vector3 Normal, string? SurfaceProp)? boxes =
                            world.Bodies.Strike(poses, prop.EntityIndex, over, down - over);
                        output.WriteLine($"  down through it: hitboxes {boxes}, struck {BulletSolids.First(
                            [(prop, min, max)], over, down, 1f, (_, _, _) => boxes, (solidProp, from, to) => ClientShots.Against(world, solidProp, from, to))}".Split("Prop =")[0] +
                            $"{BulletSolids.First([(prop, min, max)], over, down, 1f, (_, _, _) => boxes, (solidProp, from, to) => ClientShots.Against(world, solidProp, from, to))?.Fraction}");
                    }

                    solid[key] = solid.GetValueOrDefault(key) + 1;
                }
            }

            for (; read < shots.Impacts.Count; read++)
            {
                ShotImpact impact = shots.Impacts[read];
                players += impact.Struck is null ? 0 : 1;
                if (impact.Solid is not { } met)
                {
                    onWorld += impact.Struck is null ? 1 : 0;
                    if (impact.Struck is null)
                    {
                        Inside(host, impact, within, output);
                    }

                    continue;
                }

                string of = host.Entities?.Get(met.Entity)?.ClassName ?? "gone";
                string key = $"{of} by {surfaces.GetValueOrDefault(met.SurfaceProp, "no surface")}, {(met.Takes(impact) ? "enemy" : "own team")}";
                struck[key] = struck.GetValueOrDefault(key) + 1;
                if (struck[key] <= 3)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick} player {impact.Shooter} hit {met.Entity} {key} at {impact.End.X:F1} {impact.End.Y:F1} {impact.End.Z:F1} from {impact.Start.X:F0} {impact.Start.Y:F0} {impact.Start.Z:F0}"));
                }
            }
        }

        output.WriteLine($"{onWorld} on the world, {players} on players, {struck.Values.Sum()} on solid entities:");
        foreach ((string key, int count) in struck)
        {
            output.WriteLine($"  {count} {key}");
        }

        output.WriteLine("stopped by the world inside a solid entity's box, which should have been met first or not at all:");
        foreach ((string key, int count) in within)
        {
            output.WriteLine($"  {count} {key}");
        }

        output.WriteLine("solid, in snapshots a second apart:");
        foreach ((string key, int count) in solid)
        {
            output.WriteLine($"  {count} {key}");
        }
    }

    private static void Inside(DemoHost host, ShotImpact impact, SortedDictionary<string, int> within, TextWriter output)
    {
        List<SceneProp> props = [];
        host.PropsInto(props);
        foreach ((SceneProp prop, System.Numerics.Vector3 min, System.Numerics.Vector3 max) in BulletSolids.Of(props, impact.Shooter, spared: null))
        {

            if (impact.End.X >= min.X && impact.End.X <= max.X && impact.End.Y >= min.Y && impact.End.Y <= max.Y &&
                impact.End.Z >= min.Z - 60f && impact.End.Z <= max.Z + 60f)
            {
                // Above or below it is the control: the world met near the entity, so its box was looked for in the right place.
                string side = impact.End.Z > max.Z ? "above " : string.Empty;
                side = impact.End.Z < min.Z - 1f ? "below " : side;
                string key = side + Path.GetFileName(prop.ModelPath);
                within[key] = within.GetValueOrDefault(key) + 1;
                if (within[key] <= 4)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"within {key} at {prop.Pose.X:F0} {prop.Pose.Y:F0} {prop.Pose.Z:F1}: {impact.Start.X:F0} {impact.Start.Y:F0} {impact.Start.Z:F0} to {impact.End.X:F1} {impact.End.Y:F1} {impact.End.Z:F1}, prop {impact.StaticProp} brush {impact.BrushEntity}"));
                }
            }
        }
    }
}
