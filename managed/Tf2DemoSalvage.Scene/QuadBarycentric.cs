using System;
using System.Numerics;

namespace Tf2DemoSalvage.Scene;

/// <summary>A point's place in a quad of any shape, and back: <c>collisionutils.cpp:1716-2073</c>.</summary>
/// <remarks>The quad's corners go round it; the first number runs from corner 1 to corner 2, the second from corner 1 to corner 4.</remarks>
internal static class QuadBarycentric
{
    /// <summary><c>PIQ_PLANE_EPSILON</c>.</summary>
    private const float PlaneEpsilon = 0.1f;

    /// <summary><c>PIQ_DOT_EPSILON</c>.</summary>
    private const float DotEpsilon = 0.99f;

    /// <summary><c>UNINIT</c>, a side no answer was found for.</summary>
    private const double Unknown = -99999.0;

    /// <summary><c>PointInQuadToBarycentric</c> (<c>collisionutils.cpp:1860</c>).</summary>
    /// <param name="v1">The first corner.</param>
    /// <param name="v2">The second.</param>
    /// <param name="v3">The third.</param>
    /// <param name="v4">The fourth.</param>
    /// <param name="point">The point.</param>
    /// <returns>Its place, 0 to 1 each way inside the quad.</returns>
    internal static Vector2 Find(Vector3 v1, Vector3 v2, Vector3 v3, Vector3 v4, Vector3 point)
    {
        (Vector3 u0, Vector3 u1, Vector3 w0, Vector3 w1) = (v2 - v1, v3 - v4, v4 - v1, v3 - v2);
        (Vector3 u0Way, Vector3 u1Way, Vector3 w0Way, Vector3 w1Way) = (Way(u0), Way(u1), Way(w0), Way(w1));
        (float u0Length, float u1Length, float w0Length, float w1Length) = (u0.Length(), u1.Length(), w0.Length(), w1.Length());

        // Two opposite edges alike: the other two are as well.
        if (Vector3.Dot(u0Way, u1Way) > DotEpsilon && MathF.Abs(u0Length - u1Length) < PlaneEpsilon)
        {
            return Parallel(v1, u0Way, u0Length, w0Way, w0Length, point);
        }

        // The equation is solved for the U edges, so the V edges may not be parallel.
        bool flipped = Vector3.Dot(w0Way, w1Way) > DotEpsilon;

        if (flipped)
        {
            (u0, u1, w0, w1) = (w0, w1, u0, u1);
        }

        (int p, int q) = OtherAxes(Vector3.Cross(u0, w0));

        if (MathF.Abs(u0[p]) < MathF.Abs(u0[q]))
        {
            (p, q) = (q, p);
        }

        double a = (u0[q] * w0[p]) - (u0[p] * w0[q]) - (u1[q] * w0[p]) + (u1[p] * w0[q]);
        double c = (v1[q] * u0[p]) - (point[q] * u0[p]) - (v1[p] * u0[q]) + (point[p] * u0[q]);
        double minusB = c - (v1[q] * u1[p]) + (point[q] * u1[p]) + (v1[p] * u1[q]) - (point[p] * u1[q]) + (u0[q] * w0[p]) - (u0[p] * w0[q]);

        if (a is > -PlaneEpsilon and < PlaneEpsilon)
        {
            return Parallel(
                v1,
                (u0Way + u1Way) * 0.5f,
                (u0Length + u1Length) * 0.5f,
                (w0Way + w1Way) * 0.5f,
                (w0Length + w1Length) * 0.5f,
                point);
        }

        double discriminant = (minusB * minusB) - (4.0 * a * c);

        if (discriminant < 0.0)
        {
            return new Vector2((float)Unknown);
        }

        double root = Math.Sqrt(discriminant);
        (double s, double t) = Resolve((minusB + root) / (2.0 * a), (minusB - root) / (2.0 * a), (u0[p], u1[p], w0[p]), point[p] - v1[p]);

        return flipped ? new Vector2((float)t, (float)s) : new Vector2((float)s, (float)t);
    }

    /// <summary><c>TexCoordInQuadFromBarycentric</c> (<c>collisionutils.cpp:2062</c>).</summary>
    /// <param name="v1">What the first corner has.</param>
    /// <param name="v2">What the second has.</param>
    /// <param name="v3">What the third has.</param>
    /// <param name="v4">What the fourth has.</param>
    /// <param name="at">The place in the quad.</param>
    /// <returns>What that place has.</returns>
    internal static Vector2 At(Vector2 v1, Vector2 v2, Vector2 v3, Vector2 v4, Vector2 at) =>
        Vector2.Lerp(Vector2.Lerp(v1, v4, at.Y), Vector2.Lerp(v2, v3, at.Y), at.X);

    /// <summary><c>GetNonMajorAxes</c> (<c>collisionutils.cpp:1716</c>): the two axes a normal points along least.</summary>
    private static (int First, int Second) OtherAxes(Vector3 normal)
    {
        Vector3 size = Vector3.Abs(normal);

        if (size.X > size.Y)
        {
            return size.X > size.Z ? (1, 2) : (0, 1);
        }

        return size.Y > size.Z ? (0, 2) : (0, 1);
    }

    /// <summary><c>QuadWithParallelEdges</c> (<c>collisionutils.cpp:1742</c>).</summary>
    private static Vector2 Parallel(Vector3 origin, Vector3 u, float uLength, Vector3 v, float vLength, Vector3 point) =>
        new(Along(origin, u, point, v) / uLength, Along(origin, v, point, u) / vLength);

    /// <summary>How far along one line another crosses it: <c>IntersectRayWithRay</c>'s <c>t</c> (<c>collisionutils.cpp:1023</c>), whose second way there is turned round, which changes nothing.</summary>
    private static float Along(Vector3 start, Vector3 way, Vector3 through, Vector3 other)
    {
        Vector3 first = Way(way);
        Vector3 second = -Way(other);
        Vector3 across = Vector3.Cross(first, second);
        float squared = across.LengthSquared();

        return squared == 0f ? 0f : Vector3.Dot(-Vector3.Cross(through - start, across), second) / squared;
    }

    /// <summary><c>ResolveQuadratic</c> (<c>collisionutils.cpp:1785</c>): of two answers the one inside the quad, or else the one less far out.</summary>
    private static (double S, double T) Resolve(double plusT, double minusT, (float U0, float U1, float V0) edge, float from)
    {
        double plusS = Side(plusT);
        double minusS = Side(minusT);

        if (plusT is >= 0.0 and <= 1.0 && plusS is >= 0.0 and <= 1.0)
        {
            return (plusS, plusT);
        }

        if (minusT is >= 0.0 and <= 1.0 && minusS is >= 0.0 and <= 1.0)
        {
            return (minusS, minusT);
        }

        return Math.Max(Out(plusS), Out(plusT)) > Math.Max(Out(minusS), Out(minusT)) ? (minusS, minusT) : (plusS, plusT);

        double Side(double t)
        {
            double under = (edge.U0 * (1.0 - t)) + (edge.U1 * t);

            return Math.Abs(under) >= 1e-5 ? (from - (edge.V0 * t)) / under : Unknown;
        }

        static double Out(double value) => Math.Abs(value >= 1.0 ? value - 1.0 : value);
    }

    private static Vector3 Way(Vector3 edge) => edge.LengthSquared() > 0f ? Vector3.Normalize(edge) : Vector3.Zero;
}
