using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>A ragdoll on the ported driver, in IVP space, crossing into and out of Source at its boundary (B369, D172).</summary>
/// <remarks>
/// **The conversions are arithmetic** — `Source (x, y, z)` is `IVP (x, −z, y) × 0.0254` — so each prediction below is a number the
/// test chose, carried across by hand. Synthetic conformance (D38).
/// </remarks>
public sealed class IvpRagdollTests
{
    private const float Metre = IvpTransform.MetresPerInch;

    /// <remarks>
    /// **The core stands at the mass centre in IVP space**: the child starts at Source `(3, 4, 0)` turned a quarter about Source Z,
    /// its mass centre one inch along its own X, which the turn sends along Source Y — the core at Source `(3, 5, 0)`, IVP
    /// `(3, 0, 5) × 0.0254`.
    /// </remarks>
    [Test]
    public void Create_AnElementWithAMassCenter_PlacesItsCoreThereInIvpSpace()
    {
        IvpRagdoll ragdoll = Ragdoll(out _, out IvpSimulation simulation, TurnedChild());

        // Asleep until the first PSI revives it (`FUN_180089210`), so the unit is looked for on both lists.
        IvpRigidBody child = simulation.Units.Sleeping.Concat(simulation.Units.Active).Single().Cores.Find(core => core.ObjectOffset.X < -0.5f * Metre)!;

        child.Position.X.ShouldBe(3d * Metre, 1e-5d);
        child.Position.Y.ShouldBe(0d, 1e-5d);
        child.Position.Z.ShouldBe(5d * Metre, 1e-5d);
        ragdoll.Body.Elements.Count.ShouldBe(2);
    }

    /// <remarks>
    /// **The engine writes into its caller's storage** (`RagdollGetBoneMatrix`, `ragdoll_shared.cpp:573`), so asking again
    /// allocates nothing and answers in the same buffer (finding 82).
    /// </remarks>
    [Test]
    public void State_AskedTwice_AllocatesNothingTheSecondTimeAndReusesItsBuffer()
    {
        IvpRagdoll ragdoll = Ragdoll(out _, out _, TurnedChild());
        (Vector3 Position, Quaternion Orientation)[] first = ragdoll.State();

        long before = System.GC.GetAllocatedBytesForCurrentThread();
        (Vector3 Position, Quaternion Orientation)[] second = ragdoll.State();
        long allocated = System.GC.GetAllocatedBytesForCurrentThread() - before;

        allocated.ShouldBe(0L);
        second.ShouldBeSameAs(first);
        second[1].Position.X.ShouldBe(3f, 1e-4f);
    }

    /// <remarks>**What comes back is the bone in Source**, the start pose exactly, the turn included.</remarks>
    [Test]
    public void State_BeforeAnyStep_ReportsEachBoneWhereItStartedInSource()
    {
        (Vector3, Quaternion)[] start = TurnedChild();
        IvpRagdoll ragdoll = Ragdoll(out _, out _, start);

        (Vector3 Position, Quaternion Orientation) child = ragdoll.State()[1];

        child.Position.X.ShouldBe(3f, 1e-4f);
        child.Position.Y.ShouldBe(4f, 1e-4f);
        child.Position.Z.ShouldBe(0f, 1e-4f);
        Quaternion.Dot(child.Orientation, start[1].Item2).ShouldBe(1f, 1e-5f);
    }

    /// <remarks>
    /// **The bone is reported at the environment's clock** (`GetPosition` reads `FUN_180073b80`): the first frame runs two PSIs,
    /// the second at the step, and leaves the clock `0.9999895` of a step past it, so the root has moved on by its committed
    /// velocity for that long — not where its core was last stepped.
    /// </remarks>
    [Test]
    public void State_AfterAFrame_IsTheBoneAtTheClock()
    {
        IvpRagdoll ragdoll = Ragdoll(out IvpRagdollWorld world, out IvpSimulation simulation, Straight());
        IvpRigidBody root = ragdoll.Bodies[0];

        world.Simulate(IvpRagdollWorldFrames.Step);

        float elapsed = (float)(simulation.Now - root.LastStepped);
        elapsed.ShouldBeGreaterThan(0.9f * IvpRagdollWorldFrames.Step, "the control: the clock is well past the last PSI");
        root.PreviousVelocity.Y.ShouldNotBe(0f, "the control: the root is falling");
        (_, _, float z) = IvpTransform.SourcePosition(0f, (float)(root.ObjectOrigin().Y + ((double)root.PreviousVelocity.Y * elapsed)), 0f);
        ragdoll.State()[0].Position.Z.ShouldBe(z, 1e-4f);
    }

    /// <remarks>**Source gravity is IVP +Y**, so a corpse falls along Source −Z and nowhere else.</remarks>
    [Test]
    public void Simulate_UnderGravity_TheRootFallsAlongSourceMinusZ()
    {
        IvpRagdoll ragdoll = Ragdoll(out IvpRagdollWorld world, out _, Straight());

        world.SimulateFrames(0.5d);

        Vector3 root = ragdoll.State()[0].Position;
        root.Z.ShouldBeLessThan(-50f, "half a second at 800 in/s² is about a hundred inches");
        root.X.ShouldBe(0f, 1f);
        root.Y.ShouldBe(0f, 1f);
    }

    /// <remarks>**The killing force crosses too**: an impulse along Source +X moves the struck bone along Source +X.</remarks>
    [Test]
    public void Kill_AForceAlongSourceX_PushesTheStruckBoneAlongIt()
    {
        IvpRagdoll ragdoll = Ragdoll(out IvpRagdollWorld world, out _, Straight());

        ragdoll.Kill(new Vector3(2000f, 0f, 0f), forceBone: 0);
        world.SimulateFrames(0.2d);

        ragdoll.State()[0].Position.X.ShouldBeGreaterThan(5f);
    }

