using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>What places, launches, pushes and turns a particle, against the routines of `particles.lib` each remark names (B984).</summary>
/// <remarks>Draws are the table's own at the entry the engine reads, so each value here is worked from it and not from the code.</remarks>
[TestFixture]
public sealed class ParticleMotionConformanceTests
{
    private const int Seed = 5;

    private const float Tick = 0.05f;

    private static readonly ParticleControlPoint Turned = new(new Vector3(10f, 20f, 30f), Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);

    /// <remarks>
    /// `C_INIT_VelocityRandom`: the local speed is one query with its seed counted twice, x along the point's forward, y against
    /// its right, z up; then the random speed another query, three entries, on the world's axes. PREV_XYZ goes back by both.
    /// </remarks>
    [Test]
    public void Spawn_VelocityRandom_LaunchesByTheLocalSpeedAndTheRandomOne()
    {
        ParticleStore store = Born(
            "Velocity Random",
            [
                ("speed_in_local_coordinate_system_min", At(1f, 2f, 3f)), ("speed_in_local_coordinate_system_max", At(5f, 2f, 3f)),
                ("random_speed_min", Of(4d)), ("random_speed_max", Of(-4d)),
            ]);
        float x = 1f + (4f * Entry((2 * Seed) + 0));
        Vector3 local = (Vector3.UnitY * x) - (Vector3.UnitX * 2f) + (Vector3.UnitZ * 3f);
        Vector3 random = new(Spread(1), Spread(2), Spread(3));

        Near(store.Previous[0], store.Position[0] - ((local + random) * Tick));

        static float Spread(int entry) => (8f * Entry(Seed + entry)) - 4f;
    }

    /// <summary>With neither speed there is no draw, so the next initializer's is the first query (`m_bHasLocalSpeed`).</summary>
    [Test]
    public void Spawn_VelocityRandomWithNoSpeed_DrawsNothing()
    {
        ParticleStore store = Born("Velocity Random", []);

        store.Previous[0].ShouldBe(store.Position[0]);
        store.Query().ShouldBe(0);
    }

    /// <summary>`C_INIT_CreateWithinBox`: the point plus one query, its seed counted twice, on the WORLD's axes.</summary>
    [Test]
    public void Spawn_PositionWithinBox_IsAroundThePointOnTheWorldsAxes()
    {
        ParticleStore store = Born("Position Within Box Random", [("min", At(-1f, 0f, 5f)), ("max", At(1f, 10f, 5f))]);

        Near(store.Position[0], new Vector3(9f + (2f * Entry(2 * Seed)), 20f + (10f * Entry((2 * Seed) + 1)), 35f));
        store.Previous[0].ShouldBe(store.Position[0]);
    }

    /// <summary>`C_INIT_InheritVelocity`: XYZ alone is moved, by the point's move since the last call.</summary>
    [Test]
    public void Spawn_VelocityInherit_MovesThePositionByThePointsOwnMove()
    {
        ParticleStore store = Born(
            "Velocity Inherit from Control Point", [("velocity scale", Of(0.5d))], new BirthSources(static _ => new Vector3(6f, 20f, 30f), null, Tick, []));

        store.Position[0].ShouldBe(new Vector3(12f, 20f, 30f));
        store.Previous[0].ShouldBe(new Vector3(10f, 20f, 30f));
    }

    /// <remarks>
    /// `CAddGeneralRandomRotation`: radians, added to what the definition gave; the second query flips the whole of it at a half.
    /// </remarks>
    [Test]
    public void Spawn_RotationSpeedRandom_AddsRadiansAndFlipsByASecondDraw()
    {
        ParticleStore store = Born(
            "Rotation Speed Random",
            [("rotation_speed_random_min", Of(10d)), ("rotation_speed_random_max", Of(30d)), ("rotation_speed_constant", Of(5d))]);
        float speed = float.DegreesToRadians(15f + (20f * Entry(Seed)));

        store.RotationSpeed[0].ShouldBe(2f * Entry(Seed + 1) >= 1f ? -speed : speed, 1e-6f);
        store.RotationSpeed[0].ShouldNotBe(0f, "the control");
    }

