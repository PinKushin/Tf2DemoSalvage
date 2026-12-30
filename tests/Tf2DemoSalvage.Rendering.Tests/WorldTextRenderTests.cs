using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// A `point_worldtext`'s material through the sprite shader (B1201): `$distancealpha`, `vertexlit_and_unlit_generic_ps2x.fxc:281-329`, before the corner's
/// color. The sheet's alpha is how far a texel is inside the letter; the edge is at a half.
/// </summary>
public sealed class WorldTextRenderTests
{
    private const int Size = 32;

    private const string Plain = "$vertexcolor 1\n$vertexalpha 1\n$translucent 1\n$distancealpha 1";

    /// <summary>`editor/worldtext_1`'s outline and shadow, the shadow without its offset.</summary>
    private const string Outlined = Plain +
        "\n$outline 1\n$outlinecolor \"[0 0 0]\"\n$outlinestart0 0.3\n$outlinestart1 0.49\n$outlineend0 0.49\n$outlineend1 0.73\n$outlinealpha 1" +
        "\n$glow 1\n$glowcolor \"[0 0 0]\"\n$glowalpha 0.45\n$glowstart 0.03\n$glowend 0.5\n$glowx 0\n$glowy 0";

    /// <summary>
    /// Red over white. Inside the letter it is the text's red and outside nothing; the outlined one is all but black at its edge, 128, where 0.007 of the
    /// red is left, and beside it, at 120, its shadow takes 0.45 · smoothstep( 0.03, 0.5, 0.47 ) = 0.445 of the white's light.
    /// </summary>
    [TestCase(Plain, 250, 255, 255, 0)]
    [TestCase(Plain, 120, 255, 255, 255)]
    [TestCase(Outlined, 250, 255, 255, 0)]
    [TestCase(Outlined, 128, 255, 20, 0)]
    [TestCase(Outlined, 120, 255, 197, 197)]
    [TestCase(Outlined, 5, 255, 255, 255)]
    [TestCase(Plain, 250, 128, 255, 188)]
    public void DrawSprites_ALettersTexel_IsTheTextOrItsOutlineOrItsShadow(string states, int inside, int alpha, int red, int green)
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        StripPicture.Draw(target, Identity, MapCache.Effects(), [Letter(states, (byte)inside, alpha / 255f)], background: 1f);

        target.PixelAt(Size / 2, Size / 2).Red.ShouldBeInRange(red - 3, red + 3);
        target.PixelAt(Size / 2, Size / 2).Green.ShouldBeInRange(green - 3, green + 3);
    }

    /// <summary>The next batch, of a material without, is its texture's alpha again: the shape is not left behind.</summary>
    [Test]
    public void DrawSprites_ASpriteAfterALetter_IsNoLetter()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        ParticleBatch letter = Letter(Plain, 0, 1f), sprite = Letter("$vertexcolor 1\n$vertexalpha 1\n$translucent 1", 128, 1f);

        StripPicture.Draw(target, Identity, MapCache.Effects(), [letter, sprite], background: 1f);

        target.PixelAt(Size / 2, Size / 2).Green.ShouldBeInRange(185, 191);
    }

    /// <summary>A red quad over the whole target, of one white texel with this alpha.</summary>
    private static ParticleBatch Letter(string states, byte inside, float alpha)
    {
        MapTexture sheet = new(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 255, 255, 255, inside }), IsTransparent: true);
        VmtMaterial vmt = VmtMaterial.Parse(Encoding.UTF8.GetBytes("\"UnlitGeneric\"\n{\n" + states + "\n}"));
        List<DetailSpriteVertex> corners =
        [
            Corner(-1f, -1f), Corner(1f, 1f), Corner(1f, -1f),
            Corner(-1f, -1f), Corner(-1f, 1f), Corner(1f, 1f),
        ];

        return new ParticleBatch(corners, ParticleMaterial.Of(vmt, sheet, [], SpriteBlend.Translucent));

        DetailSpriteVertex Corner(float x, float y) => new(x, y, 0.5f, 0.5f, 0.5f, 1f, 0f, 0f, alpha, 0.5f, 0.5f, 0f);
    }

    private static readonly float[] Identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];
}
