using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// VertexLitGeneric's cloak pass on the shipped spy, and the screen overlay — both drawn over a frame they copy.
/// </summary>
/// <remarks>
/// **The subject is `spy_red`**, loaded through the production model path from the shipped VPKs: `$cloakPassEnabled 1`
/// and the proxies `spy_invis` then `invis`. The geometry is a quad over the whole target, so the picture is the pass.
/// </remarks>
public sealed class CloakRenderTests
{
    private const string SpyModel = "models/player/spy.mdl";
    private const int Size = 64;

    [Test]
    public void Load_TheSpysBody_ResolvesACloakPassAndBothInvisibilityProxies()
    {
        MapAssets assets = MapCache.Load(entityModels: [SpyModel]);
        int index = SpyRed(assets);

        assets.Textures[index]!.Value.Cloak.ShouldBe(new CloakPass((1f, 1f, 1f), 0.1f, 0f), "only $cloakPassEnabled is declared");
        assets.Proxies[index].Select(proxy => proxy.Name)
            .Where(name => name.Contains("invis", StringComparison.OrdinalIgnoreCase))
            .ShouldBe(["spy_invis", "invis"], "an empty proxy block is still a proxy");
    }

    /// <remarks>
    /// **Fully cloaked, a cloak-pass material draws nothing at all**: at `$cloakfactor` 1 the standard pass is skipped
    /// (past 4/9) and the cloak pass too (not strictly below 1) — which is how a cloaked enemy's hat vanishes with him.
    /// The control draws the same quad uncloaked, which paints the spy's suit. **Nearly cloaked, 0.99, the spy is the
    /// frame** within a step — but that cannot tell the cloak pass from no draw, since at 0.99 the pass reproduces its
    /// own copy; the half-cloaked test below is what sees the pass.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawModelPose_FullyAndNearlyCloakedOverAUniformFrame_IsTheFrame()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapAssets assets = MapCache.Load(entityModels: [SpyModel]);

        target.Clear(0.5f, 0.5f, 0.5f);
        (int, int, int) grey = target.PixelAt(32, 32);

        DrawQuad(target, assets, default);
        target.PixelAt(32, 32).ShouldNotBe(grey, "the control: uncloaked, the quad paints the suit");

        target.Clear(0.5f, 0.5f, 0.5f);
        DrawQuad(target, assets, new CloakBind(1f, 1f));

        target.PixelAt(32, 32).ShouldBe(grey);
        target.PixelAt(6, 57).ShouldBe(grey);

        target.Clear(0.5f, 0.5f, 0.5f);
        DrawQuad(target, assets, new CloakBind(0.99f, 0.99f));

