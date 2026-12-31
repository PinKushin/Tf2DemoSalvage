using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>One corner of an overlay's fragment.</summary>
/// <param name="At">Where it is drawn.</param>
/// <param name="Texture">Its place in the overlay's picture.</param>
/// <param name="Light">Its place in the face's own lightmap, 0 to 1.</param>
internal readonly record struct OverlayCorner(Vector3 At, Vector2 Texture, Vector2 Light);

/// <summary>
/// Cuts an overlay to the faces it names, as the engine's <c>Overlay.cpp</c> does (B1251). Read in engine.dll of 2026-12-23; the addresses are that build's.
/// </summary>
/// <remarks>
/// **The mark is cut by the face, and each of its four corners holds a corner of its picture** (`0x180115390`): U0 V0, U0 V1, U1 V1, U1 V0, whatever shape the
/// mapper pulled the quad into. A mark is not a rectangle: a road is many laid end to end, each cut slantwise to meet the next. Laying the picture over the
/// quad's bounding rectangle, as this once did, gives each its own scale and place.
///
/// **And no piece is turned to go round as its face does.** Every cut keeps the quad's own order, so a mark a map has wound against its normal is a back
/// and the cull drops it: TF2 shows no arrow and no "no trespassing" sign where <c>pd_watergate</c> has them, and a piece turned round shows them mirrored.
/// </remarks>
internal static class OverlayFragments
{
    /// <summary>How far off what it marks an overlay is drawn: along the face's normal (`0x180114a60`) or each terrain vertex's (`0x180111540`).</summary>
    internal const float AboveGround = 0.1f;

    /// <summary>Half of <c>ON_VIS_EPSILON</c>'s band: a point nearer a plane than this lies on it (`0x18010f7d0`).</summary>
    private const float OnPlane = 0.0001f;

    /// <summary>The part of a plain face an overlay marks: a polygon for each triangle of the face's fan (`0x1801146f0`, `0x180114a60`).</summary>
    /// <param name="face">The face the overlay names.</param>
    /// <param name="overlay">The overlay.</param>
    /// <returns>The polygons, each lying <see cref="AboveGround"/> off the face.</returns>
    internal static List<List<OverlayCorner>> OnFace(BspSurface face, BspOverlay overlay)
    {
        List<List<OverlayCorner>> fragments = [];
        Vector3 basis = Of(overlay.BasisNormal);

        // The plane's own, which faces out whatever side of its node the face is on: `Normal` is turned into the wall there, and the mark with it (B1323).
        Vector3 normal = Vector3.Normalize(Of(face.PlaneNormal));
        Vector3 onto = CornerOf(face, 0);
        List<Point> quad = Quad(overlay);

        for (int corner = 1; corner + 1 < face.Vertices.Count; corner++)
        {
            Vector3[] triangle = [onto, CornerOf(face, corner), CornerOf(face, corner + 1)];

            // `0x1801146f0`: a triangle of no more than one square unit is passed over.
            if (Vector3.Cross(triangle[1] - triangle[0], triangle[2] - triangle[0]).Length() * 0.5f <= 1f)
            {
                continue;
            }

            List<Point> kept = Within(quad, Onto(triangle, overlay), basis);

            if (kept.Count < 3)
            {
                continue;
            }

            float slant = Vector3.Dot(basis, normal);

            fragments.Add([.. kept.Select(point =>
            {
                // `0x180114a60`: the picture is read where the point stands in the quad, and the point is put on the face along the overlay's normal.
                Vector2 inQuad = QuadBarycentric.Find(quad[0].At, quad[3].At, quad[2].At, quad[1].At, point.At);
                float off = Vector3.Dot(point.At - onto, normal);
                Vector3 at = point.At - (basis * (slant == 0f ? off : off / slant));
                (float lightU, float lightV) = face.Lighting.Project(at.X, at.Y, at.Z);

                // Lit where it stands on the face, then drawn a tenth of a unit off it.
                return new OverlayCorner(
                    at + (normal * AboveGround),
                    QuadBarycentric.At(quad[0].Texture, quad[3].Texture, quad[2].Texture, quad[1].Texture, inQuad),
                    new Vector2(lightU, lightV));
            })]);
        }

        return fragments;
    }

