using System.IO;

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
