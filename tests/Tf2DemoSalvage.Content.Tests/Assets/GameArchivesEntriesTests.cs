using System;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary><see cref="GameArchives.Entries"/>: the paths the `game-file` probe lists, loose folders on request.</summary>
public sealed class GameArchivesEntriesTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "gamearchives-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(_folder, "Resource"));
        File.WriteAllBytes(Path.Combine(_folder, "Resource", "Face.ttf"), [1]);
    }

    [TearDown]
    public void DeleteFolder() => Directory.Delete(_folder, recursive: true);

    [Test]
    public void Entries_LooseIncluded_ListsTheFileWithItsFolder()
    {
        (string Path, string Source)[] entries = GameArchives.Open(_folder).Entries(true).ToArray();

        entries.ShouldBe([("Resource/Face.ttf", _folder)]);
    }

    [Test]
    public void Entries_LooseExcluded_ListsNothingFromAFolder() =>
        GameArchives.Open(_folder).Entries(false).ShouldBeEmpty();
}
