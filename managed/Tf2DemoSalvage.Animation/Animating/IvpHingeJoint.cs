using System;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>One constraint of a group: two bodies, and the two routines the group's solve calls — vtable slots 3 and 4.</summary>
public abstract class IvpJoint
{
    /// <summary>The reference body — for a ragdoll, the child.</summary>
    public required IvpRigidBody BodyA { get; init; }

    /// <summary>The attached body.</summary>
    public required IvpRigidBody BodyB { get; init; }

    /// <summary>Slot 3: measures the joint, builds what a sweep reads and solves once at full weight.</summary>
    /// <param name="psiStep">The PSI event's step.</param>
    /// <param name="inverseStep">Its inverse.</param>
    public abstract void Prepare(float psiStep, float inverseStep);

    /// <summary>Slot 4: one sweep against slot 3's measurements.</summary>
    /// <param name="errorWeight">The weight on the error.</param>
    /// <param name="velocityWeight">The weight on the velocity.</param>
    /// <param name="psiStep">The PSI event's step.</param>
    /// <param name="inverseStep">Its inverse.</param>
    public abstract void Relax(float errorWeight, float velocityWeight, float psiStep, float inverseStep);
}

/// <summary>A joint free about one axis only — every TF2 knee and elbow (B981).</summary>
/// <remarks>
/// **vphysics makes a hinge of a ragdoll joint that declares exactly one range that is not zero wide**: <c>FUN_18000eac0</c> asks
/// <c>FUN_18000cc20</c> first, and one free axis goes to <c>FUN_18000e090</c>, the same constraint
/// <c>CreateHingeConstraint</c> makes (table <c>1800eea20</c>). *Until B981 it was solved as the three-axis joint of
/// <see cref="IvpRagdollJoint"/>*, whose two shut axes then fought any pose the skeleton was in.
///
/// **It holds the pose it was made in.** The pivot is the reference body's origin and the axis its own free axis, both taken into
/// each body's frame at creation (<c>FUN_18003b8d0</c>, <c>FUN_180003360</c>), so a limb seeded off its hinge is not pulled back onto it.
///
/// Five rows solved at once — the pivot's three, and the two turns that would tilt the axis — by inverting their five by five, then
/// the free turn's limit by the ragdoll joint's own twist routine, once a step.
/// </remarks>
public sealed class IvpHingeJoint : IvpJoint
{
    private const int Rows = 5;

    private readonly float[] _error = new float[Rows];
    private readonly float[] _rate = new float[Rows];
    private readonly float[] _mass = new float[Rows * Rows];
    private readonly float[] _inverse = new float[Rows * Rows];
    private readonly Row[] _rowsA = new Row[Rows];
    private readonly Row[] _rowsB = new Row[Rows];

    /// <summary>The pivot in each body's object frame — <c>+0x30</c> and <c>+0x50</c>.</summary>
    public required ((float X, float Y, float Z) A, (float X, float Y, float Z) B) Pivot { get; init; }

    /// <summary>The axis in each body's object frame — <c>+0x40</c> and <c>+0x60</c>.</summary>
    public required ((float X, float Y, float Z) A, (float X, float Y, float Z) B) Axis { get; init; }

    /// <summary>A direction across the axis in each, which the angle is measured between — <c>+0x70</c> and <c>+0x80</c>.</summary>
    public required ((float X, float Y, float Z) A, (float X, float Y, float Z) B) Across { get; init; }

    /// <summary>The free turn's limit — <c>+0x98</c>.</summary>
    public IvpJointAxis Limit { get; } = new();

    /// <summary>One row of a body: its linear direction, its turn in the core's frame, and that turn's response.</summary>
    private readonly record struct Row((float X, float Y, float Z) Linear, (float X, float Y, float Z) Turn, (float X, float Y, float Z) Response);

    /// <summary>Makes the hinge a one-axis ragdoll joint becomes — <c>FUN_18000cc20</c> and <c>FUN_18000e090</c>.</summary>
    /// <param name="reference">The reference body, the child, where it stands now.</param>
    /// <param name="attached">The attached body, where it stands now.</param>
    /// <param name="axis">The free axis in the reference body's frame.</param>
    /// <param name="across">The next axis of the reference body's frame.</param>
    /// <param name="attachedAcross">The same axis through the attached body's constraint frame.</param>
    /// <param name="limit">The free axis's range, in radians.</param>
    /// <returns>The hinge.</returns>
    /// <remarks>*Interpolated:* the binary takes the pivot and axis out through Source's inches and back; the last bits of that trip are not here.</remarks>
    internal static IvpHingeJoint Make(
        IvpRigidBody reference,
        IvpRigidBody attached,
        (float X, float Y, float Z) axis,
        (float X, float Y, float Z) across,
        (float X, float Y, float Z) attachedAcross,
        IvpAxisLimit limit)
    {
        IvpMatrix from = ObjectMatrix(reference);
        IvpMatrix to = ObjectMatrix(attached);
        (float X, float Y, float Z) world = Narrowed(from.Rotate(axis));

        IvpHingeJoint made = new()
        {
            BodyA = reference,
            BodyB = attached,
            Pivot = (Narrowed(from.ToObject(from.Translation)), Narrowed(to.ToObject(from.Translation))),
            Axis = (from.RotateInverseNarrowed(world), to.RotateInverseNarrowed(world)),
            Across = (across, attachedAcross),
        };

        made.Limit.Lower = limit.Minimum;
        made.Limit.Upper = limit.Maximum;

        // `FUN_18003b7d0`: off only for a whole turn, each end within a ten-thousandth of π.
        made.Limit.Limited = MathF.Abs(limit.Minimum + MathF.PI) > WholeTurn || MathF.Abs(limit.Maximum - MathF.PI) > WholeTurn;

        return made;
    }

