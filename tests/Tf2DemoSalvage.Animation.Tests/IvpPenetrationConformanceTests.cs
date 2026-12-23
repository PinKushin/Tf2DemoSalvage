using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Probe.Oracle;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>Two bodies found inside each other are pushed apart — <c>IVP_Anomaly_Manager</c>'s slots 7 and 2 (B979).</summary>
/// <remarks>
/// **Read from the disassembly**: <c>FUN_180089660</c>, <c>FUN_1800896b0</c>, <c>FUN_180089b70</c>, vphysics' override
/// <c>FUN_180016cc0</c> and the constraint group's <c>FUN_18003cff0</c> and tail of <c>FUN_18003c780</c>
/// (`docs/findings/51`, *Two bodies inside each other*). A crate dropped inside a crate moves as the shipped DLL moves it, speed for
/// speed, for its first quarter second (`ivp-phy-drop` beside `vphysics-drop phy`).
/// </remarks>
public sealed class IvpPenetrationConformanceTests
{
    private const double Step = 1d / 66d;
    private const double Gravity = 20d;

    /// <summary><c>|g| · 4 · step</c>.</summary>
    private const float Speed = (float)(Gravity * 4d / 66d);

    private const float Close = 1e-5f;

    [Test]
    public void PenetrationSpeed_TheBases_IsFourStepsOfGravity() =>
        ((IIvpAnomalyManager)Manager()).PenetrationSpeed(Environment(Manager())).ShouldBe(Speed, Close);

    /// <remarks>
    /// **Out through the face the body's center is least behind**: a cube of half 4 at the origin, the mover 3 up its z, is a unit
    /// behind the top and four or more behind every other face. A push is a velocity here, whatever the mass.
    /// </remarks>
    [Test]
    public void Penetrated_InsideAnImmovableCube_PushesTheMoverOutOfTheNearestFace()
    {
        VphysicsAnomalyManager manager = Manager();
        IvpCollisionObject still = Subject((0d, 0d, 0d), immovable: true);
        IvpCollisionObject mover = Subject((0.5d, 0d, 3d), mass: 7f);

        manager.Penetrated(Environment(manager), Pair(mover, still), Speed);

        mover.Core!.PendingVelocity.ShouldBe((0f, 0f, Speed));
        mover.Core.PendingAngularVelocity.ShouldBe((0f, 0f, 0f));
        still.Core!.PendingVelocity.ShouldBe((0f, 0f, 0f));
    }

    /// <remarks>
    /// **A body already leaving at a tenth of the speed is left alone**, and the staged velocity counts. *The control*: just under it is
    /// pushed. The order of the two objects does not matter: the still one is the first here.
    /// </remarks>
    [TestCase(0.11f, 0f)]
    [TestCase(0.09f, Speed)]
    public void Penetrated_AMoverAlreadyLeaving_IsPushedOnlyBelowATenthOfTheSpeed(float share, float pushed)
    {
        VphysicsAnomalyManager manager = Manager();
        IvpCollisionObject still = Subject((0d, 0d, 0d), immovable: true);
        IvpCollisionObject mover = Subject((0d, 0d, 3d));
        mover.Core!.PreviousVelocity = (0f, 0f, share * Speed);

        manager.Penetrated(Environment(manager), Pair(still, mover), Speed);

        mover.Core.PendingVelocity.Z.ShouldBe(pushed, Close);
    }

    /// <remarks>**A sleeping mover is not pushed off a static object**: unit state 8.</remarks>
    [Test]
    public void Penetrated_ASleepingMover_StaysAsleep()
    {
        VphysicsAnomalyManager manager = Manager();
        IvpCollisionObject mover = Subject((0d, 0d, 3d));
        mover.Core!.UnitState = 8;

        manager.Penetrated(Environment(manager), Pair(mover, Subject((0d, 0d, 0d), immovable: true)), Speed);

        mover.Core.PendingVelocity.ShouldBe((0f, 0f, 0f));
    }

    /// <remarks>
    /// **Two movable bodies part along the line between them, by the lighter one's mass, and both impulses land at the first one's
    /// center**: 2 kg and 6 kg, 3 apart along x. The impulse is 2·speed, so the first leaves at the speed and the second at a third of
    /// it. The arm is along the push, so the only spin is the binary's own step's worth about x, one each way.
    /// </remarks>
    [Test]
    public void Penetrated_TwoMovableBodies_PartByTheLighterMass()
    {
        VphysicsAnomalyManager manager = Manager();
        IvpCollisionObject first = Subject((0d, 0d, 0d), mass: 2f);
        IvpCollisionObject second = Subject((3d, 0d, 0d), mass: 6f);

        manager.Penetrated(Environment(manager), Pair(first, second), Speed);

        first.Core!.PendingVelocity.X.ShouldBe(-Speed, Close);
        second.Core!.PendingVelocity.X.ShouldBe(Speed / 3f, Close);
        first.Core.PendingAngularVelocity.X.ShouldBe(-(float)Step, Close);
        second.Core.PendingAngularVelocity.X.ShouldBe((float)Step, Close);
    }

