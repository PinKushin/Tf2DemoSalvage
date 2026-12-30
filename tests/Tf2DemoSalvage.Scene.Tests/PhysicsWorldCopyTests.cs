using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A physics environment copied with the client that holds it (B1037): the copy goes on as the original does, to the bit, and neither can reach the
/// other. TF2 has one environment for a level and no copy; a seek here lands on one (D270).
/// </summary>
public sealed class PhysicsWorldCopyTests
{
    private const float Step = 0.015f;

    /// <summary>Four cans that fall on one another, copied before they start, as they fall, as they land, as they rest in a heap, and asleep.</summary>
    [TestCase(0)]
    [TestCase(20)]
    [TestCase(27)]
    [TestCase(40)]
    [TestCase(400)]
    public void Of_AnEnvironmentInUse_GoesOnAsTheOriginalDoes(int copiedAt)
    {
        (IvpRagdollWorld World, IvpRagdoll[] Bodies) original = Made();
        for (int tick = 0; tick < copiedAt; tick++)
        {
            original.World.Simulate(Step);
        }

        // Held as a client holds them.
        (IvpRagdollWorld World, IvpRagdoll[] Bodies)[] copies = StateCopy.Of(new[] { original }, new HashSet<object>());
        (IvpRagdollWorld World, IvpRagdoll[] Bodies) copy = copies[0];
        original.World.Simulation.Environment.ShouldNotBeSameAs(copy.World.Simulation.Environment);

        List<object> heard = [];
        List<object> reheard = [];
        for (int tick = 0; tick < 300; tick++)
        {
            if (tick == 100)
            {
                original.Bodies[0].ApplyForceCenter(new Vector3(3000f, 500f, 0f));
                copy.Bodies[0].ApplyForceCenter(new Vector3(3000f, 500f, 0f));
            }

            original.World.Simulate(Step);
            copy.World.Simulate(Step);
            Places(copy.Bodies).ShouldBe(Places(original.Bodies), $"{tick} ticks on");
            heard.AddRange(original.World.TakeImpactSounds().Cast<object>());
            reheard.AddRange(copy.World.TakeImpactSounds().Cast<object>());
        }

        heard.ShouldNotBeEmpty("the control: they strike something");
        reheard.ShouldBe(heard);
    }

    /// <summary>
    /// A ragdoll of three jointed bodies over a can, copied before it falls, in its fall, as it lands with its limbs at their limits, and as it lies;
    /// struck as it goes on. The hook that poses it, which it keeps, poses the copy from the copy's own bodies.
    /// </summary>
    [TestCase(0)]
    [TestCase(15)]
    [TestCase(24)]
    [TestCase(30)]
    [TestCase(60)]
    public void Of_ARagdollInMidFall_GoesOnAsTheOriginalDoes(int copiedAt)
    {
        ClientPhysicsLevel map = LoosePropFixture.World(LoosePropFixture.Silent());
        IvpRagdollWorld world = map.Environment(Step);
        (RagdollBody shape, (Vector3, Quaternion)[] start) = LoosePropFixture.JointedAt(new Vector3(3f, 2f, 60f));
        IvpRagdoll fallen = IvpRagdoll.Create(world, shape, start);
        fallen.Kill(new Vector3(9000f, 2000f, 3000f), 1);
        (IvpRagdollWorld World, IvpRagdoll[] Bodies) original =
            (world, [fallen, IvpRagdoll.CreateLoose(world, map.Model(LoosePropFixture.Can)!.Body!, new Vector3(20f, 5f, 8f), Quaternion.Identity)]);
        _ = fallen.PoseHook;

        for (int tick = 0; tick < copiedAt; tick++)
        {
            world.Simulate(Step);
        }

        (IvpRagdollWorld World, IvpRagdoll[] Bodies) copy = StateCopy.Of(new[] { original }, new HashSet<object>())[0];
        copy.Bodies[0].PoseHook.Target.ShouldBeSameAs(copy.Bodies[0]);
        (Vector3, Quaternion)[] from = All(original.Bodies);
        bool bent = false;

        for (int tick = 0; tick < 300; tick++)
        {
            if (tick == 100)
            {
                original.Bodies[0].ApplyForceOffset(new Vector3(-4000f, 0f, 500f), original.Bodies[0].State()[1].Position);
                copy.Bodies[0].ApplyForceOffset(new Vector3(-4000f, 0f, 500f), copy.Bodies[0].State()[1].Position);
            }

            original.World.Simulate(Step);
            copy.World.Simulate(Step);
            All(copy.Bodies).ShouldBe(All(original.Bodies), $"{tick} ticks on");
            bent |= Quaternion.Dot(original.Bodies[0].State()[0].Orientation, original.Bodies[0].State()[1].Orientation) is > -0.99f and < 0.99f;
        }

        All(original.Bodies).ShouldNotBe(from, "the control: they move");
        bent.ShouldBeTrue("the control: a joint bends");
    }

