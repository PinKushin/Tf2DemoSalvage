using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A map's color tables as files (B1253): `LoadLookup`, `materialsystem.dll` of 2026-12-16, `0x180003cb0`.</summary>
public sealed class ColorTablesTests
{
    private static byte[] Filled(byte value) => [.. Enumerable.Repeat(value, ColorTable.Bytes)];

    private static ColorTables Tables(string named, Dictionary<string, byte[]> level, Dictionary<string, byte[]> game)
    {
        string text = $"{{\n\"classname\" \"color_correction\"\n\"filename\" \"{named}\"\n}}\n";
        IReadOnlyList<BspEntity> entities = BspEntities.Parse(System.Text.Encoding.ASCII.GetBytes(text));

        return new ColorTables(
            entities, path => level.GetValueOrDefault(path) ?? game.GetValueOrDefault(path), path => game.GetValueOrDefault(path), new RecordingLogger());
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

    /// <remarks>The map's own file shadows the game's, and is found by the name the client says, one case and one slash.</remarks>
    [Test]
    public void Of_AFileTheMapShips_IsTheMaps()
    {
        ColorTables tables = Tables("Scripts\\cave.raw", new() { ["Scripts/cave.raw"] = Filled(7) }, new() { ["Scripts/cave.raw"] = Filled(9), ["scripts/other.raw"] = Filled(3) });

        ColorCorrectionDraw drawn = tables.Of(new SceneColorCorrection(0.25f, [("scripts/cave.raw", 0.5f), ("scripts/other.raw", 0.25f)]));

        drawn.Unchanged.ShouldBe(0.25f);
        drawn.Tables.Select(table => (table.Table.Rgb.Span[0], table.Weight)).ShouldBe([((byte)7, 0.5f), ((byte)3, 0.25f)]);
        tables.Of(SceneColorCorrection.None).Tables.ShouldBeEmpty();
    }

    /// <remarks>`AddLookup` fills the table with the identity before the file is read, and a missing or wrong file only warns.</remarks>
    [Test]
    public void Of_AMissingFile_IsTheIdentityAtItsWeight()
    {
        ColorTables tables = Tables("scripts/gone.raw", [], []);

        (ColorTable table, float weight) = tables.Of(new SceneColorCorrection(0f, [("scripts/gone.raw", 1f)])).Tables.Single();

        table.ShouldBeSameAs(ColorTable.Identity);
        weight.ShouldBe(1f);
    }
}
