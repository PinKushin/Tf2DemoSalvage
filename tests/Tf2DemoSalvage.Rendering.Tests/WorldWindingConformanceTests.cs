using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Scene.ProjectedShadows;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// The world's triangles run clockwise seen from the side their surface faces, which `MATERIAL_CULLMODE_CCW`
/// (`imaterialsystem.h:180`), the engine's default, keeps (B1208). One wound the other way is a hole in the map: B41's terrain was.
/// </summary>
public sealed class WorldWindingConformanceTests
{
    [TestCase("cp_process_final")]
    [TestCase("koth_overcast_final")]
    [TestCase("pl_upward")]
    [Category(SdkReference.TestCategories.MutationHeavy)]
    public void Build_ARealMap_WindsEveryTriangleTheWayItsSurfaceFaces(string map)
    {
        MapLevel level = MapLevel.Read(MapCache.Bytes(map), NullLogger.Instance);
        MapWorld world = MapWorldBuilder.Build(level.Terrain, level.Surfaces, level.Materials, LightmapAtlas.Pack([]), null);
        Dictionary<SurfaceCategory, (int Right, int Wrong)> counts = [];
        int slivers = 0;

        foreach (WorldFaceSpan span in world.FaceSpans)
        {
            // The face's own plane, whichever side of its node it lies on (`PlaneBack`): the compiled normals side with it on both kinds (B687).
            Vector3 plane = new(span.Plane.X, span.Plane.Y, span.Plane.Z);

            for (int at = span.FirstVertex; at + 2 < span.FirstVertex + span.VertexCount; at += 3)
            {
                // Terrain folds away from its base, so it goes by the normals it is lit with.
                Vector3 facing = span.Category == SurfaceCategory.Terrain ? Normal(world.Vertices[at]) + Normal(world.Vertices[at + 1]) + Normal(world.Vertices[at + 2]) : plane;
                Vector3 a = Corner(world.Vertices[at]);
                Vector3 b = Corner(world.Vertices[at + 1]);
                Vector3 c = Corner(world.Vertices[at + 2]);
                float longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                float side = Vector3.Dot(Vector3.Cross(b - a, c - a), facing);

                // A sliver, less than a quarter of a unit high, says nothing: vbsp puts corners on straight edges and rounds them.
                if (MathF.Abs(side) < longest / 4f)
                {
                    slivers++;
                    continue;
                }

                (int right, int wrong) = counts.GetValueOrDefault(span.Category);
                counts[span.Category] = side < 0f ? (right + 1, wrong) : (right, wrong + 1);
            }
        }

        foreach ((SurfaceCategory category, (int right, int wrong)) in counts)
        {
            TestContext.Out.WriteLine($"WINDING {map} {category}: {right} clockwise, {wrong} not");
        }

        TestContext.Out.WriteLine($"WINDING {map}: {slivers} slivers passed over");

        counts[SurfaceCategory.Brush].Right.ShouldBeGreaterThan(1000);
        counts[SurfaceCategory.Terrain].Right.ShouldBeGreaterThan(1000);
        counts.Where(static count => count.Key != SurfaceCategory.Terrain).ShouldAllBe(static count => count.Value.Wrong == 0);

        // A bent grid folded over itself has some of its triangles turned, in the map's own data: 130 of 33,856 on koth_overcast_final.
        counts[SurfaceCategory.Terrain].Wrong.ShouldBeLessThan(counts[SurfaceCategory.Terrain].Right / 200);
        slivers.ShouldBeLessThan(world.Vertices.Count / 3 / 5);
    }

    /// <remarks>
    /// The picture itself: a wall before the camera shows its front and not its back, and a `$nocull` one shows both
    /// (`MATERIAL_VAR_NOCULL`, `imaterial.h:369`).
    /// </remarks>
    [Test]
    [Category(SdkReference.TestCategories.MutationHeavy)]
    public void DrawWorld_AWallSeenFromBehind_ShowsOnlyIfItsMaterialIsNoCull()
    {
        using OffscreenTarget? target = OffscreenTarget.TryCreate(64, 64);

        if (target is null || MapCache.TryLoad("cp_process_f12", maximumTextureSize: 256) is not { } assets)
        {
            Assert.Ignore("no Direct3D, or the map or the game is not installed");
            return;
        }

        int oneSided = Index(assets, noCull: false);
        int twoSided = Index(assets, noCull: true);

        Shows(target, assets, oneSided, fromBehind: false).ShouldBeTrue();
        Shows(target, assets, oneSided, fromBehind: true).ShouldBeFalse();
        Shows(target, assets, twoSided, fromBehind: false).ShouldBeTrue();
        Shows(target, assets, twoSided, fromBehind: true).ShouldBeTrue();
    }

    /// <summary>The first plain opaque material that is, or is not, `$nocull`.</summary>
    private static int Index(MapAssets assets, bool noCull)
    {
        for (int index = 0; index < assets.Textures.Count; index++)
        {
            if (assets.Textures[index] is { IsErrorTexture: false } texture && texture.IsNoCull == noCull &&
                ShadowReceivers.MaterialBits(texture with { IsNoCull = false }) == SurfaceShadowBits.None)
            {
                return index;
            }
        }

        throw new InvalidOperationException($"the map has no opaque material with $nocull {noCull}");
    }

    /// <summary>Whether a wall over the whole picture shows in its middle.</summary>
    private static bool Shows(OffscreenTarget target, MapAssets assets, int material, bool fromBehind)
    {
        // Clockwise on the screen, y up: the front.
        List<WorldVertex> wall = [At(-1f, -1f), At(1f, 1f), At(1f, -1f), At(-1f, -1f), At(-1f, 1f), At(1f, 1f)];

        if (fromBehind)
        {
            wall.Reverse();
        }

        target.Clear(1f, 0f, 1f);
        (int, int, int) clear = target.PixelAt(32, 32);
        target.DrawWorld(wall, [new WorldBatch(material, 0, wall.Count)], [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f], assets);

        return target.PixelAt(32, 32) != clear;

        static WorldVertex At(float x, float y) => new(x, y, 0.9f, x, y, 0f, 0f, 0f);
    }

    private static Vector3 Corner(WorldVertex vertex) => new(vertex.X, vertex.Y, vertex.Depth);

    private static Vector3 Normal(WorldVertex vertex) => new(vertex.NormalX, vertex.NormalY, vertex.NormalZ);
}
