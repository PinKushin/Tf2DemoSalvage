using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Net;

/// <summary>One table out of a <c>dem_stringtables</c> block: its name and every entry it held.</summary>
/// <param name="Name">The table's name, e.g. <c>instancebaseline</c>.</param>
/// <param name="Entries">Its server-side entries, indexed by position.</param>
public sealed record DemoStringTable(string Name, IReadOnlyList<StringTableEntry> Entries);

/// <summary>
/// Reads a <c>dem_stringtables</c> block: every string table as it stood when recording began (B452).
/// </summary>
/// <remarks>
/// **A recording that starts mid-match has missed every table update before it**, and this block is
/// how the demo carries them: the demo player hands it to the client's string table container on
/// playback, which rebuilds each table from it. A point-of-view demo's <c>instancebaseline</c> for
/// <c>CTFPlayer</c> lives ONLY here — the signon's create predates the class's first baseline — and
/// without it the player's first full update deltas against nothing and drops every field equal to
/// the baseline: <c>m_PlayerFog.m_hCtrl</c>, <c>m_skybox3d</c>, <c>m_flStepSize</c>.
///
/// Layout (cross-checked with demostf/parser's <c>StringTablePacket</c>; measured on the corpus):
/// a byte of table count; per table its name, a 16-bit entry count, and per entry its string and a
/// bit announcing a 16-bit byte length plus that many bytes of user data; then a bit announcing the
/// client-side entries, in the same entry form behind their own 16-bit count. Client-side entries
/// are the client's own and are read past, not returned.
/// </remarks>
public static class DemoStringTables
{
    /// <summary>Reads every table in the block.</summary>
    /// <param name="payload">The command's payload.</param>
    /// <returns>The tables, in the order the block lists them.</returns>
    /// <exception cref="System.IO.EndOfStreamException">The block ends inside a table.</exception>
    public static IReadOnlyList<DemoStringTable> Read(ReadOnlySpan<byte> payload)
    {
        BitReader reader = new(payload);
        int tableCount = reader.ReadByte();
        List<DemoStringTable> tables = new(tableCount);

        for (int table = 0; table < tableCount; table++)
        {
            string name = NetBitReading.ReadString(ref reader);
            List<StringTableEntry> entries = ReadEntries(ref reader);

            if (reader.ReadBit())
            {
                ReadEntries(ref reader);
            }

            tables.Add(new DemoStringTable(name, entries));
        }

        return tables;
    }

    /// <summary>A block without the user data of some of its entries, every other bit as it was (B1294).</summary>
    /// <param name="payload">The command's payload.</param>
    /// <param name="drop">Whether an entry's data goes: its table, its place in it and its data.</param>
    /// <returns>The new payload; null where the tables do not end where the payload does.</returns>
    /// <exception cref="System.IO.EndOfStreamException">The block ends inside a table.</exception>
    /// <exception cref="System.IO.InvalidDataException">A length in it is longer than the block.</exception>
    /// <remarks>Copied and not written from what was read, since a name's bytes need be no text at all.</remarks>
    internal static byte[]? WithoutData(ReadOnlySpan<byte> payload, Func<string, int, byte[], bool> drop)
    {
        ArgumentNullException.ThrowIfNull(drop);

        BitReader reader = new(payload);
        BitWriter writer = new();
        int copied = 0;
        int tableCount = reader.ReadByte();

        for (int table = 0; table < tableCount; table++)
        {
            string name = NetBitReading.ReadString(ref reader);
            Entries(ref reader, writer, payload, ref copied, (index, data) => drop(name, index, data));

            if (reader.ReadBit())
            {
                // The client's own.
                Entries(ref reader, writer, payload, ref copied, static (_, _) => false);
            }
        }

        if ((reader.BitsRead + 7) / 8 != payload.Length)
        {
            return null;
        }

        Append(writer, payload, copied, reader.BitsRead);
        return writer.Build();
    }

