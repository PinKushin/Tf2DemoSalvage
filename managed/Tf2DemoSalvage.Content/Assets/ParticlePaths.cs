using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// `Position Along Path Sequential` — `C_INIT_CreateSequentialPath` (`builtin_initializers.obj`): each new particle a step further
/// along the path than the last (B984).
/// </summary>
/// <remarks>
/// `InitializeContextData` and `InitNewParticlesScalar`, with n for "particles to map from start to end":
/// <code>
/// t = 0;  back = −1;  step = n > 1 ? 1 / ( n − 1 ) : 0
/// between pairs:  point = start;  if end − start > 1 and n > 1:  step = pace = ( end − start ) · step
/// each particle:
///     between pairs, when point is not in start .. ( end − start ):     -- against the COUNT of pairs and not the end: Valve's own
///         loop: point = start;   bounce: pace, step and back change sign, point += 2 · pace, t += 2 · step
///         the path runs from (int)point to the one after it
///     t > 1.0000001 or t &lt; 0:   loop, or pairs: t += back;   bounce: step and back change sign, t += 2 · step
///     XYZ = PREV_XYZ = the path at t, at its birth, + 2 · spread · rand − spread, one query, three entries
///     "Save Offset":  HITBOX_RELATIVE_XYZ = ( t, from, to )
///     t += step;   point += pace
/// </code>
/// </remarks>
internal sealed class SequentialPath
{
    /// <summary>The <c>functionName</c> a <c>.pcf</c> uses.</summary>
    public const string Named = "Position Along Path Sequential";

    private readonly bool _pairs, _loops, _saves;
    private readonly int _start, _end;
    private readonly float _spread;
    private float _along, _back = -1f, _step, _point, _walk;

    /// <summary>`InitializeContextData`.</summary>
    /// <param name="one">The declared function.</param>
    public SequentialPath(ParticleFunction one)
    {
        float count = (float)one.Number(ParticlePaths.Count, 100d);

        _pairs = one.Number(ParticlePaths.Pairs, 0d) != 0d;
        _loops = one.Number(ParticlePaths.Loops, 1d) != 0d;
        _saves = one.Number("Save Offset", 0d) != 0d;
        _start = one.PointNumber(PathConstraint.StartPoint);
        _end = one.PointNumber(PathConstraint.EndPoint);
        _spread = (float)one.Number("maximum distance", 0d);
        _step = count > 1f ? 1f / (count - 1f) : 0f;
        _point = _start;

        if (_pairs && _end - _start > 1 && count > 1f)
        {
            _step *= _end - _start;
            _walk = _step;
        }
    }

    /// <summary>Places one new particle.</summary>
    /// <param name="one">The declared function.</param>
    /// <param name="into">The collection.</param>
    /// <param name="index">Which particle.</param>
    /// <param name="points">The control points at its birth.</param>
    public void Place(ParticleFunction one, ParticleStore into, int index, IReadOnlyList<ParticleControlPoint> points)
    {
        int from = _start;
        int to = _end;

        if (_pairs)
        {
            if (_point > _end - _start || _point < _start)
            {
                Wrap();
            }

            from = (int)_point;
            to = from + 1;
        }

        if (_along > PastTheEnd || _along < 0f)
        {
            if (_loops || _pairs)
            {
                _along += _back;
            }
            else
            {
                _step = -_step;
                _back = -_back;
                _along += 2f * _step;
            }
        }

        (Vector3 start, Vector3 mid, Vector3 end) = PathConstraint.PathValues(one, points, into.Seed, PathConstraint.InitialBulge, (from, to));
        int query = into.Query();
        Vector3 jitter = new(
            (2f * _spread * ParticleRandom.Sample(into.Seed, query, 0)) - _spread,
            (2f * _spread * ParticleRandom.Sample(into.Seed, query, 1)) - _spread,
            (2f * _spread * ParticleRandom.Sample(into.Seed, query, 2)) - _spread);

        into.Position[index] = PathConstraint.On(start, mid, end, _along) + jitter;
        into.Previous[index] = into.Position[index];

        if (_saves)
        {
            into.HitboxRelative[index] = new Vector3(_along, from, to);
        }

        _along += _step;
        _point += _walk;
    }

    private void Wrap()
    {
        if (_loops)
        {
            _point = _start;

            return;
        }

        _walk = -_walk;
        _step = -_step;
        _back = -_back;
        _point += 2f * _walk;
        _along += 2f * _step;
    }

    /// <summary>`0x3f800001`, the float after 1.</summary>
    private const float PastTheEnd = 1.0000001f;
}

/// <summary>The two operators that hold particles to a path, out of `builtin_particle_ops.obj` (B984), and the names they share.</summary>
internal static class ParticlePaths
{
    /// <summary>`C_OP_MaintainSequentialPath`.</summary>
    public const string Maintain = "Movement Maintain Position Along Path";

    /// <summary>`C_OP_LockToSavedSequentialPath`.</summary>
    public const string Lock = "Movement Lock to Saved Position Along Path";

    /// <summary>How many particles span a path.</summary>
    public const string Count = "particles to map from start to end";

    /// <summary>Whether it starts again past the end, or turns back.</summary>
    public const string Loops = "restart behavior (0 = bounce, 1 = loop )";