        Near(target.PixelAt(32, 32), grey);
        Near(target.PixelAt(6, 57), grey);
    }

    /// <remarks>
    /// **Half cloaked, the frame comes back tinted by the team**: at 0.5 the standard pass is skipped, the tint strength
    /// `saturate( ( 0.5 − 0.75 ) · 4 )` is 0, so every pixel is the grey times the Fresnel dim times RED's
    /// (1, 0.5, 0.4). The dim is common to all three channels, so in linear light green over red is exactly 0.5 and blue
    /// over red 0.4 — whatever the view angle.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawModelPose_HalfCloakedRedSpy_IsTheFrameTimesTheTeamTint()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapAssets assets = MapCache.Load(entityModels: [SpyModel]);

        target.Clear(0.8f, 0.8f, 0.8f);
        DrawQuad(target, assets, new CloakBind(0.5f, 0.5f, CloakPass.TeamTint(2)));

        (int red, int green, int blue) = target.PixelAt(32, 32);

        (SrgbTarget.Decode(green) / SrgbTarget.Decode(red)).ShouldBe(0.5, 0.02);
        (SrgbTarget.Decode(blue) / SrgbTarget.Decode(red)).ShouldBe(0.4, 0.02);
    }

    /// <remarks>
    /// **The refract direction is the bump through the MESH's tangent frame** (cloak_blended_pass_ps2x.fxc:56, B508's
    /// leftover). Over a frame painted on its left half, a half-cloaked quad on one texel of `spy_red`'s normal map shifts
    /// the edge by `lerp( $refractamount, 0, 0.5 ) · (clip-space normal).x` of the target — the camera scales clip space by
    /// four so the shift is pixels, not fractions of one. N = −Z and T = +X put the texel's x straight onto clip x, so
    /// turning T to −X mirrors the shift, and no frame (w zero, one texel so no derivative either) leaves the edge put.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawModelPose_HalfCloakedOverAnEdge_ShiftsItAlongTheMeshTangent()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapAssets assets = MapCache.Load(entityModels: [SpyModel]);
        int material = SpyRed(assets);

        assets.Textures[material]!.Value.Cloak.ShouldNotBeNull();
        MapTexture map = assets.Bumps[material]!.Value.Texture;
        byte[] rgba = map.Image.ToRgba(map.Width, map.Height).ToArray();
        int texel = Enumerable.Range(0, rgba.Length / 4).MaxBy(at => Math.Abs(rgba[at * 4] - 127.5f));
        float tangentX = (rgba[texel * 4] / 255f * 2f) - 1f;
        (float U, float V) uv = (((texel % map.Width) + 0.5f) / map.Width, ((texel / map.Width) + 0.5f) / map.Height);

        float Edge((float X, float W) tangent)
        {
            target.Clear(0.8f, 0.8f, 0.8f);
            DrawQuad(target, assets, default, uv, left: true, scaled: true);
            DrawQuad(target, assets, new CloakBind(0.5f, 0.5f), uv, tangent: tangent, scaled: true);

            float Brightness(int x)
            {
                (int r, int g, int b) = target.PixelAt(x, Size / 2);
                return r + g + b;
            }

            float suit = Brightness(2);
            float frame = Brightness(Size - 3);
            float half = (suit + frame) / 2f;

            for (int x = 1; x < Size; x++)
            {
                if ((Brightness(x - 1) - half) * (Brightness(x) - half) <= 0f &&
                    Math.Abs(Brightness(x) - Brightness(x - 1)) > 0.5f)
                {
                    return x - 1 + ((half - Brightness(x - 1)) / (Brightness(x) - Brightness(x - 1))) + 0.5f;
                }
            }

            throw new InvalidOperationException("no edge in the row");
        }

        float predicted = 0.05f * 4f * tangentX * Size;
        float along = Edge((1f, 1f));
        float against = Edge((-1f, 1f));
        float none = Edge((1f, 0f));

        TestContext.Out.WriteLine(
            $"texel x {tangentX:0.###}, predicted shift {predicted:0.##} px: T +X edge {along:0.##}, T -X {against:0.##}, no frame {none:0.##}");

        none.ShouldBe(Size / 2f, 1f, "the control: no frame, no shift");
        Math.Abs(predicted).ShouldBeGreaterThan(4f, "the texel leans far enough to measure");
        (along - none).ShouldBe(-predicted, 1.5f, "the edge moves against the sampled offset");
        (against - none).ShouldBe(predicted, 1.5f, "and mirrors with the tangent");
    }

    /// <remarks>
    /// **The jarate overlay over a uniform frame keeps red and darkens blue**: Refract multiplies the copy by
    /// `$refracttint` {255 225 155}, linear, and blends by the normal map's alpha — so red, tinted by 1, is the grey
    /// whatever the alpha, and blue is the most reduced. The control is the frame without it, every channel equal.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawScreenOverlay_JarateOverAUniformFrame_KeepsRedAndDarkensBlue()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapAssets assets = MapCache.Load();

        ScreenOverlayMaterial jarate = assets.ScreenOverlays[ScreenOverlay.Urine];

        target.Clear(0.5f, 0.5f, 0.5f);
        (int red, int green, int blue) grey = target.PixelAt(32, 32);

        grey.red.ShouldBe(grey.blue, "the control: an untinted frame");

        target.DrawScreenOverlay(jarate, 0.0).ShouldBeTrue();

        (int red, int green, int blue) = target.PixelAt(32, 32);

        Math.Abs(red - grey.red).ShouldBeLessThanOrEqualTo(1, $"red {red} against {grey.red}");
        blue.ShouldBeLessThan(grey.blue);
        blue.ShouldBeLessThanOrEqualTo(green);
    }

    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawScreenOverlay_ImCookin_AddsFireAtTheEdgesAndNotInTheMiddle()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapAssets assets = MapCache.Load();
        ScreenOverlayMaterial burning = assets.ScreenOverlays[ScreenOverlay.Burning];

        assets.ScreenOverlays.Keys.ShouldBe(ScreenOverlay.All, ignoreOrder: true, "every overlay the slot can hold ships");
        target.Clear(0.2f, 0.2f, 0.2f);
        (int red, int green, int blue) before = target.PixelAt(32, 32);

        target.DrawScreenOverlay(burning, 1.0).ShouldBeTrue();

        // `effects/imcookin_2` is black in the middle, and the fire of the other is red before it is anything else (B1312).
        target.PixelAt(32, 32).ShouldBe(before);
        int[] redder = [.. Enumerable.Range(0, Size).Select(x => target.PixelAt(x, Size - 2)).Select(pixel => pixel.Red - before.red)];
        int[] bluer = [.. Enumerable.Range(0, Size).Select(x => target.PixelAt(x, Size - 2)).Select(pixel => pixel.Blue - before.blue)];
        redder.ShouldAllBe(static more => more >= 0, "it adds");
        redder.Max().ShouldBeGreaterThan(30);
        redder.Sum().ShouldBeGreaterThan(2 * bluer.Sum());
    }

    /// <summary>`UnlitTwoTexture`'s two `AnimatedTexture`s and the scroll of its first texture alone (`effects/imcookin.vmt`, B1312).</summary>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ProductAt_ImCookin_StepsAtFortyFramesAndScrollsHalfASecond()
    {
        ScreenOverlayMaterial burning = MapCache.Load().ScreenOverlays[ScreenOverlay.Burning];
        int frames = burning.Product.ShouldNotBeNull().First.Count;
        frames.ShouldBeGreaterThan(1);

        (int first, int second, TextureTransform scroll) = burning.ProductAt(0.26);

        first.ShouldBe(10 % frames);
        second.ShouldBe(0, "one frame");
        scroll.Row0.W.ShouldBe(0f, 0.0001f);
        scroll.Row1.W.ShouldBe(0.13f, 0.0001f);
    }

    /// <remarks>
    /// **The Halloween stealth overlay darkens, evenly**: `ViewDrawFade` draws `effects/stealth_overlay`, a translucent
    /// VertexLitGeneric over the all-black `effects/grey` — so each pixel is the frame × ( 1 − α ), the same factor on all
    /// three channels. The control is the frame before it.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void DrawScreenOverlay_StealthOverAUniformFrame_DarkensEveryChannelAlike()
    {
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");
        MapAssets assets = MapCache.Load();
        ScreenOverlayMaterial stealth = assets.ScreenOverlays[ScreenOverlay.Stealth];

        stealth.Refract.ShouldBeNull("as shipped, its Refract block is commented out");
        stealth.Fade.ShouldNotBeNull();

        // **Read where the texture is most opaque.** The overlay is blended by its alpha, which is zero over much of the
        // texture; the centre pixel read here until 2026-11-10 passed only because no blend state was bound on a target
        // with no map, so the black drew opaquely.
        MapTexture fade = stealth.Fade.Value;
        byte[] texels = fade.Image.ToRgba(fade.Width, fade.Height);
        int densest = 0;

        for (int texel = 0; texel < fade.Width * fade.Height; texel++)
        {
            if (texels[(texel * 4) + 3] > texels[(densest * 4) + 3])
            {
                densest = texel;
            }
        }

        int x = (int)(((densest % fade.Width) + 0.5f) / fade.Width * Size);
        int y = (int)(((densest / fade.Width) + 0.5f) / fade.Height * Size);

        target.Clear(0.8f, 0.8f, 0.8f);
        (int red, int green, int blue) grey = target.PixelAt(x, y);

        target.DrawScreenOverlay(stealth, 0.0).ShouldBeTrue();

        (int red, int green, int blue) = target.PixelAt(x, y);

        red.ShouldBeLessThan(grey.red);
        green.ShouldBe(red);
        blue.ShouldBe(red);
    }

    /// <remarks>
    /// **A map load drops the overlay textures the last map uploaded** (water review): the renderer outlives a map, and its
    /// overlay cache was keyed by name alone, so a second map's own <c>$underwateroverlay</c> under a name the first map
    /// used drew the first map's texture. Hand-built (D38): two opaque fade overlays named alike, grey 200 then grey 40, so
    /// each replaces the frame outright. The control is grey 40's pixel on a fresh target.
    /// </remarks>
    [Test]
    public void DrawScreenOverlay_SameNameAfterAMapLoad_DrawsTheNewMapsTexture()
    {
        const string Name = "effects/synthetic_overlay";
        ScreenOverlayMaterial first = new(Name, null, [], new Dictionary<string, (float, float, float)>())
        {
            Fade = ModulateToneMapConformanceTests.Grey(200),
        };
        ScreenOverlayMaterial second = first with { Fade = ModulateToneMapConformanceTests.Grey(40) };
        MapAssets map = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(120)], ["UnlitGeneric"]);
        FreeCamera camera = new() { Origin = (0f, 0f, 200f), Angles = (89f, 0f, 0f), Aspect = 1f };
        WorldVertex[] face =
        [
            new(-10f, -10f, 0f, 0f, 0f, 0f, 0f, 1f),
            new(10f, 10f, 0f, 1f, 1f, 0f, 0f, 1f),
            new(10f, -10f, 0f, 1f, 0f, 0f, 0f, 1f),
        ];

        (int, int, int) expected;

        using (OffscreenTarget control = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine"))
        {
            control.Clear(0f, 0f, 0f);
            control.DrawScreenOverlay(second, 0.0).ShouldBeTrue();
            expected = control.PixelAt(32, 32);
        }

        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(Size, Size), "no Direct3D on this machine");

        target.Clear(0f, 0f, 0f);
        target.DrawScreenOverlay(first, 0.0).ShouldBeTrue();
        (int, int, int) before = target.PixelAt(32, 32);

        // The next map: its textures replace the last map's, as Device3D.UploadWorldTextures does.
        target.DrawWorld(face, [new WorldBatch(0, 0, face.Length)], camera.ToMatrix(), map);
        target.Clear(0f, 0f, 0f);
        target.DrawScreenOverlay(second, 0.0).ShouldBeTrue();
        (int, int, int) after = target.PixelAt(32, 32);

        TestContext.Out.WriteLine($"FIRST MAP {before}; SECOND MAP {after}; SECOND ALONE {expected}");

        before.ShouldNotBe(expected, "the two overlays draw the same pixel, so the cache cannot be seen");
        after.ShouldBe(expected, "the second map drew the first map's overlay texture");
    }

    /// <remarks>
    /// **The animated overlays carry every frame of their normal map**: jarate's `water/tfwater001_normal` is an animated
    /// VTF; invulnerability's is a still one.
    /// </remarks>
    [Test]
    public void ScreenOverlays_JarateAndInvuln_LoadTheirNormalFrames()
    {
        MapAssets assets = MapCache.Load();

        assets.ScreenOverlays[ScreenOverlay.Urine].NormalFrames.Count.ShouldBeGreaterThan(1);
        assets.ScreenOverlays[ScreenOverlay.InvulnRed].NormalFrames.Count.ShouldBe(1);
    }

    /// <remarks>
    /// **Every frame is the file's own, in order** — read now from one fetch of the file rather than one per frame
    /// (2026-10-18), so the prediction is the file decoded frame by frame: the same count, and each frame's bytes.
    /// </remarks>
    [Test]
    public void ScreenOverlays_JaratesNormalFrames_AreTheFilesFramesInOrder()
    {
        // MapCache.Load() decodes at DefaultTextureSize, so the prediction decodes at the same.
        const int Decoded = MapCache.DefaultTextureSize;
        MapAssets assets = MapCache.Load(maximumTextureSize: Decoded);
        Content.Assets.VmtMaterial vmt = Content.Assets.VmtMaterial.Load(
            SharedGame.Archives.Read("materials/" + ScreenOverlay.Urine + ".vmt").ShouldNotBeNull(), SharedGame.Archives.Read);
        string normal = vmt.Value("$normalmap").ShouldNotBeNull().Replace('\\', '/');
        byte[] file = SharedGame.Archives.Read("materials/" + normal + ".vtf").ShouldNotBeNull();
        int count = Content.Assets.VtfTexture.Read(file, Decoded).FrameCount;

        System.Collections.Generic.IReadOnlyList<MapTexture> frames = assets.ScreenOverlays[ScreenOverlay.Urine].NormalFrames;

        (normal, count > 1).ShouldBe(("water/tfwater001_normal", true), "the control: jarate's normal map is the animated water one");
        frames.Count.ShouldBe(count);
        frames[0].Image.Top.ToArray().ShouldNotBe(frames[1].Image.Top.ToArray(), "frames 0 and 1 differ, so an order mistake shows");

        for (int frame = 0; frame < count; frame++)
        {
            MapTexture expected = MapTexture.Of(Content.Assets.VtfTexture.Read(file, Decoded, frame: frame));

            (frames[frame].Image.Format, frames[frame].Image.Levels.Count).ShouldBe(
                (expected.Image.Format, expected.Image.Levels.Count), $"frame {frame}'s format and mips");
            // Every level, not only the top. Measured 2026-10-18: at this size the map is widened to Rgba8888 with ONE
            // level, so there is no lower mip a frame could borrow — a mixed chain would show first as a level count.
            for (int level = 0; level < expected.Image.Levels.Count; level++)
            {
                frames[frame].Image.Levels[level].ToArray().ShouldBe(expected.Image.Levels[level].ToArray(), $"frame {frame}, mip {level}");
            }
        }
    }

    private static int SpyRed(MapAssets assets)
    {
        int index = Enumerable.Range(0, assets.Materials.Count)
            .FirstOrDefault(at => assets.Materials[at].Name.EndsWith("spy/spy_red", StringComparison.OrdinalIgnoreCase), -1);

        index.ShouldBeGreaterThanOrEqualTo(0, "the spy model names spy_red");

        return index;
    }

    /// <param name="target">Where to draw.</param>
    /// <param name="assets">The spy's materials.</param>
    /// <param name="cloak">The cloak bind.</param>
    /// <param name="texel">One texture coordinate for every corner, or null for the whole texture.</param>
    /// <param name="tangent">The corners' tangent, along X, and its sign; none by default.</param>
    /// <param name="left">Cover only the left half of the target.</param>
    /// <param name="scaled">Draw through a camera that scales clip x and y by four, the quad shrunk to match.</param>
    private static void DrawQuad(
        OffscreenTarget target,
        MapAssets assets,
        CloakBind cloak,
        (float U, float V)? texel = null,
        (float X, float W) tangent = default,
        bool left = false,
        bool scaled = false)
    {
        float extent = scaled ? 0.25f : 1f;
        float right = left ? 0f : extent;

        WorldVertex Corner(float x, float y, float u, float v) =>
            new(x, y, 0.5f, texel?.U ?? u, texel?.V ?? v, 0f, 0f, 1f)
            {
                NormalZ = -1f,
                TangentX = tangent.X,
                TangentW = tangent.W,
            };

        WorldVertex[] quad =
        [
            Corner(-extent, -extent, 0f, 1f), Corner(right, extent, 1f, 0f), Corner(right, -extent, 1f, 1f),
            Corner(-extent, -extent, 0f, 1f), Corner(-extent, extent, 0f, 0f), Corner(right, extent, 1f, 0f),
        ];

        float[] camera = scaled
            ? [4f, 0f, 0f, 0f, 0f, 4f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f]
            : Identity;

        target.DrawModelPose(
            quad, [new WorldBatch(SpyRed(assets), 0, quad.Length)], camera, Identity, assets, bothSides: true, cloak: cloak);
    }

    private static void Near((int Red, int Green, int Blue) actual, (int Red, int Green, int Blue) expected)
    {
        Math.Abs(actual.Red - expected.Red).ShouldBeLessThanOrEqualTo(1, $"red {actual} against {expected}");
        Math.Abs(actual.Green - expected.Green).ShouldBeLessThanOrEqualTo(1, $"green {actual} against {expected}");
        Math.Abs(actual.Blue - expected.Blue).ShouldBeLessThanOrEqualTo(1, $"blue {actual} against {expected}");
    }

    private static float[] Identity =>
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, 1f, 0f,
        0f, 0f, 0f, 1f,
    ];
}
