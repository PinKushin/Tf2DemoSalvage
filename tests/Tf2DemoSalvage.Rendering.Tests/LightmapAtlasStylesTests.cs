using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A styled face's region of the atlas, rebuilt when one of its styles changes — `R_BuildLightMap`'s job.</summary>
public sealed class LightmapAtlasStylesTests
{
    [Test]
    public void Recompose_AStyleThatChanged_RewritesTheFacesTexelsAndReportsItsRectangle()
    {
        LightmapAtlas atlas = LightmapAtlas.PackAll([Styled()]);
        List<AtlasRegion> dirty = [];

        atlas.Recompose(static style => style == 32 ? 2f : 1f, [32], dirty);

        byte[] expected = new byte[4];

        BspLightmaps.Compose(Styled().Styles, static style => style == 32 ? 2f : 1f, [], expected);

        dirty.Count.ShouldBe(1);
        (int x, int y, int width, int height) = dirty[0];
        (width, height).ShouldBe((3, 3), "the luxel and the border a bicubic read reaches (B1084)");

        for (int texel = 0; texel < 9; texel++)
        {
            atlas.Pixels.AsSpan((((y + (texel / 3)) * atlas.Width) + x + (texel % 3)) * 4, 4).ToArray().ShouldBe(expected, $"texel {texel} of the region");
        }
    }

    /// <summary>A face lit by style 0 alone with HDR on has no layers: the added light goes on its stored bytes, and onto its border.</summary>
    [Test]
    public void Rebuild_AnUnlayeredFaceWithADynamicLight_LightsItsBorderToo()
    {
        byte[] stored = new byte[4];
        BspLightmaps.Store(stored, 40f, 0f, 0f);
        LightmapAtlas atlas = LightmapAtlas.PackAll([new BspFaceLighting(new BspLightmap(1, 1, stored), [])]);
        List<AtlasRegion> dirty = [];

        atlas.Rebuild(0, static _ => 1f, [30f, 0f, 0f], dirty);

        (int x, int y, int width, int height) = dirty.ShouldHaveSingleItem();
        (width, height).ShouldBe((3, 3));

        for (int texel = 0; texel < 9; texel++)
        {
            Red(atlas, x + (texel % 3), y + (texel / 3)).ShouldBe(70f, 1f, $"texel {texel} of the region");
        }
    }

    [Test]
    public void Recompose_AStyleNoFaceUses_ReportsNothing()
    {
        LightmapAtlas atlas = LightmapAtlas.PackAll([Styled()]);
        List<AtlasRegion> dirty = [];

        atlas.Recompose(static _ => 1f, [5], dirty);

        dirty.ShouldBeEmpty();
    }

    /// <summary>
    /// The first frame reports all 64 styles as changed. A face packed as style 0 at full and its switched lights off is rebuilt only if that is not what they are now.
    /// </summary>
    [Test]
    public void Recompose_EveryStyleReportedChanged_RebuildsOnlyAFaceThatIsNotHeldAtItsValues()
    {
        LightmapAtlas atlas = LightmapAtlas.PackAll([Styled(), Lit(HdrType.None, [64, 0, 0, 0])]);
        List<AtlasRegion> dirty = [];
        int[] every = [.. System.Linq.Enumerable.Range(0, 64)];

        atlas.Recompose(static style => style == 32 ? 0f : 1f, every, dirty);
        dirty.ShouldBeEmpty("style 0 at full and style 32 off is how both were packed");

        atlas.Recompose(static _ => 1f, every, dirty);
        dirty.Count.ShouldBe(1, "the lamp came on, and only one face answers to it");

        dirty.Clear();
        atlas.Recompose(static _ => 1f, every, dirty);
        dirty.ShouldBeEmpty("held at those values already");
    }

    /// <remarks>
    /// With HDR off, through the atlas as the frame drives it (B514): the light is added and the styles summed before the gamma page. Flat 0.125 of light and
    /// 0.125 added is the 0.25 of `LdrLightmapConformanceTests`, so the sets 0.05, 0.1 and 0.45 draw as they do there; a light added to the stored sets would not.
    /// </remarks>
    [Test]
    public void Rebuild_ABumpLitFaceWithHdrOffAndADynamicLight_ScalesTheSetsToTheGammaOfTheSum()
    {
        LightmapAtlas atlas = LightmapAtlas.PackAll([Lit(HdrType.None, [32, 0, 0, 0], [13, 0, 0, 0], [26, 0, 0, 0], [115, 0, 0, 0])]);
        List<AtlasRegion> dirty = [];

        atlas.Rebuild(0, static _ => 1f, [31.75f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f], dirty);

        (int x, int y, int width, int _) = dirty.ShouldHaveSingleItem();
        width.ShouldBe(12);
        (Red(atlas, x + 4, y + 1) / 255f).ShouldBe(0.0258f, 0.002f);
        (Red(atlas, x + 7, y + 1) / 255f).ShouldBe(0.0735f, 0.003f);
        (Red(atlas, x + 10, y + 1) / 255f).ShouldBe(1.464f, 0.05f);
    }

