using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// <c>C_SpriteRenderer</c> — the basis, the glow blend and the quad an `env_sprite` becomes (B378) —
/// and <c>CEngineSprite</c>'s edges, which place that quad about its origin (B390).
/// </summary>
/// <remarks>
/// **Written from the engine before anything drew a sprite**, which is the order this project keeps
/// for a reason: a conformance test written afterwards describes what was built, and that is the one
/// thing a parity test must never be.
///
/// The three functions, in the order `CSprite::DrawModel` reaches them —
/// <c>GetSpriteAxes</c> (`c_sprite.cpp:226`), <c>StandardGlowBlend</c> (`:147`) and
/// <c>DrawSpriteModel</c> (`:45`) — and the edges `CEngineSprite::Init` hands the last of them
/// (`spritemodel.cpp:311-328`).
/// </remarks>
public sealed class EntitySpriteConformanceTests
{
    private static readonly Vector3 ViewRight = new(1f, 0f, 0f);
    private static readonly Vector3 ViewUp = new(0f, 0f, 1f);
    private static readonly Vector3 ViewForward = new(0f, 1f, 0f);

    private static (Vector3 Right, Vector3 Up)? Axes(SpriteOrientation orientation, float roll = 0f) =>
        EntitySprites.Axes(
            orientation, new Vector3(100f, 200f, 50f), (0f, 0f, roll), ViewRight, ViewUp, ViewForward);

    [Test]
    public void Axes_ForAViewplaneParallelSprite_TakesTheViewsOwnRightAndUp()
    {
        Axes(SpriteOrientation.Parallel).ShouldBe((ViewRight, ViewUp));
    }

    /// <remarks>
    /// **The promotion happens BEFORE the switch and is the easiest line in the function to miss:**
    /// <c>if ( angles[2] != 0 &amp;&amp; type == SPR_VP_PARALLEL ) type = SPR_VP_PARALLEL_ORIENTED;</c>.
    /// A sprite with any roll at all stops being a plain billboard, so an implementation that
    /// switched first would ignore roll entirely and nothing on screen would look obviously wrong.
    ///
    /// Ninety degrees exactly, so the rotated basis is the view's up and its negated right — a
    /// quarter turn is the one angle whose result can be written down rather than computed by the
    /// same formula the code uses.
    /// </remarks>
    [Test]
    public void Axes_ForAParallelSpriteWithRoll_IsPromotedToTheRolledOrientation()
    {
        (Vector3 right, Vector3 up) = Axes(SpriteOrientation.Parallel, roll: 90f)!.Value;

        right.X.ShouldBe(0f, 0.0001f);
        right.Z.ShouldBe(1f, 0.0001f);

        up.X.ShouldBe(-1f, 0.0001f);
        up.Z.ShouldBe(0f, 0.0001f);
    }

    /// <remarks>
    /// **World up, and a right perpendicular to the view** — <c>up = (0,0,1)</c> with
    /// <c>right = ( forward.y, -forward.x, 0 )</c> normalised. The DEFAULT: the `Sprite` shader assigns
    /// it when a material declares no <c>$spriteorientation</c>, or names one it does not know
    /// (`sprite_dx9.cpp:99` and `:105`).
    ///
    /// **This remark used to say that `light_glow03` declares none, so that this branch draws every
    /// lamp halo in the game.** It declares `vp_parallel` (B390): the plain billboard draws them, and
    /// that sentence is how every glow came to be drawn upright.
    /// </remarks>
    [Test]
    public void Axes_ForTheDefaultOrientation_StandsTheSpriteUprightInTheWorld()
    {
        (Vector3 right, Vector3 up) = Axes(SpriteOrientation.ParallelUpright)!.Value;

        up.ShouldBe(Vector3.UnitZ);

        right.X.ShouldBe(1f, 0.0001f);
        right.Y.ShouldBe(0f, 0.0001f);
        right.Z.ShouldBe(0f, 0.0001f);
    }

    /// <remarks>
    /// **The engine REFUSES rather than drawing something wrong**, and this is the control that says
    /// the refusal is implemented: *"this will not work if the view direction is very close to
    /// straight up or down, because the cross product will be between two nearly parallel vectors"*,
    /// so `GetSpriteAxes` returns leaving the basis untouched. Looking straight down is not an exotic
    /// case in a demo viewer with a free camera.
    /// </remarks>
    [Test]
    public void Axes_ForTheDefaultOrientationLookingStraightDown_DrawsNothing()
    {
        EntitySprites.Axes(
            SpriteOrientation.ParallelUpright,
            new Vector3(100f, 200f, 50f),
            angles: (0f, 0f, 0f),
            ViewRight,
            ViewUp,
            viewForward: new Vector3(0f, 0f, -1f))
            .ShouldBeNull();
    }

