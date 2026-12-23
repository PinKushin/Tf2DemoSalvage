using System;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// A constraint frame's three axes, in the engine's own permutation (B58, D146).
/// </summary>
/// <remarks>
/// **The order is chosen mechanically, not by index.** `FUN_1800393d0` picks the primary as the
/// axis whose rotation moves the two anchors most — weighted by each body's inverse mass at
/// `core+0x4c` — and then orders the remaining two by how wide their declared range is. Naming the
/// slots rather than indexing them is what stops the three from being quietly shuffled, which is a
/// mistake nothing in the output would report.
/// </remarks>
/// <param name="Primary">The axis the twist is measured about.</param>
/// <param name="Narrower">The swing axis with the smaller declared range.</param>
/// <param name="Wider">The swing axis with the larger.</param>
public readonly record struct IvpConstraintFrame(
    (float X, float Y, float Z) Primary,
    (float X, float Y, float Z) Narrower,
    (float X, float Y, float Z) Wider)
{
    /// <summary>The frame a TF2 ragdoll's REFERENCE side carries — <c>ragdoll_shared.cpp:245</c>.</summary>
    public static IvpConstraintFrame Identity => new((1f, 0f, 0f), (0f, 1f, 0f), (0f, 0f, 1f));
}

/// <summary>
/// One ragdoll joint: two frames, three limits, and the three quantities they clamp (B58, D146).
/// </summary>
/// <remarks>
/// **Only ONE of a joint's three limits is an angle**, which is the single most surprising thing
/// read out of `vphysics.dll` and the reason this type exists rather than three copies of one axis:
/// `FUN_180038620` writes four lanes at `geom+0x100` and two dumped masks pick a different quantity
/// per lane — `−atan2(…)` for the twist, and two DOT PRODUCTS for the other two.
///
/// **The two frames are `constraintToReference` and `constraintToAttached`**, copied into the
/// constraint by `FUN_1800393d0` and rotated per body by `FUN_180038620`. Shipping both is what
/// makes each constraint axis map to the SAME world vector through either body at the bind pose —
/// which is why the bind pose reads `0`, `0`, `1` and why that is a usable control.
///
/// **The rows are stored in the engine's own permutation**, chosen mechanically rather than by
/// index: `FUN_1800393d0` picks the primary as the axis whose rotation moves the two anchors most
/// (weighted by each body's inverse mass at `core+0x4c`), then orders the other two by range. So
/// slot 0 is the primary, slot 1 the narrower swing, slot 2 the wider.
///
/// **Checked against the shipped DLL** joint by joint and angle by angle (`vphysics-drop corpse … sweep`, B981).
/// </remarks>
public sealed class IvpRagdollConstraint
{
    /// <summary>The reference body's constraint axes — <c>constraintToReference</c>.</summary>
    public required IvpConstraintFrame FrameA { get; init; }

    /// <summary>The attached body's constraint axes — <c>constraintToAttached</c>.</summary>
    public required IvpConstraintFrame FrameB { get; init; }

    /// <summary>The twist limit — the block at <c>constraint+0xb0</c>.</summary>
    public IvpJointAxis Twist { get; } = new();

    /// <summary>The cone limit — <c>constraint+0xcc</c>, measured as a COSINE.</summary>
    public IvpJointAxis Cone { get; } = new();

    /// <summary>The swing limit — <c>constraint+0xe8</c>, measured as a SINE.</summary>
    public IvpJointAxis Swing { get; } = new();

    /// <summary>Reads the three deflections off the two bodies.</summary>
    /// <param name="a">The reference body.</param>
    /// <param name="b">The attached body.</param>
    /// <exception cref="ArgumentNullException">Either body is null.</exception>
    /// <remarks>
    /// **The twist is built from three vectors and none of them is a joint axis on its own:**
    ///
    /// <code>
    /// m = normalise( A[primary]_world + B[primary]_world )   // the BISECTOR, cached at geom+0x110
    /// p = normalise( A[wider]_world × m )
    /// q = B[wider]_world
    /// twist = −atan2( q·p , q·(p×m) )
    /// </code>
    ///
    /// **`geom+0x110` was written up as the joint's anchor and is not** — it is this bisector, and
    /// it is the axis `FUN_180036f80` builds its Jacobian around. The anchors are elsewhere, at
    /// `constraint+0x60` and `+0xa0`.
    ///
    /// **The two dots are taken against the same vector**, body B's primary axis, which is what
    /// makes one of them a cosine and the other a sine: dotted with A's primary they measure the
    /// angle between the same axis seen two ways, and with A's wider swing they measure a
    /// perpendicular.
    ///
    /// **Off the rotation the PSI stands at**: the engine turns the frames through the matrix at <c>core+0x90</c> (`FUN_180037620`),
    /// which a PSI rebuilds from <c>+0x1a0</c>, not from <c>+0x180</c>, a step behind.
    /// </remarks>
    public void Measure(IvpRigidBody a, IvpRigidBody b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        Measure(a.WorkingOrientation, b.WorkingOrientation);
    }

