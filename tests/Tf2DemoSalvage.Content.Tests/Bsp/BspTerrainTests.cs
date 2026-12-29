using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Tests.Bsp;

/// <summary>
/// Reading a whole map's terrain against reading it one face at a time.
/// </summary>
/// <remarks>
/// **The reader exists for one reason: the per-face entry point re-reads the lumps every call.**
/// <see cref="BspDisplacements.ReadTriangles"/> parses the header and asks for both displacement
/// lumps for each face it is asked about. Each ask decompressed them until <see cref="BspLumpData"/>
/// remembered (B968), and on cp_process_final that was most of an 830 ms world rebuild.
///
/// So the measurement here is differential, not a fixture: the reader must produce **exactly** what
/// the per-face path produces, corner for corner. A fixture could only test this project's reading
/// of its own reading; comparing the two paths on a real map tests that the fast one did not quietly
/// change the answer.
/// </remarks>
public sealed class BspTerrainTests
{
    /// <summary>A shipped map with real displacements, when the game is installed.</summary>
    private static string? MapFile => GameInstall.Find("maps/cp_process_final.bsp");

    private ReadOnlyMemory<byte> _map;
    private IReadOnlyList<BspSurface> _displacements = [];

    [SetUp]
    public void RequireAMapWithTerrain()
    {
        if (MapFile is not { } path)
        {
            Assert.Ignore("Team Fortress 2 is not installed; set TF2_FOLDER to run these.");
            return;
        }

        _map = File.ReadAllBytes(path);
        _displacements =
        [
            .. BspSurfaces.Read(_map).Where(surface => surface.IsDisplacement)
        ];

        _displacements.Count.ShouldBeGreaterThan(100, "the map should have real terrain in it");
    }

    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ReadTriangles_MatchesThePerFacePath_CornerForCorner()
    {
        BspTerrain terrain = BspTerrain.Create(_map);

        foreach (BspSurface surface in _displacements)
        {
            IReadOnlyList<SurfaceVertex> fast = terrain.ReadTriangles(surface);
            IReadOnlyList<SurfaceVertex> slow = BspDisplacements.ReadTriangles(_map, surface);

            fast.Count.ShouldBe(slow.Count, $"face {surface.FaceIndex}");
            fast.ShouldBe(slow, $"face {surface.FaceIndex}");
        }
    }

    /// <remarks>
    /// **The collision tree stands on the same grid the renderer draws**: every vertex of the drawn tessellation is one of the tree's
    /// vertices, to the rounding the two grid formulas differ by. A differential over a real map's 578 displacements, which a wrong
    /// start corner or a misread field would fail everywhere.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ReadCollisionTree_EveryDrawnVertex_IsOneOfTheTreesVertices()
    {
        BspTerrain terrain = BspTerrain.Create(_map);

        foreach (BspSurface surface in _displacements)
        {
            (DisplacementCollisionTree tree, _, _) = terrain.ReadCollisionTree(surface).ShouldNotBeNull();

            foreach (SurfaceVertex drawn in terrain.ReadTriangles(surface))
            {
                System.Numerics.Vector3 point = new(drawn.X, drawn.Y, drawn.Z);

                tree.Vertices.Min(vertex => System.Numerics.Vector3.Distance(vertex, point))
                    .ShouldBeLessThan(0.05f, $"face {surface.FaceIndex}");
            }
        }
    }

    /// <summary>What the map marks for no ray lets a line through, and nothing else does (B1246): 518 of this map's 578 when it was counted.</summary>
    [Test]
    public void From_EveryDisplacement_StopsALineUnlessItsMarkedNotTo()
    {
        BspTerrain terrain = BspTerrain.Create(_map);
        int marked = 0;

        foreach (BspSurface surface in _displacements)
        {
            IReadOnlyList<SurfaceVertex> corners = terrain.ReadTriangles(surface);
            System.Numerics.Vector3 At(int corner) => new(corners[corner].X, corners[corner].Y, corners[corner].Z);
            System.Numerics.Vector3 middle = (At(0) + At(1) + At(2)) / 3f;
            System.Numerics.Vector3 across = System.Numerics.Vector3.Normalize(System.Numerics.Vector3.Cross(At(1) - At(0), At(2) - At(0))) * 4f;
            DisplacementCollision alone = DisplacementCollision.From([surface], terrain);

            float Through(System.Numerics.Vector3 from, System.Numerics.Vector3 to) => alone.Sweep(from.X, from.Y, from.Z, to.X, to.Y, to.Z, 0f);

            // From both sides: a triangle stops only what meets its face.
            bool stops = MathF.Min(Through(middle + across, middle - across), Through(middle - across, middle + across)) < 1f;
            bool noRay = (terrain.CollisionFlags(surface) & BspTerrain.NoRay) != 0;
            marked += noRay ? 1 : 0;
            stops.ShouldBe(!noRay, $"face {surface.FaceIndex}");
        }

        marked.ShouldBeInRange(100, _displacements.Count - 10, "the control: it has both kinds");
    }

    /// <remarks>
    /// The decal mesh is the drawn one (B702): its nodes' runs tile its index list end to end, in walk order, and its
    /// triangles are <see cref="BspTerrain.ReadTriangles"/>'s, corner for corner, on every displacement of a real map.
    /// </remarks>
    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ReadMesh_EveryDisplacement_IsTheDrawnTrianglesInNodeRuns()
    {
        BspTerrain terrain = BspTerrain.Create(_map);

        foreach (BspSurface surface in _displacements)
        {
            DisplacementMesh mesh = terrain.ReadMesh(surface).ShouldNotBeNull();
            IReadOnlyList<SurfaceVertex> drawn = terrain.ReadTriangles(surface);
            int next = 0;

            foreach (DisplacementNode node in mesh.Nodes)
            {
                node.First.ShouldBe(next, $"face {surface.FaceIndex}");
                next += node.Count;
            }

            next.ShouldBe(mesh.Indices.Count, $"face {surface.FaceIndex}");
            mesh.Indices.Select(index => mesh.Positions[index])
                .ShouldBe(drawn.Select(vertex => new System.Numerics.Vector3(vertex.X, vertex.Y, vertex.Z)), $"face {surface.FaceIndex}");
        }
    }

    [Test]
    [Category(Tf2DemoSalvage.SdkReference.TestCategories.MutationHeavy)]
    public void ReadTriangles_ANonDisplacementFace_HasNoTerrain()
    {
        BspTerrain terrain = BspTerrain.Create(_map);

        BspSurface flat = BspSurfaces.Read(_map).First(surface => !surface.IsDisplacement);

        terrain.ReadTriangles(flat).ShouldBeEmpty();
    }
}
