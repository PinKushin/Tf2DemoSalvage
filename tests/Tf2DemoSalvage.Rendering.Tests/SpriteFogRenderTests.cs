using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Fog on what the sprite pass draws, by its shader (`sprite_ps2x.fxc:47-51`, `cable_ps2x.fxc:52-54`, `particlesphere_ps2x.fxc:63`; B1109).</summary>
/// <remarks>
/// A quad over the whole target under an identity camera, its depth 0 at the left and 1 at the right, in fog from 0 to 1: the factor is the
/// depth, and what is kept one less its square (`BlendPixelFog`). Drawn at 0.4 of a white texel, as stored: 102 of 255 with no fog.
/// The eye is at the target's middle at depth 0, a unit from its left edge.
/// </remarks>
public sealed class SpriteFogRenderTests
{
    private const int Size = 64;

    private static readonly SceneFog Fog = new(0f, 1f, 0.2f, 0.2f, 0.2f, 1f);

    /// <summary>By the pixel: a beam is one quad from its lamp to its far end, and the corners alone would leave half at the middle.</summary>
    [TestCase(0, 102)]
    [TestCase(Size / 2, 76)]
    [TestCase(Size * 3 / 4, 45)]
    [TestCase(Size - 1, 2)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_ASpriteThatAddsInFog_FadesBySquareOfItsDepth(int x, int stored) =>
        At(x, White(SpriteBlend.Additive, EngineSprite.SpriteShader), Fog).ShouldBeInRange(stored - 2, stored + 2);

    /// <summary>The most a fog may be is asked before the square: half of it keeps three quarters, at any distance past half.</summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_ASpriteInFogOfHalfDensity_KeepsThreeQuarters() =>
        At(Size - 1, White(SpriteBlend.Additive, EngineSprite.SpriteShader), Fog with { MaxDensity = 0.5f }).ShouldBeInRange(75, 78);

    /// <summary>
    /// In full fog each is the fog's color, 0.2, or black where it adds. Written with no curve or with one, the color is stored as it is:
    /// shaderapi takes it out of the curve only for what is written through it.
    /// </summary>
    [TestCase(EngineSprite.SpriteShader, SpriteBlend.Translucent, true, 51)]
    [TestCase(EngineSprite.SpriteShader, SpriteBlend.Translucent, false, 51)]
    [TestCase("UnlitGeneric", SpriteBlend.Translucent, false, 51)]
    [TestCase("UnlitGeneric", SpriteBlend.Additive, false, 0)]
    [TestCase("UnlitTwoTexture", SpriteBlend.Translucent, false, 51)]
    [TestCase("Cable", SpriteBlend.Translucent, false, 51)]
    [TestCase("Cable", SpriteBlend.Additive, false, 51)]
    [TestCase(ParticleMaterial.SphereShader, SpriteBlend.Translucent, true, 51)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_InFullFog_IsTheFogsColorOrBlackWhereItAdds(string shader, SpriteBlend blend, bool stored, int expected) =>
        At(Size - 1, White(blend, shader) with { GammaSpace = stored }, Fog with { End = 0.5f }).ShouldBeInRange(expected - 1, expected + 1);

    /// <summary>A cable's own pixel shader, its normal map facing the eye: what has no fog on it is its texel by the vertex color.</summary>
    [TestCase(false)]
    [TestCase(true)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_ACableWithItsNormalMap_TakesTheFogsColor(bool fogged)
    {
        MapTexture up = new(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 128, 128, 255, 255 }), IsTransparent: false);

        int red = At(Size - 1, White(SpriteBlend.Opaque, "Cable") with { GammaSpace = false, CableBump = up }, fogged ? Fog with { End = 0.5f } : null);

        red.ShouldBeInRange(fogged ? 50 : 160, fogged ? 52 : 175, "0.4 in linear light is stored as 170");
    }

    /// <summary>The fog's color is uploaded times the view's tone-map scale, under integer HDR.</summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_InFullFogAtHalfTheToneMapScale_IsHalfItsColor() =>
        At(Size - 1, White(SpriteBlend.Translucent, EngineSprite.SpriteShader), Fog with { End = 0.5f }, toneMapScale: 0.5f).ShouldBeInRange(24, 27);

    /// <summary>Radial fog, as official maps have it: by the distance for a cable and an unlit effect, by the depth for a sprite, which never asks for it.</summary>
    [TestCase("Cable", 0.6f)]
    [TestCase("UnlitGeneric", 0.6f)]
    [TestCase(EngineSprite.SpriteShader, 0f)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_InRadialFog_IsByDistanceOnlyForWhatAsks(string shader, float least)
    {
        // At the left edge the depth is 0 and the eye a unit away.
        int near = At(0, White(SpriteBlend.Additive, shader), Fog with { Radial = true, End = 1.2f, Red = 0f, Green = 0f, Blue = 0f });

        (1f - (near / 102f)).ShouldBeInRange(least, least + 0.12f);
    }

    /// <summary>What takes none: no fog, `$nofog`, a <c>SpriteCard</c>, a material that did not resolve.</summary>
    [TestCase(EngineSprite.SpriteShader, false, false)]
    [TestCase(EngineSprite.SpriteShader, true, true)]
    [TestCase("Cable", true, true)]
    [TestCase("SpriteCard", false, true)]
    [TestCase(null, false, true)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_WhatTakesNoFog_IsAsDrawn(string? shader, bool noFog, bool fogged) =>
        At(Size - 1, White(SpriteBlend.Additive, shader) with { NoFog = noFog }, fogged ? Fog : null).ShouldBeInRange(100, 104);

    /// <summary>What the map load makes of a lamp's two materials and of a rope's.</summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void SpriteMaterials_AsTheMapLoadReadsThem_FogByTheirPass()
    {
        IReadOnlyDictionary<string, EngineSprite> sprites = MapCache.Effects().SpriteMaterials;

        foreach (string lamp in (string[])["sprites/glow_test02.vmt", "sprites/light_glow03.vmt"])
        {
            (sprites[lamp].Material with { Blend = SpriteBlend.Additive }).ShaderAdds.Fog.ShouldBe(SpriteFog.ToBlack, lamp);
            (sprites[lamp].Material with { Blend = SpriteBlend.InverseAlphaAdd }).ShaderAdds.Fog.ShouldBe(SpriteFog.ToBlack, lamp);
            (sprites[lamp].Material with { Blend = SpriteBlend.Translucent }).ShaderAdds.Fog.ShouldBe(SpriteFog.ToColor, lamp);
        }

        sprites["cable/cable.vmt"].Material.ShaderAdds.Fog.ShouldBe(SpriteFog.ToColor);
    }

    private static ParticleMaterial White(SpriteBlend blend, string? shader) =>
        new(new MapTexture(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 255, 255, 255, 255 }), IsTransparent: true), [], blend)
        {
            Shader = shader,
            Adds = new SpriteAdds(0f, Sphere: shader == ParticleMaterial.SphereShader),
            GammaSpace = true,
            Depth = SpriteDepth.Off,
        };

    private static int At(int x, ParticleMaterial material, SceneFog? fog, float toneMapScale = 1f)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        StripPicture.Draw(target, Identity, MapCache.Effects(), []);
        target.DrawSprites(new ParticleBatch(Quad(), material), Identity, fog, toneMapScale);

        return target.PixelAt(x, Size / 2).Red;
    }

