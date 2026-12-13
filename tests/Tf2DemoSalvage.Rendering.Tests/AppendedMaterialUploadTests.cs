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
    /// **The level's upload sends a late model's tail before it releases** (review 5, Sonnet, Fable): a model appended
    /// after the textures went up, as the checkpoint pass's thread can (D271), is handed to the tail upload with its pixels
    /// still held, and the release follows in the same call. The control: the tail is there to send.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Project_ALateModelAfterTheTextures_SendsItsTailBeforeTheRelease()
    {
        byte[] bytes = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        LoadedMap map = LoadedMap.Read(
            bytes, SharedGame.Content, null, [], textureQuality: 0, Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, "cp_process_final");
        MapAssets assets = map.Assets.ShouldNotBeNull();
        TailUpload upload = new(assets);

        WorldUpload result = new WorldPresenter(Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance).Project(
            map, upload, new float[16], surfaceColours: false, (8, 8), Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance);

        result.ShouldSatisfyAllConditions(
            () => result.Uploaded.ShouldBeTrue(result.Problem),
            () => upload.TailSent.ShouldBeGreaterThan(upload.LevelSent, "the control: a tail was there to send"),
            () => upload.TailHeld.ShouldBeGreaterThan(0, "the tail goes with its pixels"),
            () => assets.Released.ShouldBeTrue("the release follows it"));
    }

    /// <summary>A device that uploads nothing, loads a late model between the level's textures and its geometry, and
    /// records what the tail upload was handed.</summary>
    /// <param name="level">The level's assets, which the late model appends to.</param>
    private sealed class TailUpload(MapAssets level) : IWorldUpload
    {
        public int LevelSent { get; private set; }

        public int TailSent { get; private set; }

        public int TailHeld { get; private set; }

        public bool HasWorld { get; private set; }

        public bool HasWorldTextures { get; private set; }

        public void UploadWorldTextures(MapAssets assets)
        {
            LevelSent = assets.Textures.Count;
            HasWorldTextures = true;
        }

        public void UploadAppendedWorldTextures(MapAssets assets)
        {
            TailSent = assets.Textures.Count;
            TailHeld = assets.Textures.Skip(LevelSent).Count(texture => texture is { Image.Levels.Count: > 0 });
        }

        public void UploadWorldGeometry(MapWorld world)
        {
            level.LoadModel("models/player/items/all_class/all_class_oculus_soldier.mdl", mustSkin: true).ShouldNotBeNull();
            HasWorld = true;
        }

        public void SetWorldCulling(WorldCulling? culling)
        {
        }

        public void SetSkyCamera(((float X, float Y, float Z) Origin, float Scale)? skyCamera)
        {
        }

        public void SetSkyFaces(System.Collections.Generic.IReadOnlyList<MapTexture?> faces)
        {
        }

        public void SetDetailProps(
            System.Collections.Generic.IReadOnlyList<Content.Bsp.BspDetailProp> props,
            System.Collections.Generic.IReadOnlyList<Content.Bsp.BspDetailSprite> rectangles,
            MapTexture? sheet,
            (float FadeStart, float FadeEnd)? controller,
            System.Collections.Generic.IReadOnlyList<string> models)
        {
        }

        public void SetCamera(float[] matrix, bool surfaceColours = false)
        {
        }

        public void ClearWorld()
        {
        }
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
