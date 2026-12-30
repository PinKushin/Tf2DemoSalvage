using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// What a frame's beams, sprite trails and ropes are built against, as it left the view (D214): the entity an
/// <c>EHANDLE</c> names now (<c>CBaseHandle::Get</c>), <c>ComputeBeamEntPosition</c> for a beam end,
/// <c>CSpriteTrail::GetRenderOrigin</c> (`SpriteTrail.cpp:537-553`) and <c>CalculateEndPointAttachment</c>
/// (`c_rope.cpp:1923-1967`).
/// </summary>
/// <remarks>
/// The demo is `SyntheticRocket`'s (D38, D213): a rocket in slot 40 flying +x at 64 up, at (150, 0, 64) on tick 110, and
/// a bystander in slot 7; the player tests use a `SyntheticEffects` demo with a `CTFPlayer` in slot 1. **Building a strip is Scene's and has its own suites**
/// (`EntityBeamsConformanceTests`, `EntityTrailsConformanceTests`, `EntityRopesConformanceTests`); asserted here is where
/// the presenter says each end is, and that a beam is built from this frame's camera and this map's materials.
///
/// **Not here:** the frame time a rope and a beam's noise are stepped by, a rope's impulses and shakes and the holiday
/// lights, which need a rope that simulates; and a dormant rope end, which needs a demo that leaves an entity's PVS.
/// </remarks>
public sealed class EffectEntitiesTests
{
    private const int Tick = 110;
    private const int Rocket = SyntheticRocket.RocketEntityIndex;
    private const int Player = 1;
    private const int NoHandle = (1 << 21) - 1;
    private const string Shaft = "sprites/glow_test02.vmt";

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly DemoMoments Timeline = Hosted.Build(SyntheticRocket.DemoOverTicks(
        0.015f, SyntheticRocket.Model, [(100, 0f, 0f, 64f), (110, 150f, 0f, 64f), (120, 300f, 0f, 64f)]));

    /// <summary>A demo with a player in it, who is no prop.</summary>
    private static readonly DemoMoments Players = Hosted.Build(SyntheticEffects.Demo(
        [new(Player, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(10f, 20f, 30f, 2))],
        [],
        [],
        [],
        new SyntheticEffects.Effect(200, "CTETFBlood", new Dictionary<string, Core.Schema.PropertyValue>(StringComparer.Ordinal))));

    private static readonly FreeCamera Camera = new() { Origin = (500f, 0f, 50f), Angles = (0f, 180f, 0f) };

    private static readonly SceneProp RocketProp = new(
        Rocket, SyntheticRocket.ModelPath, SceneModelKind.Studio, new ScenePose { X = 150f, Y = 0f, Z = 64f });

    private static readonly SceneProp PlayerProp = new(
        Player, "models/player/soldier.mdl", SceneModelKind.Studio, new ScenePose { X = 10f, Y = 20f, Z = 30f });

    /// <summary>The handle that names a slot's occupant at the tick: its serial above the eleven bits of its index.</summary>
    private static int Handle(int slot, int serialOff = 0)
    {
        Hosted.Host(slot == Player ? Players : Timeline).ShouldNotBeNull().Table.ShouldNotBeNull().TryGet(slot, out EntityState? state).ShouldBeTrue();

        return ((state.SerialNumber + serialOff) << 11) | slot;
    }

    private static EffectEntityFrame Frame(params SceneProp[] drawn) =>
        new(null, Tick, Camera, drawn, 1280, 0, Hosted.Host(drawn.Contains(PlayerProp) ? Players : Timeline));

