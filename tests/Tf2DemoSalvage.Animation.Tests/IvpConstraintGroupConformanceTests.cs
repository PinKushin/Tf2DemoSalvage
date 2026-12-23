using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>
/// The relaxation a ragdoll's joints are solved with — <c>FUN_18003c780</c> (B58, D146, B981).
/// </summary>
/// <remarks>
/// **Every joint once, then two iterations, each walking the list backwards and then forwards.** The count is
/// `additionalIterations + 2`, established by an exact inverse pair — `FUN_18003c330` stores
/// `+ 2` and `FUN_18003d240` reads back `- 2` — and `ragdoll_shared.cpp:274-276` leaves
/// `additionalIterations` at zero for every ragdoll. So a TF2 corpse gets exactly two.
///
/// *These tests used to run a second solver beside the engine's, which took 0.4 for its weight and nothing in production called.*
/// </remarks>
public sealed class IvpConstraintGroupConformanceTests
{
    private const float Step = 1f / 66f;
    private const float Close = 1e-4f;

    /// <summary>Forty degrees about y, the narrower swing's axis.</summary>
    private static readonly (double X, double Y, double Z, double W) Tipped = (0d, 0.34202014332566873d, 0d, 0.93969262078590838d);

    /// <remarks>
    /// **The stock count is two, and it is a floor rather than a setting** — the getter subtracts
    /// the same 2 the constructor added, so `additionalIterations` of zero means two sweeps and
    /// never fewer.
    /// </remarks>
    [Test]
    public void Iterations_WithTheRagdollDefaults_IsExactlyTwo()
    {
        new IvpConstraintGroup().Iterations.ShouldBe(2);

        new IvpConstraintGroup { AdditionalIterations = 3 }.Iterations.ShouldBe(5);
    }

    /// <remarks>
    /// **Slot 3 walks the list forwards and solves; each iteration then walks it backwards and forwards**, which is what stops a
    /// chain of joints biasing toward whichever end is solved first.
    /// </remarks>
    [Test]
    public void SolveOverStep_OverTheStockTwoIterations_WalksTheListForwardsThenBothWaysTwice()
    {
        List<int> order = [];
        IvpConstraintGroup group = new();

        for (int index = 0; index < 3; index++)
        {
            int captured = index;

            group.Joints.Add(new IvpRagdollJoint
            {
                BodyA = new IvpRigidBody(),
                BodyB = new IvpRigidBody(),
                Constraint = Limits((0f, 0f), (0f, 0f), (0f, 0f)),
                Solved = () => order.Add(captured),
            });
        }

        group.SolveOverStep(Step, 1f / Step);

        order.ShouldBe([0, 1, 2, 2, 1, 0, 0, 1, 2, 2, 1, 0, 0, 1, 2]);
    }

    /// <remarks>
    /// **A joint inside its limits is left alone**, whatever its ranges: the control for everything below, and what B981's cone
    /// failed. Its bound was half the range in radians against a cosine, so every joint narrower than 115 degrees pushed once bent.
    /// </remarks>
    [TestCase(0d)]
    [TestCase(10d)]
    public void SolveOverStep_WithAJointInsideItsLimits_LeavesBothBodiesAlone(double degrees)
    {
        double half = degrees * System.Math.PI / 360d;
        (IvpRigidBody a, IvpRigidBody b) = Solved((0d, System.Math.Sin(half), 0d, System.Math.Cos(half)), (-30f, 30f), (-25f, 25f), (-20f, 20f));

        Length(a.AngularVelocity).ShouldBe(0f, Close);
        Length(b.AngularVelocity).ShouldBe(0f, Close);
    }

    /// <remarks>
    /// **A swing past its limit is given the rate that puts it back in one step, shared between the two bodies.** The swing is a sine:
    /// `sin 40° − sin 25°` = 0.2202 over a step of 1/66, about a rate of `cos 40°` a radian, is 18.97 radians a second of closing
    /// speed, half to each of two equal bodies.
    /// </remarks>
    [Test]
    public void SolveOverStep_WithASwingPastItsLimit_ClosesItOverOneStep()
    {
        (IvpRigidBody a, IvpRigidBody b) = Solved(Tipped, (-30f, 15f), (-25f, 25f), (-79f, 57f));

        float expected = (0.6427876f - 0.4226183f) / Step / 0.7660444f / 2f;

        a.AngularVelocity.Y.ShouldBe(expected, 0.02f);
        b.AngularVelocity.Y.ShouldBe(-expected, 0.02f, "equal and opposite");
        a.AngularVelocity.X.ShouldBe(0f, Close);
        a.AngularVelocity.Z.ShouldBe(0f, Close);
    }

    /// <remarks>
    /// **The cone is `cos` of the angle between the two primary axes, no less than `cos` of half the wider range**: tipped 40 degrees
    /// against a cone of 20, it is brought back like the swing, and by the cone alone when the swing is open.
    /// </remarks>
    [Test]
    public void SolveOverStep_WithAConeExceeded_BringsThePrimaryAxesTogether()
    {
        (IvpRigidBody a, IvpRigidBody b) = Solved(Tipped, (-30f, 15f), (-89f, 89f), (-20f, 20f));

        a.AngularVelocity.Y.ShouldBeGreaterThan(5f, "A turns after B");
        b.AngularVelocity.Y.ShouldBe(-a.AngularVelocity.Y, Close);
    }

    /// <remarks>
    /// **An immovable body takes no correction at all and the other takes it whole**, which is how
    /// a corpse's limb behaves against the world rather than against another limb.
    /// </remarks>
    [Test]
    public void SolveOverStep_AgainstAnImmovableBody_MovesOnlyTheOther()
    {
        (IvpRigidBody a, IvpRigidBody b) = Solved(Tipped, (-30f, 15f), (-25f, 25f), (-79f, 57f), immovable: true);

        a.AngularVelocity.Y.ShouldBeGreaterThan(5f);
        b.AngularVelocity.ShouldBe((0f, 0f, 0f), "static bodies are never pushed");
    }

    private static float Length((float X, float Y, float Z) v) => System.MathF.Sqrt((v.X * v.X) + (v.Y * v.Y) + (v.Z * v.Z));

    private static IvpRagdollConstraint Limits((float, float) primary, (float, float) narrower, (float, float) wider) =>
        IvpRagdollConstraint.FromDegrees(primary, narrower, wider, IvpConstraintFrame.Identity, IvpConstraintFrame.Identity);

    private static (IvpRigidBody A, IvpRigidBody B) Solved(
        (double X, double Y, double Z, double W) turned, (float, float) primary, (float, float) narrower, (float, float) wider, bool immovable = false)
    {
        IvpRigidBody a = new();
        IvpRigidBody b = new()
        {
            Immovable = immovable,
            Orientation = turned,
            WorkingOrientation = turned,
            CoreMatrix = IvpMatrix.FromRotation(turned, (0d, 0d, 0d)),
        };
        IvpConstraintGroup group = new();
        group.Joints.Add(new IvpRagdollJoint { BodyA = a, BodyB = b, Constraint = Limits(primary, narrower, wider) });
        group.SolveOverStep(Step, 1f / Step);

        return (a, b);
    }
}
