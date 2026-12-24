using System;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Scene.Hud;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>The two shaders the sniper scope's VGUI materials take, `Refract` and `UnlitTwoTexture`, through the HUD's renderer (B998).</summary>
public sealed class VguiScopeRenderTests
{
    private const int Size = 64;

    /// <remarks>
    /// Over a uniform frame the warp and the blur move nothing, so refract_ps2x.fxc leaves the frame times twice
    /// `$refracttinttexture`, blended by the normal map's alpha: the frame's half gray, linear, at 2 × the tint.
    /// </remarks>
    [TestCase(255, 1f)]
    [TestCase(0, 0f)]
    public void Draw_ARefractQuadOverAUniformFrame_IsTheFrameTimesTwiceTheTintByTheNormalsAlpha(int alpha, float weight)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        const float Frame = 0.4f;
        const byte Tint = 100;

        target.Clear(Frame, Frame, Frame);
        Draw(target, Refracting(Texel(128, 128, 255, (byte)alpha), amount: 0f, Texel(Tint, 255, 0, 255)), refracts: true);

        double Expected(byte tint) => (Frame * 2d * SrgbTarget.Decode(tint) * weight) + (Frame * (1d - weight));

        Near(
            target.PixelAt(20, 20),
            (SrgbTarget.Encode(Expected(Tint)), SrgbTarget.Encode(Math.Min(1d, Expected(255))), SrgbTarget.Encode(Expected(0))));
    }

    /// <remarks>
    /// A normal map of ( 1, 0 ) at full alpha and `$refractamount` 0.25 reads the frame a quarter of its width to the right:
    /// the bar at 32 to 47 shows at 16 to 31. The bar is a quad recorded before the update, so the copy is the frame WITH it.
    /// </remarks>
    [Test]
    public void Draw_ARefractQuadAfterABar_ShowsTheBarMovedByTheNormal()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        target.Clear(0f, 0f, 0f);
        Draw(target, Refracting(Texel(255, 128, 255, 255), amount: 0.25f, tint: null), refracts: true, bar: (32, 48));

        (target.PixelAt(24, 32).Red > 250, target.PixelAt(40, 32).Red < 5, target.PixelAt(8, 32).Red < 5).ShouldBe((true, true, true));
    }

    /// <remarks>
    /// The scope's four quarters are one texture, mirrored by `$bumptransform` ( hud/scope_sniper_ur.vmt's scale -1 1 about
    /// the center ), which the tint texture takes too: a tint black on its left and white on its right draws the other way round.
    /// </remarks>
    [TestCase(1f, 16, 48)]
    [TestCase(-1f, 48, 16)]
    public void Draw_ARefractQuadScaledAcrossByItsBumpTransform_IsMirroredWhenTheScaleIsNegative(float scale, int dark, int light)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapTexture halves = new(2, 1, 2, 1, TextureImage.Rgba(new byte[] { 0, 0, 0, 255, 255, 255, 255, 255 }), IsTransparent: true);
        MapTexture plain = Refracting(Texel(128, 128, 255, 255), amount: 0f, halves);
        TextureTransform bump = MaterialProxies.TextureTransformOf((0.5f, 0.5f), (scale, 1f), 0f, (0f, 0f));

        target.Clear(0.4f, 0.4f, 0.4f);
        Draw(target, plain with { Vgui = plain.Vgui! with { BumpTransform = bump } }, refracts: true);

        // A pixel sits half a texel of the filter from a texel's center, so the dark one is not quite black.
        (target.PixelAt(dark, 32).Red < 60, target.PixelAt(light, 32).Red > 200).ShouldBe((true, true));
    }

    /// <remarks>
    /// The tint is a texture of its own (`SHADER_SAMPLER5`, refract_dx9_helper.cpp:249): under a normal map that clamps, one
    /// that wraps still repeats. Its coordinate is moved a whole width along, so a clamped tint is its light last texel.
    /// </remarks>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Draw_ARefractQuadWhoseTintWraps_RepeatsTheTintAlone(bool wraps, bool dark)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapTexture halves = new(2, 1, 2, 1, TextureImage.Rgba(new byte[] { 0, 0, 0, 255, 255, 255, 255, 255 }), IsTransparent: true)
        {
            Flags = wraps ? 0u : 12u,
        };
        MapTexture plain = Refracting(Texel(128, 128, 255, 255) with { Flags = 12 }, amount: 0f, halves);

        target.Clear(0.4f, 0.4f, 0.4f);
        Draw(
            target,
            plain with { Vgui = plain.Vgui! with { BumpTransform = new TextureTransform((1f, 0f, 0f, 1f), (0f, 1f, 0f, 0f)) } },
            refracts: true);

        (target.PixelAt(16, 32).Red < 60).ShouldBe(dark);
    }

    /// <remarks>
    /// unlittwotexture_ps2x.fxc:67-73: `baseColor * baseColor2`, alpha 1, added to the frame, and no vertex color. The base's
    /// coordinate goes through its transform and the second's does not: the base is dark at the top and light at the bottom, and
    /// the transform reads its bottom everywhere.
    /// </remarks>
    [Test]
    public void Draw_AnUnlitTwoTextureQuad_AddsTheProductThroughTheBasesTransformAlone()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapTexture strip = new(1, 2, 1, 2, TextureImage.Rgba(new byte[] { 0, 0, 0, 255, 200, 200, 200, 255 }), IsTransparent: true) { Flags = 12 };
        MapTexture halves = new(1, 2, 1, 2, TextureImage.Rgba(new byte[] { 0, 255, 0, 255, 150, 0, 0, 0 }), IsTransparent: true) { Flags = 12 };
        MapTexture numbers = strip with { IsAdditive = true, IsTranslucent = true, Vgui = new VguiShading(null, null) { SecondTexture = halves } };

        target.Clear(0.1f, 0.1f, 0.1f);
        Draw(target, numbers, refracts: false, transform: new TextureTransform((1f, 0f, 0f, 0f), (0f, 0f, 0f, 1f)));

        double light = SrgbTarget.Decode(200);
        int behind = SrgbTarget.Encode(0.1);

        Near(target.PixelAt(32, 4), (behind, SrgbTarget.Encode(0.1 + light), behind));
        Near(target.PixelAt(32, 60), (SrgbTarget.Encode(0.1 + (light * SrgbTarget.Decode(150))), behind, behind));
    }

    /// <remarks>
    /// `SniperRifleCharge` puts the window of an empty charge at 1.775 to 2.025 down the strip, whose VTF sets neither
    /// `TEXTUREFLAGS_CLAMPS` nor `CLAMPT` (vtf.h:37-38), so TF2 draws the strip's end. A texture that clamps shows its last row.
    /// </remarks>
    [TestCase(true, 0)]
    [TestCase(false, 200)]
    public void Draw_ACoordinatePastTheTexturesEdge_RepeatsOnlyATextureThatWraps(bool wraps, int drawn)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapTexture strip = new(1, 2, 1, 2, TextureImage.Rgba(new byte[] { 0, 0, 0, 255, 200, 200, 200, 255 }), IsTransparent: true)
        {
            Flags = wraps ? 0u : 12u,
            Vgui = new VguiShading(null, null) { SecondTexture = Texel(255, 255, 255, 255) },
        };

        target.Clear(0f, 0f, 0f);

        // 1.25 down, the first row's center in the repeat.
        Draw(target, strip, refracts: false, transform: new TextureTransform((1f, 0f, 0f, 0f), (0f, 0f, 0f, 1.25f)));

        Near(target.PixelAt(32, 32), (drawn, drawn, drawn));
    }

    private static MapTexture Refracting(MapTexture normal, float amount, MapTexture? tint) => normal with
    {
        IsTranslucent = true,
        Vgui = new VguiShading(null, null)
        {
            Refract = new RefractMaterial(normal, amount, (1f, 1f, 1f), tint, BlurAmount: 1, VertexColorModulate: false, WritesDepth: true),
        },
    };

    private static MapTexture Texel(byte red, byte green, byte blue, byte alpha) =>
        new(1, 1, 1, 1, TextureImage.Rgba(new[] { red, green, blue, alpha }), IsTransparent: true);

    private static void Draw(
        OffscreenTarget target, MapTexture material, bool refracts, (int Left, int Right)? bar = null, TextureTransform? transform = null)
    {
        VguiPanel panel = new(null, "Panel") { Wide = Size, Tall = Size };
        VguiLayout.InternalSolveTraverse(panel);
        VguiDrawList list = new(_ => (0, 0));

        list.PushMakeCurrent(panel, useInset: false);

        if (bar is ({ } left, { } right))
        {
            list.DrawSetColor((255, 255, 255, 255));
            list.DrawFilledRect(left, 0, right, Size);
        }

        if (refracts)
        {
            list.UpdateRefractTexture();
        }

        // Black, as the scope's: neither shader takes the vertex color.
        list.DrawSetColor((0, 0, 0, 255));
        list.DrawSetTexture("scope");
        list.DrawTexturedRect(0, 0, Size, Size, transform ?? TextureTransform.Identity);
        target.DrawVgui(list, asked => asked == "scope" ? material : null);
    }

    private static void Near((int Red, int Green, int Blue) drawn, (int Red, int Green, int Blue) predicted) =>
        Math.Max(Math.Abs(drawn.Red - predicted.Red), Math.Max(Math.Abs(drawn.Green - predicted.Green), Math.Abs(drawn.Blue - predicted.Blue)))
            .ShouldBeLessThanOrEqualTo(2, $"drew {drawn}, predicted {predicted}");
}
