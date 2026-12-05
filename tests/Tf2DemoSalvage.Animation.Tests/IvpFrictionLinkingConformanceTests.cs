using System;
using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Probe.Oracle;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>
/// Finding or building the persistent friction contact a collided mindist joins, and the friction system it belongs to —
/// <c>IvpContactPoint::Allocate</c> and <c>IvpFrictionSystem::LinkContactByCore</c> (B369, D172).
/// </summary>
/// <remarks>
/// **Read from the disassembly, both functions in full** (`docs/HANDOFF.md`, item 3). Not yet pinned by an oracle probe
/// against the shipped binary — these are synthetic conformance tests against the read behaviour, not a replay.
/// </remarks>
public sealed class IvpFrictionLinkingConformanceTests
{
    [Test]
    public void FindOrAllocate_AMindistThatIsNotExact_Throws()
    {
        IvpCollisionObject first = new();
        IvpCollisionObject second = new();
        IvpMindist mindist = NewMindist(flags: 0);
        Attach(mindist, first, second);
        mindist.Flags = 0;

        IvpLedgeSide side = IvpContactGeometryConformanceTests.Anywhere();

        Should.Throw<InvalidOperationException>(() =>
            IvpFrictionLinking.FindOrAllocate(mindist, first, side, second, side, now: 0d));
    }

    [Test]
    public void FindOrAllocate_NoExistingContact_BuildsANewOneLinkedToBothObjects()
    {
        IvpCollisionObject first = new();
        IvpCollisionObject second = new();
        IvpMindist mindist = NewMindist(flags: 0xC0000);
        Attach(mindist, first, second);

        IvpLedgeSide side = IvpContactGeometryConformanceTests.Anywhere();

        IvpContactPoint point = IvpFrictionLinking.FindOrAllocate(mindist, first, side, second, side, now: 5d);

        point.FirstObject.ShouldBe(first);
        point.SecondObject.ShouldBe(second);
        first.ContactPoints.ShouldContain(point);
        second.ContactPoints.ShouldContain(point);
    }

    [Test]
    public void FindOrAllocate_AMatchingContactAlreadyOnTheFirstObject_ReusesItRatherThanBuildingAnother()
    {
        IvpCollisionObject first = new();
        IvpCollisionObject second = new();
        IvpMindist mindist = NewMindist(flags: 0xC0000);
        Attach(mindist, first, second);

        IvpLedgeSide side = IvpContactGeometryConformanceTests.Anywhere();

        IvpContactPoint built = IvpFrictionLinking.FindOrAllocate(mindist, first, side, second, side, now: 5d);
        IvpContactPoint found = IvpFrictionLinking.FindOrAllocate(mindist, first, side, second, side, now: 6d);

        found.ShouldBeSameAs(built);
    }

    [Test]
    public void FindOrAllocate_TheObjectsInTheOppositeOrder_StillFindsTheSameContact()
    {
        IvpCollisionObject first = new();
        IvpCollisionObject second = new();
        IvpMindist mindist = NewMindist(flags: 0xC0000);
        Attach(mindist, first, second);

        IvpLedgeSide side = IvpContactGeometryConformanceTests.Anywhere();

        IvpContactPoint built = IvpFrictionLinking.FindOrAllocate(mindist, first, side, second, side, now: 5d);

        // A second mindist between the same two objects and features, but read the other way round.
        IvpMindist again = NewMindist(flags: 0xC0000);
        Attach(again, first, second);

        IvpContactPoint found = IvpFrictionLinking.FindOrAllocate(again, second, side, first, side, now: 7d);

        found.ShouldBeSameAs(built);
    }

    /// <remarks>
    /// **An edge matches only itself or its twin** (<c>FUN_180086a50</c>, kind 1: <c>cp == m || cp + ((int)(*cp · 2) &gt;&gt; 17) == m</c>).
    /// Two corners of one face–face overlap are edge pairs on the same two triangles in other slots, and each is its own contact:
    /// the binary made a second contact point for the second corner of two boxes driven together (`vphysics-virtual-terrain-drop
    /// boxes`), where a same-triangle match reused the first and solved the second corner at the first one's arms (B369).
    /// </remarks>
    [Test]
    public void FindOrAllocate_EdgesOfTheSameTrianglesInOtherSlots_BuildsASecondContact()
    {
        (IvpCollisionObject first, IvpCollisionObject second, IvpLedgeSide side) = Boxes();
        IvpContactPoint built = IvpFrictionLinking.FindOrAllocate(
            Exact(first, second, Edge(10, 0), Edge(0, 2)), first, side, second, side, now: 5d);

        IvpContactPoint found = IvpFrictionLinking.FindOrAllocate(
            Exact(first, second, Edge(10, 2), Edge(0, 1)), first, side, second, side, now: 6d);

        found.ShouldNotBeSameAs(built);
    }

