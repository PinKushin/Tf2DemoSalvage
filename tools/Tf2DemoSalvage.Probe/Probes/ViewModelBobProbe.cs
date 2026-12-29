using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Each viewmodel's bob in the demo player's host, with whose weapon it holds (B1216).</summary>
/// <remarks>The control is the player: his speed and life are printed with it, and a bob that stands still beside a player who runs is a fault.</remarks>
public sealed class ViewModelBobProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "viewmodel-bob";

    /// <inheritdoc/>
    public string Summary => "each viewmodel's bob in the host, and whose weapon it holds: viewmodel-bob <demo> <from> <to> [every]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        int every = arguments.Count > 3 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : 1;

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(path, ProbeInstall.Game(output)))
        {
            int tick = host.PlaybackTick;

            if (tick > to)
            {
                break;
            }

            if (tick < from || (tick - from) % every != 0 || host.Entities is not { } list)
            {
                continue;
            }

            foreach (ClientEntity viewModel in list.All)
            {
                if (!viewModel.IsViewModel)
                {
                    continue;
                }

                ClientEntity? weapon = viewModel.ViewModelWeapon is { } held ? list.Get(held) : null;
                ClientEntity? player = list.Get(weapon?.WeaponOwner ?? viewModel.ViewModelOwner ?? list.LocalPlayer);

                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{tick} viewmodel {viewModel.Index} slot {viewModel.ViewModelSlot} dormant {viewModel.IsDormant} {viewModel.Bob} weapon {weapon?.ClassName ?? "none"} of {weapon?.WeaponOwner} owner {viewModel.ViewModelOwner} player {player?.Index} life {player?.LifeState} local {list.LocalPlayer} moving {player?.AbsVelocity.Length():0.0}"));
            }
        }
    }
}
