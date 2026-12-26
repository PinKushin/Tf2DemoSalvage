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

    /// <summary>`NoiseSIMD` at lattice points, looked up by hand in `noisedata.h`, half way between two, and 256 cells on.</summary>
    [TestCase(0f, 0f, 0f, 0.929412f)]
    [TestCase(1f, 0f, 0f, 0.011764f)]
    [TestCase(0.5f, 0f, 0f, 0.470588f)]
    [TestCase(0f, 1f, 0f, -0.584314f)]
    [TestCase(0f, 0f, 1f, -0.019608f)]
    [TestCase(0f, 0f, 256f, 0.929412f)]
    public void At_ALatticePoint_IsTheTablesValue(float x, float y, float z, float noise) =>
        ValveNoise.At(new Vector3(x, y, z)).ShouldBe(noise, 1e-5f);

    /// <remarks>
    /// `C_INIT_InitialVelocityNoise`: each axis has its own noise and bounds; x is spread about the middle of −2..4, y is absolute and so
    /// runs from its minimum by all of the span, z is that inverted. The particle is at (10, 20, 30), born at 0, and the time offset
    /// is added to every axis.
    /// </remarks>
    [Test]
    public void Spawn_VelocityNoise_LaunchesEachAxisByItsOwnNoise()
    {
        ParticleStore store = Born(
            "Velocity Noise",
            [
                ("Spatial Noise Coordinate Scale", Of(0.1d)), ("Time Noise Coordinate Scale", Of(2d)), ("Time Coordinate Offset", Of(0.25d)),
                ("Absolute Value", At(0f, 1f, 1f)), ("Invert Abs Value", At(0f, 0f, 1f)),
                ("output minimum", At(-2f, 1f, 1f)), ("output maximum", At(4f, 3f, 3f)),
            ]);
        Vector3 first = (Turned.At * 0.1f) + new Vector3(0.5f);
        Vector3 second = first + new Vector3(100000.5f, 300000.25f, 9000001f);
        Vector3 third = second + new Vector3(110000.25f, 310000.75f, 9100000f);
        Vector3 velocity = new(
            1f + (3f * ValveNoise.At(first)),
            1f + (2f * MathF.Abs(ValveNoise.At(second))),
            1f + (2f * (1f - MathF.Abs(ValveNoise.At(third)))));

        Near(store.Previous[0], store.Position[0] - (velocity * Tick));
    }

    /// <summary>`C_INIT_CreationNoise`: a radius as it is, a rotation in degrees, an alpha clamped.</summary>
    /// <param name="field">The output field.</param>
    /// <param name="scale">What the output is scaled by.</param>
    /// <param name="most">The most it may be.</param>
    [TestCase(3, 1f, 100f)]
    [TestCase(4, MathF.PI / 180f, 100f)]
    [TestCase(7, 1f, 1f)]
    public void Spawn_RemapNoise_WritesTheField(int field, float scale, float most)
    {
        ParticleStore store = Born(
            "Remap Noise to Scalar",
            [
                ("output field", new DmxValue(DmxAttributeType.Whole, field)), ("spatial noise coordinate scale", Of(0.1d)),
                ("output minimum", Of(4d)), ("output maximum", Of(8d)),
            ]);

        float value = (6f + (2f * ValveNoise.At(Turned.At * 0.1f))) * scale;

        RemapScalar.Written(store, field).ShouldNotBeNull()[0].ShouldBe(MathF.Min(value, most), 1e-4f);
    }

    /// <remarks>
    /// `C_OP_OscillateVector`: at the wave's crest, ¼ of its turn from the phase ½ with a frequency and multiplier of 1, each axis moves by
    /// its rate times the step. A color moves in 255ths and stops at white; a rotation spills into the next two blocks of four.
    /// </remarks>
    [Test]
    public void OscillateVector_AtTheCrest_MovesEachAxisByItsRate()
    {
        (ParticleStore moved, ParticleStore tinted, ParticleStore turned) = (Waved(0), Waved(6), Waved(4));

        Near(moved.Position[0], new Vector3(0.1f, 0.2f, -0.3f));
        Near(tinted.Tint[0], new Vector3(125.5f, 151f, 23.5f));
        (turned.Rotation[0], turned.Rotation[4], turned.Rotation[8], turned.Rotation[1]).ShouldBe((0.1f, 0.2f, -0.3f, 0f));

        static ParticleStore Waved(int field)
        {
            ParticleStore store = new();

            // One particle alive in its window; the rest are past it.
            for (int made = 0; made < 9; made++)
            {
                store.Add(Vector3.Zero, made == 0 ? 10f : 0f);
                store.Tint[made] = new Vector3(100f);
            }

            Run(
                "Oscillate Vector",
                store,
                0.1f,
                ("oscillation field", new DmxValue(DmxAttributeType.Whole, field)),
                ("oscillation rate min", At(1f, 2f, -3f)),
                ("oscillation rate max", At(1f, 2f, -3f)));

            return store;
        }
    }

    /// <summary>`C_OP_ConstrainDistance`: out to the least, in to the most, about the point offset in its own frame, x to its right.</summary>
    /// <param name="from">How far along the world's x the particle is from the center.</param>
    /// <param name="held">Where it is held.</param>
    [TestCase(1f, 2f)]
    [TestCase(3f, 3f)]
    [TestCase(9f, 5f)]
    public void KeepWithin_AParticle_IsHeldInTheShell(float from, float held)
    {
        Vector3 center = Turned.At + new Vector3(2f, 1f, 3f);
        ParticleStore store = One(center + new Vector3(from, 0f, 0f));
        ParticleFunction one = new(
            ParticleConstraints.Distance, "it", Stated(("minimum distance", Of(2d)), ("maximum distance", Of(5d)), ("offset of center", At(2f, 1f, 3f))));

        ParticleConstraints.KeepWithin(store, one, static _ => Turned).ShouldBe(from.CompareTo(held) != 0);

        Near(store.PositionOf(0), center + new Vector3(held, 0f, 0f));
    }

    /// <summary>`C_OP_PlanarConstraint`: a sphere of radius 2 whose center is 1 above the plane is lifted to 2; one 3 above is left.</summary>
    /// <param name="above">How far above the plane it is.</param>
    /// <param name="held">Where it is held.</param>
    [TestCase(1f, 2f)]
    [TestCase(3f, 3f)]
    public void KeepOutside_ASphere_RestsOnThePlane(float above, float held)
    {
        ParticleStore store = One(Turned.At + new Vector3(0f, above + 5f, 0f));
        store.Radius[0] = 2f;

        // The normal's y is the point's forward, which is the world's y; the plane is 5 along it.
        ParticleFunction one = new(ParticleConstraints.Plane, "it", Stated(("plane normal", At(0f, 3f, 0f)), ("plane point", At(0f, 5f, 0f))));

        ParticleConstraints.KeepOutside(store, one, static _ => Turned).ShouldBe(above.CompareTo(held) != 0);

        Near(store.PositionOf(0), Turned.At + new Vector3(0f, held + 5f, 0f));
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

    /// <summary>
    /// `C_INIT_AssignTargetCP` and `C_INIT_ControlPointLifeTime` (`builtin_initializers.obj`, B1023): a new particle's point is the active one
    /// held to the function's bounds, a maximum under the start taken as it is, and its life that point's duration.
    /// </summary>
    [TestCase(3, 0, 30, 3)]
    [TestCase(40, 0, 30, 30)]
    [TestCase(1, 2, 30, 2)]
    [TestCase(3, 5, 4, 4)]
    public void AssignTargetCP_ThenItsLifeTime_IsTheActivePointsWithinTheBounds(int active, int start, int maximum, int expected)
    {
        BirthSources sources = new(static _ => Vector3.Zero, null, 0f, [])
        {
            Target = active,
            Carried = static number => new CarriedPoint(Vector3.Zero, 0f, 1f, Duration: number / 10f),
        };
        Dictionary<string, DmxValue> bounds = Stated(("starting control point", Of(start)), ("maximum end control point", Of(maximum)));
        ParticleFunction Named(string name) => new(name, name, bounds);
        ParticleStore store = new() { Seed = Seed };
        store.Add(Turned.At, 3f);

        ParticleSystems.Initialize(
            new ParticleSystem("flame", [], [Named("Assign target CP"), Named("Lifetime From Control Point Life Time")], [], [], [], Stated()),
            store, 0, 1, static _ => (Turned, null), Tick, null, sources: sources);

        (store.Target[0], store.Lifetime[0]).ShouldBe((expected, expected / 10f));
    }

    /// <summary>
    /// `C_OP_MovementFollowCP` (`builtin_particle_ops.obj`): each particle goes to its own point at that point's speed, faster by the
    /// catch-up while the point moves away from it.
    /// </summary>
    [Test]
    public void MovementFollowCP_TwoParticlesOfTwoPoints_EachGoesToItsOwn()
    {
        ParticleStore store = new();
        store.Add(Vector3.Zero, 10f);
        store.Add(Vector3.Zero, 10f);
        (store.Target[0], store.Target[1]) = (1, 2);
        store.Tick(0.1f);

        ParticleFollows.Chase(
            store,
            new ParticleFunction("Movement Follow CP", "f", Stated(("catch up speed", Of(100d)))),
            static number => ParticleControlPoint.Unoriented(number == 1 ? new Vector3(1000f, 0f, 0f) : new Vector3(0f, 1000f, 0f)),
            static number => new CarriedPoint(number == 1 ? new Vector3(50f, 0f, 0f) : new Vector3(0f, -50f, 0f), 0f, 1f));

        float step = store.LastStep;
        Near(store.Position[0], new Vector3(150f * step, 0f, 0f));
        Near(store.Position[1], new Vector3(0f, 50f * step, 0f));
        step.ShouldBeGreaterThan(0f, "the control: time passed");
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
