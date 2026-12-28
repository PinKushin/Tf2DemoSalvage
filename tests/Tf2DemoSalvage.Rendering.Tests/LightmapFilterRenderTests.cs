using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>How a face reads its lightmap out of the page it shares with its neighbours (B1084).</summary>
/// <remarks>
/// *Read in disassembly*, `materialsystem.dll` of 2026-12-16. A lightmap page has ONE mip and its min and mag filter are both 1, linear (`0x180023ee0`: the 1 before
/// the copies in the `CreateTexture` call, then `TexMinFilter( 1 )` and `TexMagFilter( 1 )`), which is no mips and no anisotropy (<see cref="TextureSamplers"/>'s
/// `NOMIP`). `mat_filterlightmaps`, 1 by default (`0x180001690`), turns both to 0, nearest (`0x180027e40`). So a face's border of one texel holds however far it is.
///
/// **Synthetic** (D38): the face is one even light and its neighbour in the page is eight times brighter, so any pixel that is not like the middle one has read the neighbour.
/// </remarks>
public sealed class LightmapFilterRenderTests
{
    private const int Size = 32;

    private const float Even = 60f;

    /// <summary>To the very edge of its rectangle, magnified: the bicubic read goes a texel past it.</summary>
    [Test]
    public void DrawWorld_AFaceBesideABrighterOneWithTheFilterOn_IsEvenToItsEdge()
    {
        LightmapAtlas atlas = LightmapAtlas.Pack([Level(4, 4, Even), Level(4, 4, Even * 8f)]);

        Drawn(atlas, atlas.Rectangles[0], bicubic: true).Distinct().Count().ShouldBe(1);
    }

    /// <summary>Far off, sixteen luxels a pixel: a page with mips has the neighbour in a face's own texels by then.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void DrawWorld_AFarFaceBesideABrighterOne_IsEvenToItsEdge(bool bicubic)
    {
        LightmapAtlas atlas = LightmapAtlas.Pack([Level(Size * 16, 40, Even), Level(Size * 16, 40, Even * 8f)]);

        Drawn(atlas, atlas.Rectangles[0], bicubic).Distinct().Count().ShouldBe(1);
    }

    /// <summary>A face with no lightmap reads the page's corner, which is white for as far as the filter reads.</summary>
    [Test]
    public void DrawWorld_AnUnlitFaceWithTheFilterOn_IsAsBrightAsWithItOff()
    {
        LightmapAtlas atlas = LightmapAtlas.Pack([default, Level(4, 4, 0f)]);

        Drawn(atlas, atlas.Rectangles[0], bicubic: true).ShouldBe(Drawn(atlas, atlas.Rectangles[0], bicubic: false));
    }

    /// <summary>`mat_filterlightmaps 0`: two luxels across the picture are two colors and nothing between them.</summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void DrawWorld_TwoLuxelsAcross_AreBlendedOnlyWhereLightmapsAreFiltered(bool filtered, bool two)
    {
        byte[] pixels = new byte[2 * 2 * 4];

        for (int luxel = 0; luxel < 4; luxel++)
        {
            float light = luxel % 2 == 0 ? Even : Even * 4f;
            BspLightmaps.Store(pixels.AsSpan(luxel * 4, 4), light, light, light);
        }

        LightmapAtlas atlas = LightmapAtlas.Pack([new BspLightmap(2, 2, pixels)]);

        int colors = Drawn(atlas, atlas.Rectangles[0], bicubic: false, filtered).Distinct().Count();
        colors.ShouldBeGreaterThanOrEqualTo(2, "the control: both luxels are in the picture");
        (colors == 2).ShouldBe(two);
    }

    /// <summary>The red of the middle row of a wall that fills the picture and spans a lightmap's rectangle.</summary>
    private static int[] Drawn(LightmapAtlas atlas, AtlasRect lit, bool bicubic, bool filtered = true)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(Size, Size);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
            return [];
        }

        WorldVertex At(float x, float y) => new(
            x, y, 0.9f, 0.5f, 0.5f, lit.U + (lit.Width * (x + 1f) / 2f), lit.V + (lit.Height * (y + 1f) / 2f), 0f);

        List<WorldVertex> wall = [At(-1f, -1f), At(1f, 1f), At(1f, -1f), At(-1f, -1f), At(-1f, 1f), At(1f, 1f)];

        target.Clear(0f, 0f, 0f);
        target.DrawWorld(
            wall,
            [new WorldBatch(0, 0, wall.Count)],
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
            MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(100)], ["LightmappedGeneric"], lightmaps: atlas),
            toneMapScale: 1f,
            bicubicLightmap: bicubic,
            filterLightmaps: filtered);

        int[] row = [.. Enumerable.Range(0, Size).Select(x => target.PixelAt(x, Size / 2).Red)];
        row[Size / 2].ShouldBeInRange(1, 254, "the control: lit, and not past white");
        return row;
    }

    /// <summary>A lightmap of one even light.</summary>
    private static BspLightmap Level(int width, int height, float light)
    {
        byte[] pixels = new byte[width * height * 4];

        for (int luxel = 0; luxel < width * height; luxel++)
        {
            BspLightmaps.Store(pixels.AsSpan(luxel * 4, 4), light, light, light);
        }

        return new BspLightmap(width, height, pixels);
    }
}