    /// <summary>The part of a displacement an overlay marks: a polygon for each triangle of the grid (`0x18010e490`).</summary>
    /// <param name="patch">The displacement.</param>
    /// <param name="overlay">The overlay.</param>
    /// <returns>The polygons, each lying on one triangle of the ground, raised by <see cref="AboveGround"/>.</returns>
    /// <remarks>
    /// **Cut on the flat face, then along the grid's own lines.** The quad is cut by the flat face's four edges, each point is found in that face
    /// (<see cref="QuadBarycentric.Find"/>), and the pieces are split there along every column, every row and every diagonal of the grid (`0x18010e6e0`). The
    /// picture goes along with each cut, straight between the two corners the cut lies between, and is not read again.
    /// </remarks>
    internal static List<List<OverlayCorner>> OnTerrain(DisplacementPatch patch, BspOverlay overlay)
    {
        int side = patch.Mesh.Side;
        int cells = side - 1;
        int last = (side * side) - 1;
        (int start, int up, int far, int along) = (0, side * cells, last, cells);

        Vector3[] face = Onto([patch.Flat[start], patch.Flat[up], patch.Flat[far], patch.Flat[along]], overlay);
        List<Point> kept = Within(Quad(overlay), face, Of(overlay.BasisNormal));

        if (kept.Count < 3)
        {
            return [];
        }

        // X across the columns, Y down the rows.
        List<Point> inGrid =
            [.. kept.Select(point => new Point(new Vector3(QuadBarycentric.Find(face[0], face[3], face[2], face[1], point.At), 0f), point.Texture))];

        // `0x18010f3c0` leaves out a mark whose place on the face comes out as no number.
        if (inGrid.Exists(static point => !float.IsFinite(point.At.X) || !float.IsFinite(point.At.Y)))
        {
            return [];
        }

        List<List<Point>> pieces = [inGrid];

        const float diagonal = 0.707f;

        // A cell's diagonal runs between the corners whose row and column add up to an even number, so every second one is a line of the grid.
        SplitAll(pieces, Vector3.UnitX, 1f, cells, 1, cells, 1);
        SplitAll(pieces, Vector3.UnitY, 1f, cells, 1, cells, 1);
        SplitAll(pieces, new Vector3(diagonal, diagonal, 0f), diagonal, cells, 2, (cells * 2) - 1, 2);
        SplitAll(pieces, new Vector3(-diagonal, diagonal, 0f), diagonal, cells, 2 - cells, cells - 1, 2);

        return
        [
            .. pieces.Where(static piece => piece.Count >= 3).Select(piece => (List<OverlayCorner>)[.. piece.Select(point =>
            {
                Vector2 on = Vector2.Clamp(new Vector2(point.At.X, point.At.Y), Vector2.Zero, Vector2.One);

                // `PointInQuadFromBarycentric` (`0x1801773f0`), in the face as it is and not as it was moved onto the overlay's plane.
                Vector3 flat = Vector3.Lerp(
                    Vector3.Lerp(patch.Flat[start], patch.Flat[up], on.Y), Vector3.Lerp(patch.Flat[along], patch.Flat[far], on.Y), on.X);

                return new OverlayCorner(
                    Raised(patch, flat, on),
                    point.Texture,
                    QuadBarycentric.At(Light(patch, start), Light(patch, along), Light(patch, far), Light(patch, up), on));
            })]),
        ];
    }

    /// <summary>The overlay's quad, each corner with its corner of the picture (`0x180115390`).</summary>
    private static List<Point> Quad(BspOverlay overlay)
    {
        IReadOnlyList<(float X, float Y, float Z)> corners = overlay.WorldCorners;

        return
        [
            new Point(Of(corners[0]), new Vector2(overlay.U.Start, overlay.V.Start)),
            new Point(Of(corners[1]), new Vector2(overlay.U.Start, overlay.V.End)),
            new Point(Of(corners[2]), new Vector2(overlay.U.End, overlay.V.End)),
            new Point(Of(corners[3]), new Vector2(overlay.U.End, overlay.V.Start)),
        ];
    }