    /// <remarks>
    /// **The joint holds the two bones together**: started with the child an inch off its bind offset, a second under the
    /// ported constraints brings it back nearer.
    /// </remarks>
    [Test]
    public void Simulate_AJointPulledApart_BringsTheBonesCloser()
    {
        (Vector3, Quaternion)[] start = [(Vector3.Zero, Quaternion.Identity), (new Vector3(3f, 4f, 1f), Quaternion.Identity)];
        IvpRagdoll ragdoll = Ragdoll(out IvpRagdollWorld world, out IvpSimulation simulation, start);
        float before = Separation(ragdoll);

        world.SimulateFrames(1d);

        Separation(ragdoll).ShouldBeLessThan(
            before * 0.5f,
            $"units {simulation.AwakeUnits}, cores in first {simulation.Units.Active[0].Cores.Count}, entries " +
            $"{string.Join(",", simulation.Units.Active[0].Entries.ConvertAll(e => e.Controller.Priority))}; root {ragdoll.State()[0].Position}, child {ragdoll.State()[1].Position}");
    }

    // ---- Ported from RagdollDeathForceConformanceTests.cs (B58, D146) and RagdollSimulationConformanceTests.cs
    // (B58, D142, D146), against IvpRagdoll rather than the deleted RagdollSimulation/IvpEnvironment. See each
    // test's remarks for what changed crossing the seam and why the predicted numbers still hold.

    /// <summary>One PSI's worth of Source gravity, in in/s — what every Kill/Inherit prediction below has to carry.</summary>
    private const float Gravity = 800f * Step;

    private const float Step = 1f / 66f;

    private const float Tolerance = 1e-4f;

    /// <summary>A body's IVP velocity, read back into Source in/s the same way <see cref="IvpTransform.SourcePosition(float, float, float)"/> reads a
    /// position — valid because that map is linear (axes and a uniform scale, no translation), so it carries a velocity exactly
    /// as it carries a point.</summary>
    private static Vector3 SourceVelocity(IvpRigidBody body)
    {
        (float x, float y, float z) = IvpTransform.SourcePosition(body.Velocity.X, body.Velocity.Y, body.Velocity.Z);

        return new Vector3(x, y, z);
    }

    /// <remarks>
    /// **Ported from <c>RagdollDeathForceConformanceTests.Kill_OnTheStruckBone_AddsTheWholeForceOverItsMass</c>.**
    /// <see cref="IvpRagdoll.Kill"/> converts the force through <see cref="IvpTransform.Position"/> and
    /// <see cref="IvpPush.ApplyForceCenter"/> stages it exactly as the deleted engine's did, so the same "whole force
    /// over its mass, less one step of gravity" prediction survives — read back with <see cref="SourceVelocity"/>,
    /// whose conversion is the exact inverse of <c>Kill</c>'s, so the numbers are unchanged from the old test.
    /// **One PSI, not one <c>Step()</c>**: the ported driver's first PSI is due at the world's own time zero, and
    /// `Advance_ABodyUnderGravity_MovesOnlyOnTheSecondStep` (<c>IvpSimulationTests</c>) already establishes that a PSI
    /// at time zero both drains a staged push and applies gravity in the same tick — the same "damping, flush,
    /// gravity" order the old engine had. Advancing to a target inside the first step, before the second PSI at
    /// <c>Step</c>, isolates exactly that one tick.
    /// </remarks>
    [Test]
    public void Kill_OnTheStruckBone_AddsTheWholeForceOverItsMass()
    {
        IvpRagdoll ragdoll = KillRagdoll(out _, out IvpSimulation simulation);

        ragdoll.Kill(new Vector3(0f, 0f, 1000f), forceBone: 0);

        // Staged, so nothing has moved yet — the control on the staging itself.
        SourceVelocity(ragdoll.Bodies[0]).Z.ShouldBe(0f);

        simulation.Advance(Step * 0.5d);

        SourceVelocity(ragdoll.Bodies[0]).Z.ShouldBe(100f - Gravity, 1e-2f);
    }

    /// <remarks>
    /// **Ported from <c>Kill_OnEveryOtherBody_SharesTheForceByMassAtTheStruckPosition</c>.** The mass-weighted share
    /// and the offset push are <see cref="IvpRagdoll.Kill"/>'s own arithmetic, carried unchanged from the deleted
    /// engine, so the numeric share (a sixth of the force, over two kilos) is unchanged too.
    ///
    /// **The spin check no longer names two axes.** <c>AngularVelocity</c> is in IVP's own axes, which are a
    /// permutation of Source's, so whichever axis the old test excluded (Z, parallel to the force) is not
    /// necessarily excluded here — asserting the total is nonzero is the permutation-independent form of the same
    /// claim: an offset push spins the body and a centre push would not.
    /// </remarks>
    [Test]
    public void Kill_OnEveryOtherBody_SharesTheForceByMassAtTheStruckPosition()
    {
        IvpRagdoll ragdoll = KillRagdoll(out _, out IvpSimulation simulation);

        ragdoll.Kill(new Vector3(0f, 0f, 1200f), forceBone: 0);
        simulation.Advance(Step * 0.5d);

        // share = 2 / 12; impulse = 200; over 2 kg that is 100 units a second, less one step of gravity.
        SourceVelocity(ragdoll.Bodies[1]).Z.ShouldBe(100f - Gravity, 1e-2f);

        (float X, float Y, float Z) spin = ragdoll.Bodies[1].AngularVelocity;
        MathF.Sqrt((spin.X * spin.X) + (spin.Y * spin.Y) + (spin.Z * spin.Z)).ShouldBeGreaterThan(
            0f, "an offset push spins the body; a centre push would leave this at zero");
    }

