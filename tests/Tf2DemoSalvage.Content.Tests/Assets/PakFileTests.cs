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

    [Test]
    public void Read_ADeflatedEntry_IsDecompressed()
    {
        // Deliberately compressible and long enough that deflate actually shrinks it - a fixture
        // that stayed stored would leave this path untested while passing.
        byte[] content = Encoding.UTF8.GetBytes(new string('a', 4096));
        byte[] zip = Zip(CompressionLevel.Optimal, ("materials/custom/b.vmt", content));

        PakFile.Read(zip).ReadFile("materials/custom/b.vmt").ShouldBe(content);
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
    public void ReadFile_IsCaseInsensitive()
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
