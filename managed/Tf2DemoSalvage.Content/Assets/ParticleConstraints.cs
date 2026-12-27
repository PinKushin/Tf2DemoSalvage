using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Two constraints that hold particles about a control point, each `EnforceConstraint` out of `builtin_constraints.obj` (B984).</summary>
internal static class ParticleConstraints
{
    /// <summary>The first's <c>functionName</c>.</summary>
    public const string Distance = "Constrain distance to control point";

    /// <summary>The second's.</summary>
    public const string Plane = "Prevent passing through a plane";

    /// <summary>`C_OP_ConstrainDistance`: a shell about a point, nearer particles pushed out to its inside and further ones drawn in.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared constraint.</param>
    /// <param name="points">The control points by number.</param>
    /// <returns>Whether any particle moved.</returns>
    /// <remarks>
    /// The center is the point plus `offset of center` in its frame — x to its RIGHT, y forward (`TransformAxis`) — or the offset itself
    /// with `global center point`. A particle exactly on it has no direction and goes to the center.
    /// </remarks>
    public static bool KeepWithin(ParticleStore particles, ParticleFunction one, Func<int, ParticleControlPoint> points)
    {
        float least = (float)one.Number("minimum distance", 0d);
        float most = (float)one.Number("maximum distance", 100d);
        Vector3 center = At(one, "offset of center", one.Number("global center point", 0d) != 0d, points);
        bool moved = false;

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 from = particles.Position[index] - center;
            float squared = from.LengthSquared();
            bool near = squared < least * least;

            if (!near && !(squared > most * most))
            {
                continue;
            }

            float held = near ? least : most;

            moved = true;
            particles.Position[index] = squared > 0f ? center + (from * (held / MathF.Sqrt(squared))) : center;
        }

