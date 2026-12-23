using System;
using System.Collections.Generic;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>
/// A ragdoll joint bound to the two bodies it holds together (B58, D146).
/// </summary>
/// <remarks>
/// **The Jacobian rows are cached once per tick and reused by every sweep**, which is the whole
/// reason the engine splits the constraint vtable into an expensive slot 3 and a cheap slot 4:
/// `FUN_18003c780` calls slot 3 once with a weight of `1.0` and then slot 4 twice per iteration
/// with the relaxation weight. The pair is <see cref="Prepare"/> and <see cref="Relax"/>.
///
/// **Two or three free axes**: a joint with one is a hinge, <see cref="IvpHingeJoint"/>.
/// </remarks>
public sealed class IvpRagdollJoint : IvpJoint
{
    /// <summary>The joint's frames and its three limits.</summary>
    public required IvpRagdollConstraint Constraint { get; init; }

    /// <summary>Where the joint sits in <see cref="IvpJoint.BodyA"/>'s own space.</summary>
    /// <remarks>
    /// **The origin, because the reference body IS the child and the constraint is built at its
    /// own position.** `CreateRagdollConstraint( childElement.pObject, ragdoll.list[parentIndex]
    /// .pObject, … )` (`ragdoll_shared.cpp:253`) makes the child the reference, and a child's
    /// frame is centred on itself.
    /// </remarks>
    public (float X, float Y, float Z) AnchorA { get; init; }

    /// <summary>And where it sits in <see cref="IvpJoint.BodyB"/>'s.</summary>
    /// <remarks>
    /// **`RagdollElement.OriginParentSpace`** — the child's origin expressed in the parent's space,
    /// which is the same point from the other end. A scout's knee sits 20.52 units along its hip's
    /// own X.
    /// </remarks>
    public (float X, float Y, float Z) AnchorB { get; init; }

    /// <summary>Called once per sweep, for tests that need to observe the ORDER.</summary>
    /// <remarks>
    /// **This exists because the sweep order is a finding, not an implementation detail.** Two
    /// iterations of descending-then-ascending is what stops a chain of joints biasing toward
    /// whichever end is solved first, and nothing about a corpse's final pose says which order
    /// produced it — so the order needs an instrument of its own.
    /// </remarks>
    public Action? Solved { get; init; }

    /// <summary>Measures the joint, builds its rows in each core's frame and solves once — slot 3, <c>FUN_180038620</c>.</summary>
    /// <param name="psiStep">The PSI event's step.</param>
    /// <param name="inverseStep">Its inverse.</param>
    /// <remarks>
    /// **Everything a sweep needs is measured HERE and only here**: the three deflections at <c>+0x100</c>, the axes at
    /// <c>+0x150..0x2d0</c> and the ball-and-socket's position error at <c>+0x0</c>. Slot 4 reads them back and recomputes only
    /// the velocities. The twist turns about the UNIT bisector at <c>+0x110</c>; each swing about the cross of B's primary with
    /// one of A's axes, lengthened to at least 0.1 (<c>max(rsqrt·0.1, 1)</c>) and retired below <c>FLT_EPSILON</c> squared length
    /// (`FUN_1800372c0` writes type 2).
    /// </remarks>
    public override void Prepare(float psiStep, float inverseStep)
    {
        Constraint.Measure(BodyA, BodyB);

        (float X, float Y, float Z) primaryA = IvpQuaternion.Rotate(BodyA.WorkingOrientation, Constraint.FrameA.Primary);
        (float X, float Y, float Z) widerA = IvpQuaternion.Rotate(BodyA.WorkingOrientation, Constraint.FrameA.Wider);
        (float X, float Y, float Z) primaryB = IvpQuaternion.Rotate(BodyB.WorkingOrientation, Constraint.FrameB.Primary);

        (float X, float Y, float Z) sum = (primaryA.X + primaryB.X, primaryA.Y + primaryB.Y, primaryA.Z + primaryB.Z);
        float squared = (sum.X * sum.X) + (sum.Y * sum.Y) + (sum.Z * sum.Z);
        float estimate = Sse.IsSupported
            ? Sse.ReciprocalSqrtScalar(Vector128.CreateScalar(squared)).ToScalar()
            : 1f / MathF.Sqrt(squared);
        float reciprocal = (3f - (estimate * estimate * squared)) * estimate * 0.5f;

        _halfBisector = reciprocal * 0.5f * squared;
        _coreTwist = IvpJacobian.BuildInCore(BodyA, BodyB, (sum.X * reciprocal, sum.Y * reciprocal, sum.Z * reciprocal));
        _coreCone = SwingRows(Cross(primaryB, primaryA));
        _coreSwing = SwingRows(Cross(primaryB, widerA));
        _socket.Build(BodyA, BodyB, AnchorA, AnchorB);

        Relax(1f, 1f, psiStep, inverseStep);
    }