    /// <remarks>
    /// **A movable pair is parted once a `Simulate`**, whichever way round it is named, and again after the next begins.
    /// </remarks>
    [Test]
    public void Penetrated_TheSamePairTwice_IsPushedOnceASimulate()
    {
        VphysicsAnomalyManager manager = Manager();
        IvpImpactEnvironment environment = Environment(manager);
        IvpCollisionObject first = Subject((0d, 0d, 0d));
        IvpCollisionObject second = Subject((3d, 0d, 0d));

        manager.Penetrated(environment, Pair(first, second), Speed);
        manager.Penetrated(environment, Pair(second, first), Speed);

        first.Core!.PendingVelocity.X.ShouldBe(-Speed, Close, "once");

        manager.BeginSimulate();
        manager.Penetrated(environment, Pair(first, second), Speed);

        first.Core.PendingVelocity.X.ShouldBe(-2f * Speed, Close);
    }

    /// <remarks>
    /// **The group's pairs wait for its next solve, and are sized by the whole corpse** (`FUN_18003c780`): twice gravity's step times
    /// all three masses, 1 + 2 + 3, so the 1 kg part leaves at `2·|g|·step·6` and the 3 kg one at a third of that. A part the group
    /// does not hold is dropped.
    /// </remarks>
    [Test]
    public void SolvePenetration_TwoPartsOfOneCorpse_ArePartedAfterTheSolveByTheCorpsesMass()
    {
        VphysicsAnomalyManager manager = Manager();
        IvpCollisionObject light = Subject((0d, 0d, 0d), mass: 1f);
        IvpCollisionObject middle = Subject((0d, 50d, 0d), mass: 2f);
        IvpCollisionObject heavy = Subject((3d, 0d, 0d), mass: 3f);
        IvpConstraintGroup group = new() { Environment = Environment(manager) };
        group.Joints.Add(Loose(light, middle));
        group.Joints.Add(Loose(heavy, middle));

        group.SolvePenetration(light, heavy);
        group.SolvePenetration(light, Subject((1d, 0d, 0d)));
        light.Core!.PendingVelocity.ShouldBe((0f, 0f, 0f), "only remembered");

        group.SolveOverStep((float)Step, 66f);

        float size = (float)(2d * Gravity * Step * 6d);
        light.Core.PendingVelocity.X.ShouldBe(-size, 1e-4f);
        heavy.Core!.PendingVelocity.X.ShouldBe(size / 3f, 1e-4f);

        group.SolveOverStep((float)Step, 66f);
        light.Core.PendingVelocity.X.ShouldBe(-size, 1e-4f, "and forgotten");
    }

    /// <remarks>**Four pairs are remembered and a fifth is dropped**: five parts in a row, each overlapping the hub.</remarks>
    [Test]
    public void SolvePenetration_AFifthPair_IsDropped()
    {
        VphysicsAnomalyManager manager = Manager();
        IvpCollisionObject hub = Subject((0d, 0d, 0d), mass: 1f);
        IvpConstraintGroup group = new() { Environment = Environment(manager) };
        List<IvpCollisionObject> parts = [];

        for (int index = 0; index < 5; index++)
        {
            parts.Add(Subject((2d + index, 0d, 0d)));
            group.Joints.Add(Loose(parts[index], hub));
        }

        foreach (IvpCollisionObject part in parts)
        {
            group.SolvePenetration(hub, part);
        }

        group.SolveOverStep((float)Step, 66f);

        parts[3].Core!.PendingVelocity.X.ShouldBeGreaterThan(1f, "the control: the fourth");
        parts[4].Core!.PendingVelocity.X.ShouldBe(0f);
    }

    /// <remarks>
    /// **The client sends two parts of one corpse to its group and leaves every other pair to IVP** (`physics.cpp:304-329`): two
    /// corpses, or a corpse and the world, are not one ragdoll.
    /// </remarks>
    [Test]
    public void ShouldSolvePenetration_OnlyTwoPartsOfOneRagdoll_GoToItsGroup()
    {
        IvpRagdollWorld world = new(1f / 66f, Vector3.Zero, new VphysicsSurfaceProps([]));
        IvpRagdoll corpse = IvpRagdollTests.Pair(world);
        IvpRagdoll other = IvpRagdollTests.Pair(world);
        Dictionary<IvpRigidBody, IvpRagdoll> owners = new() { [corpse.Bodies[0]] = corpse, [corpse.Bodies[1]] = corpse, [other.Bodies[1]] = other };
        ClientCollisionEvent client = new(owners.GetValueOrDefault);
        IvpCollisionObject root = new() { Core = corpse.Bodies[0] };
        IvpCollisionObject child = new() { Core = corpse.Bodies[1] };
        corpse.Bodies[0].UnitState = 1;
        corpse.Bodies[1].UnitState = 1;

        client.ShouldSolvePenetration(root, new IvpCollisionObject { Core = other.Bodies[1] }).ShouldBeTrue("two corpses");
        client.ShouldSolvePenetration(root, Subject((0d, 0d, 0d), immovable: true)).ShouldBeTrue("the world");
        corpse.Joints!.SolveOverStep(1f / 66f, 66f);
        corpse.Bodies[1].PendingAngularVelocity.X.ShouldBe(0f, "the control: neither reached the group");

        client.ShouldSolvePenetration(root, child).ShouldBeFalse();
        corpse.Joints.SolveOverStep(1f / 66f, 66f);
        corpse.Bodies[1].PendingAngularVelocity.X.ShouldNotBe(0f, "parted by the group, the binary's own spin on it");
    }

