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

        /// <summary><c>$basemapalphaphongmask</c> on a material the skin shader does not draw, where it masks nothing.</summary>
        PhongOffTheSkinShader,

        /// <summary><c>$blendtintbybasealpha</c>.</summary>
        Tint,
    }

    /// <remarks>
    /// `MATERIAL_VAR_ADDITIVE` with `IsAlphaModulating()` is `BT_BLENDADD`, `src * srcAlpha + dst`, where a whole entity's is
    /// `BT_ADD`: a half-faded white adds half of itself.
    /// </remarks>
    [TestCase(1f, 1d)]
    [TestCase(0.5f, 0.5d)]
    public void DrawModelPose_AFadingAdditiveModel_AddsLess(float alpha, double share)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        target.Clear(0f, 0f, 0f);
        Draw(target, White(255, Mask.None, additive: true), y: 0f, alpha, clearDepth: true);

        int expected = SrgbTarget.Encode(share);
        target.PixelAt(32, 32).Red.ShouldBeInRange(expected - 1, expected + 1);
    }

    /// <remarks>
    /// Teeth, as EyeRefract and Eyes, ask nothing of the modulation (`teeth.cpp:93-201`): a fading face's are drawn whole, and
    /// write depth, so what is drawn behind them after stays hidden.
    /// </remarks>
    [Test]
    public void DrawModelPose_AFadingFacesTeeth_AreWhole()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        (int, int, int) Teeth(float alpha)
        {
            target.Clear(0f, 0f, 0f);
            Draw(target, White(51, Mask.None, red: 0, teeth: true), y: 0f, alpha, clearDepth: true);
            Draw(target, White(255, Mask.None), y: 50f, alpha: 1f, clearDepth: false);
            return target.PixelAt(32, 32);
        }

        (int Red, int Green, int Blue) whole = Teeth(1f);
        whole.Green.ShouldBeGreaterThan(0, "the control: they draw");
        whole.Red.ShouldBe(0, "the control: nothing behind them shows");
        Teeth(0.5f).ShouldBe(whole);
    }

    [TestCase(1f, 255, Mask.None, 1d)]
    [TestCase(0.5f, 255, Mask.None, 0.5d)]
    [TestCase(0.25f, 255, Mask.None, 0.25d)]
    [TestCase(0.5f, 51, Mask.None, 0.1d, TestName = "DrawModelPose_AFadingModelWithAlphaInItsBase_IsBothMultiplied")]
    [TestCase(0.5f, 51, Mask.SelfIllum, 0.5d, TestName = "DrawModelPose_AFadingModelWhoseBaseAlphaLightsIt_IsTheFadeAlone")]
    [TestCase(0.5f, 51, Mask.Phong, 0.5d, TestName = "DrawModelPose_AFadingModelWhoseBaseAlphaMasksPhong_IsTheFadeAlone")]
    [TestCase(0.5f, 51, Mask.PhongOffTheSkinShader, 0.1d, TestName = "DrawModelPose_AFadingPhongModelOffTheSkinShader_IsBothMultiplied")]
    [TestCase(0.5f, 51, Mask.Tint, 0.5d, TestName = "DrawModelPose_AFadingModelWhoseBaseAlphaMasksItsTint_IsTheFadeAlone")]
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

    /// <remarks>
    /// `render->SetColorModulation( GetColorModulation )` (`viewrender.cpp:4344-4346`), B974: a gamma color, made linear as the model
    /// shader takes it (`SetModulationPixelShaderDynamicState_LinearColorSpace`), so a half is `0.5^2.2` of white.
    /// </remarks>
    [Test]
    public void DrawModelPose_AnEntityOfAColor_IsMultipliedByIt()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        // Under a dim cube, so the white one is short of the target's own white and the ratio can be read.
        (int Red, int Green, int Blue) Of((float Red, float Green, float Blue)? color)
        {
            target.Clear(0f, 0f, 0f);
            Draw(target, White(255, Mask.None), y: 0f, alpha: 1f, clearDepth: true, modulate: color, cube: 0.2f);
            return target.PixelAt(32, 32);
        }

        (int Red, int Green, int Blue) white = Of(null);
        white.Red.ShouldBeInRange(100, 254, "the control: lit, and not saturated");
        (int red, int green, int blue) = Of((0.5f, 1f, 0f));

        int half = SrgbTarget.Encode(SrgbTarget.Decode(white.Red) * System.Math.Pow(0.5d, 2.2d));
        red.ShouldBeInRange(half - 1, half + 1);
        (green, blue).ShouldBe((white.Green, 0));
        Of(null).ShouldBe(white, "the next model is its own color");
    }

    /// <remarks>
    /// studiorender writes `$color` and `$alpha` on every draw (`R_StudioSetupSkinAndLighting`, 0x1800041c0), so what the
    /// material says of either is never seen on a model, and `$color2` is what tints one (B974). With the materials threaded its proxies ran before
    /// that (`InvokeBindProxies`, 0x180057be0), so what they write of the two is lost as well; `mat_queue_mode 0` runs them after (B1266).
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void DrawModelPose_AMaterialsOwnColorAndAlpha_AreWrittenOver(bool singleThreaded)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        target.SingleThreaded = singleThreaded;
        target.Clear(0f, 0f, 0f);
        Draw(target, White(255, Mask.None), y: 0f, alpha: 1f, clearDepth: true, cube: 0.2f);
        int lit = target.PixelAt(32, 32).Red;
        lit.ShouldBeInRange(100, 254, "the control: lit, and not saturated");

        // `$color [0 1 1]`, `$color2 [1 1 0]`, `$alpha .5`, translucent by that alone. What is behind it is drawn after it.
        (int Red, int Green, int Blue) Of((float Red, float Green, float Blue)? entity, string path = "models/a.mdl", string? sine = null, string at = "1")
        {
            MapTexture said = White(255, Mask.None).Textures[0]!.Value with
            {
                Modulation = (0f, 1f, 0f, 0.5f),
                ColourFactor = (0f, 1f, 1f),
                SecondColourFactor = (1f, 1f, 0f),
                IsTranslucent = true,
                IsOpaqueAtFullAlpha = true,
            };
            IReadOnlyList<MaterialProxy> proxies = VmtMaterial.Parse(System.Text.Encoding.ASCII.GetBytes(
                $$"""
                "VertexLitGeneric" { "Proxies" { "Sine" { "resultVar" "{{sine}}" "sineMin" "{{at}}" "sineMax" "{{at}}" } } }
                """)).Proxies;
            target.Clear(0f, 0f, 0f);
            Draw(
                target, MapAssets.ForMaterials([said], ["VertexLitGeneric"], proxies: [sine is null ? [] : proxies]),
                y: 0f, alpha: 1f, clearDepth: true, modulate: entity, cube: 0.2f, path: path);
            Draw(target, White(255, Mask.None), y: 50f, alpha: 1f, clearDepth: false, cube: 0.2f);
            return target.PixelAt(32, 32);
        }

        Of(null).ShouldBe((lit, lit, 0), "white and whole, and in front");
        Of((1f, 0f, 1f)).ShouldBe((lit, 0, 0));
        Of((1f, 0f, 1f), sine: "$color[1]").ShouldBe((lit, singleThreaded ? lit : 0, 0), "one component, by a proxy");
        Of((1f, 0f, 1f), sine: "$color2[2]").ShouldBe((lit, 0, lit), "one of the other color's, which no draw writes");
        (Of(null, sine: "$alpha", at: "0.5").Blue > 0).ShouldBe(singleThreaded, "a proxy's alpha below one blends");

        // A brush entity's are its own until its blend or color is not one (engine.dll 0x18012e5b0), and its proxies run in its bind.
        (int _, int _, int blue) = Of(null, "*1");
        blue.ShouldBeGreaterThan(0, "half of what is behind it");
        Of((1f, 0f, 1f), "*1").ShouldBe((lit, 0, 0));
        Of((1f, 0f, 1f), "*1", sine: "$color[1]").ShouldBe((lit, lit, 0));
    }

    /// <remarks>
    /// Which half of a two-pass model a mesh is of goes by its material as it is drawn: one whose `$alpha` a proxy writes is solid where the draw writes
    /// it over, so of the solid half (`STUDIORENDER_DRAW_OPAQUE_ONLY`), and of the other in `mat_queue_mode 0` (B1266).
    /// </remarks>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void DrawModelPose_TheSolidHalfOfAMeshWhoseAlphaAProxyWrites_IsDrawnWhereTheDrawWritesLast(bool singleThreaded, bool drawn)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        IReadOnlyList<MaterialProxy> proxies = VmtMaterial.Parse(System.Text.Encoding.ASCII.GetBytes(
            """
            "VertexLitGeneric" { "Proxies" { "Sine" { "resultVar" "$alpha" "sineMin" "0.5" "sineMax" "0.5" } } }
            """)).Proxies;

        target.SingleThreaded = singleThreaded;
        target.Clear(0f, 0f, 0f);
        Draw(
            target, MapAssets.ForMaterials([White(255, Mask.None).Textures[0]!.Value], ["VertexLitGeneric"], proxies: [proxies]),
            y: 0f, alpha: 1f, clearDepth: true, pass: ModelPass.OpaqueOnly);

        (target.PixelAt(32, 32).Red > 0).ShouldBe(drawn);
    }

    private static MapAssets White(byte alpha, Mask mask, byte red = 255, bool additive = false, bool teeth = false)
    {
        byte[] texels = [.. Enumerable.Range(0, 16).SelectMany(_ => new byte[] { red, 255, 255, alpha })];

        return MapAssets.ForMaterials(
            [
                new MapTexture(
                    4, 4, 4, 4, TextureImage.Rgba(texels), IsTransparent: false, SelfIllum: mask == Mask.SelfIllum ? (1f, 1f, 1f) : null)
                {
                    ColourFactor = (1f, 1f, 1f),
                    IsAdditive = additive,
                    TintsByBaseAlpha = mask == Mask.Tint,

                    // The mask is the skin shader's alone; off it a `$phong` material is drawn by the generic one (`:376`).
                    IsSkinShader = mask == Mask.Phong,
                    Eye = teeth
                        ? new EyeMaterial(EyeShader.Teeth, HalfLambert: false, Forward: (0f, -1f, 0f), IllumFactor: 1f, MouthShader: true)
                        : null,
                },
            ],
            [teeth ? "Teeth" : "VertexLitGeneric"],
            phong: mask is Mask.Phong or Mask.PhongOffTheSkinShader ? [new MapPhong(5f, 0f, (0f, 0f, 0f), (1f, 1f, 1f), MaskedByBaseAlpha: true)] : null);
    }

    private static void Draw(
        OffscreenTarget target, MapAssets assets, float y, float alpha, bool clearDepth,
        (float Red, float Green, float Blue)? modulate = null, float? cube = null, string path = "models/a.mdl", ModelPass pass = ModelPass.EntireModel)
    {
        WorldVertex Corner(float x, float z, float u, float v) =>
            new(x, y, z, u, v, 0f, 0f, 0f) { NormalX = 0f, NormalY = -1f, NormalZ = 0f };

        List<WorldVertex> vertices =
        [
            Corner(-64f, -64f, 0f, 0f), Corner(64f, -64f, 1f, 0f), Corner(64f, 64f, 1f, 1f),
            Corner(-64f, -64f, 0f, 0f), Corner(64f, 64f, 1f, 1f), Corner(-64f, 64f, 0f, 1f),
        ];

        // `mat_fullbright 1` draws the albedo under the ambient cube ModelGlowColorRenderTests gives it.
        // A cube of the caller's own is lit by, instead.
        float light = cube ?? 0.5f;
        (float, float, float) lit = (light, light, light);

        target.DrawModelPose(
            vertices,
            [new WorldBatch(0, 0, vertices.Count)],
            new FreeCamera { Origin = (0f, -300f, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix(),
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
            assets,
            light: new AmbientCube(lit, lit, lit, lit, lit, lit),
            bothSides: true,
            fullbright: cube is null ? Fullbright.NoLighting : Fullbright.Off,
            clearDepth: clearDepth,
            alpha: alpha,
            modulate: modulate,
            modelPath: path,
            pass: pass);
    }
}
