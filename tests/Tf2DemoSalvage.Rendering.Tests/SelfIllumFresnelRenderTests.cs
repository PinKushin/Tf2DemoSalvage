using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// `$selfillumfresnel` (B991), the proxies that drive it on an übercharged player and a resist's bubble, the proxy outputs B904
/// names, and how a cube of eight bits is read (B993), each drawn on a real device under a black light.
/// </summary>
/// <remarks>
/// <code>
/// // skin_ps20b.fxc:331-343, with skin_dx9_helper.cpp:755-768's constants
/// fresnel = pow( saturate( dot( vertexNormal, eyeDir ) ), exp ) * ( 1 - min / max ) + min / max;
/// diffuse = max( 0, lerp( diffuse, tint * albedo * max, baseColor.a * saturate( fresnel ) ) );
/// </code>
/// **Synthetic** (D38): a white base of alpha 1 facing the eye at a chosen angle, so the light is a number the formula gives, and the
/// target stores its sRGB byte.
/// </remarks>
public sealed class SelfIllumFresnelRenderTests
{
    private const string NoProxy = "";

    /// <summary>Facing the eye, then with a cosine of a half, whose square is a quarter.</summary>
    [TestCase(0f, 1f, 2f, 1f, 1f)]
    [TestCase(0f, 1f, 2f, 0.5f, 0.25f)]
    [TestCase(0.5f, 1f, 1f, 0.5f, 0.75f)]
    [TestCase(0f, 0.5f, 1f, 1f, 0.5f)]
    public void DrawModelPose_AGlowByAngle_IsTheFormulas(float min, float max, float exponent, float cosine, float light) =>
        Glow((min, max, exponent), (1f, 1f, 1f), cosine, NoProxy, null).ShouldBeByteOf(light);

    /// <summary>A tint below zero takes light away and stops at none: the bubble's clear middle.</summary>
    [Test]
    public void DrawModelPose_ATintBelowZero_IsBlack() =>
        Glow((0f, 1f, 1f), (-1f, -1f, -1f), 1f, NoProxy, null).ShouldBeByteOf(0f);

    /// <summary>
    /// The shader with neither a bump map nor a warp has no such combo, so its glow is the whole alpha's; a warp takes the bump shader,
    /// which has it without a detail.
    /// </summary>
    [TestCase(false, 1f)]
    [TestCase(true, 0.25f)]
    public void DrawModelPose_OffTheSkinShader_IsByAngleOnlyInTheBumpShader(bool warped, float light) =>
        Glow((0f, 1f, 2f), (1f, 1f, 1f), 0.5f, NoProxy, null, skin: false, warped: warped).ShouldBeByteOf(light);

    /// <summary>The skin shader adds a self-lit detail (`$detailblendmode 5`, 6 for flames) to a glow; the generic one adds it first and the glow covers it.</summary>
    [TestCase(true, 0.75f)]
    [TestCase(false, 0.5f)]
    public void DrawModelPose_AnAdditiveDetailOverAGlow_ShowsOnlyInTheSkinShader(bool skin, float light)
    {
        MapDetail flames = new(Flat(255, null), (1f, 1f), 0.25f, 5, (1f, 1f, 1f));
        MapAssets assets = MapAssets.ForMaterials(
            [Flat(255, (0.5f, 0.5f, 0.5f)) with { IsSkinShader = skin }], ["VertexLitGeneric"], details: [flames]);

        new Stored(Draw(assets, 1f, null)).ShouldBeByteOf(light);
    }

    /// <summary>What the bubble's proxy writes reaches the tint; with nobody's value it is 1.</summary>
    [Test]
    public void DrawModelPose_TheShieldsFalloff_IsItsResult()
    {
        const string Proxy = "\"ShieldFalloff\" { \"resultVar\" \"$selfillumtint\" }";

        Glow((0f, 1f, 1f), (0f, 0f, 0f), 1f, Proxy, new ConditionProxies(ShieldFalloff: 0.25f)).ShouldBeByteOf(0.25f);
        Glow((0f, 1f, 1f), (0f, 0f, 0f), 1f, Proxy, null).ShouldBeByteOf(1f);
    }

    /// <summary>The übercharge skins' chain: `InvulnLevel`, `LessOrEqual`, a `Sine` whose bounds are variables, and `Equals` into one component.</summary>
    [TestCase(1f, 0.5f)]
    [TestCase(0f, 0.25f)]
    public void DrawModelPose_TheUberchargesChain_SetsTheGlowsMaximum(float level, float light)
    {
        const string Proxies = """
            "InvulnLevel" { "resultVar" "$invulnlevel" }
            "LessOrEqual" { "srcVar1" "$invulnlevel" "srcVar2" "$half" "lessEqualVar" "$fading" "greaterVar" "$full" "resultVar" "$output" }
            "Sine" { "resultVar" "$invulnfmax" "sineperiod" ".3" "sinemin" "$output" "sinemax" "$output" }
            "Equals" { "srcVar1" "$invulnfmax" "resultVar" "$selfillumfresnelminmaxexp[1]" }
            """;

        Glow((0f, 1f, 1f), (1f, 1f, 1f), 1f, Proxies, new ConditionProxies(InvulnLevel: level)).ShouldBeByteOf(light);
    }