    private void Measure((double X, double Y, double Z, double W) a, (double X, double Y, double Z, double W) b)
    {
        (float X, float Y, float Z) primaryA = IvpQuaternion.Rotate(a, FrameA.Primary);
        (float X, float Y, float Z) widerA = IvpQuaternion.Rotate(a, FrameA.Wider);
        (float X, float Y, float Z) primaryB = IvpQuaternion.Rotate(b, FrameB.Primary);
        (float X, float Y, float Z) widerB = IvpQuaternion.Rotate(b, FrameB.Wider);

        Cone.Angle = Dot(primaryB, primaryA);
        Swing.Angle = Dot(primaryB, widerA);

        (float X, float Y, float Z) bisector = Normalise(
            (primaryA.X + primaryB.X, primaryA.Y + primaryB.Y, primaryA.Z + primaryB.Z));

        // **`m × A[wider]`, and the order is the whole of it.** Written the other way round the
        // twist reads −π at the bind pose instead of zero, which is how the sign was caught. The
        // engine spells it out as `a.z*m.y − a.y*m.z`, which is the NEGATED `a × m`.
        (float X, float Y, float Z) perpendicular = Normalise(Cross(bisector, widerA));

        Twist.Angle = -Atan2(
            Dot(widerB, perpendicular), Dot(widerB, Cross(perpendicular, bisector)));
    }

    /// <summary>The twist's own arctangent, a three-term polynomial — one lane of <c>FUN_180036b80</c>.</summary>
    /// <param name="y">The numerator.</param>
    /// <param name="x">The denominator.</param>
    /// <returns>The angle, a few millionths of a radian from the true one.</returns>
    /// <remarks>
    /// The smaller of the ratio and the diagonal's own is what the polynomial takes, so its argument never passes 0.4143. A hinge's
    /// angle is the C library's `atan2f`, not this.
    /// </remarks>
    internal static float Atan2(float y, float x)
    {
        float up = MathF.Abs(y);
        float along = MathF.Abs(x);
        bool steep = along < up;
        float longest = steep ? up : along;
        float shortest = steep ? along : up;
        float ratio = longest > FloatEpsilon ? shortest / longest : 0f;
        float diagonal = (up - along) / (along + up);
        bool near = longest > FloatEpsilon && MathF.Abs(diagonal) < ratio;
        float z = near ? diagonal : ratio;
        float square = z * z;
        float angle = ((((square * 0.16591105f) - 0.33080792f) * square) + 0.9999531f) * z;

        if (near)
        {
            angle += MathF.PI / 4f;
        }
        else if (steep)
        {
            angle = (MathF.PI / 2f) - angle;
        }

        // The sign BITS exclusive-ored, where the half turn below asks a comparison: x = −0 turns the sign and adds no half turn.
        angle = float.IsNegative(y) != float.IsNegative(x) ? -angle : angle;

        return x < 0f ? angle + MathF.CopySign(MathF.PI, y) : angle;
    }

    /// <summary>Builds a joint's three limits from the degree ranges a <c>.phy</c> declares.</summary>
    /// <param name="primary">The primary axis's minimum and maximum, in degrees.</param>
    /// <param name="narrower">The narrower swing's.</param>
    /// <param name="wider">The wider swing's.</param>
    /// <param name="reference">
    /// The reference body's frame — <c>constraintToReference</c>, already in the same permutation
    /// as the three ranges.
    /// </param>
    /// <param name="attached">The attached body's — <c>constraintToAttached</c>.</param>
    /// <returns>A joint with those frames and the three blocks bounded as the engine bounds them.</returns>
    /// <remarks>
    /// **Each block takes its bounds from a DIFFERENT axis than the one it measures**, which reads
    /// like a bug and is what `FUN_1800393d0` does:
    ///
    /// | block | bounds |
    /// |---|---|
    /// | twist | `−hi`, `−lo` of the primary — negated AND swapped, matching its negated angle |
    /// | cone | `cos( half the range )`, `100` of the WIDER swing, the reference frame turned by the range's middle |
    /// | swing | `−sin( hi )`, `−sin( lo )` of the NARROWER swing |
    ///
    /// **The last two are turned into a cosine and a sine at the end of `FUN_180037890`** (`180037b01`..`180037b58`), which is what
    /// they are compared with. *They were left as radians until B981*, on a reading that called that function a plain copy, so a
    /// joint's cone pulled at rest and its swing was bounded backwards. The full-turn test comes first, on the angles.
    ///
    /// **Both frames are passed in rather than defaulted, and that is deliberate.** A TF2 ragdoll's
    /// `constraintToReference` genuinely is the identity (`ragdoll_shared.cpp:245`) while its
    /// `constraintToAttached` is the bone-to-bone transform — so a default would be right for one
    /// side and silently wrong for the other, in a way that reads as a rest pose and cannot be
    /// seen in the resulting corpse.
    /// </remarks>
    public static IvpRagdollConstraint FromDegrees(
        (float Minimum, float Maximum) primary,
        (float Minimum, float Maximum) narrower,
        (float Minimum, float Maximum) wider,
        IvpConstraintFrame reference,
        IvpConstraintFrame attached)
    {
        return FromLimits(Radians(primary), Radians(narrower), Radians(wider), reference, attached);
    }

