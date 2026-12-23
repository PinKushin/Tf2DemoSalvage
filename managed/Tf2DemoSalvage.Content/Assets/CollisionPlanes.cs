using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// The surfaces about an effect, as the planes its particles meet: `CWorldCollideContextData` (`builtin_constraints.obj`, B984).
/// </summary>
/// <remarks>
/// `CalculatePlanes` traces 1,000 units out from control point 0 plus the constraint's offset, always against `MASK_SOLID`:
/// - mode 1: all 26 ways of −1, 0 and 1 on each axis, again once the point has moved the tolerance from where it last did;
/// - mode 2: once in the collection's life, and **along −x**, where it can only have meant down: the −1000 is written to the first
///   axis. A Valve bug, reproduced.
/// </remarks>
internal sealed class CollisionPlanes
{
    /// <summary>What a line met.</summary>
    /// <param name="Fraction">How far along it.</param>
    /// <param name="Left">What is left of it: `1 − fraction`, or 0 for one that began inside something.</param>
    /// <param name="Normal">The surface's normal.</param>
    internal readonly record struct Hit(float Fraction, float Left, Vector3 Normal);

    private readonly List<(Vector3 Normal, Vector3 On)> _planes = [];
    private bool _asked;
    private float _when = -1f;
    private Vector3 _from;

    /// <summary>`CalculatePlanes`, once a moment.</summary>
    /// <param name="now">The asking collection's `m_flCurTime`.</param>
    /// <param name="mode">1 or 2.</param>
    /// <param name="from">Where to trace from.</param>
    /// <param name="tolerance">How far that may move before mode 1 asks again.</param>
    /// <param name="trace">The world's trace.</param>
    public void Refresh(float now, int mode, Vector3 from, float tolerance, Func<Vector3, Vector3, int, BspTrace> trace)
    {
        if (now.CompareTo(_when) == 0)
        {
            return;
        }

        bool stands = _asked && (mode == 2 || (_when > 0f && Vector3.DistanceSquared(from, _from) < tolerance * tolerance));

        _when = now;

        if (stands)
        {
            return;
        }

        _asked = true;
        _from = from;
        _planes.Clear();

        if (mode == 2)
        {
            Ask(from, new Vector3(-Reach, 0f, 0f), trace);

            return;
        }

        for (int x = -1; x <= 1; x++)
        {
            for (int y = -1; y <= 1; y++)
            {
                for (int z = -1; z <= 1; z++)
                {
                    if (x != 0 || y != 0 || z != 0)
                    {
                        Ask(from, new Vector3(x, y, z) * Reach, trace);
                    }
                }
            }
        }
    }

    /// <summary>`WorldIntersectT` with a cache: the first plane a line goes from the front of to behind.</summary>
    /// <param name="start">The line's start.</param>
    /// <param name="end">Its end.</param>
    /// <returns>What it met, or null.</returns>
    public Hit? Meet(Vector3 start, Vector3 end)
    {
        Hit? first = null;

        foreach ((Vector3 normal, Vector3 on) in _planes)
        {
            float before = Vector3.Dot(normal, start - on);
            float after = Vector3.Dot(normal, end - on);

            if (before >= 0f && after < 0f && before / (before - after) is float along && along < (first?.Fraction ?? 2f))
            {
                first = new Hit(along, MathF.Max(0f, 1f - along), normal);
            }
        }

        return first is { Fraction: < 1f } ? first : null;
    }

    private void Ask(Vector3 from, Vector3 along, Func<Vector3, Vector3, int, BspTrace> trace)
    {
        BspTrace met = trace(from, from + along, ParticleConstraints.MaskSolid);

        if (met.Fraction < 1f)
        {
            _planes.Add((new Vector3(met.Normal.X, met.Normal.Y, met.Normal.Z), from + (along * met.Fraction)));
        }
    }

    private const float Reach = 1000f;
}