    /// <remarks>**An edge's twin is the same edge** — the other triangle's word for it — so a contact met from either side is one contact.</remarks>
    [Test]
    public void FindOrAllocate_TheTwinsOfItsEdges_ReusesTheContact()
    {
        (IvpCollisionObject first, IvpCollisionObject second, IvpLedgeSide side) = Boxes();
        IvpContactPoint built = IvpFrictionLinking.FindOrAllocate(
            Exact(first, second, Edge(10, 0), Edge(0, 2)), first, side, second, side, now: 5d);
        IvpLedgeEdge firstTwin = side.Topology.Hop(new IvpLedgeEdge(10, 0));
        IvpLedgeEdge secondTwin = side.Topology.Hop(new IvpLedgeEdge(0, 2));
        firstTwin.Triangle.ShouldNotBe(10, "the control: the twin is on another triangle");

        IvpContactPoint found = IvpFrictionLinking.FindOrAllocate(
            Exact(first, second, new IvpSynapse(firstTwin, IvpFeatureKind.Edge), new IvpSynapse(secondTwin, IvpFeatureKind.Edge)),
            first, side, second, side, now: 6d);

        found.ShouldBeSameAs(built);
    }

    /// <remarks>
    /// **A point matches any edge leaving the same vertex** (kind 0: the same ledge, and the edge words' low sixteen bits equal).
    /// </remarks>
    [Test]
    public void FindOrAllocate_APointNamedThroughAnotherEdgeOfItsVertex_ReusesTheContact()
    {
        (IvpCollisionObject first, IvpCollisionObject second, IvpLedgeSide side) = Boxes();
        IvpSynapse face = new(new IvpLedgeEdge(1, 0), IvpFeatureKind.Triangle);
        IvpContactPoint built = IvpFrictionLinking.FindOrAllocate(
            Exact(first, second, new IvpSynapse(new IvpLedgeEdge(0, 0), IvpFeatureKind.Point), face), first, side, second, side, now: 5d);
        IvpLedgeEdge sameVertex = new(1, 0);
        side.Topology.Start(sameVertex).ShouldBe(side.Topology.Start(new IvpLedgeEdge(0, 0)), "the control: both edges leave point 0");

        IvpContactPoint found = IvpFrictionLinking.FindOrAllocate(
            Exact(first, second, new IvpSynapse(sameVertex, IvpFeatureKind.Point), face), first, side, second, side, now: 6d);

        found.ShouldBeSameAs(built);
    }

    private static (IvpCollisionObject, IvpCollisionObject, IvpLedgeSide) Boxes() =>
        (new IvpCollisionObject(), new IvpCollisionObject(),
         IvpLedgeSide.FromLedge(IvpTestCube.Ledges(4f)[0], IvpMatrix.FromRotation((0f, 0f, 0f, 1f), (0d, 0d, 0d)), (0d, 0d, 0d)));

    private static IvpSynapse Edge(int triangle, int slot) => new(new IvpLedgeEdge(triangle, slot), IvpFeatureKind.Edge);

    private static IvpMindist Exact(IvpCollisionObject first, IvpCollisionObject second, IvpSynapse zero, IvpSynapse one)
    {
        IvpMindist mindist = new(zero, one, extraRadius: 0f) { Flags = 0xC0000 };
        Attach(mindist, first, second);
        return mindist;
    }

    /// <remarks>
    /// **Two movable cores with no system build one and are simulated as one unit** — <c>FUN_180090e50</c>'s "a new system, M joins,
    /// S joins", then the unit merge it ends with.
    /// </remarks>
    [Test]
    public void LinkContactByCore_TwoMovableCoresWithNoSystem_BuildOneAndMergeTheirUnits()
    {
        IvpRigidBody first = new() { Unit = new IvpSimulationUnit() };
        IvpRigidBody second = new() { Unit = new IvpSimulationUnit() };
        IvpImpactEnvironment environment = NewEnvironment();
        (IvpRigidBody, IvpRigidBody)? merged = null;
        environment.MergeUnits = (a, b) => merged = (a, b);

        IvpFrictionSystem system = IvpFrictionLinking.LinkContactByCore(ContactBetween(first, second), first, second, environment);

        first.FrictionInfo!.System.ShouldBeSameAs(system);
        second.FrictionInfo!.System.ShouldBeSameAs(system);
        system.MovableCores.ShouldBe([first, second]);
        first.Controllers.ShouldBe(system.Faces, "a movable core files the system's three faces");
        merged.ShouldBe((first, second));
    }

