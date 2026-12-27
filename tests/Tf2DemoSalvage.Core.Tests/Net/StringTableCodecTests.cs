using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary>
/// Synthetic tests for string table decoding.
/// </summary>
/// <remarks>
/// Written after the codec rather than before it, which was a mistake: the first mutation run
/// left 53 survivors in this file alone, because corpus tests exercise only the paths the three
/// demos happen to use. Entries are encoded against a rolling history, so a wrong branch here
/// corrupts every later entry that back-references it rather than failing locally — exactly the
/// kind of bug end-to-end tests hide.
/// </remarks>
public sealed class StringTableCodecTests
{
    /// <summary>Builds a table entry stream matching the wire encoding.</summary>
    private sealed class TableBuilder(int maxEntries)
    {
        private readonly BitWriter _writer = new();
        private int _count;

        public int Count => _count;

        public int MaxEntries { get; } = maxEntries;

        /// <summary>An entry whose index follows on from the previous one.</summary>
        public TableBuilder Next(string? text, byte[]? userData = null) =>
            Entry(null, text, userData);

        /// <summary>An entry at an explicit index.</summary>
        public TableBuilder At(int index, string? text, byte[]? userData = null) =>
            Entry(index, text, userData);

        /// <summary>An entry reusing the first <paramref name="copy"/> bytes of a history item.</summary>
        public TableBuilder Substring(int historyIndex, int copy, string tail)
        {
            _writer.Write(1, 1);          // index follows
            _writer.Write(1, 1);          // has text
            _writer.Write(1, 1);          // is a substring
            _writer.Write((uint)historyIndex, 5);
            _writer.Write((uint)copy, 5);
            _writer.String(tail);
            _writer.Write(0, 1);          // no user data
            _count++;
            return this;
        }

        private TableBuilder Entry(int? index, string? text, byte[]? userData)
        {
            if (index is null)
            {
                _writer.Write(1, 1);
            }
            else
            {
                _writer.Write(0, 1);
                _writer.Write((uint)index.Value, BitsFor(MaxEntries));
            }

            if (text is null)
            {
                _writer.Write(0, 1);
            }
            else
            {
                _writer.Write(1, 1).Write(0, 1).String(text);
            }

            if (userData is null)
            {
                _writer.Write(0, 1);
            }
            else
            {
                _writer.Write(1, 1).Write((uint)userData.Length, 14);
                foreach (byte b in userData)
                {
                    _writer.Write(b, 8);
                }
            }

            _count++;
            return this;
        }

        public byte[] Bits() => _writer.Build();

        public int BitCount => _writer.BitCount;

        /// <summary>
        /// The width an explicit index is written at, for the fixtures that do not pin it.
        /// </summary>
        /// <remarks>
        /// The production function rather than a copy of it, deliberately. A builder that
        /// recomputes a derived width agrees with the codec whatever the codec believes, so every
        /// test built on it is blind to the one thing it most needs to check. See
        /// <see cref="Create_ACapacityThatIsNotAPowerOfTwo_SizesIndexAndCountByFloorLogTwo"/>, which
        /// states the widths as literals and is what actually pins them.
        /// </remarks>
        internal static int BitsFor(int capacity) => WireWidths.StringTableIndex(capacity);
    }

