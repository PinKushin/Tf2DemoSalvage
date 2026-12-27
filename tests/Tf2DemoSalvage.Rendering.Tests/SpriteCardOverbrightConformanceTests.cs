using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// <c>SpriteCard</c>'s <c>$overbrightfactor</c> (B523): the texel is multiplied by it before the vertex colour.
/// </summary>
/// <remarks>
/// *Read from published source.* `spritecard.cpp:81` declares <c>OVERBRIGHTFACTOR</c>, `:110` sets it to 1.0 when the
/// material states none (<c>INIT_FLOAT_PARM</c>, which does assign — unlike a bare <c>SHADER_PARAM</c> default string),
/// `:438-439` hands it to the pixel shader as <c>g_Parameters.y</c>, and `spritecard_ps2x.fxc:143-144` is
///
/// <code>
/// // Overbright
/// blended_rgb.rgb *= fOverbrightFactor;
/// </code>
///
/// before <c>blended_rgb *= i.argbcolor</c> (`:188`). *Read from the shipped data:* <c>effects/medicbeam_curl</c>, the
/// medigun beam's body, states <c>"srgb?$overbrightfactor" 3</c>, and 191 shipped materials state one. This viewer read
/// none of them, so every one drew at a third, a fifth or a fifteenth of its light — found as the heal beam's glow on
/// its patient, strong in TF2 and all but absent here.
/// </remarks>
public sealed class SpriteCardOverbrightConformanceTests
{
    /// <remarks>
    /// The controls are the two ways to one: a SpriteCard material stating nothing, and the same number under a shader
    /// that has no such parameter. An unparsable value is the unset one.
    /// </remarks>
    [TestCase("SpriteCard", "3", 3f)]
    [TestCase("Spritecard", "1.5", 1.5f)]
    [TestCase("spritecard", null, 1f)]
    [TestCase("SpriteCard", "bright", 1f)]
    [TestCase("UnlitGeneric", "3", 1f)]
    [TestCase(null, "3", 1f)]
    public void OverbrightOf_AShaderAndItsStatedFactor_IsSpriteCardsFactorOrOne(string? shader, string? stated, float expected)
    {
        ParticleMaterial.OverbrightOf(shader, stated).ShouldBe(expected);
    }

    /// <remarks>
    /// **The picture**: one additive quad of a dim colour over black, drawn by the real sprite pass with the factor at
    /// one and at three. The stored value rises as three times the light does — and a pass that ignored the factor
    /// draws the two the same.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawSprites_AMaterialWithAnOverbrightOfThree_AddsThreeTimesTheLight()
    {
        const int Size = 32;

        using OffscreenTarget? target = OffscreenTarget.TryCreate(Size, Size);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = MapCache.Effects();
        // A shipped glow's sheet, taken off the Sprite shader's gamma path: only the texture is borrowed.
        ParticleMaterial glow = assets.SpriteMaterials["sprites/light_glow03.vmt"].Material with
        {
            Blend = SpriteBlend.Additive,
            GammaSpace = false,
        };

        float once = Light(target, assets, glow);
        float thrice = Light(target, assets, glow with { Overbright = 3f });

        once.ShouldBeGreaterThan(0.001f, "the control: the quad must draw at all");
        (thrice / once).ShouldBe(3f, 0.25f);
    }

    [TestCase("\"SpriteCard\" { \"$addself\" \"0.5\" \"$ADDBASETEXTURE2\" \"2.5\" }", 0.5f, 2.5f)]
    [TestCase("\"SpriteCard\" { }", 0f, 0f)]
    [TestCase("\"UnlitGeneric\" { \"$addself\" \"0.5\" \"$addbasetexture2\" \"2.5\" }", 0f, 0f)]
    public void SpriteAddsOf_AMaterial_IsWhatASpriteCardStates(string vmt, float self, float second) =>
        (ParticleMaterial.Of(VmtMaterial.Parse(System.Text.Encoding.UTF8.GetBytes(vmt)), null, [], SpriteBlend.AddOver).Adds with { Feather = 0f })
            .ShouldBe(new SpriteAdds(self, second));

    /// <remarks>
    /// `spritecard_ps2x.fxc:157-178` with `$addbasetexture2` (B1023): `rgb = tex · overbright · a + overbright · weight · vertex alpha · second
    /// image`, by the color; here both images are one. At 0.5 the light is half as much again, all of it once over at an overbright of 2, and at a
    /// vertex alpha of a half it is half. `$addself` beside it is passed over.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawSprites_AMaterialThatAddsItsSecondImage_AddsItsShare()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(32, 32);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = MapCache.Effects();
        ParticleMaterial glow = assets.SpriteMaterials["sprites/light_glow03.vmt"].Material with { Blend = SpriteBlend.AddOver, GammaSpace = false };
        float barely = Light(target, assets, glow with { Adds = new SpriteAdds(0.0001f) });