    /// <remarks>
    /// **The unit the caller names is the one kept** (B911): `FUN_180090e50`'s fourth argument. When it is S's unit, M's is merged
    /// into it (`CMP RBX, [RSP+0xa8]; JNZ` at `18009118f`, then `FUN_180074e40(S's unit, M's unit)`); otherwise S's into M's.
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void LinkContactByCore_TheUnitToKeep_IsTheOneMergedInto(bool keepTheSecond)
    {
        IvpRigidBody first = new() { Unit = new IvpSimulationUnit() };
        IvpRigidBody second = new() { Unit = new IvpSimulationUnit() };
        IvpImpactEnvironment environment = NewEnvironment();
        (IvpRigidBody, IvpRigidBody)? merged = null;
        environment.MergeUnits = (a, b) => merged = (a, b);

        IvpFrictionLinking.LinkContactByCore(ContactBetween(first, second), first, second, environment, keepTheSecond ? second.Unit : first.Unit);

        merged.ShouldBe(keepTheSecond ? (second, first) : (first, second));
    }

    /// <remarks>
    /// **A movable core in a system of its own is merged in** (<c>FUN_180086240</c>): its contacts, its world core and itself move
    /// to the first core's system, and its old system is left empty with its faces gone from the core.
    /// </remarks>
    [Test]
    public void LinkContactByCore_TwoMovableCoresInTwoSystems_MergesTheSecondSystemIntoTheFirst()
    {
        IvpRigidBody first = new();
        IvpRigidBody second = new();
        IvpRigidBody firstWorld = new() { Immovable = true };
        IvpRigidBody secondWorld = new() { Immovable = true };
        IvpImpactEnvironment environment = NewEnvironment();
        IvpFrictionSystem kept = IvpFrictionLinking.LinkContactByCore(ContactBetween(first, firstWorld), first, firstWorld, environment);
        IvpContactPoint moved = ContactBetween(second, secondWorld);
        IvpFrictionSystem gone = IvpFrictionLinking.LinkContactByCore(moved, second, secondWorld, environment);

        IvpFrictionSystem system = IvpFrictionLinking.LinkContactByCore(ContactBetween(first, second), first, second, environment);

        system.ShouldBeSameAs(kept);
        second.FrictionInfo!.System.ShouldBeSameAs(kept);
        second.FrictionInfo.Contacts.ShouldContain(moved);
        secondWorld.FrictionInfoIn(kept).ShouldNotBeNull();
        secondWorld.FrictionInfoIn(gone).ShouldBeNull();
        moved.FrictionSystem.ShouldBeSameAs(kept);
        kept.ContactCount.ShouldBe((short)3);
        kept.PairFor(second, secondWorld)!.Contacts.ShouldBe([moved]);
        gone.ContactCount.ShouldBe((short)0);
        gone.Cores.ShouldBeEmpty();
        second.Controllers.ShouldBe(kept.Faces, "the old system's faces left the core and the new one's were filed");
    }

    [Test]
    public void LinkContactByCore_BothCoresAreImmovable_ThrowsForTheUnportedMerge()
    {
        IvpContactPoint point = AnyContactPoint();
        IvpRigidBody first = new() { Immovable = true };
        IvpRigidBody second = new() { Immovable = true };

        Should.Throw<NotSupportedException>(() =>
            IvpFrictionLinking.LinkContactByCore(point, first, second, ThrowingEnvironment()));
    }

    [Test]
    public void LinkContactByCore_NeitherCoreHasASystemYet_BuildsOneWithBothCoresAndTheirPair()
    {
        IvpContactPoint point = AnyContactPoint();
        IvpRigidBody movable = new() { Immovable = false };
        IvpRigidBody world = new() { Immovable = true };

        IvpFrictionSystem system = IvpFrictionLinking.LinkContactByCore(point, movable, world, NewEnvironment());

        movable.FrictionInfo.ShouldNotBeNull();
        movable.FrictionInfo.System.ShouldBeSameAs(system);
        world.FrictionInfoIn(system).ShouldNotBeNull();
        system.FirstContact.ShouldBeSameAs(point);
        system.PairFor(movable, world)!.Contacts.ShouldContain(point);
    }