    /// <summary>
    /// A cube of eight bits: through the sRGB curve with HDR off, 16 times the texel in integer HDR, and `$envmaptint` a proxy wrote times that.
    /// </summary>
    [TestCase(HdrType.None, 128, false, 128)]
    [TestCase(HdrType.IntegerHdr, 8, false, 188)]
    [TestCase(HdrType.IntegerHdr, 8, true, 137)]
    public void DrawModelPose_AnEightBitCube_IsReadForTheHdrType(HdrType hdr, int texel, bool tinted, int stored)
    {
        MapTexture face = Flat((byte)texel, null);
        MapEnvmapShading shading = new((1f, 1f, 1f), 0f, 1f, MaskedByBaseAlpha: false, 1f, MaskedByNormalMapAlpha: false);
        string proxy = tinted ? "\"Equals\" { \"srcVar1\" \"$half\" \"resultVar\" \"$envmaptint\" }" : NoProxy;

        ((double)Draw(
            MapAssets.ForMaterials(
                [Flat(0, null) with { IsSkinShader = true }],
                ["VertexLitGeneric"],
                hdr: hdr,
                cubemaps: [new MapCubemap([.. Enumerable.Repeat(face, 6)], shading)],
                proxies: [Proxies(proxy)],
                variables: [Declared()]),
            1f,
            null)).ShouldBe(stored, 2d);
    }

    [TestCase(false, HdrType.IntegerHdr, 0f)]
    [TestCase(true, HdrType.None, 1f)]
    [TestCase(true, HdrType.IntegerHdr, 2f)]
    [TestCase(true, HdrType.FloatHdr, 0f)]
    public void CubeReading_ACube_IsByItsFormatAndTheHdrType(bool isByte, HdrType hdr, float reading) =>
        WorldRenderer.CubeReading(isByte, hdr).ShouldBe(reading);

    private static Stored Glow(
        (float Min, float Max, float Exponent) range,
        (float Red, float Green, float Blue) tint,
        float cosine,
        string proxies,
        ConditionProxies? conditions,
        bool skin = true,
        bool warped = false)
    {
        MapTexture surface = Flat(255, tint) with { IsSkinShader = skin, SelfIllumFresnel = range };
        MapAssets assets = MapAssets.ForMaterials(
            [surface],
            ["VertexLitGeneric"],
            lightWarps: warped ? [Flat(128, null)] : null,
            proxies: [Proxies(proxies)],
            variables: [Declared()]);

        return new Stored(Draw(assets, cosine, conditions));
    }

    private static Dictionary<string, (float Red, float Green, float Blue)> Declared() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["$invulnlevel"] = (0f, 0f, 0f),
        ["$half"] = (0.5f, 0.5f, 0.5f),
        ["$fading"] = (0.25f, 0.25f, 0.25f),
        ["$full"] = (0.5f, 0.5f, 0.5f),
        ["$output"] = (1f, 1f, 1f),
        ["$invulnfmax"] = (1f, 1f, 1f),
        ["$selfillumfresnelminmaxexp"] = (0f, 1f, 1f),
    };

    private static IReadOnlyList<MaterialProxy> Proxies(string text) =>
        VmtMaterial.Parse(Encoding.UTF8.GetBytes($$"""
            "VertexLitGeneric" { "Proxies" { {{text}} } }
            """)).Proxies;

    private static MapTexture Flat(byte texel, (float Red, float Green, float Blue)? glow) =>
        new(4, 4, 4, 4, TextureImage.Rgba((byte[])[.. Enumerable.Range(0, 16).SelectMany(_ => new[] { texel, texel, texel, byte.MaxValue })]), IsTransparent: false, SelfIllum: glow)
        {
            ColourFactor = (1f, 1f, 1f),
        };

    /// <summary>The red byte at the middle of a wall ahead of the eye whose normal has this cosine with the way to it.</summary>
    private static int Draw(MapAssets assets, float cosine, ConditionProxies? conditions)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64); // Pixel 32 is the exact middle: a pixel's center is its corner, as in D3D9 (`PixelCentre`).

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return 0;
        }

        WorldVertex Corner(float x, float z) => new(x, 0f, z, 0f, 0f, 0f, 0f, 0f)
        {
            NormalX = MathF.Sqrt(1f - (cosine * cosine)),
            NormalY = -cosine,
            NormalZ = 0f,
        };

        List<WorldVertex> vertices = [Corner(-64f, -64f), Corner(64f, -64f), Corner(64f, 64f), Corner(-64f, -64f), Corner(64f, 64f), Corner(-64f, 64f)];
        float[] identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];
        float[] camera = new FreeCamera { Origin = (0f, -300f, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix();
        (float, float, float) black = (0f, 0f, 0f);

        target.Clear(0f, 0f, 0f);
        target.DrawModelPose(
            vertices,
            [new WorldBatch(0, 0, vertices.Count)],
            camera,
            identity,
            assets,
            light: new AmbientCube(black, black, black, black, black, black),
            bothSides: true,
            conditions: conditions);

        return target.PixelAt(32, 32).Red;
    }

    private readonly record struct Stored(int Byte)
    {
        /// <summary>Within one count of the sRGB byte of a light, the target's rounding.</summary>
        public void ShouldBeByteOf(float light)
        {
            double curve = light <= 0.0031308f ? light * 12.92d : (1.055d * Math.Pow(light, 1d / 2.4d)) - 0.055d;

            ((double)Byte).ShouldBe(curve * 255d, 1d);
        }
    }
}