    private const float WholeTurn = 0.0001f;

    /// <inheritdoc/>
    /// <remarks><c>FUN_18003a740</c>: the limit first, then the five rows, with the errors kept for <see cref="Relax"/>.</remarks>
    public override void Prepare(float psiStep, float inverseStep)
    {
        IvpMatrix a = ObjectMatrix(BodyA);
        IvpMatrix b = ObjectMatrix(BodyB);
        (float X, float Y, float Z) pivotA = Narrowed(a.ToWorld(Pivot.A));
        (float X, float Y, float Z) pivotB = Narrowed(b.ToWorld(Pivot.B));
        (float X, float Y, float Z) axisA = Narrowed(a.Rotate(Axis.A));
        (float X, float Y, float Z) axisB = Narrowed(b.Rotate(Axis.B));
        (float X, float Y, float Z) across = Narrowed(a.Rotate(Across.A));
        (float X, float Y, float Z) third = (
            (axisA.Z * across.Y) - (axisA.Y * across.Z),
            (axisA.X * across.Z) - (axisA.Z * across.X),
            (axisA.Y * across.X) - (axisA.X * across.Y));

        SolveLimit(axisA, across, third, Narrowed(b.Rotate(Across.B)), psiStep, inverseStep);

        (float X, float Y, float Z) armA = FromCore(pivotA, BodyA);
        (float X, float Y, float Z) armB = FromCore(pivotB, BodyB);

        Array.Clear(_mass);
        Build(BodyA, _rowsA, armA, across, third, 1f);
        Build(BodyB, _rowsB, armB, across, third, -1f);

        _error[0] = (pivotB.X - pivotA.X) * inverseStep;
        _error[1] = inverseStep * (pivotB.Y - pivotA.Y);
        _error[2] = inverseStep * (pivotB.Z - pivotA.Z);
        _error[3] = Dot(axisB, third) * inverseStep;
        _error[4] = -(Dot(axisB, across) * inverseStep);

        Invert();
        Push(1f, 1f);
    }

    /// <inheritdoc/>
    /// <remarks><c>FUN_18003b570</c>: the rates again, against slot 3's errors and inverse. **The limit is not solved again.**</remarks>
    public override void Relax(float errorWeight, float velocityWeight, float psiStep, float inverseStep) => Push(errorWeight, velocityWeight);

    private void SolveLimit(
        (float X, float Y, float Z) axis,
        (float X, float Y, float Z) across,
        (float X, float Y, float Z) third,
        (float X, float Y, float Z) attachedAcross,
        float psiStep,
        float inverseStep)
    {
        if (!Limit.Limited)
        {
            return;
        }

        Limit.Angle = MathF.Atan2(Dot(third, attachedAcross), Dot(across, attachedAcross));
        IvpAngularLimit.SolveOverStep(
            BodyA, BodyB, Limit, IvpJacobian.BuildInCore(BodyA, BodyB, axis), psiStep, inverseStep, 1f, IvpAngularLimit.Routine.Bisector);
    }

    /// <summary>One body's five rows, and what they add to the effective mass — <c>FUN_18003a0d0</c> and <c>FUN_18003d320</c>.</summary>
    private void Build(
        IvpRigidBody body,
        Row[] rows,
        (float X, float Y, float Z) arm,
        (float X, float Y, float Z) across,
        (float X, float Y, float Z) third,
        float sign)
    {
        rows[0] = Turned(body, (sign, 0f, 0f), (0f, sign * arm.Z, -(sign * arm.Y)));
        rows[1] = Turned(body, (0f, sign, 0f), (-(sign * arm.Z), 0f, sign * arm.X));
        rows[2] = Turned(body, (0f, 0f, sign), (sign * arm.Y, -(sign * arm.X), 0f));
        rows[3] = Turned(body, default, (across.X * sign, across.Y * sign, across.Z * sign));
        rows[4] = Turned(body, default, (third.X * sign, third.Y * sign, third.Z * sign));

        if (!IsPushed(body))
        {
            return;
        }

        for (int row = 0; row < Rows; row++)
        {
            for (int column = 0; column < Rows; column++)
            {
                _mass[(row * Rows) + column] +=
                    (Dot(rows[row].Linear, rows[column].Linear) * body.InverseMass) + Dot(rows[row].Turn, rows[column].Response);
            }
        }
    }