    private static IvpAxisLimit Radians((float Minimum, float Maximum) degrees) =>
        new(degrees.Minimum * DegreesToRadians, degrees.Maximum * DegreesToRadians);

    /// <summary>Builds a joint from limits already converted into IVP's slots and radians (<see cref="RagdollJointLimits.Convert"/>).</summary>
    /// <param name="primary">The primary axis's limit.</param>
    /// <param name="narrower">The narrower swing's.</param>
    /// <param name="wider">The wider swing's.</param>
    /// <param name="reference">The reference body's frame, in IVP axes, in the same permutation.</param>
    /// <param name="attached">The attached body's frame.</param>
    /// <returns>The joint, each block bounded as <see cref="FromDegrees"/> describes, the cone's half-range taken in radians.</returns>
    public static IvpRagdollConstraint FromLimits(
        IvpAxisLimit primary, IvpAxisLimit narrower, IvpAxisLimit wider, IvpConstraintFrame reference, IvpConstraintFrame attached)
    {
        IvpRagdollConstraint joint = new()
        {
            FrameA = reference,
            FrameB = attached,
        };

        float half = (wider.Maximum - wider.Minimum) * Half;

        Bound(joint.Twist, -primary.Maximum, -primary.Minimum);
        Bound(joint.Swing, narrower.Minimum, narrower.Maximum);
        Bound(joint.Cone, -half, half);

        // Then the two swings' angles become what they are measured in, at the end of `FUN_180037890` (B981).
        joint.Cone.Lower = MathF.Cos(half);
        joint.Cone.Upper = NoUpperCosine;
        joint.Swing.Lower = -MathF.Sin(narrower.Maximum);
        joint.Swing.Upper = -MathF.Sin(narrower.Minimum);

        return joint;
    }

    /// <summary>The cone's upper bound, <c>100.0f</c> — a cosine never reaches it.</summary>
    private const float NoUpperCosine = 100f;

    /// <summary>Sets one block's bounds, disabling it when the range covers a full turn.</summary>
    /// <remarks>
    /// **The 2π test is on the range the AXIS declares, not on the bounds after redistribution.**
    /// `FUN_180037890` clears the enable byte with `if (fVar4 &lt;= fVar1 - fVar5)` where
    /// `DAT_1800eea18` dumps as `6.2831855`, and the comparison is `&gt;=` in that direction — so a
    /// range of exactly 2π is disabled.
    /// </remarks>
    private static void Bound(IvpJointAxis axis, float lower, float upper)
    {
        axis.Lower = lower;
        axis.Upper = upper;
        axis.Limited = upper - lower < FullTurn;
    }

    /// <summary>Scales a vector to unit length, leaving a degenerate one at zero.</summary>
    /// <remarks>
    /// **Zero rather than an infinity, as the engine has it.** `FUN_180038620` masks its refined
    /// reciprocal square root with `FLT_EPSILON &lt; |v|²`, so an axis that has gone degenerate
    /// contributes nothing instead of poisoning the frame.
    /// </remarks>
    private static (float X, float Y, float Z) Normalise((float X, float Y, float Z) vector)
    {
        float square = (vector.X * vector.X) + (vector.Y * vector.Y) + (vector.Z * vector.Z);

        if (square <= FloatEpsilon)
        {
            return default;
        }

        float scale = 1f / MathF.Sqrt(square);

        return (vector.X * scale, vector.Y * scale, vector.Z * scale);
    }

    /// <summary>The dot product.</summary>
    private static float Dot((float X, float Y, float Z) left, (float X, float Y, float Z) right) =>
        (left.X * right.X) + (left.Y * right.Y) + (left.Z * right.Z);

    /// <summary>The cross product.</summary>
    private static (float X, float Y, float Z) Cross(
        (float X, float Y, float Z) left, (float X, float Y, float Z) right) =>
        (
            (left.Y * right.Z) - (left.Z * right.Y),
            (left.Z * right.X) - (left.X * right.Z),
            (left.X * right.Y) - (left.Y * right.X));

    /// <summary><c>DAT_1800eb764</c>, dumped.</summary>
    private const float DegreesToRadians = 0.017453292f;

    /// <summary><c>DAT_1800ea984</c>, dumped.</summary>
    private const float Half = 0.5f;

    /// <summary><c>DAT_1800eea18</c>, dumped as 2π.</summary>
    private const float FullTurn = 6.2831855f;

    /// <summary><c>FLT_EPSILON</c> — the cutoff below which a vector is treated as degenerate.</summary>
    private const float FloatEpsilon = Tf2DemoSalvage.Core.ValveFloat.FltEpsilon;
}
