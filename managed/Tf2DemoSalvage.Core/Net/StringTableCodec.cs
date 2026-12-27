using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Net;

/// <summary>
/// Decodes <c>svc_CreateStringTable</c> and <c>svc_UpdateStringTable</c>.
/// </summary>
/// <remarks>
/// Entries are encoded against a rolling history of the last 32 strings, so a name that shares
/// a prefix with an earlier one transmits only the differing tail. That makes the decoder
/// stateful within a single table: getting one entry wrong corrupts every later entry that
/// back-references it, rather than failing locally.
/// </remarks>
internal static class StringTableCodec
{
    /// <summary>Width of the four-byte magic naming a payload's compression scheme.</summary>
    private const int MagicBytes = 4;

    private const int HistoryIndexBits = 5;
    private const int SubstringLengthBits = 5;
    private const int UserDataLengthBits = 14;
    /// <summary>Width of the table identifier in an update message.</summary>
    /// <remarks>
    /// Five, because <c>MAX_TABLES</c> is 32 and thirty-two identifiers need five bits. The comment
    /// beside that constant in <c>networkstringtabledefs.h</c> says four, and is wrong; see
    /// <c>StringTableWidthConformanceTests</c>, which derives this width from the limit rather than
    /// trusting either half of that line.
    /// </remarks>
    internal const int TableIdBits = 5;
    private const int UpdateLengthBits = 20;
    private const int CreateLengthBits = 20;

    /// <summary>Protocol at which the create-message length became a varint.</summary>
    internal const int VarIntLengthProtocol = 23;

    /// <summary>Last protocol that sent no compression flag on a create message.</summary>
    /// <remarks>
    /// From Valve's <c>proto_version.h</c>, still shipped in the current TF2 SDK because the
    /// engine keeps reading old demos: <c>PROTOCOL_VERSION_14</c> is annotated "create string
    /// tables compression flag". That file names the last build *without* each change —
    /// <c>PROTOCOL_VERSION_17</c> is "MD5 in map version" and the MD5 appears at 18 — so the
    /// flag arrives at 15.
    ///
    /// This matters on the era axis rather than in theory. TF2 shipped on the Orange Box engine
    /// in October 2007, which is pre-15, so TF2's own 2007–2008 demos carry no flag here. Reading
    /// the bit anyway shifts every string table by one, and string tables are load-bearing.
    /// </remarks>
    internal const int CompressionFlagProtocol = 14;

    internal static CreateStringTableMessage ReadCreate(ref BitReader reader, NetDecodeState state)
    {
        string name = NetBitReading.ReadString(ref reader);
        int maxEntries = (int)reader.ReadUInt32(16);
        int entryCount = (int)reader.ReadUInt32(WireWidths.StringTableEntryCount(maxEntries));

        int protocol = state.ServerInfo?.NetworkProtocol ?? 0;
        int lengthBits = protocol > VarIntLengthProtocol
            ? (int)VarInt.ReadUInt32(ref reader)
            : (int)reader.ReadUInt32(CreateLengthBits);

        bool fixedUserData = reader.ReadBit();
        int userDataSizeBits = 0;
        int? userDataSizeBytes = null;
        if (fixedUserData)
        {
            // The byte-count field is on the wire but the decoder has no use for it: the bit
            // count that follows is what actually sizes a payload. Kept rather than discarded
            // because a message cannot be rebuilt without every field it carried.
            userDataSizeBytes = (int)reader.ReadUInt32(12);
            userDataSizeBits = (int)reader.ReadUInt32(4);
        }

        bool compressed = protocol > CompressionFlagProtocol && reader.ReadBit();

        byte[] body = NetBitReading.CopyBits(ref reader, lengthBits);
        return Decoded(
            name, maxEntries, compressed, new CreateStringTableWire(entryCount, lengthBits, body, userDataSizeBytes, userDataSizeBits));
    }

    /// <summary>A created table with the entries its body holds, or why they could not be read; for a demo's body and one carried in text.</summary>
    /// <param name="name">The table's name.</param>
    /// <param name="maxEntries">Its capacity.</param>
    /// <param name="compressed">Whether the body is compressed.</param>
    /// <param name="wire">The message as sent, body included.</param>
    /// <returns>The message.</returns>
    internal static CreateStringTableMessage Decoded(string name, int maxEntries, bool compressed, CreateStringTableWire wire)
    {
        byte[] body = wire.Body.ToArray();

        if (compressed)
        {
            try
            {
                body = Decompress(body);
            }
            catch (Exception exception) when (exception is EndOfStreamException or InvalidDataException)
            {
                // Reported rather than thrown: the outer reader has already stepped past this
                // table's bits, so one unreadable table does not cost the rest of the stream.
                return new CreateStringTableMessage(
                    name, maxEntries, [], true, $"decompression failed: {exception.Message}",
                    wire);
            }
        }

        try
        {
            // An entry is three flags at the least. The count can come from a text edited by hand, so nothing is made for one the body cannot hold.
            WireBounds.EnsureCountFits("string table", wire.EntryCount, 3, body.Length * 8);

            BitReader bodyReader = new(body);
            IReadOnlyList<StringTableEntry> entries = ReadEntries(
                ref bodyReader,
                wire.EntryCount,
                maxEntries,
                wire.FixedUserDataSizeBytes is not null,
                wire.FixedUserDataSizeBits,
                new StringTableNames(maxEntries));

            return new CreateStringTableMessage(
                name, maxEntries, entries, compressed, null, wire);
        }
        catch (Exception exception) when (exception is EndOfStreamException or InvalidDataException)
        {
            // The table's own bits ran out or made no sense. Reported rather than thrown,
            // because the outer stream is still intact and worth continuing.
            return new CreateStringTableMessage(
                name, maxEntries, [], compressed, $"entry decode failed: {exception.Message}", wire);
        }
    }

