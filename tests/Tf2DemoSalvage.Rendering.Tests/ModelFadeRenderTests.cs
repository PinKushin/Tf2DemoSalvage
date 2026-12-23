using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>An entity's own alpha reaching its pixels (B973), drawn on a real device.</summary>
/// <remarks>
/// <code>
/// render->SetBlend( pEnt->GetFxBlend() / 255.0f )                       viewrender.cpp:4327-4342
/// isTranslucent = IsAlphaModulating() → BT_BLEND, no depth writes       BaseVSShader.cpp, EvaluateBlendRequirements
/// alpha = g_DiffuseModulation.a, times baseColor.a where that is no mask
///                                                                       vertexlit_and_unlit_generic_ps2x.fxc:374-378
/// </code>
/// **Synthetic** (D38): a white base over black, so a pixel is the share of it that was blended in, in linear light.
/// </remarks>
public sealed class ModelFadeRenderTests
{
    /// <summary>Which of the material's masks the base's alpha is, if any.</summary>
    public enum Mask
    {
        /// <summary>None: it is coverage.</summary>
        None,

        /// <summary><c>$selfillum</c>.</summary>
        SelfIllum,

        /// <summary><c>$basemapalphaphongmask</c>.</summary>
        Phong,
    }

    [TestCase(1f, 255, Mask.None, 1d)]
    [TestCase(0.5f, 255, Mask.None, 0.5d)]
    [TestCase(0.25f, 255, Mask.None, 0.25d)]
    [TestCase(0.5f, 51, Mask.None, 0.1d, TestName = "DrawModelPose_AFadingModelWithAlphaInItsBase_IsBothMultiplied")]
    [TestCase(0.5f, 51, Mask.SelfIllum, 0.5d, TestName = "DrawModelPose_AFadingModelWhoseBaseAlphaLightsIt_IsTheFadeAlone")]
    [TestCase(0.5f, 51, Mask.Phong, 0.5d, TestName = "DrawModelPose_AFadingModelWhoseBaseAlphaMasksPhong_IsTheFadeAlone")]
    public void DrawModelPose_AnEntityAtAnAlpha_IsBlendedByIt(float alpha, int baseAlpha, Mask mask, double share)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        target.Clear(0f, 0f, 0f);
        Draw(target, White((byte)baseAlpha, mask), y: 0f, alpha, clearDepth: true);

        int expected = SrgbTarget.Encode(share);
        target.PixelAt(32, 32).Red.ShouldBeInRange(expected - 1, expected + 1);
    }

    /// <remarks>`EnableDepthWrites( false )` under BT_BLEND: what is drawn after it and behind it still shows; behind a solid one it does not.</remarks>
    [TestCase(0.5f, 255)]
    [TestCase(1f, 0)]
    public void DrawModelPose_AFadingModel_WritesNoDepth(float alpha, int behind)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        target.Clear(0f, 0f, 0f);
        Draw(target, White(255, Mask.None, red: 0), y: 0f, alpha, clearDepth: true);
        Draw(target, White(255, Mask.None), y: 50f, alpha: 1f, clearDepth: false);

        target.PixelAt(32, 32).Red.ShouldBe(behind);
    }

    private static MapAssets White(byte alpha, Mask mask, byte red = 255)
    {
        byte[] texels = [.. Enumerable.Range(0, 16).SelectMany(_ => new byte[] { red, 255, 255, alpha })];

        return MapAssets.ForMaterials(
            [
                new MapTexture(
                    4, 4, 4, 4, TextureImage.Rgba(texels), IsTransparent: false, SelfIllum: mask == Mask.SelfIllum ? (1f, 1f, 1f) : null)
                {
                    ColourFactor = (1f, 1f, 1f),
                },
            ],
            ["VertexLitGeneric"],
            phong: mask == Mask.Phong ? [new MapPhong(5f, 0f, (0f, 0f, 0f), (1f, 1f, 1f), MaskedByBaseAlpha: true)] : null);
    }

    private static void Draw(OffscreenTarget target, MapAssets assets, float y, float alpha, bool clearDepth)
    {
        WorldVertex Corner(float x, float z, float u, float v) =>
            new(x, y, z, u, v, 0f, 0f, 0f) { NormalX = 0f, NormalY = -1f, NormalZ = 0f };

        List<WorldVertex> vertices =
        [
            Corner(-64f, -64f, 0f, 0f), Corner(64f, -64f, 1f, 0f), Corner(64f, 64f, 1f, 1f),
            Corner(-64f, -64f, 0f, 0f), Corner(64f, 64f, 1f, 1f), Corner(-64f, 64f, 0f, 1f),
        ];

        // `mat_fullbright 1` draws the albedo under the ambient cube ModelGlowColorRenderTests gives it.
        (float, float, float) lit = (0.5f, 0.5f, 0.5f);

        target.DrawModelPose(
            vertices,
            [new WorldBatch(0, 0, vertices.Count)],
            new FreeCamera { Origin = (0f, -300f, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix(),
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
            assets,
            light: new AmbientCube(lit, lit, lit, lit, lit, lit),
            bothSides: true,
            fullbright: Fullbright.NoLighting,
            clearDepth: clearDepth,
            alpha: alpha);
    }
}