    [Test]
    public void Create_ACapacityThatIsNotAPowerOfTwo_SizesIndexAndCountByFloorLogTwo()
    {
        // Two derived widths come off a table's capacity: the entry count is
        // floor(log2(max)) + 1 bits, and an explicit entry index is floor(log2(max)). Neither is
        // transmitted, so getting one wrong does not fail - it shifts the whole table.
        //
        // Every capacity in the corpus is a power of two (1, 4, 64, 128, 256, 512, 1024, 2048,
        // 4096, 8192, 16384 - checked across all 27 distinct tables in every era held here), and
        // floor and ceiling agree on exactly those. So no demo can distinguish the two, and the
        // codec's ceiling form sat unchallenged with a fixture builder that computed the width the
        // same way - each confirming the other, neither consulting the wire.
        //
        // 100 is the smallest useful capacity that separates them: floor gives 6 and 7, ceiling
        // gives 7 and 8. Widths are literals here for that reason. The engine's own Q_log2 and
        // demostf/parser's log_base2 are both floor.
        const int maxEntries = 100;

        BitWriter body = new();
        body.Write(0, 1).Write(5, 6);        // explicit index 5, at floor(log2(100)) = 6 bits
        body.Write(1, 1).Write(0, 1).String("shockwave");
        body.Write(0, 1);                    // no user data

        BitWriter writer = new();
        writer.Message(NetMessageType.CreateStringTable);
        writer.String("userinfo").Write(maxEntries, 16);
        writer.Write(1, 7);                  // one entry, at floor(log2(100)) + 1 = 7 bits
        WriteVarInt(writer, (uint)body.BitCount);
        writer.Write(0, 1);                  // not fixed user data size
        writer.Write(0, 1);                  // not compressed
        foreach (byte value in body.Build())
        {
            writer.Write(value, 8);
        }

        // The control. A width read one bit too wide leaves the reader inside the table's body,
        // so the tick either disappears or comes back as some other number.
        writer.NetTick(4242, 0, 0);

        NetMessageReadResult result = NetMessageReader.Read(
            writer.Build(), StateWithProtocol(24));

        StringTableEntry entry = result.Messages
            .OfType<CreateStringTableMessage>().ShouldHaveSingleItem()
            .Entries.ShouldHaveSingleItem();

        entry.Index.ShouldBe(5);
        entry.Text.ShouldBe("shockwave");
        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(4242);
    }

    /// <summary>Wraps table bits in a svc_CreateStringTable message.</summary>
    private static byte[] Create(
        TableBuilder table,
        string name = "userinfo",
        bool compressed = false,
        ushort protocol = 24)
    {
        BitWriter writer = new();
        CreateInto(writer, table, name, compressed, protocol);
        return writer.Build();
    }

    /// <summary>
    /// Writes a create message into an existing stream. Separate from <see cref="Create"/>
    /// because appending one byte-aligned message after another does not work: the padding is
    /// 0-7 bits and a message type field is 6, so the reader would consume a type field
    /// spanning the padding and whatever follows. Anything testing what comes *after* a
    /// message has to share one continuous bit stream.
    /// </summary>
    private static void CreateInto(
        BitWriter writer,
        TableBuilder table,
        string name = "userinfo",
        bool compressed = false,
        ushort protocol = 24)
    {
        writer.Message(NetMessageType.CreateStringTable);
        writer.String(name).Write((uint)table.MaxEntries, 16);
        writer.Write((uint)table.Count, WireWidths.StringTableEntryCount(table.MaxEntries));

        // Protocol 24 sends the length as a varint rather than a fixed 20-bit field.
        if (protocol > 23)
        {
            WriteVarInt(writer, (uint)table.BitCount);
        }
        else
        {
            writer.Write((uint)table.BitCount, 20);
        }

        writer.Write(0, 1);                        // not fixed user data size

        // The compression flag arrived at protocol 15. proto_version.h names
        // PROTOCOL_VERSION_14 "create string tables compression flag", and that file's
        // convention is to name the last build *without* a change - PROTOCOL_VERSION_17 is
        // "MD5 in map version" and the MD5 appears at 18. Below 15 there is no bit here at all.
        if (protocol > 14)
        {
            writer.Write(compressed ? 1u : 0u, 1);
        }

        AppendBits(writer, table.Bits(), table.BitCount);
    }

    private static void WriteVarInt(BitWriter writer, uint value)
    {
        while (value >= 0x80)
        {
            writer.Write((value & 0x7F) | 0x80, 8);
            value >>= 7;
        }

        writer.Write(value, 8);
    }

    private static void AppendBits(BitWriter writer, byte[] bytes, int bitCount)
    {
        for (int bit = 0; bit < bitCount; bit++)
        {
            writer.Write((uint)((bytes[bit / 8] >> (bit % 8)) & 1), 1);
        }
    }

    /// <summary>Decode state reporting a given network protocol.</summary>
    private static NetDecodeState StateWithProtocol(ushort protocol) => new()
    {
        ServerInfo = new ServerInfoMessage(
            protocol, 0, false, true, 0, 275, [], 0, 24, 0.015f, 'l',
            "tf", "cp_process_final", "sky", "server", false),
    };

