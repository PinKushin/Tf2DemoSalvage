using System;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Initializers that read <see cref="ValveNoise"/> where and when a particle is born, out of `builtin_initializers.obj` (B984).</summary>
/// <remarks>
/// <code>
/// p = ( XYZ + spatial offset ) · spatial scale + ( CREATION_TIME + time offset ) · time scale, the time added to every axis
/// n = noise( p );  absolute: |n|, spread over the whole of min..max and not the half;  inverted: 1 − n
/// value = ( max − min ) · half · n + min + ( max − min ) · ( 1 − half )          -- half ½, or 1 for an absolute one
/// </code>
/// *Not reproduced*: `Remap Noise to Scalar`'s "world time noise coordinate scale", which reads the machine's clock and is 0 in every
/// shipped system.
/// </remarks>
internal static class ParticleNoise
{
    /// <summary>`Velocity Noise` — `C_INIT_InitialVelocityNoise`: a noise for each axis, taken off PREV_XYZ as `Velocity Random` does.</summary>
    /// <remarks>The second and third noises are the first point moved by constants, added in single precision as the engine adds them.</remarks>
    public static void Launch(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point, float seconds)
    {
        Vector3 at = Where(
            into,
            index,
            Xyz(one.Vector("Spatial Coordinate Offset", default)),
            (float)one.Number("Spatial Noise Coordinate Scale", 0.01d),
            (float)one.Number("Time Coordinate Offset", 0d),
            (float)one.Number("Time Noise Coordinate Scale", 1d));
        Vector4 absolute = one.Vector("Absolute Value", default);
        Vector4 inverted = one.Vector("Invert Abs Value", default);
        Vector4 least = one.Vector("output minimum", default);
        Vector4 most = one.Vector("output maximum", new Vector4(1f, 1f, 1f, 0f));
        Vector3 second = at + SecondAxis;
        Vector3 third = second + ThirdAxis;
        Vector3 velocity = new(
            Spread(ValveNoise.At(at), absolute.X != 0f, inverted.X != 0f, least.X, most.X),
            Spread(ValveNoise.At(second), absolute.Y != 0f, inverted.Y != 0f, least.Y, most.Y),
            Spread(ValveNoise.At(third), absolute.Z != 0f, inverted.Z != 0f, least.Z, most.Z));

        if (one.Number("Apply Velocity in Local Space (0/1)", 0d) != 0d)
        {
            velocity = (point.Forward * velocity.X) - (point.Right * velocity.Y) + (point.Up * velocity.Z);
        }

        into.Previous[index] -= velocity * seconds;
    }

    /// <summary>`Remap Noise to Scalar` — `C_INIT_CreationNoise`: one attribute, an angle's bounds in degrees, an alpha's clamped.</summary>
    public static void Remap(ParticleFunction one, ParticleStore into, int index)
    {
        int field = (int)one.Number("output field", 3d);

        if (field is < 0 or > 31 || RemapScalar.Written(into, field) is not { } written)
        {
            return;
        }

        float least = (float)one.Number("output minimum", 0d);
        float most = (float)one.Number("output maximum", 1d);

        // ROTATION and YAW, `0x1010`.
        if (((1 << field) & 0x1010) != 0)
        {
            (least, most) = (float.DegreesToRadians(least), float.DegreesToRadians(most));
        }

        float value = Spread(
            ValveNoise.At(Where(
                into,
                index,
                Xyz(one.Vector("spatial coordinate offset", default)),
                (float)one.Number("spatial noise coordinate scale", 0.001d),
                (float)one.Number("time coordinate offset", 0d),
                (float)one.Number("time noise coordinate scale", 0.1d))),
            one.Number("absolute value", 0d) != 0d,
            one.Number("invert absolute value", 0d) != 0d,
            least,
            most);

        written[index] = RemapScalar.ClampsOutput(field) ? Math.Clamp(value, 0f, 1f) : value;
    }

    /// <summary>`Lifetime Pre-Age Noise` — `C_INIT_AgeNoise`: a new particle is made older by a share of its life.</summary>
    /// <remarks><code>CREATION_TIME −= clamp( value ) · LIFE_DURATION</code>, the value `Remap Noise to Scalar`'s with bounds of its own.</remarks>
    public static void Age(ParticleFunction one, ParticleStore into, int index)
    {
        float share = Spread(
            ValveNoise.At(Where(
                into,
                index,
                one.Axes("spatial coordinate offset", Vector3.Zero),
                (float)one.Number("spatial noise coordinate scale", 1d),
                (float)one.Number("time coordinate offset", 0d),
                (float)one.Number("time noise coordinate scale", 1d))),
            one.Number("absolute value", 0d) != 0d,
            one.Number("invert absolute value", 0d) != 0d,
            (float)one.Number("start age minimum", 0d),
            (float)one.Number("start age maximum", 1d));

        into.Born[index] -= Math.Clamp(share, 0f, 1f) * into.Lifetime[index];
    }

