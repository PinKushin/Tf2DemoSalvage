using System;
using System.IO;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// A file somebody put in the game's folder that is too large to read is an unreadable one, and nothing of it is read (B1046). The large files are
/// lengths set and never written, so none costs its size in time.
/// </summary>
public sealed class FileLimitsTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void CreateFolder() => _folder = Directory.CreateTempSubdirectory("tf2ds-limits-").FullName;

    [TearDown]
    public void DeleteFolder() => Directory.Delete(_folder, recursive: true);

    [Test]
    public void ReadAllBytes_AtTheLimitAndPastIt_IsReadAndRefused()
    {
        string file = Path.Combine(_folder, "x");
        File.WriteAllBytes(file, [1, 2, 3]);

        FileLimits.ReadAllBytes(file, 3).ShouldBe([1, 2, 3]);
        Should.Throw<InvalidDataException>(() => FileLimits.ReadAllBytes(file, 2)).Message.ShouldContain("3 bytes");
    }

    /// <summary>UTF-8 without a mark, and what a mark says with one, as `File.ReadAllText` has it.</summary>
    [Test]
    public void ReadAllText_WithAMarkAndWithout_IsTheText()
    {
        string file = Path.Combine(_folder, "x");

        foreach (Encoding encoding in new Encoding[] { new UTF8Encoding(false), new UTF8Encoding(true), Encoding.Unicode })
        {
            File.WriteAllText(file, "a é\n", encoding);
            FileLimits.ReadAllText(file).ShouldBe("a é\n");
        }
    }

    /// <summary>An archive in one file has its data behind the tree, which can be past what an array holds: the tree and what is asked for are read, and no more.</summary>
    [Test]
    public void Open_AnArchiveWithItsDataInIt_ReadsItsTreeAndItsFilesAlone()
    {
        const int InTheDirectoryFile = 0x7FFF;
        string path = Path.Combine(_folder, "big.vpk");
        byte[] tree = VpkFixture.Build(new VpkFile("vtf", "materials", "one", InTheDirectoryFile, 1u, 4u, []));
        Sized(path, [.. tree, 9, 5, 6, 7, 8], 16_000_000);
        long before = GC.GetAllocatedBytesForCurrentThread();

        VpkArchive.Open(path).ReadFile("materials/one.vtf").ShouldBe([5, 6, 7, 8]);

        (GC.GetAllocatedBytesForCurrentThread() - before).ShouldBeLessThan(1_000_000);
    }

    [TestCase(FileLimits.ArchiveTree, false)]
    [TestCase(FileLimits.ArchiveTree + 1, true)]
    public void Open_ATreePastItsLimit_IsRefused(int treeBytes, bool refused)
    {
        string path = Path.Combine(_folder, "tree.vpk");
        byte[] vpk = VpkFixture.Build();
        BitConverter.GetBytes(treeBytes).CopyTo(vpk, 8);

        if (refused)
        {
            File.WriteAllBytes(path, vpk);
            string said = Should.Throw<InvalidDataException>(() => VpkArchive.Open(path)).Message;
            said.ShouldContain("no more than");
            said.ShouldContain("the list of files in", Case.Sensitive, "the size is the list's, and the file has its own");
            return;
        }

        Sized(path, vpk, 28L + treeBytes);

        VpkArchive.Open(path).Count.ShouldBe(0, "the control: a tree of the limit's size, empty");
    }

    /// <summary>What is no archive, or ends inside its header or tree, is said to be so and not too large.</summary>
    [TestCase(0)]
    [TestCase(11)]
    [TestCase(20)]
    [TestCase(40)]
    public void Open_AFileCutShort_IsRefused(int bytes)
    {
        string path = Path.Combine(_folder, "cut.vpk");
        File.WriteAllBytes(path, [.. VpkFixture.Build(new VpkFile("vmt", "materials", "one", 1, 0u, 4u, [])).Take(bytes)]);

        Should.Throw<InvalidDataException>(() => VpkArchive.Open(path)).Message.ShouldNotContain("no more than");
    }

    /// <summary>A loose file past the limit is passed over for the next place, like any other that cannot be read.</summary>
    [Test]
    public void Read_ALooseFilePastTheLimit_IsPassedOverForTheNextPlace()
    {
        string own = Directory.CreateDirectory(Path.Combine(_folder, "own")).FullName;
        string game = Directory.CreateDirectory(Path.Combine(_folder, "tf")).FullName;
        Sized(Path.Combine(own, "loose.txt"), [1, 2], FileLimits.GameFile + 1L);
        File.WriteAllBytes(Path.Combine(game, "loose.txt"), Encoding.ASCII.GetBytes("next"));

        // Its length alone: a failure would print every byte.
        GameArchives.Open(game).WithOwnCustom(own).Read("loose.txt").ShouldNotBeNull().Length.ShouldBe(4);
    }

    /// <summary>A packed file past the limit is refused whole, and its first bytes can still be read.</summary>
    [Test]
    public void ReadFile_APackedFilePastTheLimit_IsRefused()
    {
        const long TooLong = FileLimits.GameFile + 1L;
        string packed = Path.Combine(_folder, "pak_dir.vpk");
        File.WriteAllBytes(packed, VpkFixture.Build(new VpkFile("txt", " ", "packed", 1, 0u, (uint)TooLong, [])));
        Sized(Path.Combine(_folder, "pak_001.vpk"), [3, 4], TooLong);
        VpkArchive archive = VpkArchive.Open(packed);

        archive.ReadHead("packed.txt", 2, out long length).ShouldBe([3, 4], "the control: its head");
        length.ShouldBe(TooLong);
        Should.Throw<InvalidDataException>(() => archive.ReadHead("packed.txt", int.MaxValue, out length)).Message.ShouldContain("no more than");
        length.ShouldBe(0, "nothing of it was read");
    }

    /// <summary>Its pakfile is listed before a map is read, and an LZMA one is read whole for that.</summary>
    [Test]
    public void ReadDirectory_AMapPastTheLimit_IsRefused()
    {
        string map = Path.Combine(_folder, "big.bsp");
        File.WriteAllBytes(map, [1, 2, 3]);

        Should.Throw<InvalidDataException>(() => PakFile.ReadDirectory(map, most: 2)).Message.ShouldContain("no more than");
    }

    [Test]
    public void Read_AGameinfoPastTheLimit_IsAsNone()
    {
        string file = Path.Combine(_folder, "gameinfo.txt");
        byte[] text = Encoding.ASCII.GetBytes("\"GameInfo\" { FileSystem { SearchPaths { mod |gameinfo_path|. } } }\n");
        File.WriteAllBytes(file, text);
        GameSearchPath.Read(_folder).ShouldNotBeEmpty("the control");

        Sized(file, text, FileLimits.Text + 1L);

        GameSearchPath.Read(_folder).ShouldBeEmpty();
    }

    /// <summary>A file of a length with something at its start. Nothing is written behind it: Windows would fill all that is before with zeros.</summary>
    private static void Sized(string path, byte[] start, long length)
    {
        using FileStream file = File.Create(path);
        file.Write(start);
        file.SetLength(length);
    }
}
