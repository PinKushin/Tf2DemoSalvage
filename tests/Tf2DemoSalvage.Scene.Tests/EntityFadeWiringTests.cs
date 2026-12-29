using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The distance fade reaches the drawn instance, not just <see cref="EntityFade"/>.
/// </summary>
/// <remarks>
/// **This file exists because B268 was a wiring defect, not an arithmetic one.**
/// <c>FxBlend.Compute</c> already took <c>clientSideFade</c>, already multiplied it in, and was
/// already unit-tested — and no caller ever passed it, so every entity drew opaque at any distance.
/// A test of <see cref="EntityFade.DistanceAlpha"/> alone would have passed throughout, which is
/// exactly the gap `docs/memory/output-level-assertion-or-it-is-not-done.md` describes.
///
/// So these assert on <c>ModelInstance.Alpha</c> coming out of <c>EntityModelSet.Instances</c> —
/// the call the renderer makes — and predict the exact byte rather than checking it moved.
/// </remarks>
public sealed class EntityFadeWiringTests
{
    /// <summary>A band whose falloff lands on whole numbers, so the test can predict one.</summary>
    private const float Near = 100f;

    /// <summary>The far end of that band.</summary>
    private const float Far = 300f;

    [Test]
    public void Instances_WithTheEyeInsideTheFadeBand_CarryThePartialAlpha()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];

        // 200 units out, so squared: near 10,000, far 90,000, here 40,000.
        // 255 / (90,000 - 10,000) * (90,000 - 40,000) = 159.375, truncated to 159.
        SceneProp[] props = [Faded(x: 200f)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.Count.ShouldBe(1);
        instances[0].Alpha.ShouldBe(159);
    }

    [Test]
    public void Instances_WithTheEyeInsideTheNearBound_CarryFullAlpha()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];

        SceneProp[] props = [Faded(x: 50f)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances[0].Alpha.ShouldBe(255, "nothing inside m_fadeMinDist fades at all");
    }

    [Test]
    public void Instances_PastTheFarBound_CarryZeroAlpha()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];

        SceneProp[] props = [Faded(x: 400f)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances[0].Alpha.ShouldBe(0, "past m_fadeMaxDist the engine draws nothing of it");
    }

    /// <remarks>
    /// **The control for the three above, and it is the one that would have caught the defect.**
    /// The eye is at the same place and the entity declares no band, so the fade must not touch it.
    /// If the wiring multiplied in something other than the distance fade — a stale value, a
    /// mis-keyed lookup — this is where an entity that should be opaque comes back dimmed.
    /// </remarks>
    [Test]
    public void Instances_WithNoFadeBandDeclared_CarryFullAlphaAtAnyDistance()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];

        SceneProp[] props = [Prop(x: 4000f)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances[0].Alpha.ShouldBe(255);
    }

    /// <remarks>
    /// **B74: the mid capture point's base, as the wire sends it, draws opaque from far away.** cp_process_f12's
    /// mid <c>cap_point_base.mdl</c> (entity 344 at tick 20000 of <c>demostf-cp_process_f12-2026-08-08-2207.dem</c>)
    /// carries <c>m_fadeMinDist -1</c>, <c>m_fadeMaxDist 0</c> and <c>m_flFadeScale 0</c>; the engine's first branch
    /// reads that as no fade (`cdll_util.cpp:1057-1058`), and a scale of zero measures no screen fade either.
    /// </remarks>
    [Test]
    public void Instances_TheMidCapturePointsWireFadeFromFarAway_CarryFullAlpha()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];

        SceneProp[] props =
        [
            new(
                1,
                "models/props_gameplay/cap_point_base.mdl",
                SceneMath.Classify("models/props_gameplay/cap_point_base.mdl"),
                new ScenePose { X = 2000f, FadeMinimumDistance = -1f, FadeMaximumDistance = 0f, FadeScale = 0f },
                null),
        ];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.ShouldHaveSingleItem().Alpha.ShouldBe(255);
    }

    /// <remarks>
    /// **A viewer with no eye must not fade everything to nothing.** `ViewOrigin` is null until a
    /// frame has been posed, and `Instances` is reachable before that — from a test, and from the
    /// first frame after a level change. Zero would be a plausible-looking origin and would put the
    /// whole map inside the band of anything near the world origin.
    /// </remarks>
    [Test]
    public void Instances_BeforeAViewOriginIsKnown_CarryFullAlpha()
    {
        EntityModelSet models = new();
        List<ModelInstance> instances = [];

        SceneProp[] props = [Faded(x: 4000f)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances[0].Alpha.ShouldBe(255);
    }

    /// <remarks>
    /// **The same blend tells the shadow** (B702): `ComputeFxBlend` ends with `SetFalloffBias( m_ShadowHandle, 255 -
    /// m_nRenderFXBlend )` (`c_baseentity.cpp:3548-3552`). The prop drawn at 159 leaves a bias of 96; the opaque control
    /// leaves 0; one never posed reads 0.
    /// </remarks>
    [Test]
    public void Instances_AFadedProp_LeavesItsShadowTheFalloffBias255MinusItsBlend()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        SceneProp faded = Faded(x: 200f);
        SceneProp opaque = Prop(x: 4000f) with { EntityIndex = 2 };
        SceneProp[] props = [faded, opaque];

        models.ShadowFalloffBias(faded).ShouldBe((byte)0, "never posed");
        models.Add(props, OneTriangle);
        models.Instances(props, []);

        models.ShadowFalloffBias(faded).ShouldBe((byte)96);
        models.ShadowFalloffBias(opaque).ShouldBe((byte)0);
        models.ShadowFalloffBias(faded with { ModelPath = "models/props/barrel.mdl" })
            .ShouldBe((byte)0, "a new entity in the reused index has a new shadow, not the old one's bias");
    }

    /// <remarks>
    /// **Each sub-view fades an entity from its own eye, and a later view with the same id keeps the first one's** (B716).
    /// `ComputeTranslucentRenderLeaf` calls `ComputeFxBlend` per view unless it ran this frame for the same view id
    /// (`clientleafsystem.cpp:1403-1436`), and the distance fade reads `CurrentViewOrigin()` (`cdll_util.cpp:1078`). The prop is
    /// 200 units from the main eye (159, as above). The first camera is 50 units from it, inside the band (255); the second, 200
    /// out, shares `VIEW_MONITOR` and keeps 255. A refraction view 200 out has its own id and fades to 159.
    /// </remarks>
    [Test]
    public void Instances_TwoCamerasAndAWaterView_EachFadesFromItsOwnEyeAndASharedIdKeepsTheFirsts()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props = [Faded(x: 200f)];

        ViewFrustum alongX = ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f);

        RenderableView At(float x, int viewId) =>
            new([0], alongX, (x, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), (1f, 0f, 0f), null, viewId, 1024f);

        models.Add(props, ModelFramesFixture.BoxedTriangle);
        models.Instances(
            props, instances, frustum: alongX,
            views: new RenderableViews(
                [0], null, default, [At(400f, RenderableViews.WaterGlowView(WaterViewKind.Refraction))],
                [new MonitorRenderableView(At(150f, RenderableViews.MonitorGlowView), 0),
                 new MonitorRenderableView(At(400f, RenderableViews.MonitorGlowView), 0)]));

        instances[0].Alpha.ShouldBe(159, "the main view's own, from its eye");
        models.MonitorEntriesOf(instances).Select(entries => entries.ShouldHaveSingleItem().Alpha).ShouldBe([255, 255]);
        models.WaterEntriesOf(instances).ShouldHaveSingleItem().ShouldHaveSingleItem().Alpha.ShouldBe(159);
    }

    /// <remarks>
    /// **One stamp per renderable, its last view's** (B716, Fable review): `m_TranslucencyCalculatedView` holds one view id
    /// (`clientleafsystem.cpp:1421-1433`), so a view of another id between two of one id makes the second compute again. The
    /// monitor's refraction, 50 units from the prop (255); the monitor's world view, 200 out (159); the main view's
    /// refraction, 200 out, shares the first's id but the monitor came between, so it computes its own (159).
    /// </remarks>
    [Test]
    public void Instances_AViewOfAnotherIdBetweenTwoOfOne_TheSecondComputesItsOwn()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props = [Faded(x: 200f)];
        ViewFrustum alongX = ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f);
        int refraction = RenderableViews.WaterGlowView(WaterViewKind.Refraction);

        RenderableView At(float x, int viewId) =>
            new([0], alongX, (x, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), (1f, 0f, 0f), null, viewId, 1024f);

        models.Add(props, ModelFramesFixture.BoxedTriangle);
        models.Instances(
            props, instances, frustum: alongX,
            views: new RenderableViews(
                [0], null, default, [At(150f, refraction), At(400f, refraction)],
                [new MonitorRenderableView(At(400f, RenderableViews.MonitorGlowView), 1)]));

        models.WaterEntriesOf(instances).Select(entries => entries.ShouldHaveSingleItem().Alpha).ShouldBe([255, 159]);
        models.MonitorEntriesOf(instances).ShouldHaveSingleItem().ShouldHaveSingleItem().Alpha.ShouldBe(159);
    }

    /// <remarks>
    /// **An entity's screen fades** (B717): `UTIL_ComputeEntityFade` lowers the distance fade to the smaller of
    /// `ComputeLevelScreenFade` and `ComputeViewScreenFade` (`cdll_util.cpp:1137-1153`), each over half the render bounds'
    /// diagonal at the render origin and divided by `m_flFadeScale`. The box is 32 by 32 by 64, so the radius is 39.19; at 1000
    /// units through a lens with `[1][1]` 1 and a 1000-pixel viewport the sphere is 78.38 pixels wide. A 50..100 range gives
    /// (78.38 − 50) × 255 / 50 = 144. Scale 2 halves the width to 39.19, under 50: 0. Scale 0 turns both off: 255.
    /// </remarks>
    [TestCase(1f, true, false, 144)]
    [TestCase(1f, false, true, 144)]
    [TestCase(2f, true, false, 0)]
    [TestCase(0f, true, true, 255)]
    public void Instances_AnEntitySmallOnScreen_TakesTheLowerScreenFade(float scale, bool level, bool view, int alpha)
    {
        EntityModelSet models = new()
        {
            ViewOrigin = (0f, 0f, 0f),
            ScreenView = new ScreenFadeView((0f, 0f, 0f), (1f, 0f, 0f), (0f, 0f, 1f), 1f, 1000f),
            LevelScreenFade = level ? ScreenFadeRange.Set(50f, 100f) : default,
            ViewScreenFade = view ? ScreenFadeRange.Set(50f, 100f) : default,
        };
        List<ModelInstance> instances = [];
        SceneProp[] props =
        [
            new(1, "models/props/crate.mdl", SceneMath.Classify("models/props/crate.mdl"), new ScenePose { X = 1000f, FadeScale = scale }, null),
        ];

        models.Add(props, ModelFramesFixture.BoxedTriangle);
        models.Instances(props, instances);

        instances.ShouldHaveSingleItem().Alpha.ShouldBe(alpha);
    }

    /// <remarks>
    /// **A move child's sphere is at its render origin, not its wire origin** (B717, Fable review): `SendProxy_Origin` sends
    /// the LOCAL origin (B551), so a child at (0, 0, 0) under a parent 1000 units out is at (1000, 0, 0), 78.38 pixels wide,
    /// 144 under 50..100. Measured at its local origin, the eye itself, it would be enormous and opaque.
    /// </remarks>
    [Test]
    public void Instances_AMoveChildSmallOnScreen_IsMeasuredWhereItsParentPutsIt()
    {
        EntityModelSet models = new()
        {
            ViewOrigin = (0f, 0f, 0f),
            ScreenView = new ScreenFadeView((0f, 0f, 0f), (1f, 0f, 0f), (0f, 0f, 1f), 1f, 1000f),
            LevelScreenFade = ScreenFadeRange.Set(50f, 100f),
        };
        List<ModelInstance> instances = [];
        SceneProp parent = new(
            1, "models/props/crate.mdl", SceneMath.Classify("models/props/crate.mdl"), new ScenePose { X = 1000f }, null);
        SceneProp child = new(
            2, "models/props/barrel.mdl", SceneMath.Classify("models/props/barrel.mdl"), new ScenePose { FadeScale = 1f }, 1);
        SceneProp[] props = [parent, child];

        models.Add(props, ModelFramesFixture.BoxedTriangle);
        models.Instances(props, instances);

        instances.Single(each => each.ModelPath == "models/props/barrel.mdl").Alpha.ShouldBe(144);
    }

    /// <remarks>
    /// **An entity the 3D sky collates fades from the sky eye** (B717): `ComputeDistanceFade` reads `CurrentViewOrigin()`
    /// (`cdll_util.cpp:1078`), the sky view's while it collates. 50 units from the sky eye is inside the band, 255, where the
    /// main eye's 200 gives 159.
    /// </remarks>
    [Test]
    public void Instances_AnEntityTheSkyCollates_FadesFromTheSkyEye()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props = [Faded(x: 200f)];
        ViewFrustum alongX = ViewFrustum.Perspective((0f, 0f, 0f), (1f, 0f, 0f), (0f, -1f, 0f), (0f, 0f, 1f), 1f, 10000f, 90f, 60f);

        models.Add(props, ModelFramesFixture.BoxedTriangle);
        models.Instances(props, instances, frustum: alongX, views: new RenderableViews([], [0], alongX, SkyOrigin: (150f, 0f, 0f)));

        instances.ShouldHaveSingleItem().InSky.ShouldBeTrue();
        instances[0].Alpha.ShouldBe(255);
    }

    /// <summary>A prop that declares the fade band this file predicts against.</summary>
    private static SceneProp Faded(float x) =>
        new(
            1,
            "models/props/crate.mdl",
            SceneMath.Classify("models/props/crate.mdl"),
            new ScenePose
            {
                X = x,
                FadeMinimumDistance = Near,
                FadeMaximumDistance = Far,
            },
            null);

    /// <summary>
    /// The distance is to `WorldSpaceCenter()` (`cdll_util.cpp:1080`), the middle of what the entity collides by, wherever its model is lit (B1243).
    /// </summary>
    [Test]
    public void Instances_AModelLitFarFromItself_FadesByItsOwnMiddle()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp[] props =
            [Faded(x: 190f) with { Collision = new SceneCollision(3, 4, 0) { Mins = (0f, -5f, -5f), Maxs = (20f, 5f, 5f) } }];

        models.Add(props, static model => OneTriangle(model) with { Illumination = (0f, 2600f, 0f) });
        models.Instances(props, instances);

        instances[0].Alpha.ShouldBe(159);
    }

    /// <summary>`flCurrentDistanceSq *= flDistFactor * flDistFactor` (`cdll_util.cpp:1082-1087`): 400 away through a half is 200 (B1244).</summary>
    [Test]
    public void Instances_WhileTheLocalPlayerIsZoomed_FadeFartherOut()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f), DistanceFactor = 0.5f };
        List<ModelInstance> instances = [];
        SceneProp[] props = [Faded(x: 400f)];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances[0].Alpha.ShouldBe(159);
    }

    /// <remarks>`GetColorModulation` (`c_baseentity.cpp:3568-3573`), B974: each over 255, and white as none.</remarks>
    [Test]
    public void Instances_AnEntityWithAColor_CarryItOverTwoFiftyFive()
    {
        EntityModelSet models = new() { ViewOrigin = (0f, 0f, 0f) };
        List<ModelInstance> instances = [];
        SceneProp plain = Prop(x: 50f);
        SceneProp[] props = [plain with { Pose = plain.Pose with { RenderColor = (51, 255, 0) } }, plain with { EntityIndex = 2 }];

        models.Add(props, OneTriangle);
        models.Instances(props, instances);

        instances.ConvertAll(static one => one.Color).ShouldBe([(0.2f, 1f, 0f), null]);
    }

    /// <summary>The same prop with no band, for the control.</summary>
    private static SceneProp Prop(float x) =>
        new(
            1,
            "models/props/crate.mdl",
            SceneMath.Classify("models/props/crate.mdl"),
            new ScenePose { X = x },
            null);

    /// <summary>The smallest model that draws.</summary>
    private static PropModels.ModelFrames OneTriangle(string model) =>
        ModelFramesFixture.OneTriangle(model);
}