        return moved;
    }

    /// <summary>`C_OP_PlanarConstraint`: no particle's sphere passes a plane; one that has is moved out along the normal.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared constraint.</param>
    /// <param name="points">The control points by number.</param>
    /// <returns>Whether any particle moved.</returns>
    public static bool KeepOutside(ParticleStore particles, ParticleFunction one, Func<int, ParticleControlPoint> points)
    {
        Vector3 on = At(one, "plane point", one.Number("global origin", 0d) != 0d, points);
        Vector4 stated = one.Vector("plane normal", new Vector4(0f, 0f, 1f, 0f));
        Vector3 normal = new(stated.X, stated.Y, stated.Z);

        if (one.Number("global normal", 0d) == 0d)
        {
            normal = points(Number(one)).Framed(normal);
        }

        normal = Vector3.Normalize(normal);
        bool moved = false;

        for (int index = 0; index < particles.Count; index++)
        {
            float clear = Vector3.Dot(particles.Position[index] - on, normal) - particles.Radius[index];

            if (clear < 0f)
            {
                moved = true;
                particles.Position[index] -= normal * clear;
            }
        }

        return moved;
    }

    /// <summary>The registered name of `C_OP_WorldTraceConstraint`.</summary>
    public const string Collision = "Collision via traces";

    /// <summary>`IsFinalConstraint`: a collision that bounces or slides runs once, after the passes.</summary>
    public static bool IsFinal(ParticleFunction one) =>
        string.Equals(one.Function, Collision, StringComparison.Ordinal) &&
        (one.Number(Bounce, 0d) != 0d || one.Number(Slide, 0d) != 0d);

    /// <summary>
    /// Whether it traces as `COLLISION_GROUP_DEBRIS` (B1076): `InitParams` looks "collision group" up by name, case folded, and
    /// `COLLISION_GROUP_NONE` is what no name has (`particlesystemquery.cpp:551-572`).
    /// </summary>
    public static bool IsOfDebris(ParticleFunction one) => string.Equals(one.Text("collision group"), "DEBRIS", StringComparison.OrdinalIgnoreCase);

    /// <summary>`C_OP_WorldTraceConstraint::EnforceConstraint` (`builtin_constraints.obj`): no particle goes through what it meets.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared constraint.</param>
    /// <param name="planes">The cache of the parent collection, or this one's own with none.</param>
    /// <param name="origin">Control point 0.</param>
    /// <param name="trace">The world's trace, or null where nothing is hit.</param>
    /// <returns>Whether any particle met something.</returns>
    /// <remarks>
    /// `EnforceConstraintInternal`, a particle at a time:
    /// <code>
    /// d = XYZ − PREV_XYZ;  u = unit( d );   the line runs from PREV_XYZ to XYZ + u · RADIUS · "radius scale"
    /// f, n = where it is met;  nothing met, or d is zero: left alone
    /// "kill particle on collision":  LIFE_DURATION = 0, and it is not moved
    /// XYZ = PREV_XYZ + d · f                                        -- f of the LONGER line, taken along d
    /// bounce or slide:  b = ( u − 2 ( n · u ) n ) · bounce;  s = ( d − ( n · d ) n ) · slide
    ///                   XYZ += ( b + s ) · ( 1 − f );   PREV_XYZ = XYZ − ( b + s )
    /// </code>
    /// **A bounce is of the unit direction and not of the step**, so it leaves at one unit a step whatever it came in at, times the bounce.
    ///
    /// "collision mode" 0 (and 4) traces each particle; 1 and 2 meet planes instead (<see cref="CollisionPlanes"/>).
    /// *Not built*: mode 3, which no shipped system asks for, and a group but NONE and DEBRIS (<see cref="IsOfDebris"/>).
    /// </remarks>
    public static bool Collide(
        ParticleStore particles,
        ParticleFunction one,
        Dictionary<int, CollisionPlanes> planes,
        Vector3 origin,
        Func<Vector3, Vector3, int, BspTrace>? trace)
    {
        if (trace is null)
        {
            return false;
        }

        float bounce = (float)one.Number(Bounce, 0d);
        float slide = (float)one.Number(Slide, 0d);
        float scale = (float)one.Number("radius scale", 1d);
        bool kills = one.Number("kill particle on collision", 0d) != 0d;
        int mask = one.Number("brush only", 0d) != 0d ? MaskBrushOnly : MaskSolid;
        int mode = (int)one.Number("collision mode", 0d);
        CollisionPlanes? cached = null;

        if (mode is 1 or 2)
        {
            if (!planes.TryGetValue(mode, out cached))
            {
                planes[mode] = cached = new CollisionPlanes();
            }

            cached.Refresh(
                particles.Age,
                mode,
                origin + one.Axes("control point offset for fast collisions", Vector3.Zero),
                (float)one.Number("control point movement distance tolerance", 5d),
                trace);
        }

        bool met = false;

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 before = particles.Previous[index];
            Vector3 step = particles.Position[index] - before;
            float squared = step.LengthSquared();

            if (!(squared > 0f))
            {
                continue;
            }

            Vector3 way = step / MathF.Sqrt(squared);
            Vector3 to = particles.Position[index] + (way * (particles.Radius[index] * scale));

            if ((cached is null ? Traced(trace(before, to, mask)) : cached.Meet(before, to)) is not { } hit)
            {
                continue;
            }

            met = true;

            if (kills)
            {
                particles.Lifetime[index] = 0f;

                continue;
            }

            Vector3 at = before + (step * hit.Fraction);

            if (bounce != 0f || slide != 0f)
            {
                Vector3 left = ((way - (hit.Normal * (2f * Vector3.Dot(hit.Normal, way)))) * bounce)
                    + ((step - (hit.Normal * Vector3.Dot(hit.Normal, step))) * slide);

                at += left * hit.Left;
                particles.Previous[index] = at - left;
            }

            particles.Position[index] = at;
        }

        return met;
    }

    private static CollisionPlanes.Hit? Traced(BspTrace trace)
    {
        if (!(trace.Fraction < 1f))
        {
            return null;
        }

        return new CollisionPlanes.Hit(
            trace.Fraction, trace.StartSolid ? 0f : 1f - trace.Fraction, new Vector3(trace.Normal.X, trace.Normal.Y, trace.Normal.Z));
    }

    private const string Bounce = "amount of bounce";
    private const string Slide = "amount of slide";

    /// <summary>`MASK_SOLID` and `MASK_SOLID_BRUSHONLY`, `CONTENTS_MONSTER` apart.</summary>
    internal const int MaskSolid = 0x200400b, MaskBrushOnly = 0x400b;

    private static Vector3 At(ParticleFunction one, string offset, bool global, Func<int, ParticleControlPoint> points)
    {
        Vector4 stated = one.Vector(offset, default);
        Vector3 given = new(stated.X, stated.Y, stated.Z);

        if (global)
        {
            return given;
        }

        ParticleControlPoint point = points(Number(one));

        return point.At + point.Framed(given);
    }

    private static int Number(ParticleFunction one) => one.PointNumber("control point number");
}
