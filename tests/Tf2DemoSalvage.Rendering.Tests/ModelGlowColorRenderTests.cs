using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// `CModelGlowColorProxy` at the bind (B903 part 3): the entity's crit, hype or buff multiplier written to `$glowcolor`,
/// which shipped materials copy with `Equals` into `$color2` and `$selfillumtint`, drawn on a real device.
/// </summary>
/// <remarks>
/// **What the engine does.** The proxy writes the multiplier into its result variable; `Equals` copies it on
/// (`functionproxy.cpp`). `$color2` is the diffuse modulation; `$selfillumtint` is uploaded raw as pixel constant 4,
/// `SetPixelShaderConstant_W( 4, info.m_nSelfIllumTint, fBlendFactor )` (`vertexlitgeneric_dx9_helper.cpp:1214`), and the
/// self-illuminated part is `selfIllumTint * albedo` (`vertexlit_and_unlit_generic_ps2x.fxc`). Shipped data (vmt-proxy
/// probe): `ModelGlowColor` on 873 materials, `Equals` into `$selfillumtint` 808 times, into `$color2` 3854 times.
///
/// **Synthetic** (D38): a white base, under a black light for the self-illumination, so each pixel says which constant carried the multiplier. The
/// multiplier is pure red; the control is white.
/// </remarks>
public sealed class ModelGlowColorRenderTests
{
    private static readonly (float Red, float Green, float Blue) Red = (1f, 0f, 0f);

    [Test]
    public void DrawModelPose_AGlowCopiedIntoColor2_ModulatesTheModel()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = Assets("$color2", selfIllum: false);

        (int R, int G, int B) white = Draw(target, assets, glow: null, Fullbright.NoLighting);
        (int R, int G, int B) red = Draw(target, assets, Red, Fullbright.NoLighting);

        TestContext.Out.WriteLine($"$color2: white {white}, red {red}");

        white.ShouldBe((255, 255, 255), "the control: mat_fullbright 1 draws the white albedo");
        red.ShouldBe((255, 0, 0), "the multiplier modulates the albedo");
    }

    [Test]
    public void DrawModelPose_AGlowCopiedIntoSelfIllumTint_TintsTheSelfIllumination()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = Assets("$selfillumtint", selfIllum: true);

        (int R, int G, int B) white = Draw(target, assets, glow: null, Fullbright.Off);
        (int R, int G, int B) red = Draw(target, assets, Red, Fullbright.Off);

        TestContext.Out.WriteLine($"$selfillumtint: white {white}, red {red}");

        white.R.ShouldBeGreaterThan(0, "the control: under a black light only the self-illumination draws");
        (white.G, white.B).ShouldBe((white.R, white.R), "the control: a white tint over a white albedo");
        red.ShouldBe((white.R, 0, 0), "the tint is the multiplier: green and blue are gone");
    }

    /// <summary>One white material running `ModelGlowColor` then `Equals` from `$glowcolor` into <paramref name="copiedInto"/>.</summary>
    private static MapAssets Assets(string copiedInto, bool selfIllum)
    {
        byte[] white = [.. Enumerable.Range(0, 16).SelectMany(static _ => new byte[] { 255, 255, 255, 255 })];
        IReadOnlyList<MaterialProxy> proxies = VmtMaterial.Parse(Encoding.UTF8.GetBytes($$"""
            "VertexLitGeneric" { "Proxies" { "ModelGlowColor" { "resultVar" "$glowcolor" } "Equals" { "srcVar1" "$glowcolor" "resultVar" "{{copiedInto}}" } } }
            """)).Proxies;

        return MapAssets.ForMaterials(
            [new MapTexture(4, 4, 4, 4, TextureImage.Rgba(white), IsTransparent: false, SelfIllum: selfIllum ? (1f, 1f, 1f) : null) { ColourFactor = (1f, 1f, 1f) }],
            ["VertexLitGeneric"],
            proxies: [proxies]);
    }

    private static (int R, int G, int B) Draw(
        OffscreenTarget target, MapAssets assets, (float Red, float Green, float Blue)? glow, Fullbright fullbright)
    {
        static WorldVertex Corner(float x, float z, float u, float v) =>
            new(x, 0f, z, u, v, 0f, 0f, 0f) { NormalX = 0f, NormalY = -1f, NormalZ = 0f };

        List<WorldVertex> vertices =
        [
            Corner(-64f, -64f, 0f, 0f),
            Corner(64f, -64f, 1f, 0f),
            Corner(64f, 64f, 1f, 1f),
            Corner(-64f, -64f, 0f, 0f),
            Corner(64f, 64f, 1f, 1f),
            Corner(-64f, 64f, 0f, 1f),
        ];

        float[] identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];
        float[] camera = new FreeCamera { Origin = (0f, -300f, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix();

        // `mat_fullbright 1` still reads the ambient cube, so its draw takes WeaponSkinRenderTests' grey; the lit draw is black.
        float grey = fullbright == Fullbright.NoLighting ? 0.5f : 0f;
        (float, float, float) lit = (grey, grey, grey);

        target.Clear(0f, 0f, 0f);
        target.DrawModelPose(
            vertices,
            [new WorldBatch(0, 0, vertices.Count)],
            camera,
            identity,
            assets,
            light: new AmbientCube(lit, lit, lit, lit, lit, lit),
            bothSides: true,
            fullbright: fullbright,
            glow: glow);

        return target.PixelAt(32, 32);
    }
}
