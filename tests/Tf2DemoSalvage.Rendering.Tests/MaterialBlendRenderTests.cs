using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>The blend a material declares, by every path that draws one, on a real device (B976).</summary>
/// <remarks>
/// <code>
/// EvaluateBlendRequirements                                             BaseVSShader.cpp:1580-1606
///   ADDITIVE:  isTranslucent ? BT_BLENDADD : BT_ADD                     src * srcAlpha + dst, or src + dst
///   otherwise: isTranslucent ? BT_BLEND : BT_NONE                       and BT_NONE paints the texel whatever its alpha
/// UnlitTwoTexture: float alpha = 1.0f                                   unlittwotexture_ps2x.fxc:70
/// </code>
/// **Synthetic** (D38): a red texel at alpha 51, a fifth, over green, so red is the share of it added and green what is left
/// of the surface behind, both in linear light.
/// </remarks>
public sealed class MaterialBlendRenderTests
{
    private const byte Alpha = 51;

    /// <summary>How the material reaches the screen.</summary>
    public enum Route
    {
        /// <summary>A model's mesh.</summary>
        Model,

        /// <summary>A brush face, in the world's translucent pass.</summary>
        World,

        /// <summary>A brush face, at its leaf's place among the entities.</summary>
        Leaf,

        /// <summary>An overlay or a decal.</summary>
        Overlay,
    }

    [Test]
    public void Draw_AnAdditiveMaterial_AddsByItsAlphaOnlyWhereTranslucent(
        [Values] Route route, [Values] bool translucent)
    {
        (int red, int green) = Draw(route, Texel(additive: true, translucent), "UnlitGeneric");

        Near(red, translucent ? Alpha / 255d : 1d);
        green.ShouldBe(255, "what is behind an additive material stays whole");
    }

    /// <remarks>Its alpha is one whatever its texels hold: added whole, or painted whole under <c>BT_BLEND</c>.</remarks>
    [Test]
    public void Draw_ATranslucentUnlitTwoTexture_IsWhole([Values] Route route, [Values] bool additive)
    {
        (int red, int green) = Draw(
            route, Texel(additive, translucent: true) with { MultipliesTextures = true }, "UnlitTwoTexture");

        Near(red, 1d);
        green.ShouldBe(additive ? 255 : 0);
    }

    /// <remarks>Nothing blends for being an overlay: 35 of the installed maps' are opaque over a texture that has alpha.</remarks>
    [TestCase(false, 1d, 0d)]
    [TestCase(true, Alpha / 255d, 1d - (Alpha / 255d))]
    public void Draw_AnOverlay_BlendsOnlyWhereItsMaterialIsTranslucent(bool translucent, double share, double left)
    {
        (int red, int green) = Draw(Route.Overlay, Texel(additive: false, translucent), "UnlitGeneric");

        Near(red, share);
        Near(green, left);
    }

    /// <remarks>
    /// A VGUI material is one like any other. An additive font's page declares `$translucent` and `$vertexalpha`
    /// (vguimatsurface.dll's `fontpage_additive`), and is white wherever it is, so its alpha is all that shapes a glyph.
    /// </remarks>
    [TestCase(true, true, Alpha / 255d, 1d)]
    [TestCase(true, false, 1d, 1d)]
    [TestCase(false, true, Alpha / 255d, 1d - (Alpha / 255d))]
    [TestCase(false, false, 1d, 0d)]
    public void DrawVgui_AMaterial_BlendsAsItDeclares(bool additive, bool translucent, double share, double left)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(4, 4);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        VguiPanel panel = new(null, "Panel") { Wide = 4, Tall = 4 };
        VguiLayout.InternalSolveTraverse(panel);
        VguiDrawList list = new(_ => (4, 4));
        list.PushMakeCurrent(panel, useInset: false);
        list.DrawSetColor((255, 255, 255, 255));
        list.DrawSetTexture("additive");
        list.DrawTexturedRect(0, 0, 4, 4);

        target.Clear(0f, 1f, 0f);
        target.DrawVgui(list, _ => Texel(additive, translucent));

        (int red, int green, _) = target.PixelAt(2, 2);
        Near(red, share);
        Near(green, left);
    }

    private static void Near(int actual, double share)
    {
        int expected = SrgbTarget.Encode(share);
        actual.ShouldBeInRange(expected - 1, expected + 1);
    }

    private static (int Red, int Green) Draw(Route route, MapTexture texture, string shader)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return default;
        }

        MapAssets assets = MapAssets.ForMaterials([texture], [shader]);
        List<WorldVertex> quad = ModulateToneMapConformanceTests.Quad(1f);
        float[] camera = ModulateToneMapConformanceTests.Camera();
        WorldBatch whole = new(0, 0, 6);

        target.Clear(0f, 1f, 0f);

        switch (route)
        {
            case Route.Model:
                target.DrawModelPose(quad, [whole], camera, ModulateToneMapConformanceTests.Identity, assets, bothSides: true, toneMapScale: 1f);
                break;

            case Route.World:
                target.DrawWorld(quad, [whole], camera, assets, toneMapScale: 1f);
                break;

            case Route.Leaf:
                target.DrawWorld(quad, [whole], camera, assets, translucent: false, toneMapScale: 1f);
                target.SetTranslucentLeaves(new TranslucentLeafRuns([whole], [0, 1]));
                target.DrawTranslucentLeaf(0);
                break;

            default:
                // One empty world run, since the world pass returns with none.
                target.DrawWorld(
                    quad, [new WorldBatch(0, 0, 0)], camera, assets,
                    decals: [new WorldBatch(0, 0, 6, Category: SurfaceCategory.Overlay)], toneMapScale: 1f);
                break;
        }

        (int red, int green, _) = target.PixelAt(8, 8);
        return (red, green);
    }

    private static MapTexture Texel(bool additive, bool translucent) =>
        new(
            4, 4, 4, 4,
            TextureImage.Rgba(Enumerable.Range(0, 16).SelectMany(_ => new byte[] { 255, 0, 0, Alpha }).ToArray()),
            IsTransparent: false,
            IsAdditive: additive,
            IsTranslucent: translucent);
}
