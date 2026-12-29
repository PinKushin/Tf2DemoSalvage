using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// What a draw leaves in the target's alpha (B781): in the main view and its 3D sky an opaque one its depth, in a refraction view the height fog's
/// factor, and nothing where it blends or is alpha-tested.
/// </summary>
/// <remarks>
/// *Read from published source*:
/// <code>
/// EnableAlphaWrites( bFullyOpaque )                       vertexlitgeneric_dx9_helper.cpp:449, :918; lightmappedgeneric_dx9_helper.cpp:612
/// DrawEqualDepthToDestAlpha()                             lightmappedgeneric_dx9_helper.cpp:1001-1009, an alpha-tested surface of the map
/// DepthToDestAlpha( z ) = z * OO_DESTALPHA_DEPTH_RANGE    common_ps_fxc.h:335-342
/// INT_RENDERPARM_WRITE_DEPTH_TO_DESTALPHA                 viewrender.cpp:893, VIEW_MAIN and VIEW_3DSKY alone
/// </code>
/// *Disassembled* (shaderapidx9.dll of 2026-12-16): the range is 192 (`0x18001ffaf`), and a shader that says nothing of alpha does not write it
/// (`SetDefaultState`, `0x18002e770`).
/// </remarks>
public sealed class SceneDepthInAlphaConformanceTests
{
    private const float Near = 7f, Far = 10000f;

    /// <summary>What the target is cleared to, and so what a draw that writes no alpha leaves; not one, which every texel here has.</summary>
    private const int Kept = 51;

    /// <summary>100 units away, clip z is 93.07 of 192: 123.6 of 255.</summary>
    private const int DepthOf100 = 124;