    /// <summary>A block with more entries behind one table's own, every other bit as it was (B1320).</summary>
    /// <param name="payload">The command's payload.</param>
    /// <param name="into">The table.</param>
    /// <param name="entries">Each entry's name and its data.</param>
    /// <returns>The new payload; null where the block has no such table, a count or a length no room, or the tables do not end where the payload does.</returns>
    /// <exception cref="System.IO.EndOfStreamException">The block ends inside a table.</exception>
    internal static byte[]? WithEntries(ReadOnlySpan<byte> payload, string into, IReadOnlyList<(string Name, byte[] Data)> entries)
    {
        BitReader reader = new(payload);
        BitWriter writer = new();
        int copied = 0;
        int tableCount = reader.ReadByte();
        bool put = false;

        for (int table = 0; table < tableCount; table++)
        {
            string name = NetBitReading.ReadString(ref reader);
            int counted = reader.BitsRead;
            int count = SkipEntries(ref reader);

            if (!put && name == into && count + entries.Count <= ushort.MaxValue && entries.All(static entry => entry.Data.Length <= ushort.MaxValue))
            {
                Append(writer, payload, copied, counted);
                writer.Write((uint)(count + entries.Count), 16);
                Append(writer, payload, counted + 16, reader.BitsRead);
                copied = reader.BitsRead;
                put = true;

                foreach ((string entry, byte[] data) in entries)
                {
                    writer.WriteString(entry).WriteBit(true);
                    writer.Write((uint)data.Length, 16).WriteBytes(data);
                }
            }

            if (reader.ReadBit())
            {
                SkipEntries(ref reader);
            }
        }

        if (!put || (reader.BitsRead + 7) / 8 != payload.Length)
        {
            return null;
        }

        Append(writer, payload, copied, reader.BitsRead);
        return writer.Build();
    }

    /// <summary>Reads past a table's entries.</summary>
    /// <returns>How many there were.</returns>
    private static int SkipEntries(ref BitReader reader)
    {
        int count = (int)reader.ReadUInt32(16);

        for (int index = 0; index < count; index++)
        {
            _ = NetBitReading.ReadStringBytes(ref reader);

            if (reader.ReadBit())
            {
                _ = NetBitReading.CopyBits(ref reader, (int)reader.ReadUInt32(16) * 8);
            }
        }

        return count;
    }

    /// <summary>Where the name begins that a cut block ends inside of (B1294).</summary>
    /// <param name="payload">The block up to where it is cut.</param>
    /// <returns>Its first bit; null for a block that is whole or ends elsewhere, as in a count or an entry's data.</returns>
    internal static int? CutName(ReadOnlySpan<byte> payload)
    {
        BitReader reader = new(payload);
        int? name = null;

        try
        {
            int tableCount = reader.ReadByte();

            for (int table = 0; table < tableCount; table++)
            {
                _ = NetBitReading.ReadStringBytes(ref reader);

                // The server's entries, and behind their bit the client's own.
                for (int side = 0; side < 2 && (side == 0 || reader.ReadBit()); side++)
                {
                    int count = (int)reader.ReadUInt32(16);

                    for (int index = 0; index < count; index++)
                    {
#pragma warning disable S1854 // Read in the catch below, when the next line runs out of block.
                        name = reader.BitsRead;
#pragma warning restore S1854
                        _ = NetBitReading.ReadStringBytes(ref reader);
                        name = null;

                        if (reader.ReadBit())
                        {
                            _ = NetBitReading.CopyBits(ref reader, (int)reader.ReadUInt32(16) * 8);
                        }
                    }
                }
            }

            return null;
        }
        catch (Exception cut) when (cut is System.IO.EndOfStreamException or System.IO.InvalidDataException)
        {
            // It is cut, which is what is asked.
            return name;
        }
    }

    /// <summary>A block of one table, at the layout <see cref="Read"/> reads. The engine finds a block's tables by name and leaves the others alone.</summary>
    /// <param name="table">The table.</param>
    /// <returns>The command's payload.</returns>
    internal static byte[] Alone(DemoStringTable table)
    {
        ArgumentNullException.ThrowIfNull(table);

        BitWriter writer = new();
        writer.Write(1, 8);
        writer.WriteString(table.Name);
        writer.Write((uint)table.Entries.Count, 16);

        foreach (StringTableEntry entry in table.Entries)
        {
            writer.WriteString(entry.Text ?? string.Empty);
            writer.WriteBit(entry.UserData.Count > 0);

            if (entry.UserData.Count > 0)
            {
                writer.Write((uint)entry.UserData.Count, 16);
                writer.WriteBytes([.. entry.UserData]);
            }
        }

        writer.WriteBit(false);
        return writer.Build();
    }

