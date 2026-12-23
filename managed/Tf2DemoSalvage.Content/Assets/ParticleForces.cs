using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>What a definition's `forces` push its particles with, summed for `Movement Basic` (B984).</summary>
/// <remarks>
/// **`AddForces` of each generator, read out of `particles.lib`** (`builtin_particle_forces.obj`), called by
/// `C_OP_BasicMovement::Operate` for each whose window is open, into one acceleration a particle that starts at `gravity`:
/// <code>
/// random force:    a += rand · ( max − min ) + min, each axis its own draw, every frame                       -- times strength
/// Pull towards:    d = XYZ − cp( curtime );  a −= amount · ( d / |d| ) · |d|^( −falloff ), none within FLT_EPSILON
/// twist around:    r = unit( XYZ − cp0( curtime ) );  r −= r · ( r · axis );  a += unit( r ) × axis · amount, none within FLT_EPSILON
/// </code>
/// **The twist takes from r a multiple of ITSELF** where the part along the axis was meant, so r keeps its direction and a particle
/// far along the axis is pushed less than one beside it. A Valve bug, reproduced (`MULPS` at +0x2a2, +0x2ad and +0x2b7).
/// The pull's exponent is `(int)( −4 · falloff power )` quarters. **The random draws come from the global SIMD stream**
/// (`RandSIMD`), which no replay can reproduce, so they are keyed by particle and step (D136), as `Movement Lock`'s are.
/// </remarks>
internal static class ParticleForces
{
    /// <summary>Channels of <see cref="ParticleRandom"/> the random force's first draw takes; the next two follow.</summary>
    private const int RandomDraw = 141;

    /// <summary>Sums every open force into the store's accelerations, or leaves none when the definition declares none.</summary>
    /// <param name="forces">The definition's forces.</param>
    /// <param name="particles">The store.</param>
    /// <param name="points">The control points by number.</param>
    public static void Sum(IReadOnlyList<ParticleFunction> forces, ParticleStore particles, Func<int, ParticleControlPoint> points)
    {
        particles.ClearForces(forces.Count > 0);

        for (int index = 0; index < forces.Count; index++)
        {
            ParticleFunction force = forces[index];
            float strength = force.Window.Strength(particles.Age);

            if (!(strength > 0f))
            {
                continue;
            }

            switch (force.Function)
            {
                case "random force":
                    Randomly(force, particles, strength, index);
                    break;

                case "Pull towards control point":
                    Pull(force, particles, strength, points(Math.Clamp((int)force.Number("control point number", 0d), 0, 63)).At);
                    break;

                case "twist around axis":
                    Twist(force, particles, strength, points(0));
                    break;

                default:
                    break;
            }
        }
    }

    private static void Randomly(ParticleFunction force, ParticleStore particles, float strength, int which)
    {
        Vector3 least = Xyz(force.Vector("min force", default)) * strength;
        Vector3 most = Xyz(force.Vector("max force", default)) * strength;

        for (int index = 0; index < particles.Count; index++)
        {
            int id = particles.Id[index] + (particles.Steps * 3);
            int draw = RandomDraw + (which * 3);
            Vector3 drawn = new(
                ParticleRandom.Sample(particles.Seed, id, draw),
                ParticleRandom.Sample(particles.Seed, id, draw + 1),
                ParticleRandom.Sample(particles.Seed, id, draw + 2));

            particles.Force[index] += (drawn * (most - least)) + least;
        }
    }

    private static void Pull(ParticleFunction force, ParticleStore particles, float strength, Vector3 toward)
    {
        float amount = -((float)force.Number("amount of force", 0d) * strength);
        int quarters = (int)((float)force.Number("falloff power", 2d) * -4f);

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 away = particles.Position[index] - toward;
            float distance = away.Length();

            if (distance > Tf2DemoSalvage.Core.ValveFloat.FltEpsilon)
            {
                particles.Force[index] += away * (amount / distance * ParticleMath.Power(distance, quarters));
            }
        }
    }

    private static void Twist(ParticleFunction force, ParticleStore particles, float strength, ParticleControlPoint about)
    {
        Vector3 axis = Xyz(force.Vector("twist axis", new Vector4(0f, 0f, 1f, 0f)));

        // `TransformAxis` (`particles.h:1642-1654`): x is the point's RIGHT and y its forward.
        if (force.Number("object local space axis 0/1", 0d) != 0d)
        {
            axis = (axis.X * about.Right) + (axis.Y * about.Forward) + (axis.Z * about.Up);
        }

        axis = Vector3.Normalize(axis);
        float amount = (float)force.Number("amount of force", 0d) * strength;

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 radial = particles.Position[index] - about.At;

            if (!(radial.LengthSquared() > Tf2DemoSalvage.Core.ValveFloat.FltEpsilon))
            {
                continue;
            }

            radial = Vector3.Normalize(radial);
            radial -= radial * Vector3.Dot(radial, axis);

            if (radial.LengthSquared() > Tf2DemoSalvage.Core.ValveFloat.FltEpsilon)
            {
                particles.Force[index] += Vector3.Cross(Vector3.Normalize(radial), axis) * amount;
            }
        }
    }

    private static Vector3 Xyz(Vector4 value) => new(value.X, value.Y, value.Z);
}
