using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Animation.Tests;

/// <summary>What a map's water does to a body in it (B1302).</summary>
/// <remarks>
/// Read from <c>vphysics.dll</c>: `CreateFluidController`, the phantom behind it, `IVP_Controller_Buoyancy` and its solver, as <see cref="IvpFluid"/> cites them.
/// Beside the DLL itself: `vphysics-drop floating`.
///
/// **What a cube must do is arithmetic.** The water is lifted by `( mass / volume / the stuff's density ) · 1000 · what is under`, so at rest
/// `under / volume` is the stuff's density over 1000, whatever the cube weighs.
/// </remarks>
public sealed class IvpFluidConformanceTests
{
    /// <summary>A cube 0.2 metres across.</summary>
    private const float Half = 0.1f;

    /// <summary>The same in inches.</summary>
    private const float Side = 2f * Half / IvpTransform.MetresPerInch;

    /// <summary>Where the water's surface stands, in inches; it goes four metres down.</summary>
    private const float Surface = 100f;

    /// <summary>`SetVolume`'s rule: none is 1, and nothing is taken for less than five cubic inches.</summary>
    [TestCase(10f, 0f, 500f, 1f)]
    [TestCase(1.6387064f, 100f, 500f, 2f)]
    [TestCase(1.6387064f, 5f, 1000f, 20f)]
    [TestCase(1.6387064f, 1f, 1000f, 20f)]
    public void Ratio_OfABody_IsItsDensityOverItsStuffs(float mass, float volume, float density, float expected) =>
        IvpFluid.Ratio(mass, volume, density).ShouldBe(expected, 1e-4f * expected);

    /// <summary>A cube comes to rest with its stuff's share of it under water, a light one as a heavy one, let go above the water or deep in it.</summary>
    [TestCase(500f, 4f, 120f)]
    [TestCase(500f, 40f, 120f)]
    [TestCase(250f, 4f, 40f)]
    [TestCase(800f, 4f, 95f)]
    public void Simulate_ACubeInWater_FloatsAsDeepAsItsStuffIsHeavy(float density, float mass, float from)
    {
        IvpRagdollWorld world = World(density);
        world.AddMap([Water()], new Dictionary<int, Vector3>());
        IvpRagdoll cube = Cube(world, mass, from);

        Run(world, 600);

        float under = density / 1000f;
        Middle(world, cube).ShouldBe(Surface + (Side * (0.5f - under)), 0.1f);
    }

    /// <summary>The middle of its bobbing over the next 900 ticks, some thirty times up and down: the water slows it by its speed squared, so a little is left for long.</summary>
    /// <remarks>IVP puts one to sleep that has stayed near one place for long enough, wherever in its bob it is (`IvpRigidBody.TestRest`); it is woken at once.</remarks>
    private static float Middle(IvpRagdollWorld world, IvpRagdoll cube)
    {
        const int Ticks = 900;
        float sum = 0f;
        for (int tick = 0; tick < Ticks; tick++)
        {
            Run(world, 1);

            if (cube.Bodies[0].Unit is { State: 8 } unit)
            {
                world.Simulation.Wake(unit);
            }

            sum += cube.State()[0].Position.Z;
        }

        return sum / Ticks;
    }

    /// <summary>One of heavier stuff than water goes down, and slower than the same in the air.</summary>
    [Test]
    public void Simulate_ACubeOfIron_SinksSlowerThanItFalls()
    {
        IvpRagdollWorld wet = World(7800f);
        wet.AddMap([Water()], new Dictionary<int, Vector3>());
        IvpRagdollWorld dry = World(7800f);
        IvpRagdoll sinking = Cube(wet, 62.4f, 80f);
        IvpRagdoll falling = Cube(dry, 62.4f, 80f);

        Run(wet, 20);
        Run(dry, 20);

        float down = 80f - sinking.State()[0].Position.Z;
        float free = 80f - falling.State()[0].Position.Z;
        down.ShouldBeGreaterThan(5f);

        // Of its weight 1 - 1000/7800 is left, and the water's grip takes the rest of the difference.
        (down / free).ShouldBeInRange(0.6f, 1f - (1000f / 7800f) + 0.01f);
    }

    /// <summary>Nothing strikes the water: no contact, no impact, and what is over it is not in it.</summary>
    [Test]
    public void Simulate_ACubeIntoWater_MeetsNothingAndIsHeldOnlyOnceInside()
    {
        IvpRagdollWorld world = World(500f);
        IvpPhantom water = world.AddMap([Water()], new Dictionary<int, Vector3>())[^1].Phantom.ShouldNotBeNull();
        IvpRagdoll cube = Cube(world, 4f, Surface + 40f);

        Run(world, 5);
        water.Holds(cube.Bodies[0]).ShouldBeFalse("the control: it is in the air still");
        cube.Bodies[0].Controllers.ShouldNotContain(controller => controller is IvpBuoyancyController);

        Run(world, 40);
        water.Holds(cube.Bodies[0]).ShouldBeTrue();
        cube.Bodies[0].Controllers.ShouldContain(controller => controller is IvpBuoyancyController);
        world.Simulation.Environment.Impacts.ShouldBe(0);
    }