    private static void Entries(
        ref BitReader reader, BitWriter writer, ReadOnlySpan<byte> payload, ref int copied, Func<int, byte[], bool> drop)
    {
        int count = (int)reader.ReadUInt32(16);

        for (int index = 0; index < count; index++)
        {
            _ = NetBitReading.ReadStringBytes(ref reader);
            int flag = reader.BitsRead;

            if (reader.ReadBit() && drop(index, NetBitReading.CopyBits(ref reader, (int)reader.ReadUInt32(16) * 8)))
            {
                Append(writer, payload, copied, flag);
                writer.WriteBit(false);
                copied = reader.BitsRead;
            }
        }
    }

    private static void Append(BitWriter writer, ReadOnlySpan<byte> from, int start, int end)
    {
        BitReader reader = new(from[(start / 8)..]);
        _ = NetBitReading.CopyBits(ref reader, start % 8);
        writer.AppendBits(NetBitReading.CopyBits(ref reader, end - start), end - start);
    }

    /// <summary>Every table in the block, as the create that would have built it.</summary>
    /// <param name="payload">The command's payload.</param>
    /// <returns>One decoded, uncompressed create per table, in block order.</returns>
    /// <remarks>
    /// **The engine rebuilds every client table from the block**, so each is handed to whatever a
    /// create feeds — baselines, precaches, the roster — by the one route a create already takes.
    /// The block carries no capacity, so <c>MaxEntries</c> is zero; no consumer of a create reads it.
    /// </remarks>
    public static IReadOnlyList<CreateStringTableMessage> AsCreates(ReadOnlySpan<byte> payload) =>
        [.. Read(payload).Select(table =>
            new CreateStringTableMessage(table.Name, 0, table.Entries, IsCompressed: false, UndecodedReason: null))];

    /// <summary>The messages one command holds, or null for a command with none.</summary>
    /// <param name="command">A demo command.</param>
    /// <param name="state">The decode state, carried across the recording.</param>
    /// <returns>The block as creates, a packet's or signon's messages, or null.</returns>
    /// <remarks>
    /// **The route for a reader or an instrument** (B880 review 8; some probes still read packets by themselves): a reader that walks packets
    /// and signons alone misses the block, and with it every <c>instancebaseline</c> entry a recording begun mid-match
    /// carries only there (B452). The `reentry-fields` probe did, and reported 295 of 363 classes on
    /// <c>tf2-2026-pub-pov-clean</c> without a baseline the full route held all along.
    /// </remarks>
    public static IReadOnlyList<INetMessage>? MessagesOf(DemoCommand command, NetDecodeState state)
        => command.Type switch
        {
            DemoCommandType.StringTables => Rebuilt(command.Payload.Span, state),
            DemoCommandType.Signon or DemoCommandType.Packet => [.. NetMessageReader.Read(command.Payload.Span, state).Messages],
            _ => null,
        };

    /// <summary><see cref="AsCreates"/>, with the decode state's own names of each table rebuilt from the block (B1087).</summary>
    /// <param name="payload">The command's payload.</param>
    /// <param name="state">The decode state, carried across the recording.</param>
    /// <returns>As <see cref="AsCreates"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="state"/> is null.</exception>
    public static IReadOnlyList<CreateStringTableMessage> Rebuilt(ReadOnlySpan<byte> payload, NetDecodeState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        IReadOnlyList<CreateStringTableMessage> tables = AsCreates(payload);

        foreach (CreateStringTableMessage table in tables)
        {
            state.ReplaceStringTable(table);
        }

        return tables;
    }

    /// <summary><see cref="Rebuilt"/> for a reader that wants the names alone, and goes on without them past a damaged block (D224).</summary>
    /// <param name="payload">The command's payload.</param>
    /// <param name="state">The decode state, whose names stay as they were where the block cannot be read.</param>
    public static void TakeNames(ReadOnlySpan<byte> payload, NetDecodeState state)
    {
        try
        {
            _ = Rebuilt(payload, state);
        }
        catch (Exception failure) when (failure is System.IO.EndOfStreamException or System.IO.InvalidDataException)
        {
            // Not an error of the summary or the text, which carry the block's bytes as they are: a later name may lack its front.
        }
    }

    private static List<StringTableEntry> ReadEntries(ref BitReader reader)
    {
        int count = (int)reader.ReadUInt32(16);
        List<StringTableEntry> entries = new(count);

        for (int index = 0; index < count; index++)
        {
            string text = NetBitReading.ReadString(ref reader);
            byte[] data = reader.ReadBit()
                ? NetBitReading.CopyBits(ref reader, (int)reader.ReadUInt32(16) * 8)
                : [];

            entries.Add(new StringTableEntry(index, text, data));
        }

        return entries;
    }
}