    [Test]
    public void LinkContactByCore_TheMovableCoreAlreadyHasASystem_AddsTheOtherCoreToItInsteadOfMakingAnother()
    {
        IvpRigidBody movable = new() { Immovable = false };
        IvpRigidBody firstWorld = new() { Immovable = true };
        IvpRigidBody secondWorld = new() { Immovable = true };

        IvpFrictionSystem first = IvpFrictionLinking.LinkContactByCore(AnyContactPoint(), movable, firstWorld, NewEnvironment());
        IvpFrictionSystem second = IvpFrictionLinking.LinkContactByCore(AnyContactPoint(), movable, secondWorld, NewEnvironment());

        second.ShouldBeSameAs(first);
        secondWorld.FrictionInfoIn(first).ShouldNotBeNull();
    }

    [Test]
    public void LinkContactByCore_TheSamePairTwice_FilesOnlyOnePair()
    {
        IvpRigidBody movable = new() { Immovable = false };
        IvpRigidBody world = new() { Immovable = true };
        IvpImpactEnvironment environment = NewEnvironment();

        IvpFrictionSystem system = IvpFrictionLinking.LinkContactByCore(AnyContactPoint(), movable, world, environment);
        IvpFrictionLinking.LinkContactByCore(AnyContactPoint(), movable, world, environment);

        system.PairFor(movable, world).ShouldNotBeNull();
        int contacts = 0;

        for (IvpContactPoint? node = system.FirstContact; node is not null; node = node.Next)
        {
            contacts++;
        }

        contacts.ShouldBe(2);
    }

    private static IvpContactPoint AnyContactPoint()
    {
        IvpCollisionObject first = new();
        IvpCollisionObject second = new();
        IvpMindist mindist = NewMindist(flags: 0xC0000);
        Attach(mindist, first, second);

        IvpLedgeSide side = IvpContactGeometryConformanceTests.Anywhere();

        return new IvpContactPoint(mindist, first, side, second, side, now: 0d);
    }

    private static IvpContactPoint ContactBetween(IvpRigidBody first, IvpRigidBody second)
    {
        IvpCollisionObject firstObject = new() { Core = first };
        IvpCollisionObject secondObject = new() { Core = second };
        IvpMindist mindist = NewMindist(flags: 0xC0000);
        Attach(mindist, firstObject, secondObject);

        IvpLedgeSide side = IvpContactGeometryConformanceTests.Anywhere();

        return new IvpContactPoint(mindist, firstObject, side, secondObject, side, now: 0d);
    }

    private static void Attach(IvpMindist mindist, IvpCollisionObject first, IvpCollisionObject second) =>
        new IvpMindistManager().LinkExact(mindist, first, second);

    private static IvpMindist NewMindist(int flags) =>
        new(
            new IvpSynapse(new IvpLedgeEdge(0, 0), IvpFeatureKind.Point),
            new IvpSynapse(new IvpLedgeEdge(0, 0), IvpFeatureKind.Triangle),
            extraRadius: 0f)
        {
            Flags = flags,
        };

    private static IvpImpactEnvironment NewEnvironment() => new()
    {
        InverseStep = 1d,
        Step = 1d,
        Materials = ThrowingMaterials.Instance,
        Limits = new IvpAnomalyLimits(2000f, 6, 3600f, 250, 1f, 1e30f),
        Anomalies = ThrowingAnomalies.Instance,
    };

    private static IvpImpactEnvironment ThrowingEnvironment() => NewEnvironment();

    private sealed class ThrowingMaterials : IIvpMaterialManager
    {
        public static readonly ThrowingMaterials Instance = new();

        public IIvpMaterial MaterialAt(IvpCollisionObject collisionObject, int index) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");

        public double FrictionFactor(IvpContactRecord record) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");

        public double Elasticity(IvpContactRecord record) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");
    }

    private sealed class ThrowingAnomalies : IIvpAnomalyManager
    {
        public static readonly ThrowingAnomalies Instance = new();

        public void MaximumVelocityExceeded(IvpAnomalyLimits limits, IvpRigidBody core, ref (float X, float Y, float Z) velocity) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");

        public void MaximumAngularVelocityExceeded(
            IvpAnomalyLimits limits, IvpRigidBody core, double inverseStep, ref (float X, float Y, float Z) spin) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");

        public bool MaximumContactsExceeded(System.Collections.Generic.IReadOnlyList<IvpRigidBody> cores) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");

        public bool MaximumCollisionsExceededCheckFreezing(IvpAnomalyLimits limits, IvpRigidBody core) =>
            throw new InvalidOperationException("Not needed for a friction-linking test.");
    }
}