    /// <remarks>
    /// `C_INIT_CreateFromParentParticles`: each new particle takes the parent's next, from the first again past the last, where that
    /// one was at the new one's creation time; half the parent's step is inherited here.
    /// </remarks>
    [Test]
    public void Initialize_PositionFromParent_TakesTheParentsParticlesInTurn()
    {
        ParticleStore parent = new();
        parent.Add(new Vector3(8f, 0f, 0f), 10f);
        parent.Add(new Vector3(0f, 8f, 0f), 10f);
        parent.Previous[0] = Vector3.Zero;
        parent.Previous[1] = Vector3.Zero;
        ParticleStore store = new() { Seed = Seed };
        store.Tick(1f);

        for (int made = 0; made < 3; made++)
        {
            store.Add(Vector3.One, 5f, born: 0.75f);
        }

        ParticleSystems.Initialize(
            With("Position From Parent Particles", ("Inherited Velocity Scale", Of(0.5d))),
            store, 0, 3, static _ => (Turned, null), Tick, null, sources: new BirthSources(static _ => default, parent, 1f, []));

        (store.Position[0], store.Position[1], store.Position[2]).ShouldBe((new Vector3(6f, 0f, 0f), new Vector3(0f, 6f, 0f), new Vector3(6f, 0f, 0f)));
        store.Previous[0].ShouldBe(new Vector3(3f, 0f, 0f));
    }

    /// <summary>A parent with no particle leaves the new one no life, and no parent leaves it at the origin.</summary>
    [Test]
    public void Spawn_PositionFromParentWithNone_HasNoLifeOrIsAtTheOrigin()
    {
        ParticleStore orphan = Born("Position From Parent Particles", []);
        ParticleStore childless = Born("Position From Parent Particles", [], new BirthSources(static _ => default, new ParticleStore(), Tick, []));

        (orphan.Position[0], orphan.Lifetime[0]).ShouldBe((Vector3.Zero, 3f));
        (childless.Position[0], childless.Lifetime[0]).ShouldBe((Turned.At, 0f));
    }

    /// <summary>A child system's particles are born on its parent's, through the effect itself.</summary>
    [Test]
    public void Step_AChildFromItsParentsParticles_IsBornOnThem()
    {
        Dictionary<string, DmxValue> one = new(StringComparer.Ordinal) { ["initial_particles"] = new(DmxAttributeType.Whole, 1d) };
        DmxValue corner = At(7f, 0f, 0f);
        ParticleFunction place = new("Position Within Box Random", "place", Stated(("min", corner), ("max", corner)));
        ParticleFunction follow = new("Position From Parent Particles", "follow", Stated());
        ParticleSystem child = new("child", [], [follow], [], [], [], one);
        ParticleSystem parent = new("parent", [], [place], [], [], ["child"], one);
        ParticleEffect effect = new(parent, new Dictionary<string, ParticleSystem>(StringComparer.Ordinal) { ["child"] = child });

        effect.Step(Turned, Tick);

        effect.Children[0].Particles.PositionOf(0).ShouldBe(new Vector3(17f, 20f, 30f));
    }

    /// <remarks>
    /// The three `AddForces` (`builtin_particle_forces.obj`), by `C_OP_BasicMovement`'s <c>a · dt²</c> from rest, dt 1: a pull of 8 with no
    /// falloff toward the origin from 4 away; with a falloff of 1, 8 / 4; a twist of 8 about z.
    /// </remarks>
    [TestCase("Pull towards control point", "falloff power", 0d, -8f, 0f)]
    [TestCase("Pull towards control point", "falloff power", 1d, -2f, 0f)]
    [TestCase("twist around axis", "object local space axis 0/1", 0d, 0f, -8f)]
    [TestCase("twist around axis", "operator start fadein", 9d, 0f, 0f)]
    public void Step_AForce_PushesFromRest(string force, string key, double value, float x, float y)
    {
        ParticleEffect effect = Moving([new ParticleFunction(force, force, Stated(("amount of force", Of(8d)), (key, Of(value))))], new Vector3(4f, 0f, 0f));

        Near(effect.Particles.PositionOf(0), new Vector3(4f + x, y, 0f));
    }

