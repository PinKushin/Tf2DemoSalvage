using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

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
    public string Summary => "the shots a demo tells the client to make itself (syringes, fireballs, rings): clientprojectiles <demo> [how many of each to print]";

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
}
