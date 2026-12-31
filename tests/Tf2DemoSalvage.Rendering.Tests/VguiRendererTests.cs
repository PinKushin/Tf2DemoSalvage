using System.Linq;

using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Where a <see cref="VguiQuad"/> lands in clip space, and which alpha each corner carries.</summary>
public sealed class VguiRendererTests
{
    [Test]
    public void BuildVertices_AQuadInTheTopLeftQuarter_SpansMinusOneToZeroAndCarriesItsCornerAlphas()
    {
        VguiQuad quad = new(null, 0f, 0f, 50f, 25f, 0f, 0f, 1f, 1f, 255, 0, 0, 10, 20, 30, 40);

        float[] data = VguiRenderer.BuildVertices([quad], 100, 50);

        // (tl, tr, br) and (tl, br, bl), ten floats each: x y s t r g b a detailS detailT.
        data.Length.ShouldBe(6 * 10);
        (data[0], data[1], data[7]).ShouldBe((-1f, 1f, 10f / 255f), "top-left");
        (data[10], data[11], data[17]).ShouldBe((0f, 1f, 20f / 255f), "top-right");
        (data[20], data[21], data[27]).ShouldBe((0f, 0f, 30f / 255f), "bottom-right");
        (data[50], data[51], data[57]).ShouldBe((-1f, 0f, 40f / 255f), "bottom-left");
        data[4].ShouldBe(1f, "red");
    }

    /// <summary>
    /// The capture arrow (hud_controlpointicons.cpp:1742) and a building's alarm (tf_hud_building_status.cpp:572): the first coordinate slides, the second
    /// is its own.
    /// </summary>
    [TestCase(true, 0f, 0.625f)]
    [TestCase(false, 0.25f, 0.75f)]
    public void BuildVertices_DetailUvs_AreTheirOwnOnlyWhereGiven(bool separate, float near, float far)
    {
        VguiQuad quad = new(null, 0f, 0f, 1f, 1f, 0.25f, 0.25f, 0.75f, 0.75f, 255, 255, 255, 255, 255, 255, 255)
        {
            DetailUvs = separate ? (0f, 0f, 0.625f, 0.625f) : null,
        };

        float[] data = VguiRenderer.BuildVertices([quad], 1, 1);

        (data[2], data[3], data[8], data[9]).ShouldBe((0.25f, 0.25f, near, near), "top-left");
        (data[22], data[23], data[28], data[29]).ShouldBe((0.75f, 0.75f, far, far), "bottom-right");
    }

    /// <summary>A material's own color multiplies the panel's in linear light, its alpha the corner's, and a transform moves each corner (B1326).</summary>
    [Test]
    public void BuildVertices_AMaterialsColorAndTransform_AreOnEachCorner()
    {
        VguiQuad quad = new(null, 0f, 0f, 1f, 1f, 0f, 0f, 1f, 1f, 255, 255, 0, 255, 255, 255, 51)
        {
            Modulation = new System.Numerics.Vector4(2f, 0.25f, 1f, 0.5f),
            BaseTransform = MaterialProxies.TextureTransformOf((0f, 0f), (1f, 1f), 90f, (0f, 0f)),
        };

        float[] data = VguiRenderer.BuildVertices([quad, quad with { Triangle = (new(0f, 0f, 1f, 0f), new(1f, 0f, 0f, 0f), new(0f, 1f, 0f, 0f)) }], 1, 1);

        (data[4], data[5], data[6], data[7]).ShouldBe((2f, 0.25f, 0f, 0.5f));
        data[57].ShouldBe(0.1f, 1e-6f, "bottom-left, of its own alpha");
        data[12].ShouldBe(0f, 1e-6f, "top-right, a quarter turn on");
        data[13].ShouldBe(1f, 1e-6f);
        (data[60 + 3], data[60 + 5], data[60 + 7]).ShouldBe((1f, 0.25f, 0.5f), "a polygon's corner");
    }