        (Light(target, assets, glow with { Adds = new SpriteAdds(3f, 0.5f) }) / barely).ShouldBe(1.5f, 0.15f);
        (Light(target, assets, glow with { Adds = new SpriteAdds(3f, 0.5f), Overbright = 2f }) / barely).ShouldBe(3f, 0.3f);
        (Light(target, assets, glow with { Adds = new SpriteAdds(3f, 0.5f) }, alpha: 0.5f) / barely).ShouldBe(0.75f, 0.08f);
        (Light(target, assets, glow with { Adds = new SpriteAdds(3f, 0.5f) }, elsewhere: true) / barely).ShouldBe(1f, 0.1f, "the second image's own corner is dark");
    }

    /// <remarks>
    /// `spritecard_ps2x.fxc:182-186` with `$addself` (B1023): `rgb = tex · overbright · a · ( 1 + overbright · addself · vertex alpha ) ·
    /// color`, `a` the texel's alpha by the vertex's. So at a weight of 0.5 the light is half as much again, twice over at an overbright of 2
    /// (2 × 2 against 1 × 1.5), and a vertex at half alpha gives half of 1.25. Blended as premultiplied without the shader's own multiply, the
    /// flame drew at full light however faint its particles were.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawSprites_AMaterialThatAddsItself_IsPremultipliedAndAddsItsShare()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(32, 32);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = MapCache.Effects();
        ParticleMaterial glow = assets.SpriteMaterials["sprites/light_glow03.vmt"].Material with { Blend = SpriteBlend.AddOver, GammaSpace = false };

        float barely = Light(target, assets, glow with { Adds = new SpriteAdds(0.0001f) });

        barely.ShouldBeGreaterThan(0.001f, "the control: the quad must draw at all");
        (Light(target, assets, glow with { Adds = new SpriteAdds(0.5f) }) / barely).ShouldBe(1.5f, 0.15f);
        (Light(target, assets, glow with { Adds = new SpriteAdds(0.5f), Overbright = 2f }) / barely).ShouldBe(4f, 0.4f);
        (Light(target, assets, glow with { Adds = new SpriteAdds(0.5f) }, alpha: 0.5f) / barely).ShouldBe(0.625f, 0.08f);
    }

    /// <remarks>B1023: the flame's own materials state `$addself`, and the load has to carry it to the draw. The control: a rocket's trail states none.</remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ParticleMaterials_AFlames_CarryWhatTheyAdd()
    {
        IReadOnlyDictionary<string, ParticleMaterial> loaded = MapCache.Effects().ParticleMaterials;

        loaded.Values.ShouldContain(static material => material.Adds.Self > 0f && material.Blend == SpriteBlend.AddOver);
        loaded.Values.ShouldContain(static material => !(material.Adds.Self > 0f) && !(material.Adds.Second > 0f) && material.Sheet != null);
    }

    /// <remarks>
    /// B1023: an airblast's rings are `effects/conc_warp`, a `Refract`, which has no texture of its own to draw: only the frame it warps. Loaded
    /// as a sheet it drew nothing.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ParticleMaterials_ARefractingOne_WarpsTheFrame()
    {
        ParticleMaterial rings = MapCache.Effects().ParticleMaterials.Single(
            static pair => pair.Key.Contains("conc_warp", System.StringComparison.OrdinalIgnoreCase)).Value;

        rings.Refract.ShouldNotBeNull();
        rings.Sheet.ShouldNotBeNull("its normal map");

        // And drawn over a glow it moves the glow's light about.
        using OffscreenTarget? target = OffscreenTarget.TryCreate(32, 32);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = MapCache.Effects();
        ParticleBatch glow = new(Quad(1f, 1f), assets.SpriteMaterials["sprites/light_glow03.vmt"].Material);
        StripPicture.Draw(target, Identity, assets, [glow]);
        int[] plain = Reds(target);
        StripPicture.Draw(target, Identity, assets, [glow, new ParticleBatch(Quad(1f, 1f), rings)]);
        int[] warped = Reds(target);

        plain.Max().ShouldBeGreaterThan(50, "the control: there is a glow to bend");
        plain.Zip(warped, static (was, now) => System.Math.Abs(was - now)).Max().ShouldBeGreaterThan(20);

        static int[] Reds(OffscreenTarget target) =>
            [.. target.Pixels().Select(static pixel => pixel.Red)];
    }

    /// <summary>The centre pixel's red as linear light, after one dim quad is added to black.</summary>
    private static float Light(OffscreenTarget target, MapAssets assets, ParticleMaterial material, float alpha = 1f, bool elsewhere = false)
    {
        StripPicture.Draw(target, Identity, assets, [new ParticleBatch(Quad(0.05f, alpha, elsewhere), material)]);

        // The target stores sRGB; the light is what the blend added.
        float stored = target.PixelAt(16, 16).Red / 255f;

        return stored <= 0.04045f ? stored / 12.92f : System.MathF.Pow((stored + 0.055f) / 1.055f, 2.4f);
    }

    /// <summary>A quad over the whole target, its second image its first or, elsewhere, one corner of it.</summary>
    private static List<DetailSpriteVertex> Quad(float light, float alpha, bool elsewhere = false)
    {
        return
        [
            Corner(-1f, -1f, 0f, 1f), Corner(1f, 1f, 1f, 0f), Corner(1f, -1f, 1f, 1f),
            Corner(-1f, -1f, 0f, 1f), Corner(-1f, 1f, 0f, 0f), Corner(1f, 1f, 1f, 0f),
        ];

        DetailSpriteVertex Corner(float x, float y, float u, float v) =>
            new(x, y, 0.5f, u, v, light, light, light, alpha, u, v, 0f, elsewhere ? 0.01f : u, elsewhere ? 0.01f : v);
    }

    private static float[] Identity =>
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        0f, 0f, 0f, 1f,
    ];
}
