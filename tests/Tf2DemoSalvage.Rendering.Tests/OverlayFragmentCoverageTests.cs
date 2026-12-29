using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Rendering.Tests;

/// <summary>
/// A wall stripe is a band of uniform height that tiles across the faces it crosses.
/// </summary>
/// <remarks>
/// **B134, and the shape of the defect is what these inputs are chosen to expose.** The builder used
/// to clip the overlay's QUAD against each face's edges and then drop the survivor onto the face's
/// plane. Every fragment was therefore bounded by BSP splits rather than by the overlay, so a band
/// that should be one height arrived as trapezoids of differing heights with gaps between them; and
/// on a face not parallel to the overlay, dropping each corner onto the plane moved them by
/// different distances and skewed the piece.
///
/// It now clips the FACE to the volume the overlay projects. Two of the four clip planes are the
/// band's own long edges, so the height is the overlay's V extent on every face it touches — which
/// is the property tested here, and the one a screenshot of the real game shows most plainly.
///
/// **The wall is split in two, which is the condition that made the old code fail.** A single face
/// spanning the whole band cannot tell the two algorithms apart: clip-quad-to-face and
/// clip-face-to-quad agree when the face is larger than the quad and parallel to it. Splitting the
/// wall the way a BSP does, at an arbitrary vertical seam, is what produces the trapezoids — so that
/// is the input.
/// </remarks>
public sealed class OverlayFragmentCoverageTests
{
    /// <summary>Half the band's height; the overlay spans -32..32 about its origin in V.</summary>
    private const float HalfHeight = 32f;

    [Test]
    public void ClipFaceToOverlay_AWallSplitInTwo_GivesBothHalvesTheSameBandHeight()
    {
        BspOverlay overlay = Band();

        // One wall, split at x = 100 into an uneven pair. Both faces are 256 tall; the band is 64.
        BspSurface left = Wall(fromX: 0f, toX: 100f, bottomZ: -128f, topZ: 128f);
        BspSurface right = Wall(fromX: 100f, toX: 400f, bottomZ: -128f, topZ: 128f);

        List<(float X, float Y, float Z)> onLeft =
            MapWorldBuilder.ClipFaceToOverlay(left, overlay, overlay.WorldCorners);

        List<(float X, float Y, float Z)> onRight =
            MapWorldBuilder.ClipFaceToOverlay(right, overlay, overlay.WorldCorners);

        onLeft.Count.ShouldBeGreaterThanOrEqualTo(3, "the band crosses the left half");
        onRight.Count.ShouldBeGreaterThanOrEqualTo(3, "the band crosses the right half");

        // **The band's height, on both halves.** This is the assertion the old algorithm failed:
        // its fragments took the FACE's height where it was narrower than the band and its own
        // trapezoid where the face edge sloped.
        Height(onLeft).ShouldBe(HalfHeight * 2f, 0.01f);
        Height(onRight).ShouldBe(HalfHeight * 2f, 0.01f);

        // **And they meet at the seam rather than leaving a gap.** The old clip needed a unit of
        // slack to hide seams; these share the split plane exactly, so the right-hand fragment
        // starts where the left one ends.
        onLeft.Max(corner => corner.X).ShouldBe(100f, 0.01f);
        onRight.Min(corner => corner.X).ShouldBe(100f, 0.01f);
    }

    [Test]
    public void ClipFaceToOverlay_AFaceOutsideTheBand_IsNotMarked()
    {
        // The control. Without it, an implementation returning the whole face every time would pass
        // every assertion above — the band height would be the face height, and faces would still
        // meet at the seam.
        BspOverlay overlay = Band();

        BspSurface below = Wall(fromX: 0f, toX: 400f, bottomZ: -512f, topZ: -256f);

        MapWorldBuilder.ClipFaceToOverlay(below, overlay, overlay.WorldCorners).ShouldBeEmpty();
    }

    [Test]
    public void ClipFaceToOverlay_EveryCorner_LiesOnTheFaceItMarks()
    {
        // **Why a fragment can no longer hover off a wall.** The old code built its polygon from the
        // overlay's own corners and then pushed them onto the face plane; this one starts from the
        // face's corners and only ever cuts them down, so lying on the surface is a property of the
        // construction rather than of a correction applied afterwards.
        BspOverlay overlay = Band();

        BspSurface wall = Wall(fromX: 0f, toX: 400f, bottomZ: -128f, topZ: 128f);

        List<(float X, float Y, float Z)> fragment =
            MapWorldBuilder.ClipFaceToOverlay(wall, overlay, overlay.WorldCorners);

        fragment.Count.ShouldBeGreaterThanOrEqualTo(3);

        foreach ((float X, float Y, float Z) corner in fragment)
        {
            // The wall lies at y = 0, so its plane is y = 0 and every marked point must be on it.
            corner.Y.ShouldBe(0f, 0.001f);
        }
    }

