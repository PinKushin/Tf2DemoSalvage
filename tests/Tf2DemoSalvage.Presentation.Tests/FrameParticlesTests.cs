using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A frame's particles as `MainForm.DrawParticles` decided them and as they left it (D214): which projectile carries a
/// trail (`CTFBaseRocket::CreateTrails`, `PATTACH_POINT_FOLLOW`), the order the batches are joined in, and the glow
/// occlusion gate the sprites and the strips pass through (`PixelVisibility_FractionVisible`, c_pixel_visibility.cpp).
/// </summary>
/// <remarks>
/// **Not here:** the quads `ParticleEffects.Build` makes and their count, which need a system that emits; the gate's
/// arithmetic, `PixelVisibilityConformanceTests`'; and a sprite's quad, `EntitySpriteBatchesTests`'. Asserted here is
/// what is joined to what, in which order, and what the device is asked and told.
/// </remarks>
public sealed class FrameParticlesTests
{
    private const string Glow = "materials/sprites/light_glow03.vmt";
    private const int GlowEntity = 42;

    /// <summary>A refraction view's glow identity: its kind, past the main view's 0.</summary>
    private const int RefractionView = 1 + (int)WaterViewKind.Refraction;

    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static readonly ParticleSystem Trail = new(
        "rockettrail", [], [], [], [], [], new Dictionary<string, DmxValue>(StringComparer.Ordinal));

    /// <summary>Straight down from five hundred units up, which a viewplane-parallel glow at the origin faces.</summary>
    private static readonly FreeCamera Overhead = new() { Origin = (0f, 0f, 500f), Angles = (90f, 0f, 0f) };

    private static readonly DemoMoments Rocket = Hosted.Build(SyntheticRocket.DemoOverTicks(
        0.015f, (100, 0f, 0f, 64f), (110, 150f, 0f, 64f), (120, 300f, 0f, 64f)));

    private static readonly ParticleBatch Strip =
        new([new DetailSpriteVertex(7f, 7f, 7f, 0f, 0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f)], default);

