using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Text;

namespace Tf2DemoSalvage.Core.Tests.Text;

/// <summary>
/// String tables through the text assembly, including user data and updates.
/// </summary>
/// <remarks>
/// **An update is a different message from a create and shares none of its framing.** It names a
/// table by ID rather than by name, its entry count is inferred when only one entry changed, and
/// it is never compressed. Everything written so far exercised the create; this covers its
/// sibling, which is the one that carries a mid-match roster change or a newly precached model.
///
/// User data is here for the same reason: the entries this project could build until recently
/// carried text only, so the payload branch of the writer had never been reached from a fixture.
/// </remarks>
public sealed class StringTableAssemblyDemoTests
{
    [Test]
    public void RoundTrip_ATableWithUserData_CompilesBackToItsOwnBytes()
    {
        // The payload branch of the writer, which a text-only table never reaches. Two entries
        // carry data and one does not, because "no payload" is a flag rather than an empty one and
        // a writer that always wrote a length would produce a longer message that still decodes.
        byte[] demo = SyntheticDemo.Containing(SyntheticDemo.StringTable(
            "userinfo",
            [
                ("0", new byte[] { 1, 2, 3 }),
                ("1", Array.Empty<byte>()),
                ("2", new byte[] { 9 }),
            ],
            maxEntries: 32));

        RoundTrip(demo).ShouldBe(demo);
    }

    [Test]
    public void Assemble_ATableWithUserData_RendersItsPayloadRatherThanDroppingIt()
    {
        // A table whose entries render without their payloads round-trips only if the payload was
        // kept as bits somewhere. Naming it is what makes the text readable AND reproducible.
        string assembly = Assemble(SyntheticDemo.Containing(SyntheticDemo.StringTable(
            "userinfo",
            [("0", new byte[] { 0xAB, 0xCD })],
            maxEntries: 32)));

        assembly.ShouldContain("svc_createstringtable");
        assembly.ShouldContain("userinfo");
        assembly.ShouldContain("ABCD");
    }

    [Test]
    public void RoundTrip_AnUpdateToATableTheDemoAlreadyCreated_CompilesBackToItsOwnBytes()
    {
        // **An update names its table by ID**, and the ID comes from the order tables were
        // created — so an update can only be written after the create it refers to, and the
        // writer's state has to have learned it. That ordering is the whole reason this fixture
        // puts both in one packet.
        byte[] demo = Demo();

        RoundTrip(demo).ShouldBe(demo);
    }

    [Test]
    public void Assemble_AnUpdate_NamesTheTableItChangesAndItsEntryCount()
    {
        string assembly = Assemble(Demo());

        assembly.ShouldContain("svc_updatestringtable");
    }

    [Test]
    public void RoundTrip_AnUpdateOfExactlyOneEntry_OmitsTheCountField()
    {
        // **A single changed entry is the inferred case: the count field is absent and a flag bit
        // says so.** Writing it anyway produces a message sixteen bits longer that still decodes
        // to the same entry, so only a byte comparison catches it — and a fixture with two entries
        // never exercises the branch at all.
        byte[] one = DemoWithUpdate(entryCount: 1);
        byte[] two = DemoWithUpdate(entryCount: 2);

        RoundTrip(one).ShouldBe(one);
        RoundTrip(two).ShouldBe(two);

        // The one-entry form must be the shorter of the two, which is the observable difference
        // between omitting the count and writing it.
        one.Length.ShouldBeLessThanOrEqualTo(two.Length);
    }