    /// <remarks>
    /// **The entity's own basis, through `AngleVectors`** — <c>case SPR_ORIENTED: AngleVectors( angles,
    /// &amp;forward, &amp;right, &amp;up );</c> (`c_sprite.cpp:320-325`). This branch drew nothing until
    /// B390.
    ///
    /// Pitched a quarter turn so the answer can be written down rather than computed by the formula
    /// under test: a sprite pitched to face straight down has its right along −Y and its up along +X,
    /// and no other orientation produces either from this fixture's view.
    /// </remarks>
    [Test]
    public void Axes_ForAnOrientedSprite_TakesTheEntitysOwnAngles()
    {
        (Vector3 right, Vector3 up) = EntitySprites.Axes(
            SpriteOrientation.Oriented,
            new Vector3(100f, 200f, 50f),
            (Pitch: 90f, Yaw: 0f, Roll: 0f),
            ViewRight,
            ViewUp,
            ViewForward)!.Value;

        right.X.ShouldBe(0f, 0.0001f);
        right.Y.ShouldBe(-1f, 0.0001f);
        right.Z.ShouldBe(0f, 0.0001f);

        up.X.ShouldBe(1f, 0.0001f);
        up.Y.ShouldBe(0f, 0.0001f);
        up.Z.ShouldBe(0f, 0.0001f);
    }

    /// <remarks>
    /// **A world glow keeps its world size; every other glow does not.** The branch is
    /// <c>if (rendermode != kRenderWorldGlow) *pscale *= dist * (1.0f/200.0f);</c>, and TF2's lamp
    /// halos are `kRenderWorldGlow` — so getting this backwards would make every glow in the game
    /// swell as the camera retreated. At 600 units a screen-space glow would come back at three times
    /// the scale, which is the number this pins.
    /// </remarks>
    [Test]
    public void GlowBlend_ForAScreenSpaceGlow_GrowsTheScaleWithDistance()
    {
        (float _, float scale) = EntitySprites.GlowBlend(
            RenderModes.Glow, renderFx: 0, brightness: 255, distance: 600f, visible: 1f, scale: 1f);

        scale.ShouldBe(3f, 0.0001f);
    }

    [Test]
    public void GlowBlend_ForAWorldGlow_LeavesTheScaleAlone()
    {
        (float _, float scale) = EntitySprites.GlowBlend(
            RenderModes.WorldGlow, renderFx: 0, brightness: 255, distance: 600f, visible: 1f,
            scale: 1f);

        scale.ShouldBe(1f);
    }

    /// <remarks>
    /// **`(1200*1200)/(dist*dist)`, clamped** — so a glow is at full strength anywhere inside 1,200
    /// units and falls off with the square beyond it. At 2,400 units that is a quarter exactly, which
    /// is the value a wrong exponent or a wrong constant could not also produce.
    /// </remarks>
    [Test]
    public void GlowBlend_AtTwiceTheFullBrightnessDistance_IsAQuarter()
    {
        (float blend, float _) = EntitySprites.GlowBlend(
            RenderModes.WorldGlow, renderFx: 0, brightness: 255, distance: 2400f, visible: 1f,
            scale: 1f);

        blend.ShouldBe(0.25f, 0.0001f);
    }

    [Test]
    public void GlowBlend_InsideTheFullBrightnessDistance_IsClampedToOne()
    {
        (float blend, float _) = EntitySprites.GlowBlend(
            RenderModes.WorldGlow, renderFx: 0, brightness: 255, distance: 100f, visible: 1f,
            scale: 1f);

        blend.ShouldBe(1f);
    }

    /// <remarks>
    /// **`kRenderFxNoDissipation` returns before the distance fade is computed at all**, so such a
    /// glow is its own brightness times its visibility however far away it is. The early return is
    /// what makes it a separate test rather than a value of the one above.
    /// </remarks>
    [Test]
    public void GlowBlend_ForNoDissipation_IgnoresDistanceEntirely()
    {
        (float blend, float _) = EntitySprites.GlowBlend(
            RenderModes.WorldGlow, EntitySprites.NoDissipation, brightness: 51, distance: 100000f,
            visible: 1f, scale: 1f);

        blend.ShouldBe(0.2f, 0.0001f);
    }

