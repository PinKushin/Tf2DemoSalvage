using System;
using System.IO;

using Microsoft.Extensions.Logging.Abstractions;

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
        loader.Step().Finished.ShouldBeEmpty("nothing was queued");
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

        loader.Step().Finished.ShouldBe([Medkit]);
        loader.Geometry(Medkit).ShouldNotBeNull();
        loader.Geometry(Hat).ShouldBeNull("one model at a time: the step that finished the medkit started the hat");

        loader.Step().Finished.ShouldBe([Hat]);
        loader.Geometry(Hat).ShouldNotBeNull();
        loader.Step().Finished.ShouldBeEmpty("the queue is empty");
    }

    private static readonly MomentInfo First =
        new(Tick: 1d, CurrentTick: 1, FirstPerson: false, Followed: null, EyeCamera: null, IntervalPerTick: 0.015f, ViewmodelFieldOfView: 54f);

    private static readonly SceneProp MedkitProp = new(1, Medkit, SceneModelKind.Studio, new ScenePose(), null);

    /// <summary>A frame of the scene: the entities it holds, built and posed, and how many instances it drew.</summary>
    private static int Frame(MomentScene scene, int tick, params SceneProp[] props)
    {
        MomentInfo info = First with { Tick = tick, CurrentTick = tick };
        scene.Build([], props, info);
        scene.Pose(info);
        return scene.Instances.Count;
    }

    private static (MomentScene Scene, ModelLoader Loader) Scene(MapAssets assets, Func<long> clock)
    {
        EntityModelSet models = new();
        ModelLoader loader = new(assets, clock);
        models.Geometry = loader.Geometry;
        return (new MomentScene(models, new ViewmodelScene(), NullLogger.Instance) { Loader = loader, Upload = new Uploads() }, loader);
    }

    /// <summary>
    /// **The unload pass** (`UpdateDynamicModels`, engine.dll x64 0x1800ff260): an entity deleted releases its model
    /// (`Release` 0x1800fb170 stamps the time), and once <c>mod_dynamicunloadtime</c> (150 s) has passed with no reference
    /// the model goes, so the next entity naming it waits a frame for its load again. D287 holds the look-ahead's models
    /// resident, so with it the same model never unloads and draws at once.
    /// </summary>
    [TestCase(false, TestName = "Step_AModelUnreferencedForTheUnloadTime_IsUnloadedAndLoadsAgainAFrameLate")]
    [TestCase(true, TestName = "Step_AModelTheLookAheadHolds_StaysResident")]
    [Category(TestCategories.MutationHeavy)]
    public void Step_AnUnreferencedModel_UnloadsUnlessTheLookAheadHoldsIt(bool lookAhead)
    {
        long now = 0;
        MapAssets assets = MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp")),
            SharedGame.Archives,
            maximumTextureSize: 64,
            entityModels: lookAhead ? [Medkit] : null,
            dynamicModels: [Medkit]);
        (MomentScene scene, ModelLoader _) = Scene(assets, () => now);

        Frame(scene, 1, MedkitProp);
        Frame(scene, 2, MedkitProp).ShouldBe(1, "loaded");
        Frame(scene, 3).ShouldBe(0, "the entity deleted, released at 0 ms");

        now = 149_999;
        scene.StepLoads().ShouldBeEmpty("the control: one millisecond short of the unload time");

        now = 150_000;
        scene.StepLoads().ShouldBe(lookAhead ? [] : [Medkit]);

        (Frame(scene, 4, MedkitProp), Frame(scene, 5, MedkitProp)).ShouldBe(lookAhead ? (1, 1) : (0, 1));
    }

    /// <summary>A dormant entity keeps its reference (`m_AutoRefModelIndex` is cleared only by `Clear`, c_baseanimating.cpp:5892).</summary>
    [TestCase(true, TestName = "Step_AModelOnlyADormantEntityNames_StaysLoaded")]
    [TestCase(false, TestName = "Step_AModelItsEntityLeftWithoutGoingDormant_Unloads")]
    [Category(TestCategories.MutationHeavy)]
    public void Step_AModelItsEntityLeft_StaysOnlyWhileTheEntityIsDormant(bool dormant)
    {
        long now = 0;
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit), () => now);

        Frame(scene, 1, MedkitProp);
        Frame(scene, 2, MedkitProp);
        scene.Build([], [], First with { Tick = 3, CurrentTick = 3, EntityDormant = entity => dormant && entity == MedkitProp.EntityIndex });

        now = 600_000;
        scene.StepLoads().ShouldBe(dormant ? [] : [Medkit]);
    }

    /// <summary>
    /// **The loader steps on a paused frame** (the host frame runs `UpdateDynamicModels` whatever the demo does): a model
    /// pending when the demo paused draws on the next re-pose, with no new build. Through the presenter's paused render
    /// frame, as the viewer drives it. The control: the same re-pose without that frame draws nothing.
    /// </summary>
    [TestCase(true, 1, TestName = "NextFrame_Paused_DrawsAModelThatFinished")]
    [TestCase(false, 0, TestName = "NextFrame_NotTaken_DrawsNothingNew")]
    [Category(TestCategories.MutationHeavy)]
    public void NextFrame_Paused_FinishesWhatWasPending(bool frame, int drawn)
    {
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit), () => 0);
        Tf2DemoSalvage.Presentation.MomentPresenter presenter = new(scene, new Tf2DemoSalvage.Presentation.FrameLedger(), NullLogger.Instance);

        Frame(scene, 1, MedkitProp).ShouldBe(0, "pending");

        if (frame)
        {
            presenter.NextFrame(null, viewerPaused: true);
        }

        scene.Pose(First);
        scene.Instances.Count.ShouldBe(drawn);
    }

    /// <summary>
    /// **Through the frame, the step D287 adds and nothing else** (D283 group D): without the look-ahead a dynamic model's
    /// entity draws nothing in the frame that first names it and draws from the next, as `UpdateDynamicModels` finishes it;
    /// with it, held from level load, it draws in the first frame. Every later frame is the same either way.
    /// </summary>
    [TestCase(false, 0, TestName = "Build_ADynamicModelWithoutTheLookAhead_DrawsAFrameLate")]
    [TestCase(true, 1, TestName = "Build_ADynamicModelWithTheLookAhead_DrawsInTheFirstFrame")]
    [Category(TestCategories.MutationHeavy)]
    public void Build_ADynamicModel_DrawsWhenTheLoaderHasIt(bool lookAhead, int firstFrame)
    {
        MapAssets assets = MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp")),
            SharedGame.Archives,
            maximumTextureSize: 64,
            entityModels: lookAhead ? [Medkit] : null,
            dynamicModels: [Medkit]);
        EntityModelSet models = new();
        ModelLoader loader = new(assets);
        models.Geometry = loader.Geometry;
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance) { Loader = loader, Upload = new Uploads() };
        SceneProp medkit = new(1, Medkit, SceneModelKind.Studio, new ScenePose(), null);
        MomentInfo info = new(Tick: 1d, CurrentTick: 1, FirstPerson: false, Followed: null, EyeCamera: null, IntervalPerTick: 0.015f, ViewmodelFieldOfView: 54f);
        MomentInfo next = info with { Tick = 2d, CurrentTick = 2 };

        scene.Build([], [medkit], info);
        scene.Pose(info);
        int first = scene.Instances.Count;
        scene.Build([], [medkit], next);
        scene.Pose(next);
        int second = scene.Instances.Count;

        (first, second).ShouldBe((firstFrame, 1));
    }

    /// <summary>A device that takes every upload, so the set counts as on it.</summary>
    private sealed class Uploads : IModelUpload
    {
        public bool HasModels { get; private set; }

        public void UploadModels(EntityModelSet models) => HasModels = true;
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
