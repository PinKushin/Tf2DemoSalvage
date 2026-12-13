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

    /// <summary>
    /// **A late load on another thread waits out the tail upload** (review 3, Sonnet, Gemini, Fable): the checkpoint pass
    /// loads on its own thread (D271), and an append between the upload and its release would be bared before it was up.
    /// The control: once the gate is let go, the load appends.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void UnderLateGate_ALateLoadOnAnotherThread_AppendsOnlyAfterIt()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        int level = assets.Textures.Count;
        System.Threading.Tasks.Task? load = null;
        bool finishedInside = true;
        int countInside = -1;

        assets.UnderLateGate(() =>
        {
            load = System.Threading.Tasks.Task.Run(() => assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true));
            finishedInside = load.Wait(System.TimeSpan.FromSeconds(2));
            countInside = assets.Textures.Count;
        });

        load!.Wait();

        finishedInside.ShouldSatisfyAllConditions(
            () => finishedInside.ShouldBeFalse("the load waits for the gate"),
            () => countInside.ShouldBe(level),
            () => assets.Textures.Count.ShouldBeGreaterThan(level, "the control: it appends once the gate is free"));
    }

    /// <summary>
    /// **Both texture uploads take the late load's gate** (review 4, Sonnet, Fable, Gemini): with the gate held, as a late
    /// load holds it for its whole read, the level's upload and the tail's both wait. The control: once the gate is let go,
    /// the tail goes up.
    /// </summary>
    /// <param name="appended">Whether the upload is the tail's (<c>UploadAppendedTextures</c>) or the level's whole one.</param>
    [TestCase(true, TestName = "UploadAppendedTextures_WhileALateLoadHoldsTheGate_WaitsForIt")]
    [TestCase(false, TestName = "UploadTextures_WhileALateLoadHoldsTheGate_WaitsForIt")]
    [Category(TestCategories.MutationHeavy)]
    public void UploadMaterials_WhileALateLoadHoldsTheGate_WaitsForIt(bool appended)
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
        assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        System.Threading.Tasks.Task<(int Materials, nint First, int FullUploads)>? upload = null;
        bool finishedInside = true;

        assets.UnderLateGate(() =>
        {
            upload = System.Threading.Tasks.Task.Run(() => target.UploadMaterials(assets, appended));
            finishedInside = upload.Wait(System.TimeSpan.FromSeconds(2));
        });

        int grown = upload!.Result.Materials;

        finishedInside.ShouldSatisfyAllConditions(
            () => finishedInside.ShouldBeFalse("the upload waits for the gate"),
            () => grown.ShouldBeGreaterThan(level, "the control: the tail goes up once the gate is free"));
    }

    /// <summary>
    /// **A level's release waits for a tail appended since its textures went up** (review 4, Fable F3): the tail is not on
    /// the device, so the release is owed and the tail's upload makes it. The control: with no tail, the release is made.
    /// </summary>
    [TestCase(true, TestName = "ReleaseUploadedThrough_WithATailNotYetUp_IsOwedUntilTheTailsUpload")]
    [TestCase(false, TestName = "ReleaseUploadedThrough_WithNoTail_ReleasesAtOnce")]
    [Category(TestCategories.MutationHeavy)]
    public void ReleaseUploadedThrough_AfterTheLevelsUpload_WaitsOnlyForATail(bool tail)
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

        if (tail)
        {
            assets.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
        }

        assets.ReleaseUploadedThrough(level);
        bool releasedBefore = assets.Released;
        int heldBefore = assets.Textures.Skip(level).Count(texture => texture is { Image.Levels.Count: > 0 });
        _ = target.UploadMaterials(assets, appended: true);

        releasedBefore.ShouldSatisfyAllConditions(
            () => releasedBefore.ShouldBe(!tail, "released at once only with nothing past the upload"),
            () => (heldBefore > 0).ShouldBe(tail, "the tail keeps its pixels for its upload"),
            () => assets.Released.ShouldBeTrue("the tail's upload makes the owed release"),
            () => assets.ReleaseOwed.ShouldBeFalse());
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
