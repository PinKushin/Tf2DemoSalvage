using System;
using System.Collections.Generic;
using System.Linq;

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
                    table.NoteNetTick(netTick.Tick, command.Type, command.Tick);
                    continue;
                }

                if (message is SetPauseMessage pause)
                {
                    table.NotePause(pause.Paused, command.Type, command.Tick);
                    continue;
                }

                if (message is not PacketEntitiesMessage snapshot || snapshot.LengthBits <= 0)
                {
                    continue;
                }

                ApplySnapshot(snapshot, decoder, table);

                if (++snapshots >= packetLimit)
                {
                    return snapshots;
                }
            }
        }

        return snapshots;
    }

    /// <summary>
    /// One snapshot as the timeline applies it — a full packet's releases, a refused <c>Enter</c>'s release (B880 review
    /// 10) — for a harness that reads the other messages itself.
    /// </summary>
    /// <param name="snapshot">The snapshot, its <c>net_Tick</c> already noted on <paramref name="table"/>
    /// (<see cref="EntityStateTable.NoteNetTick"/>).</param>
    /// <param name="decoder">The decoder.</param>
    /// <param name="table">The table.</param>
    /// <returns>The entities applied, refused ones left out, with any releases.</returns>
    public static IReadOnlyList<DecodedEntity> ApplySnapshot(
        PacketEntitiesMessage snapshot, EntityDecoder decoder, EntityStateTable table)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentNullException.ThrowIfNull(decoder);
        ArgumentNullException.ThrowIfNull(table);

        // Applied in order as the list is built: `Apply` is the filter, true for what it applied.
        return [.. table.WithFullPacketReleases(decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits), snapshot.IsDelta)
            .Where(entity => table.Apply(entity, inFullPacket: !snapshot.IsDelta))];
    }
}