    /// <remarks>
    /// **The vertices are written into the buffer the draw maps** (B574): a new array per frame was 99 MB per 20 s on
    /// the render thread (finding 89's measurement file), and the engine's mesh builder writes into its locked buffer.
    /// Into a span, the floats must be the array form's and nothing may be allocated.
    /// </remarks>
    [Test]
    public void BuildVertices_IntoASpan_IsTheArrayFormAndAllocatesNothing()
    {
        VguiQuad[] quads =
        [
            new(null, 0f, 0f, 50f, 25f, 0f, 0f, 1f, 1f, 255, 0, 0, 10, 20, 30, 40),
            new(null, 10f, 5f, 20f, 15f, 0f, 0f, 1f, 1f, 235, 128, 7, 255, 255, 255, 255),
        ];
        float[] expected = VguiRenderer.BuildVertices(quads, 100, 50);
        float[] written = new float[expected.Length];
        VguiRenderer.BuildVertices(quads, 100, 50, written);

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        VguiRenderer.BuildVertices(quads, 100, 50, written);
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.ShouldBe(0);
        written.ShouldBe(expected);
    }

    /// <remarks>
    /// `o.color.rgb = GammaToLinear( v.vColor.rgb )` (vertexlit_and_unlit_generic_vs20.fxc:238), `pow( x, 2.2 )`
    /// (common_fxc.h), before the frame's sRGB write. Measured against TF2 on cp_process_f12, 2026-10-17: TanLight
    /// (235 226 202) text reads back 236 227 203 — what pow 2.2 then the sRGB curve gives — where ours, written straight
    /// to the sRGB view, read 246 242 230.
    /// </remarks>
    [Test]
    public void BuildVertices_AGammaColour_IsLinearisedByPowTwoPointTwo()
    {
        VguiQuad quad = new(null, 0f, 0f, 1f, 1f, 0f, 0f, 1f, 1f, 235, 128, 0, 255, 255, 255, 255);

        float[] data = VguiRenderer.BuildVertices([quad], 1, 1);

        data[4].ShouldBe(System.MathF.Pow(235f / 255f, 2.2f), 1e-6f);
        data[5].ShouldBe(System.MathF.Pow(128f / 255f, 2.2f), 1e-6f);
        data[6].ShouldBe(0f);
        data[7].ShouldBe(1f, "alpha is not converted (:239)");
    }

    [Test]
    public void ShadingConstants_NoShading_AreZeroButAUnitDetailScale()
    {
        float[] data = VguiRenderer.ShadingConstants(null, 1280, 720);

        data[..28].ShouldAllBe(value => value == 0f);
        data[28..].ShouldBe([1f, 1f, 0f, 0f]);
    }

    [Test]
    public void ShadingConstants_TheAmmoBackground_PacksC5ToC9ThenItsSwitches()
    {
        VguiDistanceAlpha shape = new(
            FromDetail: true,
            SoftMask: true, SoftStart: 0.45f, SoftEnd: 0.3f, ScaleEdges: false,
            Outline: true, OutlineColor: (0.7f, 0.7f, 0.5f), OutlineAlpha: 1f,
            OutlineStart0: 0.3f, OutlineStart1: 0.49f, OutlineEnd0: 0.49f, OutlineEnd1: 0.73f, ScaleOutline: false,
            Glow: false, GlowColor: (0f, 0f, 0f), GlowAlpha: 0.45f, GlowStart: 0.03f, GlowEnd: 0.5f, GlowX: -0.001f, GlowY: -0.001f);

        float[] data = VguiRenderer.ShadingConstants(new VguiShading(null, shape), 1024, 768);

        data[..20].ShouldBe(shape.Constants(1024, 768));
        data[20..].ShouldBe([1f, 1f, 1f, 0f, 0f, 1f, 0f, 0f, 1f, 1f, 0f, 0f], "distance alpha, soft, outline, no glow; no detail texture, from detail");
    }