    /// <summary>The random force is a draw for each axis between its two bounds, and another the next step.</summary>
    [Test]
    public void Step_ARandomForce_IsWithinItsBoundsAndDrawnAgain()
    {
        ParticleFunction force = new("random force", "it", Stated(("min force", At(1f, -2f, 0f)), ("max force", At(3f, -1f, 0f))));
        ParticleEffect effect = Moving([force], Vector3.Zero);
        Vector3 first = effect.Particles.PositionOf(0);

        effect.Step(ParticleControlPoint.Unset, 1f / 16f);
        Vector3 force2 = effect.Particles.Force[0];

        first.X.ShouldBeInRange(1f, 3f);
        first.Y.ShouldBeInRange(-2f, -1f);
        first.Z.ShouldBe(0f);
        force2.ShouldNotBe(first);
        force2.X.ShouldBeInRange(1f, 3f);
    }

    /// <summary>`C_OP_MaxVelocity`: a particle over its speed is brought back to it, and one under it is left.</summary>
    [TestCase(10d, 3f)]
    [TestCase(100d, 4f)]
    public void MovementMaxVelocity_AStep_IsNoLongerThanTheSpeedAllows(double most, float at)
    {
        ParticleStore store = One(new Vector3(4f, 0f, 0f));
        store.Previous[0] = new Vector3(2f, 0f, 0f);

        Run("Movement Max Velocity", store, 0.1f, ("Maximum Velocity", Of(most)));

        store.PositionOf(0).X.ShouldBe(at, 1e-4f);
    }

    /// <summary>`CSpinUpdateBase`: by the particle's own speed, a newborn for its share of the step.</summary>
    [TestCase(1f, 0.5f)]
    [TestCase(0.1f, 0.2f)]
    public void RotationBasic_ATurn_IsTheSpeedOverTheParticlesShareOfTheStep(float age, float turned)
    {
        ParticleStore store = One(Vector3.Zero);
        store.RotationSpeed[0] = 2f;
        store.Tick(age);

        Run("Rotation Basic", store, 0.25f);

        store.RotationOf(0).ShouldBe(turned, 1e-6f);
    }

    /// <remarks>
    /// `C_OP_MovementRotateParticleAroundAxis`: 90 degrees in the step about z through the point carries its +x to its +y, the previous
    /// position with it; about the point's own x, which is the world's y here, x goes to −z.
    /// </remarks>
    [TestCase(0d, 0f, 0f, 1f, 0f, 4f, 0f)]
    [TestCase(1d, 1f, 0f, 0f, 0f, 0f, -4f)]
    public void Step_RotateAroundAxis_TurnsThePositionAndTheLastOneAboutThePoint(double local, float x, float y, float z, float toX, float toY, float toZ)
    {
        ParticleStore store = One(Turned.At + new Vector3(4f, 0f, 0f));
        store.Previous[0] = Turned.At + new Vector3(2f, 0f, 0f);

        RotateAroundAxis.Operate(
            store,
            new ParticleFunction(
                RotateAroundAxis.Named, "it", Stated(("Rotation Axis", At(x, y, z)), ("Rotation Rate", Of(180d)), ("Use Local Space", Of(local)))),
            0.5f,
            Turned);

        Near(store.PositionOf(0), Turned.At + new Vector3(toX, toY, toZ));
        Near(store.PreviousOf(0), Turned.At + (new Vector3(toX, toY, toZ) * 0.5f));
    }

    /// <summary>`C_INIT_RandomYaw`, one draw in degrees plus the initial, and `C_INIT_RandomYawFlip`, half a turn when its draw is under the share.</summary>
    [Test]
    public void Spawn_YawRandomAndItsFlip_AreADrawEach()
    {
        float drawn = Born("Rotation Yaw Random", [("yaw_initial", Of(90d)), ("yaw_offset_min", Of(-20d)), ("yaw_offset_max", Of(20d))]).YawOf(0);

        drawn.ShouldBe(float.DegreesToRadians(70f + (40f * Entry(Seed))), 1e-5f);
        Born("Rotation Yaw Flip Random", [("Flip Percentage", Of(Entry(Seed) + 0.01d))]).YawOf(0).ShouldBe(MathF.PI);
        Born("Rotation Yaw Flip Random", [("Flip Percentage", Of(Entry(Seed) - 0.01d))]).YawOf(0).ShouldBe(0f);
    }