    /// <summary>`emit noise`'s rate — the head of `C_OP_NoiseEmitter::Emit` (`builtin_particle_emitters.obj`): a noise of the clock alone.</summary>
    /// <param name="one">The declared emitter.</param>
    /// <param name="now">`m_flCurTime`.</param>
    /// <returns>Particles a second, not below 0.</returns>
    /// <remarks>*Not reproduced*: "world time noise coordinate scale", which reads the machine's clock and is 0 in every shipped system.</remarks>
    public static float Rate(ParticleFunction one, float now) => MathF.Max(
        0f,
        Spread(
            ValveNoise.At(new Vector3((now + (float)one.Number("time coordinate offset", 0d)) * (float)one.Number("time noise coordinate scale", 0.1d))),
            one.Number("absolute value", 0d) != 0d,
            one.Number("invert absolute value", 0d) != 0d,
            (float)one.Number("emission minimum", 0d),
            (float)one.Number("emission maximum", 100d)));

    /// <summary>The second and third axes' noises are the first's place moved by constants, added in single precision as the engine adds them.</summary>
    internal static readonly Vector3 SecondAxis = new(100000.5f, 300000.25f, 9000001f), ThirdAxis = new(110000.25f, 310000.75f, 9100000f);

    private static Vector3 Where(ParticleStore into, int index, Vector3 offset, float scale, float timeOffset, float timeScale) =>
        ((into.Position[index] + offset) * scale) + new Vector3((into.Born[index] + timeOffset) * timeScale);

    private static float Spread(float noise, bool absolute, bool inverted, float least, float most)
    {
        float half = absolute ? 1f : 0.5f;
        float value = absolute ? MathF.Abs(noise) : noise;

        return ((inverted ? 1f - value : value) * (most - least) * half) + ((1f - half) * (most - least)) + least;
    }

    private static Vector3 Xyz(Vector4 value) => new(value.X, value.Y, value.Z);
}

/// <summary><c>Noise Scalar</c> — an attribute set from the noise where each particle is (B984).</summary>
/// <remarks>
/// `C_OP_Noise::Operate` (`builtin_particle_ops.obj`): <c>field = noise( XYZ · scale ) · ( max − min ) / 2 + ( max + min ) / 2</c>, a rotation's
/// or a yaw's bounds in degrees. No clamp, and no operator strength.
/// </remarks>
public sealed class NoiseScalar : IParticleOperator
{
    /// <inheritdoc/>
    public string Named => "Noise Scalar";

    /// <inheritdoc/>
    public void Operate(ParticleStore particles, ParticleFunction parameters, float seconds)
    {
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(parameters);

        int field = (int)parameters.Number("output field", 3d);

        if (RemapScalar.Written(particles, field) is not { } written)
        {
            return;
        }

        float unit = field is 4 or 12 ? MathF.PI / 180f : 1f;
        float least = (float)parameters.Number("output minimum", 0d) * unit;
        float half = (((float)parameters.Number("output maximum", 1d) * unit) - least) * 0.5f;
        float scale = (float)parameters.Number("noise coordinate scale", 0.1d);

        for (int index = 0; index < particles.Count; index++)
        {
            written[index] = (ValveNoise.At(particles.Position[index] * scale) * half) + half + least;
        }
    }
}

/// <summary><c>Noise Vector</c> — `C_OP_VectorNoise`, <see cref="NoiseScalar"/>'s line for each axis; one shipped use, a tint (B984).</summary>
public sealed class NoiseVector : IParticleOperator
{
    /// <inheritdoc/>
    public string Named => "Noise Vector";

    /// <inheritdoc/>
    public void Operate(ParticleStore particles, ParticleFunction parameters, float seconds)
    {
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(parameters);

        if ((int)parameters.Number("output field", 6d) != 6)
        {
            return;
        }

        Vector3 least = parameters.Axes("output minimum", Vector3.Zero);
        Vector3 half = (parameters.Axes("output maximum", Vector3.One) - least) * 0.5f;
        float scale = (float)parameters.Number("noise coordinate scale", 0.1d);

        for (int index = 0; index < particles.Count; index++)
        {
            Vector3 at = particles.Position[index] * scale;
            Vector3 second = at + ParticleNoise.SecondAxis;
            Vector3 noise = new(ValveNoise.At(at), ValveNoise.At(second), ValveNoise.At(second + ParticleNoise.ThirdAxis));

            particles.Tint[index] = ((noise * half) + half + least) * 255f;
        }
    }
}

