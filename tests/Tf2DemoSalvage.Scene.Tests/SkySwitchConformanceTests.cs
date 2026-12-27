using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary><c>R_LoadSkys</c> as engine.dll has it (2026-10-05, `0x1800eb180`), and the watcher's choice ahead of it (D307).</summary>
public sealed class SkySwitchConformanceTests
{
    private readonly List<string> _read = [];
    private readonly List<string> _shown = [];
    private readonly HashSet<string> _have = new(StringComparer.OrdinalIgnoreCase);
    private readonly SkySwitch _sky = new();

    private string? Follow(string? chosen, string named) =>
        _sky.Follow(
            chosen,
            named,
            name =>
            {
                _read.Add(name);
                return _have.Contains(name) ? new MapTexture?[6] : [];
            },
            _ => _shown.Add(_read[^1]));

    [SetUp]
    public void TheMapsOwnSkyIsUp()
    {
        _read.Clear();
        _shown.Clear();
        _have.UnionWith(["sky_map", "sky_other", "sky_mine", BspEntities.DefaultSkyName]);
        _sky.LevelInit("sky_map");
    }

    [Test]
    public void Follow_WithTheLevelsOwnName_ReadsNothing()
    {
        Follow(null, "SKY_MAP").ShouldBeNull();

        _read.ShouldBeEmpty("`V_stricmp` with the name last loaded");
    }

    [Test]
    public void Follow_AfterTheServerNamesAnother_LoadsItOnceAndTheFirstAgainAfter()
    {
        // `skybox_swapper` sets `sv_skyname` alone (skyboxswapper.cpp:75), and a seek back undoes it.
        Follow(null, "sky_other");
        Follow(null, "sky_other");
        Follow(null, "sky_map");

        _shown.ShouldBe(["sky_other", "sky_map"]);
        _read.Count.ShouldBe(2);
    }

    [Test]
    public void Follow_ANameWithAFaceMissing_LoadsTheDefaultAndDoesNotLookAgain()
    {
        Follow(null, "sky_gone").ShouldBeNull("the engine tells the console, not the player");
        Follow(null, "sky_gone");

        _read.ShouldBe(["sky_gone", "sky_urb01"]);
        _shown.ShouldBe(["sky_urb01"]);
    }

    [Test]
    public void Follow_WithTheDefaultMissingToo_KeepsTheSkyThatIsUp()
    {
        _have.Clear();

        Follow(null, "sky_gone");
        Follow(null, BspEntities.DefaultSkyName);

        _read.ShouldBe(["sky_gone", "sky_urb01", "sky_urb01"], "the default is tried once for each name, never twice for its own");
        _shown.ShouldBeEmpty("`R_LoadNamedSkys` lets go of the old faces only when it has all six new ones");
    }

    [Test]
    public void Follow_WithAChoice_ShowsItOverEveryNameAndTheServersOnceItIsDropped()
    {
        Follow("sky_mine", "sky_map").ShouldBeNull();
        Follow("sky_mine", "sky_other").ShouldBeNull();
        Follow(null, "sky_other");
        Follow("sky_mine", "sky_other");

        _shown.ShouldBe(["sky_mine", "sky_other", "sky_mine"], "the server's next name is under the choice, and reads nothing");
        _read.ShouldBe(_shown);
    }

    [Test]
    public void LevelInit_WithTheChoiceUp_ShowsItAgainOverTheNextLevelsOwn()
    {
        Follow("sky_mine", "sky_map");
        _sky.LevelInit("sky_other");
        Follow("sky_mine", "sky_other");

        _shown.ShouldBe(["sky_mine", "sky_mine"]);
    }

    [Test]
    public void Follow_WithAChoiceNobodyHas_SaysSoOnceAndShowsTheServers()
    {
        Follow("sky_gone", "sky_map").ShouldBe("There is no sky named sky_gone here, so the demo's own is shown.");
        Follow("sky_gone", "sky_map").ShouldBeNull();

        _shown.ShouldBe(["sky_map"]);
    }

    /// <remarks>
    /// The condition: a sky whole, one with a face missing, a `_dx80` one, and a file in a folder below. One is spelled in
    /// upper case, as a VPK's directory spells every name here.
    /// </remarks>
    [Test]
    public void Installed_AFolderOfSkies_AreTheWholeOnesInOrder()
    {
        string folder = Path.Combine(Path.GetTempPath(), "sky-switch-" + Guid.NewGuid().ToString("N"));
        string skies = Path.Combine(folder, "materials", "skybox");

        try
        {
            Directory.CreateDirectory(Path.Combine(skies, "deeper"));

            foreach (string face in new[] { "rt", "lf", "bk", "ft", "up", "dn" })
            {
                File.WriteAllText(Path.Combine(skies, $"sky_b{face}.vmt"), string.Empty);
                File.WriteAllText(Path.Combine(skies, $"SKY_A{face}.VMT".ToUpperInvariant()), string.Empty);
                File.WriteAllText(Path.Combine(skies, $"sky_b_dx80{face}.vmt"), string.Empty);
                File.WriteAllText(Path.Combine(skies, $"sky_b_hdr{face}.vmt"), string.Empty);
                File.WriteAllText(Path.Combine(skies, $"sky_alone_hdr{face}.vmt"), string.Empty);
                File.WriteAllText(Path.Combine(skies, "deeper", $"sky_c{face}.vmt"), string.Empty);

                if (face != "dn")
                {
                    File.WriteAllText(Path.Combine(skies, $"sky_holed{face}.vmt"), string.Empty);
                }
            }

            GameArchives archives = GameArchives.Open(folder);
            archives.Under("materials/skybox/").Count(static file => file.Contains("holed", StringComparison.Ordinal))
                .ShouldBe(5, "the control: the holed sky was listed");

            SkySwitch.Installed(archives).ShouldBe(["sky_a", "sky_alone_hdr", "sky_b"], "a sky's `_hdr` twin is not one of its own");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