    private static EffectEntityMap Map(bool sprites = true) => new(
        sprites
            ? new Dictionary<string, EngineSprite>(StringComparer.OrdinalIgnoreCase)
            {
                [Shaft] = new EngineSprite(
                    new ParticleMaterial(new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true), [], SpriteBlend.Translucent),
                    128,
                    128,
                    SpriteOrientation.Parallel,
                    SpriteExtents.Of(128, 128, origin: null),
                    (0.5f, 0.5f, 0.5f, 0.75f),
                    IgnoresVertexColors: true),
            }
            : null,
        LevelLighting.Unlit(new RecordingLogger()),
        Empty);

    /// <summary>A presenter that has built one frame over the drawn props, so its ends can be asked for.</summary>
    private static (EffectEntities Effects, FakePosedEntities Models) Built(params SceneProp[] drawn)
    {
        FakePosedEntities models = new();
        EffectEntities effects = new(models, new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();

        effects.BuildOver(Frame(drawn), Map(), forward, right, up, static _ => 1f);

        return (effects, models);
    }

    private static (Vector3 Forward, Vector3 Right, Vector3 Up) Axes() => (-Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

    private static SceneProp Spotlight() => new(
        EntityIndex: 530,
        ModelPath: Shaft,
        Kind: SceneModelKind.Sprite,
        Pose: new ScenePose
        {
            Z = 100f,
            RenderMode = RenderModes.TransTexture,
            RenderAlpha = 64,
            RenderColor = ((byte)255, (byte)255, (byte)255),
            Beam = new SceneBeam(
                Type: EntityBeams.BeamPoints,
                Flags: BeamDraw.ShadeOutFlag | BeamDraw.NoTileFlag,
                EntityCount: 2,
                Ends: [.. Enumerable.Repeat((NoHandle, 0), SceneBeam.MaximumEnds)],
                HaloIndex: 0,
                HaloScale: 60f,
                Width: 64f,
                EndWidth: 30f,
                FadeLength: 100f,
                Amplitude: 0f,
                StartFrame: 0f,
                Speed: 0f,
                FrameRate: 0f,
                HdrColourScale: 1f,
                Frame: 0f,
                EndPosition: (0f, 0f, 0f),
                MinDxLevel: 90),
        },
        ClassName: "CBeam");

    [Test]
    public void BuildOver_ABeamInTheMoment_IsBuiltFromTheFramesCameraAndTheMapsSprites()
    {
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        EffectEntityMap map = Map();

        IReadOnlyList<ParticleBatch> built = effects.BuildOver(Frame(Spotlight()), map, forward, right, up, static _ => 1f);

        IReadOnlyList<ParticleBatch> beside = new EntityBeams().Build(
            [Spotlight()],
            new BeamView(new Vector3(500f, 0f, 50f), forward, right, up),
            map.SpriteMaterials.ShouldNotBeNull(),
            static one => one.Pose,
            static (_, _, _) => null,
            static _ => 1f,
            Tick * 0.015f,
            0f);

        beside.SelectMany(static batch => batch.Corners).ShouldNotBeEmpty("the control: the spotlight draws from here");
        built.SelectMany(static batch => batch.Corners).ShouldBe(beside.SelectMany(static batch => batch.Corners));
    }

    /// <summary>
    /// A beam that stands still goes through the map's tree once, however many views ask for it and place it, in this frame and the next: the main one, the
    /// sky's, a water view and a monitor each hand on whose box it is (`RenderableChanged`, `clientleafsystem.cpp:1274`; B1217). One that moves goes again.
    /// </summary>
    [Test]
    public void BuildOver_AStillBeamInEveryViewOfTwoFrames_GoesThroughTheTreeOnce()
    {
        ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = Camera.Basis();
        BspLeafTree tree = OneWayLeaves.Tree();
        FakePosedEntities models = new();
        EffectEntities effects = new(models, new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        SceneProp moved = Spotlight() with { Pose = Spotlight().Pose with { Z = 120f } };

        Frames(Spotlight()).ShouldBe(1);
        Frames(moved).ShouldBe(2, "the control: a beam that changed");

        long Frames(SceneProp beam)
        {
            for (int frame = 0; frame < 2; frame++)
            {
                RenderableView view = new([OneWayLeaves.Above], default, Camera.Origin, r, u, f, Camera, 1, 1024f);

                models.WorldView = new CollationView(
                    default,
                    new RenderableViews(
                        [OneWayLeaves.Above], [OneWayLeaves.Above], default, [view], [new MonitorRenderableView(view with { ViewId = 2 }, 0)], SkyCamera: Camera),
                    tree);

                effects.BuildOver(Frame(beam), Map(), forward, right, up, static _ => 1f).ShouldNotBeEmpty("the main view");
                effects.SkyBuilt.ShouldNotBeEmpty("the sky's");
                effects.WaterBuilt.ShouldHaveSingleItem().ShouldNotBeEmpty("the water's");
                effects.MonitorsBuilt.ShouldHaveSingleItem().ShouldNotBeEmpty("the monitor's");
            }

            return effects.BoxesWalked;
        }
    }

    /// <remarks>
    /// **Built every frame, so built without garbage** (B599): the callbacks were new delegates per frame (the parent
    /// lookup one per prop placed), the holiday check a closure, the props walked through a boxed enumerator per builder,
    /// and the result a fresh array. Warmed once, then built again for the same frame with a trail (which places through the
    /// parent lookup and draws nothing yet): nothing allocated. The render log has Debug off, as the viewer runs.
    /// </remarks>
    [Test]
    public void BuildOver_ATrailFrameBuiltAgain_AllocatesNothing()
    {
        EffectEntities effects = new(new FakePosedEntities(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        EffectEntityMap map = Map();
        EffectEntityFrame frame = Frame(Trail(NoHandle));

        _ = effects.BuildOver(frame, map, forward, right, up, Sees);

        long before = GC.GetAllocatedBytesForCurrentThread();
        _ = effects.BuildOver(frame, map, forward, right, up, Sees);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        bytes.ShouldBe(0L);

        static float Sees(GlowQuery query) => 1f;
    }

    /// <remarks>
    /// **The ropes' Christmas is the drawn host's** (B848 review 1, Fable, Sonnet): `TF_IsHolidayActive` reads
    /// `tf_forced_holiday` when asked (`tf_gamerules.cpp:1030-1060`). Christmas (3) forced lights them; every holiday held
    /// off (`tf_force_holidays_off`, read before the calendar) does not, on any date; nor does no host.
    /// </remarks>
    [Test]
    public void ChristmasActive_AsTheHostsServerForcesIt_FollowsItsConVars()
    {
        (EffectEntities.ChristmasActive(Forcing("tf_forced_holiday", "3")),
            EffectEntities.ChristmasActive(Forcing("tf_force_holidays_off", "1")),
            EffectEntities.ChristmasActive(null)).ShouldBe((true, false, false));

        static DemoHost Forcing(string name, string value) =>
            Hosted.At(SyntheticPlayer.DemoWithMessagesAt((10, [new Core.Net.SetConVarMessage([new(name, value)])])), 10);
    }

    /// <remarks>
    /// **A beam's build allocates nothing either** (B612). Measured 176 bytes a frame on 2026-10-29, location never found;
    /// on 2026-11-15 the spotlight's second build allocates none while it draws (the control). An array allocated at the
    /// top of the build reddens this.
    /// </remarks>
    [Test]
    public void BuildOver_ABeamFrameBuiltAgain_AllocatesNothing()
    {
        EffectEntities effects = new(new FakePosedEntities(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        EffectEntityMap map = Map();
        EffectEntityFrame frame = Frame(Spotlight());

        _ = effects.BuildOver(frame, map, forward, right, up, Sees);

        long before = GC.GetAllocatedBytesForCurrentThread();
        IReadOnlyList<ParticleBatch> built = effects.BuildOver(frame, map, forward, right, up, Sees);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;

        built.Sum(static batch => batch.Corners.Count).ShouldBeGreaterThan(0, "the control: the beam draws");
        bytes.ShouldBe(0L);

        static float Sees(GlowQuery query) => 1f;
    }

    /// <remarks>
    /// **The models' last world views cull a beam** (`C_Beam` is a leaf-system renderable), read from the same
    /// <see cref="IPosedEntities"/> the presenter is built over, so no caller can forget them: a view whose frustum sees nothing
    /// draws no spotlight; the control, the same frame with a view that lists the one leaf and an unbuilt frustum, draws it.
    /// </remarks>
    [Test]
    public void BuildOver_ABeamTheWorldViewCannotSee_DrawsNothing()
    {
        FakePosedEntities models = new();
        EffectEntities effects = new(models, new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        EffectEntityMap map = Map();
        EffectEntityFrame frame = Frame(Spotlight());

        List<DetailSpriteVertex> Corners(ViewFrustum frustum)
        {
            models.WorldView = new CollationView(frustum, new RenderableViews([0], null, default), null);

            return [.. effects.BuildOver(frame, map, forward, right, up, static _ => 1f).SelectMany(static batch => batch.Corners)];
        }

        Corners(default).ShouldNotBeEmpty("the control: a view that sees the leaf draws it");
        Corners(ViewFrustum.Nothing).ShouldBeEmpty();
    }

    /// <remarks>
    /// **A beam is drawn by the main view's no-Z pass, at its own place** (B734): `CBeam::IsTransparent` and `IgnoresZBuffer`
    /// are always true (`beam_shared.cpp:1039`, `beam_shared.h:175`), so the spotlight's shaft and its halo are one renderable
    /// placed at the second of the view's leaves, every batch in `DrawNoZBufferTranslucentRenderables`.
    /// </remarks>
    [Test]
    public void BuildOver_ABeamTheWorldViewCollates_IsPlacedInTheNoDepthPass()
    {
        FakePosedEntities models = new() { WorldView = new CollationView(default, new RenderableViews([4, 0], null, default), null) };
        EffectEntities effects = new(models, new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();

        IReadOnlyList<ParticleBatch> batches = effects.BuildOver(Frame(Spotlight()), Map(), forward, right, up, static _ => 1f);

        batches.ShouldNotBeEmpty();
        batches.ShouldAllBe(batch => batch.Pass == ParticlePass.IgnoresDepth && batch.Placement!.Value.Place == 1);
        batches.Select(batch => batch.Placement!.Value.Renderable).Distinct().ShouldHaveSingleItem("the shaft and its halo are one");
    }

    /// <remarks>
    /// **The main view's trails go to its walk, each at its own place** (B734): a `kRenderTransAdd` trail that moved 95 units
    /// over ten ticks draws one batch, placed at the second of the view's leaves — every box is in leaf 0 with no tree. The
    /// control is the same frames with no world view, where no walk ran and nothing is placed.
    /// </remarks>
    [Test]
    public void BuildOver_ATrailTheWorldViewCollates_IsPlacedAtItsLeaf()
    {
        IReadOnlyList<ParticleBatch> Second(CollationView? view)
        {
            FakePosedEntities models = new() { WorldView = view };
            EffectEntities effects = new(models, new RecordingLogger());
            (Vector3 forward, Vector3 right, Vector3 up) = Axes();
            SceneProp trail = Trail(NoHandle) with { ModelPath = Shaft };

            trail = trail with { Pose = trail.Pose with { RenderMode = RenderModes.TransAdd } };
            _ = effects.BuildOver(Frame(trail), Map(), forward, right, up, static _ => 1f);

            SceneProp moved = trail with { Pose = trail.Pose with { X = 100f } };

            return effects.BuildOver(Frame(moved) with { Tick = Tick + 10 }, Map(), forward, right, up, static _ => 1f);
        }

        Second(new CollationView(default, new RenderableViews([4, 0], null, default), null))
            .ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1);
        Second(null).ShouldHaveSingleItem().Placement.ShouldBeNull();
    }

    /// <remarks>
    /// **Each sub-view hands its trails to its own walk** (B734): the same trail as above, listed by the sky, a water view and
    /// a monitor but not the main view, is placed in each at leaf 0's index in that view's own list — 1, 2 and 3.
    /// </remarks>
    [Test]
    public void BuildOver_ATrailEachSubViewCollates_IsPlacedAtItsIndexInThatViewsOwnList()
    {
        ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = Camera.Basis();
        FakePosedEntities models = new()
        {
            WorldView = new CollationView(
                default,
                new RenderableViews(
                    [], [4, 0], default,
                    [new RenderableView([5, 6, 0], default, Camera.Origin, r, u, f, Camera, 1, 1024f)],
                    SkyCamera: Camera,
                    Monitors: [new MonitorRenderableView(new RenderableView([7, 8, 9, 0], default, Camera.Origin, r, u, f, Camera, 2, 1024f), 0)]),
                null),
        };
        EffectEntities effects = new(models, new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        SceneProp trail = Trail(NoHandle) with { ModelPath = Shaft };

        trail = trail with { Pose = trail.Pose with { RenderMode = RenderModes.TransAdd } };
        _ = effects.BuildOver(Frame(trail), Map(), forward, right, up, static _ => 1f);

        SceneProp moved = trail with { Pose = trail.Pose with { X = 100f } };

        effects.BuildOver(Frame(moved) with { Tick = Tick + 10 }, Map(), forward, right, up, static _ => 1f)
            .ShouldBeEmpty("the main view lists no leaf of it");

        effects.SkyBuilt.ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1);
        effects.WaterBuilt.ShouldHaveSingleItem().ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(2);
        effects.MonitorsBuilt.ShouldHaveSingleItem().ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(3);
    }

    /// <remarks>
    /// **The monitor's own water views are built before its world, the main view's after the 3D sky** (B711): the monitors
    /// draw before the scene (`viewrender.cpp:2074-2081`), and `ViewDrawScene( …, VIEW_MONITOR )`'s `DrawWorldAndEntities`
    /// draws its water views ahead of its world view (`:5907-5949`); then the sky view (`:4869-5030`), the main view's water
    /// views and the main view. Every beam draw takes its noise from `beamRandom`, so each view's strips are built in that
    /// order, and each build asks its own view's glow gate first.
    /// </remarks>
    [Test]
    public void BuildOver_AMonitorWithItsOwnWaterView_BuildsThatViewBeforeTheMonitorsWorld()
    {
        const int MonitorsWater = 1;
        const int MainsWater = 2;

        FakePosedEntities models = new();
        EffectEntities effects = new(models, new RecordingLogger());
        List<int> asked = [];
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();

        effects.ViewGlows = view =>
        {
            asked.Add(view);

            return static _ => 1f;
        };

        models.WorldView = new CollationView(
            default,
            new RenderableViews(
                [0], [0], default, [View(MonitorsWater), View(MainsWater)],
                [new MonitorRenderableView(View(RenderableViews.MonitorGlowView), 1)],
                SkyCamera: Camera),
            null);

        effects.BuildOver(Frame(), Map(), forward, right, up, static _ => 1f);

        asked.ShouldBe([MonitorsWater, RenderableViews.MonitorGlowView, RenderableViews.SkyGlowView, MainsWater]);
    }

    /// <remarks>
    /// **Each camera's water views, then its world, camera by camera** (B715): `DrawMonitors` runs every active camera in
    /// its walk's order (`viewrender.cpp:3274-3290`), each a whole `ViewDrawScene` whose `DrawWorldAndEntities` draws its own
    /// water views before its world view. So the first camera's water view and world, then the second's, then the 3D sky and
    /// the main view's water view.
    /// </remarks>
    [Test]
    public void BuildOver_TwoMonitorsEachWithAWaterView_BuildsEachCamerasWaterThenWorldInTheWalksOrder()
    {
        const int FirstsWater = 1;
        const int SecondsWater = 2;
        const int MainsWater = 3;

        FakePosedEntities models = new();
        EffectEntities effects = new(models, new RecordingLogger());
        List<int> asked = [];
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();

        effects.ViewGlows = view =>
        {
            asked.Add(view);

            return static _ => 1f;
        };

        models.WorldView = new CollationView(
            default,
            new RenderableViews(
                [0], [0], default, [View(FirstsWater), View(SecondsWater), View(MainsWater)],
                [new MonitorRenderableView(View(RenderableViews.MonitorGlowView), 1),
                 new MonitorRenderableView(View(RenderableViews.MonitorGlowView), 1)],
                SkyCamera: Camera),
            null);

        effects.BuildOver(Frame(), Map(), forward, right, up, static _ => 1f);

        asked.ShouldBe([
            FirstsWater, RenderableViews.MonitorGlowView, SecondsWater, RenderableViews.MonitorGlowView,
            RenderableViews.SkyGlowView, MainsWater]);
        effects.MonitorsBuilt.Count.ShouldBe(2);
        effects.WaterBuilt.Count.ShouldBe(3, "every water view built, at its place in the list");
    }

    /// <summary>A view at the test camera with a glow identity of its own.</summary>
    private static RenderableView View(int id)
    {
        ((float X, float Y, float Z) ahead, (float X, float Y, float Z) across, (float X, float Y, float Z) above) = Camera.Basis();

        return new RenderableView([0], default, Camera.Origin, across, above, ahead, Camera, id, 1024f);
    }

    /// <remarks>The result list is reused (B599): a second build of the same frame must hand back the same corners.</remarks>
    [Test]
    public void BuildOver_ABeamBuiltAgain_DrawsTheSameCorners()
    {
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();
        EffectEntityMap map = Map();
        EffectEntityFrame frame = Frame(Spotlight());

        List<DetailSpriteVertex> first = [.. effects.BuildOver(frame, map, forward, right, up, static _ => 1f).SelectMany(static batch => batch.Corners)];
        List<DetailSpriteVertex> again = [.. effects.BuildOver(frame, map, forward, right, up, static _ => 1f).SelectMany(static batch => batch.Corners)];

        first.ShouldNotBeEmpty("the control: the spotlight draws from here");
        again.ShouldBe(first);
    }


    [Test]
    public void BeamEnd_AHandleWhoseSerialIsTheSlotsOccupants_IsThatEntitysOrigin()
    {
        (EffectEntities effects, _) = Built(RocketProp);

        effects.BeamEnd(Handle(Rocket), 0, hitboxes: false).ShouldBe(new Vector3(150f, 0f, 64f));
    }

    [Test]
    public void BeamEnd_AHandleWithAnotherSerial_IsNotFound()
    {
        (EffectEntities effects, _) = Built(RocketProp);

        effects.BeamEnd(Handle(Rocket, serialOff: 1), 0, hitboxes: false).ShouldBeNull("CBaseHandle::Get: the serial decides");
        effects.BeamEnd(NoHandle, 0, hitboxes: false).ShouldBeNull();
    }

    /// <summary>
    /// An end the frame does not draw is where the client holds it (B1213): `ComputeBeamEntPosition` asks for the entity and nothing more
    /// (`view_beams.cpp:218-270`), and a turning spotlight's end, a `C_SpotlightEnd`, never draws.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void BeamEnd_AnEntityTheFrameDidNotDraw_IsWhereTheClientHoldsIt(bool hitboxes)
    {
        (EffectEntities effects, _) = Built(Spotlight());
        ClientEntity rocket = Hosted.Host(Timeline).ShouldNotBeNull().Entities.ShouldNotBeNull().Get(Rocket).ShouldNotBeNull();
        (float x, float y, float z) = rocket.AbsOrigin;

        effects.BeamEnd(Handle(Rocket), 0, hitboxes).ShouldBe(new Vector3(x, y, z));
        new Vector3(x, y, z).Length().ShouldBeGreaterThan(1f, "the control: it is somewhere");
    }

    /// <summary>And carried by what it hangs on, as the lighthouse's end is by its turning lamp (B1213): the child is 100 ahead of a parent turned 90.</summary>
    [Test]
    public void BeamEnd_AChildThatIsNotDrawn_TurnsWithItsParent()
    {
        const int Parent = 41, Child = 40;
        DemoMoments turned = Hosted.Build(SyntheticEffects.Demo(
            [new(Parent, SyntheticEffects.SolidClass, Placed(0, 0f, 90f)), new(Child, SyntheticEffects.SolidClass, Placed((Parent << 11) | Parent, 100f, 0f))],
            [],
            [],
            []));
        DemoHost host = Hosted.Host(turned).ShouldNotBeNull();
        host.Table.ShouldNotBeNull().TryGet(Child, out EntityState? state).ShouldBeTrue();
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());

        effects.Take(new EffectEntityFrame(null, Tick, Camera, [], 1280, 0, host));

        Vector3.Distance(effects.BeamEnd((state.SerialNumber << 11) | Child, 0, hitboxes: false).ShouldNotBeNull(), new Vector3(0f, 100f, 0f))
            .ShouldBeLessThan(0.001f);

        static Dictionary<string, Core.Schema.PropertyValue> Placed(int parent, float x, float yaw) => new(StringComparer.Ordinal)
        {
            ["DT_BaseObject.m_vecOrigin"] = Core.Schema.PropertyValue.FromVector(x, 0f, 0f),
            ["DT_BaseObject.m_angRotation"] = Core.Schema.PropertyValue.FromVector(0f, yaw, 0f),
            ["DT_BaseEntity.moveparent"] = Core.Schema.PropertyValue.FromInt(parent == 0 ? (1 << 21) - 1 : parent),
        };
    }

    [Test]
    public void BeamEnd_AnAttachmentThePosedEntityHas_IsTheAttachment()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(RocketProp);

        models.Numbered[(Rocket, 2)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        effects.BeamEnd(Handle(Rocket), 2, hitboxes: false).ShouldBe(new Vector3(1f, 2f, 3f));
    }

    [Test]
    public void BeamEnd_OnHitboxes_IsThePointNearestWhereTheCameraWas()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(RocketProp);

        models.Numbered[(Rocket, 2)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));
        models.Nearest[(Rocket, 2)] = new Vector3(7f, 8f, 9f);

        effects.BeamEnd(Handle(Rocket), 2, hitboxes: true).ShouldBe(new Vector3(7f, 8f, 9f), "not the attachment of that number");
        models.LastViewer.ShouldBe(new Vector3(500f, 0f, 50f), "MainViewOrigin()");
    }

    [Test]
    public void BeamEnd_APlayer_IsTheMiddleOfHisHull()
    {
        (EffectEntities effects, _) = Built(PlayerProp);

        effects.BeamEnd(Handle(Player), 0, hitboxes: false)
            .ShouldBe(new Vector3(10f, 20f, 30f + PlayerHull.CenterHeight(null)), "player origins are at their feet");
    }

    private static SceneProp Trail(int attachedTo, int attachment = 0, int? parent = null) => new(
        600,
        "sprites/trail.vmt",
        SceneModelKind.Sprite,
        new ScenePose
        {
            X = 5f,
            Y = 6f,
            Z = 7f,
            SpriteTrail = new SceneSpriteTrail(1f, 8f, 0f, 0f, 1f, 0f, (0f, 0f, 0f), 1f, attachedTo, attachment),
        },
        AttachedTo: parent);

    [Test]
    public void TrailOrigin_ATrailAttachedToADrawnEntity_IsItsAttachmentOrItsOrigin()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(RocketProp);

        effects.TrailOrigin(Trail(Handle(Rocket), 1)).ShouldBe(new Vector3(150f, 0f, 64f), "an attachment that does not exist");

        models.Numbered[(Rocket, 1)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        effects.TrailOrigin(Trail(Handle(Rocket), 1)).ShouldBe(new Vector3(1f, 2f, 3f));
    }

    /// <remarks>
    /// <c>if ( ent )</c> asks whether the client holds it, never whether it is drawn (`SpriteTrail.cpp:542-550`; B1254): the
    /// rocket no view is handed is where the client has it, (300, 0, 64) at the demo's end.
    /// </remarks>
    [Test]
    public void TrailOrigin_AnEntityNotDrawn_IsItsHeldPlaceUnlessTheClientDoesNotHoldIt()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(Spotlight());

        effects.TrailOrigin(Trail(Handle(Rocket))).ShouldBe(new Vector3(300f, 0f, 64f));
        effects.TrailOrigin(Trail(Handle(Rocket, serialOff: 1))).ShouldBeNull("CBaseHandle::Get fails on the serial: it stays where it was");

        models.Parents[77] = new SceneProp(77, "*3", SceneModelKind.Brush, new ScenePose { X = 100f });

        effects.TrailOrigin(Trail(Handle(Rocket, serialOff: 1), parent: 77)).ShouldBe(new Vector3(105f, 6f, 7f), "its own, by a parent that is held");
    }

    /// <remarks>
    /// **An attachment is asked of an entity whether or not it is drawn** (B1254): `ent->GetAttachment` (`Sprite.cpp:824-830`) and
    /// `ComputeBeamEntPosition` (`view_beams.cpp:218-270`) ask only for the entity. The rocket is posed and not drawn here.
    /// </remarks>
    [Test]
    public void SpritePlaceAndBeamEnd_AnEntityPosedAndNotDrawn_AreItsAttachment()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(Spotlight());
        models.Numbered[(Rocket, 1)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));
        models.Nearest[(Rocket, 1)] = new Vector3(7f, 8f, 9f);

        effects.SpritePlace(Glowing(Handle(Rocket), 1)).ShouldBe(new SpritePlace(new Vector3(1f, 2f, 3f), OnViewModel: false));
        effects.TrailOrigin(Trail(Handle(Rocket), 1)).ShouldBe(new Vector3(1f, 2f, 3f));
        effects.BeamEnd(Handle(Rocket), 1, hitboxes: false).ShouldBe(new Vector3(1f, 2f, 3f));
        effects.BeamEnd(Handle(Rocket), 1, hitboxes: true).ShouldBe(new Vector3(7f, 8f, 9f));
    }

    /// <remarks>**And of one no pass posed**, whose bones `GetAttachment` sets up as it is asked (`c_baseanimating.cpp:2088-2134`; B1259).</remarks>
    [Test]
    public void AttachedEffects_OnAnEntityNoPassPosed_AreAtItsAttachment()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(Spotlight());
        models.OnDemand[(Rocket, 1)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        effects.SpritePlace(Glowing(Handle(Rocket), 1)).ShouldBe(new SpritePlace(new Vector3(1f, 2f, 3f), OnViewModel: false));
        effects.TrailOrigin(Trail(Handle(Rocket), 1)).ShouldBe(new Vector3(1f, 2f, 3f));
        effects.BeamEnd(Handle(Rocket), 1, hitboxes: false).ShouldBe(new Vector3(1f, 2f, 3f));
        effects.RopeEnd(Handle(Rocket), 1, playerWeapon: false).ShouldNotBeNull().Position.ShouldBe(new Vector3(1f, 2f, 3f));
    }

    /// <remarks>
    /// **A prop hung from a player the scene does not hold is where the client has it** (B1254): he stands at (10, 20, 30), and it
    /// 100 ahead of him. One whose parent the client lacks too has none, so its own pose is its place (`c_baseentity.cpp:4376-4385`).
    /// </remarks>
    [Test]
    public void AbsolutePose_APropHungFromAPlayerNotInTheScene_IsWhereTheClientHasIt()
    {
        const int Child = 40;
        DemoMoments carried = Hosted.Build(SyntheticEffects.Demo(
            [
                new(Player, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(10f, 20f, 30f, 2)),
                new(Child, SyntheticEffects.SolidClass, new Dictionary<string, Core.Schema.PropertyValue>(StringComparer.Ordinal)
                {
                    ["DT_BaseObject.m_vecOrigin"] = Core.Schema.PropertyValue.FromVector(100f, 0f, 0f),
                    ["DT_BaseEntity.moveparent"] = Core.Schema.PropertyValue.FromInt((Player << 11) | Player),
                }),
            ],
            [],
            [],
            []));
        DemoHost host = Hosted.Host(carried).ShouldNotBeNull();
        host.Entities.ShouldNotBeNull().Get(Child).ShouldNotBeNull().MoveParent.ShouldNotBeNull("the control: it hangs from him");
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());
        SceneProp hung = new(Child, "models/x.mdl", SceneModelKind.Studio, new ScenePose { X = 100f, Skin = 3 }, AttachedTo: Player);

        effects.Take(new EffectEntityFrame(null, Tick, Camera, [hung], 1280, 0, host));

        ScenePose at = effects.AbsolutePose(hung);
        (at.X, at.Y, at.Z, at.Skin).ShouldBe((110f, 20f, 30f, 3));
        effects.AbsolutePose(hung with { EntityIndex = 41, AttachedTo = 99 }).X.ShouldBe(100f);
    }

    /// <remarks>A move parent carries it drawn or not (`CalcAbsolutePosition`, `c_baseentity.cpp:4393-4401`; B1254).</remarks>
    [Test]
    public void TrailOrigin_ATrailAttachedToNothing_IsItsOwnPlaceThroughAParentTheFrameHolds()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(RocketProp);

        effects.TrailOrigin(Trail(NoHandle)).ShouldBe(new Vector3(5f, 6f, 7f));
        effects.TrailOrigin(Trail(NoHandle, parent: 77)).ShouldBeNull("the frame holds no such parent");

        models.Parents[77] = new SceneProp(77, "*3", SceneModelKind.Brush, new ScenePose { X = 100f, RenderMode = RenderModes.None });

        effects.TrailOrigin(Trail(NoHandle, parent: 77)).ShouldBe(new Vector3(105f, 6f, 7f), "a parent that is not drawn");
    }

    private static SceneProp Glowing(int attachedTo, int attachment = 0) => new(
        601,
        "sprites/glow01.vmt",
        SceneModelKind.Sprite,
        new ScenePose
        {
            X = 5f,
            Y = 6f,
            Z = 7f,
            Sprite = SceneSprite.Default with { AttachedTo = attachedTo, Attachment = attachment },
        });

    /// <remarks>
    /// <c>CSprite::GetRenderOrigin</c> (`Sprite.cpp:817-833`): the attached entity's attachment, or its origin when the
    /// attachment does not exist (`c_baseanimating.cpp:2129-2134`). A sprite gib's entity is a gib, never a viewmodel.
    /// </remarks>
    [Test]
    public void SpritePlace_ASpriteAttachedToADrawnEntity_IsItsAttachmentOrItsOrigin()
    {
        (EffectEntities effects, FakePosedEntities models) = Built(RocketProp);

        effects.SpritePlace(Glowing(Handle(Rocket), 1))
            .ShouldBe(new SpritePlace(new Vector3(150f, 0f, 64f), OnViewModel: false), "an attachment that does not exist");

        models.Numbered[(Rocket, 1)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        effects.SpritePlace(Glowing(Handle(Rocket), 1)).ShouldBe(new SpritePlace(new Vector3(1f, 2f, 3f), OnViewModel: false));
    }

    /// <remarks>
    /// <c>if ( m_hAttachedToEntity )</c>: no handle, or one whose serial names an occupant the slot no longer holds, leaves
    /// the sprite at its own origin (null here). An entity the client holds that this moment does not draw answers its held
    /// place, as a dormant entity does: the rocket at the demo's end, (300, 0, 64).
    /// </remarks>
    [Test]
    public void SpritePlace_AnEntityNotDrawn_IsItsHeldPlaceUnlessTheClientDoesNotHoldIt()
    {
        (EffectEntities effects, _) = Built(Spotlight());

        effects.SpritePlace(Glowing(NoHandle)).ShouldBeNull();
        effects.SpritePlace(Glowing(Handle(Rocket, serialOff: 1))).ShouldBeNull("CBaseHandle::Get fails on the serial");
        effects.SpritePlace(Glowing(Handle(Rocket))).ShouldBe(new SpritePlace(new Vector3(300f, 0f, 64f), OnViewModel: false));
    }

    /// <remarks>
    /// **The sprite pass runs before the strips' build, so the frame is taken first** (`Take`): a fresh pass that has built
    /// nothing resolves this frame's rocket, at its origin since it has no attachment 1.
    /// </remarks>
    [Test]
    public void SpritePlace_AfterTakeAndBeforeAnyBuild_ResolvesThisFramesEntity()
    {
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());

        effects.SpritePlace(Glowing(Handle(Rocket), 1)).ShouldBeNull("nothing taken: no demo, no drawn entity");

        effects.Take(Frame(RocketProp));

        effects.SpritePlace(Glowing(Handle(Rocket), 1)).ShouldBe(new SpritePlace(new Vector3(150f, 0f, 64f), OnViewModel: false));
    }

    [Test]
    public void RopeEnd_AnEntityWithTheAttachment_IsTheAttachmentAndTheEntitysForward()
    {
        SceneProp turned = RocketProp with { Pose = RocketProp.Pose with { Yaw = 90f } };
        (EffectEntities effects, FakePosedEntities models) = Built(turned);

        models.Numbered[(Rocket, 3)] = ParticleControlPoint.Unoriented(new Vector3(1f, 2f, 3f));

        RopeEndPoint end = effects.RopeEnd(Handle(Rocket), 3, playerWeapon: false).ShouldNotBeNull();

        end.Position.ShouldBe(new Vector3(1f, 2f, 3f));
        Vector3.Distance(end.Forward, Vector3.UnitY).ShouldBeLessThan(1e-5f, "AngleVectors of the entity's own angles");
    }

    /// <summary>
    /// `m_hEndPoint` is followed whether its entity is drawn or not (`c_rope.cpp:1949-1966`): a rope's last keyframe has no
    /// `ROPE_SIMULATE` and so never is (B1104).
    /// </summary>
    [Test]
    public void RopeEnd_AnEntityThatIsNotDrawn_IsItsOwnPlace()
    {
        (EffectEntities effects, _) = Built();

        effects.RopeEnd(Handle(Rocket), 0, playerWeapon: false).ShouldNotBeNull().Position.ShouldBe(new Vector3(300f, 0f, 64f));
        effects.RopeEnd(Handle(Rocket, serialOff: 1), 0, playerWeapon: false).ShouldBeNull("CBaseHandle::Get fails on the serial");
    }

    /// <summary>A player the view does not draw, its own in first person, is an end as any entity is (`c_rope.cpp:1961-1964`).</summary>
    [Test]
    public void RopeEnd_APlayerThatIsNotDrawn_IsTheMiddleOfHisHull()
    {
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());

        effects.Take(new EffectEntityFrame(null, Tick, Camera, [], 1280, 0, Hosted.Host(Players)));

        effects.RopeEnd(Handle(Player), 0, playerWeapon: false).ShouldNotBeNull().Position
            .ShouldBe(new Vector3(10f, 20f, 30f + PlayerHull.CenterHeight(null)));
    }

    /// <summary>`*pAngles = pEnt->GetAbsAngles()` (`c_rope.cpp:1961-1965`) of an end that is not drawn: its own turn and its move parent's.</summary>
    [Test]
    public void RopeEnd_ATurnedChildThatIsNotDrawn_FacesAsItDoesInTheMap()
    {
        const int Parent = 41, Child = 40;
        DemoMoments turned = Hosted.Build(SyntheticEffects.Demo(
            [new(Parent, SyntheticEffects.SolidClass, Turned(0)), new(Child, SyntheticEffects.SolidClass, Turned((Parent << 11) | Parent))],
            [],
            [],
            []));
        DemoHost host = Hosted.Host(turned).ShouldNotBeNull();
        host.Entities.ShouldNotBeNull().Get(Child).ShouldNotBeNull().MoveParent.ShouldNotBeNull("the control: it is a child");
        host.Table.ShouldNotBeNull().TryGet(Child, out EntityState? state).ShouldBeTrue();
        EffectEntities effects = new(new FakePosedEntities(), new RecordingLogger());

        effects.Take(new EffectEntityFrame(null, Tick, Camera, [], 1280, 0, host));

        Vector3.Distance(effects.RopeEnd((state.SerialNumber << 11) | Child, 0, playerWeapon: false).ShouldNotBeNull().Forward, -Vector3.UnitX)
            .ShouldBeLessThan(0.0001f, "90 and 90");

        static Dictionary<string, Core.Schema.PropertyValue> Turned(int parent) => new(StringComparer.Ordinal)
        {
            ["DT_BaseObject.m_angRotation"] = Core.Schema.PropertyValue.FromVector(0f, 90f, 0f),
            ["DT_BaseEntity.moveparent"] = Core.Schema.PropertyValue.FromInt(parent == 0 ? (1 << 21) - 1 : parent),
        };
    }

    [Test]
    public void RopeEnd_APlayer_IsTheMiddleOfHisHull()
    {
        (EffectEntities effects, _) = Built(PlayerProp);

        effects.RopeEnd(Handle(Player), 0, playerWeapon: false).ShouldNotBeNull().Position
            .ShouldBe(new Vector3(10f, 20f, 30f + PlayerHull.CenterHeight(null)), "WorldSpaceCenter()");
    }

    [Test]
    public void RopeEnd_OnAPlayersWeapon_IsTheActiveWeaponsBuffAttachmentOrNothing()
    {
        SceneProp weapon = new(
            90, "models/weapons/c_models/c_buffbanner.mdl", SceneModelKind.Studio, new ScenePose(), OwnedBy: Player, WeaponState: 2);
        (EffectEntities effects, FakePosedEntities models) = Built(PlayerProp, weapon);

        effects.RopeEnd(Handle(Player), 0, playerWeapon: true).ShouldBeNull("ROPE_PLAYER_WPN_ATTACH with no buff_attach");

        models.Named[(90, "buff_attach")] = ParticleControlPoint.Unoriented(new Vector3(4f, 5f, 6f));

        effects.RopeEnd(Handle(Player), 0, playerWeapon: true).ShouldNotBeNull().Position.ShouldBe(new Vector3(4f, 5f, 6f));
    }

    [Test]
    public void RopeEnd_AHandleWithAnotherSerial_IsNotFound()
    {
        (EffectEntities effects, _) = Built(RocketProp);

        effects.RopeEnd(Handle(Rocket, serialOff: 1), 0, playerWeapon: false).ShouldBeNull();
    }

    [Test]
    public void RopeLight_WithNoMap_IsWhiteAndUnderAnUnlitOneIsBlack()
    {
        FakePosedEntities models = new();
        EffectEntities effects = new(models, new RecordingLogger());
        (Vector3 forward, Vector3 right, Vector3 up) = Axes();

        effects.BuildOver(Frame(), null, forward, right, up, static _ => 1f);
        effects.RopeLight(Vector3.Zero).ShouldBe(Vector3.One);

        effects.BuildOver(Frame(), Map(), forward, right, up, static _ => 1f);
        effects.RopeLight(Vector3.Zero).ShouldBe(Vector3.Zero, "six faces of no light, averaged");
    }

    [Test]
    public void RopeCollide_WithNothingInTheWay_RunsItsWholeLength()
    {
        (EffectEntities effects, _) = Built();

        effects.RopeCollide(Vector3.Zero, new Vector3(100f, 0f, 0f)).Fraction.ShouldBe(1f);
    }

    [Test]
    public void RopeEndDormantWithModel_AnEntityInTheRecordersView_IsNot()
    {
        (EffectEntities effects, _) = Built(RocketProp);

        effects.RopeEndDormantWithModel(Handle(Rocket)).ShouldBeFalse("the rocket is not dormant");
        effects.RopeEndDormantWithModel(NoHandle).ShouldBeFalse();
    }

}