    /// <remarks>**Ported from <c>Kill_WithNoForceBone_PushesNothing</c>.** Unchanged reasoning: no force bone means
    /// no <c>forcePosition</c>, so the second loop in <see cref="IvpRagdoll.Kill"/> never runs.</remarks>
    [Test]
    public void Kill_WithNoForceBone_PushesNothing()
    {
        IvpRagdoll ragdoll = KillRagdoll(out _, out IvpSimulation simulation);

        ragdoll.Kill(new Vector3(0f, 0f, 1000f), forceBone: -1);
        simulation.Advance(Step * 0.5d);

        // Gravity has run, so the control is that nothing went UP.
        SourceVelocity(ragdoll.Bodies[0]).Z.ShouldBeLessThan(0f);
        SourceVelocity(ragdoll.Bodies[1]).Z.ShouldBeLessThan(0f);
    }

    /// <remarks>**Ported from <c>Inherit_WithBodiesOfDifferentMass_GivesThemTheSameVelocity</c>.**
    /// <see cref="IvpRagdoll.Inherit"/> converts the velocity through <see cref="IvpTransform.Position"/> and calls
    /// <see cref="IvpPush.AddVelocity"/> directly — mass-independent exactly as before, and the round trip through
    /// <see cref="IvpTransform.Position"/> then <see cref="SourceVelocity"/> is its own inverse, so 200 in/s stays
    /// 200 in/s.</remarks>
    [Test]
    public void Inherit_WithBodiesOfDifferentMass_GivesThemTheSameVelocity()
    {
        IvpRagdoll ragdoll = KillRagdoll(out _, out IvpSimulation simulation);

        ragdoll.Inherit(new Vector3(200f, 0f, 0f));
        simulation.Advance(Step * 0.5d);

        SourceVelocity(ragdoll.Bodies[0]).X.ShouldBe(200f, 1e-2f);
        SourceVelocity(ragdoll.Bodies[1]).X.ShouldBe(200f, 1e-2f);
    }

    /// <summary>A limb's own motion is beside the whole's, its body's alone (`RagdollApplyAnimationAsVelocity`, `ragdoll_shared.cpp:458-473`, B1227).</summary>
    [Test]
    public void Inherit_WithALimbsOwnMotion_GivesItToThatBodyAlone()
    {
        IvpRagdoll ragdoll = KillRagdoll(out _, out IvpSimulation simulation);

        ragdoll.Inherit(new Vector3(200f, 0f, 0f), [(Vector3.Zero, Vector3.Zero), (new Vector3(50f, 0f, 0f), new Vector3(0f, 0f, 90f))]);
        simulation.Advance(Step * 0.5d);

        SourceVelocity(ragdoll.Bodies[0]).X.ShouldBe(200f, 1e-2f);
        SourceVelocity(ragdoll.Bodies[1]).X.ShouldBe(250f, 1e-2f);
        ragdoll.Bodies[0].AngularVelocity.Y.ShouldBe(0f, 1e-3f);

        // vphysics' second axis is Source's third turned over.
        ragdoll.Bodies[1].AngularVelocity.Y.ShouldBe(-MathF.PI / 2f, 0.05f);
    }

    /// <summary>A turn about each of Source's axes, on vphysics' (`ConvertRotationToIVP`: X, −Z, Y).</summary>
    [TestCase(90f, 0f, 0f, 1f, 0f, 0f)]
    [TestCase(0f, 90f, 0f, 0f, 0f, 1f)]
    [TestCase(0f, 0f, 90f, 0f, -1f, 0f)]
    public void Inherit_WithATurnAboutOneAxis_TurnsAboutThatAxis(float x, float y, float z, float ivpX, float ivpY, float ivpZ)
    {
        const float Quarter = MathF.PI / 2f;
        IvpRagdoll ragdoll = KillRagdoll(out _, out IvpSimulation simulation);

        ragdoll.Inherit(Vector3.Zero, [(Vector3.Zero, Vector3.Zero), (Vector3.Zero, new Vector3(x, y, z))]);
        simulation.Advance(Step * 0.5d);

        (float X, float Y, float Z) spin = ragdoll.Bodies[1].AngularVelocity;
        spin.X.ShouldBe(ivpX * Quarter, 0.05f);
        spin.Y.ShouldBe(ivpY * Quarter, 0.05f);
        spin.Z.ShouldBe(ivpZ * Quarter, 0.05f);
    }

    /// <summary>A two-body ragdoll, ten kilos and two, with no joint and no world to land on — the Kill/Inherit fixture.</summary>
    private static IvpRagdoll KillRagdoll(out IvpRagdollWorld world, out IvpSimulation simulation)
    {
        world = new IvpRagdollWorld(Step, new Vector3(0f, 0f, -800f), new VphysicsSurfaceProps([]));
        simulation = world.Simulation;

        PhysicsModel physics = PhysicsModel.From(
            [
                new PhysicsSolid(0, "bip_root", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f),
                new PhysicsSolid(1, "bip_child", "bip_root", "flesh", 2f, 1f, 0f, 0f, 20f, 0f),
            ],
            [],
            2,
            checksum: 0,
            collisionRules: null,
            hulls: null,
            massProperties: RagdollMasses.Uniform(2));

        RagdollBody body = RagdollBody.Build(physics, RagdollSkeletons.Straight())!;

        List<(Vector3 Position, Quaternion Orientation)> start =
        [
            (new Vector3(0f, 0f, 0f), Quaternion.Identity),

            // Offset sideways as well as up (B58): with the child directly above the struck bone the lever arm is
            // parallel to the force and the cross product is zero, so an offset push and a centre push would read
            // the same spin of none.
            (new Vector3(10f, 0f, 20f), Quaternion.Identity),
        ];

        return IvpRagdoll.Create(world, body, start);
    }

