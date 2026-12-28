using System;
using System.IO;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>What is remembered of a map file's version, and when it is read again (B894).</summary>
public sealed class MapHashesTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void CreateFolder() =>
        _folder = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tf2salvage-tests", Path.GetRandomFileName())).FullName;

    [TearDown]
    public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

    /// <remarks>
    /// **A file unchanged by length and write time is not read again**, by this run or the next: its bytes are swapped behind
    /// its back here, which only a second reading could see. A new write time is the control, and it is read.
    /// </remarks>
    [Test]
    public void IsAnotherVersion_AFileHashedBefore_IsReadAgainOnlyWhenItChanged()
    {
        string path = Path.Combine(_folder, "cp_x.bsp");
        byte[] first = MapDownloaderTests.FakeBsp(4096, seed: 1);
        byte[] second = MapDownloaderTests.FakeBsp(4096, seed: 2);
        DateTime written = new(2026, 12, 24, 0, 0, 0, DateTimeKind.Utc);
        Write(first, written);

        new MapHashes(_folder).IsAnotherVersion(path, Md5(first)).ShouldBeFalse();

        Write(second, written);
        new MapHashes(_folder).IsAnotherVersion(path, Md5(first)).ShouldBeFalse("a new run remembers it");

        Write(second, written.AddSeconds(1));
        new MapHashes(_folder).IsAnotherVersion(path, Md5(first)).ShouldBeTrue();
        new MapHashes(_folder).IsAnotherVersion(path, Md5(second)).ShouldBeFalse();

        void Write(byte[] bytes, DateTime at)
        {
            File.WriteAllBytes(path, bytes);
            File.SetLastWriteTimeUtc(path, at);
        }
    }

    [Test]
    public void IsAnotherVersion_WithADamagedList_HashesTheFile()
    {
        string path = Path.Combine(_folder, "cp_x.bsp");
        byte[] map = MapDownloaderTests.FakeBsp(4096, seed: 1);
        File.WriteAllBytes(path, map);
        File.WriteAllText(Path.Combine(_folder, "map-hashes.txt"), "\n0\nnot a hash at all\nZZZZZZZZ 00 4096 1 " + path);

        new MapHashes(_folder).IsAnotherVersion(path, Md5(map)).ShouldBeFalse();
    }

    [Test]
    public void IsAnotherVersion_AFileThatIsNoMap_IsNotTheRecordedOne()
    {
        string path = Path.Combine(_folder, "cp_x.bsp");
        File.WriteAllBytes(path, [0x42, 0x41, 0x44]);

        new MapHashes(_folder).IsAnotherVersion(path, new byte[16]).ShouldBeTrue();
        new MapHashes(_folder).IsAnotherVersion(path, checksum: null).ShouldBeFalse("nothing to compare");
    }

    /// <summary>A map past its limit is not read to be hashed (B1046), so it is not known to be the recorded one, though its lumps are.</summary>
    [Test]
    public void IsAnotherVersion_AMapPastTheLimit_IsNotTheRecordedOne()
    {
        string path = Path.Combine(_folder, "cp_x.bsp");
        byte[] map = MapDownloaderTests.FakeBsp(4096, seed: 1);
        File.WriteAllBytes(path, map);
        new MapHashes(_folder).IsAnotherVersion(path, Md5(map)).ShouldBeFalse("the control");

        using (FileStream file = File.OpenWrite(path))
        {
            file.SetLength(Content.Assets.FileLimits.Map + 1L);
        }

        new MapHashes(_folder).IsAnotherVersion(path, Md5(map)).ShouldBeTrue();
    }

    private static byte[] Md5(byte[] map) => BspMapChecksum.OfMap(map).Md5;
}
