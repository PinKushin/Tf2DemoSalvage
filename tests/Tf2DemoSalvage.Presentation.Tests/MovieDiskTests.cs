using System;
using System.IO;
using System.Linq;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>What a movie takes and what its disk has (D300 step 1).</summary>
public sealed class MovieDiskTests
{
    /// <summary>What other programs may write between two askings.</summary>
    private const double Meanwhile = 20e9;

    [Test]
    public void Free_OfAFolderNotMadeYet_IsItsDisks()
    {
        string folder = Path.Combine(Path.GetTempPath(), $"not-made-{Guid.NewGuid():N}", "movies");

        ((double)MovieDisk.Free(folder).ShouldNotBeNull()).ShouldBe(new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace, Meanwhile);
    }

    /// <remarks>This machine's own share of its disk, which only its administrators can open.</remarks>
    [Test]
    [Platform("Win")]
    public void Free_OfANetworkShare_IsTheShares()
    {
        string root = Path.GetPathRoot(Path.GetTempPath())!;
        string share = $@"\\localhost\{root[0]}$";

        if (!Directory.Exists(share))
        {
            Assert.Ignore($"{share} cannot be opened here");
        }

        ((double)MovieDisk.Free(share).ShouldNotBeNull()).ShouldBe(new DriveInfo(root).AvailableFreeSpace, Meanwhile);
    }

    [Test]
    [Platform("Win")]
    public void Free_OfADriveThatIsNotThere_IsUnknown()
    {
        char[] taken = [.. DriveInfo.GetDrives().Select(static drive => drive.Name[0])];
        char letter = Enumerable.Range('A', 26).Select(static at => (char)at).Except(taken).Last();

        MovieDisk.Free($@"{letter}:\movies").ShouldBeNull();
    }

    /// <remarks>1280 by 720 at 30: 2,764,800 bytes a picture, 18 more in a TGA, and 176,400 of sound a second.</remarks>
    [TestCase(MovieFiles.Avi, 83_120_400d)]
    [TestCase(MovieFiles.Tga, 82_944_540d)]
    [TestCase(MovieFiles.Wav, 176_400d)]
    [TestCase(MovieFiles.Tga | MovieFiles.Wav, 83_120_940d)]
    [TestCase(MovieFiles.Avi | MovieFiles.Tga | MovieFiles.Wav, 166_241_340d)]
    public void BytesPerSecond_OfWhatIsWritten_IsTheirSum(MovieFiles files, double bytes) =>
        MovieDisk.BytesPerSecond(files, (1280, 720), 30d).ShouldBe(bytes);

    /// <summary>Two seconds more than what is left alone: the look is once a second.</summary>
    [TestCase(0, false)]
    [TestCase(-1, true)]
    public void NearlyFull_AtTwoSecondsAndTheSpare_IsTheEdge(int more, bool full) =>
        MovieDisk.NearlyFull(MovieDisk.Spare + 2_000_000 + more, 1_000_000d).ShouldBe(full);

    [Test]
    public void NearlyFull_OfADiskThatCannotBeAsked_IsNo() => MovieDisk.NearlyFull(null, 1_000_000d).ShouldBeFalse();

    [TestCase(null, "It takes about 60 MB a minute.")]
    [TestCase(10d, "It takes about 10 MB.")]
    public void Say_OfADiskThatCannotBeAsked_IsTheCostAlone(double? seconds, string said) =>
        MovieDisk.Say(1_000_000d, seconds, free: null, "movies").ShouldBe(said);
}
