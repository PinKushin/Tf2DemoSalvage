using System;
using System.IO;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary><see cref="GameArchives.WithOldModels"/>: an old TF2 folder behind today's files, for models today's TF2 lacks (B1041, D303).</summary>
/// <remarks>Today's folder holds `kept.mdl`; the old one holds `kept.*` of its own, `gone.*`, a material of each and a script.</remarks>
public sealed class GameArchivesWithOldModelsTests
{
    private string _root = string.Empty;

    private string Today => Path.Combine(_root, "today");

    private string Old => Path.Combine(_root, "old");

    [SetUp]
    public void CreateFolders()
    {
        _root = Path.Combine(Path.GetTempPath(), "gamearchives-old-" + Guid.NewGuid().ToString("N"));

        Write(Today, "models/w/kept.mdl", "today");
        Write(Today, "materials/models/w/kept.vmt", "today");

        foreach (string path in (string[])
                 [
                     "models/w/kept.mdl", "models/w/kept.phy", "models/w/kept.dx90.vtx",
                     "models/w/gone.mdl", "models/w/gone.phy", "models/w/gone.dx90.vtx",
                     "materials/models/w/kept.vmt", "materials/models/w/gone.vmt",
                     "materials/hud/gone.vmt", "scripts/gone.txt",
                 ])
        {
            Write(Old, path, "old");
        }
    }

    [TearDown]
    public void DeleteFolders() => Directory.Delete(_root, recursive: true);

    [TestCase("models/w/gone.mdl", "old")]
    [TestCase("models/w/gone.phy", "old")]
    [TestCase("models\\w\\gone.dx90.vtx", "old")]
    [TestCase("materials/models/w/gone.vmt", "old")]
    [TestCase("models/w/kept.mdl", "today")]
    [TestCase("materials/models/w/kept.vmt", "today")]
    public void Read_AModelOrItsMaterial_IsTodaysWhereTodayHasIt(string path, string expected) =>
        Text(GameArchives.Open(Today).WithOldModels(Old), path).ShouldBe(expected);

    /// <remarks>A hull or a strip file of another build does not belong to today's model, which goes without as it did before.</remarks>
    [TestCase("models/w/kept.phy")]
    [TestCase("models/w/kept.dx90.vtx")]
    [TestCase("materials/hud/gone.vmt")]
    [TestCase("scripts/gone.txt")]
    public void Read_APartOfTodaysModelOrAnythingElse_IsNotTakenFromTheOldFolder(string path) =>
        Text(GameArchives.Open(Today).WithOldModels(Old), path).ShouldBeNull();

    /// <remarks>An old copy sits anywhere, under any name, and a typed path may end in a separator; a model may be in the `hl2` beside it.</remarks>
    [Test]
    public void Read_ACopyUnderAnotherNameInACustomFolder_IsFoundWithItsHl2()
    {
        string copy = Path.Combine(_root, "custom", "tf_2008");
        Write(copy, "gameinfo.txt", "\"GameInfo\" { \"FileSystem\" { \"SearchPaths\" { \"Game\" \"tf\" } } }");
        Write(copy, "models/w/moved.mdl", "old");
        Write(Path.Combine(_root, "custom", "hl2"), "models/w/shared.mdl", "old hl2");
        GameArchives archives = GameArchives.Open(Today).WithOldModels(copy + Path.DirectorySeparatorChar);

        Text(archives, "models/w/moved.mdl").ShouldBe("old");
        Text(archives, "models/w/shared.mdl").ShouldBe("old hl2");
    }

