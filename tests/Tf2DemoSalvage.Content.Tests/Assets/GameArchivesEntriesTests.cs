using System;
using System.IO;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary><see cref="GameArchives.Entries"/>: the paths the `game-file` probe lists, loose folders on request.</summary>
public sealed class GameArchivesEntriesTests
{
    /// <summary>A VPK declared above the loose mod folder, as TF2's own `gameinfo.txt` orders them.</summary>
    private const string GameInfo = """
        "GameInfo"
        {
            FileSystem
            {
                SearchPaths
                {
                    game+mod             tf/pak.vpk
                    mod+mod_write        |gameinfo_path|.
                }
            }
        }
        """;

    private string _root = string.Empty;
    private string _game = string.Empty;

    [SetUp]
    public void CreateFolder()
    {
        _root = Path.Combine(Path.GetTempPath(), "gamearchives-" + Guid.NewGuid().ToString("N"));
        _game = Path.Combine(_root, "tf");
        Directory.CreateDirectory(Path.Combine(_game, "Resource"));
        File.WriteAllBytes(Path.Combine(_game, "Resource", "Face.ttf"), [1]);
    }

    [TearDown]
    public void DeleteFolder()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Test]
    public void Entries_LooseIncluded_ListsTheFileWithItsFolder()
    {
        (string Path, string Source)[] entries = GameArchives.Open(_game).Entries(true).ToArray();

        entries.ShouldBe([("Resource/Face.ttf", _game)]);
    }

    [Test]
    public void Entries_LooseExcluded_ListsNothingFromAFolder() =>
        GameArchives.Open(_game).Entries(false).ShouldBeEmpty();

    /// <remarks>
    /// The claim `game-file list` rests on: the first entry for a path is the copy <see cref="GameArchives.Read"/> returns.
    /// The VPK is declared above the loose folder and both hold `scripts/a.txt`, so the VPK's must come first and be the
    /// bytes read; and <see cref="GameArchives.Paths"/>, the VPK-only census, must still list the archive's path alone.
    /// </remarks>
    [Test]
    public void Entries_AVpkAboveAFolderWithTheSamePath_ListsTheVpksFirstAsReadReturnsIt()
    {
        File.WriteAllText(Path.Combine(_game, "gameinfo.txt"), GameInfo);
        File.WriteAllBytes(
            Path.Combine(_game, "pak_dir.vpk"),
            VpkFixture.Build(new VpkFile("txt", "scripts", "a", 0x7FFF, 0u, 0u, Encoding.ASCII.GetBytes("vpk"))));
        Directory.CreateDirectory(Path.Combine(_game, "scripts"));
        File.WriteAllText(Path.Combine(_game, "scripts", "a.txt"), "loose");

        GameArchives archives = GameArchives.Open(_game);
        (string Path, string Source)[] copies = archives.Entries(true)
            .Where(entry => entry.Path.Equals("scripts/a.txt", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        copies.ShouldBe([("SCRIPTS/A.TXT", Path.Combine(_game, "pak_dir.vpk")), ("scripts/a.txt", _game)]);
        Encoding.ASCII.GetString(archives.Read("scripts/a.txt").ShouldNotBeNull()).ShouldBe("vpk");
        archives.Paths().ShouldBe(["SCRIPTS/A.TXT"]);
    }
}