    /// <summary>What one step does to a cube wholly under that falls at 2 m/s, part by part.</summary>
    /// <remarks>
    /// Arithmetic from <c>FUN_1800adab0</c> and <c>FUN_18008bce0</c>. Its bottom, 0.04 m², faces the stream; its four sides lie along it, and the friction takes all five whole:
    /// `500 · 2² · ( 0.01 · 0.04 + 0.05 · 5 · 0.04 )` = 20.8 N, beside the lift of 8 kg of water. The dragged water is a tenth of a second's share of 2 m/s, and is
    /// scaled to nothing in the second step, whose surface is all new; so only the third runs past less.
    /// </remarks>
    [Test]
    public void Advance_ACubeFallingUnderWater_IsLiftedAndHeldByArithmetic()
    {
        const float Step = 1f / 66f;
        const float Gravity = 800f * IvpTransform.MetresPerInch;
        const float Mass = 4f;
        IvpRagdollWorld world = World(500f);
        IvpRagdoll cube = Cube(world, Mass, 0f);
        Run(world, 1);
        IvpRigidBody core = cube.Bodies[0];
        core.BuoyancyRatio.ShouldBe(1f, 1e-3f, "the control: it weighs what its stuff does");
        core.Velocity = (0f, 2f, 0f);
        IvpFluid water = new(1000f, 0.01f, (0f, 1f, 0f), 10f, (0f, Gravity, 0f));
        water.CoreEntered(core);
        IIvpUnitController controller = core.Controllers.Find(static one => one is IvpBuoyancyController).ShouldNotBeNull();

        float lift = 8f * Gravity * Step / Mass;
        // The dragged water changes the third by 0.00024, which the tolerance has to see.
        Pushed().ShouldBe(-(lift + (20.8f * Step / Mass)), 2e-5f);
        Pushed().ShouldBe(-(lift + (20.8f * Step / Mass)), 2e-5f);
        float past = 1f - (0.1f * Step);
        Pushed().ShouldBe(-(lift + (20.8f * past * past * Step / Mass)), 2e-5f);

        // And it does not turn it: every push is through its middle.
        core.PendingAngularVelocity.X.ShouldBe(0f, 1e-3f);
        core.PendingAngularVelocity.Z.ShouldBe(0f, 1e-3f);

        float Pushed()
        {
            core.PendingVelocity = (0f, 0f, 0f);
            controller.Advance(core.Unit.ShouldNotBeNull(), [core], Step);
            return core.PendingVelocity.Y;
        }
    }

    /// <summary>One of two pieces is held once, from the first that comes in to the last that goes out.</summary>
    [Test]
    public void Simulate_ABodyOfTwoPieces_IsHeldOnceUntilBothAreOut()
    {
        // Eight kilograms that are lifted by as much when both are under, so it goes in whole. One 40 inches over the other.
        IvpRagdollWorld world = World(2000f);
        IvpPhantom water = world.AddMap([Water()], new Dictionary<int, Vector3>())[^1].Phantom.ShouldNotBeNull();
        IvpRagdoll body = Of(world, 8f,Surface + 30f, (new Vector3(0f, 0.508f, 0f), new Vector3(Half)), (new Vector3(0f, -0.508f, 0f), new Vector3(Half)));
        bool halfIn = false;
        bool wholeIn = false;
        for (int tick = 0; tick < 40; tick++)
        {
            Run(world, 1);
            float middle = body.State()[0].Position.Z;
            halfIn |= middle is < Surface + 10f and > Surface - 10f && Held() == 1;
            wholeIn |= middle < Surface - 30f && Held() == 1;
            Held().ShouldBeLessThan(2);
        }

        (halfIn, wholeIn).ShouldBe((true, true), "the control: it went in, a piece at a time");

        body.AddVelocity(new Vector3(0f, 0f, 900f), Vector3.Zero);
        Run(world, 25);
        body.State()[0].Position.Z.ShouldBeGreaterThan(Surface + 40f, "the control: it is out");
        Held().ShouldBe(0);
        water.Holds(body.Bodies[0]).ShouldBeFalse();

        int Held() => body.Bodies[0].Controllers.FindAll(static controller => controller is IvpBuoyancyController).Count;
    }

    /// <summary>One taken out of the world while it is in the water, awake or asleep there, leaves nothing behind.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Destroy_ACubeInWater_IsLetGo(bool asleep)
    {
        IvpRagdollWorld world = World(500f);
        IvpPhantom water = world.AddMap([Water()], new Dictionary<int, Vector3>())[^1].Phantom.ShouldNotBeNull();
        IvpRagdoll cube = Cube(world, 4f, Surface);
        Run(world, 3);
        IvpRigidBody core = cube.Bodies[0];

        water.Holds(core).ShouldBeTrue("the control: it is in it");

        if (asleep)
        {
            world.Simulation.Sleep(core.Unit.ShouldNotBeNull());
        }

        cube.Destroy();

        water.Holds(core).ShouldBeFalse();
        core.Controllers.ShouldNotContain(controller => controller is IvpBuoyancyController);
    }