    private static ParticleMap Map(bool trail = true, bool sprite = false) => new(
        trail ? Trail : null,
        null,
        null,
        sprite
            ? new Dictionary<string, EngineSprite>(StringComparer.OrdinalIgnoreCase)
            {
                [Glow] = new EngineSprite(
                    new ParticleMaterial(new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true), [], SpriteBlend.Additive),
                    128,
                    128,
                    SpriteOrientation.Parallel,
                    SpriteExtents.Of(128, 128, origin: null),
                    (1f, 1f, 1f, 1f),
                    IgnoresVertexColors: true),
            }
            : null,
        Empty);

    private static readonly SceneProp GlowProp = new(
        EntityIndex: GlowEntity,
        ModelPath: Glow,
        Kind: SceneModelKind.Sprite,
        Pose: new ScenePose { RenderMode = RenderModes.WorldGlow, Sprite = SceneSprite.Default });

    private static ParticleFrame Frame(int tick, IReadOnlyList<SceneProp>? drawn = null, FreeCamera? viewing = null, bool pixelVisibility = false) =>
        new(null, tick, viewing ?? Overhead, drawn ?? [], 0.05f, 720, pixelVisibility, WithTails(drawn ?? []), Host: Hosted.Host(Rocket));

    /// <summary>Models whose `trail` attachment is at their origin.</summary>
    private static FakePosedEntities WithTails(IReadOnlyList<SceneProp> drawn)
    {
        FakePosedEntities posed = new();

        foreach (SceneProp prop in drawn)
        {
            posed.Named[(prop.EntityIndex, "trail")] = new ParticleControlPoint(
                new Vector3(prop.Pose.X, prop.Pose.Y, prop.Pose.Z), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);
        }

        return posed;
    }

    private static List<SceneProp> DrawnAt(int tick)
    {
        DemoMoments moments = Hosted.Build(Hosted.DemoOf(Rocket).ShouldNotBeNull());
        List<SceneProp> drawn = [];

        for (int frame = 100; frame <= tick; frame++)
        {
            moments.Run(frame, playing: true);
            moments.Playback.Render(ViewGates.Drawn);
        }

        moments.PropsInto(drawn);

        return drawn;
    }

    private static IReadOnlyList<ParticleBatch> NoStrips(Vector3 forward, Vector3 right, Vector3 up, Func<GlowQuery, float> sees) => [];

    /// <remarks>
    /// **A water view's strips follow its own particles** (B711): its beams draw in its
    /// <c>DrawNoZBufferTranslucentRenderables</c>, after its translucent pass (`viewrender.cpp:5537-5538`). A view with no
    /// particles still takes its strips; a view with no strips keeps its particles alone.
    /// </remarks>
    [Test]
    public void JoinWater_TwoViews_AppendsEachViewsStripsAfterItsParticles()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        ParticleBatch other = new([new DetailSpriteVertex(1f, 1f, 1f, 0f, 0f, 1f, 1f, 1f, 1f, 0f, 0f, 0f)], default);

        frame.JoinWater([[Strip], [], [other]]);

        frame.WaterBatches.Count.ShouldBe(3);
        frame.WaterBatches[0].ShouldBe([Strip]);
        frame.WaterBatches[1].ShouldBeEmpty();
        frame.WaterBatches[2].ShouldBe([other]);

        frame.JoinWater([[other]]);

        frame.WaterBatches[0].ShouldBe([Strip, other], "after the view's own batches, in order");
    }

    [Test]
    public void TrailsOver_ARocketTheFrameDrew_StartsItsTrail()
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());
        List<SceneProp> drawn = DrawnAt(118);

        drawn.ShouldContain(static prop => prop.ClassName == ParticleEffects.RocketClass, "the control: the demo's rocket is drawn at this tick");

        frame.TrailsOver(Frame(118, drawn), Map()).ShouldBeTrue();

        particles.TrailEffect(SyntheticRocket.RocketEntityIndex).ShouldNotBeNull();
        particles.TrailEffect(SyntheticRocket.OwnerEntityIndex).ShouldBeNull("its owner is no projectile");
        particles.Count.ShouldBe(1);
    }

    /// <remarks>
    /// `CTFBaseRocket::OnDataChanged` starts the trail at `DATA_UPDATE_CREATED` (`tf_weaponbase_rocket.cpp:222-229`), and only
    /// `DrawModel` waits 0.2 s, 13.3 ticks (`:237-244`): the rocket is made at 100, so its trail flies from there with no model
    /// drawn (B1024). *Observed* beside TF2's own movie: ours came in 18 ticks after the shot, already far away.
    /// </remarks>
    [Test]
    public void TrailsOver_ARocketWhoseModelIsNotDrawnYet_StartsItsTrail()
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());
        List<SceneProp> drawn = DrawnAt(104);

        frame.TrailsOver(Frame(104, drawn), Map()).ShouldBeTrue();

        drawn.Single(static prop => prop.ClassName == ParticleEffects.RocketClass).DrawsNoModel.ShouldBeTrue("the control: too young for its model");
        particles.TrailEffect(SyntheticRocket.RocketEntityIndex).ShouldNotBeNull();
    }

    /// <remarks>
    /// `ParticleProp()->Create( …, PATTACH_POINT_FOLLOW, "trail" )` (`c_tf_projectile_rocket.cpp:67-117`): the attachment's place
    /// and axes, not the rocket's, and no trail for a model without one (`:61-63`, B1024).
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void TrailsOver_AModelsTrailAttachment_CarriesTheTrailOrThereIsNone(bool has)
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());
        FakePosedEntities posed = new();
        ParticleControlPoint tail = new(new Vector3(7f, 8f, 9f), Vector3.UnitZ, Vector3.UnitX, -Vector3.UnitY);

        if (has)
        {
            posed.Named[(SyntheticRocket.RocketEntityIndex, "trail")] = tail;
        }

        frame.TrailsOver(Frame(104, DrawnAt(104)) with { Posed = posed }, Map()).ShouldBeTrue();

        particles.TrailEffect(SyntheticRocket.RocketEntityIndex)?.ControlPoint(0).ShouldBe(tail);
        particles.Count.ShouldBe(has ? 1 : 0);
    }

    /// <summary>A sentry gun's rocket is a `C_TFProjectile_Rocket` with the same `CreateTrails` (`c_obj_sentrygun.h:161`, B1024).</summary>
    [TestCase("CTFProjectile_SentryRocket", 1)]
    [TestCase("CTFProjectile_EnergyBall", 0)]
    public void TrailsOver_ByClass_IsARocketsOrASentryRockets(string className, int trails)
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());
        List<SceneProp> drawn = [.. DrawnAt(118).Select(prop => prop with { ClassName = className })];

        frame.TrailsOver(Frame(118, drawn), Map()).ShouldBeTrue();

        particles.Count.ShouldBe(trails);
    }

    /// <summary>A replayed trail starts at the attachment as it stood on the rocket's first place, as far off it as it is now.</summary>
    [Test]
    public void TailAt_ARocketsFirstPlace_IsItsAttachmentThere()
    {
        ParticleControlPoint tail = new(new Vector3(95f, 20f, 31f), Vector3.UnitX, -Vector3.UnitY, Vector3.UnitZ);

        FrameParticles.TailAt(tail, new ScenePose { X = 100f, Y = 20f, Z = 30f }, new Vector3(10f, 20f, 30f))
            .ShouldBe(tail with { At = new Vector3(5f, 20f, 31f) });
    }

    /// <remarks>
    /// **The trails step on the frame's clock** (B876 session 5m): after a seek, `gpGlobals->curtime` runs on the clock the
    /// skip left, so a frame handed one hands it to the effects; with none, the client's own stands.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void TrailsOver_AFrameHandedASeeksClock_StepsTheEffectsOnIt(bool handed)
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());
        ParticleFrame shown = Frame(118, DrawnAt(118));
        ClientClock seek = new();

        frame.TrailsOver(handed ? shown with { Clock = seek } : shown, Map()).ShouldBeTrue();

        particles.Clock.ShouldBeSameAs(handed ? seek : shown.Host!.Table!.Clock);
    }

    /// <remarks>**The frame's moment reaches the trails** (D221): half a tick later is half a tick of simulation.</remarks>
    [Test]
    public void TrailsOver_AFrameHalfATickLater_StepsTheTrailByHalfATick()
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());
        List<SceneProp> drawn = DrawnAt(118);

        // A trail that emits, so it is not empty and replayed from its rocket's start on every call.
        ParticleMap map = Map() with
        {
            RocketTrail = Trail with
            {
                Emitters =
                [
                    new ParticleFunction(
                        "emit_continuously",
                        "emitter",
                        new Dictionary<string, DmxValue>(StringComparer.Ordinal) { ["emission_rate"] = new(DmxAttributeType.Real, 132d) }),
                ],
            },
        };

        frame.TrailsOver(Frame(118, drawn) with { ShownTick = 118d }, map).ShouldBeTrue();
        float before = particles.TrailEffect(SyntheticRocket.RocketEntityIndex)!.Particles.Age;

        frame.TrailsOver(Frame(118, drawn) with { ShownTick = 118.5d }, map).ShouldBeTrue();

        (particles.TrailEffect(SyntheticRocket.RocketEntityIndex)!.Particles.Age - before)
            .ShouldBe(0.5f * Rocket.IntervalPerTick, 1e-6f);
    }

    [Test]
    public void TrailsOver_AMapWithNoRocketTrail_StepsNothingAndSaysSo()
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());

        frame.TrailsOver(Frame(118, DrawnAt(118)), Map(trail: false)).ShouldBeFalse("no .pcf, which is every CI run");
        frame.TrailsOver(Frame(118, DrawnAt(118)), null).ShouldBeFalse();

        particles.Count.ShouldBe(0);
    }

    [Test]
    public void TrailsOver_ARocketNoLongerDrawn_LosesItsTrail()
    {
        ParticleEffects particles = new();
        FrameParticles frame = new(particles, new RecordingLogger());

        frame.TrailsOver(Frame(118, DrawnAt(118)), Map());
        frame.TrailsOver(Frame(111, []), Map());

        particles.TrailEffect(SyntheticRocket.RocketEntityIndex).ShouldBeNull("offered every frame: a rocket not offered is gone");
    }

    [Test]
    public void BuildOver_WithNothingButStrips_HandsTheStripsTheCamerasAxesAndReturnsThem()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new();
        FreeCamera level = new() { Origin = (0f, 0f, 0f), Angles = (0f, 90f, 0f) };
        (Vector3 Forward, Vector3 Right, Vector3 Up) given = default;

        IReadOnlyList<ParticleBatch> batches = frame.BuildOver(
            Frame(118, viewing: level),
            Map(),
            device,
            (forward, right, up, _) =>
            {
                given = (forward, right, up);

                return [Strip];
            });

        batches.ShouldHaveSingleItem().ShouldBe(Strip);
        Vector3.Distance(given.Forward, Vector3.UnitY).ShouldBeLessThan(1e-5f, "AngleVectors of pitch 0, yaw 90");
        Vector3.Distance(given.Right, Vector3.UnitX).ShouldBeLessThan(1e-5f);
        Vector3.Distance(given.Up, Vector3.UnitZ).ShouldBeLessThan(1e-5f);
        frame.Quads.ShouldBe(0, "the effects built none; a strip is not counted among them");
        device.Proxies.ShouldHaveSingleItem().ShouldBeEmpty("PixelVisibility_EndCurrentView, once a frame, with nothing asked");
    }

    [Test]
    public void BuildOver_ASpriteAndAStrip_JoinsTheSpriteFirstAndTheStripAfter()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());

        // `r_dopixelvisibility 0`: the gate is the line of sight, and nothing stands in it.
        frame.LevelInit(doPixelVisibility: false);

        IReadOnlyList<ParticleBatch> batches = frame.BuildOver(
            Frame(118, [GlowProp]), Map(sprite: true), new FakeFrameDevice(), static (_, _, _, _) => [Strip]);

        batches.Count.ShouldBe(2);
        batches[0].Corners.Count.ShouldBe(6, "the entity sprite's quad");
        batches[1].ShouldBe(Strip);
    }

    /// <remarks>
    /// **A collated frame hands a sprite that keeps the depth test to the walk** (B734): a `kRenderTransAdd` sprite in the
    /// main view's list, at its third leaf — every box is in leaf 0 with no tree — comes back placed there in the walk; the
    /// frame's world glow, which `IgnoresZBuffer`, is placed there too, in the no-Z pass. Without views neither is placed: no
    /// walk ran.
    /// </remarks>
    [Test]
    public void BuildOver_ACollatedTransAddSpriteAndAGlow_ArePlacedAtTheirLeafEachInItsPass()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        SceneProp added = GlowProp with { EntityIndex = GlowEntity + 1, Pose = GlowProp.Pose with { RenderMode = RenderModes.TransAdd } };
        CollationView views = new(default, new RenderableViews([5, 9, 0], null, default), Tree: null);

        frame.LevelInit(doPixelVisibility: false);

        IReadOnlyList<ParticleBatch> batches = frame.BuildOver(
            Frame(118, [GlowProp, added]) with { View = views }, Map(sprite: true), new FakeFrameDevice(), NoStrips);

        batches.Count.ShouldBe(2);
        batches.Single(batch => batch.Pass == ParticlePass.IgnoresDepth).Placement!.Value.Place.ShouldBe(2, "the world glow");
        batches.Single(batch => batch.Pass == ParticlePass.Translucent).Placement!.Value.Place.ShouldBe(2);

        frame.BuildOver(Frame(111, [GlowProp, added]), Map(sprite: true), new FakeFrameDevice(), NoStrips)
            .ShouldAllBe(batch => batch.Placement == null);
    }

    [Test]
    public void BuildOver_ASpriteWithNoStrips_IsTheSpriteAlone()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());

        frame.LevelInit(doPixelVisibility: false);

        frame.BuildOver(Frame(118, [GlowProp]), Map(sprite: true), new FakeFrameDevice(), NoStrips)
            .ShouldHaveSingleItem().Corners.Count.ShouldBe(6);
    }

    [Test]
    public void BuildOver_AGlowAskedOfTheGate_IsCountedByTheDeviceAndFadesInOverTheFramesDuration()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new() { Counts = { [GlowEntity] = (100, 100) } };
        GlowQuery glow = new(GlowEntity, Vector3.Zero, 16f, 1f);
        List<float> seen = [];

        IReadOnlyList<ParticleBatch> Asking(Vector3 forward, Vector3 right, Vector3 up, Func<GlowQuery, float> sees)
        {
            seen.Add(sees(glow));

            return [];
        }

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, pixelVisibility: true), Map(), device, Asking);

        seen[0].ShouldBe(0f, "never issued: nothing has counted it yet");
        device.Proxies[0].ShouldHaveSingleItem().Key.ShouldBe(GlowEntity, "the proxy this frame's view counts");
        device.Asked.ShouldBeEmpty();
        frame.GlowsSettled.ShouldBeFalse();

        frame.BuildOver(Frame(111, pixelVisibility: true), Map(), device, Asking);

        device.Asked.ShouldBe([GlowEntity], "read back by the next frame");
        seen[1].ShouldBe(0.8f, 0.0001f, "all of it visible, approached at 0.05 s over the 0.0625 s fade");
        frame.GlowsUnsettled().ShouldContain("entity 42");
    }

    /// <remarks>
    /// **A water view draws its own sprites, and its glows ask its own queries** (B711): each view collates the sprite, and
    /// `GetFractionVisible` keeps a query per view that its own `EndView` issues (`c_pixel_visibility.cpp:565-625`,
    /// `viewrender.cpp:5556-5560`). The main view counts the glow whole and the water view counts it hidden, so the main view
    /// draws it and the water view does not.
    /// </remarks>
    [Test]
    public void BuildOver_AGlowAWaterViewCountsHidden_IsDrawnInTheMainViewAlone()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new()
        {
            Counts = { [GlowEntity] = (100, 100) },
            WaterCounts = { [(RefractionView, GlowEntity)] = (0, 100) },
        };
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = Overhead.Basis();
        CollationView views = new(
            default,
            new RenderableViews(
                [0], null, default,
                [new RenderableView([0], default, Overhead.Origin, right, up, forward, Overhead, RefractionView, 1024f)]),
            Tree: null);

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        device.WaterViewProxies[^1].ShouldHaveSingleItem("the water view issues its own proxies, at its place")
            .ShouldHaveSingleItem().Key.ShouldBe(GlowEntity);
        device.Proxies[0].ShouldHaveSingleItem().Key.ShouldBe(GlowEntity, "and the main view its own");

        IReadOnlyList<ParticleBatch> main = frame.BuildOver(
            Frame(111, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        main.ShouldHaveSingleItem().Corners.Count.ShouldBe(6, "counted whole in the main view");
        frame.WaterBatches.SelectMany(batches => batches).ShouldBeEmpty("counted hidden in the water view");
    }

    /// <remarks>
    /// **The 3D skybox view draws its own sprites, through the sky camera, and asks its own queries** (B711):
    /// `CSkyboxView::DrawInternal` collates and draws its renderables and ends its own pixel visibility
    /// (`viewrender.cpp:4869-5030`). A glow only the sky view lists is drawn in the sky's batches and not the main view's.
    /// </remarks>
    [Test]
    public void BuildOver_AGlowOnlyTheSkyViewLists_IsDrawnInTheSkyAlone()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new() { WaterCounts = { [(RenderableViews.SkyGlowView, GlowEntity)] = (100, 100) } };
        CollationView views = new(default, new RenderableViews([], [0], default, SkyCamera: Overhead), Tree: null);

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips)
            .ShouldBeEmpty("the main view lists no leaf of it");

        device.WaterProxies.Where(issued => issued.Proxies.Length > 0).ShouldHaveSingleItem().View.ShouldBe(RenderableViews.SkyGlowView, "the sky view issues its own proxies");

        frame.BuildOver(Frame(111, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips)
            .ShouldBeEmpty();

        frame.SkyBatches.ShouldHaveSingleItem().Corners.Count.ShouldBe(6, "counted whole by the sky view's own query");
    }

    /// <remarks>
    /// **Each sub-view hands its sprites to its own walk** (B734): the sky, a water view and a monitor each collate and draw
    /// their own renderables, so a `kRenderTransAdd` sprite in leaf 0 is placed at leaf 0's index in each view's own list — 1,
    /// 2 and 3 here — where the main view lists no leaf of it.
    /// </remarks>
    [Test]
    public void BuildOver_ATransAddSpriteEachSubViewLists_IsPlacedAtItsIndexInThatViewsOwnList()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = Overhead.Basis();
        SceneProp added = GlowProp with { Pose = GlowProp.Pose with { RenderMode = RenderModes.TransAdd } };
        CollationView views = new(
            default,
            new RenderableViews(
                [], [4, 0], default,
                [new RenderableView([5, 6, 0], default, Overhead.Origin, right, up, forward, Overhead, RefractionView, 1024f)],
                SkyCamera: Overhead,
                Monitors: [new MonitorRenderableView(new RenderableView(
                    [7, 8, 9, 0], default, Overhead.Origin, right, up, forward, Overhead, RenderableViews.MonitorGlowView, 1024f), 0)]),
            Tree: null);

        frame.LevelInit(doPixelVisibility: false);
        frame.BuildOver(Frame(118, [added]) with { View = views }, Map(sprite: true), new FakeFrameDevice(), NoStrips)
            .ShouldBeEmpty("the main view lists no leaf of it");

        frame.SkyBatches.ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1);
        frame.WaterBatches.ShouldHaveSingleItem().ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(2);
        frame.MonitorBatches.ShouldHaveSingleItem().ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(3);
    }

    /// <remarks>
    /// **A frame that builds no particles still hands each monitor its impacts** (B734 review): with no rocket trail
    /// definition the build is skipped, but the impact emitters each monitor collated are joined all the same — as the sky's
    /// and each water view's are — so the second monitor's one batch comes back in the second list.
    /// </remarks>
    [Test]
    public void JoinMonitor_AfterAFrameThatBuiltNone_KeepsEachMonitorsBatchesAtItsIndex()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        ParticleBatch impact = new(
            [], new ParticleMaterial(new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true), [], SpriteBlend.Additive));

        frame.ClearWater();
        frame.JoinMonitor([[], [impact]]);

        frame.MonitorBatches.Count.ShouldBe(2);
        frame.MonitorBatches[0].ShouldBeEmpty();
        frame.MonitorBatches[1].ShouldHaveSingleItem().ShouldBe(impact);
    }

    /// <remarks>
    /// **The monitor draws its own sprites, through its camera, and asks `VIEW_MONITOR`'s queries** (B711): its world view
    /// collates and draws its renderables and ends its pixel visibility in `DrawExecute` (`viewrender.cpp:3168-3238`,
    /// `:5556-5560`). A glow only the monitor lists is drawn in the monitor's batches and not the main view's.
    /// </remarks>
    [Test]
    public void BuildOver_AGlowOnlyTheMonitorLists_IsDrawnOnTheMonitorAlone()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new() { WaterCounts = { [(RenderableViews.MonitorGlowView, GlowEntity)] = (100, 100) } };
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = Overhead.Basis();
        CollationView views = new(
            default,
            new RenderableViews(
                [], null, default,
                Monitors: [new MonitorRenderableView(new RenderableView(
                    [0], default, Overhead.Origin, right, up, forward, Overhead, RenderableViews.MonitorGlowView, 1024f), 0)]),
            Tree: null);

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips)
            .ShouldBeEmpty("the main view lists no leaf of it");

        device.WaterProxies.Where(issued => issued.Proxies.Length > 0).ShouldBeEmpty("no water view issues");
        device.MonitorProxies[^1].ShouldHaveSingleItem().Length.ShouldBe(1, "the monitor issues its own proxy");

        frame.BuildOver(Frame(111, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        frame.MonitorBatches.ShouldHaveSingleItem().ShouldHaveSingleItem().Corners.Count.ShouldBe(6, "counted whole by the monitor's own query");

        // A frame with no monitor issues nothing for it: last frame's proxies must not be counted again.
        frame.BuildOver(Frame(112, [GlowProp], pixelVisibility: true), Map(sprite: true), device, NoStrips);

        device.MonitorProxies[^1].ShouldBeEmpty();
    }

    /// <remarks>
    /// **Each view issues before the next view sharing its id asks** (B716). A view reads its glows while it draws
    /// (`GetFractionVisible`, `c_pixel_visibility.cpp:565-581`), and its `DrawExecute` issues at its end (`viewrender.cpp:5556-5560`),
    /// which clears `m_wasQueriedThisFrame` (`:437`). Two cameras share `VIEW_MONITOR`'s query, so the second camera asks the
    /// counts again, the first frame included: then once (the first camera's query is not yet issued), and every frame after
    /// twice. Asked before any issue, the second camera would reuse the first's answer and ask once, then never.
    /// </remarks>
    [Test]
    public void BuildOver_TwoCamerasSharingTheirViewId_TheSecondAsksAgainAfterTheFirstIssues()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new() { WaterCounts = { [(RenderableViews.MonitorGlowView, GlowEntity)] = (100, 100) } };
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = Overhead.Basis();
        MonitorRenderableView camera = new(
            new RenderableView([0], default, Overhead.Origin, right, up, forward, Overhead, RenderableViews.MonitorGlowView, 1024f), 0);
        CollationView views = new(default, new RenderableViews([], null, default, Monitors: [camera, camera]), Tree: null);

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);
        int first = device.ViewAsked.Count;

        frame.BuildOver(Frame(111, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        (first, device.ViewAsked.Count - first).ShouldBe((1, 2));
    }

    /// <remarks>
    /// **Two water views of one kind each issue their own proxies** (B716): a monitor's refraction and the main view's share
    /// `VIEW_REFRACTION`, and each view's `DrawExecute` issues its own at its end (`viewrender.cpp:5556-5560`). Keyed by the
    /// view id, the main view's overwrote the monitor's, and the monitor's refraction issued none. The second view reads the
    /// query the first just issued: the material system answers the last count that came back (`0x18004df20`, polling the
    /// four-slot ring at `0x18004df50`), or -1 when none ever did, which marks the query failed (`:367-371`), and a failed
    /// query is not issued (`:412`). So with no count ever back the second view issues nothing.
    /// </remarks>
    [TestCase(false, new[] { 1, 0 })]
    [TestCase(true, new[] { 1, 1 })]
    public void BuildOver_TwoWaterViewsOfOneKind_EachIssuesItsOwnProxiesAtItsPlace(bool counted, int[] issuedAt)
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new();

        if (counted)
        {
            device.WaterCounts[(RefractionView, GlowEntity)] = (100, 100);
        }
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = Overhead.Basis();
        RenderableView refraction = new([0], default, Overhead.Origin, right, up, forward, Overhead, RefractionView, 1024f);
        CollationView views = new(
            default,
            new RenderableViews(
                [], null, default, [refraction, refraction],
                [new MonitorRenderableView(new RenderableView([], default, Overhead.Origin, right, up, forward, Overhead, RenderableViews.MonitorGlowView, 1024f), 1)]),
            Tree: null);

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        device.WaterViewProxies[^1].Select(issued => issued.Length).ShouldBe(issuedAt);
    }

    /// <remarks>
    /// **Every camera is a view of its own, and each ends `VIEW_MONITOR`** (B715): `DrawMonitors` draws every active camera
    /// (`viewrender.cpp:3274-3290`), each `DrawExecute` issuing its own proxies (`:5556-5560`). Two cameras listing the glow's
    /// leaf each draw it; the one between them, listing no leaf of it, draws nothing, and still issues its proxy, because
    /// <c>EndView</c> issues every active set holding a query for the view id (`c_pixel_visibility.cpp:583-627`) and the three
    /// share <c>VIEW_MONITOR</c>.
    /// </remarks>
    [Test]
    public void BuildOver_TwoCamerasListTheGlowAndOneBetweenDoesNot_TheTwoDrawItAndAllThreeIssueIt()
    {
        FrameParticles frame = new(new ParticleEffects(), new RecordingLogger());
        FakeFrameDevice device = new() { WaterCounts = { [(RenderableViews.MonitorGlowView, GlowEntity)] = (100, 100) } };
        ((float X, float Y, float Z) forward, (float X, float Y, float Z) right, (float X, float Y, float Z) up) = Overhead.Basis();

        MonitorRenderableView Camera(IReadOnlyList<int> leaves) => new(
            new RenderableView(leaves, default, Overhead.Origin, right, up, forward, Overhead, RenderableViews.MonitorGlowView, 1024f), 0);

        CollationView views = new(default, new RenderableViews([], null, default, Monitors: [Camera([0]), Camera([]), Camera([0])]), Tree: null);

        frame.LevelInit(doPixelVisibility: true);
        frame.BuildOver(Frame(118, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        device.MonitorProxies[^1].Select(issued => issued.Length).ShouldBe([1, 1, 1]);

        frame.BuildOver(Frame(111, [GlowProp], pixelVisibility: true) with { View = views }, Map(sprite: true), device, NoStrips);

        frame.MonitorBatches.Select(batches => batches.Sum(batch => batch.Corners.Count)).ShouldBe([6, 0, 6]);
    }
}