    private static Row Turned(IvpRigidBody body, (float X, float Y, float Z) linear, (float X, float Y, float Z) turn)
    {
        (float X, float Y, float Z) local = body.CoreMatrix.RotateInverseNarrowed(turn);

        return new Row(
            linear, local, (local.X * body.InverseInertia.X, local.Y * body.InverseInertia.Y, local.Z * body.InverseInertia.Z));
    }

    /// <summary>The rates, the impulse they and the errors ask for, and both bodies moved by it.</summary>
    private void Push(float errorWeight, float velocityWeight)
    {
        Array.Clear(_rate);
        Rate(BodyA, _rowsA);
        Rate(BodyB, _rowsB);

        Span<float> asked = stackalloc float[Rows];
        Span<float> impulse = stackalloc float[Rows];

        for (int row = 0; row < Rows; row++)
        {
            asked[row] = (-velocityWeight * _rate[row]) + (errorWeight * _error[row]);
        }

        for (int column = 0; column < Rows; column++)
        {
            float sum = 0f;

            for (int row = 0; row < Rows; row++)
            {
                sum += asked[row] * _inverse[(row * Rows) + column];
            }

            impulse[column] = sum;
        }

        Move(BodyA, _rowsA, impulse);
        Move(BodyB, _rowsB, impulse);
    }

    private void Rate(IvpRigidBody body, Row[] rows)
    {
        if (!IsPushed(body))
        {
            return;
        }

        for (int row = 0; row < Rows; row++)
        {
            _rate[row] += Dot(rows[row].Linear, body.Velocity) + Dot(rows[row].Turn, body.AngularVelocity);
        }
    }

    /// <summary>The impulse carried into a body's velocities, row by row — <c>FUN_18003d8b0</c>.</summary>
    private static void Move(IvpRigidBody body, Row[] rows, ReadOnlySpan<float> impulse)
    {
        if (!IsPushed(body))
        {
            return;
        }

        for (int row = 0; row < Rows; row++)
        {
            (float X, float Y, float Z) response = rows[row].Response;
            (float X, float Y, float Z) linear = rows[row].Linear;
            float push = impulse[row] * body.InverseMass;

            body.AngularVelocity = (
                (impulse[row] * response.X) + body.AngularVelocity.X,
                (impulse[row] * response.Y) + body.AngularVelocity.Y,
                (impulse[row] * response.Z) + body.AngularVelocity.Z);
            body.Velocity = (
                (push * linear.X) + body.Velocity.X, (push * linear.Y) + body.Velocity.Y, (push * linear.Z) + body.Velocity.Z);
        }
    }

    /// <summary>The five by five inverted by elimination with no pivoting — <c>FUN_18003e790</c>.</summary>
    private void Invert()
    {
        Array.Clear(_inverse);

        for (int row = 0; row < Rows; row++)
        {
            _inverse[(row * Rows) + row] = 1f;
        }

        for (int pivot = 0; pivot < Rows; pivot++)
        {
            float scale = 1f / _mass[(pivot * Rows) + pivot];

            for (int column = pivot; column < Rows; column++)
            {
                _mass[(pivot * Rows) + column] *= scale;
            }

            for (int column = 0; column <= pivot; column++)
            {
                _inverse[(pivot * Rows) + column] *= scale;
            }

            for (int row = pivot + 1; row < Rows; row++)
            {
                Eliminate(row, pivot);
            }
        }

        for (int pivot = Rows - 1; pivot > 0; pivot--)
        {
            for (int row = pivot - 1; row >= 0; row--)
            {
                Eliminate(row, pivot);
            }
        }
    }

    private void Eliminate(int row, int pivot)
    {
        float factor = _mass[(row * Rows) + pivot];

        for (int column = 0; column < Rows; column++)
        {
            _inverse[(row * Rows) + column] -= factor * _inverse[(pivot * Rows) + column];
            _mass[(row * Rows) + column] -= factor * _mass[(pivot * Rows) + column];
        }
    }

    /// <summary>Neither of the core's bits <c>0x12</c>.</summary>
    private static bool IsPushed(IvpRigidBody body) => !body.Immovable && !body.SkipsGravity;

    /// <summary>The object's matrix: its core's, moved by where the object sits in the core — <c>FUN_180032740</c>.</summary>
    private static IvpMatrix ObjectMatrix(IvpRigidBody body) =>
        body.CoreMatrix with { Translation = body.CoreMatrix.ToWorld(body.ObjectOffset) };

    private static (float X, float Y, float Z) FromCore((float X, float Y, float Z) point, IvpRigidBody body)
    {
        (double X, double Y, double Z) core = body.CoreMatrix.Translation;

        return (point.X - (float)core.X, point.Y - (float)core.Y, point.Z - (float)core.Z);
    }

    private static (float X, float Y, float Z) Narrowed((double X, double Y, double Z) wide) => ((float)wide.X, (float)wide.Y, (float)wide.Z);

    private static float Dot((float X, float Y, float Z) left, (float X, float Y, float Z) right) =>
        (left.X * right.X) + (left.Y * right.Y) + (left.Z * right.Z);
}
