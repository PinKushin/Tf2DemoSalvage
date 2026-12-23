using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>What an initializer may ask of the collection beside the particle and its control points (B984).</summary>
/// <param name="PreviousPoint">A control point where it stood when the last call ended — `GetControlPointAtPrevTime`.</param>
/// <param name="Parent">The parent collection's particles, or null for a collection with no parent.</param>
/// <param name="Step">`m_flDt`, the sub-step under way; 0 for `SimulateFirstFrame`'s particles.</param>
/// <param name="Cursors">Each `Position From Parent Particles`' next parent particle — its context's one word.</param>
internal sealed record BirthSources(
    Func<int, Vector3> PreviousPoint, ParticleStore? Parent, float Step, Dictionary<ParticleFunction, int> Cursors);

/// <summary>Initializers that place, launch and turn a new particle, each read out of `builtin_initializers.obj` (B984).</summary>
internal static class ParticleBirths
{
    /// <summary>`Velocity Random`.</summary>
    /// <remarks>
    /// `C_INIT_VelocityRandom::InitParams` puts the two speeds in order and notes whether either local speed is not zero;
    /// `InitNewParticlesScalar`:
    /// <code>
    /// v = 0
    /// if ( either local speed ):  v = one query, its SEED COUNTED TWICE, three entries: lerp( min, max ), turned by the point's axes
    /// if ( max speed &gt; 0 ):      v += one query, three entries: lerp( min, max ) on each WORLD axis
    /// PREV_XYZ −= v · m_flPreviousDt
    /// </code>
    /// Local y is LEFT: it is negated before the right axis is taken, where `Position Within Sphere Random` takes it as right. The
    /// random speed is a draw for each axis and not one along a direction, so `random_speed_min` is usually negative.
    /// </remarks>
    public static void Launch(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point, float seconds)
    {
        Vector3 localLeast = Xyz(one.Vector("speed_in_local_coordinate_system_min", default));
        Vector3 localMost = Xyz(one.Vector("speed_in_local_coordinate_system_max", default));
        (float least, float most) = Ordered((float)one.Number("random_speed_min", 0d), (float)one.Number("random_speed_max", 0d));
        Vector3 velocity = Vector3.Zero;

        if (localLeast != Vector3.Zero || localMost != Vector3.Zero)
        {
            Vector3 local = (Drawn(into, unchecked(into.Seed + into.Query())) * (localMost - localLeast)) + localLeast;

            velocity = (point.Forward * local.X) - (point.Right * local.Y) + (point.Up * local.Z);
        }

        if (most > 0f)
        {
            velocity += (Drawn(into, into.Query()) * (most - least)) + new Vector3(least);
        }

        into.Previous[index] -= velocity * seconds;
    }

    /// <summary>`Velocity Inherit from Control Point`: XYZ moved by the point's own move, times `velocity scale`.</summary>
    /// <remarks>
    /// `C_INIT_InheritVelocity`: <c>XYZ += ( cp( CREATION_TIME ) − cp( previous ) ) · scale</c>. PREV_XYZ is left, so the move is also
    /// the particle's first step, and drag scales what is left of it. It is the point's move since the last call and not a speed.
    /// </remarks>
    public static void Inherit(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point, Vector3 previous) =>
        into.Position[index] += (point.At - previous) * (float)one.Number("velocity scale", 1d);

    /// <summary>`Position Within Box Random`: the point plus a draw for each world axis, one query with its seed counted twice.</summary>
    public static void WithinBox(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point)
    {
        Vector3 least = Xyz(one.Vector("min", default));
        Vector3 most = Xyz(one.Vector("max", default));

        into.Position[index] = (Drawn(into, unchecked(into.Seed + into.Query())) * (most - least)) + least + point.At;
        into.Previous[index] = into.Position[index];
    }

    /// <summary>`Position From Parent Particles`.</summary>
    /// <remarks>
    /// `C_INIT_CreateFromParentParticles::InitNewParticlesScalar`:
    /// <code>
    /// no parent:            XYZ = PREV_XYZ = the origin
    /// a parent with none:   LIFE_DURATION = 0
    /// parent particle p:    random ? (int)( rand · count ) : the cursor, from 0 again past the last;  the cursor then follows p
    /// t = clamp( ( CREATION_TIME − ( curtime − dt ) ) / dt )          -- no dt: 1 from curtime on, else 0
    /// XYZ = lerp( p.PREV_XYZ, p.XYZ, t );   PREV_XYZ = XYZ + ( p.PREV_XYZ − XYZ ) · "Inherited Velocity Scale"
    /// </code>
    /// </remarks>
    public static void FromParent(ParticleFunction one, ParticleStore into, int index, BirthSources sources)
    {
        if (sources.Parent is not { } parent)
        {
            into.Position[index] = into.Previous[index] = Vector3.Zero;

            return;
        }

        if (parent.Count == 0)
        {
            into.Lifetime[index] = 0f;

            return;
        }

        int from = sources.Cursors.GetValueOrDefault(one);

        if (one.Number("Random Parent Particle Distribution", 0d) != 0d)
        {
            from = (int)(parent.Count * ParticleRandom.Sample(into.Seed, into.Query(), 0));
        }
        else if (from > parent.Count - 1)
        {
            from = 0;
        }

        sources.Cursors[one] = from + 1;

        float started = into.Age - sources.Step;
        float along = sources.Step > 0f
            ? Math.Clamp((into.Born[index] - started) / sources.Step, 0f, 1f)
            : Reached(into.Born[index], into.Age);
        Vector3 before = parent.Previous[from];
        Vector3 at = before + ((parent.Position[from] - before) * along);

        into.Position[index] = at;
        into.Previous[index] = at + ((before - at) * (float)one.Number("Inherited Velocity Scale", 0d));
    }

    /// <summary>`Rotation Speed Random` — `CAddGeneralRandomRotation`: added to the speed the particle has, in radians a second.</summary>
    /// <remarks>
    /// <code>speed = pow( rand, exponent ) · ( max − min ) + min + constant;   flips by a second query of a half or more: −speed</code>
    /// </remarks>
    public static void Spin(ParticleFunction one, ParticleStore into, int index)
    {
        float least = float.DegreesToRadians((float)one.Number("rotation_speed_random_min", 0d));
        float most = float.DegreesToRadians((float)one.Number("rotation_speed_random_max", 360d));
        float constant = float.DegreesToRadians((float)one.Number("rotation_speed_constant", 0d));
        float drawn = MathF.Pow(ParticleRandom.Sample(into.Seed, into.Query(), 0), (float)one.Number("rotation_speed_random_exponent", 1d));
        float speed = (drawn * (most - least)) + least + constant;

        if (one.Number("randomly_flip_direction", 1d) != 0d && 2f * ParticleRandom.Sample(into.Seed, into.Query(), 0) >= 1f)
        {
            speed = -speed;
        }

        into.RotationSpeed[index] += speed;
    }

    private static float Reached(float born, float now) => born >= now ? 1f : 0f;

    /// <summary>Three entries of the table from a query on, one an axis.</summary>
    private static Vector3 Drawn(ParticleStore into, int query) => new(
        ParticleRandom.Sample(into.Seed, query, 0), ParticleRandom.Sample(into.Seed, query, 1), ParticleRandom.Sample(into.Seed, query, 2));

    private static (float Least, float Most) Ordered(float least, float most) => most < least ? (most, least) : (least, most);

    private static Vector3 Xyz(Vector4 value) => new(value.X, value.Y, value.Z);
}
