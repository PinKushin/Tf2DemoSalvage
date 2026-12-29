using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **An effect is drawn when a view collates it, and only drawing keeps it awake** (finding 84, D1). The engine pushes
/// `m_flNextSleepTime` only in `CParticleCollection::Render` (and `DrawModel`'s too-far early-out,
/// particles_new.cpp:528-538), and `DrawModel` is reached only for a renderable the leaf system collected for a view: its
/// box in a listed leaf and inside the frustum (clientleafsystem.cpp:1574-1716). `BuildParticleSimList` then skips an
/// effect at or past its sleep time with live particles (particlemgr.cpp:1775), and its clock stands.
/// </summary>
/// <remarks>
/// The camera looks down −X from the origin: an effect at x = −100 is in view, one at +100 behind it. The definition
/// sleeps 0.15 s (9.9 ticks) after its last draw and emits for ever.
/// </remarks>
[TestFixture]
public sealed class ParticleCollationConformanceTests
{
    private const float Interval = 1f / 66f;

    private static readonly CollationView Looking = new(
        ViewFrustum.Perspective((0f, 0f, 0f), (-1f, 0f, 0f), (0f, 1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f),
        new RenderableViews(null, null, default),
        Tree: null);

    private static readonly IReadOnlyDictionary<string, ParticleMaterial> NoMaterials =
        new Dictionary<string, ParticleMaterial>(StringComparer.Ordinal);

    /// <remarks>
    /// Created at tick 100 with its sleep at creation plus the no-draw time (`StartEmission`), a burst never drawn steps
    /// ticks 101 to 110 and then stands; one drawn every frame has its sleep pushed on every frame and steps all forty. Only
    /// the drawn one is handed to the draw: 40 frames with particles (tick 100 has none yet).
    /// </remarks>
    [Test]
    public void Build_WithAViewThatDoesNotSeeABurst_LetsItSleepAndDrawsOnlyTheSeen()
    {
        ParticleEffects effects = new();
        ParticleBurst seen = new(1, Sleepy(), At(-100f), 100);
        ParticleBurst behind = new(2, Sleepy(), At(100f), 100);

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.Bursts([seen, behind], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, Looking);
        }

        effects.BurstSteps(1).ShouldBe(40, "drawn every frame, so never asleep");
        effects.BurstSteps(2).ShouldBe(10, "never drawn: asleep from creation plus 9.9 ticks, its clock standing");
        effects.Gathered.ShouldBe(40, "only the seen one is handed to the draw");
    }

    /// <remarks>
    /// **An effect is not drawn in the frame it is made** (B1080). `CNewParticleEffect::Construct` leaves its box inside out, 1,000,000 to
    /// −1,000,000, and asks for no update of it (`particles_new.cpp:46-70`); that frame's `Simulate( 0.0f )` (`particlemgr.cpp:1572-1576`) makes
    /// the initial particles and stops before `RecomputeBounds` (`particles.obj` `0xe62e0`). `DrawModel` returns where `CalcSqrDistanceToAABB` of that
    /// box is past the square of the draw distance (`particles_new.cpp:528-539`; `mathlib_base.cpp:3020`): 3,000,000,000,000 against 10,000,000,000
    /// for the default of 100,000. It makes no exception for a view model's.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Build_TheFrameAnEffectIsMadeIn_DrawsNothingOfIt(bool viewModel)
    {
        ParticleEffects effects = new();
        ParticleSystem system = Drawing().System with
        {
            Parameters = new Dictionary<string, DmxValue>(StringComparer.Ordinal) { ["initial_particles"] = new(DmxAttributeType.Whole, 1d) },
        };
        ParticleBurst burst = new(1, system, At(-100f), 100) { ViewModel = viewModel };

        effects.Bursts([], Interval, null, 99);
        effects.Bursts([burst], Interval, null, 100);
        effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, Looking);

        effects.BurstParticles(1).ShouldNotBeNull().Count.ShouldBe(1, "the control: its initial particle is there");
        effects.Gathered.ShouldBe(0);