    /// <summary>One sweep against slot 3's measurements — slot 4, <c>FUN_180038d10</c>.</summary>
    /// <param name="errorWeight">Lane <c>x</c> of <c>+0x2d0</c>.</param>
    /// <param name="velocityWeight">Lane <c>y</c>.</param>
    /// <param name="psiStep">The PSI event's step.</param>
    /// <param name="inverseStep">Its inverse.</param>
    /// <remarks>
    /// The twist's scale takes <c>x·w</c>, the swings' <c>x</c> alone (`FUN_180036e10` hands the first `+0x2d0·w` and the others the
    /// raw lanes); the ball-and-socket takes <c>x·invStep</c> on the error and <c>y</c> on the velocity.
    /// </remarks>
    public override void Relax(float errorWeight, float velocityWeight, float psiStep, float inverseStep)
    {
        IvpAngularLimit.SolveOverStep(
            BodyA, BodyB, Constraint.Twist, _coreTwist, psiStep, inverseStep, errorWeight * _halfBisector, IvpAngularLimit.Routine.Bisector);

        // The swing before the cone: `FUN_180036e10` hands over `constraint+0xe8`, then `+0xcc`.
        if (_coreSwing is { } swing)
        {
            IvpAngularLimit.SolveOverStep(BodyA, BodyB, Constraint.Swing, swing, psiStep, inverseStep, errorWeight, IvpAngularLimit.Routine.Swing);
        }

        if (_coreCone is { } cone)
        {
            IvpAngularLimit.SolveOverStep(BodyA, BodyB, Constraint.Cone, cone, psiStep, inverseStep, errorWeight, IvpAngularLimit.Routine.Swing);
        }

        _socket.Solve(BodyA, BodyB, errorWeight * inverseStep, velocityWeight);

        Solved?.Invoke();
    }

    /// <summary>A swing's rows about <c>cross</c>, or none when it is degenerate.</summary>
    private IvpJacobian? SwingRows((float X, float Y, float Z) cross)
    {
        float squared = (cross.X * cross.X) + (cross.Y * cross.Y) + (cross.Z * cross.Z);

        if (squared <= FloatEpsilon)
        {
            return null;
        }

        float estimate = Sse.IsSupported
            ? Sse.ReciprocalSqrtScalar(Vector128.CreateScalar(squared)).ToScalar()
            : 1f / MathF.Sqrt(squared);
        float scale = MathF.Max((3f - (estimate * estimate * squared)) * estimate * 0.5f * 0.1f, 1f);

        return IvpJacobian.BuildInCore(BodyA, BodyB, (scale * cross.X, scale * cross.Y, scale * cross.Z));
    }

    private float _halfBisector = 1f;
    private IvpJacobian _coreTwist;
    private IvpJacobian? _coreCone;
    private IvpJacobian? _coreSwing;
    private readonly IvpBallSocketRows _socket = new();

    /// <summary><c>FLT_EPSILON</c>, below which a swing's cross is retired.</summary>
    private const float FloatEpsilon = Tf2DemoSalvage.Core.ValveFloat.FltEpsilon;

    private static (float X, float Y, float Z) Cross(
        (float X, float Y, float Z) left, (float X, float Y, float Z) right) =>
        (
            (left.Y * right.Z) - (left.Z * right.Y),
            (left.Z * right.X) - (left.X * right.Z),
            (left.X * right.Y) - (left.Y * right.X));
}

/// <summary>
/// The relaxation a ragdoll's joints are solved with — <c>FUN_18003c780</c> (B58, D146).
/// </summary>
/// <remarks>
/// **Symmetric Gauss-Seidel: each iteration walks the constraint list forwards and then
/// backwards.** Solving a chain in one direction leaves the far end doing all the correcting, and
/// nothing about the resulting pose says so — which is why the order is transcribed rather than
/// simplified.
///
/// **Two iterations, and it is a floor.** `FUN_18003c330` stores `additionalIterations + 2` and
/// `FUN_18003d240` reads back `- 2`, an exact inverse pair that fixes the base at 2; a ragdoll is
/// built with `group.Defaults()`, which leaves `additionalIterations` at zero
/// (`ragdoll_shared.cpp:274-276`).
///
/// **`errorTolerance` and `minErrorTicks` do NOT gate this loop**, which is what a reader would
/// assume. They drive a counter afterwards, and that counter is what `IsInErrorState` reports —
/// the call `CRagdoll::VPhysicsUpdate` makes before running `RagdollSolveSeparation`.
/// </remarks>
public sealed class IvpConstraintGroup
{
    /// <summary>The joints this group solves, in order.</summary>
    public IList<IvpJoint> Joints { get; } = [];

