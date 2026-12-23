using System;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary><c>Movement Max Velocity</c> — no particle goes further in a step than its speed allows (B984).</summary>
/// <remarks>
/// `C_OP_MaxVelocity::Operate` (`builtin_particle_ops.obj`): <c>d = XYZ − PREV_XYZ;  XYZ = PREV_XYZ + unit( d ) · min( |d|, max · dt )</c>,
/// the unit by one Newton step from <c>rsqrtss</c> with 1e−10 added to the square.
/// </remarks>
public sealed class MovementMaxVelocity : IParticleOperator
{
    /// <inheritdoc/>
    public string Named => "Movement Max Velocity";

    /// <inheritdoc/>
    public void Operate(ParticleStore particles, ParticleFunction parameters, float seconds)
    {
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(parameters);

        float furthest = (float)parameters.Number("Maximum Velocity", 0d) * seconds;

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 before = particles.Previous[index];
            Vector3 moved = particles.Position[index] - before;
            float length = moved.Length();

            particles.Position[index] = before + (moved * (MathF.Min(length, furthest) / MathF.Sqrt((length * length) + 1e-10f)));
        }
    }
}

/// <summary><c>Rotation Basic</c> — turns each particle by its own speed (B984).</summary>
/// <remarks>
/// `CSpinUpdateBase::Operate` (`builtin_particle_ops.obj`): <c>ROTATION += min( dt, curtime − CREATION_TIME ) · strength · ROTATION_SPEED</c>,
/// so a particle born within the step turns for its share of it.
/// </remarks>
public sealed class RotationBasic : IParticleOperator
{
    /// <inheritdoc/>
    public string Named => "Rotation Basic";

    /// <inheritdoc/>
    public void Operate(ParticleStore particles, ParticleFunction parameters, float seconds)
    {
        ArgumentNullException.ThrowIfNull(particles);

        _ = parameters;

        for (int index = 0; index < particles.Count; index++)
        {
            particles.Rotation[index] += MathF.Min(seconds, particles.AgeOf(index)) * particles.Strength * particles.RotationSpeed[index];
        }
    }
}

/// <summary><c>Rotation Orient to 2D Direction</c> — turns each card the way it flies, seen from above (B984).</summary>
/// <remarks>
/// `C_OP_OrientTo2dDirection::Operate` (`builtin_particle_ops.obj`): <c>want = atan2( dy, dx ) + π + "Rotation Offset"</c>, of
/// XYZ − PREV_XYZ, and <c>ROTATION += ( want − ROTATION ) · "Spin Strength"</c>. No step and no operator strength.
/// </remarks>
public sealed class OrientToDirection : IParticleOperator
{
    /// <inheritdoc/>
    public string Named => "Rotation Orient to 2D Direction";

    /// <inheritdoc/>
    public void Operate(ParticleStore particles, ParticleFunction parameters, float seconds)
    {
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(parameters);

        for (int index = 0; index < particles.Count; index++)
        {
            OrientToPoint.Turn(particles, parameters, index, particles.Position[index] - particles.Previous[index]);
        }
    }
}

/// <summary><c>Rotation Orient Relative to CP</c> — turns each card to point away from a control point, seen from above (B984).</summary>
/// <remarks>
/// `C_OP_Orient2DRelToCP::Operate` (`builtin_particle_ops.obj`): <c>want = atan2( dy, dx ) + π + "Rotation Offset"</c>, of the particle from
/// the point as it stands, and <c>ROTATION += ( want − ROTATION ) · "Spin Strength"</c>. No step and no operator strength.
/// </remarks>
internal static class OrientToPoint
{
    /// <summary>The <c>functionName</c> a <c>.pcf</c> uses.</summary>
    public const string Named = "Rotation Orient Relative to CP";

    /// <summary>Turns every particle.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="parameters">The declared function.</param>
    /// <param name="point">The control point it names, where it is now.</param>
    public static void Operate(ParticleStore particles, ParticleFunction parameters, ParticleControlPoint point)
    {
        for (int index = 0; index < particles.Count; index++)
        {
            Turn(particles, parameters, index, particles.Position[index] - point.At);
        }
    }

    /// <summary>One particle's turn toward half a turn past a direction, which <see cref="OrientToDirection"/> shares.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="parameters">The declared function.</param>
    /// <param name="index">Which particle.</param>
    /// <param name="from">The direction, whose z is not read.</param>
    internal static void Turn(ParticleStore particles, ParticleFunction parameters, int index, Vector3 from)
    {
        float offset = float.DegreesToRadians((float)parameters.Number("Rotation Offset", 0d));
        float want = MathF.Atan2(from.Y, from.X) + MathF.PI + offset;

        particles.Rotation[index] += (want - particles.Rotation[index]) * (float)parameters.Number("Spin Strength", 1d);
    }
}

/// <summary><c>Movement Rotate Particle Around Axis</c> — carries every particle round a line through a control point (B984).</summary>
/// <remarks>
/// `C_OP_MovementRotateParticleAroundAxis` (`builtin_particle_ops.obj`): `InitParams` makes the axis a unit; `Operate` turns it by
/// the point's transform with "Use Local Space" (whose y column is LEFT), builds `MatrixBuildRotationAboutAxis( axis, rate · dt )` in
/// degrees, and moves XYZ and PREV_XYZ alike toward where it puts them about the point, by the strength. Both turn, so the
/// particle's own speed turns with it.
/// </remarks>
internal static class RotateAroundAxis
{
    /// <summary>The <c>functionName</c> a <c>.pcf</c> uses.</summary>
    public const string Named = "Movement Rotate Particle Around Axis";

    /// <summary>Turns every particle.</summary>
    /// <param name="particles">The live collection.</param>
    /// <param name="parameters">The declared function.</param>
    /// <param name="seconds">The step.</param>
    /// <param name="point">The control point it names, where it is now.</param>
    public static void Operate(ParticleStore particles, ParticleFunction parameters, float seconds, ParticleControlPoint point)
    {
        Vector4 stated = parameters.Vector("Rotation Axis", new Vector4(0f, 0f, 1f, 0f));
        Vector3 axis = new(stated.X, stated.Y, stated.Z);

        axis /= MathF.Sqrt(axis.LengthSquared() + 1e-10f);

        if (parameters.Number("Use Local Space", 0d) != 0d)
        {
            axis = (point.Forward * axis.X) - (point.Right * axis.Y) + (point.Up * axis.Z);
        }

        (float sine, float cosine) = MathF.SinCos(float.DegreesToRadians((float)parameters.Number("Rotation Rate", 180d) * seconds));

        for (int index = 0; index < particles.Count; index++)
        {
            particles.Position[index] = Turned(particles.Position[index]);
            particles.Previous[index] = Turned(particles.Previous[index]);
        }

        // Rodrigues' formula, which the engine's matrix is written out.
        Vector3 Turned(Vector3 at)
        {
            Vector3 from = at - point.At;
            Vector3 turned = (from * cosine) + (Vector3.Cross(axis, from) * sine) + (axis * (Vector3.Dot(axis, from) * (1f - cosine)));

            return at + ((turned + point.At - at) * particles.Strength);
        }
    }
}