    /// <remarks>
    /// Every switch the other way from the ammo background's: glow on, soft mask and outline off, the field from the base,
    /// a detail present. Together the two tests hold both sides of each of the five.
    /// </remarks>
    [Test]
    public void ShadingConstants_EverySwitchTheOtherWay_PacksTheOpposites()
    {
        VguiDistanceAlpha shape = new(
            FromDetail: false,
            SoftMask: false, SoftStart: 0.5f, SoftEnd: 0.5f, ScaleEdges: false,
            Outline: false, OutlineColor: (0f, 0f, 0f), OutlineAlpha: 1f,
            OutlineStart0: 0f, OutlineStart1: 0f, OutlineEnd0: 0f, OutlineEnd1: 0f, ScaleOutline: false,
            Glow: true, GlowColor: (0f, 0f, 0f), GlowAlpha: 1f, GlowStart: 0f, GlowEnd: 0f, GlowX: 0f, GlowY: 0f);
        Tf2DemoSalvage.Content.Assets.TextureImage texel = Tf2DemoSalvage.Content.Assets.TextureImage.Rgba(new byte[4]);
        MapDetail detail = new(new MapTexture(1, 1, 1, 1, texel, IsTransparent: true), (1f, 1f), 1f, 8, (1f, 1f, 1f));

        float[] data = VguiRenderer.ShadingConstants(new VguiShading(detail, shape), 1024, 768);

        data[20..28].ShouldBe([1f, 0f, 0f, 1f, 1f, 0f, 8f, 1f], "distance alpha, no soft, no outline, glow; a detail, from the base");
    }

    /// <remarks>A `$detail` with no `$distancealpha`: the combine's switch, mode, factor and scale, and no distance alpha.</remarks>
    [Test]
    public void ShadingConstants_ADetailWithoutDistanceAlpha_PacksTheDetailAlone()
    {
        Tf2DemoSalvage.Content.Assets.TextureImage texel = Tf2DemoSalvage.Content.Assets.TextureImage.Rgba(new byte[4]);
        MapDetail detail = new(new MapTexture(1, 1, 1, 1, texel, IsTransparent: true), (4f, 2f), 0.5f, 5, (1f, 1f, 1f));

        float[] data = VguiRenderer.ShadingConstants(new VguiShading(detail, null), 1024, 768);

        data[..24].ShouldAllBe(value => value == 0f);
        data[24..].ShouldBe([1f, 0f, 5f, 0.5f, 4f, 2f, 0f, 0f]);
    }

    /// <remarks>The packer and the HLSL `Shading` cbuffer must agree on its size, or the upload over- or under-runs it.</remarks>
    [Test]
    public void ShadingConstants_TheirCount_IsTheShadersCbufferSize()
    {
        string source = VguiRenderer.ShaderSourceText;
        int open = source.IndexOf("cbuffer Shading", System.StringComparison.Ordinal);
        string body = source[open..source.IndexOf("};", open, System.StringComparison.Ordinal)];
        int float4s = body.Split('\n').Count(line => line.TrimStart().StartsWith("float4 ", System.StringComparison.Ordinal));

        (float4s * 4).ShouldBe(VguiRenderer.ConstantFloats);
        VguiRenderer.ShadingConstants(null, 1, 1).Length.ShouldBe(VguiRenderer.ConstantFloats);
    }

    [Test]
    public void Steps_AModelBetweenQuadsOfOneTexture_SplitsTheRunAtItsPlaceInPaintOrder()
    {
        // Three quads of one texture would be one run; a 3D paint recorded after the first cuts it in two around itself.
        VguiQuad quad = new("t", 0f, 0f, 1f, 1f, 0f, 0f, 1f, 1f, 255, 255, 255, 255, 255, 255, 255);
        VguiModelDraw panel = new(1, 0, 0, 10, 10, new float[16], []);

        VguiRenderer.Steps([quad, quad, quad], [panel]).ShouldBe([(-1, 0, 1), (0, 0, 0), (-1, 1, 3)]);
    }

    [Test]
    public void Steps_AModelAfterEveryQuad_ComesLast()
    {
        VguiQuad quad = new("t", 0f, 0f, 1f, 1f, 0f, 0f, 1f, 1f, 255, 255, 255, 255, 255, 255, 255);

        VguiRenderer.Steps([quad], [new VguiModelDraw(1, 0, 0, 10, 10, new float[16], [])]).ShouldBe([(-1, 0, 1), (0, 0, 0)]);
    }

    [Test]
    public void Steps_OnlyAModel_DrawsIt() =>
        VguiRenderer.Steps([], [new VguiModelDraw(0, 0, 0, 10, 10, new float[16], [])]).ShouldBe([(0, 0, 0)]);
}