    /// <remarks>
    /// **Blocked line of sight draws nothing**, which is `PixelVisibility_FractionVisible`'s
    /// no-query-handle path: <c>GlowSightDistance( position, true ) &gt; 0.0f ? 1.0f : 0.0f</c>, and
    /// `GlowSightDistance` answers −1 when its trace hits anything.
    /// </remarks>
    [Test]
    public void GlowBlend_WhenNothingOfTheGlowIsVisible_IsZero()
    {
        (float blend, float _) = EntitySprites.GlowBlend(
            RenderModes.WorldGlow, renderFx: 0, brightness: 255, distance: 100f, visible: 0f,
            scale: 1f);

        blend.ShouldBe(0f);
    }

    /// <remarks>
    /// **The `Sprite` shader's own switch, mode by mode** (`sprite_dx9.cpp:227`): the entity's render
    /// mode picks the blend, through the material `CEngineSprite::Init` built for that mode
    /// (`spritemodel.cpp:279`) — never the material's own text (B391). Additive is <c>SRC_ALPHA,
    /// ONE</c>; translucent is <c>SRC_ALPHA, ONE_MINUS_SRC_ALPHA</c>.
    ///
    /// **And the depth state is the mode's too**, from the same branches: every blended mode calls
    /// <c>EnableDepthWrites( false )</c>; the two glow modes alone add <c>EnableDepthTest( false )</c>
    /// (`sprite_dx9.cpp:264-265`); <c>kRenderNormal</c> enables no blending and leaves depth as the
    /// initial shadow state has it, tested and written (`:229-241`).
    /// </remarks>
    [TestCase(RenderModes.Normal, SpriteBlend.Opaque, SpriteDepth.TestAndWrite)]
    [TestCase(RenderModes.TransColor, SpriteBlend.Translucent, SpriteDepth.TestNoWrite)]
    [TestCase(RenderModes.TransTexture, SpriteBlend.Translucent, SpriteDepth.TestNoWrite)]
    [TestCase(RenderModes.Glow, SpriteBlend.Additive, SpriteDepth.Off)]
    [TestCase(RenderModes.TransAlpha, SpriteBlend.Translucent, SpriteDepth.TestNoWrite)]
    [TestCase(RenderModes.TransAdd, SpriteBlend.Additive, SpriteDepth.TestNoWrite)]
    [TestCase(RenderModes.TransAddFrameBlend, SpriteBlend.Additive, SpriteDepth.TestNoWrite)]
    [TestCase(RenderModes.WorldGlow, SpriteBlend.Additive, SpriteDepth.Off)]
    public void PassesFor_EachSinglePassMode_IsTheShadersOnePass(
        int renderMode, SpriteBlend blend, SpriteDepth depth)
    {
        EntitySprites.PassesFor(renderMode).ShouldBe([new SpritePass(blend, depth)]);
    }

    /// <remarks>
    /// **`kRenderTransAlphaAdd` draws twice, in this order** (`sprite_dx9.cpp:297-330`): first
    /// <c>BlendFunc( SHADER_BLEND_SRC_ALPHA, SHADER_BLEND_ONE_MINUS_SRC_ALPHA )</c>, then — after
    /// <c>SetInitialShadowState()</c> and <c>EnableDepthWrites( false )</c> again —
    /// <c>BlendFunc( SHADER_BLEND_ONE_MINUS_SRC_ALPHA, SHADER_BLEND_ONE )</c>. Both depth-tested,
    /// neither written. Drawn as one translucent pass until now.
    /// </remarks>
    [Test]
    public void PassesFor_TransAlphaAdd_IsTranslucentThenInverseAlphaAdded()
    {
        EntitySprites.PassesFor(RenderModes.TransAlphaAdd).ShouldBe(
        [
            new SpritePass(SpriteBlend.Translucent, SpriteDepth.TestNoWrite),
            new SpritePass(SpriteBlend.InverseAlphaAdd, SpriteDepth.TestNoWrite),
        ]);
    }

    /// <summary>A sprite whose material states `$ignorez` is tested in none of its passes, whatever its mode (B1344).</summary>
    [TestCase(EngineSprite.SpriteShader, RenderModes.TransAlphaAdd, 2)]
    [TestCase("UnlitGeneric", RenderModes.Normal, 1)]
    public void PassesFor_ASpriteThatIgnoresZ_TestsNoDepth(string shader, int renderMode, int passes)
    {
        EngineSprite sprite = EngineSprite.Init(
            new MapTexture(1, 1, 1, 1, TextureImage.None, IsTransparent: true), [], SpriteBlend.Additive, SpriteOrientation.Parallel,
            origin: null, constantColor: (1f, 1f, 1f, 1f), ignoresVertexColors: true, shader: shader);

        EntitySprites.PassesFor(sprite, renderMode).ShouldAllBe(static pass => pass.Depth == SpriteDepth.TestNoWrite, "the control");
        EntitySprites.PassesFor(sprite with { Material = sprite.Material with { Depth = SpriteDepth.Off } }, renderMode)
            .Select(static pass => pass.Depth).ShouldBe(Enumerable.Repeat(SpriteDepth.Off, passes));
    }

