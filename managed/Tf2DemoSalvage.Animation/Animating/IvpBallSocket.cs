using System;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// A ball-and-socket's rows, built once by slot 3 and reused by every slot-4 sweep — <c>FUN_180038620</c>'s translation block
/// and <c>FUN_180038070</c> (B369, D172).
/// </summary>
/// <remarks>
/// **Read from the disassembly** (2026-09-16), the geometry block at <c>arg2</c>:
/// <code>
/// +0x00  error = anchorB_world − anchorA_world        slot 3 only; slot 4 reuses it
/// +0x10  c_k × armA  (k = the core's three axes)     turns A's core-frame spin into a world velocity at the anchor
/// +0x40  armB × c_k                                   the same for B, negated
/// +0x70  (c_k × armA)_i · invI_A[k]                    A's spin per unit impulse
/// +0xa0  (armB × c_k)_i · invI_B[k]
/// +0xd0  K⁻¹ = (r1×r2, r2×r0, r0×r1) / (r2·(r0×r1)),  K = Σ invI-weighted outer products + invMass on the diagonal
/// rel    = (vA + Σ ωA_k·(c_k × armA)) − vB + Σ ωB_k·(armB × c_k)
/// T      = K⁻¹·((x·invStep)·error − y·rel);   ωA += +0x70·T, vA += invMassA·T;   ωB += +0xa0·T, vB −= invMassB·T
/// </code>
/// <c>c_k</c> is column <c>k</c> of the core's matrix at <c>+0x90</c> and each arm is the anchor's world point less the core's
/// event position at <c>+0xf0</c>. **The spin is the CORE's**, so the impulse's angular half is turned into the core's frame
/// by the columns. *<c>IvpBallSocket.Solve</c> crossed a world arm with the spin as if it were a world vector, and rebuilt the error every sweep.*
///
/// **The anchors are taken in the core's frame**, the object offset already added; the engine composes the offset into the
/// transform's translation first, which differs from this only in rounding. **The determinant is not guarded**: the engine
/// reciprocates it with <c>rcpps</c> and one Newton step, which a plain divide stands in for.
/// </remarks>
public sealed class IvpBallSocketRows
{
    private (float X, float Y, float Z) _error;
    private readonly (float X, float Y, float Z)[] _spinA = new (float, float, float)[3];
    private readonly (float X, float Y, float Z)[] _spinB = new (float, float, float)[3];
    private readonly (float X, float Y, float Z)[] _responseA = new (float, float, float)[3];
    private readonly (float X, float Y, float Z)[] _responseB = new (float, float, float)[3];
    private (float X, float Y, float Z) _inverse0;
    private (float X, float Y, float Z) _inverse1;
    private (float X, float Y, float Z) _inverse2;

    /// <summary>Measures the error and builds the rows — slot 3's half.</summary>
    /// <param name="a">The reference body.</param>
    /// <param name="b">The attached body.</param>
    /// <param name="anchorA">The joint in <paramref name="a"/>'s core frame.</param>
    /// <param name="anchorB">The joint in <paramref name="b"/>'s core frame.</param>
    /// <exception cref="ArgumentNullException">A body is null.</exception>
    public void Build(IvpRigidBody a, IvpRigidBody b, (float X, float Y, float Z) anchorA, (float X, float Y, float Z) anchorB)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        (float X, float Y, float Z) worldA = World(a.CoreMatrix, anchorA);
        (float X, float Y, float Z) worldB = World(b.CoreMatrix, anchorB);

        _error = (worldB.X - worldA.X, worldB.Y - worldA.Y, worldB.Z - worldA.Z);

        (float X, float Y, float Z) row0 = default;
        (float X, float Y, float Z) row1 = default;
        (float X, float Y, float Z) row2 = default;

        Side(a, worldA, _spinA, _responseA, negated: false, ref row0, ref row1, ref row2);
        Side(b, worldB, _spinB, _responseB, negated: true, ref row0, ref row1, ref row2);