    /// <summary>An outline moved along the overlay's normal onto the overlay's own plane (`0x180115390`).</summary>
    private static Vector3[] Onto(Vector3[] outline, BspOverlay overlay)
    {
        Vector3 basis = Of(overlay.BasisNormal);
        Vector3 origin = Of(overlay.Origin);

        return [.. outline.Select(corner => corner - (basis * Vector3.Dot(corner - origin, basis)))];
    }

    /// <summary>The part of the overlay's quad inside an outline on its plane (`0x1801144d0`, the edges' planes `0x18010d9d0`).</summary>
    private static List<Point> Within(List<Point> quad, Vector3[] flat, Vector3 basis)
    {
        List<Point> kept = quad;

        for (int edge = 0; edge < flat.Length && kept.Count > 0; edge++)
        {
            Vector3 along = flat[(edge + 1) % flat.Length] - flat[edge];

            // An edge that is a point seen along the normal cuts nothing: its plane comes out as nought there, and everything lies on it. The outline's
            // other edges then run there and back along one line, and leave no more than two corners.
            if (along.LengthSquared() <= 0f)
            {
                continue;
            }

            Vector3 normal = Vector3.Cross(basis, Vector3.Normalize(along));
            float distance = Vector3.Dot(normal, flat[edge]);

            if (Vector3.Dot(normal, flat[(edge + 2) % flat.Length]) - distance > 0f)
            {
                (normal, distance) = (-normal, -distance);
            }

            kept = Split(kept, normal, distance).Behind;
        }

        return kept;
    }

    /// <summary>Splits every piece along a family of the grid's lines (`0x18010e6e0`).</summary>
    private static void SplitAll(List<List<Point>> pieces, Vector3 normal, float spacing, int cells, int from, int before, int step)
    {
        for (int line = from; line < before; line += step)
        {
            List<List<Point>> whole = [.. pieces];
            pieces.Clear();

            foreach (List<Point> piece in whole)
            {
                (List<Point> front, List<Point> behind) = Split(piece, normal, line / (float)cells * spacing);

                if (front.Count > 0)
                {
                    pieces.Add(front);
                }

                if (behind.Count > 0)
                {
                    pieces.Add(behind);
                }
            }
        }
    }

    /// <summary>Splits a polygon by a plane; a cut takes its picture from between the two corners it lies between (`0x18010f7d0`).</summary>
    private static (List<Point> Front, List<Point> Behind) Split(List<Point> polygon, Vector3 normal, float distance)
    {
        float[] off = [.. polygon.Select(point => Vector3.Dot(normal, point.At) - distance)];

        if (!Array.Exists(off, static value => value > OnPlane))
        {
            return ([], polygon);
        }

        if (!Array.Exists(off, static value => value < -OnPlane))
        {
            return (polygon, []);
        }

        List<Point> front = [];
        List<Point> behind = [];

        for (int index = 0; index < polygon.Count; index++)
        {
            Point point = polygon[index];
            int side = Side(off[index]);

            if (side >= 0)
            {
                front.Add(point);
            }

            if (side <= 0)
            {
                behind.Add(point);
            }

            int following = (index + 1) % polygon.Count;

            if (side * Side(off[following]) >= 0)
            {
                continue;
            }

            Point next = polygon[following];
            float part = off[index] / (off[index] - off[following]);
            Point cut = new(Vector3.Lerp(point.At, next.At, part), Vector2.Lerp(point.Texture, next.Texture, part));

            front.Add(cut);
            behind.Add(cut);
        }

        return (front, behind);
    }

    private static int Side(float off) => MathF.Abs(off) <= OnPlane ? 0 : MathF.Sign(off);