    /// <remarks>
    /// **`kRenderEnvironmental` and `kRenderNone` have no material at all** — `CEngineSprite::Init`
    /// skips both (`spritemodel.cpp:281`) — so there is nothing to draw, which is a different answer
    /// from any blend.
    /// </remarks>
    [TestCase(RenderModes.Environmental)]
    [TestCase(RenderModes.None)]
    public void PassesFor_AModeWithNoMaterial_DrawsNothing(int renderMode)
    {
        EntitySprites.PassesFor(renderMode).ShouldBeEmpty();
    }

    /// <remarks>
    /// **A world-space scale is divided by the material's SMALLER dimension** —
    /// <c>renderscale /= MIN( GetWidth(), GetHeight() )</c>. Using the larger, or using
    /// `GetRenderBounds`' <c>MAX</c> from the other branch, is wrong for any sprite that is not
    /// square: 64 over a 128×256 material is 0.5, where the wrong dimension gives 0.25.
    /// </remarks>
    [Test]
    public void RenderScale_ForAWorldSpaceScale_DividesByTheSmallerDimension()
    {
        EntitySprites.RenderScale(64f, worldSpace: true, width: 128, height: 256)
            .ShouldBe(0.5f);
    }

    [Test]
    public void RenderScale_ForAnOrdinaryScale_IsTheMultiplierUntouched()
    {
        EntitySprites.RenderScale(0.25f, worldSpace: false, width: 128, height: 256)
            .ShouldBe(0.25f);
    }

    /// <remarks>
    /// <c>if ( fscale &gt; 0 ) scale = fscale; else scale = 1.0f;</c> — `DrawSpriteModel`'s first
    /// statement. A sprite that never sent a scale is drawn at its authored size rather than
    /// vanishing, which is the difference between a missing feature and an invisible one.
    /// </remarks>
    [Test]
    public void RenderScale_ForANonPositiveScale_IsOne()
    {
        EntitySprites.RenderScale(0f, worldSpace: false, width: 128, height: 256).ShouldBe(1f);
    }

    /// <remarks>
    /// **The default, and the only symmetric case**: <c>origin = ( -width * 0.5f, height * 0.5f )</c>
    /// when the material declares no vector, then <c>up = origin[1]; down = origin[1] - m_height; left
    /// = origin[0]; right = m_width + origin[0];</c> (`spritemodel.cpp:313-328`).
    /// </remarks>
    [Test]
    public void Extents_WhenTheMaterialDeclaresNoOrigin_AreCentred()
    {
        SpriteExtents.Of(64, 32, origin: null).ShouldBe(new SpriteExtents(-32f, 32f, 16f, -16f));
    }

    /// <remarks>
    /// **An origin chosen so that all four edges differ**, which is what makes a swapped axis or a
    /// dropped negation visible: a quarter across and three quarters down a 64×32 texture gives
    /// <c>origin = ( -64 * 0.25, 32 * 0.75 ) = ( -16, 24 )</c>, so left −16, right 48, up 24 and down
    /// −8. A centred reading gives ±32 and ±16, and swapping X for Y gives none of these.
    /// </remarks>
    [Test]
    public void Extents_ForAnOffCentreOrigin_PutEachEdgeWhereTheEngineDoes()
    {
        SpriteExtents.Of(64, 32, (0.25f, 0.75f)).ShouldBe(new SpriteExtents(-16f, 48f, 24f, -8f));
    }

    /// <remarks>
    /// **The value three shipped materials declare**, `[ 0.50 0.00 ]`: the top edge ON the origin and
    /// the whole quad below it.
    /// </remarks>
    [Test]
    public void Extents_ForAnOriginOnTheTopEdge_HangTheQuadBelowIt()
    {
        SpriteExtents.Of(64, 32, (0.5f, 0f)).ShouldBe(new SpriteExtents(-32f, 32f, 0f, -32f));
    }

