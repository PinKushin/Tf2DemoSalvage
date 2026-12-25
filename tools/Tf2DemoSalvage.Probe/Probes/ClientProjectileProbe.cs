using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a demo carries for the projectiles the client makes itself, by effect and by who fired (B1032).</summary>
/// <remarks>
/// **The control is every dispatch's count by name**: a demo whose list has `Impact` and no `ClientProjectile_*` was read, and has none.
/// </remarks>
public sealed class ClientProjectileProbe : IProbe
{
    private const string Prefix = "ClientProjectile_";

    private const string FireballTable = "DT_TFProjectile_BallOfFire";

    /// <inheritdoc/>
    public string Name => "clientprojectiles";

    /// <inheritdoc/>
    public string Summary => "the shots a demo tells the client to make itself (syringes, fireballs, rings), or with fly what it makes of them: clientprojectiles <demo> [how many of each to print] [fly] [toTick]";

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

        int show = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 5;
        if (arguments.Count > 2)
        {
            Fly(output, path, show, arguments.Count > 3 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : int.MaxValue);
            return;
        }

        SortedDictionary<string, int> names = new(StringComparer.Ordinal);
        Dictionary<string, (int Count, int First, int Last)> shots = [];
        HashSet<(int, float)> seen = [];
        int at = 0;

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(File.ReadAllBytes(path), null, new ClientInterp()))
        {
            for (IReadOnlyList<SceneEffectDispatch> all = host.Effects.Dispatches.All; at < all.Count; at++)
            {
                SceneEffectDispatch one = all[at];
                string name = host.EffectName(one.Name) ?? "?";
                names[name] = names.GetValueOrDefault(name) + 1;

                if (name.StartsWith(Prefix, StringComparison.Ordinal))
                {
                    ClientEntity? from = host.Entities?.Get(one.Entity);
                    string who = one.Entity == host.LocalPlayer ? "the recorder" : from?.ClassName ?? "nobody";
                    Count(host.PlaybackTick, $"{name} from {who}", string.Create(
                        CultureInfo.InvariantCulture,
                        $"entity {one.Entity} dormant {from?.IsDormant} team {from?.Team} at {one.Origin} going {one.Start} for {one.Flags} s, ") + string.Create(
                        CultureInfo.InvariantCulture,
                        $"model {one.Material} {host.ModelName(one.Material)}, damage 0x{one.DamageType:x}, colors {one.CustomColours} {one.ColourOne} {one.ColourTwo}"));
                }
            }

            if (host.Entities is not { } list)
            {
                continue;
            }

            foreach (ClientEntity entity in list.All)
            {
                if (entity is { ClassName: "CTFProjectile_BallOfFire", Created: { } made } && seen.Add((entity.Index, made.CurTime)))
                {
                    EntityState? state = null;
                    host.Table?.TryGet(entity.Index, out state);
                    Count(
                        host.PlaybackTick,
                        entity.Shot.Owner == host.LocalPlayer ? "fireball of the recorder" : "fireball of another",
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"entity {entity.Index} owner {entity.Shot.Owner} team {entity.Team} crit {entity.Shot.Critical} model {entity.ModelPath} at {entity.AbsOrigin}, ") +
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"spawned {state?.Vector(FireballTable + ".m_vecSpawnOrigin")} going {state?.Vector(FireballTable + ".m_vecInitialVelocity")}"));
                }
            }
        }

        foreach ((string what, (int count, int first, int last)) in shots)
        {
            output.WriteLine($"{count} {what}, ticks {first} to {last}");
        }

        output.WriteLine("every dispatch: " + string.Join(", ", names.Select(static one => $"{one.Key} {one.Value}")));

        void Count(int tick, string what, string detail)
        {
            (int count, int first, int _) = shots.GetValueOrDefault(what, (0, tick, tick));
            shots[what] = (count + 1, first, tick);

            if (count < show)
            {
                output.WriteLine($"tick {tick}: {what}: {detail}");
            }
        }
    }

    /// <summary>Plays the demo as the viewer does and says how each one it flew started and ended, by its trail.</summary>
    /// <remarks>The control is the demo's own count of the effects sent, beside what was made of them.</remarks>
    private static void Fly(TextWriter output, string path, int show, int to)
    {
        if (OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            return;
        }

        SortedDictionary<string, int> ends = new(StringComparer.Ordinal);
        Dictionary<int, (ThrownShell Shell, string System)> flying = [];
        List<float> fromHand = [];
        int sent = 0, own = 0, dispatched = 0, created = 0, struck = 0, strays = 0;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            if (host.PlaybackTick > to || host.Entities is not { } list)
            {
                break;
            }

            own += list.OwnSyringes.Count;
            for (IReadOnlyList<SceneEffectDispatch> all = host.Effects.Dispatches.All; dispatched < all.Count; dispatched++)
            {
                sent += host.EffectName(all[dispatched].Name)?.StartsWith(Prefix, StringComparison.Ordinal) is true ? 1 : 0;
            }

            for (IReadOnlyList<SceneEffectDispatch> all = host.Effects.Dispatches.Created; created < all.Count; created++)
            {
                SceneEffectDispatch made = all[created];
                if (made.Projectile is { } born && rig.Shells.Flying(made.Entity, born) is { } shell)
                {
                    flying[shell.Index] = (shell, made.System ?? "?");
                    int shooter = shell.Flight!.Shooter;
                    (float X, float Y, float Z) eye = list.Get(shooter)?.AbsOrigin ?? default;
                    float away = MathF.Sqrt(MathF.Pow(born.X - eye.X, 2) + MathF.Pow(born.Y - eye.Y, 2) + MathF.Pow(born.Z - eye.Z - 68f, 2));
                    fromHand.Add(away);

                    // Syringes start at a hand, whatever the pose: one far from it is a gun posed without its holder.
                    if (away > 200f && ++strays <= show)
                    {
                        ScenePlayer? holder = list.Get(shooter) is { } one ? host.PlayerOf(one) : null;
                        SceneProp? gun = holder is null ? null : host.PropAt(list.Get(shooter)!.ActiveWeapon ?? -1);
                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"FAR, tick {host.PlaybackTick}: {born} of {shooter} at {eye}, drawn {holder?.Drawn}, class {holder?.PlayerClass}, team {holder?.Team}, life {holder?.LifeState}; ") +
                            $"gun {gun?.EntityIndex} {gun?.ModelPath} on {gun?.AttachedTo} merged {gun?.BoneMerged}");
                        ShotPoses poses = ShotPoses.Of(host, rig.Appearance);
                        output.WriteLine(
                            $"  in the frame {string.Join(' ', poses.Players.Where(who => who.EntityIndex == shooter).Select(who => $"'{PlayerProps.ModelFor(who, rig.Appearance)}' drawn {who.Drawn} team {who.Team} class {who.PlayerClass} pose {who.HostPose is not null} at {who.X} {who.Y} {who.Z}"))}; " +
                            $"head {rig.Bodies?.PlayerPoint(poses, shooter, "head")?.At}, muzzle {rig.Bodies?.WeaponPoint(poses, shooter, gun?.EntityIndex ?? -1, "muzzle")?.At}, " +
                            $"alone {rig.Bodies?.WeaponPoint(ShotPoses.Of(host, rig.Appearance), shooter, gun?.EntityIndex ?? -1, "muzzle")?.At}");
                    }

                    if (flying.Count + ends.Values.Sum() <= show)
                    {
                        output.WriteLine(string.Create(
                            CultureInfo.InvariantCulture,
                            $"tick {host.PlaybackTick}: {made.System} of {shooter}, {away:F1} from 68 over his feet, going {shell.Velocity}, skin {shell.Skin}, {shell.Model}") +
                            $", weapon {list.Get(shooter)?.ActiveWeapon} {(list.Get(list.Get(shooter)?.ActiveWeapon ?? -1) is { } active ? $"{active.ClassName} '{active.ModelPath}' effects {active.Effects:x} dormant {active.IsDormant} item {active.Item?.DefinitionIndex}" : "not here")}" +
                            $", drawn {ShotPoses.Of(host, rig.Appearance).Equipment.Any(one => one.EntityIndex == list.Get(shooter)?.ActiveWeapon)}, from {host.PropAt(list.Get(shooter)?.ActiveWeapon ?? -1)?.ModelPath}, whose muzzle is {(list.Get(shooter)?.ActiveWeapon is { } held ? rig.Bodies?.WeaponPoint(ShotPoses.Of(host, rig.Appearance), shooter, held, "muzzle")?.At : null)}");
                    }
                }
            }

            HashSet<int> still = [.. rig.Shells.Shells.Select(static shell => shell.Index)];
            foreach ((int index, (ThrownShell shell, string system)) in flying.Where(one => !still.Contains(one.Key)).ToList())
            {
                flying.Remove(index);
                string key = $"{system}: {(shell.Flight!.Collides ? "ended in the air or on something it does not stick in" : "stuck")}";
                ends[key] = ends.GetValueOrDefault(key) + 1;
            }

            for (; struck < rig.Shots.Impacts.Count; struck++)
            {
                ShotImpact impact = rig.Shots.Impacts[struck];
                if (impact.Shot >= 1 << 23)
                {
                    string what = impact switch
                    {
                        { Struck: not null } => "a player",
                        { Solid: not null } => "an entity",
                        { StaticProp: >= 0 } => "a static prop",
                        { BrushEntity: >= 0 } => "a brush entity",
                        _ => "the world",
                    };
                    ends["impact on " + what] = ends.GetValueOrDefault("impact on " + what) + 1;
                }
            }
        }

        fromHand.Sort();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{sent} sent and {own} his own; {fromHand.Count} made, {(fromHand.Count > 0 ? fromHand[fromHand.Count / 2] : 0f):F1} from the shooter's eyes in the middle, {(fromHand.Count > 0 ? fromHand[^1] : 0f):F1} at most"));
        output.WriteLine($"{flying.Values.Count(static one => !one.Shell.Flight!.Collides)} stuck and {flying.Values.Count(static one => one.Shell.Flight!.Collides)} in the air at the end");
        foreach ((string end, int count) in ends)
        {
            output.WriteLine($"{count} {end}");
        }

        foreach ((string reason, int count) in rig.Shells.Refusals)
        {
            output.WriteLine($"{count} not: {reason}");
        }
    }
}