    /// <summary>Iterations beyond the base two — zero for every TF2 ragdoll.</summary>
    public int AdditionalIterations { get; init; }

    /// <summary>How many relaxation iterations run.</summary>
    public int Iterations => AdditionalIterations + BaseIterations;

    /// <summary>Solves the group as the engine's driver does, with the PSI event's step — <c>FUN_18003c780</c>.</summary>
    /// <param name="psiStep">The event's <c>+0x0</c>.</param>
    /// <param name="inverseStep">The event's <c>+0x4</c>.</param>
    /// <remarks>
    /// **Read from the disassembly** (2026-09-16):
    /// <code>
    /// every constraint, first to last:  slot 3 (FUN_180038620) with x = y = DAT_1800ea988 (1f)   -- rows rebuilt AND solved
    /// i = 0 while i &lt; +0x20 (the iterations):  x = A[i];  x == 0 → stop;  y = B[i]
    ///     every constraint, last to first, slot 4 (FUN_180038d10)(event, x, y);  then first to last, the same
    /// A = {1, 1, 0.8, 0.6, 0.4, 0.4, 0.4, 0.4, 0.4, 0}    -- DAT_1800eeb80, DAT_1800eeb70, then 0.4f and 0 on the stack
    /// B = {1, 1, 0.8, 0.8, 0.8, 0.8, 0.8, 0.8, 0.8, 0}    -- DAT_1800eeba0, DAT_1800eeb90, then 0.8f and 0
    /// </code>
    /// **The stock two iterations run at full weight.** *An earlier solver read the table from <c>0x1800eeb70</c>, the second
    /// block the driver lays down, took 0.4 for both passes and skipped slot 3's solve*; nothing ran it, and B981 took it out.
    /// </remarks>
    public void SolveOverStep(float psiStep, float inverseStep)
    {
        for (int index = 0; index < Joints.Count; index++)
        {
            Joints[index].Prepare(psiStep, inverseStep);
        }

        for (int iteration = 0; iteration < Iterations && iteration < ErrorWeights.Length; iteration++)
        {
            float errorWeight = ErrorWeights[iteration];

            if (errorWeight == 0f)
            {
                break;
            }

            float velocityWeight = VelocityWeights[iteration];

            for (int index = Joints.Count - 1; index >= 0; index--)
            {
                Joints[index].Relax(errorWeight, velocityWeight, psiStep, inverseStep);
            }

            for (int index = 0; index < Joints.Count; index++)
            {
                Joints[index].Relax(errorWeight, velocityWeight, psiStep, inverseStep);
            }
        }

        PartPenetrations();
    }

    /// <summary>The environment the group is in — <c>+0x8</c>, set when it is filed.</summary>
    internal IvpImpactEnvironment? Environment { get; set; }

    /// <summary>The most pairs a group keeps between solves.</summary>
    private const int MostPenetrations = 4;

    /// <summary>The pairs to part after the next solve — count <c>+0x50</c>, indices from <c>+0x54</c>.</summary>
    private readonly List<(IvpCollisionObject First, IvpCollisionObject Second)> _penetrations = [];

    /// <summary>Two of the group's objects are inside each other — <c>IPhysicsConstraintGroup::SolvePenetration</c>, <c>FUN_18003cff0</c> (B979).</summary>
    /// <param name="first">The first object.</param>
    /// <param name="second">The second.</param>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>**Only remembered**, and parted after the next solve. A fifth pair, or one the group does not hold both of, is dropped.</remarks>
    public void SolvePenetration(IvpCollisionObject first, IvpCollisionObject second)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(second);

        _cores ??= Cores();