    /// <summary>
    /// Grass is an <c>UnlitGeneric</c> that covers: to the fog's color, 0.2, stored as it is, and in radial fog by its distance: a unit at the left
    /// edge, where its depth is 0. With no fog 0.4 in linear light is stored as 170.
    /// </summary>
    [TestCase(Size - 1, false, 51)]
    [TestCase(0, false, 170)]
    [TestCase(0, true, 51)]
    [TestCase(Size - 1, null, 170)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawDetailSprites_GrassInFog_GoesToTheFogsColor(int x, bool? radial, int expected) =>
        Grass(x, radial is { } round ? Fog with { End = 0.5f, Radial = round } : null, 1f).ShouldBeInRange(expected - 3, expected + 3);

    /// <summary>
    /// Grass is lit by the view's exposure as the ground is (`TONEMAP_SCALE_LINEAR`, `vertexlit_and_unlit_generic_ps2x.fxc:504`; B1226): 0.4 in linear
    /// light at half is 0.2, stored as 124. In full fog the fog's color is halved too.
    /// </summary>
    [TestCase(false, 124)]
    [TestCase(true, 34)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawDetailSprites_GrassAtHalfTheToneMapScale_IsHalfAsLight(bool fogged, int expected) =>
        Grass(Size - 1, fogged ? Fog with { End = 0.5f } : null, 0.5f).ShouldBeInRange(expected - 3, expected + 3);

    private static int Grass(int x, SceneFog? fog, float toneMapScale)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapTexture white = new(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 255, 255, 255, 255 }), IsTransparent: true);

        StripPicture.Draw(target, Identity, MapCache.Effects(), []);
        target.DrawDetailSprites(Quad(), white, Identity, 0, 1, fog, toneMapScale);

        return target.PixelAt(x, Size / 2).Red;
    }

    /// <summary>The whole target at 0.4, its depth 0 at the left and 1 at the right.</summary>
    private static List<DetailSpriteVertex> Quad()
    {
        return
        [
            Corner(-1f, -1f), Corner(1f, 1f), Corner(1f, -1f),
            Corner(-1f, -1f), Corner(-1f, 1f), Corner(1f, 1f),
        ];

        static DetailSpriteVertex Corner(float x, float y) =>
            new(x, y, (x + 1f) / 2f, 0.5f, 0.5f, 0.4f, 0.4f, 0.4f, 1f, 0.5f, 0.5f, 0f);
    }

    private static float[] Identity =>
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        0f, 0f, 0f, 1f,
    ];
}
