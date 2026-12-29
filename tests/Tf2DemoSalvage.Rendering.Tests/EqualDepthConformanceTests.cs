using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// What is drawn where something lies already, at the very same depth, shows (B1221): `DepthFunc( SHADER_DEPTHFUNC_NEAREROREQUAL )` is every material's default
/// (<see cref="DefaultDepth"/>).
/// </summary>
public sealed class EqualDepthConformanceTests
{
    [Test]
    public void DrawWorld_TwoFacesInOnePlace_ShowsTheLaterOne()
    {
        MapAssets assets = MapAssets.ForMaterials([ModulateToneMapConformanceTests.Grey(200), ModulateToneMapConformanceTests.Grey(40)], ["UnlitGeneric", "UnlitGeneric"], [null, null]);
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(64, 64), "no Direct3D on this machine");
        float[] above = new FreeCamera { Origin = (0f, 0f, 200f), Angles = (89f, 0f, 0f), Aspect = 1f }.ToMatrix();

        int Red(params WorldBatch[] batches)
        {
            target.Clear(0f, 0f, 0f);
            target.DrawWorld(Floor, batches, above, assets);
            return target.PixelAt(32, 32).Red;
        }

        int dark = Red(new WorldBatch(1, 0, Floor.Count));

        Red(new WorldBatch(0, 0, Floor.Count)).ShouldNotBe(dark, "the control: the two are told apart");
        Red(new WorldBatch(0, 0, Floor.Count), new WorldBatch(1, 0, Floor.Count)).ShouldBe(dark);
    }

    /// <remarks>
    /// The `Water` shader draws its surface twice: what is seen through it, then its `$envmap` over that by `( 1 - cos )^5` (`water.cpp:534-584`, `watercheap_ps2x.fxc:105-122`).
    /// The cube is red all round, the fog black and nothing lies under the water, so any red is the second draw. (Water that names no `$fogcolor` is red by itself.)
    /// </remarks>
    [Test]
    public void DrawWaterWorld_WaterWithACubemapSeenFlat_ShowsTheCubeOverWhatIsUnderIt()
    {
        (int r, int g, _) = FlatWater(255);

        (r - g).ShouldBeGreaterThan(60, "red over what is seen through the water, which has no color of its own");
    }

    /// <remarks>
    /// **Without HDR the reflection is blended as stored** (`water.cpp:414-453`; B1223). The middle of the picture meets the water at 6 degrees, so ( 1 - sin 6 )^5 = 0.576 of the
    /// cube's 128 over black: 74. With HDR the same 128 is light, 0.502, and 0.289 of it is stored as 146.
    /// </remarks>
    [TestCase(HdrType.None, 74)]
    [TestCase(HdrType.IntegerHdr, 146)]
    public void DrawWaterWorld_WaterWithACubemap_BlendsItAsStoredOnlyWithoutHdr(HdrType hdr, int red) => FlatWater(128, hdr).R.ShouldBeInRange(red - 3, red + 3);

    private static (int R, int G, int B) FlatWater(byte cube, HdrType hdr = HdrType.None)
    {
        MapTexture red = new(1, 1, 1, 1, TextureImage.Rgba(new byte[] { cube, 0, 0, 255 }), IsTransparent: false);
        MapWater water = MapWater.From(
            VmtMaterial.Parse(Encoding.UTF8.GetBytes("\"Water\"\n{\n\"$abovewater\" 1\n\"$fogcolor\" \"{0 0 0}\"\n\"$refracttexture\" \"_rt_WaterRefraction\"\n\"$cheapwaterstartdistance\" 8000\n\"$cheapwaterenddistance\" 9000\n}")),
            [new MapTexture(1, 1, 1, 1, TextureImage.Rgba(new byte[] { 128, 128, 255, 255 }), IsTransparent: false)]);
        MapAssets assets = MapAssets.ForMaterials(
            [ModulateToneMapConformanceTests.Grey(200)],
            ["Water"],
            [water],
            cubemaps: [new MapCubemap([red, red, red, red, red, red], new MapEnvmapShading())]);
        using OffscreenTarget target = Skip.Unless(OffscreenTarget.TryCreate(64, 64), "no Direct3D on this machine");
        WaterRenderInfo info = new(CheapWater: false, Refract: true, Reflect: false, ReflectEntities: false, DrawWaterSurface: true, OpaqueWater: true);

        target.Clear(0f, 0f, 0f);
        (int expensive, int cheap, _) = target.DrawWaterWorld(
            Floor,
            [new WorldBatch(0, 0, Floor.Count)],
            new FreeCamera { Origin = (-300f, 0f, 32f), Angles = (6f, 0f, 0f), Aspect = 1f },
            assets,
            new WaterDraw(WaterViews.Plan(info, new WaterFrame(false, false, 0f, false), ViewClears.Depth), 0, 0f, [], [], null, null),
            hdr);

        (int r, int g, int b) = target.PixelAt(32, 32);
        TestContext.Out.WriteLine($"WATER, CUBE OVER: {r} {g} {b}; expensive {expensive}, cheap {cheap}");

        (expensive, cheap).ShouldBe((1, 1), "the control: both draws ran");

        return (r, g, b);
    }

    private static IReadOnlyList<WorldVertex> Floor { get; } =
    [
        new(-4000f, -4000f, 0f, 0f, 0f, 0f, 0f, 1f),
        new(4000f, 4000f, 0f, 1f, 1f, 0f, 0f, 1f),
        new(4000f, -4000f, 0f, 1f, 0f, 0f, 0f, 1f),
        new(-4000f, -4000f, 0f, 0f, 0f, 0f, 0f, 1f),
        new(-4000f, 4000f, 0f, 0f, 1f, 0f, 0f, 1f),
        new(4000f, 4000f, 0f, 1f, 1f, 0f, 0f, 1f),
    ];
}
