using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// That the sprite pass draws what each sprite's MATERIAL asks for (B390).
/// </summary>
/// <remarks>
/// **The output-level test B378 did not have.** `EntitySprites` was conformance-tested function by
/// function and every branch of `GetSpriteAxes` passed — while the one caller passed the literal
/// <c>SPR_VP_PARALLEL_UPRIGHT</c> for every sprite, so four of the five branches were reachable only
/// from their own tests (`docs/memory/output-level-assertion-or-it-is-not-done.md`).
///
/// **Straight down is where the orientations disagree about whether to draw at all.** The upright
/// kinds build their basis from a cross product against world up and REFUSE within one degree of it;
/// the viewplane kinds take the view's own axes and never refuse. So a glow seen from above is drawn
/// or skipped according to nothing but its orientation — a count, not a picture, and exact.
/// </remarks>
public sealed class EntitySpriteBatchesTests
{
    private const string Glow = "materials/sprites/light_glow03.vmt";

    /// <remarks>
    /// `light_glow03` as it ships: `"$spriteorientation" "vp_parallel"`. Drawn from overhead, because
    /// nothing about a viewplane-parallel sprite depends on where the camera points.
    /// </remarks>
    [Test]
    public void Build_AViewplaneParallelGlowSeenFromStraightAbove_IsDrawn()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Overhead(sprites, SpriteOrientation.Parallel);

