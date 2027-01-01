using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Scene;

/// <summary>Where a line met a static prop.</summary>
/// <param name="Fraction">How far along the line.</param>
/// <param name="Normal">The struck face's outward normal.</param>
/// <param name="SurfaceProp">The prop model's own `$surfaceprop`, as a surface index — `trace.surface.surfaceProps`.</param>
/// <param name="Prop">The prop's index in the map's lump — the engine's `hitbox − 1`.</param>
/// <param name="StartSolid">
/// It began inside the prop, which is `startsolid` and `allsolid` at once with the fraction 0 and no normal: the sweep against a convex writes both
/// bytes in one word (`vphysics.dll` `0x18002eb9f` of Steam's build 27630387; B1390).
/// </param>
public readonly record struct StaticPropHit(float Fraction, Vector3 Normal, int SurfaceProp, int Prop = -1, bool StartSolid = false);

/// <summary>The map's solid static props as a line trace meets them.</summary>
/// <remarks>
/// engine.dll `ClipRayToCollideable` (`0x18018f510`): a `SOLID_VPHYSICS` (6) collideable is traced against its vcollide's first
/// solid (`physcollision` slot `0xf8`), placed at the prop's origin and angles. When the hit is on a studio model, the surface
/// becomes `**studio**` with `GetSurfaceIndex( studiohdr->pszSurfaceProp() )` (`studiohdr+0x134`), the MDL's `$surfaceprop`, not the
/// `.phy`'s. A static prop has `CONTENTS_SOLID` and `CTraceFilterSimple` passes it, so bullets meet props as they meet brushes.
/// A line against a convex ledge is the plane clip over its triangles, which `TraceBox` answers for a zero-extent ray.
/// The hit names the prop by its lump index, the engine's `hitbox − 1`, which is what a decal on it is keyed by (B421).
/// *Not carried:* `SOLID_BBOX` (2) props.
/// </remarks>
public sealed class StaticPropCollision
{
    /// <summary>`SOLID_VPHYSICS`.</summary>
    private const int SolidVphysics = 6;

    private readonly Prop[] _props;

    private StaticPropCollision(Prop[] props) => _props = props;

    /// <summary>No props, for a map with none or without an install to read their models from.</summary>
    public static StaticPropCollision Empty { get; } = new([]);

    /// <summary>How many props a line can meet.</summary>
    public int Count => _props.Length;

