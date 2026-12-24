using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Tests.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What a material resolves to when a texture it names does not load, or it names none (B713, B714): through the
/// production <c>Resolve</c>, over a hand-built pakfile and no game.
/// </summary>
public sealed class MaterialFallbackConformanceTests
{
    private static MapTexture? Resolve(string vmt, byte[]? vtf = null)
    {
        Dictionary<string, byte[]> files = new() { ["materials/test/surface.vmt"] = Encoding.UTF8.GetBytes(vmt) };

        if (vtf is not null)
        {
            files["materials/test/colour.vtf"] = vtf;
        }

        return MapAssets.ResolveVguiMaterial(
            NullLogger.Instance, "test/surface", PakFile.Read(Zip(files)), GameArchives.Open(null), 0);
    }

    private static byte[] Vtf(uint flags)
    {
        byte[] file = VtfFixture.Build(VtfFormat.Rgba8888, 2, 2, 1, new byte[16]);

        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(20), flags);

        return file;
    }

    internal static byte[] Zip(Dictionary<string, byte[]> files)
    {
        using MemoryStream stream = new();

        using (ZipArchive archive = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, byte[] bytes) in files)
            {
                using Stream entry = archive.CreateEntry(path).Open();
                entry.Write(bytes);
            }
        }

        return stream.ToArray();
    }

    /// <remarks>
    /// hud/scope_sniper_lr.vmt's shape: `CTextureTransformProxy::OnBind` (matrixproxy.cpp:75-113) scales about the center, so
    /// ( -1, -1 ) puts texel ( u, v ) at ( 1 - u, 1 - v ). Without it all four scope quarters are the upper left one (B998).
    /// </remarks>
    [Test]
    public void ResolveVguiMaterial_ARefractWithATextureTransformProxy_CarriesTheMirroredBumpTransform()
    {
        const string Vmt = "\"Refract\" { \"$normalmap\" \"test/colour\" \"$translucent\" \"1\" \"$scaleamount\" \"[-1 -1]\" " +
            "\"Proxies\" { \"TextureTransform\" { \"scaleVar\" \"$scaleamount\" \"resultVar\" \"$bumptransform\" } } }";

        TextureTransform bump = Resolve(Vmt, Vtf(flags: 0)).ShouldNotBeNull().Vgui.ShouldNotBeNull().BumpTransform;

        bump.Apply(0.25f, 0.125f).ShouldBe((0.75f, 0.875f));
    }

    /// <remarks>
    /// `TEXTUREFLAGS_CLAMPS` 4 and `CLAMPT` 8 (vtf.h:37-38), each its own way: a texture with neither repeats, as
    /// hud/sniperscope_numbers does (B998). A base texture and a normal map come by different routes.
    /// </remarks>
    [Test]
    public void ResolveVguiMaterial_ATexturesClampFlags_AreItsWrapsAcrossAndDown(
        [Values(0u, 4u, 8u, 12u)] uint flags, [Values("\"UnlitGeneric\" { \"$basetexture\"", "\"Refract\" { \"$normalmap\"")] string material) =>
        Resolve(material + " \"test/colour\" }", Vtf(flags)).ShouldNotBeNull().Wraps.ShouldBe(((flags & 4) == 0, (flags & 8) == 0));

    /// <remarks>
    /// **A base texture that does not load is the error texture, with the material's own flags** (`FindTexture`): it is
    /// tagged so the inventories still count it missing, and since the error texture has alpha, `$translucent` blends it.
    /// </remarks>
    [Test]
    public void Resolve_ABaseTextureThatDoesNotLoad_IsTheErrorTextureUnderTheMaterialsFlags()
    {
        MapTexture texture = Resolve("\"UnlitGeneric\"\n{\n\"$basetexture\" \"test/absent\"\n\"$translucent\" 1\n}")
            .ShouldNotBeNull();

        (texture.IsErrorTexture, texture.Width, texture.IsTranslucent).ShouldBe((true, ErrorTexture.Size, true));
        texture.Image.Top.ToArray().ShouldBe(ErrorTexture.Rgba());
    }

    /// <remarks>
    /// **`$translucent` blends only over a texture whose flags carry alpha** (`EvaluateBlendRequirements`): the same VMT
    /// over a VTF with no alpha flag is opaque, and over one with <c>EIGHTBITALPHA</c> blends.
    /// </remarks>
    [TestCase(0u, false)]
    [TestCase(0x2000u, true)]
    public void Resolve_TranslucentOverAVtf_BlendsByItsAlphaFlags(uint flags, bool translucent)
    {
        MapTexture texture = Resolve("\"UnlitGeneric\"\n{\n\"$basetexture\" \"test/colour\"\n\"$translucent\" 1\n}", Vtf(flags))
            .ShouldNotBeNull();

        (texture.IsErrorTexture, texture.IsTranslucent).ShouldBe((false, translucent));
    }

    /// <remarks>
    /// **A secondary texture that does not load is the error texture too** (B714): the material still details, by the
    /// chequer, where this used to drop its `$detail` as if never named. The control is a loaded detail.
    /// </remarks>
    [Test]
    public void Resolve_ADetailTextureThatDoesNotLoad_DetailsByTheErrorTexture()
    {
        static string Material(string detail) =>
            "\"UnlitGeneric\"\n{\n\"$basetexture\" \"test/colour\"\n\"$detail\" \"test/" + detail + "\"\n}";

        MapTexture missing = Resolve(Material("absent"), Vtf(0u)).ShouldNotBeNull();
        MapTexture loaded = Resolve(Material("colour"), Vtf(0u)).ShouldNotBeNull();

        missing.Vgui.ShouldNotBeNull().Detail.ShouldNotBeNull().Texture.IsErrorTexture.ShouldBeTrue();
        loaded.Vgui.ShouldNotBeNull().Detail.ShouldNotBeNull().Texture.IsErrorTexture.ShouldBeFalse();
    }

    /// <remarks>
    /// **B62's own material: an eye names no `$basetexture`, and its slot is the iris, not the chequer.** The four keys
    /// B62 quotes from TF2's `EyeRefract` VMT, through the model path's <c>Resolve</c>: the slot the port samples its iris
    /// from (`eye_refract_helper.cpp` binds `$iris` to sampler 1, B725) is the 2 × 2 file, carrying the eye shading. The
    /// control is the same material with the iris file absent, which IS the error texture, so the instrument can see
    /// the chequer when it is there.
    /// </remarks>
    [TestCase(true, false, 2)]
    [TestCase(false, true, ErrorTexture.Size)]
    public void Resolve_AnEyeRefractWithNoBaseTexture_TakesItsIrisNotTheChequer(bool irisPresent, bool error, int width)
    {
        Dictionary<string, byte[]> files = new()
        {
            ["materials/test/eye.vmt"] = Encoding.UTF8.GetBytes(
                "\"EyeRefract\"\n{\n" +
                "\"$Iris\" \"test/colour\"\n" +
                "\"$AmbientOcclTexture\" \"test/occlusion\"\n" +
                "\"$CorneaTexture\" \"test/cornea\"\n" +
                "\"$lightwarptexture\" \"test/warp\"\n}"),
        };

        if (irisPresent)
        {
            files["materials/test/colour.vtf"] = Vtf(0u);
        }

        ResolvedMaterial resolved = MapAssets.Resolve(
            NullLogger.Instance, "test/eye", PakFile.Read(Zip(files)), GameArchives.Open(null), 0, model: true);

        MapTexture texture = resolved.Texture.ShouldNotBeNull();
        (texture.IsErrorTexture, texture.Width).ShouldBe((error, width));
        texture.Eye.ShouldNotBeNull();
    }

    /// <remarks>
    /// **A texdata name may carry `.vmt`, and the lookup must not append a second** (B62's 2026-08-29 note):
    /// `cp_fulgur` stores `water/water_well_beneath.vmt`, and TF2 draws it. The control is the same material named
    /// without the suffix.
    /// </remarks>
    [TestCase("test/surface")]
    [TestCase("test/surface.vmt")]
    [TestCase("test/surface.VMT")]
    public void Resolve_ANameCarryingItsVmtSuffix_FindsTheMaterial(string name)
    {
        Dictionary<string, byte[]> files = new()
        {
            ["materials/test/surface.vmt"] =
                Encoding.UTF8.GetBytes("\"LightmappedGeneric\"\n{\n\"$basetexture\" \"test/colour\"\n}"),
            ["materials/test/colour.vtf"] = Vtf(0u),
        };

        ResolvedMaterial resolved = MapAssets.Resolve(
            NullLogger.Instance, name, PakFile.Read(Zip(files)), GameArchives.Open(null), 0);

        MapTexture texture = resolved.Texture.ShouldNotBeNull();
        (texture.IsErrorTexture, texture.Width).ShouldBe((false, 2));
    }

    /// <remarks>
    /// **A generic shader with no `$basetexture` binds a standard texture** (`lightmappedgeneric_dx9_helper.cpp:380-391`):
    /// white, or black when the material has an envmap. One texel, not the chequer.
    /// </remarks>
    /// <remarks>
    /// "Has an envmap" is `$envmap` after `InitParams`: a lightmapped shader's literal `env_cubemap` is undefined
    /// (`lightmappedgeneric_dx9_helper.cpp:81-87`), so white; a named cubemap is black. A vertex-lit material with a bump
    /// map and an `$envmapmask` but no `$normalmapalphaenvmapmask` loses its envmap (`vertexlitgeneric_dx9_helper.cpp:204-211`),
    /// and the skin shader binds white whatever (`skin_dx9_helper.cpp:527-530`) — `$phong` with a light warp,
    /// `$basemapalphaphongmask` or a bump map (`WantsSkinShader`, `vertexlitgeneric_dx9_helper.cpp:38-59`); `$phong` alone
    /// stays on the generic helper and its black.
    /// </remarks>
    [TestCase("LightmappedGeneric", "", 255)]
    [TestCase("LightmappedGeneric", "\"$envmap\" \"env_cubemap\"", 255)]
    [TestCase("LightmappedGeneric", "\"$envmap\" \"maps/test/c0_0_0\"", 0)]
    [TestCase("VertexLitGeneric", "\"$envmap\" \"env_cubemap\"", 0)]
    [TestCase("VertexLitGeneric", "\"$envmap\" \"env_cubemap\"\n\"$phong\" 1", 0)]
    [TestCase("VertexLitGeneric", "\"$envmap\" \"env_cubemap\"\n\"$phong\" 1\n\"$basemapalphaphongmask\" 1", 255)]
    [TestCase("VertexLitGeneric", "\"$envmap\" \"env_cubemap\"\n\"$bumpmap\" \"test/b\"\n\"$envmapmask\" \"test/m\"", 255)]
    public void Resolve_AGenericMaterialWithNoBaseTexture_IsWhiteOrBlackUnderAnEnvmap(string shader, string body, int level)
    {
        MapTexture texture = Resolve($"\"{shader}\"\n{{\n" + body + "\n}").ShouldNotBeNull();

        (texture.Width, texture.IsErrorTexture).ShouldBe((1, false));
        texture.Image.Top.ToArray().ShouldBe([(byte)level, (byte)level, (byte)level, 255]);
    }
}
