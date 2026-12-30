using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A map's color tables as files (B1253): `LoadLookup`, `materialsystem.dll` of 2026-12-16, `0x180003cb0`.</summary>
public sealed class ColorTablesTests
{
    private static byte[] Filled(byte value) => [.. Enumerable.Repeat(value, ColorTable.Bytes)];

    private static ColorTables Tables(string named, Dictionary<string, byte[]> level, List<string>? asked = null)
    {
        string text = $"{{\n\"classname\" \"color_correction\"\n\"filename\" \"{named}\"\n}}\n";
        IReadOnlyList<BspEntity> entities = BspEntities.Parse(System.Text.Encoding.ASCII.GetBytes(text));

        return new ColorTables(entities, Read, new RecordingLogger());

        byte[]? Read(string path)
        {
            asked?.Add(path);
            return level.GetValueOrDefault(path);
        }
    }

    /// <remarks>Red runs fastest and blue slowest; the five bits of an entry are widened to eight, so the last is 255 (`0x1800046e0`).</remarks>
    [Test]
    public void Identity_EachEntry_IsItsOwnColor()
    {
        System.ReadOnlySpan<byte> rgb = ColorTable.Identity.Rgb.Span;
        int at = ((((3 * 32) + 2) * 32) + 1) * 3;

        (rgb[at], rgb[at + 1], rgb[at + 2]).ShouldBe(((byte)8, (byte)16, (byte)24));
        (rgb[^3], rgb[^2], rgb[^1]).ShouldBe(((byte)255, (byte)255, (byte)255));
    }

    [TestCase(ColorTable.Bytes, true)]
    [TestCase(ColorTable.Bytes - 1, false)]
    [TestCase(ColorTable.Bytes + 1, false)]
    public void Read_AFile_IsATableOnlyAtItsExactSize(int bytes, bool read) => (ColorTable.Read(new byte[bytes]) is not null).ShouldBe(read);

    /// <remarks>
    /// The map's own table is read as the map is, and found by the name the client says, whatever its case. One no entity of the map names is
    /// read of the same files when it is first drawn, once.
    /// </remarks>
    [Test]
    public void Of_ATableOfTheMapAndAnother_ReadsEachOnceFromTheLevel()
    {
        List<string> asked = [];
        ColorTables tables = Tables("Scripts\\cave.raw", new() { ["Scripts/cave.raw"] = Filled(7), ["scripts/other.raw"] = Filled(3) }, asked);
        asked.ShouldBe(["Scripts/cave.raw"]);

        ColorCorrectionDraw drawn = tables.Of(new SceneColorCorrection(0.25f, [("scripts/cave.raw", 0.5f), ("scripts/other.raw", 0.25f)]));
        _ = tables.Of(new SceneColorCorrection(0.5f, [("scripts/other.raw", 0.5f)]));
        asked.ShouldBe(["Scripts/cave.raw", "scripts/other.raw"]);

        drawn.Unchanged.ShouldBe(0.25f);
        drawn.Tables.Select(table => (table.Table.Rgb.Span[0], table.Weight)).ShouldBe([((byte)7, 0.5f), ((byte)3, 0.25f)]);
        tables.Of(SceneColorCorrection.None).Tables.ShouldBeEmpty();
    }

    /// <remarks>`AddLookup` fills the table with the identity before the file is read, and a missing or wrong file only warns.</remarks>
    [Test]
    public void Of_AMissingFile_IsTheIdentityAtItsWeight()
    {
        ColorTables tables = Tables("scripts/gone.raw", []);

        (ColorTable table, float weight) = tables.Of(new SceneColorCorrection(0f, [("scripts/gone.raw", 1f)])).Tables.Single();

        table.ShouldBeSameAs(ColorTable.Identity);
        weight.ShouldBe(1f);
    }
}