    /// <remarks>
    /// **Ported from <c>Create_WithAStateThatDoesNotMatchTheElements_Refuses</c>.** Unchanged: <see cref="IvpRagdoll.Create"/>
    /// throws the same way <c>RagdollSimulation.Create</c> did, for the same reason — a `.phy` is a stranger's file and a
    /// mismatched state would silently simulate a different skeleton.
    /// </remarks>
    [Test]
    public void Create_WithAStateThatDoesNotMatchTheElements_Refuses()
    {
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        RagdollBody ragdoll = RagdollBody.Build(Physics(), RagdollSkeletons.Straight())!;

        Should.Throw<ArgumentException>(
            () => IvpRagdoll.Create(world, ragdoll, [(Vector3.Zero, Quaternion.Identity)]));
    }

    /// <remarks>
    /// **Ported from <c>Create_ForAConstraint_MakesTheChildTheReferenceBody</c>.** Unchanged: <see cref="IvpRagdollWorld"/>'s
    /// <c>Create</c> builds the joint from <c>constraint.Child</c> as <c>BodyA</c> exactly as the deleted engine did — see the
    /// remarks on <see cref="IvpRagdollJoint.AnchorA"/> for the citation. Reads the joint through the <see cref="IvpRagdoll.Joints"/>
    /// accessor added for this port (the group used to be a local the caller never saw again).
    /// </remarks>
    [Test]
    public void Create_ForAConstraint_MakesTheChildTheReferenceBody()
    {
        IvpRagdoll ragdoll = Ragdoll(out _, out _, Straight());

        IvpRagdollJoint joint = ragdoll.Joints!.Joints[0].ShouldBeOfType<IvpRagdollJoint>();

        joint.BodyA.ShouldBeSameAs(ragdoll.Bodies[1], "the child is the reference");
        joint.BodyB.ShouldBeSameAs(ragdoll.Bodies[0], "the parent is the attached");
    }

