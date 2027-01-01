using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A SourceTV recording in which a packet ran full, and the same with what was lost behind it put back as far as it is known (B1404, D309).</summary>
/// <remarks>
/// Nothing is written while the game is paused, so everything said meanwhile is in the first packet after it. A packet has room for
/// <see cref="Room"/> bytes, and everybody typing at once fills that: the last message breaks off, and with it go the end of the pause, that
/// tick's <c>net_Tick</c> and its snapshot. *Measured* on a match of ozfortress season 34, whose full packet is of exactly that size.
///
/// **Put back**: the end of the pause, if there was one; the tick, which the next snapshot names as the one it goes by; and a snapshot of no change.
/// What came into being in the lost one is not known, and behind it stands a block of no string tables, as at a join of two recordings, so
/// <see cref="Schema.EntityDecoder.TablesReplaced"/> finds out what each is by which class lets the later snapshots read. The message that broke off is left out.
/// </remarks>
internal static class DemoFullPackets
{
    /// <summary>The most a packet holds, in bytes: *measured*, the size of the full one; the SDK does not state it.</summary>
    internal const int Room = 288_000;

    /// <summary>The demo with its full packets ended as they should be.</summary>
    /// <param name="file">The demo, its load data whole.</param>
    /// <returns>It, and how many there are; null for a file with none.</returns>
    public static (DemoPieces Pieces, int Count)? Of(Stream file)
    {
        List<DemoPiece> pieces = [];
        (long PayloadAt, long Next) before = default;
        NetDecodeState? state = null;
        long from = 0, at = DemoHeader.SizeBytes;

        while (DemoMend.Command(file, at) is { } command && command.Type != DemoCommandType.Stop)
        {
            at = command.Next;

            if (command.Type != DemoCommandType.Packet)
            {
                continue;
            }

            if (command.Next - command.PayloadAt == Room && Ended(file, before, command.PayloadAt, state ??= LoadedOf(file)) is { } payload)
            {
                byte[] length = new byte[DemoMend.LengthBytes];
                BinaryPrimitives.WriteInt32LittleEndian(length, payload.Length);
                pieces.Add(new DemoPiece(from, command.PayloadAt - DemoMend.LengthBytes));
                pieces.Add(new DemoPiece([.. length, .. payload, .. DemoJoins.Tables([0], command.Tick)]));
                from = command.Next;
            }

            before = (command.PayloadAt, command.Next);
        }

        int count = pieces.Count / 2;
        pieces.Add(new DemoPiece(from, file.Length));
        return count == 0 ? null : (new DemoPieces([.. pieces], [], []), count);
    }

    /// <summary>A full packet's messages up to the one that breaks off, and what stands for those behind; null for one that reads whole.</summary>
    private static byte[]? Ended(Stream file, (long PayloadAt, long Next) before, long payloadAt, NetDecodeState state)
    {
        IReadOnlyList<INetMessage> earlier = MessagesAt(file, before.PayloadAt, before.Next, state).Messages;
        byte[] payload = DemoMend.BytesAt(file, payloadAt, Room);
        NetMessageReadResult read = NetMessageReader.Read(payload, state);

        if (read.IsComplete || state.ServerInfo is not { IsSourceTv: true })
        {
            return null;
        }

        INetMessage[] known = [.. earlier, .. read.Messages];
        List<INetMessage> lost = [];

        if (known.OfType<SetPauseMessage>().LastOrDefault() is { Paused: true })
        {
            lost.Add(new SetPauseMessage(false));
        }

        IReadOnlyList<INetMessage> later = Behind(file, payloadAt + Room, state);

        if (later.OfType<PacketEntitiesMessage>().FirstOrDefault() is { DeltaFromTick: { } tick } snapshot &&
            later.OfType<NetTickMessage>().FirstOrDefault() is { } clock &&
            known.OfType<NetTickMessage>().LastOrDefault(one => one.Tick < tick) is { } last)
        {
            // The tick can have been the last thing there was room for.
            int told = Array.FindLastIndex(known, one => one is NetTickMessage there && there.Tick == tick);

            if (told < 0)
            {
                lost.Add(clock with { Tick = tick });
            }

            if (told < 0 || !known.Skip(told).OfType<PacketEntitiesMessage>().Any())
            {
                lost.Add(snapshot with { DeltaFromTick = last.Tick, UpdatedEntries = 0, UpdateBaseline = false, LengthBits = 1, Body = new byte[1] });
            }
        }

        BitWriter writer = new();
        writer.AppendBits(payload, read.BitsConsumed);
        return lost.TrueForAll(message => NetMessageWriter.TryWrite(writer, message, state)) ? writer.Build() : null;
    }

    private static NetMessageReadResult MessagesAt(Stream file, long payloadAt, long next, NetDecodeState state) =>
        NetMessageReader.Read(DemoMend.BytesAt(file, payloadAt, (int)(next - payloadAt)), state);

    /// <summary>The messages of the next packet; none where there is none.</summary>
    private static IReadOnlyList<INetMessage> Behind(Stream file, long at, NetDecodeState state)
    {
        while (DemoMend.Command(file, at) is { } command && command.Type != DemoCommandType.Stop)
        {
            if (command.Type == DemoCommandType.Packet)
            {
                return MessagesAt(file, command.PayloadAt, command.Next, state).Messages;
            }

            at = command.Next;
        }

        return [];
    }

    /// <summary>What the messages of the load data say of how the later ones are laid out.</summary>
    /// <param name="file">The demo.</param>
    /// <returns>The state they leave.</returns>
    internal static NetDecodeState LoadedOf(Stream file)
    {
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(DemoMend.BytesAt(file, 0, DemoHeader.SizeBytes)).NetworkProtocol };
        long at = DemoHeader.SizeBytes;

        while (DemoMend.Command(file, at) is { } command && DemoMend.IsLoadData(command.Type))
        {
            if (command.Type == DemoCommandType.Signon)
            {
                _ = MessagesAt(file, command.PayloadAt, command.Next, state);
            }

            at = command.Next;
        }

        return state;
    }
}