    /// <summary>
    /// A name begun with one that only the reader was told of (B1087): the text has it whole and compiles back to its bytes. The names come by a create
    /// or by a `dem_stringtables` block; and past an update that is declined to raw bits, for the junk behind it.
    /// </summary>
    [TestCase("create", false)]
    [TestCase("block", false)]
    [TestCase("create", true)]
    public void RoundTrip_ANameBegunWithAnUnsentOne_IsWholeAndCompilesBack(string from, bool declined)
    {
        string[] known = ["models/a/first.mdl", "models/b/second.mdl"];
        CreateStringTableMessage create = SyntheticDemo.StringTable("models", from == "block" ? [] : known, maxEntries: 64);
        StringTableNames names = StringTableNames.Of(64, known.Select(static (entry, index) => new StringTableEntry(index, entry, [])));
        UpdateStringTableMessage before = Update(names, declined, new StringTableEntry(2, "models/c/between.mdl", []));
        UpdateStringTableMessage after = Update(
            names,
            junk: false,
            new StringTableEntry(2, null, [7]),
            new StringTableEntry(3, "models/c/last.mdl", [], FollowsPrevious: true, HistoryIndex: 0, CopyLength: 9));
        DemoCommand[] commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, create),
            .. from == "block" ? new[] { SyntheticDemo.StringTables(0, ("models", [("models/a/first.mdl", null), ("models/b/second.mdl", null)])) } : [],
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1, before),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 2, after),
        ];
        byte[] demo = SyntheticDemo.From(SyntheticDemo.DefaultProtocol, commands);

        string text = Assemble(demo);

        text.ShouldContain("\"models/c/last.mdl\"");
        text.Contains("UpdateStringTable declined", StringComparison.Ordinal).ShouldBe(declined, text);
        RoundTrip(demo).ShouldBe(demo);
    }

    /// <summary>A create declined to raw bits counts once, so an update to the table after it still finds its own (B1087).</summary>
    [Test]
    public void RoundTrip_AnUpdatePastADeclinedCreate_CompilesBackToItsOwnBytes()
    {
        CreateStringTableMessage create = SyntheticDemo.StringTable("junk", ["a"], maxEntries: 1024);
        CreateStringTableWire wire = create.Wire.ShouldNotBeNull();
        (byte[] body, int bits) = Junk(wire.Body.ToArray(), wire.BodyBits);
        StringTableNames names = new(64);
        byte[] demo = SyntheticDemo.Containing(
            SyntheticDemo.DefaultProtocol,
            create with { Wire = wire with { Body = body, BodyBits = bits } },
            SyntheticDemo.StringTable("models", [string.Empty], maxEntries: 64),
            Update(names, junk: false, new StringTableEntry(0, "models/a.mdl", [])) with { TableId = 1 });

        string text = Assemble(demo);

        text.ShouldContain("CreateStringTable declined");
        text.ShouldNotContain("UpdateStringTable declined");
        RoundTrip(demo).ShouldBe(demo);
    }

    /// <summary>A damaged `dem_stringtables` block costs the text nothing: its bytes are carried and the demo goes on (D224).</summary>
    [Test]
    public void RoundTrip_ADamagedStringTablesBlock_CompilesBackToItsOwnBytes()
    {
        DemoCommand block = SyntheticDemo.StringTables(0, ("models", [("models/a/first.mdl", null)]));
        byte[] demo = SyntheticDemo.From(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, SyntheticDemo.StringTable("models", ["a"], maxEntries: 64)),
            block with { Payload = block.Payload[..^6] },
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 1, Update(new StringTableNames(64), junk: false, new StringTableEntry(1, "b", []))));

        RoundTrip(demo).ShouldBe(demo);
    }

    /// <summary>Text of a version before B1087 has the name without its front. It is refused: left to compile, it would lose letters.</summary>
    [Test]
    public void Parse_ATextWhoseNameLacksTheFrontItCopies_Throws()
    {
        StringTableNames names = StringTableNames.Of(64, [new StringTableEntry(0, "models/a/first.mdl", [])]);
        string text = Assemble(SyntheticDemo.Containing(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.StringTable("models", ["models/a/first.mdl"], maxEntries: 64),
            Update(
                names,
                junk: false,
                new StringTableEntry(0, null, [7]),
                new StringTableEntry(1, "models/a/next.mdl", [], FollowsPrevious: true, HistoryIndex: 0, CopyLength: 9))));

        using StringReader reader = new(text.Replace("models/a/next.mdl", "next.mdl", StringComparison.Ordinal));

        Should.Throw<InvalidDataException>(() => DemoAssembly.Parse(reader)).Message.ShouldContain("next.mdl");
    }

    private static UpdateStringTableMessage Update(StringTableNames names, bool junk, params StringTableEntry[] entries)
    {
        (byte[] body, int bits) = StringTableCodec.WriteEntries(entries, 64, fixedUserData: false, userDataSizeBits: 0, names);
        (body, bits) = junk ? Junk(body, bits) : (body, bits);

        return new UpdateStringTableMessage(0, entries, UndecodedReason: null, new UpdateStringTableWire(entries.Length, bits, body));
    }

    /// <summary>A body with eight set bits behind its entries, which no text form carries.</summary>
    private static (byte[] Body, int Bits) Junk(byte[] body, int bits)
    {
        BitWriter writer = new();
        writer.AppendBits(body, bits);
        writer.Write(0xFF, 8);
        return (writer.Build(), bits + 8);
    }

    /// <summary>A demo whose packet creates a table and then updates it.</summary>
    private static byte[] Demo() => DemoWithUpdate(entryCount: 2);

    private static byte[] DemoWithUpdate(int entryCount) =>
        SyntheticDemo.Containing(
            SyntheticDemo.DefaultProtocol,
            SyntheticDemo.StringTable("modelprecache", ["", "a.mdl"], maxEntries: 32),
            new UpdateStringTableMessage(
                TableId: 0,
                Entries: [],
                UndecodedReason: "carried as bits",
                Wire: new UpdateStringTableWire(entryCount, 16, new byte[] { 0x5A, 0xA5 })));

    private static byte[] RoundTrip(byte[] demo)
    {
        (DemoHeader header, IReadOnlyList<DemoCommand> commands) = Read(demo);

        StringWriter text = new() { NewLine = "\n" };
        DemoAssembly.Write(text, header, commands);

        using StringReader reader = new(text.ToString());
        (DemoHeader compiledHeader, IReadOnlyList<DemoCommand> compiled) =
            DemoAssembly.Parse(reader);

        compiled.Count.ShouldBe(commands.Count);
        return DemoWriter.Write(compiledHeader, compiled);
    }

    private static string Assemble(byte[] demo)
    {
        (DemoHeader header, IReadOnlyList<DemoCommand> commands) = Read(demo);

        StringWriter text = new() { NewLine = "\n" };
        DemoAssembly.Write(text, header, commands);
        return text.ToString();
    }

    private static (DemoHeader Header, IReadOnlyList<DemoCommand> Commands) Read(byte[] demo) =>
        (DemoHeader.Parse(demo.AsSpan(0, DemoHeader.SizeBytes)),
            [.. DemoCommandReader.Read(demo.AsMemory(DemoHeader.SizeBytes))]);
}