    /// <remarks>
    /// **Ported from <c>Create_WithAConstraintJoiningABodyToItself_MakesTheBodiesAndNoJoint</c>.** Unchanged: both
    /// engines null a constraint whose child and parent are the same element (`ragdoll_shared.cpp:217`), so the
    /// bodies are still built and no joint reaches the group.
    /// </remarks>
    [Test]
    public void Create_WithAConstraintJoiningABodyToItself_MakesTheBodiesAndNoJoint()
    {
        RagdollConstraint bogus = new(1, 1, JointAxis, JointAxis, JointAxis);
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));

        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(PhysicsWith(bogus), RagdollSkeletons.Straight())!, Straight());

        ragdoll.Bodies.Count.ShouldBe(2);
        ragdoll.Joints!.Joints.Count.ShouldBe(0);
    }

    /// <remarks>
    /// **Ported from <c>Create_WithThreeUnequalAxisRanges_GivesTheTwistTheAxisItTurnsAbout</c> (B306).**
    /// <see cref="RagdollJointAxes.Turning"/> is the same mechanical rule the deleted engine used, scored over anchors
    /// and axes that have all been carried through the SAME orthogonal change of basis (<c>P·A·Pᵀ</c>, axes permuted
    /// and one negated, positions and arms scaled uniformly) — a rotation-with-reflection changes neither a cross
    /// product's length nor which candidate scores highest, so the winning axis is still the one the file declares
    /// ±20° for, and the predicted RADIAN range is unchanged from the old test even though it now lives at a
    /// different IVP slot internally. Traced by hand for this fixture: the bind offset (3, 4, 0) crosses into IVP as
    /// (3, 0, 4) × <see cref="Metre"/>, and scoring that arm against the Y axis gives the largest
    /// <c>|anchor × axis|²</c> of the three candidates — the same physical axis the old, Source-space arithmetic
    /// picked, just relabelled.
    /// </remarks>
    [Test]
    public void Create_WithThreeUnequalAxisRanges_GivesTheTwistTheAxisItTurnsAbout()
    {
        RagdollConstraint constraint = new(
            0,
            1,
            new ConstraintAxis(-5f, 5f, 0f),
            new ConstraintAxis(-45f, 45f, 0f),
            new ConstraintAxis(-20f, 20f, 0f));

        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(PhysicsWith(constraint), RagdollSkeletons.Straight())!, Straight());

        IvpRagdollJoint joint = ragdoll.Joints!.Joints[0].ShouldBeOfType<IvpRagdollJoint>();

        const float Radian = 0.017453292f;

        joint.Constraint.Twist.Lower.ShouldBe(-20f * Radian, Tolerance, "the axis the anchor turns about, unchanged by the IVP permutation");
        joint.Constraint.Twist.Upper.ShouldBe(20f * Radian, Tolerance);
    }

    /// <remarks>
    /// **One free axis is a hinge** (`FUN_18000cc20`, B981): the pivot is the child's origin where it was made and the axis its own, so
    /// a child made 90 degrees off about another axis is left where it is. The range is the file's own, the one the parser marks
    /// clockwise. *The control*: the two turned bodies are not aligned about the hinge.
    /// </remarks>
    [Test]
    public void Create_WithOneFreeAxis_MakesAHingeWhereTheBodiesStand()
    {
        ConstraintAxis shut = new(0f, 0f, 0f);
        RagdollConstraint knee = new(0, 1, shut, shut, new ConstraintAxis(-10f, 116f, 0f));
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        (Vector3, Quaternion)[] start =
            [(Vector3.Zero, Quaternion.Identity), (new Vector3(3f, 4f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitX, MathF.PI / 2f))];

        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(PhysicsWith(knee), RagdollSkeletons.Straight())!, start);
        IvpHingeJoint hinge = ragdoll.Joints!.Joints[0].ShouldBeOfType<IvpHingeJoint>();

        hinge.Limit.Lower.ShouldBe(-10f * 0.017453292f, 1e-6f);
        hinge.Limit.Upper.ShouldBe(116f * 0.017453292f, 1e-6f);

        // Source z is IVP −y, in the child's frame; the child turned a quarter about x, so its z stands along Source −y, IVP −z.
        hinge.Axis.A.Y.ShouldBe(-1f, 1e-5f);
        hinge.Axis.B.Z.ShouldBe(-1f, 1e-5f, "the same world axis, in the parent's frame");
        hinge.Pivot.B.X.ShouldBe(3f * Metre, 1e-5f);
        hinge.Pivot.B.Z.ShouldBe(4f * Metre, 1e-5f, "the child's origin, seen from the parent");

        world.SimulateFrames(0.5d);

        ragdoll.State()[1].Orientation.X.ShouldBe(start[1].Item2.X, 1e-4f, "a hinge holds the pose it was made in");
        ragdoll.State()[0].Orientation.W.ShouldBe(1f, 1e-4f);
    }

    /// <remarks>
    /// **A corpse's unit holds its parts from the last its joints name to the first**, each joint naming its parent and then its child
    /// (`FUN_18003c5d0`, `FUN_180074a30`): one joint gives the child, then the root. *Joint by joint, child first, gave the same two
    /// the same way for one joint*, so there are two here: root–child and child–tip would then read child, root, tip.
    /// </remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Add_AGroupOfTwoJoints_UnitesTheMovableBodiesFromTheLastNamed(bool rootHeld)
    {
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRigidBody[] bodies = [new() { Immovable = rootHeld }, new(), new()];

        foreach (IvpRigidBody body in bodies)
        {
            world.Simulation.Add(body);
        }

        IvpConstraintGroup group = new();
        group.Joints.Add(Hung(bodies[1], bodies[0]));
        group.Joints.Add(Hung(bodies[2], bodies[1]));

        world.Simulation.Add(group).Cores.ShouldBe(rootHeld ? [bodies[2], bodies[1]] : [bodies[2], bodies[1], bodies[0]]);

        static IvpRagdollJoint Hung(IvpRigidBody child, IvpRigidBody parent) => new()
        {
            BodyA = child,
            BodyB = parent,
            Constraint = IvpRagdollConstraint.FromDegrees((-30f, 30f), (-30f, 30f), (-30f, 30f), IvpConstraintFrame.Identity, IvpConstraintFrame.Identity),
        };
    }

    /// <remarks>
    /// **No free axis is a weld with a tenth of a radian of cone**, whatever angle the file shuts it at (`FUN_1800393d0`'s first
    /// branch): shut at 5 on all three, it is held at 0 and not at 5. **Two are a three-axis joint with one range shut.**
    /// </remarks>
    [Test]
    public void Create_WithNoFreeAxisOrTwo_MakesAThreeAxisJoint()
    {
        ConstraintAxis shut = new(5f, 5f, 0f);
        ConstraintAxis open = new(-30f, 30f, 0f);

        IvpRagdollConstraint welded = Made(shut, shut, shut);

        welded.Twist.Lower.ShouldBe(0f);
        welded.Twist.Upper.ShouldBe(0f);
        welded.Swing.Lower.ShouldBe(0f);
        welded.Swing.Upper.ShouldBe(0f);
        welded.Cone.Lower.ShouldBe(0.99500417f, 1e-6f, "cos 0.1");

        Made(open, open, shut).Cone.Lower.ShouldBe(0.86602540f, 1e-6f, "cos 30°, the wider of the two swings");

        static IvpRagdollConstraint Made(ConstraintAxis x, ConstraintAxis y, ConstraintAxis z)
        {
            IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
            RagdollBody body = RagdollBody.Build(PhysicsWith(new RagdollConstraint(0, 1, x, y, z)), RagdollSkeletons.Straight())!;

            return IvpRagdoll.Create(world, body, Straight()).Joints!.Joints[0].ShouldBeOfType<IvpRagdollJoint>().Constraint;
        }
    }

    /// <remarks>
    /// **A hinge past its limit turns back into it and takes nothing else with it**: 30 degrees past the stop, about each of the three
    /// axes a file can free, with the bodies' other axes and their pivot left alone. *The control*: the same turn the other way is
    /// inside the limit and stays.
    /// </remarks>
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public void Simulate_AHingePastItsLimit_ComesBackToIt(int free)
    {
        (float past, float off, float apart) = Settled(-30f);

        past.ShouldBeGreaterThan(-0.02f, "back at the stop, and free past it");
        off.ShouldBeLessThan(1e-3f);
        apart.ShouldBeLessThan(0.05f, "the pivot holds");
        Settled(30f).Angle.ShouldBe(30f * MathF.PI / 180f, 1e-3f, "the control");

        (float Angle, float Off, float Apart) Settled(float degrees)
        {
            ConstraintAxis shut = new(0f, 0f, 0f);
            ConstraintAxis[] axes = [shut, shut, shut];
            axes[free] = new ConstraintAxis(0f, 116f, 0f);
            Vector3 about = new(free == 0 ? 1f : 0f, free == 1 ? 1f : 0f, free == 2 ? 1f : 0f);
            Vector3 arm = new(3f, 4f, 0f);
            IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
            IvpRagdoll ragdoll = IvpRagdoll.Create(
                world,
                RagdollBody.Build(PhysicsWith(new RagdollConstraint(0, 1, axes[0], axes[1], axes[2])), RagdollSkeletons.Straight())!,
                [(Vector3.Zero, Quaternion.Identity), (arm, Quaternion.CreateFromAxisAngle(about, degrees * MathF.PI / 180f))]);

            world.SimulateFrames(0.5d);

            (Vector3 Position, Quaternion Orientation)[] state = ragdoll.State();
            Quaternion between = Quaternion.Conjugate(state[0].Orientation) * state[1].Orientation;
            Vector3 turned = new(between.X, between.Y, between.Z);
            float along = Vector3.Dot(turned, about);

            return (
                2f * MathF.Atan2(along, between.W),
                (turned - (about * along)).Length(),
                Vector3.Distance(state[1].Position, Vector3.Transform(arm, state[0].Orientation) + state[0].Position));
        }
    }

    /// <remarks>**A whole turn is no limit** (`FUN_18003b7d0`), and anything short of one is.</remarks>
    [TestCase(180f, false)]
    [TestCase(179f, true)]
    public void Create_AHingeFreeThroughAFullTurn_HasNoLimit(float most, bool limited)
    {
        ConstraintAxis shut = new(0f, 0f, 0f);
        RagdollConstraint wheel = new(0, 1, shut, shut, new ConstraintAxis(-180f, most, 0f));
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));

        IvpRagdoll.Create(world, RagdollBody.Build(PhysicsWith(wheel), RagdollSkeletons.Straight())!, Straight())
            .Joints!.Joints[0].ShouldBeOfType<IvpHingeJoint>().Limit.Limited.ShouldBe(limited);
    }

    /// <remarks>
    /// **The three-axis joint's limits are what they are compared with** (B981), in the direction the parser's clockwise flag gives
    /// them: y −35..12 lets a child turn 20 degrees back about its own y and not 20 forward. *The control* is the first half: the same
    /// joint, the same size of turn, the other way, left alone — before B981 it was the other way round.
    ///
    /// **The order of the axes is part of the fixture.** The engine measures the narrower swing against the wider axis without asking
    /// which way round the three stand, so a joint whose wider swing is the axis AFTER the twist has its narrower range mirrored.
    /// Here the narrower is the one after, and reads as the file states it.
    /// </remarks>
    [Test]
    public void Simulate_AJointWithAnUnevenRange_StopsOnlyTheSideTheFileShuts()
    {
        Turned(-20f).ShouldBe(-20f, 0.05f, "inside −35..12");
        Turned(20f).ShouldBeLessThan(13f, "brought back to 12");

        static float Turned(float degrees)
        {
            RagdollConstraint hip = new(
                0, 1, new ConstraintAxis(-40f, 40f, 0f), new ConstraintAxis(-35f, 12f, 0f), new ConstraintAxis(-79f, 35f, 0f));
            IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
            IvpRagdoll ragdoll = IvpRagdoll.Create(
                world,
                RagdollBody.Build(PhysicsWith(hip), RagdollSkeletons.Straight())!,
                [
                    (Vector3.Zero, Quaternion.Identity),
                    (new Vector3(3f, 4f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f)),
                ]);

            // One step stages the correction, the next turns the bodies by it.
            world.Simulate(Step);
            world.Simulate(Step);
            world.Simulate(Step);

            (Vector3, Quaternion Orientation)[] state = ragdoll.State();
            Quaternion between = Quaternion.Conjugate(state[0].Orientation) * state[1].Orientation;

            return 2f * MathF.Atan2(between.Y, between.W) * 180f / MathF.PI;
        }
    }

    /// <remarks>
    /// **The push off the killing blow spins each body in its own frame** (`FUN_180076a90`, B980). The child lies a quarter turn about
    /// Source z, so a force up at the struck root, 10 inches behind it along x, turns it about its own x and not its y. *The control*:
    /// upright, the same blow turns it about y, IVP z.
    /// </remarks>
    [Test]
    public void Kill_ABodyLyingAtAnAngle_SpinsAboutItsOwnAxis()
    {
        (float X, float Y, float Z) upright = Spin(Quaternion.Identity);
        (float X, float Y, float Z) turned = Spin(Quaternion.CreateFromAxisAngle(Vector3.UnitZ, MathF.PI / 2f));

        MathF.Abs(upright.Z).ShouldBeGreaterThan(1f, "the control: about Source y");
        MathF.Abs(upright.X).ShouldBeLessThan(1e-3f);
        MathF.Abs(turned.X).ShouldBe(MathF.Abs(upright.Z), 1e-2f);
        MathF.Abs(turned.Z).ShouldBeLessThan(1e-3f);

        static (float X, float Y, float Z) Spin(Quaternion lying)
        {
            IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
            IvpRagdoll ragdoll = IvpRagdoll.Create(
                world,
                RagdollBody.Build(PhysicsWith(new RagdollConstraint(1, 1, JointAxis, JointAxis, JointAxis)), RagdollSkeletons.Straight())!,
                [(Vector3.Zero, Quaternion.Identity), (new Vector3(10f, 0f, 0f), lying)]);

            ragdoll.Kill(new Vector3(0f, 0f, 1200f), forceBone: 0);

            return ragdoll.Bodies[1].PendingAngularVelocity;
        }
    }

    /// <remarks>**Every push ends in the limit**, 2000 in/s (`FUN_18001a7f0`, B980): 40,000 through ten kilos asks for 4,000.</remarks>
    [Test]
    public void Kill_ABlowPastTheSpeedLimit_IsHeldToIt()
    {
        IvpRagdoll ragdoll = KillRagdoll(out _, out _);

        ragdoll.Kill(new Vector3(40000f, 0f, 0f), forceBone: 0);

        ragdoll.Bodies[0].PendingVelocity.X.ShouldBe(2000f * Metre, 1e-2f);
    }

    /// <remarks>
    /// **Ported from <c>Create_AnElementWithHullInertia_TakesThePerAxisInertiaOfItsTemplate</c> (B403).**
    /// <see cref="RagdollElement.IvpHullInertia"/> is read directly by <see cref="IvpRagdollWorld"/>'s <c>Create</c> —
    /// no axis swap and no Source conversion, unlike the deleted engine's <c>HullInertia</c> — so the prediction is
    /// taken straight from the fixture's raw IVP numbers, (1, 3, 2) per kilogram at mass 2: (2, 6, 4), scaled back up
    /// by <c>Squared</c> for a readable assertion. The floor (`0.1 × length`) is about 0.075 × <c>Squared</c>⁻¹,
    /// under every axis, so it changes nothing.
    /// </remarks>
    [Test]
    public void Create_AnElementWithHullInertia_TakesThePerAxisInertiaOfItsTemplate()
    {
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(WithMassProperties(), RagdollSkeletons.Straight())!, TurnedChild());

        IvpRigidBody child = ragdoll.Bodies[1];
        const float Squared = IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre;

        (child.Inertia.X * Squared).ShouldBe(2f, 1e-3f);
        (child.Inertia.Y * Squared).ShouldBe(6f, 1e-3f);
        (child.Inertia.Z * Squared).ShouldBe(4f, 1e-3f);
        (child.InverseInertia.Z * child.Inertia.Z).ShouldBe(1f, 1e-4f, "reciprocals, whatever axis they land on");
        child.InverseMass.ShouldBe(0.5f, 1e-6f, "mass has no unit crossing to make, so this is unchanged from the old test");
    }

    /// <remarks>
    /// **Ported from <c>Create_AJoint_AnchorsBothEndsInCoreSpace</c> (B403).** <see cref="IvpRagdollJoint.AnchorA"/>
    /// and <see cref="IvpRagdollJoint.AnchorB"/> are stored in IVP metres and axes now, not Source inches — so the
    /// old prediction (Source `(-1, 0, ?)` and `(3, 2, ?)`) is re-derived here from the same raw fixture: the
    /// child's own offset is <c>-IvpMassCenter</c> = <c>-(Metre, 0, 0)</c>, and the parent's anchor is the bind
    /// offset <c>(3, 4, 0)</c> converted through <see cref="IvpTransform.Position"/> — <c>(3, 0, 4) × Metre</c> —
    /// plus the parent's own offset, <c>-(0, 0, 2 × Metre)</c>: <c>(3, 0, 2) × Metre</c>. Source Y crossed into IVP
    /// Z, which is why the assertions read <c>AnchorB.Z</c> where the old test read <c>AnchorB.Y</c>.
    /// </remarks>
    [Test]
    public void Create_AJoint_AnchorsBothEndsInCoreSpace()
    {
        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(WithMassProperties(), RagdollSkeletons.Straight())!, TurnedChild());

        IvpRagdollJoint joint = ragdoll.Joints!.Joints[0].ShouldBeOfType<IvpRagdollJoint>();

        joint.AnchorA.X.ShouldBe(-Metre, 1e-4f);
        joint.AnchorA.Y.ShouldBe(0f, 1e-4f);
        joint.AnchorB.X.ShouldBe(3f * Metre, 1e-4f);
        joint.AnchorB.Z.ShouldBe(2f * Metre, 1e-4f, "Source Y, which crosses into IVP Z");
    }

    /// <remarks>
    /// **Ported from <c>Create_AJointWhoseChildTurnsEasilyAboutOneAxis_GivesThatAxisTheTwist</c> (B403,
    /// `docs/findings/51`).** The fixture's raw hull inertia — root isotropic, child thin about its OWN raw Y —
    /// crosses the P permutation exactly as the anchors and axes do, so the same physical axis (thin about the
    /// child's inertia, matching one end of the 45° range) still wins and the predicted radian range is unchanged
    /// from the old test.
    /// </remarks>
    [Test]
    public void Create_AJointWhoseChildTurnsEasilyAboutOneAxis_GivesThatAxisTheTwist()
    {
        const float Squared = IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre;

        RagdollConstraint constraint = new(
            0,
            1,
            new ConstraintAxis(-5f, 5f, 0f),
            new ConstraintAxis(-45f, 45f, 0f),
            new ConstraintAxis(-20f, 20f, 0f));

        PhysicsModel physics = PhysicsModel.From(
            [
                new PhysicsSolid(0, "bip_root", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f),
                new PhysicsSolid(1, "bip_child", "bip_root", "flesh", 2f, 1f, 0f, 0f, 20f, 0f),
            ],
            [constraint],
            2,
            checksum: 0,
            collisionRules: null,
            hulls: null,
            massProperties:
            [
                new PhysicsMassProperties(Vector3.Zero, new Vector3(1f, 1f, 1f) / Squared),

                // Raw IVP, per the fixture's own comment in the deleted test: about Source (1, 0.001, 1) per kilogram.
                new PhysicsMassProperties(Vector3.Zero, new Vector3(1f, 1f, 0.001f) / Squared),
            ]);

        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(physics, RagdollSkeletons.Straight())!, Straight());

        IvpRagdollJoint joint = ragdoll.Joints!.Joints[0].ShouldBeOfType<IvpRagdollJoint>();

        const float Radian = 0.017453292f;

        joint.Constraint.Twist.Lower.ShouldBe(-45f * Radian, Tolerance, "the axis the child turns easily about, unchanged by the IVP permutation");
        joint.Constraint.Twist.Upper.ShouldBe(45f * Radian, Tolerance);
    }

    /// <remarks>
    /// **Ported from <c>Create_AJointWithBothAnchorsOffTheBone_ScoresTheirSquaredArmsFromEachCore</c> (B403).** The
    /// anchors are re-derived from the same raw fixture directly, since they are IVP quantities now: the child's
    /// mass centre is the raw <c>(-3, 2, -1) × Metre</c>, so its own anchor is <c>(3, -2, 1) × Metre</c>; the
    /// parent's is the bind offset <c>(3, 4, 0)</c> through <see cref="IvpTransform.Position"/> — <c>(3, 0, 4) × Metre</c>
    /// — plus its own offset <c>-(3, 0, 1) × Metre</c>, giving <c>(0, 0, 3) × Metre</c>. The winning axis and its
    /// 45° range are unchanged by the same permutation argument as the test above.
    /// </remarks>
    [Test]
    public void Create_AJointWithBothAnchorsOffTheBone_ScoresTheirSquaredArmsFromEachCore()
    {
        const float Squared = IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre;

        RagdollConstraint constraint = new(
            0,
            1,
            new ConstraintAxis(-5f, 5f, 0f),
            new ConstraintAxis(-45f, 45f, 0f),
            new ConstraintAxis(-20f, 20f, 0f));

        PhysicsModel physics = PhysicsModel.From(
            [
                new PhysicsSolid(0, "bip_root", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f),
                new PhysicsSolid(1, "bip_child", "bip_root", "flesh", 2f, 1f, 0f, 0f, 20f, 0f),
            ],
            [constraint],
            2,
            checksum: 0,
            collisionRules: null,
            hulls: null,
            massProperties:
            [
                new PhysicsMassProperties(new Vector3(3f, 0f, 1f) * Metre, new Vector3(1f, 1f, 1f) / Squared),
                new PhysicsMassProperties(new Vector3(-3f, 2f, -1f) * Metre, new Vector3(1f, 1f, 1f) / Squared),
            ]);

        IvpRagdollWorld world = new(Step, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRagdoll ragdoll = IvpRagdoll.Create(world, RagdollBody.Build(physics, RagdollSkeletons.Straight())!, Straight());

        IvpRagdollJoint joint = ragdoll.Joints!.Joints[0].ShouldBeOfType<IvpRagdollJoint>();

        // The anchors this score is taken over, so a wrong answer below cannot be blamed on the fixture.
        joint.AnchorA.X.ShouldBe(3f * Metre, 1e-3f);
        joint.AnchorA.Z.ShouldBe(1f * Metre, 1e-3f);
        joint.AnchorB.Z.ShouldBe(3f * Metre, 1e-3f);

        const float Radian = 0.017453292f;

        joint.Constraint.Twist.Lower.ShouldBe(-45f * Radian, Tolerance, "the axis with the largest squared arms, unchanged by the IVP permutation");
        joint.Constraint.Twist.Upper.ShouldBe(45f * Radian, Tolerance);
    }

    /// <summary>The two-solid ragdoll whose surfaces carry a mass centre and inertia, in IVP metres — for the anchor and inertia tests.</summary>
    private static PhysicsModel WithMassProperties()
    {
        const float Squared = IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre;

        return PhysicsModel.From(
            [
                new PhysicsSolid(0, "bip_root", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f),
                new PhysicsSolid(1, "bip_child", "bip_root", "flesh", 2f, 1f, 0f, 0f, 20f, 0f),
            ],
            [new RagdollConstraint(0, 1, JointAxis, JointAxis, JointAxis)],
            2,
            checksum: 0,
            collisionRules: null,
            hulls: null,
            massProperties:
            [
                new PhysicsMassProperties(new Vector3(0f, 0f, 2f * Metre), new Vector3(1f, 1f, 1f) / Squared),
                new PhysicsMassProperties(new Vector3(Metre, 0f, 0f), new Vector3(1f, 3f, 2f) / Squared),
            ]);
    }

    private static readonly ConstraintAxis JointAxis = new(-30f, 30f, 0f);

    private static PhysicsModel PhysicsWith(RagdollConstraint constraint) =>
        PhysicsModel.From(
            [
                new PhysicsSolid(0, "bip_root", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f),
                new PhysicsSolid(1, "bip_child", "bip_root", "flesh", 2f, 1f, 0f, 0f, 20f, 0f),
            ],
            [constraint],
            2,
            checksum: 0,
            collisionRules: null,
            hulls: null,
            massProperties: RagdollMasses.Uniform(2));

    private static float Separation(IvpRagdoll ragdoll)
    {
        (Vector3 Position, Quaternion Orientation)[] state = ragdoll.State();

        return (state[1].Position - (state[0].Position + Vector3.Transform(new Vector3(3f, 4f, 0f), state[0].Orientation))).Length();
    }

    private static IvpRagdoll Ragdoll(out IvpRagdollWorld world, out IvpSimulation simulation, (Vector3, Quaternion)[] start)
    {
        world = new IvpRagdollWorld(1f / 66f, new Vector3(0f, 0f, -800f), new VphysicsSurfaceProps([]));
        simulation = world.Simulation;

        return IvpRagdoll.Create(world, RagdollBody.Build(Physics(), RagdollSkeletons.Straight())!, start);
    }

    /// <summary>The root and child in another test's world, their masses at their bones.</summary>
    internal static IvpRagdoll Pair(IvpRagdollWorld world) =>
        IvpRagdoll.Create(
            world,
            RagdollBody.Build(PhysicsWith(new RagdollConstraint(0, 1, JointAxis, JointAxis, JointAxis)), RagdollSkeletons.Straight())!,
            Straight());

    private static (Vector3, Quaternion)[] Straight() =>
        [(Vector3.Zero, Quaternion.Identity), (new Vector3(3f, 4f, 0f), Quaternion.Identity)];

    private static (Vector3, Quaternion)[] TurnedChild() =>
        [(Vector3.Zero, Quaternion.Identity), (new Vector3(3f, 4f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, System.MathF.PI / 2f))];

    /// <summary>A root and a child with a joint of ±30° on each axis, the child's mass centre one inch along its own X.</summary>
    private static PhysicsModel Physics()
    {
        ConstraintAxis axis = new(-30f, 30f, 0f);
        const float Squared = IvpTransform.InchesPerMetre * IvpTransform.InchesPerMetre;

        return PhysicsModel.From(
            [
                new PhysicsSolid(0, "bip_root", "", "flesh", 10f, 1f, 0f, 0f, 100f, 0f),
                new PhysicsSolid(1, "bip_child", "bip_root", "flesh", 2f, 1f, 0f, 0f, 20f, 0f),
            ],
            [new RagdollConstraint(0, 1, axis, axis, axis)],
            2,
            checksum: 0,
            collisionRules: null,
            hulls: null,
            massProperties:
            [
                new PhysicsMassProperties(Vector3.Zero, new Vector3(1f, 1f, 1f) / Squared),
                new PhysicsMassProperties(new Vector3(Metre, 0f, 0f), new Vector3(1f, 1f, 1f) / Squared),
            ]);
    }
}
