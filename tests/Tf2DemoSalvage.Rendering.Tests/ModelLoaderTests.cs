using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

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

    /// <summary>A wire model name other than the drawn path, as a path rewritten for drawing leaves it.</summary>
    private const string Other = "models/weapons/w_models/w_other.mdl";

    /// <summary>
    /// The level behind the models, of which nothing here is asked. Each test loads its own, since a loader changes it, and
    /// `cp_process_final` took some ten seconds for each of the 22 (2026-12-26).
    /// </summary>
    private const string AnyLevel = $"maps/{MapCache.SmallMap}.bsp";

    private static MapAssets Level(params string[] dynamicModels) =>
        MapAssets.Load(
            File.ReadAllBytes(GameInstall.RequireFile(AnyLevel)),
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
    /// The same for a corpse (B1037): the client that kills him is the first to ask for his model, on whatever thread it runs, and has his ragdoll and the
    /// length of his death in that call, so none is left without physics for a model not read yet. A corpse's model is his class's, which the server
    /// precached (`CreateTFRagdoll`, `c_tf_player.cpp:719`), never a dynamic one.
    /// </summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void Geometry_ACorpseWhoseModelNothingHasRead_HasItsRagdollInTheAskingCall()
    {
        const string soldier = "models/player/soldier.mdl";
        MapAssets assets = Level();
        CorpseBodies bodies = new() { Geometry = new ModelLoader(assets).Geometry, ClassModels = static () => static _ => soldier };
        SceneProp dead = new(
            9, soldier, SceneModelKind.Studio, new ScenePose(), ClassName: RagdollProps.RagdollClassName) { DeathSequence = RagdollDeath.HeadshotSequence };

        assets.Geometry(soldier).ShouldBeNull("the control: the level did not load it");
        bodies.DeathSeconds(dead).ShouldNotBeNull().ShouldBeGreaterThan(1f);
        CorpseSeed still = bodies.Seed(dead with { DeathSequence = null }, 1, 0.015f, ClientClock.None).ShouldNotBeNull();
        still.Shape.Elements.Count.ShouldBeGreaterThan(10);
        still.Limbs.ShouldBeNull("the control: nobody said how he moved");

        // B1394: what a dissolving one glows from moves as his death animation does; the control, one that plays none, stands.
        float Moved(string? sequence)
        {
            SceneProp dying = dead with { DeathSequence = sequence, FirstTick = 100 };
            CorpseBody body = new() { Entity = dying.EntityIndex, Died = 100, Corpse = 0, FadeTime = 0f, Waiting = dying };
            Vector3[] At(int tick) =>
                [.. bodies.Boxes(body, [], new PhysicsFrame(tick, tick * 0.015f, 0.015f, 0.015f, ClientClock.None)).ShouldHaveSingleItem().Boxes.Select(static box => box.Within(new Vector3(0.5f)))];

            return At(100).Zip(At(140), Vector3.Distance).Max();
        }

        Moved(RagdollDeath.DissolveSequence).ShouldBeGreaterThan(20f);
        Moved(null).ShouldBe(0f);

        // B1227: with other pose parameters 0.05 seconds before, his limbs swing, by body; with the same ones none does.
        int standing = assets.Geometry(soldier).ShouldNotBeNull().Skinned.ShouldNotBeNull().Find("stand_PRIMARY");
        standing.ShouldBeGreaterThan(0, "the control: a sequence that aims, by autolayer, where the first does not");

        CorpseSeed Swung(float before, float now)
        {
            ScenePose pose = new()
            {
                Sequence = standing,
                PoseParameters = [.. Enumerable.Repeat(0.9f, 16)],
                HostBones = PlayerBoneState.None with { Swing = new LimbSwing([.. Enumerable.Repeat(before, 16)], [.. Enumerable.Repeat(now, 16)], 0f) },
            };

            return bodies.Seed(dead with { DeathSequence = null, Pose = pose }, 1, 0.015f, ClientClock.None).ShouldNotBeNull();
        }

        Swung(0.6f, 0.6f).Limbs.ShouldNotBeNull().Max(static limb => limb.Spin.Length()).ShouldBeLessThan(0.1f);
        CorpseSeed swung = Swung(0.5f, 0.6f);
        (Vector3 Velocity, Vector3 Spin)[] limbs = [.. swung.Limbs.ShouldNotBeNull()];
        limbs.Max(static limb => limb.Spin.Length()).ShouldBeGreaterThan(20f, "a tenth of the aim's 90 degrees either way is 18 in 0.05 seconds");

        // The way it goes: from where he was to where he is.
        CorpseSeed was = Swung(0.5f, 0.5f);
        limbs.Max(static limb => limb.Velocity.Length()).ShouldBeGreaterThan(5f, "the control");
        for (int body = 0; body < limbs.Length; body++)
        {
            Vector3.Distance(limbs[body].Velocity, (swung.Start[body].Position - was.Start[body].Position) / 0.05f).ShouldBeLessThan(0.1f);
        }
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
    private static int Frame(MomentScene scene, int tick, params SceneProp[] props) => Frame(scene, tick, null, props);

    /// <summary><see cref="Frame(MomentScene, int, SceneProp[])"/>, each slot's occupant naming <paramref name="wire"/> or, with none, its listed prop's model.</summary>
    private static int Frame(MomentScene scene, int tick, string? wire, params SceneProp[] props)
    {
        MomentInfo info = First with
        {
            Tick = tick,
            CurrentTick = tick,
            EntityModel = entity => props.FirstOrDefault(prop => prop.EntityIndex == entity && !prop.FirstPerson) is { } own
                ? wire ?? own.ModelPath
                : null,
        };
        // The render frame's own step, before what it references (`MomentPresenter.NextFrame`).
        _ = scene.StepLoads();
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
            File.ReadAllBytes(GameInstall.RequireFile(AnyLevel)),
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
    /// `CRefCountedModelIndex::Set`, ivmodelinfo.h:246-258). The occupant is compared by its WIRE model, which a drawn path
    /// rewritten for drawing need not match (review 3, Fable): "rewritten" draws the medkit for a wire model of another name.
    /// </summary>
    [TestCase("kept", null, false, TestName = "Step_AModelOnlyADormantOrNoDrawEntityNames_StaysLoaded")]
    [TestCase("kept", Other, false, TestName = "Step_AModelDrawnUnderAnotherWireName_StaysLoadedWhileItsEntityHoldsIt")]
    [TestCase("deleted", null, true, TestName = "Step_AModelWhoseEntityWasDeleted_Unloads")]
    [TestCase("changed", null, true, TestName = "Step_AModelWhoseEntityChangedModel_Unloads")]
    [Category(TestCategories.MutationHeavy)]
    public void Step_AModelItsEntityLeftTheLists_StaysWhileTheEntityHoldsIt(string left, string? wire, bool unloads)
    {
        long now = 0;
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit), () => now);
        int medkit = MedkitProp.EntityIndex;
        MomentInfo info = First with { Tick = 3, CurrentTick = 3 };
        string named = wire ?? Medkit;

        Frame(scene, 1, wire, MedkitProp);
        Frame(scene, 2, wire, MedkitProp);
        scene.Build([], [], left switch
        {
            "kept" => info with { EntityModel = entity => entity == medkit ? named : null },
            "deleted" => info with { EntityModel = _ => null },
            _ => info with { EntityModel = entity => entity == medkit ? "models/props/changed.mdl" : null },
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
    /// **A render frame steps the loader while a seek's pre-roll runs, a paused one included** (D283 group G): the loader is
    /// the engine's, on the wall clock, so a frame between the pre-roll's batches is a frame, and what it finishes is not held
    /// back by D279's freeze. The control: the paused frame with no pre-roll holds it back.
    /// </summary>
    [TestCase(true, 1, TestName = "NextFrame_PausedWhileASeeksPreRollRuns_DrawsTheLoadItFinishes")]
    [TestCase(false, 0, TestName = "NextFrame_PausedWithNoPreRoll_HoldsTheLoadBack")]
    [Category(TestCategories.MutationHeavy)]
    public void NextFrame_APausedFrameFinishingALoad_DrawsItOnlyDuringAPreRoll(bool rebuilding, int drawn)
    {
        (MomentScene scene, ModelLoader _) = Scene(Level(Medkit), () => 0);
        Tf2DemoSalvage.Presentation.MomentPresenter presenter = new(scene, new Tf2DemoSalvage.Presentation.FrameLedger(), NullLogger.Instance);

        Frame(scene, 1, MedkitProp).ShouldBe(0, "pending");

        // As a seek's `BeginRebuild` sets it, and its landing clears it.
        presenter.ShowsSkipFrames = rebuilding;
        presenter.NextFrame(null, viewerPaused: true);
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
            File.ReadAllBytes(GameInstall.RequireFile(AnyLevel)),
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
        _ = scene.StepLoads();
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
    /// **A level load's entry stamped past a later packet holds nothing back** (review 3, Fable): the record is in read order
    /// with raw ticks. The control: the same arrival behind a mid-match entry stamped later waits for its tick.
    /// </summary>
    [TestCase(true, true, TestName = "Arrive_AnArrivalAfterASignonEntryStampedLater_LoadsAtItsTick")]
    [TestCase(false, false, TestName = "Arrive_AnArrivalAfterAMidMatchEntryStampedLater_Waits")]
    [Category(TestCategories.MutationHeavy)]
    public void Arrive_AnEntryStampedPastTheNext_HoldsBackOnlyWhenNotTheLevelsLoad(bool signon, bool loads)
    {
        MapAssets assets = Level();

        new ModelLoader(assets).Arrive(
        [
            new(ModelPrecache.TableName, 8, Medkit, Preload: false, Tick: 5_000, Signon: signon),
            new(ModelPrecache.TableName, 9, Hat, Preload: true, Tick: 900),
        ], 1_000);

        (assets.Geometry(Hat) is not null).ShouldBe(loads);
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

        public void PlayersInto(IList<ScenePlayer> into) => into.Clear();

        public void PropsInto(IList<SceneProp> into) => into.Clear();
    }
}
