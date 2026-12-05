using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Tests.Net;

/// <summary><c>DemoStringTables.Read</c> — the <c>dem_stringtables</c> block (B452).</summary>
public sealed class DemoStringTablesTests
{
    [Test]
    public void Read_TwoTablesWithUserDataAndClientEntries_ReturnsEachServerEntry()
    {
        IReadOnlyList<DemoStringTable> tables = DemoStringTables.Read(Block());

        tables.Count.ShouldBe(2);

        tables[0].Name.ShouldBe("downloadables");
        tables[0].Entries.Count.ShouldBe(1);
        tables[0].Entries[0].Text.ShouldBe("a");
        tables[0].Entries[0].UserData.ShouldBeEmpty();

        // The second table follows the first table's client-side entries, so its values prove those
        // were read past at the right widths.
        tables[1].Name.ShouldBe("instancebaseline");
        tables[1].Entries.Count.ShouldBe(2);
        tables[1].Entries[0].Text.ShouldBe("247");
        tables[1].Entries[0].UserData.ShouldBe([0xAB, 0xCD, 0xEF]);
        tables[1].Entries[1].Index.ShouldBe(1);
        tables[1].Entries[1].Text.ShouldBe("48");
        tables[1].Entries[1].UserData.ShouldBe([0x12]);
    }

    [Test]
    public void AsCreates_TwoTables_AreCreatesNamingEachTablesEntries()
    {
        // **The block feeds the same consumers a create does** — the engine rebuilds every table
        // from it, so each one is handed on as the message that would have built it.
        IReadOnlyList<CreateStringTableMessage> creates = DemoStringTables.AsCreates(Block());

        creates.Count.ShouldBe(2);
        creates[1].Name.ShouldBe("instancebaseline");
        creates[1].Entries[1].Text.ShouldBe("48");
        creates[1].IsDecoded.ShouldBeTrue();
    }

    /// <summary>A block written at the layout the reader documents.</summary>
    internal static byte[] Block(params (string Name, (string Text, byte[]? Data)[] Entries)[] tables) =>
        SyntheticDemo.StringTablesBlock(tables);

    private static byte[] Block()
    {
        BitWriter writer = new();
        writer.Write(2, 8);

        writer.WriteString("downloadables");
        SyntheticDemo.StringTablesEntries(writer, [("a", null)]);
        writer.WriteBit(true);
        SyntheticDemo.StringTablesEntries(writer, [("client", [0x77, 0x88])]);

        writer.WriteString("instancebaseline");
        SyntheticDemo.StringTablesEntries(writer, [("247", [0xAB, 0xCD, 0xEF]), ("48", [0x12])]);
        writer.WriteBit(false);

        return writer.Build();
    }
}