    /// <remarks>
    /// **The wiring**: a body made with its center inside a static slab is thrown up out of it on the first step, where it used to fall
    /// through. Two feet of slab, the body a tenth of a metre high in its upper half; four steps of gravity up less two down is two.
    /// </remarks>
    [Test]
    public void Simulate_ABodyMadeInsideAFloor_IsPushedOutOfIt()
    {
        IvpRagdollWorld world = new(
            1f / 66f,
            new Vector3(0f, 0f, -800f),
            new VphysicsSurfaceProps([new VphysicsSurface("default", new SurfacePhysicsParams(0.8f, 0.25f, 0f, 0f, 0f), hasSecondFriction: false)]));
        world.AddStatic(IvpTestSurface.Boxes((Vector3.Zero, new Vector3(20f, 0.5f, 20f))), Vector3.Zero, world.Surfaces.ObjectMaterial("default")!, contents: 0x1);
        IvpRagdoll body = IvpRagdoll.CreateProp(world, Prop(), [(new Vector3(0f, 0f, 10f), Quaternion.Identity)]);

        world.Simulate(1f / 66f);
        world.Simulate(1f / 66f);
        world.Simulate(1f / 66f);

        body.State()[0].Position.Z.ShouldBeGreaterThan(10f, "on its way up and out");
    }

    /// <summary>One box, a tenth of a metre half, as its own `.phy`.</summary>
    private static RagdollBody Prop()
    {
        byte[] surface = IvpTestSurface.Bytes((Vector3.Zero, new Vector3(0.1f)));
        byte[] file =
        [
            .. System.BitConverter.GetBytes(16),
            .. System.BitConverter.GetBytes(0x59485056),
            .. System.BitConverter.GetBytes(1),
            .. System.BitConverter.GetBytes(0),
            .. System.BitConverter.GetBytes(surface.Length), .. surface,
            .. System.Text.Encoding.ASCII.GetBytes("""solid { "index" "0" "name" "box" "mass" "10.0" "surfaceprop" "default" }"""),
        ];

        return RagdollBody.BuildProp(PhysicsModel.Read(file)).ShouldNotBeNull();
    }

    private static IvpRagdollJoint Loose(IvpCollisionObject a, IvpCollisionObject b) => new()
    {
        BodyA = a.Core!,
        BodyB = b.Core!,
        AnchorB = ((float)(a.Core!.Position.X - b.Core!.Position.X), (float)(a.Core.Position.Y - b.Core.Position.Y), 0f),
        Constraint = IvpRagdollConstraint.FromDegrees((-80f, 80f), (-80f, 80f), (-80f, 80f), IvpConstraintFrame.Identity, IvpConstraintFrame.Identity),
    };

    private static VphysicsAnomalyManager Manager() => new(new IvpImpactReplay.FixedAnswer(answer: true));

    private static IvpImpactEnvironment Environment(IIvpAnomalyManager manager) => new()
    {
        InverseStep = 66d,
        Step = Step,
        GravityMagnitude = Gravity,
        Limits = new IvpAnomalyLimits(2000f, 6, 3600f, 250, 1f, 1e30f),
        Anomalies = manager,
        Materials = new IvpReplayMaterials(new IvpReplayMaterial(0d, 0d, HasSecondFriction: false), 0d, 0d),
    };

    private static IvpPenetratingPair Pair(IvpCollisionObject record0, IvpCollisionObject record1) =>
        new(record0, IvpFeatureKind.Point, Side(record0), record1, IvpFeatureKind.Point, Side(record1));

    private static IvpLedgeSide Side(IvpCollisionObject subject) =>
        IvpLedgeSide.FromLedge(subject.Core!.Ledges[0], subject.Core.CoreMatrix, subject.Core.Position);

    private static IvpCollisionObject Subject((double X, double Y, double Z) at, bool immovable = false, float mass = 1f)
    {
        IvpRigidBody core = new()
        {
            Position = at,
            CoreMatrix = IvpMatrix.FromRotation((0d, 0d, 0d, 1d), at),
            Immovable = immovable,
            Mass = mass,
            InverseMass = 1f / mass,
            UnitState = 1,
            Ledges = IvpTestCube.Ledges(4f),
        };

        return new IvpCollisionObject { Core = core };
    }
}
