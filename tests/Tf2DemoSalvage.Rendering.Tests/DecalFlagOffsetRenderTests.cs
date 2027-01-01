using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A material that says `$decal` is drawn a little before its place, whatever its shader: sea foam lies in the water's own plane (B1364).</summary>
/// <remarks>
/// *Read in disassembly*, <c>stdshader_dx9.dll</c> of 2026-10-07: shaderlib's <c>SetInitialShadowState</c> (<c>0x180063340</c>), which every shader's
/// shadow pass starts from, calls <c>EnablePolyOffset( SHADER_POLYOFFSET_DECAL )</c> for <c>MATERIAL_VAR_DECAL</c>.
/// </remarks>
public sealed class DecalFlagOffsetRenderTests
{
    /// <summary>A black translucent face 0.02 behind a lit wall: the offset brings it before the wall, and without the flag it stays hidden.</summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void DrawWorld_ATranslucentFaceJustBehindAnother_IsSeenForTheDecalFlagAlone(bool decal, bool seen)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        List<WorldVertex> faces = [.. ModulateToneMapConformanceTests.Quad(1f), .. ModulateToneMapConformanceTests.Quad(1f, depth: 0.02f)];
        MapTexture foam = ModulateToneMapConformanceTests.Grey(0, translucent: true) with { IsDecal = decal };
        float surface = ModulateToneMapConformanceTests.Surface;

        target.Clear(surface, surface, surface);
        target.DrawWorld(
            faces,
            [new WorldBatch(0, 0, 6), new WorldBatch(1, 6, 6)],
            ModulateToneMapConformanceTests.Camera(),
            MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(255), foam], ["LightmappedGeneric", "LightmappedGeneric"]),
            toneMapScale: 1f);

        (target.PixelAt(8, 8).Item2 < 100).ShouldBe(seen);
    }
}
