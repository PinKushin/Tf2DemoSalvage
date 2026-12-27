using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Where a sky's six faces are read from, and what a bad one costs (B1066 review 1).</summary>
public sealed class SkyReadTests
{
    private string _folder = string.Empty;

    [SetUp]
    public void CreateFolder()
    {
        _folder = Path.Combine(Path.GetTempPath(), "sky-read-" + Guid.NewGuid().ToString("N"));
        SkyFiles.Write(_folder, SkyFiles.Of("sky_a", 10));
        SkyFiles.Write(_folder, SkyFiles.Of(BspEntities.DefaultSkyName, 90));
    }

    [TearDown]
    public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

    private int? Read(string name, string? mapFile = null, HdrType hdr = HdrType.IntegerHdr) =>
        SkyFiles.Shade(MapAssets.ReadSky(NullLogger.Instance, GameArchives.Open(_folder), mapFile, 0, name, hdr));

    /// <summary>The material names another texture for HDR, and the map's own lighting says which is read.</summary>
    [TestCase(HdrType.None, 10)]
    [TestCase(HdrType.IntegerHdr, 10 + SkyFiles.Hdr)]
    public void ReadSky_UnderTheMapsLighting_TakesTheTextureForIt(HdrType hdr, int expected) => Read("sky_a", null, hdr).ShouldBe(expected);

    /// <summary>A map can bring a sky of its own under a name the game has: the map's is asked first (`AddMapPackFile` at the path's head).</summary>
    [Test]
    public void ReadSky_ASkyTheMapPacks_IsTheMapsBeforeTheGames()
    {
        string map = Path.Combine(_folder, "packed.bsp");
        File.WriteAllBytes(map, SkyFiles.Map("sky_a", hdr: true, SkyFiles.Of("sky_a", 50)));

        Read("sky_a", map).ShouldBe(50 + SkyFiles.Hdr);
        Read("sky_a", Path.Combine(_folder, "gone.bsp")).ShouldBe(10 + SkyFiles.Hdr, "the control: with no map's file it is the game's");
    }

    /// <summary>A stranger's file is read in the frame, so whatever is wrong with it is no sky and no more than that.</summary>
    [TestCase("up.vmt", "\"Sky\" { \"$basetexture\" ")]
    [TestCase("up.vmt", "")]
    [TestCase("_bright.vtf", "VTF\0")]
    [TestCase("_bright.vtf", "")]
    public void ReadSky_ABrokenFile_IsNoSkyAndThrowsNothing(string file, string text)
    {
        Read("sky_a").ShouldNotBeNull("the control: whole, it is read");
        File.WriteAllText(Path.Combine(_folder, "materials", "skybox", "sky_a" + file), text, Encoding.Latin1);

        Read("sky_a").ShouldBeNull();
    }

    /// <summary>A server names the sky, so a name may not leave the skybox folder.</summary>
    [TestCase("../elsewhere/sky_b")]
    [TestCase("..\\elsewhere\\sky_b")]
    [TestCase("deeper/../../elsewhere/sky_b")]
    public void ReadSky_ANameOutsideTheSkyboxFolder_IsNotRead(string name)
    {
        foreach ((string path, byte[] bytes) in SkyFiles.Of("sky_b", 20))
        {
            SkyFiles.Write(_folder, new Dictionary<string, byte[]> { [path] = bytes });

            if (path.EndsWith(".vmt", StringComparison.Ordinal))
            {
                SkyFiles.Write(_folder, new Dictionary<string, byte[]> { [path.Replace("skybox", "elsewhere", StringComparison.Ordinal)] = bytes });
            }
        }

        Read("sky_b").ShouldBe(20 + SkyFiles.Hdr, "the control: the same sky where it belongs");
        Read(name).ShouldBeNull();
    }

    /// <summary>A colon names a drive or, as here, a second stream of a file, which is as far outside the folder as `..` is.</summary>
    [Test]
    public void ReadSky_ANameWithAColon_IsNotRead()
    {
        SkyFiles.Write(_folder, SkyFiles.Of("sky_b:hidden", 20));

        File.Exists(Path.Combine(_folder, "materials", "skybox", "sky_b:hiddenup.vmt")).ShouldBeTrue("the control: it is there to be read");
        Read("sky_b:hidden").ShouldBeNull();
    }

    /// <summary>A server can set `sv_skyname ""`: no such sky, and nothing thrown.</summary>
    [Test]
    public void ReadSky_AnEmptyName_IsNoSky() => Read(string.Empty).ShouldBeNull();

    /// <summary>`R_LoadSkys` follows a name that is not to be had with `sky_urb01`, at the level's load too.</summary>
    [TestCase("sky_a", 10)]
    [TestCase("sky_gone", 90)]
    public void Read_AMapWhoseSkyIsGone_HasTheDefaultOne(string named, int expected)
    {
        LoadedMap map = LoadedMap.Read(
            SkyFiles.Map(named, hdr: true), GameContent.Open(_folder, NullLoggerFactory.Instance), null, [], textureQuality: 0, NullLoggerFactory.Instance, "synthetic");
        MapAssets assets = map.Assets.ShouldNotBeNull();

        SkyFiles.Shade(assets.SkyFaces).ShouldBe(expected + SkyFiles.Hdr);
        assets.SkyName.ShouldBe(named, "what `sv_skyname` is compared with is the name asked for");
    }
}
