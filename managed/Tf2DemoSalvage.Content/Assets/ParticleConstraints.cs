using System;
using System.Numerics;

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
            normal = Framed(normal, points(Number(one)));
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

    private static Vector3 At(ParticleFunction one, string offset, bool global, Func<int, ParticleControlPoint> points)
    {
        Vector4 stated = one.Vector(offset, default);
        Vector3 given = new(stated.X, stated.Y, stated.Z);

        if (global)
        {
            return given;
        }

        ParticleControlPoint point = points(Number(one));

        return point.At + Framed(given, point);
    }

    private static int Number(ParticleFunction one) => Math.Clamp((int)one.Number("control point number", 0d), 0, 63);

    private static Vector3 Framed(Vector3 given, ParticleControlPoint point) =>
        (point.Right * given.X) + (point.Forward * given.Y) + (point.Up * given.Z);
}