    /// <summary>Reads with a ServerInfo already in state, so the protocol branch is taken.</summary>
    private static NetMessageReadResult ReadWithProtocol(byte[] packet, ushort protocol = 24) =>
        NetMessageReader.Read(packet, StateWithProtocol(protocol));
    [TestCase((ushort)12)]
    [TestCase((ushort)14)]    // last build without the flag
    [TestCase((ushort)15)]    // flag appears
    [TestCase((ushort)24)]
    public void Create_AtEachProtocol_CarriesTheCompressionFlagOnlyAbove14(ushort protocol)
    {
        // Found in Valve's own proto_version.h, which is still shipped in the current TF2 SDK
        // because the engine keeps reading old demos: PROTOCOL_VERSION_14 is annotated "create
        // string tables compression flag". This parser read that bit unconditionally, so every
        // string table in a protocol-14-or-older demo desynchronised by one bit - and string
        // tables are load-bearing, so everything after them went with it.
        //
        // The measurement is the net_Tick behind the table, not the table itself. A one-bit
        // over-read does not produce a wrong table, it shifts the stream; a table that happens
        // to survive would still leave the rest of the packet unreadable.
        TableBuilder table = new TableBuilder(256).Next("alpha").Next("beta");

        BitWriter writer = new();
        CreateInto(writer, table, protocol: protocol);
        writer.NetTick(4242, 0, 0);

        NetMessageReadResult result = NetMessageReader.Read(
            writer.Build(), StateWithProtocol(protocol));

        // Control: the table must still decode. Without this, a reader that gave up on the
        // table entirely but happened to land on the right bit would pass.
        CreateStringTableMessage message =
            result.Messages[0].ShouldBeOfType<CreateStringTableMessage>();
        message.Entries.Select(e => e.Text).ShouldBe(["alpha", "beta"]);

        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(4242);
    }

    [Test]
    public void Create_PlainEntries_DecodesNameCapacityAndEntries()
    {
        TableBuilder table = new TableBuilder(256).Next("alpha").Next("beta").Next("gamma");

        NetMessageReadResult result = ReadWithProtocol(Create(table, name: "userinfo"));

        CreateStringTableMessage message =
            result.Messages[0].ShouldBeOfType<CreateStringTableMessage>();
        message.Name.ShouldBe("userinfo");
        message.MaxEntries.ShouldBe(256);
        message.IsDecoded.ShouldBeTrue();
        message.Entries.Select(e => e.Text).ShouldBe(["alpha", "beta", "gamma"]);
        message.Entries.Select(e => e.Index).ShouldBe([0, 1, 2]);
    }

    [Test]
    public void Create_ExplicitIndex_IsHonouredAndResetsTheRunningIndex()
    {
        TableBuilder table = new TableBuilder(256).Next("a").At(40, "b").Next("c");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries.Select(e => e.Index).ShouldBe([0, 40, 41]);
    }

    [Test]
    public void Create_SubstringEntry_ReusesThePrefixFromHistory()
    {
        // The compression that makes this decoder stateful: "decals/concrete/shot2" is sent as
        // "take 20 bytes of history entry 0, then '2'".
        TableBuilder table = new TableBuilder(512)
            .Next("decals/concrete/shot1")
            .Substring(historyIndex: 0, copy: 20, tail: "2");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[1].Text.ShouldBe("decals/concrete/shot2");
    }

    [Test]
    public void Create_SubstringCopyLongerThanTheSource_UsesTheWholeSource()
    {
        // Malformed rather than impossible. Clamping keeps the table readable instead of
        // throwing away everything after it.
        TableBuilder table = new TableBuilder(512)
            .Next("ab")
            .Substring(historyIndex: 0, copy: 31, tail: "c");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[1].Text.ShouldBe("abc");
    }

    [Test]
    public void Create_SubstringReferencingAnAbsentHistoryEntry_YieldsTheTailAlone()
    {
        TableBuilder table = new TableBuilder(512).Substring(historyIndex: 9, copy: 4, tail: "x");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[0].Text.ShouldBe("x");
    }

