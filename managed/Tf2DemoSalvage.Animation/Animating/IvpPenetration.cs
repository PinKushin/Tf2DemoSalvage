using System;

namespace Tf2DemoSalvage.Animation.Animating;

/// <summary>Two objects whose minimize found them inside each other — what the mindist hands the anomaly manager (B979).</summary>
/// <param name="First">Record 0's object, the mindist's <c>+0x48</c>.</param>
/// <param name="FirstKind">Its synapse's kind.</param>
/// <param name="FirstSide">The ledge that synapse stands on, at the clock's time.</param>
/// <param name="Second">Record 1's object, <c>+0x80</c>.</param>
/// <param name="SecondKind">Its synapse's kind.</param>
/// <param name="SecondSide">The ledge that synapse stands on.</param>
public readonly record struct IvpPenetratingPair(
    IvpCollisionObject First,
    IvpFeatureKind FirstKind,
    IvpLedgeSide FirstSide,
    IvpCollisionObject Second,
    IvpFeatureKind SecondKind,
    IvpLedgeSide SecondSide)
{
    /// <summary>Record 0's core.</summary>
    internal IvpRigidBody FirstCore => CoreOf(First);

    /// <summary>Record 1's core.</summary>
    internal IvpRigidBody SecondCore => CoreOf(Second);

    private static IvpRigidBody CoreOf(IvpCollisionObject subject) =>
        subject.Core ?? throw new InvalidOperationException("A penetrating object has no core.");
}

/// <summary>
/// IVP's push that separates two objects found inside each other — <c>IVP_Anomaly_Manager</c>'s own slots 7 and 2,
/// <c>FUN_180089660</c>, <c>FUN_1800896b0</c> and <c>FUN_180089b70</c> (B979).
/// </summary>
/// <remarks>
/// **Read from the disassembly** (`docs/findings/51`, *Two bodies inside each other*). A minimize that gives up or finds a
/// backside has no distance to schedule a collision by, so without this an embedded body meets nothing and falls through.
/// </remarks>
internal static class IvpPenetration
{
    /// <summary>The share of the speed a body must already leave a static object at to be left alone — <c>0.1f</c> widened.</summary>
    private const double LeavingShare = 0.1f;

    /// <summary>Two cores nearer than this have no direction between them — <c>0.01f</c>, in metres.</summary>
    private const float NearestCenters = 0.01f;

    /// <summary>What the plane search starts below — <c>−1e101</c>.</summary>
    private const double BelowEveryPlane = -1e101;

    /// <summary>The speed bodies are parted at — slot 7, <c>FUN_180089660</c>: <c>(float)(|g| · 4.0 · (double)(float)step)</c>.</summary>
    /// <param name="environment">The environment.</param>
    /// <returns>The speed, in metres a second.</returns>
    internal static float Speed(IvpImpactEnvironment environment) =>
        (float)(environment.GravityMagnitude * 4d * (float)environment.Step);

    /// <summary>Parts a pair — slot 2, <c>FUN_1800896b0</c>.</summary>
    /// <param name="environment">The environment.</param>
    /// <param name="pair">The pair.</param>
    /// <param name="speed">The speed to part them at.</param>
    /// <remarks>
    /// An immovable object pushes the other out through the nearest face of the ledge it was found in; two movable ones part along
    /// the line between them.
    /// </remarks>
    internal static void Separate(IvpImpactEnvironment environment, in IvpPenetratingPair pair, double speed)
    {
        bool second = pair.SecondCore.Immovable;
        (IvpRigidBody still, IvpFeatureKind kind, IvpLedgeSide side) = second
            ? (pair.SecondCore, pair.SecondKind, pair.SecondSide)
            : (pair.FirstCore, pair.FirstKind, pair.FirstSide);

        if (!still.Immovable || kind >= IvpFeatureKind.Ball)
        {
            Part(environment, pair, speed);
            return;
        }

        IvpCollisionObject mover = second ? pair.First : pair.Second;
        IvpRigidBody core = second ? pair.FirstCore : pair.SecondCore;

        if (core.UnitState >= IvpSimulationUnit.AsleepState)
        {
            return;
        }

        (double X, double Y, double Z) normal = side.Current.Rotate(NearestFace(side, core.CoreMatrix.Translation));
        (float X, float Y, float Z) outward = ((float)normal.X, (float)normal.Y, (float)normal.Z);

        float leaving =
            ((core.PreviousVelocity.Y + core.PendingVelocity.Y) * outward.Y) +
            ((core.PreviousVelocity.X + core.PendingVelocity.X) * outward.X) +
            ((core.PreviousVelocity.Z + core.PendingVelocity.Z) * outward.Z);

        if (leaving < speed * LeavingShare)
        {
            IvpUnitManager.WakeObject(mover, core, environment);
            IvpPush.AddVelocity(core, Scaled(outward, speed), (0f, 0f, 0f));
        }
    }

    /// <summary>The unit direction from one core to another; x when they stand together.</summary>
    /// <param name="first">The core it leaves.</param>
    /// <param name="second">The core it reaches.</param>
    /// <returns>The direction.</returns>
    internal static (float X, float Y, float Z) Between(IvpRigidBody first, IvpRigidBody second)
    {
        (double X, double Y, double Z) from = first.CoreMatrix.Translation;
        (double X, double Y, double Z) to = second.CoreMatrix.Translation;
        (float X, float Y, float Z) between = ((float)(to.X - from.X), (float)(to.Y - from.Y), (float)(to.Z - from.Z));

        return (float)IvpVector.ScaleToUnitLength(ref between) <= NearestCenters ? (1f, 0f, 0f) : between;
    }

