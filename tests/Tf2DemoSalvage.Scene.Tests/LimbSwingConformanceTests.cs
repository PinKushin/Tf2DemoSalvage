using System;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;

using static Tf2DemoSalvage.Scene.Tests.LoosePropFixture;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CalcBoneDerivatives` (`bone_setup.cpp:2521-2541`) and the turn's own axes (`ragdoll_shared.cpp:458-473`), over 0.05 seconds (B1227).</summary>
public sealed class LimbSwingConformanceTests
{
    private const float Degree = MathF.PI / 180f;

    /// <summary>An inch in 0.05 seconds is 20 a second, and 9 degrees 180.</summary>
    [Test]
    public void LimbsBetween_ATurnAndAStep_IsBothASecond()
    {
        (Vector3 velocity, Vector3 spin) = EntityModelSet.LimbsBetween(
            [(Vector3.Zero, Quaternion.Identity)], [(new Vector3(0f, 1f, 0f), Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 9f * Degree))])[0];

        Vector3.Distance(velocity, new Vector3(0f, 20f, 0f)).ShouldBeLessThan(0.001f);
        Vector3.Distance(spin, new Vector3(0f, 0f, 180f)).ShouldBeLessThan(0.05f);
    }

    /// <summary>A body that lies on its side, a quarter turn about X, has the world's Z as its own Y; and a quaternion of the other sign is the same turn.</summary>
    [TestCase(1f)]
    [TestCase(-1f)]
    public void LimbsBetween_ABodyOnItsSide_HasItsTurnInItsOwnAxes(float sign)
    {
        Quaternion lying = Quaternion.CreateFromAxisAngle(Vector3.UnitX, 90f * Degree);
        Quaternion turned = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, 9f * Degree) * lying;

        (Vector3 velocity, Vector3 spin) = EntityModelSet.LimbsBetween([(Vector3.One, lying)], [(Vector3.One, turned * sign)])[0];

        velocity.ShouldBe(Vector3.Zero);
        Vector3.Distance(spin, new Vector3(0f, 180f, 0f)).ShouldBeLessThan(0.05f);
    }

    /// <summary>`CRagdoll::Init` hands it to the bodies (`ragdoll.cpp:121`), also for a man with no motion of his own.</summary>
    [Test]
    public void Fallen_WithASwing_GivesItToItsBody()
    {
        RagdollBody shape = JointedBodies().Geometry(string.Empty)!.Ragdoll!;
        CorpseSeed still = new(
            shape, [.. Enumerable.Range(0, shape.Elements.Count).Select(static at => (new Vector3(0f, 0f, 40f * at), Quaternion.Identity))],
            null, null, null, Gib: false, null, 1f);

        Pushed(still).ShouldBe(0f, 0.001f, "the control");
        Pushed(still with { Limbs = [.. shape.Elements.Select(static (_, at) => (at == 1 ? new Vector3(50f, 0f, 0f) : Vector3.Zero, Vector3.Zero))] })
            .ShouldBeGreaterThan(0.5f);

        static float Pushed(CorpseSeed seed)
        {
            IvpRagdollWorld world = new(1f / 66f, default, new VphysicsSurfaceProps([]));
            IvpRagdoll made = ClientCorpses.Fallen(world, seed, new CorpseBody { Entity = 1, Died = 0, Corpse = 0, FadeTime = 0f });
            world.Simulation.Advance(2d / 66d);
            return MathF.Abs(made.State()[1].Position.X);
        }
    }

    [Test]
    public void LimbsBetween_NothingMoved_IsNone() =>
        EntityModelSet.LimbsBetween([(Vector3.One, Quaternion.Identity)], [(Vector3.One, Quaternion.Identity)])
            .ShouldBe([(Vector3.Zero, Vector3.Zero)]);
}
