using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

using Silk.NET.Direct3D11;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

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
    /// <remarks>The lightmap, the cube, the frame copies and water targets, the shadow atlas, the glint, and our own grids.</remarks>
    private static readonly string[] Shared =
    [
        "devMap", "envMap", "eyeGlint", "lightMap", "lowResMap", "luxelMap", "reflectMap", "refractFrameCopy", "refractMap", "shadowAtlas",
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
        Dictionary<string, uint> textures = Registers(source, @"Texture2D\s+(\w+)\s*:\s*register\(t(\d+)\)");
        Dictionary<string, uint> samplers = Registers(source, @"SamplerState\s+(\w+)\s*:\s*register\(s(\d+)\)");
        (string Texture, string Sampler)[] reads =
        [
            .. Regex.Matches(source, @"\b(\w+)\.Sample\w*\(\s*(\w+)").Select(static read => (read.Groups[1].Value, read.Groups[2].Value)).Distinct(),
        ];

        reads.Where(read => samplers[read.Sampler] < 4).Select(static read => read.Texture).Distinct().Order(StringComparer.Ordinal).ShouldBe(Shared);

        (string Texture, string Sampler)[] own = [.. reads.Where(read => samplers[read.Sampler] >= 4)];

        own.Length.ShouldBe(16);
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

    /// <summary>`TexWrap` and `TexMinFilter`'s answers, by flag; `NOMIP` and `POINTSAMPLE` read the top level alone.</summary>
    [TestCase(0u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Anisotropic, true)]
    [TestCase(0x4u, TextureAddressMode.Clamp, TextureAddressMode.Wrap, Filter.Anisotropic, true)]
    [TestCase(0x8u, TextureAddressMode.Wrap, TextureAddressMode.Clamp, Filter.Anisotropic, true)]
    [TestCase(0x2000000Cu, TextureAddressMode.Border, TextureAddressMode.Border, Filter.Anisotropic, true)]
    [TestCase(0x100u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.MinMagMipLinear, false)]
    [TestCase(0x101u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.MinMagMipPoint, false)]
    [TestCase(0x12u, TextureAddressMode.Wrap, TextureAddressMode.Wrap, Filter.Anisotropic, true)]
    public void Description_OfATexturesFlags_IsTheEnginesSampler(
        uint flags, TextureAddressMode across, TextureAddressMode down, Filter filter, bool mips)
    {
        SamplerDesc description = TextureSamplers.Description(flags);

        (description.AddressU, description.AddressV, description.Filter, description.MaxLOD > 0f).ShouldBe((across, down, filter, mips));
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
    private static void DrawModel(OffscreenTarget target, MapAssets assets, int materials = 1)
    {
        const float Half = 300f;

        List<WorldVertex> vertices = [];

        for (int material = 0; material < materials; material++)
        {
            float top = Half - (material * 2f * Half / materials);
            float bottom = top - (2f * Half / materials);

            WorldVertex Corner(float x, float z) => new(x, 0f, z, 1.5f + (x / (2f * Half)), 1.5f - (z / (2f * Half)), 0f, 0f, 0f)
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