    /// <summary>Whether a core takes a push: awake, and without the flag <c>0x10</c>.</summary>
    /// <param name="core">The core.</param>
    /// <returns>Whether it does.</returns>
    internal static bool IsPushed(IvpRigidBody core) =>
        core.UnitState < IvpSimulationUnit.AsleepState && !core.SkipsGravity;

    /// <summary>An impulse at a world point, then a spin about the core's x — <c>FUN_180073300</c> and <c>FUN_1800731e0</c>.</summary>
    /// <param name="environment">The environment.</param>
    /// <param name="subject">The object pushed, which is woken.</param>
    /// <param name="core">Its core.</param>
    /// <param name="at">The point.</param>
    /// <param name="impulse">The impulse, in world axes.</param>
    /// <param name="turn">The spin about x.</param>
    internal static void PushAt(
        IvpImpactEnvironment environment,
        IvpCollisionObject subject,
        IvpRigidBody core,
        (double X, double Y, double Z) at,
        (float X, float Y, float Z) impulse,
        float turn)
    {
        IvpUnitManager.WakeObject(subject, core, environment);

        IvpMatrix matrix = MatrixAt(core, environment.Now);
        (double X, double Y, double Z) point = matrix.ToObject(at);
        (float X, float Y, float Z) arm = ((float)point.X, (float)point.Y, (float)point.Z);
        (float X, float Y, float Z) local = matrix.RotateInverseNarrowed(impulse);

        IvpPush.AddVelocity(
            core,
            (impulse.X * core.InverseMass, impulse.Y * core.InverseMass, impulse.Z * core.InverseMass),
            (((local.Z * arm.Y) - (local.Y * arm.Z)) * core.InverseInertia.X,
             ((local.X * arm.Z) - (arm.X * local.Z)) * core.InverseInertia.Y,
             ((arm.X * local.Y) - (local.X * arm.Y)) * core.InverseInertia.Z));
        IvpPush.AddVelocity(core, (0f, 0f, 0f), (turn, 0f, 0f));
    }

    /// <summary>A direction scaled by a double, each lane narrowed.</summary>
    /// <param name="direction">The direction.</param>
    /// <param name="scale">The scale.</param>
    /// <returns>The scaled direction.</returns>
    internal static (float X, float Y, float Z) Scaled((float X, float Y, float Z) direction, double scale) =>
        ((float)(direction.X * scale), (float)(direction.Y * scale), (float)(direction.Z * scale));

    /// <summary>The unit normal of the face a point is least behind, in the object's frame.</summary>
    private static (double X, double Y, double Z) NearestFace(IvpLedgeSide side, (double X, double Y, double Z) world)
    {
        (double X, double Y, double Z) point = side.Current.ToObject(world);
        (double X, double Y, double Z) normal = (1d, 0d, 0d);
        double largest = BelowEveryPlane;

        for (int triangle = 0; triangle < side.Topology.TriangleCount; triangle++)
        {
            (double x, double y, double z, double offset) = IvpCompactLedgeSolver.Plane(side, new IvpLedgeEdge(triangle, 0));
            double distance = (point.X * x) + (point.Y * y) + (point.Z * z) + offset;

            if (largest < distance)
            {
                normal = (x, y, z);
                largest = distance;
            }
        }

        return normal;
    }

    /// <summary>Two movable objects pushed apart along the line between their cores — <c>FUN_180089b70</c>.</summary>
    /// <remarks>
    /// **Both impulses land at the FIRST core's center**, so the second one also turns, and each is given a spin of one step's
    /// length in radians a second about its own x. That is the binary.
    /// </remarks>
    private static void Part(IvpImpactEnvironment environment, in IvpPenetratingPair pair, double speed)
    {
        (IvpRigidBody first, IvpRigidBody second) = (pair.FirstCore, pair.SecondCore);
        (float X, float Y, float Z) between = Between(first, second);
        (double X, double Y, double Z) at = first.CoreMatrix.Translation;
        float turn = (float)environment.Step;

        if (IsPushed(first))
        {
            PushAt(environment, pair.First, first, at, Scaled(between, -(SmallerMass(first, second) * speed)), -turn);
        }

        if (IsPushed(second))
        {
            PushAt(environment, pair.Second, second, at, Scaled(between, SmallerMass(second, first) * speed), turn);
        }
    }

    /// <summary>A core's matrix at a moment — <c>FUN_180076e30</c>: the stored one when it sleeps or was stepped at that moment.</summary>
    private static IvpMatrix MatrixAt(IvpRigidBody core, double now)
    {
        double elapsed = (float)(now - core.LastStepped);

        if (core.UnitState >= IvpSimulationUnit.AsleepState || elapsed.CompareTo(0d) == 0)
        {
            return core.CoreMatrix;
        }

        return IvpMatrix.FromRotation(
            IvpQuaternion.Interpolate(core.Orientation, core.WorkingOrientation, core.InverseStep * elapsed),
            ((core.PreviousVelocity.X * elapsed) + core.Position.X,
             (core.PreviousVelocity.Y * elapsed) + core.Position.Y,
             (core.PreviousVelocity.Z * elapsed) + core.Position.Z));
    }

    /// <summary>The mass a push is sized by: the core's own, or the other's when that is less and not flagged <c>0x10</c>.</summary>
    private static double SmallerMass(IvpRigidBody core, IvpRigidBody other) =>
        other.SkipsGravity || core.Mass <= other.Mass ? core.Mass : other.Mass;
}
