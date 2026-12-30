using System;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// A studio model loaded after the level, as the engine's <c>GetModelForName</c> loads a precache slot on its first ask or a
/// dynamic model when its load finishes (D283 group D, finding 118, "the loader port").
/// </summary>
/// <remarks>
/// **The control is the same model loaded with the level**: a late load must give the same triangles and add the same
/// number of materials to the table, so a model that appears mid-match draws as it would have from the start.
/// </remarks>
public sealed class MapAssetsLateModelTests
{
    private const string Model = "models/player/items/all_class/all_class_oculus_soldier.mdl";

    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void LoadModel_AfterTheLevel_MatchesTheSameModelLoadedWithIt()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));

        MapAssets late = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        MapAssets early = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64, entityModels: [Model]);
        MapAssets none = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        int before = late.Textures.Count;

        late.Geometry(Model).ShouldBeNull("the control: the level load did not name it");

        PropModels.ModelFrames frames = late.LoadModel(Model, mustSkin: true).ShouldNotBeNull();

        late.ShouldSatisfyAllConditions(
            () => late.Geometry(Model).ShouldBeSameAs(frames),
            () => frames.Geometry[0].Count.ShouldBe(early.EntityModels[Model].Geometry[0].Count),
            () => (late.Textures.Count - before).ShouldBe(early.Textures.Count - none.Textures.Count),
            () => (late.Textures.Count - before).ShouldBeGreaterThan(0, "the model's materials joined the table"),
            () => late.Shaders.Count.ShouldBe(late.Textures.Count, "every per-material list grew together"),
            () => late.LoadModel(Model, mustSkin: true).ShouldBeSameAs(frames, "a second ask reads nothing"));
    }

    /// <summary>
    /// **The released pixels are unreachable** (B407): the table a later model appends to outlives the level load, and held
    /// every image the load decoded, about 1.6 GB of peak working set on f12. The control: before the release the same
    /// image survives a full collection.
    /// </summary>
    [TestCase(false, true, TestName = "ReleaseUploaded_NotYetTaken_KeepsTheImageReachable")]
    [TestCase(true, false, TestName = "ReleaseUploaded_Taken_LeavesNoImageReachable")]
    [Category(TestCategories.MutationHeavy)]
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Major Code Smell",
        "S1215:\"GC.Collect\" should not be called",
        Justification = "The measurement is whether the image is reachable: a full collection before reading the weak reference.")]
    public void ReleaseUploaded_TheLevelsDecodedImage_IsCollectedOnlyAfterTheRelease(bool release, bool alive)
    {
        MapAssets assets = MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp")), SharedGame.Archives, maximumTextureSize: 64);
        WeakReference image = Levels(assets);

        if (release)
        {
            assets.ReleaseUploaded();
        }

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        image.IsAlive.ShouldBe(alive);
        GC.KeepAlive(assets);
    }

    /// <summary>The first decoded base texture's mip list, weakly, from a frame that does not keep it.</summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference Levels(MapAssets assets) =>
        new(assets.Textures.First(texture => texture is { } present && present.Image.Levels.Count > 0)!.Value.Image.Levels);

    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void LoadModel_AfterTheUploadReleasedThePixels_ExtendsTheReleasedLists()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);

        assets.ReleaseUploaded();
        int before = assets.Textures.Count;

        assets.LoadModel(Model, mustSkin: true).ShouldNotBeNull();

        assets.ShouldSatisfyAllConditions(
            () => assets.Textures.Count.ShouldBe(assets.Shaders.Count),
            () => assets.Bumps.Count.ShouldBe(assets.Shaders.Count),
            () => assets.Details.Count.ShouldBe(assets.Shaders.Count),
            () => assets.BlendTextures.Count.ShouldBe(assets.Shaders.Count),
            () => assets.Cubemaps.Count.ShouldBe(assets.Shaders.Count),
            () => assets.Textures.Count.ShouldBeGreaterThan(before));

        // A late model's textures are in their files too, so what is let go keeps none of its bytes for a re-upload (B1262): all that is held is made here.
        assets.ReleaseUploaded();
        assets.Textures.Sum(static texture => texture?.Image.HeldBytes ?? 0).ShouldBeLessThan(65536);
        assets.Bumps.Sum(static bump => bump?.Texture.Image.HeldBytes ?? 0).ShouldBeLessThan(65536);
    }

    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void LoadModel_AModelThatDoesNotExist_IsValvesErrorModel()
    {
        byte[] map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        MapAssets assets = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64);
        MapAssets valves = MapAssets.Load(map, SharedGame.Archives, maximumTextureSize: 64, entityModels: [MapAssets.ErrorModel]);

        assets.LoadModel("models/this_model_does_not_exist_anywhere.mdl", mustSkin: false).ShouldNotBeNull()
            .Geometry[0].Count.ShouldBe(valves.EntityModels[MapAssets.ErrorModel].Geometry[0].Count);
    }
}
