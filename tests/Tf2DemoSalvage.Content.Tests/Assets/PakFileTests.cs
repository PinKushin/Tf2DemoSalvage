using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// Reading the zip a map carries inside itself.
/// </summary>
/// <remarks>
/// Stored and deflated entries are built here with <see cref="ZipArchive"/>, which is the honest
/// oracle for those two: if this reader disagrees with the framework about a zip the framework
/// wrote, this reader is wrong.
///
/// **The LZMA case cannot be built that way**, because .NET refuses to write it as much as to read
/// it. That path is covered by the integration test against a real map, where <c>cp_process_final</c>
/// carries 3,413 LZMA-compressed entries.
/// </remarks>
public sealed class PakFileTests
{
    [Test]
    public void Read_EmptyBytes_HoldsNothing()
    {
        // A map with no custom content has an empty pakfile lump, which is normal.
        PakFile.Read(ReadOnlyMemory<byte>.Empty).Count.ShouldBe(0);
    }

    [Test]
    public void Read_AStoredEntry_ComesBackByteForByte()
    {
        byte[] content = Encoding.UTF8.GetBytes("\"LightMappedGeneric\" { }");
        byte[] zip = Zip(CompressionLevel.NoCompression, ("materials/custom/a.vmt", content));

        PakFile pak = PakFile.Read(zip);

        pak.Count.ShouldBe(1);
        pak.ReadFile("materials/custom/a.vmt").ShouldBe(content);
    }

    /// <summary>`V_RemoveDotSlashes` on an open: a panel's picture is asked for as `vgui/../hud/x` (B1350). One that climbs out finds nothing.</summary>
    [TestCase("materials/vgui/../hud/a.vmt", true)]
    [TestCase("materials\\vgui\\..\\hud\\a.vmt", true)]
    [TestCase("../materials/hud/a.vmt", false)]
    public void ReadFile_APathWithDots_IsFoundWhereItLeads(string path, bool found)
    {
        byte[] content = [1, 2, 3];
        PakFile pak = PakFile.Read(Zip(CompressionLevel.NoCompression, ("materials/hud/a.vmt", content)));

        pak.ReadFile(path).ShouldBe(found ? content : null);
        pak.Contains(path).ShouldBe(found);
    }

    [Test]
    public void Read_ADeflatedEntry_IsDecompressed()
    {
        // Deliberately compressible and long enough that deflate actually shrinks it - a fixture
        // that stayed stored would leave this path untested while passing.
        byte[] content = Encoding.UTF8.GetBytes(new string('a', 4096));
        byte[] zip = Zip(CompressionLevel.Optimal, ("materials/custom/b.vmt", content));

        PakFile.Read(zip).ReadFile("materials/custom/b.vmt").ShouldBe(content);
    }

    /// <remarks>A map is a stranger's file (D32): an entry that unpacks to more than it says would fill the memory past the limit asked of what it says.</remarks>
    [TestCase(CompressionLevel.Optimal, 4095)]
    [TestCase(CompressionLevel.Optimal, 4097)]
    [TestCase(CompressionLevel.NoCompression, 1)]
    public void ReadFile_AnEntryOfAnotherSizeThanItDeclares_IsRefused(CompressionLevel level, int declared)
    {
        byte[] zip = Zip(level, ("materials/custom/b.vmt", Encoding.UTF8.GetBytes(new string('a', 4096))));
        int directory = zip.AsSpan().LastIndexOf("PK\u0001\u0002"u8);
        BinaryPrimitives.WriteInt32LittleEndian(zip.AsSpan(directory + 24), declared);

        Should.Throw<InvalidDataException>(() => PakFile.Read(zip).ReadFile("materials/custom/b.vmt"));
    }

    /// <remarks>Deflate makes at most 1,032 bytes of one: a hundred million is refused before there is room made for it (B1045).</remarks>
    [Test]
    public void ReadFile_AFewBytesThatDeclareAHundredMillion_IsRefusedWithoutRoomForThem()
    {
        byte[] zip = Zip(CompressionLevel.Optimal, ("materials/custom/b.vmt", Encoding.UTF8.GetBytes(new string('a', 4096))));
        BinaryPrimitives.WriteInt32LittleEndian(zip.AsSpan(zip.AsSpan().LastIndexOf("PK\u0001\u0002"u8) + 24), 100_000_000);
        PakFile pak = PakFile.Read(zip);
        long before = GC.GetAllocatedBytesForCurrentThread();

        Should.Throw<InvalidDataException>(() => pak.ReadFile("materials/custom/b.vmt"));

        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(1_000_000);
    }