    /// <summary>
    /// On a displacement an overlay is cut on the flat face and lifted onto the ground, 0.1 up its normals (engine.dll of 2026-12-29, `0x18010f950`,
    /// B1250). One triangle, whose far top corner stands 40 out: at the band's lower edge the slanted side is 96 of its 256 up, so 15 out there, and has
    /// that much of the corner's light. The texture goes by the flat face, so it does not stretch.
    /// </summary>
    [Test]
    public void ClipTerrainToOverlay_ARaisedCorner_LiftsTheFragmentOntoTheGround()
    {
        DisplacementPatch patch = new(
            [
                new SurfaceVertex(0f, 0f, -128f, 0f, 0f, 0f, 0f),
                new SurfaceVertex(400f, 0f, -128f, 0f, 0f, 0f, 0f),
                new SurfaceVertex(400f, -40f, 128f, 0f, 0f, 1f, 0.5f),
            ],
            [new(0f, 0f, -128f), new(400f, 0f, -128f), new(400f, 0f, 128f)],
            new DisplacementMesh(
                2,
                [new(0f, 0f, -128f), new(400f, 0f, -128f), new(400f, -40f, 128f)],
                [new(0f, -1f, 0f), new(0f, -1f, 0f), new(0f, -1f, 0f)],
                [0, 1, 2],
                []));
        BspOverlay overlay = Band();

        List<MapWorldBuilder.OverlayCorner> fragment =
            MapWorldBuilder.ClipTerrainToOverlay(patch, overlay, overlay.WorldCorners).ShouldHaveSingleItem();

        MapWorldBuilder.OverlayCorner low = fragment.MinBy(static corner => (corner.OnFace.X, corner.OnFace.Z));
        (low.OnFace.X, low.OnFace.Y, low.OnFace.Z).ShouldBe((150f, 0f, -32f));
        low.At.X.ShouldBe(150f, 0.001f);
        low.At.Y.ShouldBe(-15.1f, 0.001f);
        low.At.Z.ShouldBe(-32f, 0.001f);
        low.Light.U.ShouldBe(0.375f, 0.0001f);
        low.Light.V.ShouldBe(0.1875f, 0.0001f);
        fragment.ShouldAllBe(corner => MathF.Abs(corner.At.Y + 0.1f + (40f * (corner.OnFace.Z + 128f) / 256f)) < 0.001f);

        // The patch's triangle goes round anticlockwise as seen from the front, along +Y; a drawn one goes clockwise, or it is culled.
        Vector3 At(int corner) => new(fragment[corner].At.X, fragment[corner].At.Y, fragment[corner].At.Z);
        Vector3.Cross(At(1) - At(0), At(2) - At(0)).Y.ShouldBeGreaterThan(0f);
    }

    /// <summary>
    /// On a real map a fragment on terrain goes round the same way as one on a plain face, which is what the cull keeps (B1250): each triangle of a
    /// displacement's flat grid, turned round, faces with its own face.
    /// </summary>
    [Test]
    public void ReadPatch_EveryDisplacement_IsWoundAgainstItsFaceAndStandsOnIt()
    {
        ReadOnlyMemory<byte> map = File.ReadAllBytes(GameInstall.RequireFile("maps/cp_process_final.bsp"));
        BspTerrain terrain = BspTerrain.Create(map);
        int read = 0;

        foreach (BspSurface surface in BspSurfaces.Read(map).Where(static surface => surface.IsDisplacement))
        {
            DisplacementPatch patch = terrain.ReadPatch(surface).ShouldNotBeNull();
            Vector3 face = Across(Corner(surface, 0), Corner(surface, 1), Corner(surface, 2));

            IReadOnlyList<int> indices = patch.Mesh.Indices;

            for (int at = 0; at + 2 < indices.Count; at += 3)
            {
                Vector3 flat = Across(patch.Flat[indices[at]], patch.Flat[indices[at + 1]], patch.Flat[indices[at + 2]]);
                Vector3.Dot(flat, face).ShouldBeLessThan(0f, $"face {surface.FaceIndex}");
            }

            patch.Flat[0].ShouldBeOneOf([.. Enumerable.Range(0, 4).Select(corner => Corner(surface, corner))]);
            read++;
        }

        read.ShouldBeGreaterThan(100, "the control: the map has terrain");

        static Vector3 Across(Vector3 a, Vector3 b, Vector3 c) => Vector3.Cross(b - a, c - a);

        static Vector3 Corner(BspSurface surface, int corner) =>
            new(surface.Vertices[corner].X, surface.Vertices[corner].Y, surface.Vertices[corner].Z);
    }

    /// <summary>A 400-long, 64-tall band on the y = 0 wall, facing -Y.</summary>
    private static BspOverlay Band() =>
        new(
            Id: 1,
            TexInfo: 0,
            MaterialIndex: 0,
            RenderOrder: 0,
            Faces: [0, 1],
            U: (0f, 1f),
            V: (0f, 1f),
            Corners: [(-200f, -HalfHeight), (200f, -HalfHeight), (200f, HalfHeight), (-200f, HalfHeight)],
            Origin: (200f, 0f, 0f),
            BasisNormal: (0f, -1f, 0f),
            BasisU: (1f, 0f, 0f),
            BasisV: (0f, 0f, 1f));

    /// <summary>A rectangle of wall in the y = 0 plane, facing -Y.</summary>
    private static BspSurface Wall(float fromX, float toX, float bottomZ, float topZ) =>
        new(
            FaceIndex: 0,
            Vertices:
            [
                new SurfaceVertex(fromX, 0f, bottomZ, 0f, 0f, 0f, 0f),
                new SurfaceVertex(toX, 0f, bottomZ, 1f, 0f, 1f, 0f),
                new SurfaceVertex(toX, 0f, topZ, 1f, 1f, 1f, 1f),
                new SurfaceVertex(fromX, 0f, topZ, 0f, 1f, 0f, 1f),
            ],
            MaterialIndex: 0,
            Lightmap: default,
            Normal: (0f, -1f, 0f),
            Flags: SurfaceProperties.None,
            DisplacementIndex: -1);

    private static float Height(IReadOnlyList<(float X, float Y, float Z)> polygon) =>
        polygon.Max(corner => corner.Z) - polygon.Min(corner => corner.Z);
}
