using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// The engine's model lookup over a level loaded without the model (D283 group D, finding 118, "the loader port"): a
/// precache entry reads in the asking call, a mid-match arrival in the frame that reads it, a dynamic model a step late.
/// </summary>
/// <remarks>
/// **The control in each is the level holding nothing of the model** before the step under test, asked through
/// <see cref="MapAssets.Geometry"/>, which only looks.
/// </remarks>
public sealed class ModelLoaderTests
{
    private const string Hat = "models/player/items/all_class/all_class_oculus_soldier.mdl";

    /// <summary>A model no item names: the dynamic rule is the table's, not the entity's kind.</summary>
    private const string Medkit = "models/items/medkit_small.mdl";

    private static MapAssets Level(params string[] dynamicModels) =>
        MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp")),
            SharedGame.Archives,
            maximumTextureSize: 64,
            dynamicModels: dynamicModels);

    /// <summary>`CClientState::GetModel` (0x1800a2da0) loads an empty slot in the call: an entry without RES_PRELOAD.</summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Geometry_APrecacheEntryTheLevelDidNotLoad_LoadsInTheAskingCall()
    {
        MapAssets assets = Level();
        ModelLoader loader = new(assets);

        assets.Geometry(Medkit).ShouldBeNull("the control: the level did not load it");
        loader.Geometry(Medkit).ShouldNotBeNull().ShouldBeSameAs(assets.Geometry(Medkit));
        loader.Step().ShouldBeEmpty("nothing was queued");
    }

    /// <summary>
    /// `AddRefDynamicModel` (0x1801ca720) queues and starts the load; `UpdateDynamicModels` finds it finished on the next
    /// frame, one model at a time. A non-item model, as the rule is the <c>DynamicModels</c> table's.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Geometry_TwoDynamicModels_DrawNothingUntilEachStepFinishesOne()
    {
        MapAssets assets = Level(Medkit, Hat);
        ModelLoader loader = new(assets);

        loader.Geometry(Medkit).ShouldBeNull("pending: drawn nothing in the frame that asks");
        loader.Geometry(Hat).ShouldBeNull();
        loader.Geometry(Medkit).ShouldBeNull("a second ask in the frame queues nothing more");
        assets.Geometry(Medkit).ShouldBeNull("nothing read yet");

        loader.Step().ShouldBe([Medkit]);
        loader.Geometry(Medkit).ShouldNotBeNull();
        loader.Geometry(Hat).ShouldBeNull("one model at a time");

        loader.Step().ShouldBe([Hat]);
        loader.Geometry(Hat).ShouldNotBeNull();
        loader.Step().ShouldBeEmpty("the queue is empty");
    }

    /// <summary>`SetModel` (0x1800a3d10) loads a RES_PRELOAD entry inside the read; the signon's are the level load's.</summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Arrive_AMidMatchPreloadEntry_LoadsItAndNoOtherKind()
    {
        MapAssets assets = Level();
        ModelLoader loader = new(assets);

        loader.Arrive(
        [
            new(ModelPrecache.TableName, 9, Hat, Preload: false, Tick: 900),
            new(ModelPrecache.TableName, 9, Hat, Preload: true, Tick: 0, Signon: true),
            new(ModelPrecache.DynamicTableName, 9, Hat, Preload: true, Tick: 900),
        ]);
        assets.Geometry(Hat).ShouldBeNull("the controls: no preload, the signon's, the dynamic table's");

        loader.Arrive([new(ModelPrecache.TableName, 9, Hat, Preload: true, Tick: 900)]);
        assets.Geometry(Hat).ShouldNotBeNull();
    }
}
