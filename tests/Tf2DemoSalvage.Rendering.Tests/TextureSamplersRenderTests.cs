using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

using Silk.NET.Direct3D11;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>Each texture is read through the sampler its own VTF flags choose (B1003).</summary>
/// <remarks>
/// `CTexture::SetFilteringAndClampingMode` (`materialsystem.dll` `0x18003ef90`): with `TEXTUREFLAGS_BORDER` `TexWrap` 2 both
/// ways, else `( flags &amp; CLAMPS ) == 0` for s and the same of `CLAMPT` for t, 1 being repeat. The filter half it calls
/// (`0x18003ee10`): `POINTSAMPLE` 0 and 0, `NOMIP` 1 and 1, else 6 and 6, anisotropic, for every mipped texture while the
/// force-aniso level is above 1.
///
/// **Synthetic** (D38): the texture is dark on its left half and light on its right, drawn from one whole width along to two.
/// Repeated, the left of the quad is dark again; clamped, it is the light last texel; under a border, nothing at all.
/// </remarks>
public sealed class TextureSamplersRenderTests
{
    private const int Size = 64;

    /// <summary>Texels across and down.</summary>
    private const int Texels = 8;

    private const uint Clamps = 0xC;

    /// <summary>What the world's shaders read through a shared sampler: no file's texture of this table's, so no flags of its own.</summary>
    /// <remarks>
    /// The lightmap, the frame copies and water targets, the glint, and our own grids and debug views; the shadow atlas, whose
    /// register the blob's own sampler takes for its draw.
    /// </remarks>
    private static readonly string[] Shared =
    [
        "devMap", "eyeGlint", "lightMap", "lowResMap", "luxelMap", "reflectMap", "refractFrameCopy", "refractMap", "shadowAtlas",
    ];

    [Test]
    public void DrawModelPose_ATextureReadPastItsEdge_RepeatsUnlessItsOwnFlagsClampIt(
        [Values] bool detail, [Values(0u, 4u, 8u, Clamps)] uint flags, [Values] bool down)
    {
        using OffscreenTarget target = Target();
        MapTexture halves = Halves(flags, down);

        DrawModel(target, detail
            ? MapAssets.ForMaterials([White()], ["UnlitGeneric"], details: [new MapDetail(halves, (1f, 1f), 1f, 0, (1f, 1f, 1f))])
            : MapAssets.ForMaterials([halves], ["UnlitGeneric"]));

        // A quarter of the way along the second repeat: the middle of the dark half.
        int read = down ? target.PixelAt(Size / 2, Size / 4).Red : target.PixelAt(Size / 4, Size / 2).Red;

        (read < 60).ShouldBe((flags & (down ? 8u : 4u)) == 0, $"read {read}");
    }

    /// <summary>Every texture the shaders name is read through the register its bind sets, or is one of <see cref="Shared"/>.</summary>
    [Test]
    public void SamplerOf_EveryTextureTheShadersRead_IsTheRegisterTheyReadItThrough()
    {
        string source = WorldRenderer.CompiledShaderSourceText;
        Dictionary<string, uint> textures = Registers(source, @"Texture(?:2D|Cube)\s+(\w+)\s*:\s*register\(t(\d+)\)");
        Dictionary<string, uint> samplers = Registers(source, @"SamplerState\s+(\w+)\s*:\s*register\(s(\d+)\)");
        (string Texture, string Sampler)[] reads =
        [
            .. Regex.Matches(source, @"\b(\w+)\.Sample\w*\(\s*(\w+)").Select(static read => (read.Groups[1].Value, read.Groups[2].Value)).Distinct(),
        ];

        reads.Where(read => samplers[read.Sampler] < 3).Select(static read => read.Texture).Distinct().Order(StringComparer.Ordinal).ShouldBe(Shared);

        (string Texture, string Sampler)[] own = [.. reads.Where(read => samplers[read.Sampler] >= 3)];

        own.ShouldNotBeEmpty();
        own.ShouldAllBe(read => WorldRenderer.SamplerOf(textures[read.Texture]) == samplers[read.Sampler]);
    }

