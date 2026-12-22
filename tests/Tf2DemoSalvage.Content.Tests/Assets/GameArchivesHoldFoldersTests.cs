using System;
using System.IO;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary><see cref="GameArchives.HoldFolders"/>: a level load asks once whether each loose folder exists (B968).</summary>
public sealed class GameArchivesHoldFoldersTests : IDisposable
{
    private readonly string _game = Directory.CreateTempSubdirectory("tf2ds-hold-").FullName;

    public void Dispose() => Directory.Delete(_game, recursive: true);

    /// <summary>
    /// A loose file is read while held, and one in a folder made during the hold is seen once the last hold ends: two are
    /// open here, as two loads at once would have them. The control: with none open, a new folder is seen at once.
    /// </summary>
    [Test]
    public void Read_AFolderMadeDuringAHold_IsSeenOnceEveryHoldEnds()
    {
        Add("materials", "a.vmt");
        GameArchives archives = GameArchives.Open(_game);
        archives.Read("scripts/b.txt").ShouldBeNull();
        Add("scripts", "b.txt");
        archives.Read("scripts/b.txt").ShouldBe([1], "the control: nothing held");

        IDisposable first = archives.HoldFolders();
        IDisposable second = archives.HoldFolders();
        archives.Read("materials/a.vmt").ShouldBe([1]);
        archives.Read("models/c.mdl").ShouldBeNull();
        Add("models", "c.mdl");
        archives.Read("models/c.mdl").ShouldBeNull("asked once");

        first.Dispose();
        first.Dispose();
        archives.Read("models/c.mdl").ShouldBeNull("the second still holds");

        second.Dispose();
        archives.Read("models/c.mdl").ShouldBe([1]);
    }

    private void Add(string folder, string file)
    {
        Directory.CreateDirectory(Path.Combine(_game, folder));
        File.WriteAllBytes(Path.Combine(_game, folder, file), [1]);
    }
}