    /// <summary>A can let fall into water, copied in the air, as it goes under and as it floats: the copy has water of its own, which holds the copy's can (B1302).</summary>
    [TestCase(0)]
    [TestCase(20)]
    [TestCase(200)]
    public void Of_ABodyInWater_GoesOnAsTheOriginalDoes(int copiedAt)
    {
        const float Surface = 2.5f / 0.0254f;
        ClientPhysicsLevel map = LoosePropFixture.World(new VphysicsSurfaceProps(
            [.. new[] { ("default", 1250f), ("water", 2000f) }.Select(static of =>
                new VphysicsSurface(of.Item1, new SurfacePhysicsParams(0.8f, 0.25f, of.Item2, 0f, 0f), hasSecondFriction: false))]));
        IvpRagdollWorld world = map.Environment(Step);
        PhysicsLedgeTree far = Animation.Tests.IvpTestSurface.Boxes((new Vector3(0f, 500f, 0f), new Vector3(0.5f)));
        PhysicsLedgeTree pool = Animation.Tests.IvpTestSurface.Boxes((new Vector3(0f, -1.25f, 0f), new Vector3(4f, 1.25f, 4f)));
        world.AddMap(
            [
                new MapPhysicsModel(
                    0, 2, [], string.Create(System.Globalization.CultureInfo.InvariantCulture, $"fluid {{ \"index\" \"1\" \"surfaceprop\" \"water\" \"damping\" \"0.01\" \"surfaceplane\" \"0 0 1 {Surface}\" }}"), [])
                {
                    Surfaces = [far, pool],
                },
            ],
            new Dictionary<int, Vector3>());
        (IvpRagdollWorld World, IvpRagdoll[] Bodies) original =
            (world, [IvpRagdoll.CreateLoose(world, map.Model(LoosePropFixture.Can)!.Body!, new Vector3(0f, 0f, Surface + 20f), Quaternion.Identity)]);
        for (int tick = 0; tick < copiedAt; tick++)
        {
            world.Simulate(Step);
        }

        (IvpRagdollWorld World, IvpRagdoll[] Bodies) copy = StateCopy.Of(new[] { original }, new HashSet<object>())[0];
        for (int tick = 0; tick < 600; tick++)
        {
            if (tick == 100)
            {
                original.Bodies[0].AddVelocity(new Vector3(0f, 0f, 500f), Vector3.Zero);
                copy.Bodies[0].AddVelocity(new Vector3(0f, 0f, 500f), Vector3.Zero);
            }

            original.World.Simulate(Step);
            copy.World.Simulate(Step);
            Places(copy.Bodies).ShouldBe(Places(original.Bodies), $"{tick} ticks on");
        }

        // The can is 7.87 inches high and 1250/2000 of it is under, bobbing; on the floor its middle is at 4.
        original.Bodies[0].State()[0].Position.Z.ShouldBe(Surface - 1f, 6f, "the control: it floats");
    }