        sprites.Drawn.ShouldBe(1);
        batches.Count.ShouldBe(1);
        batches[0].Corners.Count.ShouldBe(6, "two triangles");
    }

    /// <remarks>
    /// **The control, and the reason the test above means anything.** The same glow with the DEFAULT
    /// orientation is refused from the same place — <c>if ((dot &gt; 0.999848f) || (dot &lt;
    /// -0.999848f)) return;</c> — so the only difference between the two runs is which orientation
    /// reached `GetSpriteAxes`. A pass that ignored the material would give this answer for both.
    /// </remarks>
    [Test]
    public void Build_AnUprightGlowSeenFromStraightAbove_IsRefused()
    {
        EntitySpriteBatches sprites = new();

        Overhead(sprites, SpriteOrientation.ParallelUpright).ShouldBeEmpty();

        sprites.Drawn.ShouldBe(0);
        sprites.Skipped.ShouldBe(1);
    }

    /// <remarks>
    /// **The origin reaches the corners.** `[ 0.50 0.00 ]` puts the quad's top edge on the sprite's
    /// origin, so every corner is at or below it along the view's up, where a centred quad would put
    /// half of them above.
    /// </remarks>
    [Test]
    public void Build_AGlowWhoseOriginIsItsTopEdge_HangsBelowIt()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Overhead(
            sprites, SpriteOrientation.Parallel, SpriteExtents.Of(128, 128, (0.5f, 0f)));

        // Looking straight down with the view's up along +Y, "above the origin" is +Y.
        batches[0].Corners.ShouldAllBe(corner => corner.Y <= 0f);
        batches[0].Corners.ShouldContain(corner => corner.Y < -1f);
    }

    /// <remarks>
    /// **The black square** (B391). `light_glow03`'s own text reads translucent — its `$additive` is
    /// commented out — and its texture is opaque black around the glow, so drawing it by the material's
    /// text paints the black. The engine never asks the text: `CEngineSprite::Init` builds one material
    /// per render mode (`spritemodel.cpp:279`) and the `Sprite` shader draws `kRenderWorldGlow` with
    /// <c>BlendFunc( SHADER_BLEND_SRC_ALPHA, SHADER_BLEND_ONE )</c> (`sprite_dx9.cpp:260`), where black
    /// adds nothing.
    /// </remarks>
    [Test]
    public void Build_AWorldGlowWhoseMaterialReadsTranslucent_IsDrawnAdditive()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(sprites, RenderModes.WorldGlow);

        batches.Count.ShouldBe(1);
        batches[0].Material.Blend.ShouldBe(SpriteBlend.Additive);
    }

    /// <remarks>
    /// **The control: the MODE decides, in both directions.** A `kRenderTransColor` sprite whose
    /// material text says additive is drawn translucent, because that mode's material is
    /// <c>SRC_ALPHA, ONE_MINUS_SRC_ALPHA</c> whatever the text says. A pass that made every sprite
    /// additive would pass the test above and fail this one.
    /// </remarks>
    [Test]
    public void Build_ATranslucentModeSpriteWhoseMaterialReadsAdditive_IsDrawnTranslucent()
    {
        EntitySpriteBatches sprites = new();

        Seen(sprites, RenderModes.TransColor, SpriteBlend.Additive)[0].Material.Blend
            .ShouldBe(SpriteBlend.Translucent);
    }

    /// <remarks>
    /// **The entity's color reaches every corner** (B391): `CSprite::DrawModel` passes
    /// <c>m_clrRender-&gt;r/g/b</c> (`Sprite.cpp:806`), a glow multiplies them by its blend, and the
    /// pixel shader multiplies the texture by the result. At 500 units a world glow's blend is one, so
    /// the corners carry the color exactly — where this drew every sprite white.
    /// </remarks>
    [Test]
    public void Build_ATintedGlow_CarriesItsRenderColorIntoEveryCorner()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches =
            Seen(sprites, RenderModes.WorldGlow, color: (255, 128, 0));

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(1f, 0.0001f);
            corner.Green.ShouldBe(128f / 255f, 0.0001f);
            corner.Blue.ShouldBe(0f, 0.0001f);
        }
    }

    /// <remarks>
    /// **`GlowBlend` is for the two glow modes and nothing else** — <c>if (( rendermode == kRenderGlow )
    /// || ( rendermode == kRenderWorldGlow )) blend *= GlowBlend( ... );</c> (`c_sprite.cpp:414`). A
    /// `kRenderTransAdd` sprite 2,400 units away is therefore neither faded — the glow fade there would
    /// be a quarter — nor grown, where `GlowBlend` would multiply a non-world glow's scale by
    /// <c>dist / 200</c>, twelve. So its corners carry full white and sit at the material's own ±64.
    /// </remarks>
    [Test]
    public void Build_AnAdditiveSpriteFarAway_IsNeitherFadedNorGrownByTheGlowRule()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(sprites, RenderModes.TransAdd, height: 2400f);

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(1f, 0.0001f);
            System.MathF.Abs(corner.X).ShouldBe(64f, 0.001f);
        }
    }

    /// <remarks>
    /// **`kRenderNormal` draws the texture alone.** Its shader branch passes no color flags —
    /// <c>SetSpriteCommonShadowState( 0 )</c> under <c>case kRenderNormal</c> (`sprite_dx9.cpp:229`) — so
    /// the vertex format carries no color and the pixel shader never multiplies by one: neither
    /// `m_clrRender` nor the brightness reaches it. A tinted, half-bright normal sprite therefore comes
    /// out white and opaque.
    /// </remarks>
    [Test]
    public void Build_ANormalModeSprite_DrawsTheTextureAlone()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches =
            Seen(sprites, RenderModes.Normal, color: (255, 128, 0), brightness: 128);

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(1f);
            corner.Green.ShouldBe(1f);
            corner.Blue.ShouldBe(1f);
            corner.Alpha.ShouldBe(1f);
        }
    }

    /// <remarks>
    /// **`kRenderNormal` is opaque and writes depth** (B391): its branch enables no blending and
    /// touches no depth state (`sprite_dx9.cpp:229-241`), so it is drawn as the initial shadow state
    /// leaves it. Drawn translucent and unwritten until now.
    /// </remarks>
    [Test]
    public void Build_ANormalModeSprite_IsOpaqueAndWritesDepth()
    {
        EntitySpriteBatches sprites = new();

        ParticleMaterial material = Seen(sprites, RenderModes.Normal)[0].Material;

        material.Blend.ShouldBe(SpriteBlend.Opaque);
        material.Depth.ShouldBe(SpriteDepth.TestAndWrite);
    }

    /// <remarks>
    /// **The glow modes turn the depth test off** — <c>EnableDepthTest( false )</c>
    /// (`sprite_dx9.cpp:265`) — which is safe only because `GlowBlend`'s visibility gate has already
    /// refused a glow whose centre is hidden. The gate is here (`GlowSight`, B378), so the test can go.
    /// </remarks>
    [Test]
    public void Build_AWorldGlow_IsNotDepthTested()
    {
        EntitySpriteBatches sprites = new();

        Seen(sprites, RenderModes.WorldGlow)[0].Material.Depth.ShouldBe(SpriteDepth.Off);
    }

    /// <remarks>
    /// **The control: an additive sprite that is NOT a glow keeps the test.** `kRenderTransAdd` shares
    /// the glow's blend and not its depth state (`sprite_dx9.cpp:341-343`), so a pass that turned the
    /// test off for every additive sprite passes the test above and fails this one.
    /// </remarks>
    [Test]
    public void Build_ATransAddSprite_IsDepthTested()
    {
        EntitySpriteBatches sprites = new();

        Seen(sprites, RenderModes.TransAdd)[0].Material.Depth.ShouldBe(SpriteDepth.TestNoWrite);
    }

    /// <remarks>
    /// **`kRenderTransAlphaAdd` is two draws of the same corners**, translucent and then
    /// <c>ONE_MINUS_SRC_ALPHA, ONE</c> (`sprite_dx9.cpp:297-330`), in that order.
    /// </remarks>
    [Test]
    public void Build_ATransAlphaAddSprite_DrawsBothPassesInTheShadersOrder()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(sprites, RenderModes.TransAlphaAdd);

        batches.Count.ShouldBe(2);
        batches[0].Material.Blend.ShouldBe(SpriteBlend.Translucent);
        batches[1].Material.Blend.ShouldBe(SpriteBlend.InverseAlphaAdd);
        batches[1].Corners.ShouldBe(batches[0].Corners);
        sprites.Drawn.ShouldBe(1, "one sprite, drawn twice");
    }

    /// <remarks>
    /// **`kRenderTransAddFrameBlend` takes neither the entity's color nor the material's `$color`.**
    /// Its constant is <c>color[0] = color[1] = color[2] = flFade * frameBlendAlpha; color[3] = 1.0f;</c>
    /// with <c>flFade = params[ALPHA]</c> (`sprite_dx9.cpp:359`, `:409-415`). The two frame draws weigh
    /// <c>1 - frac</c> and <c>frac</c>, which sum to one — so for a sprite whose frames are not
    /// carried, one draw of grey <c>$alpha</c> at alpha one. The vertex color is off by default, as for
    /// mode 5.
    /// </remarks>
    [Test]
    public void Build_ATransAddFrameBlendSprite_IsTheMaterialsAlphaAsGrey()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(
            sprites,
            RenderModes.TransAddFrameBlend,
            color: (255, 128, 0),
            brightness: 128,
            constant: (0.5f, 0.25f, 1f, 0.75f));

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(0.75f, 0.0001f);
            corner.Green.ShouldBe(0.75f, 0.0001f);
            corner.Blue.ShouldBe(0.75f, 0.0001f);
            corner.Alpha.ShouldBe(1f, 0.0001f);
        }
    }

    /// <remarks>
    /// **With <c>$ignorevertexcolors 0</c> the entity's color and brightness multiply the grey**
    /// (`sprite_dx9.cpp:361-364`), and the constant's alpha of one leaves the brightness as the alpha.
    /// </remarks>
    [Test]
    public void Build_ATransAddFrameBlendSpriteThatKeepsVertexColors_MultipliesTheGrey()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(
            sprites,
            RenderModes.TransAddFrameBlend,
            color: (255, 128, 0),
            brightness: 128,
            constant: (0.5f, 0.25f, 1f, 0.75f),
            ignoresVertexColors: false);

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(0.75f, 0.0001f);
            corner.Green.ShouldBe(0.75f * 128f / 255f, 0.0001f);
            corner.Blue.ShouldBe(0f, 0.0001f);
            corner.Alpha.ShouldBe(128f / 255f, 0.0001f);
        }
    }

    /// <remarks>
    /// **`kRenderTransAdd` draws with the MATERIAL's color** (B391): <c>flags = SHADER_USE_CONSTANT_COLOR</c>,
    /// and the vertex color only <c>if( !params[ IGNOREVERTEXCOLORS ]-&gt;GetIntValue() )</c>
    /// (`sprite_dx9.cpp:334-338`), which defaults to one. So a tinted, half-bright entity on a material of
    /// <c>$color [0.5 0.25 1]</c>, <c>$alpha 0.5</c> draws the material's numbers exactly, and none of its own.
    /// </remarks>
    [Test]
    public void Build_ATransAddSprite_TakesTheMaterialsColorAndNotTheEntitys()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(
            sprites,
            RenderModes.TransAdd,
            color: (255, 128, 0),
            brightness: 128,
            constant: (0.5f, 0.25f, 1f, 0.5f));

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(0.5f, 0.0001f);
            corner.Green.ShouldBe(0.25f, 0.0001f);
            corner.Blue.ShouldBe(1f, 0.0001f);
            corner.Alpha.ShouldBe(0.5f, 0.0001f);
        }
    }

    /// <remarks>
    /// **With <c>$ignorevertexcolors 0</c> both reach the pixel**, one multiplied into the other —
    /// <c>sample *= i.color;</c> then <c>sample *= g_Color;</c> (`sprite_ps2x.fxc:35-41`). Every channel
    /// differs from both inputs, so neither alone can produce it.
    /// </remarks>
    [Test]
    public void Build_ATransAddSpriteThatKeepsVertexColors_MultipliesTheTwo()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(
            sprites,
            RenderModes.TransAdd,
            color: (255, 128, 0),
            brightness: 128,
            constant: (0.5f, 0.25f, 1f, 0.5f),
            ignoresVertexColors: false);

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(0.5f, 0.0001f);
            corner.Green.ShouldBe(0.25f * 128f / 255f, 0.0001f);
            corner.Blue.ShouldBe(0f, 0.0001f);
            corner.Alpha.ShouldBe(0.5f * 128f / 255f, 0.0001f);
        }
    }

    /// <remarks>
    /// **The control: the constant color is `kRenderTransAdd`'s alone.** The glow modes pass
    /// <c>SHADER_USE_VERTEX_COLOR</c> and nothing else (`sprite_dx9.cpp:271`, `:275`), so a world glow on
    /// the same material draws the entity's color and ignores the material's. A pass that applied the
    /// constant to every sprite would pass both tests above and fail this one.
    /// </remarks>
    [Test]
    public void Build_AWorldGlow_IgnoresTheMaterialsConstantColor()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Seen(
            sprites,
            RenderModes.WorldGlow,
            color: (255, 128, 0),
            constant: (0.5f, 0.25f, 1f, 0.5f));

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            corner.Red.ShouldBe(1f, 0.0001f);
            corner.Green.ShouldBe(128f / 255f, 0.0001f);
            corner.Blue.ShouldBe(0f, 0.0001f);
            corner.Alpha.ShouldBe(1f, 0.0001f);
        }
    }

    /// <remarks>
    /// **A glow asks the occlusion system as its ENTITY, with its own proxy** (B521) — `CSprite::GlowBlend`
    /// (`c_sprite.cpp:210-216`): <c>params.Init( entorigin, m_flGlowProxySize, aspect )</c>, then
    /// <c>StandardGlowBlend( params, &amp;m_queryHandle, … )</c>, whose result multiplies the color.
    /// </remarks>
    [Test]
    public void Build_AWorldGlowHalfHidden_AsksAsItsEntityAndDrawsHalfAsBright()
    {
        GlowQuery asked = default;

        IReadOnlyList<ParticleBatch> batches = Seen(
            new EntitySpriteBatches(),
            RenderModes.WorldGlow,
            visible: query => { asked = query; return 0.5f; });

        asked.ShouldBe(new GlowQuery(42, Vector3.Zero, SceneSprite.Default.GlowProxySize, 1f));
        batches[0].Corners[0].Red.ShouldBe(0.5f, 0.0001f);
    }

    /// <summary>One viewplane-parallel sprite at the origin, seen from straight above.</summary>
    /// <param name="sprites">The pass under test.</param>
    /// <param name="renderMode">The entity's <c>m_nRenderMode</c>.</param>
    /// <param name="materialBlend">What the material's own TEXT says; translucent, as `light_glow03`'s does.</param>
    /// <param name="color">The entity's <c>m_clrRender</c> red, green and blue; white when omitted.</param>
    /// <param name="height">How far above the sprite the camera is.</param>
    /// <param name="brightness">The sprite's <c>m_nBrightness</c>, which is its alpha.</param>
    /// <param name="constant">The material's <c>$color</c> and <c>$alpha</c>; opaque white when omitted.</param>
    /// <param name="ignoresVertexColors">The material's <c>$ignorevertexcolors</c>, true by default as in the shader.</param>
    /// <param name="visible">The occlusion fraction; wholly seen when omitted.</param>
    private static IReadOnlyList<ParticleBatch> Seen(
        EntitySpriteBatches sprites,
        int renderMode,
        SpriteBlend materialBlend = SpriteBlend.Translucent,
        (byte Red, byte Green, byte Blue)? color = null,
        float height = 500f,
        int brightness = 255,
        (float Red, float Green, float Blue, float Alpha)? constant = null,
        bool ignoresVertexColors = true,
        System.Func<GlowQuery, float>? visible = null)
    {
        EngineSprite sprite = new(
            new ParticleMaterial(
                new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true), [], materialBlend),
            128,
            128,
            SpriteOrientation.Parallel,
            SpriteExtents.Of(128, 128, origin: null),
            constant ?? (1f, 1f, 1f, 1f),
            ignoresVertexColors);

        SceneProp prop = new(
            EntityIndex: 42,
            ModelPath: Glow,
            Kind: SceneModelKind.Sprite,
            Pose: new ScenePose
            {
                RenderMode = renderMode,
                RenderColor = color ?? ((byte)255, (byte)255, (byte)255),
                Sprite = SceneSprite.Default with { Brightness = brightness },
            });

        return sprites.Build(
            [prop],
            eye: new Vector3(0f, 0f, height),
            viewRight: Vector3.UnitX,
            viewUp: Vector3.UnitY,
            viewForward: -Vector3.UnitZ,
            sprites: new Dictionary<string, EngineSprite>(System.StringComparer.OrdinalIgnoreCase)
            {
                [Glow] = sprite,
            },
            visible: visible ?? (_ => 1f));
    }

    /// <remarks>
    /// **A sprite the view does not collate is never drawn and asks no glow query** (B711): `CSprite::GetRenderBounds` is a
    /// cube of half the render scale times the larger side — 0.5 × 128 = 64 at scale 1 — and the view's cull is asked of it.
    /// The control draws the same sprite when the view collates it.
    /// </remarks>
    [Test]
    public void Build_ASpriteTheViewDoesNotCollate_IsCulledAndAsksNothing()
    {
        EntitySpriteBatches sprites = new();
        (Vector3 Min, Vector3 Max) asked = default;
        int queries = 0;

        Overhead(sprites, SpriteOrientation.Parallel, sees: box => { asked = box; return false; }, visible: _ => { queries++; return 1f; })
            .ShouldBeEmpty();

        (sprites.Drawn, sprites.Culled, queries).ShouldBe((0, 1, 0));
        asked.ShouldBe((new Vector3(-64f), new Vector3(64f)));

        Overhead(sprites, SpriteOrientation.Parallel, sees: _ => true).ShouldNotBeEmpty();
        sprites.Drawn.ShouldBe(1);
    }

    /// <remarks>
    /// **Each sprite is its own translucent renderable** (B734): <c>CSprite</c> is filed by <c>GetRenderGroup</c> as
    /// <c>RENDER_GROUP_TRANSLUCENT_ENTITY</c> (`c_baseentity.cpp:5661-5702`) and drawn whole in its leaf's sorted run of
    /// <c>DrawTranslucentRenderables</c>. So two `kRenderTransAdd` sprites on one material are two placed batches, each at the
    /// place the view gave its box and centred on its render origin (`CSprite::GetRenderBounds` is a cube about it,
    /// `Sprite.cpp:660-676`) — where merging by material made one unplaced batch.
    /// </remarks>
    [Test]
    public void Build_TwoTransAddSpritesOnOneMaterialGivenAPlace_AreTwoRenderablesEachAtItsPlaceAndCentre()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Pair(sprites, RenderModes.TransAdd, place: box => box.Min.X < 0f ? 4 : 9);

        batches.Count.ShouldBe(2);
        batches.ShouldAllBe(batch => batch.Corners.Count == 6);
        batches[0].Placement.ShouldNotBeNull().Place.ShouldBe(4);
        batches[0].Placement!.Value.Centre.ShouldBe((-100f, 0f, 0f));
        batches[0].Placement!.Value.Origin.ShouldBe((-100f, 0f, 0f));
        batches[1].Placement.ShouldNotBeNull().Place.ShouldBe(9);
        batches[1].Placement!.Value.Centre.ShouldBe((100f, 0f, 0f));
        batches[1].Placement!.Value.Renderable.ShouldNotBe(batches[0].Placement!.Value.Renderable);
    }

    /// <remarks>
    /// **A glow-mode sprite is drawn by the no-Z pass, in the walk's order** (B734): `C_BaseEntity::IgnoresZBuffer` is
    /// <c>kRenderGlow || kRenderWorldGlow</c> (`c_baseentity.cpp:1844`), the walk's <c>DrawTranslucentRenderable( ..., false )</c>
    /// returns for it (`viewrender.cpp:4338`), and <c>DrawNoZBufferTranslucentRenderables</c> draws it after, walking the same
    /// sorted list (`:4427-4458`). So the same pair as world glows are two placed renderables in that pass — the control for
    /// the test above, which differs in nothing but the mode.
    /// </remarks>
    [Test]
    public void Build_TwoWorldGlowsGivenAPlace_AreTwoRenderablesOfTheNoDepthPass()
    {
        EntitySpriteBatches sprites = new();

        IReadOnlyList<ParticleBatch> batches = Pair(sprites, RenderModes.WorldGlow, place: box => box.Min.X < 0f ? 4 : 9);

        batches.Count.ShouldBe(2);
        batches.ShouldAllBe(batch => batch.Pass == ParticlePass.IgnoresDepth);
        batches.Select(batch => batch.Placement!.Value.Place).ShouldBe([4, 9]);
    }

    /// <remarks>
    /// **A `kRenderNormal` sprite is an opaque renderable** (B734): its sprite model is never translucent to
    /// <c>IsTranslucent</c> — <c>model-&gt;flags &amp; 2</c>, which <c>Mod_LoadSprite</c> never sets (engine.dll build 11191711,
    /// <c>0x1801cc530</c>, <c>FUN_180106500</c>) — and its blend is 255, so <c>GetRenderGroup</c> answers
    /// <c>RENDER_GROUP_OPAQUE_ENTITY</c> and the opaque pass draws it. A `kRenderTransAdd` pair in the test above is translucent.
    /// </remarks>
    [Test]
    public void Build_TwoNormalSpritesGivenAPlace_AreDrawnInTheOpaquePass() =>
        Pair(new EntitySpriteBatches(), RenderModes.Normal, place: _ => 4)
            .ShouldAllBe(batch => batch.Pass == ParticlePass.Opaque);

    /// <remarks>
    /// **`GetRenderGroup` then `IgnoresZBuffer`, row by row** (`c_baseentity.cpp:5661-5702`, `:1844`): a zero blend is opaque
    /// before anything else; `kRenderNormal` at 255 is opaque, below it translucent; `kRenderEnvironmental` is
    /// <c>RENDER_GROUP_OTHER</c>, drawn by nothing; the glow modes ignore depth; the other modes are translucent.
    /// `kRenderNone` is opaque whatever its blend, asked before the blend is (`:5664-5665`).
    /// </remarks>
    [TestCase(RenderModes.None, 255, ParticlePass.Opaque)]
    [TestCase(RenderModes.None, 128, ParticlePass.Opaque)]
    [TestCase(RenderModes.Normal, 255, ParticlePass.Opaque)]
    [TestCase(RenderModes.Normal, 254, ParticlePass.Translucent)]
    [TestCase(RenderModes.TransAdd, 0, ParticlePass.Opaque)]
    [TestCase(RenderModes.TransAdd, 255, ParticlePass.Translucent)]
    [TestCase(RenderModes.Glow, 128, ParticlePass.IgnoresDepth)]
    [TestCase(RenderModes.WorldGlow, 255, ParticlePass.IgnoresDepth)]
    [TestCase(RenderModes.Environmental, 0, ParticlePass.Opaque)]
    public void PassFor_AModeAndBlend_IsTheGroupsPass(int renderMode, int blend, ParticlePass expected) =>
        EntitySprites.PassFor(renderMode, blend).ShouldBe(expected);

    [Test]
    public void PassFor_EnvironmentalWithABlend_IsDrawnByNothing() =>
        EntitySprites.PassFor(RenderModes.Environmental, 200).ShouldBeNull();

    /// <remarks>
    /// **A sprite hung from a mover is drawn where it hangs** (B1254): `CSprite::DrawModel` hands on `GetAbsOrigin()` and
    /// `GetAbsAngles()` (`Sprite.cpp:795-800`), and the wire has its offset. One that hangs from nothing is not asked about.
    /// </remarks>
    [Test]
    public void Build_ASpriteHungFromAnEntity_IsDrawnWhereItHangs()
    {
        List<int> asked = [];
        IReadOnlyList<ParticleBatch> batches = Pair(
            new EntitySpriteBatches(), RenderModes.TransAdd, _ => 1, hung: 42, stands: prop =>
            {
                asked.Add(prop.EntityIndex);
                return prop.Pose with { X = 700f };
            });

        asked.ShouldBe([42]);
        batches.Select(batch => (batch.Corners.Min(corner => corner.X) + batch.Corners.Max(corner => corner.X)) / 2f).Order()
            .ShouldBe([-100f, 700f], 1e-3f);
    }

    /// <summary>Two sprites of one material at x = ±100, seen from 500 units above.</summary>
    private static IReadOnlyList<ParticleBatch> Pair(
        EntitySpriteBatches sprites, int renderMode, System.Func<(Vector3 Min, Vector3 Max), int> place, int? hung = null,
        System.Func<SceneProp, ScenePose>? stands = null)
    {
        EngineSprite sprite = new(
            new ParticleMaterial(
                new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true), [], SpriteBlend.Additive),
            128,
            128,
            SpriteOrientation.Parallel,
            SpriteExtents.Of(128, 128, origin: null),
            (1f, 1f, 1f, 1f),
            IgnoresVertexColors: true);

        SceneProp At(int entity, float x) => new(
            EntityIndex: entity,
            ModelPath: Glow,
            Kind: SceneModelKind.Sprite,
            Pose: new ScenePose { X = x, RenderMode = renderMode, Sprite = SceneSprite.Default },
            AttachedTo: entity == hung ? 7 : null);

        return sprites.Build(
            [At(41, -100f), At(42, 100f)],
            eye: new Vector3(0f, 0f, 500f),
            viewRight: Vector3.UnitX,
            viewUp: Vector3.UnitY,
            viewForward: -Vector3.UnitZ,
            sprites: new Dictionary<string, EngineSprite>(System.StringComparer.OrdinalIgnoreCase) { [Glow] = sprite },
            visible: _ => 1f,
            sees: _ => true,
            placeOf: place,
            stands: stands);
    }

    /// <summary>One world glow at the origin, drawn by a camera 500 units above it looking down.</summary>
    private static IReadOnlyList<ParticleBatch> Overhead(
        EntitySpriteBatches sprites,
        SpriteOrientation orientation,
        SpriteExtents? extents = null,
        System.Func<(Vector3 Min, Vector3 Max), bool>? sees = null,
        System.Func<GlowQuery, float>? visible = null)
    {
        EngineSprite glow = new(
            new ParticleMaterial(
                new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true),
                [],
                SpriteBlend.Additive),
            128,
            128,
            orientation,
            extents ?? SpriteExtents.Of(128, 128, origin: null),
            (1f, 1f, 1f, 1f),
            IgnoresVertexColors: true);

        SceneProp prop = new(
            EntityIndex: 42,
            ModelPath: Glow,
            Kind: SceneModelKind.Sprite,
            Pose: new ScenePose { RenderMode = RenderModes.WorldGlow, Sprite = SceneSprite.Default });

        return sprites.Build(
            [prop],
            eye: new Vector3(0f, 0f, 500f),
            viewRight: Vector3.UnitX,
            viewUp: Vector3.UnitY,
            viewForward: -Vector3.UnitZ,
            sprites: new Dictionary<string, EngineSprite>(System.StringComparer.OrdinalIgnoreCase)
            {
                [Glow] = glow,
            },
            visible: visible ?? (_ => 1f),
            sees: sees);
    }

    /// <remarks>
    /// **`CSprite::DrawModel` draws `GetRenderScale()`** (`Sprite.cpp:786`, `:644-655`): a quarter of the way through a
    /// 2-second ramp from 2 to 4 draws at 2.5, the same corners as a settled sprite of scale 2.5 (the control).
    /// </remarks>
    [Test]
    public void Build_AScaleAQuarterThroughItsRamp_DrawsTheRampedScale()
    {
        SceneSprite ramping = SceneSprite.Default with
        {
            Scale = 4f, ScaleTime = 2f, ScaleRamp = new SpriteRamp(2f, 4f, 10d),
        };

        IReadOnlyList<ParticleBatch> ramped = Placed(new EntitySpriteBatches(), ramping, now: 10.5d);
        IReadOnlyList<ParticleBatch> settled = Placed(new EntitySpriteBatches(), SceneSprite.Default with { Scale = 2.5f }, now: 10.5d);

        ramped[0].Corners.ShouldBe(settled[0].Corners);
        ramped[0].Corners[0].X.ShouldNotBe(Placed(new EntitySpriteBatches(), SceneSprite.Default with { Scale = 4f }, now: 10.5d)[0].Corners[0].X);
    }

    /// <remarks>
    /// **The alpha is `GetRenderBrightness()`, truncated** (`Sprite.cpp:690-705`, `:805`): half way through a 1-second ramp
    /// from 0 to 255 is 127.5, cast to 127, the same corners as a settled brightness of 127.
    /// </remarks>
    [Test]
    public void Build_ABrightnessHalfWayThroughItsRamp_DrawsTheTruncatedRampedAlpha()
    {
        SceneSprite ramping = SceneSprite.Default with
        {
            Brightness = 255, BrightnessTime = 1f, BrightnessRamp = new SpriteRamp(0f, 255f, 10d),
        };

        IReadOnlyList<ParticleBatch> ramped = Placed(new EntitySpriteBatches(), ramping, now: 10.5d);

        ramped[0].Corners.ShouldBe(Placed(new EntitySpriteBatches(), SceneSprite.Default with { Brightness = 127 }, now: 10.5d)[0].Corners);

        // Controls: the networked 255 and a rounded 128 draw differently, so the corners carry the alpha.
        ramped[0].Corners.ShouldNotBe(Placed(new EntitySpriteBatches(), SceneSprite.Default with { Brightness = 255 }, now: 10.5d)[0].Corners);
        ramped[0].Corners.ShouldNotBe(Placed(new EntitySpriteBatches(), SceneSprite.Default with { Brightness = 128 }, now: 10.5d)[0].Corners);
    }

    /// <remarks>
    /// **The box the view collates is `GetRenderBounds`, of the ramped scale** (`Sprite.cpp:660-676`): a quarter of the way
    /// through a 2-second ramp from 2 to 4 is 2.5, and the box's half is half of 2.5 × 128 = 160.
    /// </remarks>
    [Test]
    public void Build_AScaleRamping_IsCollatedByTheRampedBox()
    {
        (Vector3 Min, Vector3 Max) asked = default;
        SceneSprite ramping = SceneSprite.Default with
        {
            Scale = 4f, ScaleTime = 2f, ScaleRamp = new SpriteRamp(2f, 4f, 10d),
        };

        Placed(new EntitySpriteBatches(), ramping, now: 10.5d, sees: box => { asked = box; return true; });

        asked.ShouldBe((new Vector3(-160f), new Vector3(160f)));
    }

    /// <remarks>
    /// **A glow's blend takes the ramped brightness** (`c_sprite.cpp:163-166`, `kRenderFxNoDissipation`): alpha / 255 times
    /// the visible fraction, so half way through a ramp from 0 to 255 the red is 127 / 255; the settled 255 would be 1.
    /// </remarks>
    [Test]
    public void Build_AGlowWhoseBrightnessRamps_BlendsByTheRampedBrightness()
    {
        SceneSprite ramping = SceneSprite.Default with
        {
            Brightness = 255, BrightnessTime = 1f, BrightnessRamp = new SpriteRamp(0f, 255f, 10d),
        };

        IReadOnlyList<ParticleBatch> batches = Placed(
            new EntitySpriteBatches(), ramping, now: 10.5d, renderMode: RenderModes.Glow, renderFx: EntitySprites.NoDissipation);

        batches[0].Corners[0].Red.ShouldBe(127f / 255f, 0.0001f);
    }

    /// <remarks>
    /// **The basis is built from the sprite's own origin, the corners at the attached place** (`c_sprite.cpp:431`, `:437`).
    /// A facing-upright sprite whose own origin is straight above the world origin is refused by `GetSpriteAxes` (its
    /// `-origin` is straight down), wherever it is attached. The control: the same sprite at the attached place itself
    /// draws.
    /// </remarks>
    [Test]
    public void Build_AnAttachedUprightSprite_TakesItsBasisFromItsOwnOrigin()
    {
        EntitySpriteBatches sprites = new();
        SceneSprite attached = SceneSprite.Default with { AttachedTo = 7 };

        Placed(
            sprites,
            attached,
            place: _ => new SpritePlace(new Vector3(100f, 0f, 0f), OnViewModel: false),
            orientation: SpriteOrientation.FacingUpright,
            own: new Vector3(0f, 0f, 1000f)).ShouldBeEmpty();
        sprites.Skipped.ShouldBe(1);

        Placed(sprites, SceneSprite.Default, orientation: SpriteOrientation.FacingUpright, own: new Vector3(100f, 0f, 0f))
            .ShouldNotBeEmpty();
    }

    /// <remarks>
    /// **An attached sprite is drawn, and collated, at its entity's attachment** (`GetRenderOrigin`, `Sprite.cpp:817-833`;
    /// <c>DrawSprite</c>'s <c>effect_origin</c>, `c_sprite.cpp:386-404`): the place the caller resolves, 100 units along x,
    /// so the box the view is asked of is centred there and so are the corners.
    /// </remarks>
    [Test]
    public void Build_ASpriteAttachedToAnEntity_IsCollatedAndDrawnAtItsPlace()
    {
        (Vector3 Min, Vector3 Max) asked = default;
        SceneSprite attached = SceneSprite.Default with { AttachedTo = 7, Attachment = 1 };

        IReadOnlyList<ParticleBatch> batches = Placed(
            new EntitySpriteBatches(),
            attached,
            place: _ => new SpritePlace(new Vector3(100f, 0f, 0f), OnViewModel: false),
            sees: box => { asked = box; return true; });

        ((asked.Min + asked.Max) / 2f).ShouldBe(new Vector3(100f, 0f, 0f));
        float centreX = 0f;

        foreach (DetailSpriteVertex corner in batches[0].Corners)
        {
            centreX += corner.X;
        }

        (centreX / batches[0].Corners.Count).ShouldBe(100f, 0.001f);
    }

    /// <remarks>
    /// **"don't draw viewmodel effects in reflections"** (`c_sprite.cpp:395-401`): a sprite whose attached entity draws
    /// in a viewmodel render group is refused in <c>VIEW_REFLECTION</c>, counted as skipped. The control: the same sprite
    /// in any other view is drawn.
    /// </remarks>
    [Test]
    public void Build_InTheReflection_ASpriteOnAViewModelIsNotDrawn()
    {
        EntitySpriteBatches sprites = new();
        SceneSprite attached = SceneSprite.Default with { AttachedTo = 7 };
        System.Func<SceneProp, SpritePlace?> onViewModel = _ => new SpritePlace(Vector3.Zero, OnViewModel: true);

        Placed(sprites, attached, place: onViewModel, reflection: true).ShouldBeEmpty();
        (sprites.Drawn, sprites.Skipped).ShouldBe((0, 1));

        Placed(sprites, attached, place: onViewModel, reflection: false).ShouldNotBeEmpty();
        sprites.Drawn.ShouldBe(1);
    }

    /// <summary>One translucent sprite at the origin, seen from 500 units above.</summary>
    private static IReadOnlyList<ParticleBatch> Placed(
        EntitySpriteBatches sprites,
        SceneSprite state,
        double now = 0d,
        System.Func<SceneProp, SpritePlace?>? place = null,
        bool reflection = false,
        System.Func<(Vector3 Min, Vector3 Max), bool>? sees = null,
        int renderMode = RenderModes.TransTexture,
        int renderFx = 0,
        SpriteOrientation orientation = SpriteOrientation.Parallel,
        Vector3 own = default)
    {
        EngineSprite sprite = new(
            new ParticleMaterial(
                new MapTexture(128, 128, 128, 128, TextureImage.None, IsTransparent: true), [], SpriteBlend.Translucent),
            128,
            128,
            orientation,
            SpriteExtents.Of(128, 128, origin: null),
            (1f, 1f, 1f, 1f),
            IgnoresVertexColors: false);

        SceneProp prop = new(
            EntityIndex: 42,
            ModelPath: Glow,
            Kind: SceneModelKind.Sprite,
            Pose: new ScenePose
            {
                X = own.X, Y = own.Y, Z = own.Z, RenderMode = renderMode, RenderFx = renderFx, Sprite = state,
            });

        return sprites.Build(
            [prop],
            eye: new Vector3(0f, 0f, 500f),
            viewRight: Vector3.UnitX,
            viewUp: Vector3.UnitY,
            viewForward: -Vector3.UnitZ,
            sprites: new Dictionary<string, EngineSprite>(System.StringComparer.OrdinalIgnoreCase)
            {
                [Glow] = sprite,
            },
            visible: _ => 1f,
            sees: sees,
            now: now,
            place: place,
            reflection: reflection);
    }
}
