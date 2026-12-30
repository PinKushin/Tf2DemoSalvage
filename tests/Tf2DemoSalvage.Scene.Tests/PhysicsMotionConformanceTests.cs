using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CPhysicsMotionController` (`vphysics.dll` <c>FUN_180019cc0</c>, B1303): what game code asks of a body at every step.</summary>
public sealed class PhysicsMotionConformanceTests
{
    private const float Interval = 0.015f;

    /// <summary>Held up by as much as pulls it, each of a ragdoll's bodies stays where it was let go; when it is let go of, it falls.</summary>
    [Test]
    public void Move_ByAsMuchAsPullsItDown_HangsWhereItIs()
    {
        IvpRagdollWorld world = LoosePropFixture.World(LoosePropFixture.Silent()).Environment(Interval, 800f);
        (RagdollBody shape, (Vector3 Position, Quaternion)[] start) = LoosePropFixture.JointedAt(new Vector3(0f, 0f, 3000f));
        IvpRagdoll held = IvpRagdoll.Create(world, shape, start);
        Steady steady = new();
        held.Move(steady);

        // Not for longer: one that hangs so is at rest, and is put to sleep.
        Run(world, 40);

        // Every step it is asked with what gravity has just done, once for each body.
        steady.Asked.Count.ShouldBeInRange(3 * 39, 3 * 41);
        steady.Asked.ShouldAllBe(static asked => System.MathF.Abs(asked.Step - Interval) < 1e-6f && System.MathF.Abs(asked.Speed.Z + 12f) < 0.1f);
        held.State().Select(static body => body.Position.Z).ShouldBe(start.Select(static body => body.Position.Z), 0.2f);

        held.Move(null);
        int asked = steady.Asked.Count;
        Run(world, 60);

        steady.Asked.Count.ShouldBe(asked);
        held.State()[0].Position.Z.ShouldBeLessThan(2800f);
    }

    private static void Run(IvpRagdollWorld world, int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            world.Simulate(Interval);
        }
    }

    private sealed class Steady : IPhysicsMotionEvent
    {
        public List<(Vector3 Speed, float Step)> Asked { get; } = [];

        public Vector3 Simulate(Vector3 velocity, float deltaTime)
        {
            Asked.Add((velocity, deltaTime));
            return new Vector3(0f, 0f, 800f);
        }
    }
}