    private static readonly float[] Identity = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f];

    /// <summary>What a surface is made of here.</summary>
    public enum Made
    {
        /// <summary>Opaque.</summary>
        Solid,

        /// <summary><c>$alphatest</c>.</summary>
        AlphaTested,

        /// <summary><c>$translucent</c>.</summary>
        Translucent,

        /// <summary><c>$additive</c>, `BT_ADD`: <c>bFullyOpaque</c> too, and what it writes is added like its light.</summary>
        Additive,

        /// <summary><c>$additive</c> and <c>$translucent</c>, `BT_BLENDADD`.</summary>
        TranslucentAdditive,

        /// <summary><c>$additive</c> and <c>$alphatest</c>.</summary>
        AlphaTestedAdditive,

        /// <summary><c>$nofog</c>, opaque.</summary>
        Unfogged,
    }

    [TestCase("LightmappedGeneric", Made.Solid, DepthOf100)]
    [TestCase("LightmappedGeneric", Made.AlphaTested, DepthOf100)]
    [TestCase("WorldVertexTransition", Made.AlphaTested, DepthOf100)]
    [TestCase("UnlitGeneric", Made.AlphaTested, Kept)]
    [TestCase("LightmappedGeneric", Made.Translucent, Kept)]
    [TestCase("LightmappedGeneric", Made.Additive, Kept + DepthOf100)]
    [TestCase("LightmappedGeneric", Made.TranslucentAdditive, Kept)]
    public void DrawWorld_InTheMainView_LeavesDepthWhereTheShaderDoes(string shader, Made made, int expected) =>
        World(shader, made, depth: true, fog: null).ShouldBeInRange(expected - 1, expected + 1);

    [TestCase("VertexLitGeneric", Made.Solid, 1f, DepthOf100)]
    [TestCase("VertexLitGeneric", Made.AlphaTested, 1f, Kept)]
    [TestCase("VertexLitGeneric", Made.Translucent, 1f, Kept)]
    [TestCase("VertexLitGeneric", Made.Additive, 1f, Kept + DepthOf100)]
    [TestCase("VertexLitGeneric", Made.AlphaTestedAdditive, 1f, Kept)]
    [TestCase("VertexLitGeneric", Made.Additive, 0.5f, Kept)]
    [TestCase("VertexLitGeneric", Made.Solid, 0.5f, Kept)]
    [TestCase("LightmappedGeneric", Made.AlphaTested, 1f, DepthOf100)]
    public void DrawModel_InTheMainView_LeavesDepthWhereTheShaderDoes(string shader, Made made, float alpha, int expected)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        target.DepthToAlpha = true;
        target.Clear(0f, 0f, 0f, Kept / 255f);
        target.DrawModelPose(Wall(100f), [new WorldBatch(0, 0, 6)], Camera, Identity, Assets(shader, made), alpha: alpha);

        target.PixelAt(8, 8).Red.ShouldBeGreaterThan(0, "the control: it draws");
        target.AlphaAt(8, 8).ShouldBeInRange(expected - 1, expected + 1);
    }

    /// <remarks>
    /// Half the way to the surface is under the water and the fog is whole at four times the surface's clip z: an eighth, 32. The alpha-tested one
    /// is not drawn a second time here (`ShouldWriteDepthToDestAlpha` is false, `BaseVSShader.cpp:2241`). One with no fog writes its factor all the
    /// same, which is none (`shaderapidx9.dll` `0x180022dc0`, B1233).
    /// </remarks>
    [TestCase(Made.Unfogged, 0)]
    [TestCase(Made.Solid, 32)]
    [TestCase(Made.AlphaTested, Kept)]
    [TestCase(Made.Translucent, Kept)]
    [TestCase(Made.Additive, Kept + 32)]
    public void DrawWorld_InARefractionView_LeavesTheFogsFactorWhereOpaque(Made made, int expected) =>
        World("LightmappedGeneric", made, depth: false, fog: new VolumeFog(HeightFog: true, FogZ: 50f, Color: (1f, 1f, 1f), Start: 0f, End: 4f * 93.07f, 1f))
            .ShouldBeInRange(expected - 1, expected + 1);

    /// <remarks>
    /// Under a height fog, without and with depth asked beside it, as only the water's intersection view does: the world's shader keeps the fog's factor
    /// (`lightmappedgeneric_ps2_3_x.h:570`), the generic one writes its depth over it (`vertexlit_and_unlit_generic_ps2x.fxc:502-504`), and
    /// `UnlitTwoTexture` never has it (`unlittwotexture_ps2x.fxc:73`), so its texel's one stands.
    /// </remarks>
    [TestCase("LightmappedGeneric", false, 32)]
    [TestCase("LightmappedGeneric", true, 32)]
    [TestCase("VertexLitGeneric", false, 32)]
    [TestCase("VertexLitGeneric", true, DepthOf100)]
    [TestCase("UnlitTwoTexture", false, 255)]
    [TestCase("UnlitTwoTexture", true, DepthOf100)]
    public void DrawWorld_UnderAHeightFog_LeavesWhatItsShaderPutsFirst(string shader, bool depth, int expected) =>
        World(shader, Made.Solid, depth, new VolumeFog(HeightFog: true, FogZ: 50f, Color: (1f, 1f, 1f), Start: 0f, End: 4f * 93.07f, 1f))
            .ShouldBeInRange(expected - 1, expected + 1);

    /// <remarks>
    /// An alpha-tested face that keeps alpha, a water face the view's flags leave out (`DF_RENDER_WATER`), then an opaque one before both: what the first
    /// was drawn with ends with it, whatever the water did not draw.
    /// </remarks>
    [Test]
    public void DrawWorld_AnOpaqueFaceAfterWaterNotDrawn_LeavesItsDepth()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return;
        }

        MapTexture grey = ModulateToneMapConformanceTests.Grey(200);
        MapAssets assets = MapAssets.ForMaterials(
            [grey with { IsTransparent = true }, null, grey],
            ["UnlitGeneric", "Water", "LightmappedGeneric"],
            [null, BrushEntityWaterConformanceTests.PlainWaterMaterial(), null]);

        target.DepthToAlpha = true;
        target.DrawWorld([.. Wall(180f), .. Wall(140f), .. Wall(100f)], [new WorldBatch(0, 0, 6), new WorldBatch(1, 6, 6), new WorldBatch(2, 12, 6)], Camera, assets);
        target.BeginSimpleView(ViewDraws.RenderAboveWater, null);
        target.Clear(0f, 0f, 0f, Kept / 255f);
        target.RedrawWorld();

        target.AlphaAt(8, 8).ShouldBeInRange(DepthOf100 - 1, DepthOf100 + 1);
    }

    private static int World(string shader, Made made, bool depth, VolumeFog? fog)
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(16, 16);

        if (target is null)
        {
            Assert.Ignore("no Direct3D on this machine");
            return 0;
        }

        target.DepthToAlpha = depth;
        target.Clear(0f, 0f, 0f, Kept / 255f);
        target.DrawWorld(Wall(100f), [new WorldBatch(0, 0, 6)], Camera, Assets(shader, made), heightFog: fog);

        target.PixelAt(8, 8).Red.ShouldBeGreaterThan(0, "the control: it draws");
        return target.AlphaAt(8, 8);
    }

    private static MapAssets Assets(string shader, Made made) => MapAssets.ForMaterials(
        [
            ModulateToneMapConformanceTests.Grey(
                200,
                additive: made is Made.Additive or Made.TranslucentAdditive or Made.AlphaTestedAdditive,
                translucent: made is Made.Translucent or Made.TranslucentAdditive) with
            {
                IsTransparent = made is Made.AlphaTested or Made.AlphaTestedAdditive, IsNoFog = made is Made.Unfogged,
            },
        ],
        [shader]);

    /// <summary>A white-lit wall across the whole picture, so far from the camera.</summary>
    internal static List<WorldVertex> Wall(float distance)
    {
        return
        [
            Corner(-1f, -1f), Corner(1f, 1f), Corner(1f, -1f),
            Corner(-1f, -1f), Corner(-1f, 1f), Corner(1f, 1f),
        ];

        WorldVertex Corner(float x, float y) => new(x * distance, y * distance, distance, 0.5f, 0.5f, 0f, 0f, 0f, 1f, 1f, 1f);
    }

    /// <summary>At the origin looking along z, a right angle wide.</summary>
    internal static float[] Camera =>
    [
        1f, 0f, 0f, 0f,
        0f, 1f, 0f, 0f,
        0f, 0f, Far / (Far - Near), 1f,
        0f, 0f, -Near * Far / (Far - Near), 0f,
    ];
}