    /// <summary>`C_OP_SpinYaw` is the roll's spin on the yaw: 36 degrees a second, in radians used as turns, for half a second.</summary>
    [Test]
    public void RotationSpinYaw_AStep_TurnsTheYawAndNotTheRoll()
    {
        ParticleStore store = One(Vector3.Zero);

        Run("Rotation Spin Yaw", store, 0.5f, ("yaw_rate_degrees", new DmxValue(DmxAttributeType.Whole, 36d)));

        store.YawOf(0).ShouldBe(0.5f * float.DegreesToRadians(36f) * MathF.Tau, 1e-5f);
        store.RotationOf(0).ShouldBe(0f);
    }

    /// <summary>
    /// `C_OP_Orient2DRelToCP`: a particle to the point's +y wants a quarter turn, plus π, plus the offset, and goes half the way.
    /// </summary>
    [Test]
    public void OrientToPoint_HalfStrength_GoesHalfWayToPointingAway()
    {
        ParticleStore store = One(Turned.At + new Vector3(0f, 3f, 50f));
        store.Rotation[0] = 1f;

        OrientToPoint.Operate(
            store, new ParticleFunction(OrientToPoint.Named, "it", Stated(("Rotation Offset", Of(90d)), ("Spin Strength", Of(0.5d)))), Turned);

        store.RotationOf(0).ShouldBe((1f + MathF.Tau) / 2f, 1e-5f);
    }

    private static ParticleEffect Moving(IReadOnlyList<ParticleFunction> forces, Vector3 at)
    {
        DmxValue corner = At(at.X, at.Y, at.Z);
        ParticleFunction place = new("Position Within Box Random", "place", Stated(("min", corner), ("max", corner)));
        ParticleFunction move = new("Movement Basic", "move", Stated());
        Dictionary<string, DmxValue> parameters = Stated(("initial_particles", new DmxValue(DmxAttributeType.Whole, 1d)), ("maximum time step", Of(1d)));
        ParticleSystem system = new("test", [], [place], [move], [], [], parameters) { Forces = forces };
        ParticleEffect effect = new(system, seed: Seed);
        effect.Step(ParticleControlPoint.Unset, 1f);

        return effect;
    }

    private static void Run(string named, ParticleStore store, float seconds, params (string Key, DmxValue Value)[] stated) =>
        ParticleOperators.All()[named].Operate(store, new ParticleFunction(named, named, Stated(stated)), seconds);

    private static ParticleStore One(Vector3 at)
    {
        ParticleStore store = new();
        store.Add(at, 10f);

        return store;
    }

    private static ParticleStore Born(string named, (string Key, DmxValue Value)[] stated, BirthSources? sources = null)
    {
        ParticleStore store = new() { Seed = Seed };
        store.Add(Turned.At, 3f);
        ParticleSystems.Initialize(With(named, stated), store, 0, 1, static _ => (Turned, null), Tick, null, sources: sources);

        return store;
    }

    private static ParticleSystem With(string initializer, params (string Key, DmxValue Value)[] stated) =>
        new("test", [], [new ParticleFunction(initializer, initializer, Stated(stated))], [], [], [], Stated());

    private static Dictionary<string, DmxValue> Stated(params (string Key, DmxValue Value)[] stated)
    {
        Dictionary<string, DmxValue> parameters = new(StringComparer.Ordinal);

        foreach ((string key, DmxValue value) in stated)
        {
            parameters[key] = value;
        }

        return parameters;
    }

    private static DmxValue Of(double value) => new(DmxAttributeType.Real, value);

    private static DmxValue At(float x, float y, float z) => new(DmxAttributeType.Vector3, Vector: new Vector4(x, y, z, 0f));

    private static float Entry(int at) => ParticleRandom.Sample(0, at, 0);

    private static void Near(Vector3 value, Vector3 expected) => (value - expected).Length().ShouldBeLessThan(1e-4f, $"{value} against {expected}");
}
