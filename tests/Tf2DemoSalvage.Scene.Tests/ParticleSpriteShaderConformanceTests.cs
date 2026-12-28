using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A particle's material of the <c>Sprite</c> shader (B1202): blended by its `$spriterendermode` (`sprite_dx9.cpp:227-441`), in gamma space
/// unless it clears `$nosrgb` (`:63-67`), and in the additive modes times its `$color` and `$alpha` (`:334`).
/// </summary>
public sealed class ParticleSpriteShaderConformanceTests
{
    [TestCase("", SpriteBlend.Opaque, SpriteDepth.TestAndWrite)]
    [TestCase("\"$spriterendermode\" 1", SpriteBlend.Translucent, SpriteDepth.TestNoWrite)]
    [TestCase("\"$spriterendermode\" 4 \"$additive\" 1", SpriteBlend.Translucent, SpriteDepth.TestNoWrite)]
    [TestCase("\"$spriterendermode\" 3", SpriteBlend.Additive, SpriteDepth.Off)]
    [TestCase("\"$spriterendermode\" 5", SpriteBlend.Additive, SpriteDepth.TestNoWrite)]
    [TestCase("\"$spriterendermode\" 7", SpriteBlend.Additive, SpriteDepth.TestNoWrite)]
    [TestCase("\"$spriterendermode\" 8", SpriteBlend.Translucent, SpriteDepth.TestNoWrite)]
    public void Of_ASpriteMaterial_BlendsByItsRenderMode(string stated, SpriteBlend blend, SpriteDepth depth)
    {
        ParticleMaterial material = Of($$"""
            "Sprite" { "$basetexture" "a" {{stated}} }
            """);

        (material.Blend, material.Depth, material.GammaSpace).ShouldBe((blend, depth, true));
    }

    /// <summary>The control: any other shader blends as its caller read it, in linear light.</summary>
    [Test]
    public void Of_AnotherShader_KeepsItsOwnBlend()
    {
        ParticleMaterial material = Of("\"SpriteCard\" { \"$basetexture\" \"a\" \"$spriterendermode\" 5 }");

        (material.Blend, material.Depth, material.GammaSpace, material.Constant).ShouldBe((SpriteBlend.Translucent, SpriteDepth.TestNoWrite, false, null));
    }

    [Test]
    public void Of_ASpriteMaterialThatClearsNoSrgb_IsLinear() =>
        Of("\"Sprite\" { \"$spriterendermode\" 5 \"$nosrgb\" 0 }").GammaSpace.ShouldBeFalse();

    [TestCase(5, 0.25f, 0.5f)]
    [TestCase(4, 0.5f, 1f)]
    public void ToShader_ASpriteMaterialsColor_CountsInTheAdditiveModesAlone(int mode, float red, float alpha)
    {
        List<DetailSpriteVertex> corners = [default(DetailSpriteVertex) with { Red = 0.5f, Alpha = 1f }];

        Of($$"""
            "Sprite" { "$spriterendermode" {{mode}} "$color" "[.5 1 1]" "$alpha" ".5" }
            """).ToShader(corners);

        (corners[0].Red, corners[0].Alpha).ShouldBe((red, alpha));
    }

    private static ParticleMaterial Of(string vmt) =>
        ParticleMaterial.Of(VmtMaterial.Parse(Encoding.ASCII.GetBytes(vmt)), sheet: null, [], SpriteBlend.Translucent);
}