    private static (Vector3, Quaternion)[] All(IvpRagdoll[] bodies) => [.. bodies.SelectMany(static body => body.State())];

    /// <summary>What one does the other does not see: run alone, the copy leaves the original where it was, and holds nothing of its.</summary>
    [Test]
    public void Of_AnEnvironmentInUse_SharesOnlyWhatIsNeverWritten()
    {
        (IvpRagdollWorld World, IvpRagdoll[] Bodies) original = Made();
        for (int tick = 0; tick < 40; tick++)
        {
            original.World.Simulate(Step);
        }

        (IvpRagdollWorld World, IvpRagdoll[] Bodies) copy = StateCopy.Of(new[] { original }, new HashSet<object>())[0];
        HashSet<object> mine = Held(original.World);
        mine.Count.ShouldBeGreaterThan(200, "the control: the walk goes in");
        HashSet<object> its = Held(copy.World);

        // The one the copier left behind holds what is shared and is not itself shared: named by who holds it, and in what.
        its.Where(one => !mine.Contains(one) && one is not Array)
            .SelectMany(one => Fields(one).Where(field => Told(field.GetValue(one)) is { } told && mine.Contains(told)).Select(field => $"{one.GetType().Name}.{field.Name} to {Told(field.GetValue(one))!.GetType()}"))
            .Distinct().ShouldBeEmpty();
        its.Where(mine.Contains).Select(static shared => shared.GetType().ToString()).Distinct().ShouldBeEmpty();

        (Vector3, Quaternion)[] before = Places(original.Bodies);
        for (int tick = 0; tick < 40; tick++)
        {
            copy.World.Simulate(Step);
        }

        Places(copy.Bodies).ShouldNotBe(before, "the control: the copy moved on");
        Places(original.Bodies).ShouldBe(before);
    }

    private static (IvpRagdollWorld World, IvpRagdoll[] Bodies) Made()
    {
        ClientPhysicsLevel map = LoosePropFixture.World(LoosePropFixture.Silent());
        IvpRagdollWorld world = map.Environment(Step);
        RagdollBody can = map.Model(LoosePropFixture.Can)!.Body!;
        return (world,
        [
            .. new[] { (0f, 20f), (3f, 32f), (-2f, 45f), (1f, 60f) }.Select(at =>
                IvpRagdoll.CreateLoose(world, can, new Vector3(at.Item1, at.Item1 / 2f, at.Item2), Quaternion.Identity)),
        ]);
    }

    private static (Vector3, Quaternion)[] Places(IvpRagdoll[] bodies) => [.. bodies.Select(static body => body.State()[0])];

    /// <summary>Every object something holds, through its delegates too, but what no copy writes.</summary>
    private static HashSet<object> Held(object root)
    {
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        Stack<object?> next = new([root]);
        while (next.TryPop(out object? at))
        {
            if (at is Delegate held)
            {
                next.Push(held.Target);
                continue;
            }

            if (at is null || StateCopy.Immutable(at.GetType()))
            {
                continue;
            }

            // An empty array and a lambda's class that captures nothing have nothing to write.
            object?[] holds = at is Array array ? [.. array.Cast<object?>()] : [.. Fields(at).Select(field => field.GetValue(at))];
            if (holds.Length == 0 || (!at.GetType().IsValueType && !seen.Add(at)))
            {
                continue;
            }

            foreach (object? one in holds)
            {
                next.Push(one);
            }
        }

        return seen;
    }

    /// <summary>What a field leads to: a delegate's target, for one that holds a delegate.</summary>
    private static object? Told(object? held) => held is Delegate bound ? bound.Target : held;

    private static FieldInfo[] Fields(object of)
    {
        List<FieldInfo> fields = [];
        for (Type? type = of.GetType(); type is not null; type = type.BaseType)
        {
#pragma warning disable S3011 // What the copier copies is private.
            fields.AddRange(type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)
                .Where(static field => !field.FieldType.IsPrimitive));
#pragma warning restore S3011
        }

        return [.. fields];
    }
}