    /// <summary>
    /// A place on the flat face lifted onto the ground (`0x18010e9f0`): the flat point's weights in its triangle of the flat grid, given to the same three
    /// corners as they stand, each up its normal (`0x180111540` for an even cell, `0x180112360` for an odd one).
    /// </summary>
    private static Vector3 Raised(DisplacementPatch patch, Vector3 flat, Vector2 on)
    {
        DisplacementMesh ground = patch.Mesh;
        int cells = ground.Side - 1;

        // `0x18010e9f0`: the grid is a hair short, so its far edge lies in its last cell.
        Vector2 grid = on * (cells - 0.000001f);
        int column = Math.Min((int)grid.X, cells - 1);
        int row = Math.Min((int)grid.Y, cells - 1);
        float across = grid.X - column;
        float down = grid.Y - row;

        int near = (row * ground.Side) + column;
        int below = near + ground.Side;
        (int right, int opposite) = (near + 1, below + 1);

        // An odd cell is cut from its right corner to the one below, an even one from the near corner to the opposite.
        bool odd = ((row + column) & 1) == 1;
        (int, int, int) one = odd ? (near, below, right) : (near, opposite, right);
        (int, int, int) other = odd ? (below, opposite, right) : (near, below, opposite);
        bool inOne = odd ? across + down < 1.000001f : down <= across;

        if (!inOne)
        {
            (one, other) = (other, one);
        }

        // Weights that do not add up to one put the point in the cell's other triangle, whose own are taken as they are.
        Vector3 weights = Weights(one);

        if (MathF.Abs(1f - (weights.X + weights.Y + weights.Z)) >= 0.001f)
        {
            one = other;
            weights = Weights(one);
        }

        return (Up(one.Item1) * weights.X) + (Up(one.Item2) * weights.Y) + (Up(one.Item3) * weights.Z);

        Vector3 Up(int index) => ground.Positions[index] + (ground.Normals[index] * AboveGround);

        // `0x18015d6d0`: each corner's weight is the area the point makes with the other two, over the triangle's.
        Vector3 Weights((int A, int B, int C) corners)
        {
            (Vector3 a, Vector3 b, Vector3 c) = (patch.Flat[corners.A], patch.Flat[corners.B], patch.Flat[corners.C]);
            float whole = Area(a, b, c);

            return whole == 0f ? Vector3.Zero : new Vector3(Area(b, c, flat), Area(a, c, flat), Area(a, b, flat)) / whole;
        }

        static float Area(Vector3 from, Vector3 to, Vector3 over) => Vector3.Cross(to - from, over - from).Length();
    }

    /// <summary>A fragment on terrain has the normal of its own first triangle (`0x18010e9f0`).</summary>
    /// <param name="fragment">The fragment.</param>
    /// <returns>The normal, toward whom it faces.</returns>
    internal static Vector3 NormalOf(IReadOnlyList<OverlayCorner> fragment)
    {
        Vector3 first = fragment[1].At - fragment[0].At;
        Vector3 second = fragment[2].At - fragment[0].At;
        Vector3 across = Vector3.Cross(second, first);

        if (across.Length() >= 0.001f)
        {
            return Vector3.Normalize(across);
        }

        // Three corners in a line: any normal across that line, and up for three in one place.
        Vector3 beside = new(-second.Y, second.X, 0f);

        return beside.Length() >= 0.001f ? Vector3.Normalize(beside) : Vector3.UnitZ;
    }

    private static Vector2 Light(DisplacementPatch patch, int index) => new(patch.Grid[index].LightU, patch.Grid[index].LightV);

    private static Vector3 CornerOf(BspSurface face, int corner) => new(face.Vertices[corner].X, face.Vertices[corner].Y, face.Vertices[corner].Z);

    private static Vector3 Of((float X, float Y, float Z) vector) => new(vector.X, vector.Y, vector.Z);

    /// <summary>A corner while it is being cut.</summary>
    private readonly record struct Point(Vector3 At, Vector2 Texture);
}
