using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>What the alpha painted on terrain does to a surface of one texture: sea foam, surf, a waterfall (B1356).</summary>
/// <remarks>
/// <c>alpha *= i.vertexColor.a</c> (<c>lightmappedgeneric_ps2_3_x.h:429</c>). The vertex shader passes the vertex's own alpha for <c>$vertexcolor</c>,
/// and one for a material without it or with a second texture, whose mix the alpha then is (<c>lightmappedgeneric_vs20.fxc:213-232</c>).
/// </remarks>
public sealed class PaintedTerrainAlphaRenderTests
{
    /// <remarks>The surface behind is 0.5 of light, 188; half of it is 137.</remarks>
    [TestCase(SurfaceCategory.Terrain, true, false, 0f, 188)]
    [TestCase(SurfaceCategory.Terrain, true, false, 0.5f, 137)]
    [TestCase(SurfaceCategory.Terrain, true, false, 1f, 0)]
    [TestCase(SurfaceCategory.Terrain, true, true, 0f, 0)]
    [TestCase(SurfaceCategory.Terrain, false, false, 0f, 0)]
    [TestCase(SurfaceCategory.Brush, true, false, 0f, 0)]
    public void DrawWorld_ATranslucentBlackTexture_ShowsTheSurfaceBehindByThePaintedAlpha(
        SurfaceCategory category, bool vertexColor, bool second, float painted, int seen)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        MapTexture black = ModulateToneMapConformanceTests.Grey(0, translucent: true) with { TakesVertexAlpha = vertexColor };
        float surface = ModulateToneMapConformanceTests.Surface;

        target.Clear(surface, surface, surface);
        target.DrawWorld(
            [.. ModulateToneMapConformanceTests.Quad(1f).Select(vertex => vertex with { Alpha = painted })],
            [new WorldBatch(0, 0, 6, Category: category)],
            ModulateToneMapConformanceTests.Camera(),
            MapAssets.ForMaterials([black], ["LightmappedGeneric"], blends: [second ? black : null]),
            toneMapScale: 1f);

        target.PixelAt(8, 8).Item2.ShouldBeInRange(seen - 2, seen + 2);
    }

    /// <summary>What a map's material is does not stay with its number for the next map (B635's fault again).</summary>
    [Test]
    public void DrawWorld_ASecondMapsMaterial_IsNotWhatTheFirstMapsWas()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return;
        }

        float surface = ModulateToneMapConformanceTests.Surface;
        int[] seen = new int[2];

        for (int map = 0; map < seen.Length; map++)
        {
            MapTexture black = ModulateToneMapConformanceTests.Grey(0, translucent: true) with { TakesVertexAlpha = map == 0 };

            target.Clear(surface, surface, surface);
            target.DrawWorld(
                ModulateToneMapConformanceTests.Quad(1f),
                [new WorldBatch(0, 0, 6, Category: SurfaceCategory.Terrain)],
                ModulateToneMapConformanceTests.Camera(),
                MapAssets.ForMaterials([black], ["LightmappedGeneric"]),
                toneMapScale: 1f);
            seen[map] = target.PixelAt(8, 8).Item2;
        }

        seen[0].ShouldBeInRange(186, 190);
        seen[1].ShouldBeInRange(0, 2);
    }
}
