using System;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Operators that slow, gather or draw particles along, each out of `builtin_particle_ops.obj` (B984).</summary>
internal static class ParticleFollows
{
    /// <summary>`C_OP_DampenToCP`.</summary>
    public const string Dampen = "Movement Dampen Relative to Control Point";

    /// <summary>`C_OP_VelocityMatchingForce`.</summary>
    public const string Matching = "Movement Match Particle Velocities";

    /// <summary>`C_OP_MovementFollowCP`.</summary>
    public const string Follow = "Movement Follow CP";

    /// <summary>`C_OP_DampenToCP::Operate`: the nearer a point, the less of its step a particle keeps.</summary>
    /// <remarks>
    /// <code>
    /// within "falloff range":  s = pow( distance / range, "dampen scale" )
    /// XYZ += ( PREV_XYZ + ( XYZ − PREV_XYZ ) · s − XYZ ) · strength
    /// </code>
    /// </remarks>
    public static void Slow(ParticleStore particles, ParticleFunction one, ParticleControlPoint point)
    {
        float range = (float)one.Number("falloff range", 100d);
        float power = (float)one.Number("dampen scale", 1d);

        if (!(range > 0f))
        {
            return;
        }

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 at = particles.Position[index];
            float distance = Vector3.Distance(at, point.At);

            if (distance <= range)
            {
                Vector3 before = particles.Previous[index];
                Vector3 kept = before + ((at - before) * MathF.Pow(distance / range, power));

                particles.Position[index] = at + ((kept - at) * particles.Strength);
            }
        }
    }

    /// <summary>`C_OP_VelocityMatchingForce::Operate`: every particle turned and paced toward what they all did last step.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared function.</param>
    /// <param name="flock">What the last call answered: the way they went, a unit, and how fast.</param>
    /// <returns>The same for this step, as it was before any was changed.</returns>
    /// <remarks>
    /// <code>
    /// v = ( XYZ − PREV_XYZ ) / dt;   sum v and |v| over all
    /// unless the flock's way is the origin:
    ///     XYZ = PREV_XYZ + unit( lerp( unit( v ), way, direction strength ) ) · lerp( |v|, pace, speed strength ) · dt
    /// way = unit( Σ v );   pace = Σ |v| / count
    /// </code>
    /// </remarks>
    public static (Vector3 Way, float Pace) Match(ParticleStore particles, ParticleFunction one, (Vector3 Way, float Pace) flock)
    {
        float turning = (float)one.Number("Direction Matching Strength", 0.25d);
        float pacing = (float)one.Number("Speed Matching Strength", 0.25d);
        float seconds = particles.LastStep;
        Vector3 sum = Vector3.Zero;
        float paces = 0f;

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 before = particles.Previous[index];
            Vector3 velocity = (particles.Position[index] - before) * (1f / seconds);
            float speed = velocity.Length();

            sum += velocity;
            paces += speed;

            if (flock.Way != Vector3.Zero)
            {
                Vector3 way = Unit(velocity);

                particles.Position[index] = before
                    + (Unit(((flock.Way - way) * turning) + way) * ((((flock.Pace - speed) * pacing) + speed) * seconds));
            }
        }

        // No particle divides 0 by 0 for the pace in the engine; nothing reads it before there is one, but a point it is broadcast to.
        return (Unit(sum), particles.Count == 0 ? 0f : paces / particles.Count);
    }

    /// <summary>`C_OP_MovementFollowCP::Operate`: particles drawn to a point at the point's own speed.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared function.</param>
    /// <param name="point">Control point 0; see the remarks.</param>
    /// <param name="carried">What a parent's particle gave that point.</param>
    /// <remarks>
    /// <code>
    /// speed = |cp velocity|, plus "catch up speed" when that velocity heads from the particle to the point
    /// PREV_XYZ = XYZ;   XYZ += unit( cp − XYZ ) · speed · dt · strength
    /// "lerp to CP radius speed" above 0:  RADIUS moves toward the point's by at most that · dt
    /// "update particle life time":        LIFE_DURATION = the point's, which nothing sets and is 0
    /// </code>
    /// **Each particle's own point is attribute 21, and it is always 0**: `Assign target CP` alone writes it, as the least of its
    /// bounds and `m_nTargetCP`, which nothing in the library or the client sets.
    /// </remarks>
    public static void Chase(ParticleStore particles, ParticleFunction one, ParticleControlPoint point, CarriedPoint carried)
    {
        float pace = carried.Velocity.Length();
        float catching = (float)one.Number("catch up speed", 0d);
        float widening = (float)one.Number("lerp to CP radius speed", 0d) * particles.LastStep;
        bool ends = one.Number("update particle life time", 0d) != 0d;

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 at = particles.Position[index];
            Vector3 to = point.At - at;
            float speed = Vector3.Dot(carried.Velocity, to) > 0f ? pace + catching : pace;

            particles.Previous[index] = at;
            particles.Position[index] = at + (Unit(to) * (speed * particles.LastStep * particles.Strength));

            if (widening > 0f)
            {
                particles.Radius[index] += Math.Clamp(carried.Radius - particles.Radius[index], -widening, widening);
            }

            if (ends)
            {
                particles.Lifetime[index] = 0f;
            }
        }
    }

    private static Vector3 Unit(Vector3 of) => of / MathF.Sqrt(of.LengthSquared() + 1e-10f);
}
