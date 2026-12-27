using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>The `ParticleSphere` shader, a smoke stack's (`particlesphere_ps2x.fxc:41-78`, `particlesphere_dx9.cpp:85-118`), drawn and read back (B990).</summary>
/// <remarks>
/// <code>
/// rgb = ( dot( map − 0.5, way to the light ) + 0.5 ) · light there + vertex color;   alpha = map's alpha · vertex alpha
/// </code>
/// On stored values, read and written without the curve, times the linear tone-map scale. The way to the light and the light are the vertex
/// shader's, worked out in <see cref="ImpactDraw.OnSphere"/> and given here by hand.
/// </remarks>
public sealed class ParticleSphereRenderTests
{
    private const int Size = 32;

    /// <summary>With no light it is the vertex color as stored, blended as stored: 0.4 at half cover is 0.2 of 255, where linear light would leave 0.29.</summary>
    [TestCase(255, 1f, 102)]
    [TestCase(128, 1f, 51)]
    [TestCase(255, 0.5f, 51)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_WithoutALight_IsTheVertexColorByTheMapsAlpha(int cover, float alpha, int stored)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        StripPicture.Draw(target, Identity, MapCache.Effects(), [Puff((byte)cover, 0.4f, alpha, way: 1f, light: 0f)]);

        ((int)target.PixelAt(Size / 2, Size / 2).Red).ShouldBeInRange(stored - 2, stored + 2);
    }

    /// <summary>A map facing the eye, `( 0.5, 0.5, 1 )`: lit whole from the eye's side, by nothing from behind, by half from beside.</summary>
    [TestCase(1f, 128)]
    [TestCase(0f, 51)]
    [TestCase(0.5f, 89)]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_WithALight_AddsItByWhereItIs(float way, int stored)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        StripPicture.Draw(target, Identity, MapCache.Effects(), [Puff(255, 0.2f, 1f, way, light: 0.3f)]);

        ((int)target.PixelAt(Size / 2, Size / 2).Red).ShouldBeInRange(stored - 2, stored + 2);
    }

    /// <summary>`TONEMAP_SCALE_LINEAR` on what it writes as stored: half the scale is half the stored value, the light's share too.</summary>
    [Test]
    [Category(TestCategories.MutationHeavy)]
    public void DrawSprites_AtHalfTheToneMapScale_IsHalfAsStored()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        StripPicture.Draw(target, Identity, MapCache.Effects(), []);
        target.ToneMapScale = 0.5f;
        target.DrawSprites(Puff(255, 0.2f, 1f, way: 1f, light: 0.3f), Identity);

        ((int)target.PixelAt(Size / 2, Size / 2).Red).ShouldBeInRange(62, 66);
    }

    /// <summary>A quad over the whole target of one texel, `( 0.5, 0.5, 1 )` with this alpha.</summary>
    private static ParticleBatch Puff(byte cover, float color, float alpha, float way, float light)
    {
        MapTexture map = new(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 128, 128, 255, cover }), IsTransparent: true);
        List<DetailSpriteVertex> corners =
        [
            Corner(-1f, -1f), Corner(1f, 1f), Corner(1f, -1f),
            Corner(-1f, -1f), Corner(-1f, 1f), Corner(1f, 1f),
        ];

        return new ParticleBatch(corners, ParticleMaterial.OfSphere(map));

        DetailSpriteVertex Corner(float x, float y) => new(x, y, 0.5f, 0.5f, 0.5f, color, color, color, alpha, 0.5f, 0.5f, way, light, light, light);
    }

    private static float[] Identity =>
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        0f, 0f, 0f, 1f,
    ];
}
