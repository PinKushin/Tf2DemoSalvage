using System;
using System.Numerics;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// Functions that write an attribute from where a control point is, how far, or which way it faces, out of
/// `builtin_initializers.obj` and `builtin_particle_ops.obj` (B984).
/// </summary>
/// <remarks>
/// Each is <see cref="RemapScalar.Target"/>'s clamped line, with an alpha's output bounds clamped to 0..1, and each skips a field the
/// store does not hold: 16, `ALPHA2`, is one, which 26 of these name. A renderer draws `ALPHA` × `ALPHA2` (`s_GenerateData`), so those are drawn without it here: B1033.
///
/// *Not built*: "ensure line of sight" and a "local space CP", which no shipped system sets.
/// </remarks>
internal static class ParticleRemaps
{
    /// <summary>`C_OP_DistanceToCP`.</summary>
    public const string Distance = "Remap Distance to Control Point to Scalar";

    /// <summary>`C_OP_DistanceToCPToVector`.</summary>
    public const string DistanceToTint = "Remap Distance to Control Point to Vector";

    /// <summary>`C_OP_DistanceBetweenCPs`.</summary>
    public const string Between = "Remap Distance Between Two Control Points to Scalar";

    /// <summary>`C_OP_RemapDotProductToScalar`.</summary>
    public const string Facing = "Remap Dot Product to Scalar";

    /// <summary>`C_INIT_DistanceToCPInit`.</summary>
    public const string InitialDistance = "Remap Initial Distance to Control Point to Scalar";

    /// <summary>`C_INIT_RemapCPtoScalar`; the operator of the same name is in no shipped system.</summary>
    public const string PointToScalar = "Remap Control Point to Scalar";

    /// <summary>`C_INIT_RemapCPtoVector`.</summary>
    public const string PointToTint = "Remap Control Point to Vector";

    /// <summary>`C_INIT_RemapScalarToVector`.</summary>
    public const string ScalarToVector = "Remap Scalar to Vector";

    private const int PositionField = 0, TintField = 6;

    /// <summary>`C_OP_DistanceToCP::Operate`: from how far a particle is from a point, by the operator's strength.</summary>
    /// <remarks>"output is scalar of initial random range" scales the value the particle had at SPAWN, where the initializers scale the present one.</remarks>
    public static void ByDistance(ParticleStore particles, ParticleFunction one, ParticleControlPoint point)
    {
        Bounds bounds = new(one, "distance minimum", "distance maximum", 128d);

        if (RemapScalar.Written(particles, bounds.Field) is not { } written)
        {
            return;
        }

        bool scales = one.Number(Scales, 0d) != 0d;
        bool within = one.Number(OnlyWithin, 0d) != 0d;
        float[]? atBirth = scales ? RemapScalar.AtBirth(particles, bounds.Field) : null;

        for (int index = 0; index < particles.Count; index++)
        {
            float distance = Vector3.Distance(point.At, particles.Position[index]);

            if (within && bounds.Excludes(distance))
            {
                continue;
            }

            float value = bounds.Of(distance) * (atBirth?[index] ?? 1f);

            written[index] += (value - written[index]) * particles.Strength;
        }
    }

    /// <summary>`C_OP_DistanceBetweenCPs::Operate`: one distance for all of them.</summary>
    public static void BySpan(ParticleStore particles, ParticleFunction one, ParticleControlPoint from, ParticleControlPoint to)
    {
        Bounds bounds = new(one, "distance minimum", "distance maximum", 128d);

        if (RemapScalar.Written(particles, bounds.Field) is not { } written)
        {
            return;
        }

        float value = bounds.Of(Vector3.Distance(from.At, to.At));
        float[]? atBirth = one.Number(Scales, 0d) != 0d ? RemapScalar.AtBirth(particles, bounds.Field) : null;

        for (int index = 0; index < particles.Count; index++)
        {
            written[index] += ((value * (atBirth?[index] ?? 1f)) - written[index]) * particles.Strength;
        }
    }