    [Test]
    public void Create_EntryWithoutText_HasNullTextRatherThanEmpty()
    {
        // An update can carry user data for an existing entry without resending its name.
        // Null and empty mean different things here.
        TableBuilder table = new TableBuilder(64).Next(null, userData: [1, 2, 3]);

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[0].Text.ShouldBeNull();
        message.Entries[0].UserData.ShouldBe([(byte)1, (byte)2, (byte)3]);
    }

    [Test]
    public void Create_EntryWithoutUserData_HasEmptyUserData()
    {
        TableBuilder table = new TableBuilder(64).Next("only-text");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[0].UserData.ShouldBeEmpty();
    }

    [Test]
    public void Create_CompressedPayload_IsDecompressedAndDecoded()
    {
        // Five of the twenty tables arrive compressed, instancebaseline among them, so this is
        // the path that decides whether entity baselines are reachable at all. The entries are
        // asserted by name: decompressing to the wrong bytes still yields *some* entries.
        TableBuilder table = new TableBuilder(64).Next("alpha").Next("beta");

        CreateStringTableMessage message = ReadWithProtocol(CreateCompressed(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.IsCompressed.ShouldBeTrue();
        message.IsDecoded.ShouldBeTrue();
        message.Entries.Select(e => e.Text).ShouldBe(["alpha", "beta"]);
    }

    [Test]
    public void Create_SnappyCompression_IsNamedRatherThanGuessedAt()
    {
        // Decompressing with the wrong scheme still produces bytes, and those bytes still
        // parse as entries - so an unimplemented scheme has to be named, not attempted.
        TableBuilder table = new TableBuilder(64).Next("alpha");

        CreateStringTableMessage message =
            ReadWithProtocol(CreateCompressed(table, magic: "SNAP"u8.ToArray()))
                .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.IsDecoded.ShouldBeFalse();
        message.UndecodedReason.ShouldNotBeNull().ShouldContain("Snappy");
    }

    [Test]
    public void Create_UnknownCompressionMagic_IsReportedWithItsBytes()
    {
        TableBuilder table = new TableBuilder(64).Next("alpha");

        CreateStringTableMessage message =
            ReadWithProtocol(CreateCompressed(table, magic: [0xDE, 0xAD, 0xBE, 0xEF]))
                .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.IsDecoded.ShouldBeFalse();
        message.UndecodedReason.ShouldNotBeNull().ShouldContain("DEADBEEF");
    }

    [Test]
    public void Create_CorruptCompressedPayload_CostsOnlyItsOwnTable()
    {
        // The length prefix is what makes this survivable: the outer reader has already moved
        // past the table, so a broken payload must not take the rest of the stream with it.
        TableBuilder table = new TableBuilder(64).Next("alpha");
        byte[] payload = [.. BitConverter.GetBytes(999), 0x00, 0x41];   // truncated
        BitWriter writer = new();
        CompressedInto(writer, table, "userinfo", "LZSS"u8.ToArray(), payload);
        writer.NetTick(4321, 0, 0);

        NetMessageReadResult result = ReadWithProtocol(writer.Build());

        CreateStringTableMessage message = result.Messages[0].ShouldBeOfType<CreateStringTableMessage>();
        message.UndecodedReason.ShouldNotBeNull().ShouldContain("decompression failed");

        // Still flagged compressed. A failure that reported the table as uncompressed would
        // read as a plain table that happened not to decode, hiding which subsystem failed.
        message.IsCompressed.ShouldBeTrue();
        message.IsDecoded.ShouldBeFalse();
        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(4321);
    }

    /// <summary>Builds a create message whose payload is LZSS-wrapped.</summary>
    private static byte[] CreateCompressed(
        TableBuilder table, string name = "userinfo", byte[]? magic = null)
    {
        BitWriter writer = new();
        CompressedInto(writer, table, name, magic ?? "LZSS"u8.ToArray(),
            EncodeLiterals(table.Bits().AsSpan(0, (table.BitCount + 7) / 8)));
        return writer.Build();
    }

    private static void CompressedInto(
        BitWriter writer, TableBuilder table, string name, byte[] magic, byte[] payload)
    {
        int decompressedSize = (table.BitCount + 7) / 8;
        byte[] body =
        [
            .. BitConverter.GetBytes(decompressedSize),
            .. BitConverter.GetBytes(payload.Length + magic.Length),
            .. magic,
            .. payload,
        ];

        writer.Message(NetMessageType.CreateStringTable);
        writer.String(name).Write((uint)table.MaxEntries, 16);
        writer.Write((uint)table.Count, TableBuilder.BitsFor(table.MaxEntries) + 1);
        WriteVarInt(writer, (uint)(body.Length * 8));
        writer.Write(0, 1);                        // not fixed user data size
        writer.Write(1, 1);                        // compressed
        AppendBits(writer, body, body.Length * 8);
    }

    /// <summary>
    /// LZSS with every item a literal — legal output, and trivially correct by inspection.
    /// </summary>
    /// <remarks>
    /// A compressor that chose back-references the way the decoder reads them could agree with
    /// a wrong decoder. Emitting only literals removes that risk: the bytes are visible in the
    /// fixture. <see cref="Primitives.LzssTests"/> covers back-references directly.
    /// </remarks>
    private static byte[] EncodeLiterals(ReadOnlySpan<byte> data)
    {
        List<byte> output = [.. BitConverter.GetBytes(data.Length)];
        int control = -1;
        int item = 0;

        for (int i = 0; i < data.Length; i++)
        {
            if (item == 0)
            {
                control = output.Count;
                output.Add(0);
            }

            output.Add(data[i]);
            item = (item + 1) % 8;
        }

        if (item == 0)
        {
            control = output.Count;
            output.Add(0);
        }

        // The terminator is an item too, so its control bit has to be set.
        output[control] |= (byte)(1 << item);
        output.Add(0x00);
        output.Add(0x00);

        return [.. output];
    }

    [Test]
    public void Create_FollowedByAnotherMessage_LeavesTheReaderPositionedForIt()
    {
        // The length prefix is what makes an undecodable table survivable, so it has to be
        // consumed exactly - whether or not the entries were read.
        TableBuilder table = new TableBuilder(256).Next("alpha").Next("beta");
        BitWriter writer = new();
        CreateInto(writer, table);
        writer.NetTick(1234, 0, 0);

        NetMessageReadResult result = ReadWithProtocol(writer.Build());

        result.Messages[0].ShouldBeOfType<CreateStringTableMessage>();
        result.Messages.OfType<NetTickMessage>().ShouldHaveSingleItem().Tick.ShouldBe(1234);
    }

    [Test]
    public void Create_AtOlderProtocols_ReadsATwentyBitLength()
    {
        // Protocol 23 and below use a fixed 20-bit length rather than a varint. No specimen
        // behind this branch - the corpus is entirely protocol 24 - so it is pinned, not
        // verified.
        TableBuilder table = new TableBuilder(64).Next("alpha");

        CreateStringTableMessage message =
            ReadWithProtocol(Create(table, protocol: 23), protocol: 23)
                .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries.Select(e => e.Text).ShouldBe(["alpha"]);
    }

    [Test]
    public void Create_UncompressedTable_ReportsItselfAsSuch()
    {
        TableBuilder table = new TableBuilder(64).Next("alpha");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.IsCompressed.ShouldBeFalse();
        message.UndecodedReason.ShouldBeNull();
    }

    [Test]
    public void Create_FixedUserDataSize_ReadsPayloadsInBitsNotBytes()
    {
        // A fixed-size table states its payload width in bits. Reading a 14-bit byte count
        // instead - the variable-size encoding - desynchronises everything after it.
        BitWriter table = new();
        table.Write(1, 1).Write(1, 1).Write(0, 1).String("slot0").Write(1, 1).Write(0b1011, 4);
        table.Write(1, 1).Write(1, 1).Write(0, 1).String("slot1").Write(1, 1).Write(0b0110, 4);

        BitWriter writer = new BitWriter().Message(NetMessageType.CreateStringTable);
        writer.String("fixed").Write(64, 16).Write(2, TableBuilder.BitsFor(64) + 1);
        WriteVarInt(writer, (uint)table.BitCount);
        writer.Write(1, 1)        // fixed user data size
            .Write(1, 12)         // byte count, informational only
            .Write(4, 4)          // four bits per payload
            .Write(0, 1);         // not compressed
        AppendBits(writer, table.Build(), table.BitCount);

        CreateStringTableMessage message = ReadWithProtocol(writer.Build())
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries.Select(e => e.Text).ShouldBe(["slot0", "slot1"]);
        message.Entries[0].UserData.ShouldBe([(byte)0b1011]);
        message.Entries[1].UserData.ShouldBe([(byte)0b0110]);
    }

    [Test]
    public void Update_ToAFixedUserDataTable_ReadsPayloadsAtTheCreatedWidth()
    {
        // An update carries no user data header of its own: CNetworkStringTable::ParseUpdate
        // reads each payload at the width the table was CREATED with (m_bUserDataFixedSize,
        // m_nUserDataSizeBits). Reading it as variable-size desynchronised every update to
        // DynamicModels, so every cosmetic precached after signon resolved to no model (B962).
        BitWriter created = new();
        created.Write(1, 1).Write(1, 1).Write(0, 1).String("slot0").Write(1, 1).Write(0b1011, 4);

        BitWriter updated = new();
        updated.Write(1, 1).Write(1, 1).Write(0, 1).String("slot1").Write(1, 1).Write(0b0110, 4);
        updated.Write(1, 1).Write(1, 1).Write(0, 1).String("slot2").Write(1, 1).Write(0b0011, 4);

        BitWriter writer = new BitWriter().Message(NetMessageType.CreateStringTable);
        writer.String("fixed").Write(64, 16).Write(1, TableBuilder.BitsFor(64) + 1);
        WriteVarInt(writer, (uint)created.BitCount);
        writer.Write(1, 1).Write(1, 12).Write(4, 4).Write(0, 1);
        AppendBits(writer, created.Build(), created.BitCount);

        writer.Message(NetMessageType.UpdateStringTable);
        writer.Write(0, 5)        // table 0
            .Write(1, 1)          // an explicit count follows
            .Write(2, 16)
            .Write((uint)updated.BitCount, 20);
        AppendBits(writer, updated.Build(), updated.BitCount);

        UpdateStringTableMessage message = ReadWithProtocol(writer.Build())
            .Messages[1].ShouldBeOfType<UpdateStringTableMessage>();

        message.UndecodedReason.ShouldBeNull();
        message.Entries.Select(e => e.Text).ShouldBe(["slot1", "slot2"]);
        message.Entries[0].UserData.ShouldBe([(byte)0b0110]);
        message.Entries[1].UserData.ShouldBe([(byte)0b0011]);
    }

    [Test]
    public void Create_SubstringCopyExactlyTheSourceLength_TakesAllOfIt()
    {
        // Boundary: copy length equal to the source length must take the whole string, not
        // fall into the clamped branch or drop a character.
        TableBuilder table = new TableBuilder(512)
            .Next("abcd")
            .Substring(historyIndex: 0, copy: 4, tail: "e");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[1].Text.ShouldBe("abcde");
    }

    [Test]
    public void Create_SubstringIndexEqualToHistoryLength_IsTreatedAsAbsent()
    {
        // Boundary the other side: history has one entry, so index 1 is one past the end.
        TableBuilder table = new TableBuilder(512)
            .Next("abc")
            .Substring(historyIndex: 1, copy: 3, tail: "z");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[1].Text.ShouldBe("z");
    }

    [Test]
    public void Create_ThirtyThreeEntries_HistoryEvictsTheOldest()
    {
        // The history window is 32. After 33 strings the first has been evicted, so index 0
        // now refers to what was originally the second string.
        TableBuilder table = new(2048);
        for (int i = 0; i < 33; i++)
        {
            table.Next($"entry{i:D2}");
        }

        table.Substring(historyIndex: 0, copy: 7, tail: "X");

        CreateStringTableMessage message = ReadWithProtocol(Create(table))
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Entries[^1].Text.ShouldBe("entry01X");
    }

    [Test]
    public void Create_WithABodyTooShortForItsEntries_ReportsWhyRatherThanThrowing()
    {
        // Create's twin of the update-side truncation test: one declared entry, zero body
        // bits. The length prefix already advanced the outer reader, so the failure is
        // reported on the message rather than thrown - and the report says what was claimed and
        // what there was.
        BitWriter writer = new BitWriter().Message(NetMessageType.CreateStringTable);
        writer.String("broken").Write(64, 16);
        writer.Write(1, TableBuilder.BitsFor(64) + 1);  // one entry claimed...
        WriteVarInt(writer, 0);                         // ...in a zero-bit body
        writer.Write(0, 1)      // not fixed user data size
            .Write(0, 1);       // not compressed

        CreateStringTableMessage message = ReadWithProtocol(writer.Build())
            .Messages[0].ShouldBeOfType<CreateStringTableMessage>();

        message.Name.ShouldBe("broken");
        message.MaxEntries.ShouldBe(64);
        message.IsDecoded.ShouldBeFalse();
        message.Entries.ShouldBeEmpty();
        // Not compressed: the two undecodable paths are reported differently on purpose, and a
        // consumer that saw this flag set would blame compression for a truncation.
        message.IsCompressed.ShouldBeFalse();
        message.UndecodedReason.ShouldBe(
            "entry decode failed: string table declares 1 items needing at least 3 bits, but only 0 remain. The stream is corrupt or misaligned.");
    }

    [Test]
    public void Update_WithUserData_CarriesItUsingTheVariableLengthEncoding()
    {
        TableBuilder table = new TableBuilder(256).Next("who", userData: [9, 8]);

        BitWriter writer = new BitWriter().Message(NetMessageType.UpdateStringTable);
        writer.Write(0, 5).Write(0, 1).Write((uint)table.BitCount, 20);
        AppendBits(writer, table.Bits(), table.BitCount);

        NetDecodeState state = new();
        state.AddStringTable("userinfo", 256);

        UpdateStringTableMessage message = NetMessageReader.Read(writer.Build(), state)
            .Messages[0].ShouldBeOfType<UpdateStringTableMessage>();

        message.IsDecoded.ShouldBeTrue();
        message.Entries[0].Text.ShouldBe("who");
        message.Entries[0].UserData.ShouldBe([(byte)9, (byte)8]);
    }

    /// <remarks>
    /// **An entry whose name is not sent is in the history all the same** (B1087): `CNetworkStringTable::ParseUpdate` takes the name an
    /// existing entry has and appends it like any other (`engine.dll` `0x1801e98c3` to `0x1801e9962`). The update here is one the engine
    /// writes: new user data for entry 1, then two new names, each begun with an earlier one. Left out, the first new name lost its front,
    /// as z1800's `eti_park_cap_Engineer.mdl` did, and the second took the wrong one.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Update_AfterAnEntryWithItsUserDataAlone_BeginsNamesWithTheRightOnes(bool fromTheBlock)
    {
        TableBuilder created = new TableBuilder(256).Next("models/a/first.mdl").Next("models/b/second.mdl");
        TableBuilder updated = new TableBuilder(256)
            .At(1, null, userData: [7])
            .Substring(historyIndex: 0, copy: 9, tail: "third.mdl")
            .Substring(historyIndex: 1, copy: 14, tail: ".phy");
        NetDecodeState state = StateWithProtocol(24);

        if (fromTheBlock)
        {
            // Created empty, and filled by a `dem_stringtables` block, as in a recording begun mid-match.
            state.AddStringTable("models", 256);
            state.ReplaceStringTable(new CreateStringTableMessage(
                "models", 0, [new(0, "models/a/first.mdl", []), new(1, "models/b/second.mdl", [])], IsCompressed: false, UndecodedReason: null));
        }
        else
        {
            NetMessageReader.Read(Create(created), state).Messages[0].ShouldBeOfType<CreateStringTableMessage>().Entries.Count.ShouldBe(2);
        }

        BitWriter writer = new BitWriter().Message(NetMessageType.UpdateStringTable);
        writer.Write(0, 5).Write(1, 1).Write(3, 16).Write((uint)updated.BitCount, 20);
        AppendBits(writer, updated.Bits(), updated.BitCount);

        UpdateStringTableMessage message = NetMessageReader.Read(writer.Build(), state).Messages[0].ShouldBeOfType<UpdateStringTableMessage>();

        message.Entries.Select(entry => entry.Text).ShouldBe([null, "models/b/third.mdl", "models/b/third.phy"]);

        // And back: the writer keeps the same history, so it leaves out the same fronts.
        (byte[] body, int bits) = StringTableCodec.WriteEntries(
            message.Entries, 256, false, 0, StringTableNames.Of(256, [new(0, "models/a/first.mdl", []), new(1, "models/b/second.mdl", [])]));

        bits.ShouldBe(updated.BitCount);
        body.ShouldBe(updated.Bits());
    }

    /// <summary>
    /// `CNetworkStringTable::AddString` (`engine.dll` `0x1801e7ae0`): a name the table has, in whatever case, adds none, and neither does one past its capacity;
    /// a later entry's name is then the table's at that index. An entry the table has keeps its name whatever is sent.
    /// </summary>
    [Test]
    public void Take_NamesTheTableRefuses_AddNone()
    {
        StringTableNames names = new(2);

        new[] { names.Take(0, "a"), names.Take(1, "A"), names.Take(1, "b"), names.Take(1, "sent"), names.Take(2, "c"), names.Take(2, null), names.Take(-1, "d") }
            .ShouldBe(["a", "A", "b", "b", "c", string.Empty, "d"]);
    }

    /// <summary>Two names of bytes that are no UTF-8 read alike here and are two to the engine, so neither is refused.</summary>
    [Test]
    public void Take_TwoNamesThatOnlyReadAlike_AreBothTaken()
    {
        StringTableNames names = new(4);
        names.Take(0, "\uFFFD.wav");
        names.Take(1, "\uFFFD.wav");
        names.Take(2, "after.wav");

        names.Take(2, null).ShouldBe("after.wav");
    }

    /// <summary>The route the viewer reads a demo by hands a `dem_stringtables` block's names to the state (B1087).</summary>
    [Test]
    public void MessagesOf_AStringTablesBlock_GivesTheStateItsNames()
    {
        NetDecodeState state = StateWithProtocol(24);
        state.AddStringTable("models", 256);

        DemoStringTables.MessagesOf(SyntheticDemo.StringTables(0, ("models", [("models/a.mdl", null)])), state).ShouldNotBeNull();

        state.StringTableEntryNames(0).Take(0, null).ShouldBe("models/a.mdl");
    }

    [Test]
    public void Update_WithABodyTooShortForItsEntries_ReportsWhyRatherThanThrowing()
    {
        // The body claims more entries than its bits can hold. The outer stream is still
        // intact - the length prefix already moved past it - so this is reported, not thrown.
        BitWriter writer = new BitWriter().Message(NetMessageType.UpdateStringTable);
        writer.Write(0, 5)
            .Write(1, 1)      // an explicit count follows
            .Write(50, 16)    // fifty entries...
            .Write(8, 20)     // ...in eight bits
            .Write(0xFF, 8);

        NetDecodeState state = new();
        state.AddStringTable("userinfo", 256);

        UpdateStringTableMessage message = NetMessageReader.Read(writer.Build(), state)
            .Messages[0].ShouldBeOfType<UpdateStringTableMessage>();

        message.IsDecoded.ShouldBeFalse();
        message.UndecodedReason.ShouldNotBeNull().ShouldContain("entry decode failed");
    }

    [Test]
    public void Update_WithoutItsTable_IsReportedRatherThanGuessed()
    {
        BitWriter writer = new BitWriter().Message(NetMessageType.UpdateStringTable);
        writer.Write(9, 5)      // a table id never created
            .Write(0, 1)        // single entry
            .Write(8, 20)       // length
            .Write(0, 8);

        UpdateStringTableMessage message = NetMessageReader.Read(writer.Build())
            .Messages[0].ShouldBeOfType<UpdateStringTableMessage>();

        message.TableId.ShouldBe(9);
        message.IsDecoded.ShouldBeFalse();
        message.Entries.ShouldBeEmpty();
        message.UndecodedReason.ShouldNotBeNull().ShouldContain("not been seen");
    }

    [Test]
    public void StringTableCapacity_KnownAndUnknownIds_IsRememberedPerTableAndZeroOtherwise()
    {
        NetDecodeState state = new();
        state.AddStringTable("userinfo", 128);
        state.AddStringTable("modelprecache", 2048);

        state.StringTableCapacity(0).ShouldBe(128);
        state.StringTableCapacity(1).ShouldBe(2048);
        state.StringTableCapacity(2).ShouldBe(0);
        state.StringTableCapacity(-1).ShouldBe(0);
    }
}
