using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The engine's walk through a map's area portals: which areas a view reaches, and through how much of the screen each (B1214).
/// </summary>
/// <remarks>
/// *Read in disassembly*, engine.dll x64 of 2026-12-23. The set-up is <c>0x180116e40</c>, the walk <c>0x180116aa0</c>, a portal's rectangle
/// <c>0x180115d10</c>, the areas' frustums <c>0x1801173e0</c>; every function is closed.
/// - It starts in the eye's own area with the whole screen and asks no bit for it.
/// - A portal is passed when its area is not on the path already, its own bit is set, the eye is not more than 0.1 behind its plane, and the bit of
///   the area behind it is set. Within 0.1 of the plane it is the whole screen; else the rectangle round its opening, clipped to the view's sides.
///   The rectangle is met with the one it was reached through, and the walk goes on where something is left.
/// - An area reached by several ways has ONE rectangle, round all of them.
///
/// **The whole view, no areas at all**, with the eye in a solid leaf, before any bits have come, under `r_portalsopenall`, and while a SourceTV demo
/// plays (<c>IsHLTV</c>'s byte, tested at <c>0x180117003</c>): <see cref="Clip"/> then gives the view as it is, as it does for no state. A free camera
/// is that too: the bits are of where the recorder stood (above Valve, D246).
/// *Not carried*: `r_ClipAreaPortals`, `r_snapportal`, `r_portalscloseall`, development switches, at their defaults here.
/// </remarks>
/// <param name="areas">The map's areas.</param>
/// <param name="tree">Its tree, for the eye's leaf.</param>
public sealed class AreaPortals(BspAreas areas, BspLeafTree tree)
{
    /// <summary>How far behind a portal's plane an eye still sees through it, and how near it takes the whole screen (<c>0x18037aa70</c>, <c>0x18035ed28</c>).</summary>
    private const float Near = 0.1f;

    /// <summary>The most corners a portal has as it is clipped (<c>0x180115d99</c>).</summary>
    private const int MostCorners = BspAreas.MostCorners;

    /// <summary>The depth nearer than which `ScreenTransform` does not divide but multiplies, by <see cref="AtTheEye"/> (<c>0x1800d7d40</c>).</summary>
    private const float LeastDepth = 0.001f;

    /// <summary>What it multiplies by there.</summary>
    private const float AtTheEye = 100_000f;

    /// <summary>
    /// The most portals one view looks at, ours: the ways through areas that all join each other are without number, and a map is a stranger's
    /// file. Past it the view is the whole one.
    /// </summary>
    private const int MostSteps = 1 << 16;

    /// <summary>A part of the screen, -1 to 1 each way.</summary>
    private readonly record struct Part(float Left, float Top, float Right, float Bottom)
    {
        public static Part Whole => new(-1f, 1f, 1f, -1f);

        public Part Meet(Part other) => new(
            MathF.Max(Left, other.Left), MathF.Min(Top, other.Top), MathF.Min(Right, other.Right), MathF.Max(Bottom, other.Bottom));

        public Part Join(Part other) => new(
            MathF.Min(Left, other.Left), MathF.Max(Top, other.Top), MathF.Max(Right, other.Right), MathF.Min(Bottom, other.Bottom));

        public bool IsEmpty => Left >= Right || Bottom >= Top;
    }

    /// <summary>A camera's volume with an area's own for each area it reaches.</summary>
    /// <param name="camera">The camera.</param>
    /// <param name="state">What the server said of the areas, or null for the whole view.</param>
    /// <param name="waterHeight">For a water reflection's mirrored camera, the water: a portal is its opening and that mirrored in it.</param>
    /// <param name="fromLeaf"><c>iForceViewLeaf</c>: the leaf the walk starts in instead of the eye's, or -1 (<c>0x180116f03</c>).</param>
    /// <returns>The volume.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="camera"/> is null.</exception>
    public ViewFrustum Clip(FreeCamera camera, AreaState? state, float? waterHeight = null, int fromLeaf = -1)
    {
        ArgumentNullException.ThrowIfNull(camera);

        ViewFrustum view = camera.Frustum();
        (float x, float y, float z) = camera.Origin;
        int leaf = fromLeaf == -1 ? tree.LeafAt(x, y, z) : fromLeaf;
        int area = tree.Area(leaf);

        if (state is not { } bits || (tree.Contents(leaf) & BspLeafTree.ContentsSolid) != 0 || area < 0 || area >= areas.Portals.Count)
        {
            return view;
        }

        Walk walk = new(areas, bits, camera, view, waterHeight);
        walk.Through(area, Part.Whole);

        return walk.Spent ? view : view.WithAreas(walk.Frustums());
    }

    /// <summary>One view's walk.</summary>
    private sealed class Walk
    {
        private readonly BspAreas _areas;
        private readonly AreaState _bits;
        private readonly ViewFrustum _view;
        private readonly float? _water;
        private readonly (float X, float Y, float Z) _eye;
        private readonly (float X, float Y, float Z) _forward;
        private readonly (float X, float Y, float Z) _right;
        private readonly (float X, float Y, float Z) _up;
        private readonly float _tanX;
        private readonly float _tanY;
        private readonly Part?[] _reached;
        private readonly HashSet<int> _path = [];
        private int _steps;

        public Walk(BspAreas areas, AreaState bits, FreeCamera camera, ViewFrustum view, float? water)
        {
            (_areas, _bits, _view, _water, _eye) = (areas, bits, view, water, camera.Origin);
            (_forward, _right, _up) = camera.Basis();
            _tanX = MathF.Tan(camera.FieldOfView * (MathF.PI / 180f) * 0.5f);
            _tanY = _tanX / camera.Aspect;
            _reached = new Part?[areas.Portals.Count];
        }