        (float X, float Y, float Z) cross01 = Cross(row0, row1);
        float inverse = 1f / Dot(row2, cross01);

        _inverse0 = Scale(Cross(row1, row2), inverse);
        _inverse1 = Scale(Cross(row2, row0), inverse);
        _inverse2 = Scale(cross01, inverse);
    }

    /// <summary>One sweep against the cached rows — slot 4, and the solve half of slot 3.</summary>
    /// <param name="a">The reference body.</param>
    /// <param name="b">The attached body.</param>
    /// <param name="errorGain"><c>+0x150 · x · invStep</c>.</param>
    /// <param name="velocityGain"><c>+0x14c · y</c>.</param>
    /// <exception cref="ArgumentNullException">A body is null.</exception>
    public void Solve(IvpRigidBody a, IvpRigidBody b, float errorGain, float velocityGain)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        // B's rows are `armB × c_k`, so its spin ADDS after its velocity is taken off: `((velA − vB) + ωB.z·row2) + …`.
        (float X, float Y, float Z) omegaB = b.AngularVelocity;
        (float X, float Y, float Z) relative = Add(
            Add(
                Add(Subtract(PointVelocity(a, _spinA), b.Velocity), Scale(_spinB[2], omegaB.Z)),
                Scale(_spinB[1], omegaB.Y)),
            Scale(_spinB[0], omegaB.X));

        (float X, float Y, float Z) combined = (
            (errorGain * _error.X) - (velocityGain * relative.X),
            (errorGain * _error.Y) - (velocityGain * relative.Y),
            (errorGain * _error.Z) - (velocityGain * relative.Z));

        (float X, float Y, float Z) torque = Add(
            Add(Scale(_inverse0, combined.X), Scale(_inverse1, combined.Y)), Scale(_inverse2, combined.Z));

        if (!a.Immovable)
        {
            Apply(a, _responseA, torque, a.InverseMass);
        }

        if (!b.Immovable)
        {
            Apply(b, _responseB, torque, -b.InverseMass);
        }
    }

    /// <summary>One body's rows, and its share of <c>K</c> — zero for a body the <c>0x12</c> flags hold still.</summary>
    private static void Side(
        IvpRigidBody body,
        (float X, float Y, float Z) world,
        (float X, float Y, float Z)[] spin,
        (float X, float Y, float Z)[] response,
        bool negated,
        ref (float X, float Y, float Z) row0,
        ref (float X, float Y, float Z) row1,
        ref (float X, float Y, float Z) row2)
    {
        if (body.Immovable)
        {
            Array.Clear(spin);
            Array.Clear(response);

            return;
        }

        IvpMatrix m = body.CoreMatrix;
        (float X, float Y, float Z) arm = (
            world.X - (float)m.Translation.X, world.Y - (float)m.Translation.Y, world.Z - (float)m.Translation.Z);

        (float X, float Y, float Z)[] columns =
        [
            ((float)m.M0, (float)m.M4, (float)m.M8),
            ((float)m.M1, (float)m.M5, (float)m.M9),
            ((float)m.M2, (float)m.M6, (float)m.M10),
        ];

        (float X, float Y, float Z) inertia = body.InverseInertia;
        float[] perAxis = [inertia.X, inertia.Y, inertia.Z];

        for (int k = 0; k < 3; k++)
        {
            spin[k] = negated ? Cross(arm, columns[k]) : Cross(columns[k], arm);
        }

        for (int k = 0; k < 3; k++)
        {
            response[k] = Scale(spin[k], perAxis[k]);
        }

        row0 = Add(row0, Quadratic(response, spin, 0, body.InverseMass));
        row1 = Add(row1, Quadratic(response, spin, 1, body.InverseMass));
        row2 = Add(row2, Quadratic(response, spin, 2, body.InverseMass));
    }

    /// <summary>Row <c>i</c> of one body's <c>K</c>: <c>Σ_k response_k[i]·spin_k</c>, its inverse mass on the diagonal.</summary>
    private static (float X, float Y, float Z) Quadratic(
        (float X, float Y, float Z)[] response, (float X, float Y, float Z)[] spin, int i, float inverseMass)
    {
        (float X, float Y, float Z) sum = Add(
            Add(Scale(spin[2], Lane(response[2], i)), Scale(spin[1], Lane(response[1], i))),
            Scale(spin[0], Lane(response[0], i)));

        return i switch
        {
            0 => (sum.X + inverseMass, sum.Y, sum.Z),
            1 => (sum.X, sum.Y + inverseMass, sum.Z),
            _ => (sum.X, sum.Y, sum.Z + inverseMass),
        };
    }

    /// <summary>A's world velocity at the anchor: <c>((ω.z·row2 + v) + ω.y·row1) + ω.x·row0</c>.</summary>
    private static (float X, float Y, float Z) PointVelocity(IvpRigidBody body, (float X, float Y, float Z)[] spin)
    {
        (float X, float Y, float Z) omega = body.AngularVelocity;

        return Add(Add(Add(Scale(spin[2], omega.Z), body.Velocity), Scale(spin[1], omega.Y)), Scale(spin[0], omega.X));
    }

    /// <summary>A core's spin and velocity take one impulse: <c>ω_k += Σ_i response_k[i]·T_i</c>.</summary>
    private static void Apply(
        IvpRigidBody body, (float X, float Y, float Z)[] response, (float X, float Y, float Z) torque, float inverseMass)
    {
        (float X, float Y, float Z) omega = body.AngularVelocity;

        body.AngularVelocity = (
            omega.X + Dot(response[0], torque),
            omega.Y + Dot(response[1], torque),
            omega.Z + Dot(response[2], torque));

        (float X, float Y, float Z) v = body.Velocity;

        body.Velocity = (v.X + (inverseMass * torque.X), v.Y + (inverseMass * torque.Y), v.Z + (inverseMass * torque.Z));
    }

    /// <summary>An anchor put into the world: <c>((a.z·c2 + t) + a.y·c1) + a.x·c0</c>, in float.</summary>
    private static (float X, float Y, float Z) World(IvpMatrix m, (float X, float Y, float Z) anchor) =>
        (((anchor.Z * (float)m.M2) + (float)m.Translation.X + (anchor.Y * (float)m.M1)) + (anchor.X * (float)m.M0),
         ((anchor.Z * (float)m.M6) + (float)m.Translation.Y + (anchor.Y * (float)m.M5)) + (anchor.X * (float)m.M4),
         ((anchor.Z * (float)m.M10) + (float)m.Translation.Z + (anchor.Y * (float)m.M9)) + (anchor.X * (float)m.M8));

    private static float Lane((float X, float Y, float Z) v, int i) => i switch { 0 => v.X, 1 => v.Y, _ => v.Z };

    private static float Dot((float X, float Y, float Z) l, (float X, float Y, float Z) r) =>
        ((l.Y * r.Y) + (l.X * r.X)) + (l.Z * r.Z);

    private static (float X, float Y, float Z) Cross((float X, float Y, float Z) l, (float X, float Y, float Z) r) =>
        ((l.Y * r.Z) - (l.Z * r.Y), (l.Z * r.X) - (l.X * r.Z), (l.X * r.Y) - (l.Y * r.X));

    private static (float X, float Y, float Z) Scale((float X, float Y, float Z) v, float s) => (v.X * s, v.Y * s, v.Z * s);

    private static (float X, float Y, float Z) Add((float X, float Y, float Z) l, (float X, float Y, float Z) r) =>
        (l.X + r.X, l.Y + r.Y, l.Z + r.Z);

    private static (float X, float Y, float Z) Subtract((float X, float Y, float Z) l, (float X, float Y, float Z) r) =>
        (l.X - r.X, l.Y - r.Y, l.Z - r.Z);
}
