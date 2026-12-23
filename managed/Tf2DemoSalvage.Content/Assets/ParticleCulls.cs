using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>The operators that end a particle for where it is or by chance, each out of `builtin_particle_ops.obj` (B984).</summary>
internal static class ParticleCulls
{
    /// <summary>`C_OP_Cull`.</summary>
    public const string Chance = "Cull Random";

    /// <summary>`C_OP_PlaneCull`.</summary>
    public const string Plane = "Cull when crossing plane";

    /// <summary>`C_OP_ModelCull`.</summary>
    public const string Model = "Cull relative to model";

    /// <summary>`C_OP_Cull::Operate`: a share of the particles, each at a moment of its life its id draws.</summary>
    /// <remarks>
    /// <code>
    /// r( 15 ) ≤ "Cull Percentage" · strength,  t = clamp( age / life ) in start..end,
    /// and t ≥ start + ( end − start ) · pow( r( 12 ), exponent ):  killed
    /// </code>
    /// </remarks>
    public static void ByChance(ParticleStore particles, ParticleFunction one)
    {
        float share = (float)one.Number("Cull Percentage", 0.5d) * particles.Strength;
        float start = (float)one.Number("Cull Start Time", 0d);
        float end = (float)one.Number("Cull End Time", 1d);
        float power = (float)one.Number("Cull Time Exponent", 1d);

        for (int index = 0; index < particles.Count; index++)
        {
            float through = Math.Clamp(particles.AgeOf(index) / particles.Lifetime[index], 0f, 1f);

            if (particles.OperatorDraw(index, 15) <= share && start <= through && through <= end &&
                through >= start + ((end - start) * MathF.Pow(particles.OperatorDraw(index, 12), power)))
            {
                particles.Kill(index);
            }
        }

        particles.ApplyKills();
    }

    /// <summary>`C_OP_PlaneCull::Operate`: whatever is behind a plane, whose normal is the world's and not the point's.</summary>
    public static void ByPlane(ParticleStore particles, ParticleFunction one, ParticleControlPoint point)
    {
        Vector3 normal = Vector3.Normalize(one.Axes("Plane Normal", Vector3.UnitZ));
        Vector3 on = point.At - (normal * (float)one.Number("Cull plane offset", 0d));

        for (int index = 0; index < particles.Count; index++)
        {
            if (Vector3.Dot(particles.Position[index] - on, normal) < 0f)
            {
                particles.Kill(index);
            }
        }

        particles.ApplyKills();
    }

    /// <summary>`C_OP_ModelCull::Operate`: whatever is inside the point's model, or outside it.</summary>
    /// <remarks>
    /// Nothing without boxes now and as many last step. Inside is `IsPointInControllingObjectHitBox` (`particlesystemquery.cpp`): a
    /// ray of no length clipped to the entity's hitboxes. *Not built*: its first test, the entity's collision box, which a hitbox
    /// can stand out of, and "use only bounding box", which no shipped system sets.
    /// </remarks>
    public static void ByModel(ParticleStore particles, ParticleFunction one, IReadOnlyList<ModelHitbox> now, IReadOnlyList<ModelHitbox> before)
    {
        if (now.Count == 0 || before.Count != now.Count)
        {
            return;
        }

        bool outside = one.Number("cull outside instead of inside", 0d) != 0d;

        for (int index = 0; index < particles.Count; index++)
        {
            bool inside = false;

            for (int box = 0; box < now.Count && !inside; box++)
            {
                inside = now[box].Holds(particles.Position[index]);
            }

            if (inside != outside)
            {
                particles.Kill(index);
            }
        }

        particles.ApplyKills();
    }
}
