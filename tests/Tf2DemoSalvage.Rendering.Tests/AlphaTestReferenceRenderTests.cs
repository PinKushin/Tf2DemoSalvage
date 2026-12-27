using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Which texels of a cut-out material are kept: leaves, grass, grates (B514).</summary>
/// <remarks>
/// *Read in disassembly*, x64 <c>shaderapidx9.dll</c> of 2026-12-16. <c>SetDefaultState</c> (<c>0x18002e770</c>) ends every material's alpha state at
/// <c>AlphaFunc( SHADER_ALPHAFUNC_GEQUAL, 0.7 )</c> (<c>0x18002e856</c>, the only 0.7 in the DLL), and a shader changes it only for a <c>$alphatestreference</c> above
/// zero (<c>lightmappedgeneric_dx9_helper.cpp:412</c>, <c>vertexlitgeneric_dx9_helper.cpp:508</c>). <c>AlphaFunc</c> keeps <c>(int)( reference * 255 )</c> (<c>0x18002c8fd</c>, truncated): 178 for 0.7.
///
/// **It was taken for a half**, "the historical Direct3D default", and marked as a guess. 250 of TF2's 281 materials with <c>$alphatest</c> name no reference:
/// 112 worn by players or made in the workshop, 63 plants. All were a little thicker than TF2's. (Not its chain link: that one names 0.25.)
/// </remarks>
public sealed class AlphaTestReferenceRenderTests
{
    [TestCase(177, 0f, false)]
    [TestCase(178, 0f, true)]
    [TestCase(140, 0f, false)]
    [TestCase(101, 0.4f, false)]
    [TestCase(102, 0.4f, true)]
    [TestCase(229, 0.9f, true)]
    [TestCase(228, 0.9f, false)]
    public void DrawWorld_AnAlphaTestedTexel_IsKeptFromTheEnginesReferenceUp(byte alpha, float reference, bool kept)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        float surface = ModulateToneMapConformanceTests.Surface;

        target.Clear(surface, surface, surface);
        target.DrawWorld(
            ModulateToneMapConformanceTests.Quad(1f),
            [new WorldBatch(0, 0, 6)],
            ModulateToneMapConformanceTests.Camera(),
            MapAssets.ForMaterials([Cutout(alpha, reference)], ["LightmappedGeneric"]),
            toneMapScale: 1f);

        // The surface behind is 188; the texel is black.
        (target.PixelAt(8, 8).Item2 < 100).ShouldBe(kept);
    }

    private static MapTexture Cutout(byte alpha, float reference) =>
        new(
            4,
            4,
            4,
            4,
            TextureImage.Rgba(Enumerable.Range(0, 16).SelectMany(_ => new byte[] { 0, 0, 0, alpha }).ToArray()),
            IsTransparent: true,
            IsAdditive: false,
            IsTranslucent: false,
            IsModulate: false,
            IsModulateTwice: false,
            IsNoCull: false,
            IsDecal: false,
            AlphaTestReference: reference);
}
