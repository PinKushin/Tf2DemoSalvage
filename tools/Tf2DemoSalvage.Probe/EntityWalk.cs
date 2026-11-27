using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Probe;

/// <summary>
/// Applies a recording's snapshots to an <see cref="EntityStateTable"/> by the timeline's own route, for a harness that
/// wants the entity state and not a timeline (B880 review 9).
/// </summary>
/// <remarks>
/// **The production route, every step of it** (CLAUDE.md, "probes run the production path"): the messages
/// `DemoStringTables.MessagesOf` hands the timeline for each command — the `dem_stringtables` block included (B452) — the
/// `instancebaseline` create/update through `BaselineBuilder.Route`, the server tick through `net_Tick`, the demo tick
/// beside it, and a full packet's releases (<see cref="EntityStateTable.WithFullPacketReleases"/>). Three corpus harnesses
/// had their own copies, none of which loaded a baseline at all.
/// </remarks>
public static class EntityWalk
{
    /// <summary>Walks <paramref name="commands"/> into <paramref name="table"/>.</summary>
    /// <param name="commands">The recording's commands, in order.</param>
    /// <param name="state">The decode state, carrying the protocol.</param>
    /// <param name="decoder">The decoder built from the recording's schema; its class baselines are fed here.</param>
    /// <param name="table">The table to apply to, built over <paramref name="decoder"/>.</param>
    /// <param name="packetLimit">Snapshots to apply before stopping.</param>
    /// <returns>Snapshots applied.</returns>
    public static int Apply(
        IEnumerable<DemoCommand> commands,
        NetDecodeState state,
        EntityDecoder decoder,
        EntityStateTable table,
        int packetLimit = int.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(table);

        int snapshots = 0;

        foreach (DemoCommand command in commands)
        {
            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (BaselineBuilder.Route(message, state, decoder))
                {
                    continue;
                }

                if (message is NetTickMessage netTick)
                {
                    table.PacketTick = netTick.Tick;
                    continue;
                }

                if (message is not PacketEntitiesMessage snapshot || snapshot.LengthBits <= 0)
                {
                    continue;
                }

                table.DemoTick = command.Tick;

                foreach (DecodedEntity entity in table.WithFullPacketReleases(
                    decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits), snapshot.IsDelta))
                {
                    table.Apply(entity, inFullPacket: !snapshot.IsDelta);
                }

                if (++snapshots >= packetLimit)
                {
                    return snapshots;
                }
            }
        }

        return snapshots;
    }
}