    /// <summary>One thrown out of the water is let go.</summary>
    [Test]
    public void Simulate_ACubeThrownOutOfWater_IsLetGo()
    {
        IvpRagdollWorld world = World(500f);
        IvpPhantom water = world.AddMap([Water()], new Dictionary<int, Vector3>())[^1].Phantom.ShouldNotBeNull();
        IvpRagdoll cube = Cube(world, 4f, Surface);
        Run(world, 3);
        water.Holds(cube.Bodies[0]).ShouldBeTrue("the control: it is in it");

        cube.AddVelocity(new Vector3(0f, 0f, 600f), Vector3.Zero);
        Run(world, 20);

        cube.State()[0].Position.Z.ShouldBeGreaterThan(Surface + 40f, "the control: it is out");
        water.Holds(cube.Bodies[0]).ShouldBeFalse();
        cube.Bodies[0].Controllers.ShouldNotContain(controller => controller is IvpBuoyancyController);
    }

    /// <summary>One that falls asleep in the water is let go, as its last pair ends, and held anew when it is woken.</summary>
    [Test]
    public void Simulate_ACubeAsleepInWater_IsLetGoAndFloatsWhenWoken()
    {
        IvpRagdollWorld world = World(500f);
        IvpPhantom water = world.AddMap([Water()], new Dictionary<int, Vector3>())[^1].Phantom.ShouldNotBeNull();
        IvpRagdoll cube = Cube(world, 4f, Surface + 1f);
        Run(world, 3);

        world.Simulation.Sleep(cube.Bodies[0].Unit.ShouldNotBeNull());
        cube.Bodies[0].Unit.ShouldNotBeNull().State.ShouldBe(8, "the control: it sleeps");
        water.Holds(cube.Bodies[0]).ShouldBeFalse();
        cube.Bodies[0].Controllers.ShouldNotContain(controller => controller is IvpBuoyancyController);

        world.Simulation.Wake(cube.Bodies[0].Unit.ShouldNotBeNull());
        Middle(world, cube).ShouldBe(Surface, 0.1f);
        cube.Bodies[0].Controllers.FindAll(static controller => controller is IvpBuoyancyController).Count.ShouldBe(1);
        world.TakeFluidTouches().Count.ShouldBe(1, "the game is told of it as it came in, and not again as it woke");
    }

    private static void Run(IvpRagdollWorld world, int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            world.Simulate(1f / 66f);
        }
    }

    private static IvpRagdollWorld World(float density) =>
        new(
            1f / 66f,
            new Vector3(0f, 0f, -800f),
            new VphysicsSurfaceProps(
            [
                new VphysicsSurface("default", new SurfacePhysicsParams(0.8f, 0.25f, density, 0f, 0f), hasSecondFriction: false),
                new VphysicsSurface("water", new SurfacePhysicsParams(0.8f, 0.25f, 1000f, 0f, 0f), hasSecondFriction: false),
            ]));

    /// <summary>The world model of a map with a solid far off and one volume of water, eight metres across.</summary>
    private static MapPhysicsModel Water()
    {
        const float Top = Surface * IvpTransform.MetresPerInch;

        // IVP's y is down.
        return new MapPhysicsModel(0, 2, [], $"fluid {{\n\"index\" \"1\"\n\"surfaceprop\" \"water\"\n\"damping\" \"0.01\"\n\"contents\" \"32\"\n\"surfaceplane\" \"0 0 1 {Surface}\"\n\"currentvelocity\" \"0 0 0\"\n}}\n", [])
        {
            Surfaces =
            [
                IvpTestSurface.Boxes((new Vector3(0f, 500f, 0f), new Vector3(0.5f))),
                IvpTestSurface.Boxes((new Vector3(0f, 2f - Top, 0f), new Vector3(4f, 2f, 4f))),
            ],
        };
    }

    private static IvpRagdoll Cube(IvpRagdollWorld world, float mass, float height) => Of(world, mass, height, (Vector3.Zero, new Vector3(Half)));

    private static IvpRagdoll Of(IvpRagdollWorld world, float mass, float height, params (Vector3 Centre, Vector3 Half)[] boxes)
    {
        byte[] surface = IvpTestSurface.Bytes(boxes);
        byte[] file =
        [
            .. BitConverter.GetBytes(16),
            .. BitConverter.GetBytes(0x59485056),
            .. BitConverter.GetBytes(1),
            .. BitConverter.GetBytes(0),
            .. BitConverter.GetBytes(surface.Length), .. surface,
            .. System.Text.Encoding.ASCII.GetBytes(string.Create(
                System.Globalization.CultureInfo.InvariantCulture,
                $"solid {{\n\"index\" \"0\"\n\"name\" \"bip_root\"\n\"mass\" \"{mass}\"\n\"surfaceprop\" \"default\"\n\"volume\" \"{Side * Side * Side}\"\n}}\n")),
        ];
        RagdollBody body = RagdollBody.Build(PhysicsModel.Read(file), RagdollSkeletons.Straight()).ShouldNotBeNull();

        return IvpRagdoll.Create(world, body, [(new Vector3(0f, 0f, height), Quaternion.Identity)]);
    }
}
