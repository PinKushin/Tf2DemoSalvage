using System;
using System.Numerics;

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

    [Test]
    public void LimbsBetween_NothingMoved_IsNone() =>
        EntityModelSet.LimbsBetween([(Vector3.One, Quaternion.Identity)], [(Vector3.One, Quaternion.Identity)])
            .ShouldBe([(Vector3.Zero, Vector3.Zero)]);
}
