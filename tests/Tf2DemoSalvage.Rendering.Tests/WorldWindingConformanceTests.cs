using System;
using System.Collections.Generic;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Bsp;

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

        foreach (WorldFaceSpan span in world.FaceSpans)
        {
            // The face's own plane, whichever side of its node it lies on (`PlaneBack`): the compiled normals side with it on both kinds (B687).
            Vector3 facing = new(span.Plane.X, span.Plane.Y, span.Plane.Z);

            for (int at = span.FirstVertex; at + 2 < span.FirstVertex + span.VertexCount; at += 3)
            {
                Vector3 a = Corner(world.Vertices[at]);
                Vector3 b = Corner(world.Vertices[at + 1]);
                Vector3 c = Corner(world.Vertices[at + 2]);
                float longest = MathF.Max(Vector3.Distance(a, b), MathF.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                float side = Vector3.Dot(Vector3.Cross(b - a, c - a), facing);

                // A sliver, less than a quarter of a unit high (vbsp puts corners on straight edges and rounds them), or a piece of terrain that
                // stands at right angles to its base, says nothing. The 41 brush ones koth_overcast_final has over an eighth are such.
                if (MathF.Abs(side) < longest / 4f)
                {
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

        counts[SurfaceCategory.Brush].Right.ShouldBeGreaterThan(1000);
        counts[SurfaceCategory.Brush].Wrong.ShouldBe(0);
        counts[SurfaceCategory.Terrain].Right.ShouldBeGreaterThan(1000);

        // Terrain may fold back over its own base; not one in a hundred triangles does.
        counts[SurfaceCategory.Terrain].Wrong.ShouldBeLessThan(counts[SurfaceCategory.Terrain].Right / 100);
    }

    private static Vector3 Corner(WorldVertex vertex) => new(vertex.X, vertex.Y, vertex.Depth);
}