    /// <remarks>
    /// **Sized by what the texture was authored at, not what was decoded**:
    /// <c>m_width = m_material[0]-&gt;GetMappingWidth();</c> (`spritemodel.cpp:294-295`). A 128x64 glow
    /// that the quality cap decoded at 64x32 is still 128 by 64, with its edges at ±64 and ±32. Not
    /// square, so a width and height swapped shows too.
    /// </remarks>
    [Test]
    public void Init_ATextureDecodedBelowItsAuthoredSize_IsSizedByTheAuthoredSize()
    {
        EngineSprite sprite = EngineSprite.Init(
            new MapTexture(64, 32, 128, 64, TextureImage.None, IsTransparent: true),
            [],
            SpriteBlend.Additive,
            SpriteOrientation.Parallel,
            origin: null,
            constantColor: (1f, 1f, 1f, 1f),
            ignoresVertexColors: true);

        (sprite.Width, sprite.Height).ShouldBe((128, 64));
        sprite.Extents.ShouldBe(new SpriteExtents(-64f, 64f, 32f, -32f));
    }

    /// <remarks>
    /// **The quad spans the material's size, centred**, because `CEngineSprite::Init` falls back to
    /// <c>origin = ( -width * 0.5f, height * 0.5f )</c> when `$spriteorigin` is absent and then sets
    /// up/down/left/right from it. A 64×32 material at scale 2 is therefore 128 by 64 world units
    /// about its origin — and the exact corner is what says the halves were not confused.
    /// </remarks>
    [Test]
    public void Corners_ForACentredSprite_SpanTheMaterialsSizeAboutTheOrigin()
    {
        List<DetailSpriteVertex> corners = [];

        EntitySprites.Corners(
            origin: Vector3.Zero,
            right: ViewRight,
            up: ViewUp,
            extents: SpriteExtents.Of(64, 32, origin: null),
            scale: 2f,
            colour: Vector3.One,
            alpha: 1f,
            corners);

        corners.Count.ShouldBe(6, "two triangles, which is what the renderer draws");

        corners[0].X.ShouldBe(-64f, "half of 64, doubled");
        corners[0].Z.ShouldBe(-32f, "half of 32, doubled");

        corners[2].X.ShouldBe(64f);
        corners[2].Z.ShouldBe(32f);
    }

    /// <remarks>
    /// The colour and alpha reach every corner, since the engine writes one `Color4ubv` per vertex
    /// and the blend has already been multiplied into r/g/b by the time `DrawSpriteModel` runs.
    /// </remarks>
    [Test]
    public void Corners_ForADimmedGlow_CarryTheBlendedColourOnEveryCorner()
    {
        List<DetailSpriteVertex> corners = [];

        EntitySprites.Corners(
            Vector3.Zero, ViewRight, ViewUp, SpriteExtents.Of(64, 64, origin: null), 1f,
            colour: new Vector3(0.25f, 0.5f, 0.75f), alpha: 0.5f, corners);

        foreach (DetailSpriteVertex corner in corners)
        {
            corner.Red.ShouldBe(0.25f);
            corner.Green.ShouldBe(0.5f);
            corner.Blue.ShouldBe(0.75f);
            corner.Alpha.ShouldBe(0.5f);
        }
    }

    /// <remarks>
    /// **`CSprite::GetRenderBounds`** (`Sprite.cpp:660-685`): a cube of half the render scale, times the larger of the
    /// sprite's sides unless the scale is in world units. Scale 0.5 on a 64 by 32 sprite: 0.25 × 64 = 16. A world-space
    /// scale of 40 is 20 whatever the size.
    /// </remarks>
    [TestCase(0.5f, false, 16f)]
    [TestCase(40f, true, 20f)]
    public void RenderBounds_Unturned_IsACubeOfHalfTheScale(float scale, bool worldSpace, float half)
    {
        SceneSprite state = SceneSprite.Default with { Scale = scale, ScaleIsWorldSpace = worldSpace };

        EntitySprites.RenderBounds(state, 64, 32, new Vector3(100f, 0f, 0f), default)
            .ShouldBe((new Vector3(100f - half, -half, -half), new Vector3(100f + half, half, half)));
    }

    /// <remarks>
    /// **Turned by its angles** (`DefaultRenderBoundsWorldspace`, `clientleafsystem.cpp:377-389`): a cube of 16 turned 45
    /// degrees in yaw spans 16 × (cos 45 + sin 45) = 22.627 in x and y, and 16 in z.
    /// </remarks>
    [Test]
    public void RenderBounds_TurnedInYaw_IsTheTurnedCubesBox()
    {
        SceneSprite state = SceneSprite.Default with { Scale = 0.5f };

        (Vector3 min, Vector3 max) = EntitySprites.RenderBounds(state, 64, 32, Vector3.Zero, (0f, 45f, 0f));

        max.X.ShouldBe(22.627f, 0.001f);
        max.Y.ShouldBe(22.627f, 0.001f);
        max.Z.ShouldBe(16f, 0.001f);
        min.ShouldBe(-max);
    }
}
