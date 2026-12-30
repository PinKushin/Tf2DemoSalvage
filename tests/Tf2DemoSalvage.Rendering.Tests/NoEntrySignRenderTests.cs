using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>A spawn door's no-entry sign (`overlays/no_entry.vmt`, B1099), drawn on a real device over a white target.</summary>
/// <remarks>
/// `vertexlit_and_unlit_generic_ps2x.fxc:296-309`: the outline's color by `smoothstep` of the base's alpha, then that alpha times
/// `smoothstep( 0.5, 0.6 )` of itself. Its proxies: `$alpha = ( 800 - min( distance, 800 ) ) / 800 * ( 2 - teammatch )`, from
/// `PlayerProximity` and `PlayerTeamMatch` (`proxyplayer.cpp:46-108`). **Synthetic** (D38): a black texture of one alpha, so what is left of
/// the white is the number the formula gives.
/// </remarks>
public sealed class NoEntrySignRenderTests
{
    private const string Vmt = """
        "UnlitGeneric"
        {
            "$basetexture" "x"
            "$translucent" 1
            $softedges 1
            $edgesoftnessstart 0.6
            $edgesoftnessend 0.5
            $outline 1
            $outlinecolor "[0.5 0.5 0.5]"
            $outlinealpha 1
            $outlinestart0 0.4
            $outlinestart1 0.52
            $outlineend0 0.8
            $outlineend1 0.92
            $distancealpha 1
            "Proxies"
            {
                "PlayerProximity" { "resultVar" "$playerdistance" "scale" 1.0 }
                "Clamp" { "srcVar1" "$playerdistance" "min" "0" "max" "$fadedistance" "resultVar" "$distanceclamped" }
                "Subtract" { "srcVar1" "$fadedistance" "srcVar2" "$distanceclamped" "resultVar" "$distanceinverted" }
                "PlayerTeamMatch" { "resultVar" "$teammatch" }
                "Subtract" { "srcVar1" "$one" "srcVar2" "$teammatch" "resultVar" "$matchinverted" }
                "Divide" { "srcVar1" "$distanceinverted" "srcVar2" "$fadedistance" "resultVar" "$endalpha" }
                "Multiply" { "srcVar1" "$endalpha" "srcVar2" "$matchinverted" "resultVar" "$alpha" }
            }
        }
        """;

    /// <summary>
    /// What is left of the white: outside the edge all; at 0.549 the outline's half gray at 0.485, so `0.5 * 0.485 + 0.515`; within the outline its
    /// color; and in the middle the sign's own black. The chain's `$alpha` is 2 here and counts as 1.
    /// </summary>
    [TestCase(102, 1f)]
    [TestCase(140, 0.7573f)]
    [TestCase(168, 0.5f)]
    [TestCase(255, 0f)]
    public void DrawModelPose_ADistanceAlpha_IsTheShadersEdge(int alpha, float light) =>
        Draw((byte)alpha, Near).ShouldBe(Stored(light), 1.5d);

    /// <summary>It fades from 400 units on, at half that range for his own team; with no local player the proxies write nothing and it rests at 0.</summary>
    [TestCase(400f, false, 0f)]
    [TestCase(600f, false, 0.5f)]
    [TestCase(600f, true, 0.75f)]
    [TestCase(900f, false, 1f)]
    public void DrawModelPose_ASignAtADistance_FadesAsItsProxiesSay(float distance, bool ownTeam, float light) =>
        Draw(255, new ConditionProxies(WatcherDistance: distance, OnWatchersTeam: ownTeam)).ShouldBe(Stored(light), 1.5d);

    private static readonly ConditionProxies Near = new(WatcherDistance: 0f);

    private static double Stored(float light) => light <= 0.0031308f ? light * 12.92d * 255d : ((1.055d * Math.Pow(light, 1d / 2.4d)) - 0.055d) * 255d;

    private static double Draw(byte alpha, ConditionProxies conditions)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return 0d;
        }

        VmtMaterial material = VmtMaterial.Parse(Encoding.UTF8.GetBytes(Vmt));
        MapTexture sign = new(
            4, 4, 4, 4, TextureImage.Rgba((byte[])[.. Enumerable.Range(0, 16).SelectMany(_ => new byte[] { 0, 0, 0, alpha })]), IsTransparent: false, IsTranslucent: true)
        {
            DistanceAlpha = VguiDistanceAlpha.Read(material.Value),
        };
        MapAssets assets = MapAssets.ForMaterials(
            [sign],
            ["UnlitGeneric"],
            proxies: [material.Proxies],
            variables:
            [
                new Dictionary<string, (float Red, float Green, float Blue)>(StringComparer.OrdinalIgnoreCase)
                {
                    ["$playerdistance"] = default, ["$distanceclamped"] = default, ["$distanceinverted"] = default, ["$teammatch"] = default,
                    ["$matchinverted"] = default, ["$endalpha"] = default, ["$one"] = (2f, 2f, 2f), ["$fadedistance"] = (800f, 800f, 800f),
                },
            ]);

        WorldVertex Corner(float x, float z) => new(x, 0f, z, 0f, 0f, 0f, 0f, 0f) { NormalY = -1f };
        List<WorldVertex> vertices = [Corner(-64f, -64f), Corner(64f, -64f), Corner(64f, 64f), Corner(-64f, -64f), Corner(64f, 64f), Corner(-64f, 64f)];
        float[] identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];

        target.Clear(1f, 1f, 1f);
        target.DrawModelPose(
            vertices,
            [new WorldBatch(0, 0, vertices.Count)],
            new FreeCamera { Origin = (0f, -300f, 0f), Angles = (0f, 90f, 0f), Aspect = 1f }.ToMatrix(),
            identity,
            assets,

            // A brush, whose proxies run in its bind; a model's draw would write `$alpha` over them (B1266).
            modelPath: "*1",
            bothSides: true,
            conditions: conditions);

        return target.PixelAt(32, 32).Red;
    }
}