        /// <summary>Whether the walk was given up at <see cref="MostSteps"/>.</summary>
        public bool Spent => _steps > MostSteps;

        public void Through(int area, Part part)
        {
            _reached[area] = _reached[area] is { } so ? so.Join(part) : part;
            _path.Add(area);

            foreach (BspAreaPortal portal in _areas.Portals[area])
            {
                if (++_steps > MostSteps)
                {
                    return;
                }

                if (_path.Contains(portal.OtherArea) || !_bits.HasPortal(portal.Key))
                {
                    continue;
                }

                float before = Dot(portal.Normal, _eye) - portal.Distance;

                if (before < -Near || !_bits.HasArea(portal.OtherArea))
                {
                    continue;
                }

                if ((before > Near ? Opening(portal) : Part.Whole) is { } opening && opening.Meet(part) is { IsEmpty: false } left)
                {
                    Through(portal.OtherArea, left);
                }
            }

            _path.Remove(area);
        }

        /// <summary>The part of the screen a portal's opening is in, or null where it is outside the view.</summary>
        private Part? Opening(BspAreaPortal portal)
        {
            Part? round = null;

            Span<(float X, float Y, float Z)> from = stackalloc (float, float, float)[MostCorners];
            Span<(float X, float Y, float Z)> to = stackalloc (float, float, float)[MostCorners];

            // Set once, before the passes (`0x180115da7`): the mirrored one takes as many corners as the last plane that left any of the first left.
            int corners = portal.CornerCount;

            for (int pass = 0; pass < (_water is null ? 1 : 2); pass++)
            {
                int count = Math.Min(corners, portal.Corners.Count);

                for (int at = 0; at < count; at++)
                {
                    (float x, float y, float z) = portal.Corners[at];
                    from[at] = (x, y, pass == 0 ? z : (2f * _water!.Value) - z);
                }

                // The view's four sides, the first four of its planes (`0x18069c0f0` to `0x18069c140`).
                for (int side = 0; side < 4 && count > 0; side++)
                {
                    count = Cut(from[..count], to, _view.Plane(side));
                    corners = count > 0 ? count : corners;

                    Span<(float X, float Y, float Z)> cut = to;
                    to = from;
                    from = cut;
                }

                for (int at = 0; at < count; at++)
                {
                    (float X, float Y, float Z) off = (from[at].X - _eye.X, from[at].Y - _eye.Y, from[at].Z - _eye.Z);
                    float depth = Dot(off, _forward);
                    float scale = depth < LeastDepth ? AtTheEye : 1f / depth;
                    float across = Dot(off, _right) / _tanX * scale;
                    float up = Dot(off, _up) / _tanY * scale;
                    Part point = new(across, up, across, up);

                    round = round is { } so ? so.Join(point) : point;
                }
            }

            return round;
        }

        /// <summary>The part of a polygon in front of a plane.</summary>
        private static int Cut(ReadOnlySpan<(float X, float Y, float Z)> from, Span<(float X, float Y, float Z)> to, CullPlane plane)
        {
            int count = 0;
            (float X, float Y, float Z) last = from[^1];
            float lastFront = Front(last);

            foreach ((float X, float Y, float Z) corner in from)
            {
                float front = Front(corner);

                if (front > 0f != lastFront > 0f && count < MostCorners)
                {
                    float share = lastFront / (lastFront - front);
                    to[count++] = (
                        last.X + ((corner.X - last.X) * share), last.Y + ((corner.Y - last.Y) * share), last.Z + ((corner.Z - last.Z) * share));
                }

                if (front > 0f && count < MostCorners)
                {
                    to[count++] = corner;
                }

                (last, lastFront) = (corner, front);
            }

            return count;

            float Front((float X, float Y, float Z) at) =>
                (plane.NormalX * at.X) + (plane.NormalY * at.Y) + (plane.NormalZ * at.Z) - plane.Distance;
        }

        /// <summary>Each area's volume by its number, null for one not reached: the view's depth planes, and sides through the eye round its part.</summary>
        public CullPlane[]?[] Frustums()
        {
            CullPlane[]?[] frustums = new CullPlane[]?[_reached.Length];

            for (int area = 0; area < frustums.Length; area++)
            {
                if (_reached[area] is { } part)
                {
                    CullPlane[] planes = new CullPlane[ViewFrustum.PlaneCount];
                    planes[ViewFrustum.Right] = Side(_right, part.Right * _tanX, -1f);
                    planes[ViewFrustum.Left] = Side(_right, part.Left * _tanX, 1f);
                    planes[ViewFrustum.Top] = Side(_up, part.Top * _tanY, -1f);
                    planes[ViewFrustum.Bottom] = Side(_up, part.Bottom * _tanY, 1f);
                    planes[ViewFrustum.Near] = _view.Plane(ViewFrustum.Near);
                    planes[ViewFrustum.Far] = _view.Plane(ViewFrustum.Far);
                    frustums[area] = planes;
                }
            }

            return frustums;
        }

        /// <summary>The plane through the eye that keeps what is on one side of a slope along an axis: past it for 1, short of it for -1.</summary>
        private CullPlane Side((float X, float Y, float Z) axis, float slope, float sign)
        {
            float x = sign * (axis.X - (slope * _forward.X));
            float y = sign * (axis.Y - (slope * _forward.Y));
            float z = sign * (axis.Z - (slope * _forward.Z));
            float length = MathF.Sqrt((x * x) + (y * y) + (z * z));
            (float X, float Y, float Z) normal = (x / length, y / length, z / length);

            return new CullPlane(normal.X, normal.Y, normal.Z, Dot(normal, _eye));
        }

        private static float Dot((float X, float Y, float Z) a, (float X, float Y, float Z) b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
    }
}
