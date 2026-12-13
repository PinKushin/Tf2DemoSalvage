using System.IO;
using System.Linq;

using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// A model loaded after the level uploads only its own materials and keeps every other one on the device (D283 group D,
/// the loader port): the engine's late `GetModelForName` makes new material objects and touches no other.
/// </summary>
public sealed class AppendedMaterialUploadTests
{
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void UploadAppendedTextures_AfterALateModel_AddsOnlyItsMaterialsAndKeepsTheRest()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);

        int asked = assets.Textures.Count;
        (int level, nint first, int fullUploads) = target.UploadMaterials(assets, appended: false);

        assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        (int grown, nint firstAfter, int fullAfter) = target.UploadMaterials(assets, appended: true);

        level.ShouldSatisfyAllConditions(
            () => level.ShouldBe(asked, "the control: the full upload holds the level's table"),
            () => grown.ShouldBe(assets.Textures.Count, "every appended material has a slot"),
            () => grown.ShouldBeGreaterThan(level),
            () => firstAfter.ShouldBe(first, "the level's own views are kept, not uploaded again"),
            () => fullAfter.ShouldBe(fullUploads, "no full upload ran"));
    }

    [TestCase(true)]
    [TestCase(false)]
    [Category(TestCategories.MutationHeavy)]
    public void UploadAppendedTextures_OverAReleasedLevel_ReleasesTheTailsPixels(bool released)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(8, 8);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        (int level, nint _, int _) = target.UploadMaterials(assets, appended: false);

        if (released)
        {
            assets.ReleaseUploaded();
        }

        assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        int heldBefore = assets.Textures.Skip(level).Count(texture => texture is { Image.Levels.Count: > 0 });
        _ = target.UploadMaterials(assets, appended: true);
        int heldAfter = assets.Textures.Skip(level).Count(texture => texture is { Image.Levels.Count: > 0 });

        heldBefore.ShouldSatisfyAllConditions(
            () => heldBefore.ShouldBeGreaterThan(0, "the control: the late model decoded pixels for its materials"),
            () => heldAfter.ShouldBe(released ? 0 : heldBefore, "a released level lets the tail go once it is up"));
    }
}