    /// <remarks>46 more than a start next to the largest int is a negative number, which was less than any length (B1046).</remarks>
    [TestCase(int.MaxValue - 10)]
    [TestCase(int.MaxValue)]
    [TestCase(-1)]
    public void Read_ADirectorySaidToStartPastTheZip_HoldsNothing(int start)
    {
        const string Name = "materials/custom/b.vmt";
        byte[] zip = Zip(CompressionLevel.NoCompression, (Name, "x"u8.ToArray()));
        PakFile.Read(zip).Contains(Name).ShouldBeTrue("the control");
        BinaryPrimitives.WriteInt32LittleEndian(zip.AsSpan(zip.AsSpan().LastIndexOf("PK\u0005\u0006"u8) + 16), start);

        PakFile.Read(zip).Contains(Name).ShouldBeFalse();
    }

    [Test]
    public void Read_SeveralEntries_FindsEachOne()
    {
        // A control against a reader that returns the first entry regardless of the path asked for.
        byte[] first = Encoding.UTF8.GetBytes("first");
        byte[] second = Encoding.UTF8.GetBytes("second");

        byte[] zip = Zip(
            CompressionLevel.NoCompression,
            ("materials/one.vmt", first),
            ("materials/two.vmt", second));

        PakFile pak = PakFile.Read(zip);

        pak.ReadFile("materials/one.vmt").ShouldBe(first);
        pak.ReadFile("materials/two.vmt").ShouldBe(second);
    }

    [Test]
    public void ReadFile_ANameInAnotherCase_FindsTheEntry()
    {
        byte[] zip = Zip(CompressionLevel.NoCompression, ("Materials/Custom/A.vmt", [1, 2, 3]));

        PakFile.Read(zip).ReadFile("materials/custom/a.vmt").ShouldNotBeNull();
    }

    [Test]
    public void ReadFile_AMissingPath_ReturnsNull()
    {
        byte[] zip = Zip(CompressionLevel.NoCompression, ("materials/one.vmt", [1]));

        PakFile.Read(zip).ReadFile("materials/absent.vmt").ShouldBeNull();
    }

    [Test]
    public void Read_BytesThatAreNotAZip_HoldNothingRatherThanThrowing()
    {
        // A map whose pakfile lump is empty or damaged still has geometry worth drawing.
        byte[] rubbish = new byte[512];
        Random.Shared.NextBytes(rubbish);

        Should.NotThrow(() => PakFile.Read(rubbish));
    }

    /// <summary>
    /// **A map's pakfile listed from its file reads as the whole lump does** (B873 part 2): every path, and each entry's
    /// bytes, stored or deflated — through the central directory alone, which is smaller than the lump. The control is
    /// the whole-lump reader over the same zip.
    /// </summary>
    [Test]
    public void ReadDirectory_AMapsPakfile_ListsAndReadsEveryEntryAsTheWholeLumpDoes()
    {
        byte[] model = Encoding.UTF8.GetBytes(new string('m', 4096));
        byte[] material = Encoding.UTF8.GetBytes("\"UnlitGeneric\" { }");
        byte[] zip = Zip(CompressionLevel.Optimal, ("models/props/a.mdl", model), ("materials/b.vmt", material));
        string map = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".bsp");

        File.WriteAllBytes(map, MapWithPakfile(zip));