    /// <remarks>A copy of 2013 or later keeps its models in archives, its own above its `hl2`'s; one that is damaged costs only itself.</remarks>
    [Test]
    public void Read_ACopyWithArchives_IsReadFromThemAndPastADamagedOne()
    {
        static byte[] Vpk(string text) => VpkFixture.Build(
            new VpkFile("mdl", "models/w", "packed", 0x7FFF, 0u, 0u, Encoding.ASCII.GetBytes(text)));
        string copy = Path.Combine(_root, "packed", "tf"), hl2 = Path.Combine(_root, "packed", "hl2");
        Directory.CreateDirectory(copy);
        Directory.CreateDirectory(hl2);
        File.WriteAllText(Path.Combine(copy, "a_damaged_dir.vpk"), "not an archive");
        File.WriteAllBytes(Path.Combine(copy, "tf2_misc_dir.vpk"), Vpk("old tf"));
        File.WriteAllBytes(Path.Combine(hl2, "hl2_misc_dir.vpk"), Vpk("old hl2"));

        Text(GameArchives.Open(Today).WithOldModels(copy), "models/w/packed.mdl").ShouldBe("old tf");

        File.Delete(Path.Combine(copy, "tf2_misc_dir.vpk"));

        Text(GameArchives.Open(Today).WithOldModels(copy), "models/w/packed.mdl").ShouldBe("old hl2");
    }

    /// <remarks>Today's own file of the name wins, then the old folder's whole model, then the stand-in; a part never comes without its model.</remarks>
    [Test]
    public void Read_AWeaponValveTookOut_IsTheSameWeaponOfTodayUnlessAFileOfItsNameIsThere()
    {
        const string Gone = "models/weapons/w_models/w_machete", Now = "models/weapons/c_models/c_machete/c_machete";
        Write(Today, Now + ".mdl", "today's");
        Write(Today, Now + ".dx90.vtx", "today's strips");
        GameArchives today = GameArchives.Open(Today);

        today.StandInFor(Gone.ToUpperInvariant().Replace('/', '\\') + ".MDL").ShouldBe(Now + ".MDL");
        today.StandInFor("models/w/gone.mdl").ShouldBeNull("the control: only the weapons listed have one");
        Text(today, Gone + ".mdl").ShouldBe("today's");
        Text(today, Gone + ".dx90.vtx").ShouldBe("today's strips");
        Text(today.WithOldModels(Old), Gone + ".mdl").ShouldBe("today's", "the old folder has not got it");

        Write(Old, Gone + ".mdl", "old");
        today.WithOldModels(Old).StandInFor(Gone + ".mdl").ShouldBeNull();
        Text(today.WithOldModels(Old), Gone + ".mdl").ShouldBe("old");
        Text(today.WithOldModels(Old), Gone + ".dx90.vtx").ShouldBeNull("today's strips do not fit the old model");

        Write(Today, Gone + ".mdl", "its own");
        Text(today, Gone + ".mdl").ShouldBe("its own");
        Text(today, Gone + ".dx90.vtx").ShouldBeNull();
    }

    [Test]
    public void WithHud_OfAViewWithAnOldFolder_HasNoneOfIt() =>
        Text(GameArchives.Open(Today).WithOldModels(Old).WithHud(null), "models/w/gone.mdl").ShouldBeNull();

    [Test]
    public void Read_WithNoOldFolder_LacksTheOldModel()
    {
        Text(GameArchives.Open(Today).WithOldModels(null), "models/w/gone.mdl").ShouldBeNull();
        Text(GameArchives.Open(Today).WithOldModels(Path.Combine(_root, "absent")), "models/w/gone.mdl").ShouldBeNull();
    }

    /// <remarks>A demo's numbering, a player's spray and the program's own folder each make a view, and each once dropped what the last had.</remarks>
    [Test]
    public void Read_ThroughEveryViewALevelMakes_StillFindsTheOldModel()
    {
        GameArchives archives = GameArchives.Open(Today).WithOldModels(Old);
        string own = Path.Combine(_root, "own");
        Directory.CreateDirectory(own);

        Text(archives.NumberedAs(static _ => null), "models/w/gone.mdl").ShouldBe("old");
        Text(archives.With(new System.Collections.Generic.Dictionary<string, byte[]>()), "models/w/gone.mdl").ShouldBe("old");
        Text(archives.WithOwnCustom(own), "models/w/gone.mdl").ShouldBe("old");
    }

    private static void Write(string folder, string path, string text)
    {
        string full = Path.Combine(folder, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string? Text(GameArchives archives, string path) =>
        archives.Read(path) is { } bytes ? Encoding.UTF8.GetString(bytes) : null;
}