    /// <summary>Builds the traceable hulls of every solid prop.</summary>
    /// <param name="props">The map's static props.</param>
    /// <param name="collide">A model's first solid, or null when it has none.</param>
    /// <param name="surfaceProp">A model's `$surfaceprop` as a surface index, −1 for none.</param>
    /// <returns>The props.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static StaticPropCollision From(
        IReadOnlyList<BspStaticProp> props, Func<string, IvpStaticPropCollide?> collide, Func<string, int> surfaceProp)
    {
        ArgumentNullException.ThrowIfNull(props);
        ArgumentNullException.ThrowIfNull(collide);
        ArgumentNullException.ThrowIfNull(surfaceProp);

        List<Prop> made = [];

        for (int index = 0; index < props.Count; index++)
        {
            BspStaticProp prop = props[index];

            if (prop.Solid != SolidVphysics || collide(prop.Model) is not { } found)
            {
                continue;
            }

            (Vector3 forward, Vector3 left, Vector3 up) = AngleMatrix(prop.Pitch, prop.Yaw, prop.Roll);
            Vector3 origin = new(prop.X, prop.Y, prop.Z);
            List<Hull> hulls = [];

            Collect(found.Surface.Root, point =>
            {
                (float x, float y, float z) = IvpTransform.SourcePosition(point.X, point.Y, point.Z);
                return origin + (forward * x) + (left * y) + (up * z);
            }, hulls);

            if (hulls.Count == 0)
            {
                continue;
            }

            Vector3 min = hulls[0].Min;
            Vector3 max = hulls[0].Max;

            foreach (Hull hull in hulls)
            {
                min = Vector3.Min(min, hull.Min);
                max = Vector3.Max(max, hull.Max);
            }

            made.Add(new Prop(min, max, [.. hulls], surfaceProp(prop.Model), index));
        }

        return new StaticPropCollision([.. made]);
    }

    /// <summary>The nearest prop a line meets, or null when it meets none.</summary>
    /// <param name="from">The line's start.</param>
    /// <param name="to">Its end.</param>
    /// <returns>The hit.</returns>
    public StaticPropHit? Trace((float X, float Y, float Z) from, (float X, float Y, float Z) to) => Trace(from, to, 0f);

    /// <summary>The nearest prop a box swept along a line meets, or null when it meets none.</summary>
    /// <param name="from">The box centre's start.</param>
    /// <param name="to">Its end.</param>
    /// <param name="halfExtent">Half the box's width on every axis; zero for a line.</param>
    /// <returns>The hit.</returns>
    /// <remarks>
    /// **The box against a convex hull is the line against their Minkowski sum**: each face plane pushed out by the box's support
    /// along its normal, `h·(|nx|+|ny|+|nz|)`, and the hull's own axis-aligned bounds pushed out by `h` as six bevel planes — the
    /// planes a BSP brush carries for the same reason. *Interpolated:* vphysics' `TraceBox` sweeps exactly; the edge-against-edge
    /// bevels that would make this exact are not added, so a box can stop a hair early where a hull edge meets a box edge.
    /// </remarks>
    public StaticPropHit? Trace((float X, float Y, float Z) from, (float X, float Y, float Z) to, float halfExtent)
    {
        float cube = MathF.Abs(halfExtent);

        return Trace(from, to, (cube, cube, cube), BspLeafTree.MaskSolid);
    }

    /// <summary>A box with its own half-extent on each axis — `Ray_t::m_Extents` (`cmodel.h:66`) — and a content mask.</summary>
    /// <param name="from">The box centre's start.</param>
    /// <param name="to">Its end.</param>
    /// <param name="extents">Half the box's size on x, y and z.</param>
    /// <param name="mask">The contents that stop it; a static prop is `CONTENTS_SOLID`, so a mask without that bit passes it.</param>
    /// <returns>The hit.</returns>
    public StaticPropHit? Trace(
        (float X, float Y, float Z) from, (float X, float Y, float Z) to, (float X, float Y, float Z) extents, int mask)
    {
        if ((mask & BspLeafTree.ContentsSolid) == 0)
        {
            return null;
        }

        Vector3 start = new(from.X, from.Y, from.Z);
        Vector3 delta = new Vector3(to.X, to.Y, to.Z) - start;
        Vector3 grow = Vector3.Abs(new Vector3(extents.X, extents.Y, extents.Z));
        StaticPropHit? nearest = null;

        foreach (Prop prop in _props)
        {
            if (Box(start, delta, prop.Min - grow, prop.Max + grow) is not { } reaches || reaches > (nearest?.Fraction ?? 1f))
            {
                continue;
            }

            foreach (Hull hull in prop.Hulls)
            {
                if (Clip(start, delta, hull, grow) is not { } hit)
                {
                    continue;
                }

                // Every plane behind it: `allsolid`, after which the engine asks no other entity (`FUN_180192780`).
                if (hit.Normal == Vector3.Zero)
                {
                    return new StaticPropHit(0f, Vector3.Zero, prop.SurfaceProp, prop.Index, StartSolid: true);
                }

                if (hit.Fraction < (nearest?.Fraction ?? 1f))
                {
                    nearest = new StaticPropHit(hit.Fraction, hit.Normal, prop.SurfaceProp, prop.Index);
                }
            }
        }

        return nearest;
    }

    /// <summary>`AngleMatrix` (`mathlib_base.cpp:1194-1238`, <see cref="ValveMatrix.AngleMatrix"/>): the local axes' directions in the world.</summary>
    internal static (Vector3 Forward, Vector3 Left, Vector3 Up) AngleMatrix(float pitch, float yaw, float roll)
    {
        Span<float> m = stackalloc float[ValveMatrix.Length];
        ValveMatrix.AngleMatrix(pitch, yaw, roll, m);
        return (new Vector3(m[0], m[4], m[8]), new Vector3(m[1], m[5], m[9]), new Vector3(m[2], m[6], m[10]));
    }

    /// <summary>Every terminal ledge of a tree, as world-space planes — an inner node's ledge only bounds its children.</summary>
    private static void Collect(PhysicsLedgeTreeNode node, Func<Vector3, Vector3> place, List<Hull> into)
    {
        if (!node.IsTerminal)
        {
            if (node.Left is { } left)
            {
                Collect(left, place, into);
            }

            if (node.Right is { } right)
            {
                Collect(right, place, into);
            }

            return;
        }

        if (node.Ledge is not { } ledge || ledge.Points.Count == 0)
        {
            return;
        }

        // **Only the points this ledge's triangles name**: the array can be shared with sibling ledges, and a point outside
        // this ledge taken into its middle turns faces inward — 189 of 267 f12 footsteps started "inside" a prop that way.
        Vector3[] points = new Vector3[ledge.Points.Count];
        HashSet<int> used = [];

        foreach ((int a, int b, int c) in ledge.Triangles)
        {
            used.Add(a);
            used.Add(b);
            used.Add(c);
        }

        if (used.Count == 0)
        {
            return;
        }

        Vector3 centre = Vector3.Zero;

        foreach (int index in used)
        {
            points[index] = place(ledge.Points[index]);
            centre += points[index];
        }

        centre /= used.Count;

        List<Plane> planes = [];

        foreach ((int a, int b, int c) in ledge.Triangles)
        {
            Vector3 normal = Vector3.Cross(points[b] - points[a], points[c] - points[a]);

            if (normal.LengthSquared() == 0f)
            {
                continue;
            }

            normal = Vector3.Normalize(normal);

            // Outward: away from the ledge's own middle, whichever way the file winds it.
            if (Vector3.Dot(normal, centre - points[a]) > 0f)
            {
                normal = -normal;
            }

            planes.Add(new Plane(normal, Vector3.Dot(normal, points[a])));
        }

        Vector3 min = new(float.MaxValue);
        Vector3 max = new(float.MinValue);

        foreach (int index in used)
        {
            min = Vector3.Min(min, points[index]);
            max = Vector3.Max(max, points[index]);
        }

        into.Add(new Hull(min, max, [.. planes]));
    }

    /// <summary>The six axis bevels: ±x, ±y, ±z.</summary>
    private static readonly Vector3[] Axes =
    [
        Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ,
    ];

    /// <summary>The epsilon `TraceBox` hands its solver (`vphysics.dll` `0x18002d25d`): a hit stops this far before the face.</summary>
    private const float DistanceEpsilon = 0.03125f;

    /// <summary>A line against one convex hull grown by a box: the latest entry before the earliest exit, with no normal where it began inside.</summary>
    /// <remarks>
    /// `distance += epsilon / ( normal · direction )`, then at least 0 (`0x18002eb5b-0x18002eb88`), here in parts of the line (B1390).
    /// </remarks>
    private static (float Fraction, Vector3 Normal)? Clip(Vector3 start, Vector3 delta, Hull hull, Vector3 extents)
    {
        float back = 0f;
        float enter = 0f;
        float leave = 1f;
        Vector3 normal = Vector3.Zero;
        int faces = hull.Planes.Length;
        int bevels = extents != Vector3.Zero ? Axes.Length : 0;

        for (int index = 0; index < faces + bevels; index++)
        {
            Plane plane;

            if (index < faces)
            {
                Plane face = hull.Planes[index];
                Vector3 n = face.Normal;
                plane = new Plane(n, face.D + BspLeafTree.Support((extents.X, extents.Y, extents.Z), n.X, n.Y, n.Z));
            }
            else
            {
                Vector3 axis = Axes[index - faces];
                float reach = Vector3.Dot(axis, Vector3.Dot(axis, Vector3.One) > 0f ? hull.Max : hull.Min);
                plane = new Plane(axis, reach + Vector3.Dot(Vector3.Abs(axis), extents));
            }

            float distance = Vector3.Dot(plane.Normal, start) - plane.D;
            float along = Vector3.Dot(plane.Normal, delta);

            if (along == 0f)
            {
                if (distance > 0f)
                {
                    return null;
                }

                continue;
            }

            float at = -distance / along;

            if (along < 0f)
            {
                if (at > enter)
                {
                    enter = at;
                    back = DistanceEpsilon / along;
                    normal = plane.Normal;
                }
            }
            else if (at < leave)
            {
                leave = at;
            }

            if (enter > leave)
            {
                return null;
            }
        }

        return (MathF.Max(enter + back, 0f), normal);
    }

    /// <summary>Where a line enters a box, or null when it misses it.</summary>
    private static float? Box(Vector3 start, Vector3 delta, Vector3 min, Vector3 max)
    {
        float enter = 0f;
        float leave = 1f;

        for (int axis = 0; axis < 3; axis++)
        {
            float origin = start[axis];
            float step = delta[axis];

            if (step == 0f)
            {
                if (origin < min[axis] || origin > max[axis])
                {
                    return null;
                }

                continue;
            }

            float first = (min[axis] - origin) / step;
            float second = (max[axis] - origin) / step;

            enter = MathF.Max(enter, MathF.Min(first, second));
            leave = MathF.Min(leave, MathF.Max(first, second));
        }

        return enter <= leave ? enter : null;
    }

    private readonly record struct Hull(Vector3 Min, Vector3 Max, Plane[] Planes);

    private readonly record struct Prop(Vector3 Min, Vector3 Max, Hull[] Hulls, int SurfaceProp, int Index);
}