        if (_penetrations.Count < MostPenetrations &&
            first.Core is { } firstCore && _cores.Contains(firstCore) && second.Core is { } secondCore && _cores.Contains(secondCore))
        {
            _penetrations.Add((first, second));
        }
    }

    /// <summary>The bodies a pair is looked for in, taken once at the first pair: a corpse's joints do not change.</summary>
    private List<IvpRigidBody>? _cores;

    /// <summary>The group's bodies, each joint's attached one before its reference one — the lists at <c>+0x40</c> and <c>+0x18</c>, <c>FUN_18003c5d0</c>.</summary>
    /// <returns>A new list.</returns>
    internal List<IvpRigidBody> Cores()
    {
        List<IvpRigidBody> cores = [];

        foreach (IvpJoint joint in Joints)
        {
            if (!cores.Contains(joint.BodyB))
            {
                cores.Add(joint.BodyB);
            }

            if (!cores.Contains(joint.BodyA))
            {
                cores.Add(joint.BodyA);
            }
        }

        return cores;
    }

    /// <summary>The remembered pairs pushed apart — the tail of <c>FUN_18003c780</c> (B979).</summary>
    /// <remarks>
    /// <code>
    /// impulse = (double)(the group's masses summed in float, last object to first; 0 for a core flagged 0x12) · ((|g| + |g|) · (float)step)
    /// each pair (A, B):  B pushed +impulse along A→B at A's center, spun +step about x;  then A pushed back at its own, spun −step
    /// </code>
    /// **Sized by the WHOLE corpse's mass**, not the two parts', so a light limb leaves a heavy ragdoll hard. *Interpolated:* the order
    /// the objects are summed in, each joint's attached body before its reference one, from the order the list is filled in
    /// (<c>FUN_18003c5d0</c>).
    /// </remarks>
    private void PartPenetrations()
    {
        if (_penetrations.Count == 0 || Environment is not { } environment || _cores is not { } cores)
        {
            return;
        }

        float mass = 0f;

        for (int index = cores.Count - 1; index >= 0; index--)
        {
            mass += cores[index].Immovable || cores[index].SkipsGravity ? 0f : cores[index].Mass;
        }

        float turn = (float)environment.Step;
        double size = mass * ((environment.GravityMagnitude + environment.GravityMagnitude) * turn);

        foreach ((IvpCollisionObject first, IvpCollisionObject second) in _penetrations)
        {
            (IvpRigidBody from, IvpRigidBody to) = (first.Core!, second.Core!);
            (float X, float Y, float Z) impulse = IvpPenetration.Scaled(IvpPenetration.Between(from, to), size);
            (double X, double Y, double Z) at = from.CoreMatrix.Translation;

            if (IvpPenetration.IsPushed(to))
            {
                IvpPenetration.PushAt(environment, second, to, at, impulse, turn);
            }

            if (IvpPenetration.IsPushed(from))
            {
                IvpPenetration.PushAt(environment, first, from, at, (-impulse.X, -impulse.Y, -impulse.Z), -turn);
            }
        }

        _penetrations.Clear();
    }

    /// <summary>The driver's error weights, as its stack holds them.</summary>
    private static readonly float[] ErrorWeights = [1f, 1f, 0.8f, 0.6f, 0.4f, 0.4f, 0.4f, 0.4f, 0.4f, 0f];

    /// <summary>The driver's velocity weights.</summary>
    private static readonly float[] VelocityWeights = [1f, 1f, 0.8f, 0.8f, 0.8f, 0.8f, 0.8f, 0.8f, 0.8f, 0f];

    /// <summary>The base every group starts from, before <c>additionalIterations</c>.</summary>
    private const int BaseIterations = 2;
}

/// <summary>
/// A constraint group as a unit's controller — the entry at priority <c>405</c> whose slot 4 tail-calls its own slot 8,
/// <c>FUN_18003c780</c> (B369, D172).
/// </summary>
/// <param name="group">The group this controller solves.</param>
/// <remarks>
/// **Read from the disassembly** (`docs/findings/51`): vphysics' constraint table sits at <c>1800eeb10</c>, its slot 4 is
/// `MOV RAX,[RCX]; JMP [RAX+0x40]` — a tail call into its own slot 8 — and slot 5 answers <c>0x195</c>. So a PSI runs the
/// constraints after gravity and the friction system's <c>600</c> pass, and before its normal pushes at <c>0</c>.
/// </remarks>
public sealed class IvpConstraintController(IvpConstraintGroup group) : IIvpUnitController
{
    /// <summary>The priority its slot 5 returns — <c>0x195</c>.</summary>
    public const int ConstraintPriority = 405;

    /// <summary>The group this controller solves.</summary>
    public IvpConstraintGroup Group { get; } = group ?? throw new ArgumentNullException(nameof(group));

    /// <inheritdoc/>
    public int Priority => ConstraintPriority;

    /// <inheritdoc/>
    /// <remarks>**The entry's cores are not read**: the group already names the bodies each of its joints holds.</remarks>
    public void Advance(IvpSimulationUnit unit, IReadOnlyList<IvpRigidBody> cores, float psiStep) =>
        Group.SolveOverStep(psiStep, (float)IvpFrictionController.InverseOf(psiStep));
}