    internal static UpdateStringTableMessage ReadUpdate(ref BitReader reader, NetDecodeState state)
    {
        int tableId = (int)reader.ReadUInt32(TableIdBits);
        int entryCount = reader.ReadBit() ? (int)reader.ReadUInt32(16) : 1;
        int lengthBits = (int)reader.ReadUInt32(UpdateLengthBits);

        byte[] body = NetBitReading.CopyBits(ref reader, lengthBits);
        UpdateStringTableWire wire = new(entryCount, lengthBits, body);
        int maxEntries = state.StringTableCapacity(tableId);

        if (maxEntries <= 0)
        {
            return new UpdateStringTableMessage(
                tableId, [], "the table this updates has not been seen", wire);
        }

        try
        {
            BitReader bodyReader = new(body);
            int? userDataBits = state.StringTableUserDataBits(tableId);
            return new UpdateStringTableMessage(
                tableId,
                ReadEntries(
                    ref bodyReader,
                    entryCount,
                    maxEntries,
                    userDataBits is not null,
                    userDataBits ?? 0,
                    state.StringTableEntryNames(tableId)),
                null,
                wire);
        }
        catch (Exception exception) when (exception is EndOfStreamException or InvalidDataException)
        {
            return new UpdateStringTableMessage(
                tableId, [], $"entry decode failed: {exception.Message}", wire);
        }
    }