    /// <summary>`C_OP_RemapDotProductToScalar::Operate`: from how alike two points' forwards are. It takes no notice of its strength.</summary>
    /// <remarks>*Not built*: "use particle velocity for first input", and the two flags beside it, which no shipped system sets.</remarks>
    public static void ByFacing(ParticleStore particles, ParticleFunction one, ParticleControlPoint first, ParticleControlPoint second)
    {
        Bounds bounds = new(one, "input minimum (-1 to 1)", "input maximum (-1 to 1)", 1d);

        if (RemapScalar.Written(particles, bounds.Field) is not { } written)
        {
            return;
        }

        Array.Fill(written, bounds.Of(Vector3.Dot(first.Forward, second.Forward)), 0, particles.Count);
    }

    /// <summary>`C_OP_DistanceToCPToVector::Operate`: a tint from how far a particle is.</summary>
    public static void TintByDistance(ParticleStore particles, ParticleFunction one, ParticleControlPoint point)
    {
        if ((int)one.Number(OutputField, 3d) != TintField)
        {
            return;
        }

        Bounds bounds = new(one, "distance minimum", "distance maximum", 128d);
        Vector3 least = one.Axes(OutputLeast, Vector3.Zero);
        Vector3 most = one.Axes(OutputMost, Vector3.Zero);
        bool within = one.Number(OnlyWithin, 0d) != 0d;

        for (int index = 0; index < particles.Count; index++)
        {
            float distance = Vector3.Distance(point.At, particles.Position[index]);

            if (within && bounds.Excludes(distance))
            {
                continue;
            }

            Vector3 value = new(
                bounds.Line(distance, least.X, most.X), bounds.Line(distance, least.Y, most.Y), bounds.Line(distance, least.Z, most.Z));
            Vector3 was = particles.Tint[index] / 255f;

            particles.Tint[index] = Tinted(((value - was) * particles.Strength) + was);
        }
    }

    /// <summary>`C_INIT_DistanceToCPInit::InitNewParticlesScalar`: from how far a new particle is from a point as it stands now.</summary>
    public static void BirthDistance(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint now)
    {
        Bounds bounds = new(one, "distance minimum", "distance maximum", 128d);
        float distance = Vector3.Distance(now.At, into.Position[index]);

        if (RemapScalar.Written(into, bounds.Field) is { } written &&
            (one.Number(OnlyWithin, 0d) == 0d || !bounds.Excludes(distance)))
        {
            written[index] = bounds.Of(distance) * (one.Number(Scales, 0d) != 0d ? written[index] : 1f);
        }
    }

    /// <summary>`C_INIT_RemapCPtoScalar::InitNewParticlesScalar`: from one axis of a point where it was at the birth.</summary>
    /// <remarks>*Not built*: the emitter window, which every shipped one leaves open.</remarks>
    public static void BirthPoint(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point)
    {
        Bounds bounds = new(one, "input minimum", "input maximum", 1d);

        if (RemapScalar.Written(into, bounds.Field) is { } written)
        {
            written[index] = bounds.Of(point.At[Math.Clamp((int)one.Number("input field 0-2 X/Y/Z", 0d), 0, 2)])
                * (one.Number(Scales, 0d) != 0d ? written[index] : 1f);
        }
    }