    /// <remarks>Style 0 at 2.55 and style 32 at 2.55 of 255 are 0.02 of light, which HDR off draws as 0.0345; each through the curve alone is 0.0238, 0.0476 for both.</remarks>
    [Test]
    public void Recompose_AStyledFaceWithHdrOff_SumsItsStylesBeforeTheCurve()
    {
        BspFaceLighting face = Lit(HdrType.None, [163, 0, 0, 250]);
        BspFaceLighting styled = face with { Styles = [face.Styles[0], new BspStyleLayer(32, 1, face.Styles[0].Samples) { Hdr = HdrType.None }] };
        LightmapAtlas atlas = LightmapAtlas.PackAll([styled]);
        List<AtlasRegion> dirty = [];

        atlas.Recompose(static _ => 1f, [32], dirty);

        (int x, int y, int _, int _) = dirty.ShouldHaveSingleItem();
        (Red(atlas, x + 1, y + 1) / 255f).ShouldBe(0.03446f, 0.0007f);
    }

    /// <remarks>
    /// A bump-lit luxel, flat 120 over directional 60 / 90 / 150, with a dynamic light adding 30 to the flat set and to
    /// the first directional one. `R_BuildLightMap` adds it before the page writer normalizes
    /// (`materialsystem.dll FUN_1800249c0`, *read in disassembly*): flat 150, directional 90 / 90 / 150 scaled by
    /// 150 / 110 — 122.73 / 122.73 / 204.55 — where adding it to the stored sets would give 102 / 108 / 180.
    /// </remarks>
    [Test]
    public void Rebuild_ABumpLitFaceWithADynamicLight_NormalizesTheDirectionalSetsAfterAddingIt()
    {
        LightmapAtlas atlas = LightmapAtlas.PackAll([Lit(HdrType.IntegerHdr, [120, 0, 0, 0], [60, 0, 0, 0], [90, 0, 0, 0], [150, 0, 0, 0])]);
        List<AtlasRegion> dirty = [];

        atlas.Rebuild(0, static _ => 1f, [30f, 0f, 0f, 30f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f], dirty);

        dirty.Count.ShouldBe(1);
        (int x, int y, int width, int _) = dirty[0];
        width.ShouldBe(12);
        Red(atlas, x + 1, y + 1).ShouldBe(150f, 1.5f);
        Red(atlas, x + 4, y + 1).ShouldBe(122.73f, 1f);
        Red(atlas, x + 7, y + 1).ShouldBe(122.73f, 1f);
        Red(atlas, x + 10, y + 1).ShouldBe(204.55f, 2f);
    }

    private static float Red(LightmapAtlas atlas, int x, int y) =>
        BspLightmaps.Load(atlas.Pixels.AsSpan(((y * atlas.Width) + x) * 4, 4)).Red;

    /// <summary>One unbumped luxel lit by style 0 (red 64) and style 32 (red 40).</summary>
    private static BspFaceLighting Styled() =>
        new(new BspLightmap(1, 1, new byte[] { 1, 2, 3, 255 }), [])
        {
            Styles = [new BspStyleLayer(0, 1, new byte[] { 64, 0, 0, 0 }), new BspStyleLayer(32, 1, new byte[] { 40, 0, 0, 0 })],
        };

    /// <summary>One luxel lit by style 0 alone: its flat sample, and three directional ones for a bump-lit face.</summary>
    private static BspFaceLighting Lit(HdrType hdr, params byte[][] sets)
    {
        BspLightmap packed = new(1, 1, new byte[4]);

        return new BspFaceLighting(packed, sets.Length > 1 ? [packed, packed, packed] : [])
        {
            Styles = [new BspStyleLayer(0, sets.Length, System.Linq.Enumerable.ToArray(System.Linq.Enumerable.SelectMany(sets, static set => set))) { Hdr = hdr }],
        };
    }
}