    /// <summary>
    /// Unwraps a compressed table payload: two sizes, a four-byte magic, then the payload.
    /// </summary>
    /// <remarks>
    /// Two schemes appear in the wild and the magic decides, not the era. <c>SNAP</c> is
    /// Snappy, which every compressed table in the current corpus uses; <c>LZSS</c> is Valve's
    /// older scheme. An unknown magic is reported by its bytes rather than guessed at, because
    /// decompressing with the wrong scheme still produces bytes and those bytes still parse as
    /// entries.
    /// </remarks>
    private static byte[] Decompress(ReadOnlySpan<byte> body)
    {
        BitReader reader = new(body);
        int decompressedSize = (int)reader.ReadUInt32(32);
        int compressedSize = (int)reader.ReadUInt32(32);

        Span<byte> magic = stackalloc byte[MagicBytes];
        for (int i = 0; i < MagicBytes; i++)
        {
            magic[i] = reader.ReadByte();
        }

        bool isLzss = magic.SequenceEqual(Lzss.Magic);
        bool isSnappy = magic.SequenceEqual(Lzss.SnappyMagic);

        if (!isLzss && !isSnappy)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"unknown compression magic 0x{Convert.ToHexString(magic)}"));

            // Stryker restore all
        }

        if (compressedSize < MagicBytes || compressedSize - MagicBytes > body.Length)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"compressed size {compressedSize} does not fit in {body.Length} bytes"));

            // Stryker restore all
        }

        // The magic counts toward the compressed size, so the payload is what remains after it.
        byte[] payload = new byte[compressedSize - MagicBytes];
        for (int i = 0; i < payload.Length; i++)
        {
            payload[i] = reader.ReadByte();
        }

        // Every compressed table in the current corpus is Snappy; LZSS is the older scheme and
        // is kept because the magic is what decides, not the era.
        byte[] decompressed = isLzss
            ? Lzss.Decompress(payload, decompressedSize)
            : Snappy.Decompress(payload);

        if (decompressed.Length != decompressedSize)
        {
            // Stryker disable all : the String mutator wraps the interpolated literal in a ternary
            // that cannot bind to string.Create's interpolated-string handler (CS1620), and Safe
            // Mode then drops every mutation in this method — B410.
            throw new InvalidDataException(string.Create(
                CultureInfo.InvariantCulture,
                $"decompressed to {decompressed.Length} bytes, not the {decompressedSize} " +
                $"the table declared"));

            // Stryker restore all
        }

        return decompressed;
    }

    /// <summary>
    /// Reads table entries, resolving back-references against a rolling 32-string history.
    /// </summary>
    private static List<StringTableEntry> ReadEntries(
        ref BitReader reader,
        int entryCount,
        int maxEntries,
        bool fixedUserData,
        int userDataSizeBits,
        StringTableNames names)
    {
        List<StringTableEntry> entries = new(entryCount);
        StringTableHistory history = new(names);
        int indexBits = WireWidths.StringTableIndex(maxEntries);
        int lastIndex = -1;

        for (int i = 0; i < entryCount; i++)
        {
            // Consecutive indices are the common case, so a single bit covers them.
            bool follows = reader.ReadBit();
            int index = follows ? lastIndex + 1 : (int)reader.ReadUInt32(indexBits);
            lastIndex = index;

            int historyIndex = -1;
            int copyLength = 0;

            string? text = null;
            if (reader.ReadBit())
            {
                if (reader.ReadBit())
                {
                    // Shares a prefix with a recent string: take that many bytes from it and
                    // read only the differing tail.
                    historyIndex = (int)reader.ReadUInt32(HistoryIndexBits);
                    copyLength = (int)reader.ReadUInt32(SubstringLengthBits);
                    text = history.Front(historyIndex, copyLength) + NetBitReading.ReadString(ref reader);
                }
                else
                {
                    text = NetBitReading.ReadString(ref reader);
                }
            }

            history.Add(index, text);

            byte[] userData = [];
            if (reader.ReadBit())
            {
                // A fixed-size table states its payload width in *bits*; a variable one
                // states a byte count. Reading the wrong unit desynchronises the table
                // rather than failing, so the distinction matters more than it looks.
                userData = fixedUserData
                    ? NetBitReading.CopyBits(ref reader, userDataSizeBits)
                    : ReadBytes(ref reader, (int)reader.ReadUInt32(UserDataLengthBits));
            }

            entries.Add(new StringTableEntry(
                index, text, userData, follows, historyIndex, copyLength));
        }

        return entries;
    }

    /// <summary>Writes table entries back, exactly as they were sent.</summary>
    /// <param name="entries">The entries.</param>
    /// <param name="maxEntries">The table's capacity, which sizes an explicit index.</param>
    /// <param name="fixedUserData">Whether payloads are a fixed width.</param>
    /// <param name="userDataSizeBits">That width, in bits.</param>
    /// <param name="names">The table's names before the message, which it adds to; null for a table being created.</param>
    /// <returns>The body's bits, and how many of them are meaningful.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entries"/> is <c>null</c>.</exception>
    /// <exception cref="InvalidDataException">An entry's text does not begin with the front it says it copies.</exception>
    /// <remarks>
    /// The rolling history is rebuilt here rather than carried, because it is derivable: it is the
    /// names of the last 32 entries, in order (<see cref="StringTableHistory"/>). What is not derivable — which of them an entry reused
    /// and how much of it — travels on the entry itself.
    /// </remarks>
    internal static (byte[] Body, int BitCount) WriteEntries(
        IReadOnlyList<StringTableEntry> entries,
        int maxEntries,
        bool fixedUserData,
        int userDataSizeBits,
        StringTableNames? names = null)
    {
        ArgumentNullException.ThrowIfNull(entries);

        BitWriter writer = new();
        StringTableHistory history = new(names ?? new StringTableNames(maxEntries));
        int indexBits = WireWidths.StringTableIndex(maxEntries);

        foreach (StringTableEntry entry in entries)
        {
            writer.WriteBit(entry.FollowsPrevious);

            // A one-entry table needs no index field at all - floor(log2(1)) is zero - and the
            // reader consumes nothing there, so writing a bit would insert one.
            if (!entry.FollowsPrevious && indexBits > 0)
            {
                writer.Write((uint)entry.Index, indexBits);
            }

            if (entry.Text is null)
            {
                writer.WriteBit(false);
            }
            else
            {
                writer.WriteBit(true).WriteBit(entry.HistoryIndex >= 0);

                if (entry.HistoryIndex >= 0)
                {
                    string front = history.Front(entry.HistoryIndex, entry.CopyLength);

                    if (!entry.Text.StartsWith(front, StringComparison.Ordinal))
                    {
                        // Text of a version before B1087 names such an entry without its front. Leaving the front out of it would lose letters.
                        throw new InvalidDataException(
                            $"String table entry '{entry.Text}' does not begin with '{front}', the front it copies.");
                    }

                    writer.Write((uint)entry.HistoryIndex, HistoryIndexBits)
                        .Write((uint)entry.CopyLength, SubstringLengthBits)
                        .WriteString(entry.Text[front.Length..]);
                }
                else
                {
                    writer.WriteString(entry.Text);
                }
            }

            history.Add(entry.Index, entry.Text);

            if (entry.UserData.Count == 0)
            {
                writer.WriteBit(false);
                continue;
            }

            writer.WriteBit(true);
            byte[] payload = [.. entry.UserData];

            if (fixedUserData)
            {
                writer.AppendBits(payload, userDataSizeBits);
                continue;
            }

            writer.Write((uint)payload.Length, UserDataLengthBits).WriteBytes(payload);
        }

        return (writer.Build(), writer.BitCount);
    }

    private static byte[] ReadBytes(ref BitReader reader, int count)
    {
        byte[] bytes = new byte[count];
        for (int i = 0; i < count; i++)
        {
            bytes[i] = reader.ReadByte();
        }

        return bytes;
    }

}
