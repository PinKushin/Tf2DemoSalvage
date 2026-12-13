using System;
using System.Collections.Generic;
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
        Frame(scene, 3).ShouldBe(0, "the entity deleted, released");
        scene.StepLoads().ShouldBeEmpty("the first played step starts the wall clock");

        now = 149_999;
        scene.StepLoads().ShouldBeEmpty("the control: one millisecond short of the unload time");

        now = 150_000;
        scene.StepLoads().ShouldBe(lookAhead ? [] : [Medkit]);

        (Frame(scene, 4, MedkitProp), Frame(scene, 5, MedkitProp)).ShouldBe(lookAhead ? (1, 1) : (0, 1));
    }

    /// <summary>
    /// An entity the frame does not draw keeps its reference while it holds the model, dormant or no-draw: the engine's
    /// `m_AutoRefModelIndex` is released only by a model change or a delete (`Clear`, c_baseanimating.cpp:5892;
    /// `CRefCountedModelIndex::Set`, ivmodelinfo.h:246-258).
    /// </summary>
    [TestCase("dormant", false, TestName = "Step_AModelOnlyADormantEntityNames_StaysLoaded")]
    [TestCase("no-draw", false, TestName = "Step_AModelOnlyANoDrawEntityNames_StaysLoaded")]
    [TestCase("deleted", true, TestName = "Step_AModelWhoseEntityWasDeleted_Unloads")]
    [TestCase("changed", true, TestName = "Step_AModelWhoseEntityChangedModel_Unloads")]
    [Category(TestCategories.MutationHeavy)]
    public void Step_AModelItsEntityLeftTheLists_StaysWhileTheEntityHoldsIt(string left, bool unloads)
    {
        long now = 0;
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit), () => now);
        int medkit = MedkitProp.EntityIndex;
        MomentInfo info = First with { Tick = 3, CurrentTick = 3 };

        Frame(scene, 1, MedkitProp);
        Frame(scene, 2, MedkitProp);
        scene.Build([], [], left switch
        {
            "dormant" => info with { EntityDormant = entity => entity == medkit },
            "no-draw" => info with { EntityModel = entity => entity == medkit ? Medkit : null, EntityDormant = _ => false },
            "deleted" => info with { EntityModel = _ => null, EntityDormant = entity => entity == medkit },
            _ => info with { EntityModel = entity => entity == medkit ? "models/props/other.mdl" : null },
        });
        scene.StepLoads().ShouldBeEmpty("the first played step starts the wall clock");

        now = 600_000;
        scene.StepLoads().ShouldBe(unloads ? [Medkit] : []);
    }

    /// <summary>
    /// **Every prop holds its own reference**, a first-person one and an entity's second included: each is let go with its
    /// prop, so its model unloads 150 s later as an entity's does. The control: the entity's own world prop beside them.
    /// </summary>
    [TestCase(true, TestName = "Step_AFirstPersonPropsModelOnceItLeaves_Unloads")]
    [TestCase(false, TestName = "Step_AnEntitysSecondPropsModelOnceItLeaves_Unloads")]
    [Category(TestCategories.MutationHeavy)]
    public void Step_APropBesideItsEntitysOwn_ReleasesItsModelWithItself(bool firstPerson)
    {
        long now = 0;
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit, Hat), () => now);
        SceneProp own = new(1, Hat, SceneModelKind.Studio, new ScenePose(), null);
        SceneProp beside = own with { ModelPath = Medkit, FirstPerson = firstPerson };

        Frame(scene, 1, own, beside);
        Frame(scene, 2, own, beside);
        Frame(scene, 3, own, beside);
        Frame(scene, 4, own);
        scene.StepLoads().ShouldBeEmpty("the first played step starts the wall clock");

        now = 600_000;
        scene.StepLoads().ShouldBe([Medkit]);
    }

    /// <summary>
    /// **The loader steps on every render frame, and a paused one stays frozen** (D279, above Valve): the host frame runs
    /// `UpdateDynamicModels` whatever the demo does, so the load finishes while paused, but the paused picture does not change;
    /// the model draws on the first frame after the resume. The control: the same frames not paused draw it at once.
    /// Through the presenter's render frames, as the viewer drives them.
    /// </summary>
    [TestCase(true, 0, TestName = "NextFrame_PausedWhileALoadFinishes_TheFrozenFrameDrawsItOnlyOnResume")]
    [TestCase(false, 1, TestName = "NextFrame_PlayingWhileALoadFinishes_DrawsItAtOnce")]
    [Category(TestCategories.MutationHeavy)]
    public void NextFrame_ALoadFinishing_DrawsUnlessTheViewerIsPaused(bool paused, int whilePaused)
    {
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit), () => 0);
        Tf2DemoSalvage.Presentation.MomentPresenter presenter = new(scene, new Tf2DemoSalvage.Presentation.FrameLedger(), NullLogger.Instance);

        Frame(scene, 1, MedkitProp).ShouldBe(0, "pending");

        presenter.NextFrame(null, viewerPaused: paused);
        scene.Pose(First);
        int first = scene.Instances.Count;
        presenter.NextFrame(null, viewerPaused: paused);
        scene.Pose(First);
        int second = scene.Instances.Count;
        presenter.NextFrame(null, viewerPaused: false);
        scene.Pose(First);

        (first, second, scene.Instances.Count).ShouldBe((whilePaused, whilePaused, 1));
    }

    /// <summary>
    /// **A seek restores the loader with the set** (D270, B928): a checkpoint keeps which models are loaded, referenced and
    /// stamped, and the unload clock. A rewind to before a model's load draws it a frame late again, as the playthrough did;
    /// a forward seek lands with the playthrough's unloads. The control in each: the live state before the restore.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Restore_ACheckpointFromBeforeALoad_DrawsTheModelAFrameLateAgain()
    {
        EntityModelSet models = new();
        ModelLoader loader = new(Level(Medkit), () => 0);
        models.Geometry = loader.Geometry;
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance) { Loader = loader, Upload = new Uploads() };
        SavedEntityState before = models.Save();

        Frame(scene, 1, MedkitProp);
        Frame(scene, 2, MedkitProp).ShouldBe(1, "the control: loaded on the playthrough");

        models.Restore(before);

        loader.Save().Fingerprint().ShouldBe(before.Fingerprint().Split('\n')[^1]);
        (Frame(scene, 1, MedkitProp), Frame(scene, 2, MedkitProp)).ShouldBe((0, 1));
    }

    /// <summary>
    /// **The replay's unload clock is the playthrough's demo time** (D270): a pass stepping one frame a tick unloads a model
    /// released 150 demo seconds earlier, whatever wall time the pass took. The control: one tick short.
    /// </summary>
    [TestCase(9_999, false, TestName = "StepAt_OneTickShortOfTheUnloadTime_Keeps")]
    [TestCase(10_000, true, TestName = "StepAt_TheUnloadTimeInDemoSeconds_Unloads")]
    [Category(TestCategories.MutationHeavy)]
    public void StepAt_AReleasedModel_UnloadsOnTheDemoClock(int tick, bool unloads)
    {
        (MomentScene scene, ModelLoader loader) = Scene(Level(Medkit), () => 0);

        Frame(scene, 1, MedkitProp);
        Frame(scene, 2, MedkitProp);
        Frame(scene, 3);

        // Released at tick 3; 150 s at 0.015 s a tick is 10,000 ticks.
        loader.StepAt((tick + 3) * 0.015).Unloaded.ShouldBe(unloads ? [Medkit] : []);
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
        ], 50_000);
        assets.Geometry(Hat).ShouldBeNull("the controls: no preload, the signon's, the dynamic table's");

        new ModelLoader(assets).Arrive([new(ModelPrecache.TableName, 9, Hat, Preload: true, Tick: 900)], 50_000);
        assets.Geometry(Hat).ShouldNotBeNull();
    }

    /// <summary>
    /// **A seek far past an arrival loads it, as playing there did** (D270): `Arrive` reads the whole record through the
    /// frame's tick, not what the landed host still holds. Through the presenter's frame, so the wiring is what is tested.
    /// The control: a frame before the arrival's tick.
    /// </summary>
    [TestCase(899, false, TestName = "Show_AFrameBeforeAMidMatchPreload_LoadsNothing")]
    [TestCase(50_000, true, TestName = "Show_ALongForwardSeekPastAMidMatchPreload_LoadsIt")]
    [Category(TestCategories.MutationHeavy)]
    public void Show_AMidMatchPreload_LoadsOnceTheFrameReachesIt(int tick, bool loads)
    {
        MapAssets assets = Level();
        EntityModelSet models = new();
        ModelLoader loader = new(assets);
        models.Geometry = loader.Geometry;
        MomentScene scene = new(models, new ViewmodelScene(), NullLogger.Instance) { Loader = loader, Upload = new Uploads() };
        Tf2DemoSalvage.Presentation.MomentPresenter presenter = new(scene, new Tf2DemoSalvage.Presentation.FrameLedger(), NullLogger.Instance)
        {
            Source = new Arrivals([new(ModelPrecache.TableName, 9, Hat, Preload: true, Tick: 900)]),
        };

        presenter.Show(tick, new Tf2DemoSalvage.Presentation.MomentView(tick, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f));

        (assets.Geometry(Hat) is not null).ShouldBe(loads);
    }

    /// <summary>A source with no entities and one precache record.</summary>
    private sealed class Arrivals(IReadOnlyList<PrecacheArrival> precached) : IMomentSource
    {
        public float IntervalPerTick => 0.015f;

        public int? Recorder => null;

        public IReadOnlyList<PrecacheArrival> Precached => precached;

        public void PlayersAt(double tick, ICollection<ScenePlayer> into, bool interpolating = true) => into.Clear();

        public void PropsAt(double tick, ICollection<SceneProp> into, int? viewEntity = null, bool interpolating = true) => into.Clear();

        public int? RoundStateAt(double tick) => null;

        public void OnNewModel(int entityIndex, IReadOnlyList<bool> looping, bool staticProp, Func<int, bool>? sequenceLoops = null)
        {
        }
    }
}