/// <summary><c>Oscillate Vector</c> — nudges each axis of an attribute along its own wave (B984).</summary>
/// <remarks>
/// `C_OP_OscillateVector::Operate` (`builtin_particle_ops.obj`) is <see cref="OscillateScalar"/> an axis at a time, with entries of its
/// own: the window's start 11 and end 12, the frequencies 8, 12 and 15, the rates 3, 7 and 9. **The second frequency is drawn from
/// the entry the end was.** The color alone is clamped, to 0..1 of the engine's units.
///
/// **A scalar attribute is written past itself**: 307 shipped uses name field 4, `ROTATION`, which has one lane where a vector has
/// three, so its stride divides to nothing and every block of four writes the FIRST three blocks of rotations: x to the first
/// four particles, y to the next, z to the third four. A Valve bug, reproduced.
/// </remarks>
public sealed class OscillateVector : IParticleOperator
{
    private const int PositionField = 0, PreviousField = 2, RotationField = 4, TintField = 6;

    /// <inheritdoc/>
    public string Named => "Oscillate Vector";

    /// <inheritdoc/>
    public void Operate(ParticleStore particles, ParticleFunction parameters, float seconds)
    {
        ArgumentNullException.ThrowIfNull(particles);
        ArgumentNullException.ThrowIfNull(parameters);

        int field = (int)parameters.Number("oscillation field", PositionField);
        Vector3 rate = Xyz(parameters.Vector("oscillation rate min", default));
        Vector3 rateWidth = Xyz(parameters.Vector("oscillation rate max", default)) - rate;
        Vector3 frequency = Xyz(parameters.Vector("oscillation frequency min", new Vector4(1f, 1f, 1f, 0f)));
        Vector3 frequencyWidth = Xyz(parameters.Vector("oscillation frequency max", new Vector4(1f, 1f, 1f, 0f))) - frequency;
        float startLeast = (float)parameters.Number("start time min", 0d);
        float startWidth = (float)parameters.Number("start time max", 0d) - startLeast;
        float endLeast = (float)parameters.Number("end time min", 1d);
        float endWidth = (float)parameters.Number("end time max", 1d) - endLeast;
        float multiplier = (float)parameters.Number("oscillation multiplier", 2d);
        float phase = (float)parameters.Number("oscillation start phase", 0.5d);
        bool proportional = parameters.Number(ParticleMath.Proportional, 1d) != 0d;
        bool windowProportional = parameters.Number("start/end proportional", 1d) != 0d;
        float clock = (multiplier * particles.Age) + phase;

        for (int index = 0; index < particles.Count; index++)
        {
            float lifetime = particles.Lifetime[index];
            float through = AlphaFadeAndDecay.Reciprocal(lifetime) * particles.AgeOf(index);
            float now = windowProportional ? through : particles.AgeOf(index);
            float start = (particles.OperatorDraw(index, 11) * startWidth) + startLeast;
            float end = (particles.OperatorDraw(index, 12) * endWidth) + endLeast;

            if (!(lifetime > 0f && start <= now && now < end))
            {
                continue;
            }

            Vector3 drawnFrequency = (Drawn(particles, index, 8, 12, 15) * frequencyWidth) + frequency;
            Vector3 drawnRate = (Drawn(particles, index, 3, 7, 9) * rateWidth) + rate;
            Vector3 argument = proportional ? (through * multiplier * drawnFrequency) + new Vector3(phase) : drawnFrequency * clock;
            Vector3 moved = new Vector3(OscillateScalar.Wave(argument.X), OscillateScalar.Wave(argument.Y), OscillateScalar.Wave(argument.Z))
                * drawnRate * (particles.Strength * seconds);

            Add(particles, field, index, moved);
        }
    }

    private static void Add(ParticleStore particles, int field, int index, Vector3 moved)
    {
        switch (field)
        {
            case PositionField:
                particles.Position[index] += moved;
                break;

            case PreviousField:
                particles.Previous[index] += moved;
                break;

            case TintField:
                particles.Tint[index] = Vector3.Clamp(particles.Tint[index] + (moved * 255f), Vector3.Zero, new Vector3(255f));
                break;

            case RotationField:
                int lane = index & 3;
                Nudge(particles, lane, moved.X);
                Nudge(particles, lane + 4, moved.Y);
                Nudge(particles, lane + 8, moved.Z);
                break;

            default:
                break;
        }
    }

    private static void Nudge(ParticleStore particles, int slot, float turned)
    {
        if (slot < particles.Count)
        {
            particles.Rotation[slot] += turned;
        }
    }

    private static Vector3 Drawn(ParticleStore particles, int index, int x, int y, int z) =>
        new(particles.OperatorDraw(index, x), particles.OperatorDraw(index, y), particles.OperatorDraw(index, z));

    private static Vector3 Xyz(Vector4 value) => new(value.X, value.Y, value.Z);
}
