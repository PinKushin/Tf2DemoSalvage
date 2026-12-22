using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The shells a demo's first-person guns throw, and where each comes to rest (B963).</summary>
public sealed class ShellProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "shells";

    /// <inheritdoc/>
    public string Summary => "the shells a demo's first-person guns throw, where each lands, and why any event threw none: shells <demo> [toTick]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path ||
            ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("usage: shells <demo> [toTick], with TF2 installed");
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
        ShellWorld world = new(
            MapLevel.Read(map, NullLogger.Instance), new HostBodies(assets.Geometry), game.Weapons, game.Brass, (90f, 54f));
        ClientShells shells = new(() => world);
        Dictionary<int, bool> seen = [];

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(
            file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp(), players: (game, appearance), thrown: shells))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            foreach (ThrownShell shell in shells.Shells)
            {
                if (!seen.TryGetValue(shell.Index, out bool lay) || (shell.Resting && !lay))
                {
                    seen[shell.Index] = shell.Resting;
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick} shell {shell.Index} of player {shell.Owner?.ToString(CultureInfo.InvariantCulture) ?? "anyone's eyes"}, " +
                        $"moving {(host.Entities?.Get(shell.Owner ?? ClientEntity.NoParent) is { } owner ? host.PlayerOf(owner)?.Speed : null):F0}, {(shell.Resting ? "lies" : "thrown")} " +
                        $"at {shell.Origin.X:F1} {shell.Origin.Y:F1} {shell.Origin.Z:F1} going {shell.Velocity.X:F0} {shell.Velocity.Y:F0} {shell.Velocity.Z:F0}: {shell.Model}"));
                }
            }
        }

        output.WriteLine($"{seen.Count.ToString(CultureInfo.InvariantCulture)} thrown");
        foreach ((string reason, int count) in shells.Refusals)
        {
            output.WriteLine($"{count.ToString(CultureInfo.InvariantCulture)} not: {reason}");
        }
    }
}