    /// <summary>`C_INIT_RemapCPtoVector::InitNewParticlesScalar`: a tint from the three axes of a point as it stands now — an unusual's color.</summary>
    /// <remarks>*Not built*: the fields beside `TINT_RGB`, with "offset position" and "accelerate position"; every shipped one writes the tint.</remarks>
    public static void BirthTint(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint now)
    {
        if ((int)one.Number(OutputField, 0d) != TintField)
        {
            return;
        }

        Vector3 inLeast = one.Axes("input minimum", Vector3.Zero);
        Vector3 inMost = one.Axes("input maximum", Vector3.Zero);
        Vector3 least = one.Axes(OutputLeast, Vector3.Zero);
        Vector3 most = one.Axes(OutputMost, Vector3.Zero);
        Vector3 value = new(
            RemapScalar.Target(now.At.X, inLeast.X, inMost.X, least.X, most.X),
            RemapScalar.Target(now.At.Y, inLeast.Y, inMost.Y, least.Y, most.Y),
            RemapScalar.Target(now.At.Z, inLeast.Z, inMost.Z, least.Z, most.Z));

        into.Tint[index] = Tinted(one.Number(Scales, 0d) != 0d ? value * (into.Tint[index] / 255f) : value);
    }

    /// <summary>`C_INIT_RemapScalarToVector::InitNewParticlesScalar`: a place about a point, or a tint, from one attribute.</summary>
    /// <remarks>
    /// A place is put about the point as it was at the birth, in its frame when "use local system", and is both XYZ and PREV_XYZ, so
    /// the particle is at rest. **A scalar field is written past itself**: `ROTATION` (4) has one lane, so y and z land on the particles
    /// four and eight on, whose own x then replaces them; what is left is x.
    /// </remarks>
    public static void BirthVector(ParticleFunction one, ParticleStore into, int index, ParticleControlPoint point)
    {
        if (RemapScalar.Read(into, (int)one.Number("input field", 8d), index) is not { } input)
        {
            return;
        }

        float inLeast = (float)one.Number("input minimum", 0d);
        float inMost = (float)one.Number("input maximum", 1d);
        Vector3 least = one.Axes(OutputLeast, Vector3.Zero);
        Vector3 most = one.Axes(OutputMost, Vector3.One);
        Vector3 value = new(
            RemapScalar.Target(input, inLeast, inMost, least.X, most.X),
            RemapScalar.Target(input, inLeast, inMost, least.Y, most.Y),
            RemapScalar.Target(input, inLeast, inMost, least.Z, most.Z));
        int field = (int)one.Number(OutputField, 0d);

        if (field == PositionField)
        {
            into.Position[index] = point.At + (one.Number("use local system", 1d) != 0d ? point.Turned(value) : value);
            into.Previous[index] = into.Position[index];
        }
        else if (field == TintField)
        {
            into.Tint[index] = value * 255f;
        }
        else if (RemapScalar.Written(into, field) is { } written)
        {
            written[index] = value.X;
        }
    }

    private const string OutputField = "output field";
    private const string OutputLeast = "output minimum";
    private const string OutputMost = "output maximum";
    private const string Scales = "output is scalar of initial random range";
    private const string OnlyWithin = "only active within specified distance";

    /// <summary>`TINT_RGB`'s 0..1 clamp, in this store's 0..255.</summary>
    private static Vector3 Tinted(Vector3 value) => Vector3.Clamp(value, Vector3.Zero, Vector3.One) * 255f;

    /// <summary>A remap's input and output bounds, and the field it writes.</summary>
    private readonly struct Bounds
    {
        private readonly float _inLeast, _inMost, _least, _most;

        public Bounds(ParticleFunction one, string least, string most, double furthest)
        {
            Field = (int)one.Number(OutputField, 3d);
            _inLeast = (float)one.Number(least, 0d);
            _inMost = (float)one.Number(most, furthest);
            _least = (float)one.Number(OutputLeast, 0d);
            _most = (float)one.Number(OutputMost, 1d);

            if (RemapScalar.ClampsOutput(Field))
            {
                (_least, _most) = (Math.Clamp(_least, 0f, 1f), Math.Clamp(_most, 0f, 1f));
            }
        }

        public int Field { get; }

        public bool Excludes(float input) => input < _inLeast || input > _inMost;

        public float Of(float input) => Line(input, _least, _most);

        public float Line(float input, float least, float most) => RemapScalar.Target(input, _inLeast, _inMost, least, most);
    }
}