        effects.Bursts([burst], Interval, null, 101);
        effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, Looking);
        effects.Gathered.ShouldBe(1, "the next frame has its box");
    }

    /// <remarks>
    /// **An effect past its draw distance is not drawn, its children neither, and does not sleep** (B1209): `DrawModel` compares the box's distance
    /// from the camera with `m_flMaxDrawDistance` of the root alone, and pushes the sleep time where it returns (`particles_new.cpp:523-539`). The
    /// child's own limit, 1 here, is not asked, "not bothering to cull children individually". The particles stand at 100 units, and the box is 10 about them.
    /// </remarks>
    [TestCase(91d, 2)]
    [TestCase(89d, 0)]
    public void Build_AnEffectAndItsDrawDistance_IsDrawnWithinItOnly(double limit, int batches)
    {
        static ParticleSystem To(ParticleSystem system, double limit) => system with
        {
            Parameters = new Dictionary<string, DmxValue>(system.Parameters, StringComparer.Ordinal) { ["maximum draw distance"] = new(DmxAttributeType.Real, limit) },
        };

        ParticleSystem kid = To(Coloured("kid", "b"), 1d);
        ParticleSystem parent = To(Coloured("parent", "a", "kid"), limit);
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(parent)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
            [ParticleEffects.MaterialOf(kid)] = new ParticleMaterial(null, [], SpriteBlend.Additive),
        };
        Dictionary<string, ParticleSystem> others = new(StringComparer.OrdinalIgnoreCase) { ["kid"] = kid };
        ParticleEffects effects = new();
        IReadOnlyList<ParticleBatch> drawn = [];

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.Bursts([new ParticleBurst(1, parent, At(-100f), 100)], Interval, others, tick);
            drawn = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, Looking);
        }

        drawn.Count.ShouldBe(batches);
        effects.BurstSteps(1).ShouldBe(40, "awake either way");
    }

    /// <remarks>A model panel renders its own list and never calls `DrawModel` (`basemodel_panel.cpp:904-912`), so no distance is asked there (B1209).</remarks>
    [Test]
    public void Build_APanelsEffectPastItsDrawDistance_IsDrawn()
    {
        ParticleSystem coloured = Coloured("far", "a");
        ParticleSystem system = coloured with
        {
            Parameters = new Dictionary<string, DmxValue>(coloured.Parameters, StringComparer.Ordinal) { ["maximum draw distance"] = new(DmxAttributeType.Real, 1d) },
        };
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(system)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };
        ParticleEffect effect = new(system);
        ParticleControlPoint point = new(new Vector3(-100f, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

        for (int step = 0; step < 40; step++)
        {
            effect.Step(point, 1f / 66f);
        }

        new ParticleEffects().Build([effect], Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials).ShouldHaveSingleItem();
    }

    /// <remarks>
    /// **A water view collates its own effects** (B711): an effect behind the main camera that a water view looking the
    /// other way lists is drawn by that view, so it stays awake, and the main view does not gather it.
    /// </remarks>
    [Test]
    public void Build_WithAWaterViewThatSeesABurstBehindTheMainView_KeepsItAwakeForThatViewAlone()
    {
        ParticleEffects effects = new();
        ParticleBurst seen = new(1, Sleepy(), At(-100f), 100);
        ParticleBurst behind = new(2, Sleepy(), At(100f), 100);
        CollationView withWater = Looking with
        {
            Views = new RenderableViews(
                null, null, default,
                [new RenderableView(
                    [0],
                    ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f))]),
        };

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.Bursts([seen, behind], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, withWater);
        }

        effects.BurstSteps(2).ShouldBe(40, "the water view draws it every frame");
        effects.Gathered.ShouldBe(40, "the main view gathers only the one it sees");
        effects.WaterViews.ShouldBe(1);
    }

    /// <remarks>
    /// **The 3D skybox view draws its own effects** (B711): `CSkyboxView::DrawInternal` collates and draws its renderables from
    /// the sky camera (`viewrender.cpp:4869-5030`). An effect only the sky view lists stays awake and is not gathered by the
    /// main view, whose quads face the main camera.
    /// </remarks>
    [Test]
    public void Build_WithASkyViewThatSeesABurst_KeepsItAwakeForTheSkyViewAlone()
    {
        ParticleEffects effects = new();
        (ParticleSystem drawing, IReadOnlyDictionary<string, ParticleMaterial> materials) = Drawing();
        ParticleBurst seen = new(1, Sleepy(), At(-100f), 100);
        ParticleBurst inTheSky = new(2, drawing, At(100f), 100);
        CollationView withSky = Looking with
        {
            Views = new RenderableViews(
                null, [0], ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f)),
        };

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.Bursts([seen, inTheSky], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, withSky);
        }

        effects.BurstSteps(2).ShouldBe(40, "the sky view draws it every frame");
        effects.Gathered.ShouldBe(40, "the main view gathers only the one it sees");
        effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, withSky).ShouldBeEmpty("not the main view's to draw");
        effects.BuildSky(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)
            .ShouldHaveSingleItem().Corners.Count.ShouldBeGreaterThan(0, "the sky view's own quads");
    }

    /// <remarks>
    /// **The monitor draws its own effects** (B711): `DrawOneMonitor`'s world view collates over its own list and frustum
    /// (`viewrender.cpp:3168-3238`). An effect only the monitor lists stays awake, is not the main view's, and is the
    /// monitor's to build.
    /// </remarks>
    [Test]
    public void Build_WithAMonitorThatSeesABurst_KeepsItAwakeForTheMonitorAlone()
    {
        ParticleEffects effects = new();
        (ParticleSystem drawing, IReadOnlyDictionary<string, ParticleMaterial> materials) = Drawing();
        ParticleBurst seen = new(1, Sleepy(), At(-100f), 100);
        ParticleBurst onTheMonitor = new(2, drawing, At(100f), 100);
        CollationView withMonitor = Looking with
        {
            Views = new RenderableViews(
                null, null, default,
                Monitors:
                [
                    new MonitorRenderableView(
                        new RenderableView(
                            [0], ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f)),
                        0),
                ]),
        };

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.Bursts([seen, onTheMonitor], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, withMonitor);
        }

        effects.BurstSteps(2).ShouldBe(40, "the monitor draws it every frame");
        effects.Gathered.ShouldBe(40, "the main view gathers only the one it sees");
        effects.BuildMonitor(0, Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)
            .ShouldHaveSingleItem().Corners.Count.ShouldBeGreaterThan(0, "the monitor's own quads");
        effects.BuildMonitor(1, Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials).ShouldBeEmpty("no second camera");
    }

    /// <remarks>The control: with no view to collate by, every effect counts as drawn, as before.</remarks>
    [Test]
    public void Build_WithNoView_DrawsAndWakesEveryEffect()
    {
        ParticleEffects effects = new();
        ParticleBurst behind = new(2, Sleepy(), At(100f), 100);

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.Bursts([behind], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials);
        }

        effects.BurstSteps(2).ShouldBe(40);
    }

    /// <remarks>
    /// **Whether a view decides is the frame's, not the instance's** (lead's review): a frame drawn with no view pushes
    /// every effect's sleep time, as before, whatever an earlier frame did. Here a view-given frame, then `Clear` (a new
    /// demo), then twenty seconds of frames with none: the effect behind the camera is stepped on every one of them.
    /// </remarks>
    [Test]
    public void Build_WithNoViewAfterAViewAndAClear_PushesEverySleepAgain()
    {
        ParticleEffects effects = new();
        ParticleBurst behind = new(2, Sleepy(), At(100f), 100);

        effects.Bursts([behind], Interval, null, tick: 100);
        effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, Looking);
        effects.Clear();

        for (int tick = 100; tick <= 100 + 1320; tick++)
        {
            effects.Bursts([behind], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials);
        }

        effects.BurstSteps(2).ShouldBe(1320, "drawn on every frame with no view, so never asleep");
    }

    /// <remarks>
    /// **An empty effect's box is a point, and the engine culls a point** (Fable review, item 4). Emission starts one second
    /// in, so for 66 ticks the effect has no particles and its box is control point 0 alone. Filed unplaced, it was
    /// collated by every main view and its sleep pushed every frame. Culled, as the engine culls it, the one behind the
    /// camera is past its sleep (9.9 ticks) when its first particle is born, and stands from there: 68 steps — the start at
    /// 66, a tick of emission at 66 a second to make one particle, and one more tick, measured and not derived (likely float
    /// accumulation of the 1/66 steps; interpolated). Unculled it was 100. The one in view is still found and steps all 100.
    /// </remarks>
    [Test]
    public void Build_AnEmptyEffectBehindTheView_IsCulledAndSleepsOnItsFirstParticles()
    {
        ParticleEffects effects = new();
        ParticleSystem late = Sleepy(start: 1d);
        ParticleBurst seen = new(1, late, At(-100f), 100);
        ParticleBurst behind = new(2, late, At(100f), 100);

        for (int tick = 100; tick <= 200; tick++)
        {
            effects.Bursts([seen, behind], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, NoMaterials, Looking);
        }

        effects.BurstSteps(1).ShouldBe(100, "in view, so drawn and pushed every frame");
        effects.BurstSteps(2).ShouldBe(68,"culled while empty, so asleep the moment it has particles");
    }

    /// <remarks>
    /// **Each effect is its own translucent renderable** (B734): `CreateRenderableHandle` files a `CNewParticleEffect` in
    /// `RENDER_GROUP_TRANSLUCENT_ENTITY` (`clientleafsystem.cpp:651`), collated at its nearest listed leaf and sorted there by
    /// its box centre (`SortEntities`, `:1758`). Two effects on one material stay two draws, each carrying the place its
    /// leaf has in the view's list and its own centre. Leaf 0 is listed second here, so it is at place 1.
    /// </remarks>
    [Test]
    public void Build_TwoEffectsOnOneMaterial_AreTwoRenderablesEachAtItsPlaceAndCentre()
    {
        ParticleEffects effects = new();
        (ParticleSystem drawing, IReadOnlyDictionary<string, ParticleMaterial> materials) = Drawing();
        ParticleBurst near = new(1, drawing, At(-100f), 100);
        ParticleBurst far = new(2, drawing, At(-300f), 100);
        CollationView listed = Looking with { Views = new RenderableViews([7, 0], null, default) };
        IReadOnlyList<ParticleBatch> batches = [];

        for (int tick = 100; tick <= 105; tick++)
        {
            effects.Bursts([near, far], Interval, null, tick);
            batches = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, listed);
        }

        batches.Count.ShouldBe(2, "one per effect, not one per material");
        TranslucentPlacement first = batches[0].Placement.ShouldNotBeNull();
        TranslucentPlacement second = batches[1].Placement.ShouldNotBeNull();
        first.Renderable.ShouldNotBe(second.Renderable);
        first.Place.ShouldBe(1);
        second.Place.ShouldBe(1);
        float[] centres = [first.Centre.X, second.Centre.X];
        Array.Sort(centres);
        centres[0].ShouldBe(-300f, 1f);
        centres[1].ShouldBe(-100f, 1f);
    }

    /// <remarks>
    /// **An effect's batches come in this frame's gather order, whatever used its slot before** (Fable review, B734). A
    /// parent draws before its children (`CParticleCollection::Render`, client.dll <c>FUN_1808e5bd0</c>), so `ab` (parent on
    /// `b`, child on `a`) hands `b` then `a`. The slot it reuses held `ba` the frames before, which handed `a` then `b`.
    /// </remarks>
    [Test]
    public void Build_AnEffectInASlotAnotherUsed_HandsItsMaterialsInItsOwnOrder()
    {
        ParticleSystem onA = Coloured("kid_a", "a");
        ParticleSystem onB = Coloured("kid_b", "b");
        ParticleSystem ba = Coloured("ba", "a", "kid_b");
        ParticleSystem ab = Coloured("ab", "b", "kid_a");
        Dictionary<string, ParticleSystem> others = new(StringComparer.OrdinalIgnoreCase) { ["kid_a"] = onA, ["kid_b"] = onB };
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(onA)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
            [ParticleEffects.MaterialOf(onB)] = new ParticleMaterial(null, [], SpriteBlend.Additive),
        };
        ParticleEffects effects = new();
        IReadOnlyList<ParticleBatch> batches = [];

        for (int tick = 100; tick <= 104; tick++)
        {
            effects.Bursts([new ParticleBurst(1, ba, At(-100f), 100)], Interval, others, tick);
            batches = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, Looking);
        }

        batches.Select(batch => batch.Material.Blend).ShouldBe([SpriteBlend.Translucent, SpriteBlend.Additive], "the control: ba's parent, on a, first");

        // Then the camera turns round: `ba` is behind it and `ab`, ahead, takes slot 0.
        CollationView turned = Looking with
        {
            Frustum = ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f),
        };

        for (int tick = 105; tick <= 110; tick++)
        {
            effects.Bursts(
                [new ParticleBurst(1, ba, At(-100f), 100), new ParticleBurst(2, ab, At(100f), 105)], Interval, others, tick);
            batches = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, turned);
        }

        batches.Select(batch => batch.Material.Blend).ShouldBe([SpriteBlend.Additive, SpriteBlend.Translucent]);
    }

    /// <remarks>
    /// **Each collection is its own draw, in `Render`'s order** (B734): a parent on `a` with children on `b` then `a` draws
    /// a, b, a — three draws (client.dll <c>FUN_1808e5bd0</c>), where grouping by material handed two and drew the second
    /// child with its parent, before the first.
    /// </remarks>
    [Test]
    public void Build_AParentAndTwoChildrenOnTwoMaterials_AreThreeDrawsParentFirst()
    {
        ParticleSystem kidB = Coloured("kid_b", "b");
        ParticleSystem kidA = Coloured("kid_a", "a");
        ParticleSystem parent = Coloured("parent", "a") with { Children = [new ParticleChild("kid_b"), new ParticleChild("kid_a")] };
        Dictionary<string, ParticleSystem> others = new(StringComparer.OrdinalIgnoreCase) { ["kid_a"] = kidA, ["kid_b"] = kidB };
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(kidA)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
            [ParticleEffects.MaterialOf(kidB)] = new ParticleMaterial(null, [], SpriteBlend.Additive),
        };
        ParticleEffects effects = new();
        IReadOnlyList<ParticleBatch> batches = [];

        for (int tick = 100; tick <= 104; tick++)
        {
            effects.Bursts([new ParticleBurst(1, parent, At(-100f), 100)], Interval, others, tick);
            batches = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, Looking);
        }

        batches.Select(batch => batch.Material.Blend)
            .ShouldBe([SpriteBlend.Translucent, SpriteBlend.Additive, SpriteBlend.Translucent]);
    }

    /// <remarks>
    /// **Every view's effects are its translucent renderables** (B734): the 3D sky (`CSkyboxView::DrawInternal`,
    /// `viewrender.cpp:4932`), a water view and a monitor each run `DrawTranslucentRenderables` over their own collation, so an
    /// effect each lists is placed at that view's own leaf. Leaf 0 is listed second in each, at place 1; the main view lists
    /// nothing of it.
    /// </remarks>
    [Test]
    public void Build_AnEffectEachSubViewLists_IsPlacedAtThatViewsOwnLeaf()
    {
        ParticleEffects effects = new();
        (ParticleSystem drawing, IReadOnlyDictionary<string, ParticleMaterial> materials) = Drawing();
        ViewFrustum everything = default;
        CollationView views = Looking with
        {
            Views = new RenderableViews(
                [],
                [7, 0],
                everything,
                [new RenderableView([7, 0], everything)],
                Monitors: [new MonitorRenderableView(new RenderableView([7, 0], everything), 0)]),
        };

        for (int tick = 100; tick <= 105; tick++)
        {
            effects.Bursts([new ParticleBurst(1, drawing, At(100f), 100)], Interval, null, tick);
            effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, views).ShouldBeEmpty("the main view lists nothing");
        }

        effects.BuildSky(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)
            .ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1, "the sky");
        effects.BuildWater(0, Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)
            .ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1, "the water view");
        effects.BuildMonitor(0, Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)
            .ShouldHaveSingleItem().Placement.ShouldNotBeNull().Place.ShouldBe(1, "the monitor");
    }

    /// <remarks>
    /// **An effect's pass is its collection's <c>IsTranslucent</c>** (B734): the definition's material's, or any child's
    /// (client.dll <c>FUN_1808e2a50</c>, bit 3 of +0x2724). A parent on an opaque material is opaque alone and translucent
    /// with a child on a translucent one; the parent alone on a translucent material is the control.
    /// </remarks>
    [Test]
    public void Build_AnEffectOnAnOpaqueMaterial_IsOpaqueUnlessAChildIsTranslucent()
    {
        ParticleSystem kid = Coloured("kid", "glass");
        Dictionary<string, ParticleSystem> others = new(StringComparer.OrdinalIgnoreCase) { ["kid"] = kid };
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(Coloured("x", "solid"))] = new ParticleMaterial(null, [], SpriteBlend.Opaque) { IsTranslucent = false },
            [ParticleEffects.MaterialOf(kid)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        };

        ParticlePass PassOf(ParticleSystem system)
        {
            ParticleEffects effects = new();
            IReadOnlyList<ParticleBatch> batches = [];

            for (int tick = 100; tick <= 104; tick++)
            {
                effects.Bursts([new ParticleBurst(1, system, At(-100f), 100)], Interval, others, tick);
                batches = effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, Looking);
            }

            return batches.Select(batch => batch.Pass).Distinct().ShouldHaveSingleItem();
        }

        PassOf(Coloured("alone", "solid")).ShouldBe(ParticlePass.Opaque);
        PassOf(Coloured("parent", "solid", "kid")).ShouldBe(ParticlePass.Translucent, "its child is translucent");
        PassOf(Coloured("clear", "glass")).ShouldBe(ParticlePass.Translucent);
    }

    /// <remarks>
    /// **A view-model effect is the main view's view-model pass alone** (B734): <c>AddEffect</c> files it
    /// <c>RENDER_GROUP_VIEW_MODEL_TRANSLUCENT</c> (`particlemgr.cpp:1277-1280`), which <c>CollateViewModelRenderables</c> lists
    /// with no leaf or frustum for <c>DrawViewModels</c>. So with the main view listing nothing and the sky listing its leaf,
    /// the main view hands it in that pass and the sky does not; the same definition without the flag is the sky's.
    /// </remarks>
    [Test]
    public void Build_AViewModelEffect_IsTheMainViewsWhateverTheLeavesList()
    {
        (ParticleSystem drawing, IReadOnlyDictionary<string, ParticleMaterial> materials) = Drawing();
        ParticleSystem viewModel = drawing with
        {
            Parameters = new Dictionary<string, DmxValue>(drawing.Parameters, StringComparer.Ordinal)
            {
                ["view model effect"] = new(DmxAttributeType.Boolean, 1d),
            },
        };
        CollationView skyOnly = Looking with { Views = new RenderableViews([], [0], default) };

        (IReadOnlyList<ParticleBatch> Main, IReadOnlyList<ParticleBatch> Sky) Built(ParticleSystem system)
        {
            ParticleEffects effects = new();
            IReadOnlyList<ParticleBatch> main = [];

            for (int tick = 100; tick <= 104; tick++)
            {
                effects.Bursts([new ParticleBurst(1, system, At(100f), 100)], Interval, null, tick);
                main = [.. effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, skyOnly)];
            }

            return (main, [.. effects.BuildSky(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)]);
        }

        (IReadOnlyList<ParticleBatch> main, IReadOnlyList<ParticleBatch> sky) = Built(viewModel);
        main.ShouldHaveSingleItem().Pass.ShouldBe(ParticlePass.ViewModel);
        sky.ShouldBeEmpty();

        (main, sky) = Built(drawing);
        main.ShouldBeEmpty("the control: listed by the sky alone");
        sky.ShouldHaveSingleItem().Pass.ShouldBe(ParticlePass.Translucent);
    }

    /// <remarks>
    /// **An effect its creator marks a view-model effect is one whatever its definition says** (B69): an econ item's effect
    /// made on the view model is <c>SetIsViewModelEffect( true )</c> and filed <c>RENDER_GROUP_VIEW_MODEL_TRANSLUCENT</c>
    /// (econ_entity.cpp:1771-1775), and <c>m_bViewModelEffect</c> starts as the definition's (particles_new.cpp:68). The
    /// definition here has no flag, so without the mark it is the sky's (the control above).
    /// </remarks>
    [Test]
    public void Build_ABurstMarkedViewModel_IsTheViewModelPassWithoutTheDefinitionsFlag()
    {
        (ParticleSystem drawing, IReadOnlyDictionary<string, ParticleMaterial> materials) = Drawing();
        CollationView skyOnly = Looking with { Views = new RenderableViews([], [0], default) };
        ParticleEffects effects = new();
        IReadOnlyList<ParticleBatch> main = [];

        for (int tick = 100; tick <= 104; tick++)
        {
            effects.Bursts([new ParticleBurst(1, drawing, At(100f), 100) { ViewModel = true }], Interval, null, tick);
            main = [.. effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, skyOnly)];
        }

        main.ShouldHaveSingleItem().Pass.ShouldBe(ParticlePass.ViewModel);
        effects.BuildSky(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials).ShouldBeEmpty();
    }

    /// <remarks>
    /// **A model panel renders its effects one after another, each whole** (B734): `CBaseModelPanel::PostPaint3D` walks
    /// `m_particleList` and renders each (`basemodel_panel.cpp:904-912`). Three effects on materials a, b, a hand three batches
    /// in that order, where merging by material handed two.
    /// </remarks>
    [Test]
    public void Build_APanelsThreeEffectsOnTwoMaterials_AreThreeBatchesInListOrder()
    {
        ParticleSystem onA = Coloured("on_a", "a");
        ParticleSystem onB = Coloured("on_b", "b");
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(onA)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
            [ParticleEffects.MaterialOf(onB)] = new ParticleMaterial(null, [], SpriteBlend.Additive),
        };
        List<ParticleEffect> list = [new ParticleEffect(onA, null), new ParticleEffect(onB, null), new ParticleEffect(onA, null)];

        for (int step = 0; step < 4; step++)
        {
            foreach (ParticleEffect effect in list)
            {
                effect.Step(At(-100f), Interval);
            }
        }

        new ParticleEffects().Build(list, Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials)
            .Select(batch => batch.Material.Blend)
            .ShouldBe([SpriteBlend.Translucent, SpriteBlend.Additive, SpriteBlend.Translucent]);
    }

    /// <remarks>
    /// **A water view skips the whole effect when any collection in it reads the frame buffer** (B734): the walk skips a
    /// renderable whose <c>UsesPowerOfTwoFrameBufferTexture</c> is true (`viewrender.cpp:4614-4617`), and the effect's answers
    /// for its children too (client.dll <c>0x1808e7420</c>, <c>FUN_1808e7060</c>). A parent on `a` with a refracting child
    /// is not in the water view at all; with a plain child, the control, both are.
    /// </remarks>
    [Test]
    public void BuildWater_AnEffectWithARefractingChild_IsSkippedWhole()
    {
        ParticleSystem plainKid = Coloured("plain_kid", "b");
        ParticleSystem warpKid = Coloured("warp_kid", "warp");
        Dictionary<string, ParticleSystem> others = new(StringComparer.OrdinalIgnoreCase) { ["plain_kid"] = plainKid, ["warp_kid"] = warpKid };
        MapTexture sheet = new(4, 4, 4, 4, TextureImage.None, IsTransparent: true);
        Dictionary<string, ParticleMaterial> materials = new(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(Coloured("x", "a"))] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
            [ParticleEffects.MaterialOf(plainKid)] = new ParticleMaterial(null, [], SpriteBlend.Additive),
            [ParticleEffects.MaterialOf(warpKid)] = new ParticleMaterial(null, [], SpriteBlend.Translucent)
            {
                Refract = new RefractMaterial(sheet, 0.2f, (1f, 1f, 1f), null, 1, true, true),
            },
        };
        CollationView water = Looking with
        {
            Views = new RenderableViews([], null, default, [new RenderableView([0], default)]),
        };

        int WaterBatches(string child)
        {
            ParticleEffects effects = new();
            ParticleSystem parent = Coloured("parent", "a", child);

            for (int tick = 100; tick <= 104; tick++)
            {
                effects.Bursts([new ParticleBurst(1, parent, At(-100f), 100)], Interval, others, tick);
                effects.Build(Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials, water);
            }

            return effects.BuildWater(0, Vector3.Zero, Vector3.UnitY, Vector3.UnitZ, materials).Count;
        }

        WaterBatches("warp_kid").ShouldBe(0);
        WaterBatches("plain_kid").ShouldBe(2, "the control: parent and child");
    }

    /// <summary>A drawing system on a material, with an optional child.</summary>
    private static ParticleSystem Coloured(string name, string material, string? child = null) => Drawing().System with
    {
        Name = name,
        Children = child is null ? [] : [new ParticleChild(child)],
        Parameters = new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["time to sleep when not drawn"] = new(DmxAttributeType.Real, 0.15d),
            ["material"] = new(DmxAttributeType.Text, Text: $"effects\\{material}.vmt"),
        },
    };

    private static ParticleControlPoint At(float x) => new(new Vector3(x, 0f, 0f), Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ);

    /// <summary>The test system drawing through a renderer, so its quads can be read, and its one material.</summary>
    private static (ParticleSystem System, IReadOnlyDictionary<string, ParticleMaterial> Materials) Drawing()
    {
        ParticleSystem system = Sleepy() with
        {
            Renderers =
            [
                new ParticleFunction(
                    "render_animated_sprites", "draw", new Dictionary<string, DmxValue>(StringComparer.Ordinal)),
            ],
        };

        return (system, new Dictionary<string, ParticleMaterial>(StringComparer.OrdinalIgnoreCase)
        {
            [ParticleEffects.MaterialOf(system)] = new ParticleMaterial(null, [], SpriteBlend.Translucent),
        });
    }

    private static ParticleSystem Sleepy(double start = 0d) => new(
        Name: "test_sleepy",
        Emitters:
        [
            new ParticleFunction("emit_continuously", "emitter", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["emission_rate"] = new(DmxAttributeType.Real, 66d),
                ["emission_start_time"] = new(DmxAttributeType.Real, start),
            }),
        ],
        Initializers:
        [
            new ParticleFunction("Lifetime Random", "life", new Dictionary<string, DmxValue>(StringComparer.Ordinal)
            {
                ["lifetime_min"] = new(DmxAttributeType.Real, 0.5d),
                ["lifetime_max"] = new(DmxAttributeType.Real, 0.5d),
            }),
        ],
        Operators: [new ParticleFunction("Lifespan Decay", "decay", new Dictionary<string, DmxValue>(StringComparer.Ordinal))],
        Renderers: [],
        Children: [],
        Parameters: new Dictionary<string, DmxValue>(StringComparer.Ordinal)
        {
            ["time to sleep when not drawn"] = new(DmxAttributeType.Real, 0.15d),
        });
}