    private static Dictionary<string, uint> Registers(string source, string pattern) => Regex.Matches(source, pattern)
        .ToDictionary(static found => found.Groups[1].Value, static found => uint.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture));

    private static OffscreenTarget Target()
    {
        OffscreenTarget? target = OffscreenTarget.TryCreate(Size, Size);

        if (target is null)
        {
            Assert.Ignore("no Direct3D device");
        }

        return target;
    }

    /// <summary>The base clamping leaves the detail over it repeating: a sampler each, as `SHADER_SAMPLER0` and `2` have.</summary>
    [Test]
    public void DrawModelPose_AClampedBaseUnderARepeatingDetail_ClampsTheBaseAlone()
    {
        using OffscreenTarget target = Target();

        DrawModel(target, MapAssets.ForMaterials(
            [Halves(Clamps, down: false)], ["UnlitGeneric"], details: [new MapDetail(Halves(0, down: true), (1f, 1f), 1f, 0, (1f, 1f, 1f))]));

        target.PixelAt(Size / 4, Size / 4).Red.ShouldBeLessThan(60, "the detail repeats, dark at its top");
        target.PixelAt(Size / 4, Size * 3 / 4).Red.ShouldBeGreaterThan(200, "the base is its light last texel");
    }

    /// <summary>The next material's own flags, not the last one's: the sampler is bound with each texture.</summary>
    [Test]
    public void DrawModelPose_AfterAClampedTexture_TheNextStillRepeats()
    {
        using OffscreenTarget target = Target();

        DrawModel(target, MapAssets.ForMaterials(
            [Halves(Clamps, down: false), Halves(0, down: false)], ["UnlitGeneric", "UnlitGeneric"]), materials: 2);

        target.PixelAt(Size / 4, Size / 4).Red.ShouldBeGreaterThan(200, "the first, above, clamps");
        target.PixelAt(Size / 4, Size * 3 / 4).Red.ShouldBeLessThan(60, "the second, below, repeats");
    }

    [TestCase(0u, true)]
    [TestCase(Clamps, false)]
    public void DrawSprites_ASheetReadPastItsEdge_RepeatsUnlessItsOwnFlagsClampIt(uint flags, bool repeats)
    {
        using OffscreenTarget target = Target();

        DetailSpriteVertex Corner(float x, float y) => new(x, y, 0.5f, 1.5f + (x / 2f), 0.5f, 1f, 1f, 1f, 1f, 0f, 0f, 0f);

        StripPicture.Draw(
            target,
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
            MapAssets.ForMaterials([White()], ["UnlitGeneric"]),
            [
                new ParticleBatch(
                    [Corner(-1f, -1f), Corner(1f, 1f), Corner(1f, -1f), Corner(-1f, -1f), Corner(-1f, 1f), Corner(1f, 1f)],
                    new ParticleMaterial(Halves(flags, down: false), [], SpriteBlend.Opaque)),
            ],
            background: 0.4f);

        int read = target.PixelAt(Size / 4, Size / 2).Red;

        (read < 60).ShouldBe(repeats, $"read {read}");
        target.PixelAt(Size * 3 / 4, Size / 2).Red.ShouldBeGreaterThan(200, "the light half, either way");
    }

    /// <summary>A cube is a file with flags too: 765 of the 30,821 in TF2's own maps say `NOMIP`.</summary>
    /// <remarks>Magnified across one face, nearest gives the face's two colors and nothing between them.</remarks>
    [TestCase(0u, false)]
    [TestCase(1u, true)]
    public void DrawModelPose_AReflectedCube_IsReadByItsOwnFlags(uint flags, bool nearest)
    {
        using OffscreenTarget target = Target();
        MapTexture face = Halves(flags, down: false);

        DrawModel(target, MapAssets.ForMaterials(
            [White() with { Image = Pixels(static _ => false) }],
            ["UnlitGeneric"],
            cubemaps: [new MapCubemap(
                [face, face, face, face, face, face],
                new((1f, 1f, 1f), 0f, 1f, MaskedByBaseAlpha: false, 1f, MaskedByNormalMapAlpha: false))]));

        HasOnlyItsTwoColours(target).ShouldBe(nearest);
    }

    /// <remarks>
    /// **A far surface is read from the smallest level the engine has of its texture** (B1256; `materialsystem.dll` `0x1800381d0`): one of
    /// 64 by 64 ends at 32 by 32 without `ALL_MIPS`. Thirty-two repeats over sixty-four pixels ask for level 5. In the blocks' own chain
    /// the first two levels are black and the rest white; the widened texture has bars four texels wide, still there at level 1 and one
    /// gray below it, and is read at the middle of a light one. How gray is the driver's, which makes those levels.
    /// </remarks>
    [TestCase(false, 0u, 0, 6)]
    [TestCase(false, VtfTexture.AllMips, 249, 255)]
    [TestCase(true, 0u, 249, 255)]
    [TestCase(true, VtfTexture.AllMips, 100, 230)]
    public void DrawModelPose_ATextureFarAway_EndsAtItsLevelOf32UnlessItHasAllMips(bool widened, uint flags, int least, int most)
    {
        const int Edge = 64;
        using OffscreenTarget target = Target();

        byte[] bars = [.. Enumerable.Range(0, Edge * Edge * 4).Select(static at => at % 4 == 3 || at / 4 % 8 < 4 ? (byte)255 : (byte)0)];
        MapTexture texture = widened
            ? new MapTexture(Edge, Edge, Edge, Edge, TextureImage.Rgba(bars), IsTransparent: false) { Flags = flags }
            : BlackThenWhite(Edge, black: 2, flags);

        DrawModel(target, MapAssets.ForMaterials([texture], ["UnlitGeneric"]), repeats: 32f, along: 2f / Edge);

        target.PixelAt(Size / 2, Size / 2).Red.ShouldBeInRange(least, most);
    }

    /// <summary>
    /// The same of blocks uploaded one at a time, the way of the HUD, the sky, sprites and decals; a model's go up many at once (B1256).
    /// </summary>
    [TestCase(0u, 0)]
    [TestCase(VtfTexture.AllMips, 255)]
    public void DrawVgui_ABlockTextureFarSmaller_EndsAtItsLevelOf32UnlessItHasAllMips(uint flags, int expected)
    {
        using OffscreenTarget target = Target();
        MapTexture texture = BlackThenWhite(64, black: 2, flags);

        target.Clear(0.4f, 0.4f, 0.4f);
        target.DrawVgui(ARectangle("far", 2), _ => texture);

        target.PixelAt(0, 0).Red.ShouldBe(expected);
    }

    /// <remarks>
    /// **A reflected cube ends the same way** (B1256). A card eight pixels wide whose normals turn from one side to the other sweeps the
    /// reflection over most of the way round, some ninety texels of a face of 256 a pixel: past level 4, where the engine has none.
    /// </remarks>
    [TestCase(4, 0u, 0)]
    [TestCase(4, 0x400u, 255)]
    [TestCase(0, 0u, 255, Description = "the control: a white cube shows")]
    public void DrawModelPose_ACubeSweptOverAFewPixels_EndsAtItsLevelOf32UnlessItHasAllMips(int black, uint flags, int expected)
    {
        const float Half = 300f, Card = Half / 8f;
        using OffscreenTarget target = Target();
        MapTexture face = BlackThenWhite(256, black, flags);

        static WorldVertex Corner(float x, float z) => new(x, 0f, z, 0.5f, 0.5f, 0f, 0f, 0f)
        {
            NormalX = x > 0f ? 0.9f : -0.9f,
            NormalY = -0.44f,
            TangentX = 1f,
            TangentW = 1f,
        };

        target.Clear(0f, 0f, 0f);
        target.DrawModelPose(
            [Corner(-Card, -Card), Corner(Card, -Card), Corner(Card, Card), Corner(-Card, -Card), Corner(Card, Card), Corner(-Card, Card)],
            [new WorldBatch(0, 0, 6)],
            new FreeCamera { Origin = (0f, -Half, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix(),
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
            MapAssets.ForMaterials(
                [White() with { Image = Pixels(static _ => false) }],
                ["UnlitGeneric"],
                cubemaps: [new MapCubemap(
                    [face, face, face, face, face, face],
                    new((1f, 1f, 1f), 0f, 1f, MaskedByBaseAlpha: false, 1f, MaskedByNormalMapAlpha: false))]),
            light: null,
            bothSides: true);

        // Where the reflection turns fastest across a pair of pixels.
        Enumerable.Range((Size / 2) - 3, 6).Max(x => target.PixelAt(x, Size / 2).Red).ShouldBeInRange(expected - 6, expected + 6);
    }

    /// <summary>A block texture whose first levels are black and the rest white.</summary>
    internal static MapTexture BlackThenWhite(int edge, int black, uint flags)
    {
        ReadOnlyMemory<byte>[] chain =
        [
            .. Enumerable.Range(0, System.Numerics.BitOperations.Log2((uint)edge) + 1).Select(level =>
            {
                int blocks = Math.Max(1, (edge >> level) / 4);
                byte shade = level < black ? (byte)0 : (byte)255;

                // Both of a block's colors, and each texel the first.
                return new ReadOnlyMemory<byte>([.. Enumerable.Range(0, blocks * blocks * 8).Select(at => at % 8 < 4 ? shade : (byte)0)]);
            }),
        ];

        return new MapTexture(edge, edge, edge, edge, new TextureImage(VtfFormat.Dxt1, chain), IsTransparent: false) { Flags = flags };
    }

    /// <summary>The HUD's textures are the same system's, filter and all.</summary>
    [TestCase(Clamps, false)]
    [TestCase(Clamps | 1u, true)]
    public void DrawVgui_ATexture_IsReadByItsOwnFlags(uint flags, bool nearest)
    {
        using OffscreenTarget target = Target();

        target.DrawVgui(ARectangle("halves", Size), _ => Halves(flags, down: false));

        HasOnlyItsTwoColours(target).ShouldBe(nearest);
    }

    /// <summary>One white square of a texture in the corner of the screen.</summary>
    internal static VguiDrawList ARectangle(string texture, int edge)
    {
        VguiPanel panel = new(null, "Panel") { Wide = Size, Tall = Size };
        VguiLayout.InternalSolveTraverse(panel);
        VguiDrawList list = new(static _ => (0, 0));

        list.PushMakeCurrent(panel, useInset: false);
        list.DrawSetColor((255, 255, 255, 255));
        list.DrawSetTexture(texture);
        list.DrawTexturedRect(0, 0, edge, edge);

        return list;
    }

    /// <summary>A sky face too: 161 of the shipped ones say `POINTSAMPLE` (*exploratory count*), whose shader blends its own taps.</summary>
    [TestCase(Clamps, false)]
    [TestCase(Clamps | 1u, true)]
    public void DrawSky_AFace_IsReadByItsOwnFlags(uint flags, bool nearest)
    {
        using OffscreenTarget target = Target();
        MapTexture? face = Halves(flags, down: false);

        target.DrawSky(
            [face, face, face, face, face, face], new FreeCamera { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f), Aspect = 1f }).ShouldBeTrue();

        HasOnlyItsTwoColours(target).ShouldBe(nearest);
    }

    /// <summary>The world's own surfaces, drawn by another path than a model's.</summary>
    [TestCase(0u, true)]
    [TestCase(Clamps, false)]
    public void DrawWorld_ASurfaceReadPastItsEdge_RepeatsUnlessItsOwnFlagsClampIt(uint flags, bool repeats)
    {
        using OffscreenTarget target = Target();
        MapAssets assets = MapAssets.ForMaterials([Halves(flags, down: false)], ["UnlitGeneric"]);

        WorldVertex Corner(float x, float y) => new(x, y, 0f, 1.5f + (x / 20f), 0.5f, 0f, 0f, 1f);

        WorldVertex[] face = [Corner(-10f, -10f), Corner(10f, 10f), Corner(10f, -10f), Corner(-10f, -10f), Corner(-10f, 10f), Corner(10f, 10f)];

        target.Clear(0.4f, 0.4f, 0.4f);
        target.DrawWorld(face, [new WorldBatch(0, 0, face.Length)], [0.1f, 0f, 0f, 0f, 0f, 0.1f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0f, 0.5f, 1f], assets);

        int read = target.PixelAt(Size / 4, Size / 2).Red;

        target.PixelAt(Size * 3 / 4, Size / 2).Red.ShouldBeGreaterThan(200, "the light half, either way");
        (read < 60).ShouldBe(repeats, $"read {read}");
    }

    /// <summary>A glyph page's own flags (`vguimatsurface.dll` `0x180005630`): nearest, clamped, one level.</summary>
    [Test]
    public void Description_OfAGlyphPage_IsNearestAndClamped()
    {
        SamplerDesc description = TextureSamplers.Description(VguiRenderer.GlyphPageFlags);

        (description.AddressU, description.AddressV, description.Filter, description.MaxLOD).ShouldBe(
            (TextureAddressMode.Clamp, TextureAddressMode.Clamp, Filter.MinMagMipPoint, 0f));
    }

    private static bool HasOnlyItsTwoColours(OffscreenTarget target)
    {
        int[] row = [.. Enumerable.Range(0, Size).Select(x => target.PixelAt(x, Size / 2).Red).Distinct().Order()];

        (row[^1] - row[0]).ShouldBeGreaterThan(100, "the control: both halves are in view");

        return row.Length == 2;
    }

    /// <summary>`TexWrap` and `TexMinFilter`'s answers, by flag; `NOMIP` and `POINTSAMPLE` read the top level alone.</summary>
    [TestCase(0u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Anisotropic, true)]
    [TestCase(0x4u, TextureAddressMode.Clamp, TextureAddressMode.Wrap, Filter.Anisotropic, true)]
    [TestCase(0x8u, TextureAddressMode.Wrap, TextureAddressMode.Clamp, Filter.Anisotropic, true)]
    [TestCase(0x2000000Cu, TextureAddressMode.Border, TextureAddressMode.Border, Filter.Anisotropic, true)]
    [TestCase(0x100u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.MinMagMipLinear, false)]
    [TestCase(0x1u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.MinMagMipPoint, false)]
    [TestCase(0x101u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.MinMagMipPoint, false)]
    [TestCase(0x12u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Anisotropic, true)]
    public void Description_OfATexturesFlags_IsTheEnginesSampler(
        uint flags, TextureAddressMode across, TextureAddressMode down, Filter filter, bool mips)
    {
        SamplerDesc description = TextureSamplers.Description(flags);

        (description.AddressU, description.AddressV, description.Filter, description.MaxLOD, description.MaxAnisotropy)
            .ShouldBe((across, down, filter, mips ? float.MaxValue : 0f, mips ? 16u : 1u));
    }

    /// <summary>Dark over the left half, or the top one, and light over the other.</summary>
    private static MapTexture Halves(uint flags, bool down) => new(
        Texels,
        Texels,
        Texels,
        Texels,
        Pixels(texel => (down ? texel / Texels : texel % Texels) >= Texels / 2),
        IsTransparent: false)
    {
        Flags = flags,
    };

    private static MapTexture White() => new(Texels, Texels, Texels, Texels, Pixels(static _ => true), IsTransparent: false);

    private static TextureImage Pixels(Func<int, bool> light)
    {
        byte[] pixels = new byte[Texels * Texels * 4];

        for (int at = 0; at < pixels.Length; at++)
        {
            pixels[at] = at % 4 == 3 || light(at / 4) ? (byte)255 : (byte)0;
        }

        return TextureImage.Rgba(pixels);
    }

    /// <summary>A quad over the whole view, read from (1, 1) at its upper left to (2, 2): one, or two halves one above the other.</summary>
    private static void DrawModel(OffscreenTarget target, MapAssets assets, int materials = 1, float repeats = 1f, float along = 0f)
    {
        const float Half = 300f;

        List<WorldVertex> vertices = [];

        for (int material = 0; material < materials; material++)
        {
            float top = Half - (material * 2f * Half / materials);
            float bottom = top - (2f * Half / materials);

            WorldVertex Corner(float x, float z) => new(
                x, 0f, z, (repeats * (1.5f + (x / (2f * Half)))) + along, repeats * (1.5f - (z / (2f * Half))), 0f, 0f, 0f)
            {
                NormalY = -1f,
                TangentX = 1f,
                TangentW = 1f,
            };

            vertices.AddRange([Corner(-Half, bottom), Corner(Half, bottom), Corner(Half, top), Corner(-Half, bottom), Corner(Half, top), Corner(-Half, top)]);
        }

        target.Clear(0.4f, 0.4f, 0.4f);
        target.DrawModelPose(
            vertices,
            [.. Enumerable.Range(0, materials).Select(static material => new WorldBatch(material, material * 6, 6))],
            new FreeCamera { Origin = (0f, -Half, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix(),
            [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f],
            assets,
            light: null,
            bothSides: true);
    }
}
