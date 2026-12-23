using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every spray a demo's players put up, and whether this machine has its picture (B964).</summary>
/// <remarks>Its control is the count of players who named one: a demo with those and no spray had nobody spray.</remarks>
public sealed class SprayProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "sprays";

    /// <inheritdoc/>
    public string Summary => "every spray a demo's players put up, where, and whether this machine has its picture: sprays <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path ||
            ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: sprays <demo>, with TF2 installed");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        IReadOnlyList<PrecacheArrival> precached = DemoPreRead.Read(file).Precached;
        List<string> held = [];
        _ = PlayerSprays.Files(precached, archives.Read, held);
        int read = 0;
        DemoHost? last = null;

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp()))
        {
            last = host;

            for (; read < host.Effects.Decals.All.Count; read++)
            {
                SceneDecal decal = host.Effects.Decals.All[read];

                if (decal.Kind != SceneDecalKind.Player)
                {
                    continue;
                }

                string logo = host.Roster.TryGetValue(decal.Player, out PlayerInfo owner) ? owner.Logo ?? "none" : "no player";
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {decal.Tick} player {decal.Player} spray {logo} on entity {decal.Entity} at {decal.Origin.X:F0} {decal.Origin.Y:F0} {decal.Origin.Z:F0}, {(held.Contains(PlayerSprays.Material(decal.Player, logo)) ? "held" : "not on this machine")}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{precached.Count(static arrival => arrival.Table == RosterBuilder.TableName)} players' sprays named, {held.Count} held; {last?.Effects.Decals.All.Count ?? 0} decal events in all"));
    }
}