        try
        {
            PakFile listed = PakFile.ReadDirectory(map);

            listed.Paths.Order().ShouldBe(PakFile.Read(zip).Paths.Order());
            listed.ReadFile("models/props/a.mdl").ShouldBe(model);
            listed.ReadFile("materials/b.vmt").ShouldBe(material);
            listed.DirectoryBytes.ShouldBeInRange(1, zip.Length - 1);
            listed.LumpBytes.ShouldBe(zip.Length);
            listed.ReadWhole.ShouldBeFalse("the control: a zip lump is read by its directory");
        }
        finally
        {
            File.Delete(map);
        }
    }

    /// <summary>**A map with an empty pakfile lump lists nothing**, which is most of Valve's own maps' answer.</summary>
    [Test]
    public void ReadDirectory_AMapWithNoPakfile_HoldsNothing()
    {
        string map = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".bsp");

        File.WriteAllBytes(map, MapWithPakfile([]));

        try
        {
            PakFile.ReadDirectory(map).Count.ShouldBe(0);
        }
        finally
        {
            File.Delete(map);
        }
    }

    /// <summary>
    /// **An LZMA-compressed lump is read whole and decompressed** (B873 review 2, item 10): its directory cannot be reached
    /// without the decompression. The lump is liblzma's, made by `zipfile` and `lzma.compress( FORMAT_ALONE )` in Python
    /// with the 8-byte size dropped for Valve's 4+4 header — an encoder this project did not write, as `LzmaTests`' are.
    /// </summary>
    [Test]
    public void ReadDirectory_AnLzmaLump_ListsAndReadsItsZip()
    {
        string map = WriteMap(Convert.FromHexString(LzmaPakfile));

        try
        {
            PakFile listed = PakFile.ReadDirectory(map);

            listed.Paths.Single().ShouldBe("models/props/lzma.mdl", StringCompareShould.IgnoreCase);
            listed.ReadFile("models/props/lzma.mdl").ShouldBe(Encoding.ASCII.GetBytes("packed in an LZMA lump"));
            listed.Rejected.ShouldBeNull();

            // The census's control (B873 review 3, item 15): the instrument that counts LZMA lumps fires on one.
            listed.ReadWhole.ShouldBeTrue("an LZMA lump is read whole");
        }
        finally
        {
            File.Delete(map);
        }
    }

    /// <summary>
    /// **A directory that does not fit says why** (B873 review 2, item 10): a lump with no end record, one whose directory
    /// runs past the lump, and one whose count claims more entries than its bytes hold are each <see cref="PakFile.Rejected"/>
    /// with the reason, never an empty listing that reads as "packs nothing". The control is the same zip intact.
    /// </summary>
    [Test]
    public void ReadDirectory_ADirectoryThatDoesNotFit_IsRejectedWithItsReason()
    {
        byte[] zip = Zip(CompressionLevel.NoCompression, ("models/a.mdl", [1, 2, 3]), ("models/b.mdl", [4]));
        int end = zip.Length - 22;

        byte[] noEnd = new byte[64];
        byte[] pastTheLump = (byte[])zip.Clone();
        BinaryPrimitives.WriteUInt32LittleEndian(pastTheLump.AsSpan(end + 16), (uint)zip.Length);
        byte[] overCounted = (byte[])zip.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(overCounted.AsSpan(end + 10), 3);

        Listed(zip).Rejected.ShouldBeNull("the control");
        Listed(zip).Count.ShouldBe(2);
        Listed(noEnd).Rejected.ShouldNotBeNull().ShouldContain("no end-of-central-directory record");
        Listed(pastTheLump).Rejected.ShouldNotBeNull().ShouldContain("claims");
        Listed(pastTheLump).Count.ShouldBe(0);

        PakFile truncated = Listed(overCounted);

        truncated.Rejected.ShouldNotBeNull().ShouldContain("names 3 entries");
        truncated.Count.ShouldBe(2, "the two that are there are still listed");
    }

    private static PakFile Listed(byte[] zip)
    {
        string map = WriteMap(zip);

        try
        {
            return PakFile.ReadDirectory(map);
        }
        finally
        {
            File.Delete(map);
        }
    }

    private static string WriteMap(byte[] pakfile)
    {
        string map = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName() + ".bsp");

        File.WriteAllBytes(map, MapWithPakfile(pakfile));

        return map;
    }

    /// <summary>A Valve LZMA lump of a stored zip holding `models/props/lzma.mdl`, "packed in an LZMA lump".</summary>
    private const string LzmaPakfile =
        "4C5A4D41A2000000690000005D00000100002812BC602897D5724B4024949539FC428DF1BA6FCC214433FF8BFC7EA17B9C08F5C0E64E18AF33" +
        "05B64F8E1EE6F4E215AC6A1F779D99520758D1062D2384FB88C30DDFF084D73A1CE67574DEB8DEAA0B49DF414E94649FB9158CA841F21E5185" +
        "54BCFFFF22228000";

    /// <summary>A version-20 BSP whose only lump is the pakfile, lump 40, right after the header.</summary>
    private static byte[] MapWithPakfile(byte[] zip)
    {
        byte[] file = new byte[BspHeader.SizeBytes + zip.Length];

        "VBSP"u8.CopyTo(file);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(4), 20);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8 + (PakFile.LumpIndex * 16)), BspHeader.SizeBytes);
        BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(8 + (PakFile.LumpIndex * 16) + 4), zip.Length);
        zip.CopyTo(file, BspHeader.SizeBytes);

        return file;
    }

    private static byte[] Zip(CompressionLevel level, params (string Name, byte[] Content)[] files)
    {
        using MemoryStream buffer = new();

        using (ZipArchive archive = new(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] content) in files)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name, level);
                using Stream stream = entry.Open();
                stream.Write(content);
            }
        }

        return buffer.ToArray();
    }
}
