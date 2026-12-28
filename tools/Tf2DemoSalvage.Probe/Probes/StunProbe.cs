using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The stun animation's state machine of every player, a line at each change of what it reads and writes (B961).</summary>
/// <remarks>
/// The client and the server run one machine and the server's re-stamps the client's, so which of the two ends a stun is decided by a tick.
/// **The control** is `b899spec`, recorded with a stun of the bot at tick 182 and one of the recorder at 516.
/// </remarks>
public sealed class StunProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "stun";

    /// <inheritdoc/>
    public string Summary => "each change of a player's stun and of its animation: stun <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } demo || OwnShotsRig.Open(File.ReadAllBytes(demo), output) is not { } rig)
        {
            output.WriteLine(Summary);
            return;
        }

        Dictionary<int, (StunAnimState, int?, bool, float)> last = [];

        Dictionary<int, string> held = [];
        (int Client, int Server) clock = default;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            // Both machines run on these clocks, and the client's moves only past the drift limit (`CClockDriftMgr::SetServerTick`).
            (int Client, int Server) read = (host.ClientTick - host.PlaybackTick, host.ServerTick - host.PlaybackTick);

            if (read != clock)
            {
                clock = read;
                output.WriteLine($"{host.PlaybackTick,6} the client's tick is the demo's and {clock.Client}, the server's and {clock.Server}");
            }

            // What each player holds as a world view draws it: a taunt's prop takes the weapon's place (`tf_weaponbase.cpp:3559-3594`).
            foreach (ClientEntity player in host.Entities?.All.Where(static one => one.IsPlayer) ?? [])
            {
                string holds = host.Entities?.ActiveWeaponOf(player) is { } weapon ? $"{weapon.Index} {weapon.WorldViewModelPath}, effects {weapon.Effects}" : "nothing";
                holds = $"taunting {player.Conditions.Has(PlayerConditions.Taunting)}, {player.TauntIndex}, holds {holds}";

                if (!string.Equals(held.GetValueOrDefault(player.Index), holds, StringComparison.Ordinal))
                {
                    held[player.Index] = holds;
                    output.WriteLine($"{host.PlaybackTick,6} player {player.Index}: {holds}");
                }

                (StunAnimState, int?, bool, float) now = (
                    player.StunAnim, player.MovementStunParity, player.Conditions.Has(PlayerConditions.Stunned), player.StunMid);

                if (last.GetValueOrDefault(player.Index) == now)
                {
                    continue;
                }

                last[player.Index] = now;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{host.PlaybackTick,6} drawn {host.DrawnTick,6} player {player.Index}{(player.Index == host.LocalPlayer ? " (recorder)" : string.Empty)}: {player.StunAnim}, parity {player.MovementStunParity}, " +
                    $"stunned {player.Conditions.Has(PlayerConditions.Stunned)}, for {player.MovementStunTime}, middle to {player.StunMid:F3}, fades {player.StunFade:F4}, ends {player.ActiveStun.ExpireTime:F4}"));
            }
        }
    }
}
