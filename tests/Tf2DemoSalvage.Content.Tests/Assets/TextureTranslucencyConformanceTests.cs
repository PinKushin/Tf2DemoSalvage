using System;
using System.Buffers.Binary;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// <c>EvaluateBlendRequirements</c> with the texture in hand (`docs/findings/17-translucency.md`): <c>$translucent</c>
/// blends only over a texture whose flags say it has alpha (B713).
/// </summary>
public sealed class TextureTranslucencyConformanceTests
{
    private static VmtMaterial Material(string body) =>
        VmtMaterial.Parse(Encoding.UTF8.GetBytes("\"LightmappedGeneric\"\n{\n" + body + "\n}"));

    /// <remarks>
    /// <c>ITexture::IsTranslucent</c> is <c>( flags &amp; 0x3000 ) != 0</c> (`materialsystem.dll` <c>0x18003acd0</c>, read in
    /// disassembly): <c>ONEBITALPHA</c> or <c>EIGHTBITALPHA</c> (`vtf.h:49-50`), and no other bit.
    /// </remarks>
    [TestCase(0x1000u, true)]
    [TestCase(0x2000u, true)]
    [TestCase(0x0u, false)]
    [TestCase(0x4000u, false)]
    public void HasAlpha_AFlagsWord_IsTheTwoAlphaBits(uint flags, bool expected)
    {
        byte[] file = VtfFixture.Build(VtfFormat.Rgba8888, 2, 2, 1, new byte[16]);

        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(20), flags);

        VtfTexture.Read(file).HasAlpha.ShouldBe(expected);
    }

    /// <remarks>
    /// **The routes** (`stdshader_dx9.dll` <c>0x180063420</c>, read in disassembly): `$translucent` needs the texture's
    /// alpha, and none of `$selfillum`, `$basealphaenvmapmask`, `$opaquetexture`; `$alphatest` cancels only that clause, so
    /// `$alpha` below 1 and `$vertexalpha` still blend an alpha-tested material.
    /// </remarks>
    [TestCase("\"$translucent\" 1", true, true)]
    [TestCase("\"$translucent\" 1", false, false)]
    [TestCase("\"$alpha\" 0.5", false, true)]
    [TestCase("\"$vertexalpha\" 1", false, true)]
    [TestCase("\"$translucent\" 1\n\"$alphatest\" 1", true, false)]
    [TestCase("\"$alpha\" 0.5\n\"$alphatest\" 1", false, true)]
    [TestCase("\"$vertexalpha\" 1\n\"$alphatest\" 1", false, true)]
    [TestCase("\"$translucent\" 1\n\"$selfillum\" 1", true, false)]
    [TestCase("\"$translucent\" 1\n\"$basealphaenvmapmask\" 1", true, false)]
    [TestCase("\"$translucent\" 1\n\"$opaquetexture\" 1", true, false)]
    [TestCase("", true, false)]
    public void IsTranslucentOver_ARouteAndATexture_BlendsOnlyByTheEnginesRule(string body, bool textureHasAlpha, bool expected)
    {
        Material(body).IsTranslucentOver(textureHasAlpha).ShouldBe(expected);
    }

    /// <remarks>
    /// The two routes of `DrawVertexLitGeneric_DX9_Internal` alone (`vertexlitgeneric_dx9_helper.cpp:423-443`): a detail whose
    /// mode writes alpha is asked too, `$alphatest` or not, and a base whose alpha masks a tint is not asked, but for
    /// UnlitGeneric, which never passes that parameter on. The skin shader (`$phong` with a bump map) blends by the base whatever
    /// it masks (`skin_dx9_helper.cpp:344`), and the lightmapped one asks neither.
    /// </remarks>
    [TestCase("UnlitGeneric", "\"$translucent\" 1\n\"$detail\" d\n\"$detailblendmode\" 8", false, true)]
    [TestCase("UnlitGeneric", "\"$alphatest\" 1\n\"$detail\" d\n\"$detailblendmode\" 3", true, true)]
    [TestCase("UnlitGeneric", "\"$detail\" d\n\"$detailblendmode\" 8", false, false)]
    [TestCase("UnlitGeneric", "\"$translucent\" 1\n\"$detail\" d\n\"$detailblendmode\" 1", false, false)]
    [TestCase("LightmappedGeneric", "\"$translucent\" 1\n\"$detail\" d\n\"$detailblendmode\" 8", false, false)]
    [TestCase("UnlitGeneric", "\"$translucent\" 1\n\"$detail\" d\n\"$detailblendmode\" 8\n\"$treesway\" 1", false, true)]
    [TestCase("VertexLitGeneric", "\"$translucent\" 1\n\"$detail\" d\n\"$detailblendmode\" 8\n\"$treesway\" 1", false, false)]
    [TestCase("VertexLitGeneric", "\"$translucent\" 1\n\"$detail\" d\n\"$detailblendmode\" 8", false, true)]
    [TestCase("UnlitGeneric", "\"$translucent\" 1\n\"$blendtintbybasealpha\" 1", true, true)]
    [TestCase("VertexLitGeneric", "\"$translucent\" 1\n\"$blendtintbybasealpha\" 1", true, false)]
    [TestCase("VertexLitGeneric", "\"$translucent\" 1\n\"$blendtintbybasealpha\" 1\n\"$phong\" 1\n\"$bumpmap\" b", true, true)]
    public void IsTranslucentOver_ADetailOrATint_IsTheGenericModelShadersAlone(string shader, string body, bool baseHasAlpha, bool expected)
    {
        VmtMaterial material = VmtMaterial.Parse(System.Text.Encoding.ASCII.GetBytes($"\"{shader}\"\n{{\n\"$basetexture\" t\n{body}\n}}"));

        material.IsTranslucentOver(baseHasAlpha, detailHasAlpha: material.TranslucencyDetail is not null).ShouldBe(expected);
    }
}
