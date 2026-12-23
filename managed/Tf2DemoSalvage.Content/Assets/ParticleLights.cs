using System;
using System.Globalization;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary><c>Color Light From Control Point</c> — `C_OP_ControlpointLight`: up to four lights added to every particle's color (B984).</summary>
/// <remarks>
/// `InitParams` and `Operate` (`builtin_particle_ops.obj`) over `LightDesc_t` (`lightdesc.cpp`):
/// <code>
/// tint = clamp( tint · "Initial Color Bias" + Σ color / ( c + b · d + a · d² ) ),   d at least 1
/// a, b, c = `SetupNewStyleAttenuation( 50% distance, 0% distance )`
/// </code>
/// **It is the present tint that is added to, and not the initial**, so at a bias of 1 a particle goes on brightening step by step.
///
/// *Not built*: a spot light, a dynamic one, normals and the two clamps to the color, which the four shipped systems all leave off.
/// </remarks>
internal static class ParticleLights
{
    /// <summary>The registered name.</summary>
    public const string Named = "Color Light From Control Point";

    /// <summary>Lights every particle.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="one">The declared function.</param>
    /// <param name="points">The control points.</param>
    public static void Operate(ParticleStore particles, ParticleFunction one, Func<int, ParticleControlPoint> points)
    {
        float bias = (float)one.Number("Initial Color Bias", 0d);

        for (int index = 0; index < particles.Count; index++)
        {
            particles.Tint[index] *= bias;
        }

        for (int number = 1; number <= 4; number++)
        {
            string light = string.Create(CultureInfo.InvariantCulture, $"Light {number}");
            Vector3 color = one.Axes($"{light} Color", Vector3.Zero);

            if (color == Vector3.Zero)
            {
                continue;
            }

            Vector3 at = points((int)one.Number($"{light} Control Point", 0d)).At + one.Axes($"{light} Control Point Offset", Vector3.Zero);
            (float a, float b, float c) = Attenuation(
                (float)one.Number($"{light} 50% Distance", 100d), (float)one.Number($"{light} 0% Distance", 200d));

            for (int index = 0; index < particles.Count; index++)
            {
                float squared = MathF.Max(1f, Vector3.DistanceSquared(at, particles.Position[index]));

                particles.Tint[index] += color / (c + (b * MathF.Sqrt(squared)) + (a * squared));
            }
        }

        for (int index = 0; index < particles.Count; index++)
        {
            particles.Tint[index] = Vector3.Clamp(particles.Tint[index], Vector3.Zero, new Vector3(255f));
        }
    }

    /// <summary>`LightDesc_t::SetupNewStyleAttenuation`: a falloff of 1/2 at one distance and, where the curve allows, 1/256 at the other.</summary>
    /// <param name="half">"50% Distance".</param>
    /// <param name="none">"0% Distance"; twice the other when it is nearer.</param>
    /// <returns>The quadratic, the linear and the constant term.</returns>
    internal static (float A, float B, float C) Attenuation(float half, float none)
    {
        none = none < half ? 2f * half : none;

        (float a, float b, float c) = (0f, 1f, 0f);

        // `SolveInverseQuadraticMonotonic`: 1 at 0, 2 and 256; the middle goes toward the straight line until the curve never falls.
        for (float blend = 0f; blend <= 1f; blend += 0.05f)
        {
            float middle = ((1f - blend) * 2f) + (blend * (1f + (255f * half / none)));
            float det = -half * -none * (half - none);

            if (det == 0f)
            {
                break;
            }

            a = ((none * (middle - 1f)) + (half * -255f)) / det;
            b = ((none * none * (1f - middle)) + (half * half * 255f)) / det;
            c = ((half * half * none) - (half * none * none)) / det;

            if ((2f * a) + b >= 0f)
            {
                break;
            }
        }

        float scale = 2f / (c + (half * (b + (half * a))));

        return (a * scale, b * scale, c * scale);
    }
}
