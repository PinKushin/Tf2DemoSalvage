using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// <c>SpriteCard</c>'s <c>DEPTHBLEND</c> (B1081): a particle fades where it comes near what is behind it.
/// </summary>
/// <remarks>
/// *Read from published source* (`spritecard.cpp:36-60`, `:109-122`; `common_ps_fxc.h:769-816`; `viewrender.cpp:4511-4529`):
/// <code>
/// $depthblend is on where a material does not state it; $depthblendscale is 50
/// scene  = the frame buffer's alpha as the main view's opaques left it, min( z / range, 1 ) in 8 bits
/// sprite = z / range
/// alpha *= saturate( max( smoothstep( 0.75, 1, scene ), abs( scene - sprite ) * range / scale ) )
/// </code>
/// *Disassembled* (shaderapidx9.dll of 2026-12-16): the range is 192, or 8192 under float HDR (`0x18001ffaf`), and the constant is the range over the
/// scale (`0x180021c50`). So a particle is whole 50 units before a wall, and nothing fades where the scene is more than 192 from the near plane.
/// </remarks>
public sealed class SoftParticleConformanceTests
{
    private static readonly MapAssets Black = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(0)], ["LightmappedGeneric"]);

    [TestCase("\"SpriteCard\" { }", 50f)]
    [TestCase("\"SpriteCard\" { \"$depthblend\" \"0\" }", 0f)]
    [TestCase("\"SpriteCard\" { \"$DEPTHBLEND\" \"1\" \"$depthblendscale\" \"10\" }", 10f)]
    [TestCase("\"UnlitGeneric\" { }", 0f)]
    [TestCase("\"UnlitGeneric\" { \"$depthblend\" \"1\" }", 50f)]
    [TestCase("\"ParticleSphere\" { }", 50f)]
    [TestCase("\"ParticleSphere\" { \"$depthblend\" \"0\" }", 0f)]
    [TestCase("\"Sprite\" { }", 0f)]
    public void FeatherOf_AMaterial_IsTheScaleItFadesOver(string vmt, float expected) =>
        ParticleMaterial.Of(VmtMaterial.Parse(Encoding.UTF8.GetBytes(vmt)), null, [], SpriteBlend.Translucent).Adds.Feather.ShouldBe(expected);

    /// <remarks>
    /// A card at one distance before a wall at another, both square to the camera. The control is the same card with its fade off. The last three:
    /// past three quarters of the range the fade is let go, the scene at 170 by <c>smoothstep( 0.75, 1, 163 / 192 )</c>, and at 220 altogether.
    /// An <c>UnlitGeneric</c>'s goes by the wall alone, 27 away: 20 past the near plane, less the 7 it takes for its own depth, wherever the card is.
    /// </remarks>
    [TestCase(27f, 20f, 50f, 0.26f, true)]
    [TestCase(27f, 10f, 50f, 0.26f, true)]
    [TestCase(100f, 95f, 50f, 0.1f)]
    [TestCase(100f, 90f, 50f, 0.2f)]
    [TestCase(100f, 75f, 50f, 0.5f)]
    [TestCase(100f, 45f, 50f, 1f)]
    [TestCase(100f, 95f, 10f, 0.5f)]
    [TestCase(170f, 160f, 50f, 0.346f)]
    [TestCase(220f, 219f, 50f, 1f)]
    public void DrawSprites_ACardBeforeAWall_FadesByTheDistance(float wall, float card, float feather, float expected, bool unlit = false)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(32, 32);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = MapCache.Effects();
        ParticleMaterial glow = assets.SpriteMaterials["sprites/light_glow03.vmt"].Material with { Blend = SpriteBlend.Additive, GammaSpace = false };
        target.DepthToAlpha = true;

        float whole = Light(glow);
        whole.ShouldBeGreaterThan(0.001f, "the control: the card must draw at all");

        (Light(glow with { Adds = new SpriteAdds(0f) { Feather = feather, FeathersBySceneAlone = unlit } }) / whole).ShouldBe(expected, 0.04f);

        float Light(ParticleMaterial material)
        {
            return CardBefore(target, wall, new ParticleBatch(Quad(card, 0.05f), material));
        }
    }

    /// <remarks>
    /// Half way to the wall the vertex alpha is halved before either share is weighed by it (`spritecard_ps2x.fxc:147-186`). `$addbasetexture2` adds
    /// 3 of the second image, by the alpha once: ( 0.5 + 0.5 · 3 ) of 4. `$addself` adds 3 of what is premultiplied already, by the alpha again:
    /// ( 0.5 + 0.25 · 3 ) of 4.
    /// </remarks>
    [TestCase(3f, 0f, 0.3125f)]
    [TestCase(0f, 3f, 0.5f)]
    public void DrawSprites_ACardThatAddsToItself_FadesWithAllItAdds(float self, float second, float expected)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(32, 32);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapAssets assets = MapCache.Effects();
        ParticleMaterial glow = assets.SpriteMaterials["sprites/light_glow03.vmt"].Material with { Blend = SpriteBlend.AddOver, GammaSpace = false };
        target.DepthToAlpha = true;

        float whole = Light(0f);

        whole.ShouldBeGreaterThan(0.001f, "the control");
        (Light(50f) / whole).ShouldBe(expected, 0.04f);

        float Light(float feather)
        {
            return CardBefore(
                target, 100f, new ParticleBatch(Quad(75f, 0.02f), glow with { Adds = new SpriteAdds(self, second) { Feather = feather } }));
        }
    }

    /// <remarks>
    /// A rope's vertex shader hands over no place on the screen, `o.vScreenPos = float4(0,0,0,0)` (`splinecard_vsxx.fxc:62`): its own depth is 0 and it looks
    /// at 0 / 0, which is taken here for the first texel (a guess, B1081), so 5 units before a wall 100 away it is whole, where a card has a tenth; and before a wall 27 away, 20 past the near plane, it has
    /// 20 of 50 wherever it is.
    /// </remarks>
    [TestCase(100f, 95f, 1f)]
    [TestCase(27f, 20f, 0.4f)]
    [TestCase(27f, 10f, 0.4f)]
    public void DrawSprites_ARopeBeforeAWall_FadesByTheSceneAlone(float wall, float rope, float expected)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(32, 32);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        ParticleMaterial glow = MapCache.Effects().SpriteMaterials["sprites/light_glow03.vmt"].Material with { Blend = SpriteBlend.Additive, GammaSpace = false };

        target.DepthToAlpha = true;
        (Light(50f) / Light(0f)).ShouldBe(expected, 0.04f);

        float Light(float feather) => CardBefore(
            target,
            wall,
            new ParticleBatch(
                Quad(rope, 0.05f).ConvertAll(static corner => corner with { Blend = DetailSpriteVertex.Spline }),
                glow with { Adds = new SpriteAdds(0f) { Feather = feather } }));
    }

    /// <summary>The light of a card over a black wall of the map, whose depth the wall's own draw leaves (B781).</summary>
    private static float CardBefore(OffscreenTarget target, float wall, ParticleBatch card)
    {
        target.Clear(0f, 0f, 0f);
        target.DrawWorld(
            SceneDepthInAlphaConformanceTests.Wall(wall), [new WorldBatch(0, 0, 6)], SceneDepthInAlphaConformanceTests.Camera, Black);
        target.DrawSprites(card, SceneDepthInAlphaConformanceTests.Camera);

        float stored = target.PixelAt(16, 16).Red / 255f;

        return stored <= 0.04045f ? stored / 12.92f : MathF.Pow((stored + 0.055f) / 1.055f, 2.4f);
    }

    /// <summary>A square card across the whole picture, so far from the camera.</summary>
    internal static List<DetailSpriteVertex> Quad(float distance, float light)
    {
        return
        [
            Corner(-1f, -1f, 0f, 1f), Corner(1f, 1f, 1f, 0f), Corner(1f, -1f, 1f, 1f),
            Corner(-1f, -1f, 0f, 1f), Corner(-1f, 1f, 0f, 0f), Corner(1f, 1f, 1f, 0f),
        ];

        DetailSpriteVertex Corner(float x, float y, float u, float v) =>
            new(x * distance, y * distance, distance, u, v, light, light, light, 1f, u, v, 0f, u, v);
    }
}