    /// <summary>Whether the path is a chain of one from each point to the next.</summary>
    public const string Pairs = "Use sequential CP pairs between start and end point";

    /// <summary>`C_OP_MaintainSequentialPath::Operate`: every particle put on the path, in turn.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared function.</param>
    /// <param name="points">The control points as they stand now.</param>
    /// <param name="at">Where the last call stopped: which place along the path, and which way. The first is ( 0, 1 ).</param>
    /// <returns>The same after this one, which is not put back to the start between steps.</returns>
    /// <remarks>
    /// <code>
    /// n = "particles to map …";  each particle:
    ///     place ≥ n or &lt; 0:   loop: place = 0;   bounce: way = −way, place = max( 1, (int)min( place, n − 1 ) )
    ///     p = the path at place / ( n − 1 )
    ///     XYZ = p + unit( XYZ − p ) · min( |XYZ − p|, "maximum distance" ) · ( 1 − "cohesion strength" );   PREV_XYZ likewise
    ///     place += way
    /// </code>
    /// *Not built*: "control point movement tolerance" and "use existing particle count", 0 in every shipped one.
    /// </remarks>
    public static (int Place, int Way) Hold(
        ParticleStore particles, ParticleFunction one, IReadOnlyList<ParticleControlPoint> points, (int Place, int Way) at)
    {
        (int place, int way) = at;
        float count = (float)one.Number(Count, 100d);
        float step = count > 1f ? 1f / (count - 1f) : 0f;
        float reach = (float)one.Number("maximum distance", 0d);
        float loose = 1f - (float)one.Number("cohesion strength", 1d);
        bool loops = one.Number(Loops, 1d) != 0d;
        (Vector3 start, Vector3 mid, Vector3 end) = PathConstraint.PathValues(one, points, particles.Seed, PathConstraint.InitialBulge);

        for (int index = 0; index < particles.Count; index++)
        {
            if (place >= count || place < 0)
            {
                if (loops)
                {
                    place = 0;
                }
                else
                {
                    way = -way;
                    place = Math.Max(1, (int)MathF.Min(place, count - 1f));
                }
            }

            Vector3 on = PathConstraint.On(start, mid, end, place * step);

            particles.Position[index] = Near(particles.Position[index], on);
            particles.Previous[index] = Near(particles.Previous[index], on);
            place += way;
        }

        return (place, way);

        Vector3 Near(Vector3 from, Vector3 on)
        {
            Vector3 away = from - on;
            float squared = away.LengthSquared();

            return on + (away * (MathF.Min(MathF.Sqrt(squared), reach) * loose / MathF.Sqrt(squared + 1e-10f)));
        }
    }

    /// <summary>`C_OP_LockToSavedSequentialPath::Operate`: particles carried as the path they were born on moves.</summary>
    /// <param name="particles">The live collection; `Position Along Path Sequential` saved where each was born.</param>
    /// <param name="one">The declared function.</param>
    /// <param name="points">The control points as they stand now.</param>
    /// <param name="before">The same where the last call left them, for the first call's own past.</param>
    /// <param name="saved">The paths the last call read, by pair; empty on the first. Left holding this one's.</param>
    /// <remarks>
    /// <code>
    /// carried = ( the path now at t − the path then at t ) · min( curtime − born, dt ) / dt;   XYZ and PREV_XYZ += carried
    /// </code>
    /// The path then is the last call's, or at first the points' at curtime − dt.
    /// </remarks>
    public static void Carry(
        ParticleStore particles,
        ParticleFunction one,
        IReadOnlyList<ParticleControlPoint> points,
        IReadOnlyList<ParticleControlPoint> before,
        List<(Vector3 Start, Vector3 Mid, Vector3 End)> saved)
    {
        int start = one.PointNumber(PathConstraint.StartPoint);
        int end = one.PointNumber(PathConstraint.EndPoint, 1);
        bool pairs = one.Number(Pairs, 0d) != 0d;
        int count = pairs ? Math.Max(1, end - start) : 1;
        float seconds = particles.LastStep;
        Span<(Vector3 Start, Vector3 Mid, Vector3 End)> now = stackalloc (Vector3, Vector3, Vector3)[count];

        for (int pair = 0; pair < count; pair++)
        {
            now[pair] = Values(points, pair);

            if (saved.Count <= pair)
            {
                saved.Add(Values(before, pair));
            }
        }

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 place = particles.HitboxRelative[index];
            int pair = Math.Clamp((int)MathF.Max(place.Y - start, 0f), 0, count - 1);
            Vector3 carried = (PathConstraint.On(now[pair].Start, now[pair].Mid, now[pair].End, place.X)
                    - PathConstraint.On(saved[pair].Start, saved[pair].Mid, saved[pair].End, place.X))
                * (MathF.Min(particles.AgeOf(index), seconds) / seconds);

            particles.Position[index] += carried;
            particles.Previous[index] += carried;
        }

        for (int pair = 0; pair < count; pair++)
        {
            saved[pair] = now[pair];
        }

        (Vector3 Start, Vector3 Mid, Vector3 End) Values(IReadOnlyList<ParticleControlPoint> at, int pair) =>
            PathConstraint.PathValues(one, at, particles.Seed, PathConstraint.InitialBulge, pairs ? (start + pair, start + pair + 1) : (start, end));
    }
}
