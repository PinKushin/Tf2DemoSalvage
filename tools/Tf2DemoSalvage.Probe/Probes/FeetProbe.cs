using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Where each player's feet and eyes point, frame by frame, at a chosen frame length. TF2 turns the feet of one who stands still in steps of 45
/// degrees from wherever they were as he last moved (`multiplayer_animstate.cpp:1702-1762`), so where they end can hang on where its frames fell:
/// a difference from a film of TF2 is a fault only when no frame length gives TF2's.
/// </summary>
public sealed class FeetProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "feet";

    /// <inheritdoc/>
    public string Summary => "each player's feet, goal, eyes and speed over some ticks: feet <demo> <from> <to> [ticks a frame]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine(Summary);
            return;
        }

        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture), to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        float length = arguments.Count > 3 ? float.Parse(arguments[3], CultureInfo.InvariantCulture) : 1f;

        foreach ((DemoHost host, HostFrame _) in rig.Frames(_ => length))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            if (host.PlaybackTick < from)
            {
                continue;
            }

            foreach (ClientEntity player in host.Entities?.All ?? new Dictionary<int, ClientEntity>().Values)
            {
                if (player.AnimState is { } state && !player.IsDormant)
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick} player {player.Index}: feet {state.Feet.Current:0.0} goal {state.Feet.Goal:0.0} eyes {player.EyeAngles[1]:0.0} velocity {player.Velocity[0]:0.0} {player.Velocity[1]:0.0} {player.Velocity[2]:0.0} at {player.Origin[0]:0.0} {player.Origin[1]:0.0} {player.Origin[2]:0.0}"));
                }
            }
        }
    }
}
