using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// What sets a control point, remaps, holds to a path, stops and ends a particle, against the routines of `particles.lib` each
/// class under test quotes (B984).
/// </summary>
[TestFixture]
public sealed class ParticleFunctionConformanceTests
{
    private const int Seed = 5;

    /// <summary>`C_OP_SetControlPointPositions`: four places in the frame of point 0, read once, with the table's four when none is stated.</summary>
    [Test]
    public void Step_SetControlPointPositions_PutsFourAboutThePoint()
    {
        ParticleEffect effect = Stepped(operators: [Fn("Set Control Point Positions", ("First Control Point Location", At(1f, 2f, 3f)))]);

        effect.ControlPoint(1).At.ShouldBe(Turned.At + new Vector3(-2f, 1f, 3f), "x along its forward, +Y; y along its LEFT, −X");
        effect.ControlPoint(2).At.ShouldBe(Turned.At + new Vector3(-128f, 0f, 0f));
        effect.ControlPoint(3).At.ShouldBe(Turned.At + new Vector3(0f, -128f, 0f));
        effect.ControlPoint(4).At.ShouldBe(Turned.At + new Vector3(128f, 0f, 0f));
    }

    /// <summary>It runs before the emitters, so the first particle is already born on the point it sets.</summary>
    [Test]
    public void Step_APointSetBeforeTheEmitters_IsWhereTheFirstParticleIsBorn()
    {
        ParticleEffect effect = Stepped(
            initializers: [Fn("Position Within Box Random", ("control point number", Of(1d)))],
            operators: [Fn("Set Control Point Positions", ("Set positions in world space", Of(1d)), ("First Control Point Location", At(7f, 8f, 9f)))]);

        effect.Particles.Position[0].ShouldBe(new Vector3(7f, 8f, 9f));
    }

    /// <summary>`C_OP_SetControlPointToPlayer`: the local player's middle plus a world offset, turned as they look; the origin with none.</summary>
    [Test]
    public void Step_SetControlPointToPlayer_IsTheLocalPlayer()
    {
        ParticleFunction one = Fn("Set Control Point To Player", ("Control Point Offset", At(0f, 0f, 5f)));
        ParticleControlPoint player = ParticleControlPoint.Facing(new Vector3(1f, 1f, 1f), 180f);
        ParticleEffect effect = Stepped(operators: [one], query: new ParticleQuery { LocalPlayer = player });
        ParticleEffect alone = Stepped(operators: [one]);

        effect.ControlPoint(1).ShouldBe(player with { At = new Vector3(1f, 1f, 6f) });
        alone.ControlPoint(1).ShouldBe(new ParticleControlPoint(new Vector3(0f, 0f, 5f), Vector3.Zero, Vector3.Zero, Vector3.Zero));
    }

    /// <summary>`C_OP_SetControlPointToCenter`: the middle of the box the LAST call left, so the origin on the first.</summary>
    [Test]
    public void Step_SetControlPointToCenter_IsTheMiddleTheLastCallLeft()
    {
        ParticleEffect effect = Stepped(operators: [Fn("Set Control Point To Particles' Center", ("Center Offset", At(0f, 0f, 1f)))]);

        effect.ControlPoint(1).At.ShouldBe(new Vector3(0f, 0f, 1f));

        effect.Particles.Move(0, new Vector3(4f, 0f, 0f), new Vector3(4f, 0f, 0f));
        effect.Step(Turned, 0.05f);

        // The move above came after the call that kept the box, where the one particle stood on the point.
        effect.ControlPoint(1).At.ShouldBe(Turned.At + Vector3.UnitZ);
    }

    /// <summary>From the second call the box takes in every point the definition READS, here 0 and 3 and not 1; with no particle, they alone.</summary>
    [Test]
    public void Step_SetControlPointToCenterWithNoParticle_IsAmongThePointsRead()
    {
        ParticleEffect effect = new(new ParticleSystem(
            "test", [], [],
            [
                Fn("Set Control Point To Particles' Center"),
                Fn("Remap Distance Between Two Control Points to Scalar", ("starting control point", Of(0d)), ("ending control point", Of(3d))),
            ],
            [], [], Stated()));

        // Point 2 is read by nothing.
        effect.SetControlPoint(2, ParticleControlPoint.Unset with { At = new Vector3(100f, 0f, 0f) });
        effect.SetControlPoint(3, ParticleControlPoint.Unset with { At = new Vector3(8f, 0f, 0f) });

        effect.Step(ParticleControlPoint.Unset, 0.05f);
        effect.Step(ParticleControlPoint.Unset, 0.05f);
        Vector3 second = effect.ControlPoint(1).At;
        effect.Step(ParticleControlPoint.Unset, 0.05f);

        (second, effect.ControlPoint(1).At).ShouldBe((Vector3.Zero, new Vector3(4f, 0f, 0f)), "the first call's box takes in no point");
    }

    /// <summary>`Simulate` +0x52a: with no particle no operator after the emitters runs, so the flock's point stays where it was put.</summary>
    [Test]
    public void Step_WithNoParticle_RunsNoOperator()
    {
        ParticleEffect effect = new(new ParticleSystem(
            "test", [], [], [Fn("Movement Match Particle Velocities", ("Control Point to Broadcast Speed and Direction To", Of(2d)))], [], [], Stated()));
        ParticleControlPoint put = ParticleControlPoint.Unset with { At = Vector3.One };

        effect.SetControlPoint(2, put);
        effect.Step(ParticleControlPoint.Unset, 0.05f);

        effect.ControlPoint(2).ShouldBe(put);
    }

    /// <summary>`C_OP_RemapSpeedtoCP`: one axis alone, over the last call's length.</summary>
    [Test]
    public void Step_RemapCpSpeed_WritesOneAxis()
    {
        ParticleEffect effect = Stepped(
            operators:
            [
                Fn("Remap CP Speed to CP", ("output control point", Of(2d)), ("Output field 0-2 X/Y/Z", Of(1d)), ("input maximum", Of(100d)), ("output maximum", Of(10d))),
            ]);

        effect.ControlPoint(2).At.ShouldBe(Vector3.Zero, "it had not moved");

        effect.Step(Turned with { At = Turned.At + new Vector3(2f, 0f, 0f) }, 0.05f);

        // 2 units over the 0.05 s of the call before: 40 of 100.
        effect.ControlPoint(2).At.ShouldBe(new Vector3(0f, 4f, 0f));
    }

    /// <summary>`C_OP_SetChildControlPoints`: the children of the group alone, from particle 0 on, with the way it moved when asked.</summary>
    [Test]
    public void Step_SetChildControlPoints_PutsTheGroupsChildrenOnTheParticles()
    {
        ParticleSystem named = new("mine", [], [], [], [], [], Stated(("group id", Of(3d))));
        ParticleSystem other = new("other", [], [], [], [], [], Stated());
        ParticleSystem parent = Declaring(
            initializers: [Fn("Velocity Random", ("speed_in_local_coordinate_system_min", At(10f, 0f, 0f)), ("speed_in_local_coordinate_system_max", At(10f, 0f, 0f)))],
            operators:
            [
                Fn("Movement Basic"),
                Fn(
                    "Set child control points from particle positions",
                    ("Group ID to affect", Of(3d)), ("First control point to set", Of(2d)), ("# of control points to set", Of(9d)),
                    ("Set cp orientation for particles", Of(1d))),
            ]) with
        { Children = [new ParticleChild("mine"), new ParticleChild("other")] };
        ParticleEffect effect = new(parent, new Dictionary<string, ParticleSystem>(StringComparer.Ordinal) { ["mine"] = named, ["other"] = other }, seed: Seed);

        effect.Step(Turned, 0.05f);

        effect.Particles.Count.ShouldBe(1, "the control: nine asked for, one there is");
        effect.Children[0].ControlPoint(2).At.ShouldBe(effect.Particles.Position[0]);
        effect.Children[0].ControlPoint(2).Forward.Y.ShouldBe(1f, 1e-4f);
        effect.Children[0].ControlPoint(3).At.ShouldBe(Vector3.Zero);
        effect.Children[1].ControlPoint(2).At.ShouldBe(Vector3.Zero);
    }

    /// <summary>`C_OP_DistanceToCP`: toward the line's value by the strength, times the value at spawn when it scales.</summary>
    [Test]
    public void Operate_RemapDistance_ScalesTheRadiusAtSpawn()
    {
        ParticleStore store = Two();
        store.Resize(0, 4f);
        store.Radius[0] = 100f;

        ParticleRemaps.ByDistance(
            store,
            Fn("x", ("distance maximum", Of(20d)), ("output minimum", Of(1d)), ("output maximum", Of(3d)), ("output is scalar of initial random range", Of(1d))),
            ParticleControlPoint.Unset);

        // 10 of 20: 2 times the 4 of its spawn. The other is past the end, at 3 times its 1.
        (store.Radius[0], store.Radius[1]).ShouldBe((8f, 3f));
    }

    /// <summary>"only active within specified distance" leaves what is outside alone; a tint is clamped to white.</summary>
    [Test]
    public void Operate_RemapDistanceToVector_TintsThoseWithin()
    {
        ParticleStore store = Two();

        ParticleRemaps.TintByDistance(
            store,
            Fn("x", ("output field", Of(6d)), ("distance maximum", Of(20d)), ("output maximum", At(4f, 1f, 0f)), ("only active within specified distance", Of(1d))),
            ParticleControlPoint.Unset);

        store.Tint[0].ShouldBe(new Vector3(255f, 127.5f, 0f));
        store.Tint[1].ShouldBe(new Vector3(255f));
    }

    /// <summary>`C_OP_RemapDotProductToScalar`: the two forwards, onto every yaw.</summary>
    [Test]
    public void Operate_RemapDotProduct_WritesEveryYaw()
    {
        ParticleStore store = Two();

        ParticleRemaps.ByFacing(
            store,
            Fn("x", ("output field", Of(12d)), ("input minimum (-1 to 1)", Of(-1d)), ("output maximum", Of(4d))),
            ParticleControlPoint.Facing(default, 0f),
            ParticleControlPoint.Facing(default, 90f));

        store.Yaw[0].ShouldBe(2f, 1e-5f);
        store.Yaw[1].ShouldBe(store.Yaw[0]);
    }

    /// <summary>`C_INIT_RemapCPtoVector`: a point's three axes become the color, each clamped — how an unusual takes its own.</summary>
    [Test]
    public void Spawn_RemapControlPointToVector_IsThePointsPlaceAsAColor()
    {
        ParticleStore store = Born(
            Fn("Remap Control Point to Vector", ("output field", Of(6d)), ("input maximum", At(255f, 255f, 255f)), ("output maximum", At(1f, 1f, 1f))),
            new BirthSources(static _ => default, null, 0f, []) { Now = static _ => new ParticleControlPoint(new Vector3(51f, 102f, 999f), default, default, default) });

        (store.Tint[0] - new Vector3(51f, 102f, 255f)).Length().ShouldBeLessThan(1e-3f);
    }

    /// <summary>`C_INIT_RemapScalarToVector`: a place in the point's frame, at rest.</summary>
    [Test]
    public void Spawn_RemapScalarToVector_PlacesAboutThePoint()
    {
        ParticleStore store = Born(Fn("Remap Scalar to Vector", ("output minimum", At(1f, 2f, 3f)), ("output maximum", At(9f, 9f, 9f))));

        // Born at 0 of 0..1: the minimum.
        store.Position[0].ShouldBe(Turned.At + new Vector3(-2f, 1f, 3f));
        store.Previous[0].ShouldBe(store.Position[0]);
    }

    /// <summary>`C_INIT_CreateSequentialPath`: each a step on from the last, from the start again past the end.</summary>
    [Test]
    public void Initialize_PositionAlongPathSequential_StepsAndLoops()
    {
        ParticleFunction one = Fn("Position Along Path Sequential", ("particles to map from start to end", Of(3d)), ("end control point number", Of(1d)));
        List<ParticleControlPoint> points = [ParticleControlPoint.Unset, ParticleControlPoint.Unoriented(new Vector3(10f, 0f, 0f))];

        Across(one, points, 4).ShouldBe([0f, 5f, 10f, 5f], "past 1 it goes back by a whole path, from 1.5 to 0.5");
    }

    /// <summary>The bounce turns at the end.</summary>
    [Test]
    public void Initialize_PositionAlongPathSequentialBouncing_TurnsBack()
    {
        ParticleFunction one = Fn(
            "Position Along Path Sequential",
            ("particles to map from start to end", Of(3d)), ("end control point number", Of(1d)), ("restart behavior (0 = bounce, 1 = loop )", Of(0d)));
        List<ParticleControlPoint> points = [ParticleControlPoint.Unset, ParticleControlPoint.Unoriented(new Vector3(10f, 0f, 0f))];

        Across(one, points, 5).ShouldBe([0f, 5f, 10f, 5f, 0f]);
    }

    /// <summary>`C_OP_MaintainSequentialPath`: whatever it was doing, on the path; and the next call goes on from where this stopped.</summary>
    [Test]
    public void Hold_AtFullCohesion_PutsEachOnThePathInTurn()
    {
        ParticleStore store = Two();
        ParticleFunction one = Fn("x", ("particles to map from start to end", Of(5d)), ("end control point number", Of(1d)), ("maximum distance", Of(50d)));
        List<ParticleControlPoint> points = [ParticleControlPoint.Unset, ParticleControlPoint.Unoriented(new Vector3(0f, 8f, 0f))];

        (int Place, int Way) stopped = ParticlePaths.Hold(store, one, points, (0, 1));

        (store.Position[0], store.Position[1]).ShouldBe((Vector3.Zero, new Vector3(0f, 2f, 0f)));
        ParticlePaths.Hold(store, one, points, stopped);
        store.Position[0].ShouldBe(new Vector3(0f, 4f, 0f));
    }

    /// <summary>`C_OP_LockToSavedSequentialPath`: a particle goes by as much as its own place on the path went.</summary>
    [Test]
    public void Carry_AsTheEndMoves_MovesAParticleByItsShare()
    {
        ParticleStore store = Two();
        store.HitboxRelative[0] = new Vector3(1f, 0f, 1f);
        store.HitboxRelative[1] = new Vector3(0f, 0f, 1f);
        List<ParticleControlPoint> before = [ParticleControlPoint.Unset, ParticleControlPoint.Unset];
        List<ParticleControlPoint> now = [ParticleControlPoint.Unset, ParticleControlPoint.Unoriented(new Vector3(0f, 6f, 0f))];

        ParticlePaths.Carry(store, Fn("x"), now, before, []);

        (store.Position[0], store.Position[1]).ShouldBe((new Vector3(10f, 6f, 0f), new Vector3(30f, 0f, 0f)));
        store.Previous[0].ShouldBe(new Vector3(10f, 6f, 0f));
    }

    /// <summary>`C_OP_DampenToCP`: a step kept by the distance over the range, to the power.</summary>
    [Test]
    public void Operate_DampenRelativeToPoint_KeepsLessNearer()
    {
        ParticleStore store = Two();
        store.Previous[0] = new Vector3(6f, 0f, 0f);
        store.Previous[1] = new Vector3(26f, 0f, 0f);

        ParticleFollows.Slow(store, Fn("x", ("falloff range", Of(20d)), ("dampen scale", Of(2d))), ParticleControlPoint.Unset);

        // 10 of 20, squared: a quarter of the 4 it went. The other is out of range.
        (store.Position[0].X, store.Position[1].X).ShouldBe((7f, 30f));
    }

    /// <summary>`C_OP_VelocityMatchingForce`: nothing on the first call, then each at the last call's mean speed.</summary>
    [Test]
    public void Match_OnTheSecondCall_PacesThemAlike()
    {
        ParticleStore store = Two();
        store.Tick(1f);
        store.Previous[0] = new Vector3(8f, 0f, 0f);
        store.Previous[1] = new Vector3(26f, 0f, 0f);
        ParticleFunction one = Fn("x", ("Speed Matching Strength", Of(1d)), ("Direction Matching Strength", Of(1d)));

        (Vector3 Way, float Pace) flock = ParticleFollows.Match(store, one, default);

        (store.Position[0].X, store.Position[1].X).ShouldBe((10f, 30f), "the first call only listens");
        flock.Pace.ShouldBe(3f, 1e-4f);
        ParticleFollows.Match(store, one, flock);
        store.Position[0].X.ShouldBe(11f, 1e-3f);
        store.Position[1].X.ShouldBe(29f, 1e-3f);
    }

    /// <summary>`C_OP_PlaneCull`: behind the plane, which its offset has moved back along its own normal.</summary>
    [Test]
    public void Operate_PlaneCull_KillsWhatIsBehind()
    {
        ParticleStore store = Two();

        ParticleCulls.ByPlane(store, Fn("x", ("Plane Normal", At(-2f, 0f, 0f)), ("Cull plane offset", Of(15d))), ParticleControlPoint.Unset);

        store.Count.ShouldBe(1);
        store.Position[0].X.ShouldBe(10f, "x at most 15 is kept: the plane is 15 on along +x and faces back");
    }

    /// <summary>`C_OP_ModelCull`, outside: what no hitbox holds, once there are as many boxes as the step before had.</summary>
    [Test]
    public void Operate_ModelCullOutside_KeepsWhatAHitboxHolds()
    {
        ParticleStore store = Two();
        List<ModelHitbox> boxes = [ModelHitbox.At(new Vector3(-1f), new Vector3(1f), new Vector3(10f, 0f, 0f))];
        ParticleFunction one = Fn("x", ("cull outside instead of inside", Of(1d)));

        ParticleCulls.ByModel(store, one, boxes, []);
        store.Count.ShouldBe(2, "the control: no boxes last step");
        ParticleCulls.ByModel(store, one, boxes, boxes);
        store.Count.ShouldBe(1);
        store.Position[0].X.ShouldBe(10f);
    }

    /// <summary>`C_OP_Cull`: a share of one and no start: each goes once its life passes its own draw.</summary>
    [Test]
    public void Operate_CullRandom_KillsPastEachOnesDraw()
    {
        ParticleStore store = Two();
        ParticleFunction one = Fn("x", ("Cull Percentage", Of(1d)));
        float first = ParticleRandom.Sample(Seed, 0, 12);
        float second = ParticleRandom.Sample(Seed, 1, 12);

        store.RewindTo(10f * ((first + second) / 2f));
        ParticleCulls.ByChance(store, one);

        store.Count.ShouldBe(1);
        store.Id[0].ShouldBe(first < second ? 1 : 0);
    }

    /// <summary>`ApplyKillList`: the first dead takes the last living; a rope's keeps its order.</summary>
    [TestCase(false, new[] { 5, 1, 4, 3 })]
    [TestCase(true, new[] { 1, 3, 4, 5 })]
    public void ApplyKills_OfTheFirstThirdAndLast_LeavesTheEnginesOrder(bool ordered, int[] left)
    {
        ArgumentNullException.ThrowIfNull(left);

        ParticleStore store = new() { KeepsOrder = ordered };

        for (int made = 0; made < 7; made++)
        {
            store.Add(Vector3.Zero, 1f);
        }

        foreach (int dead in (int[])[0, 2, 6])
        {
            store.Kill(dead);
        }

        store.ApplyKills().ShouldBe(3);
        store.Id[..store.Count].ShouldBe(left);
    }

    /// <summary>`C_OP_WorldTraceConstraint`: stopped at the fraction of the line that reaches a radius on.</summary>
    [Test]
    public void Collide_IntoAWall_StopsAtTheFraction()
    {
        ParticleStore store = Flying();

        ParticleConstraints.Collide(store, Fn("x"), [], default, Wall).ShouldBeTrue();

        // From 0 to 4 and a radius of 1 on: the wall at 2 is 0.4 of 5, taken of the 4.
        store.Position[0].ShouldBe(new Vector3(1.6f, 0f, 0f));
        store.Previous[0].ShouldBe(Vector3.Zero);
    }

    /// <summary>A bounce leaves by its unit direction and what is left of the line, and PREV_XYZ carries it as the next step.</summary>
    [Test]
    public void Collide_WithABounce_LeavesOneUnitAStep()
    {
        ParticleStore store = Flying();
        ParticleFunction one = Fn("x", ("amount of bounce", Of(1d)));

        ParticleConstraints.IsFinal(one with { Function = "Collision via traces" }).ShouldBeTrue();
        ParticleConstraints.Collide(store, one, [], default, Wall);

        store.Position[0].X.ShouldBe(1.6f - 0.6f, 1e-5f);
        store.Previous[0].X.ShouldBe(1f + 1f, 1e-5f);
    }

    /// <summary>A killing one ends its life where it is.</summary>
    [Test]
    public void Collide_Killing_TakesItsLife()
    {
        ParticleStore store = Flying();

        ParticleConstraints.Collide(store, Fn("x", ("kill particle on collision", Of(1d))), [], default, Wall);

        (store.Lifetime[0], store.Position[0].X).ShouldBe((0f, 4f));
    }

    /// <summary>Mode 1 meets the planes the 26 traces about the point found; mode 2's one trace goes along −x and finds none here.</summary>
    [TestCase(1, 1.6f)]
    [TestCase(2, 4f)]
    public void Collide_ByPlanes_MeetsWhatTheTracesFound(int mode, float expected)
    {
        ParticleStore store = Flying();

        ParticleConstraints.Collide(store, Fn("x", ("collision mode", Of(mode))), [], default, Wall);

        store.Position[0].X.ShouldBe(expected, 1e-4f);
    }

    /// <summary>`C_OP_NoiseEmitter`: one owed at once, then its noise's rate; a constant one here, its bounds alike.</summary>
    [Test]
    public void Step_EmitNoise_StartsWithOneAndGoesOnAtItsRate()
    {
        ParticleSystem system = new(
            "test", [Fn("emit noise", ("emission minimum", Of(20d)), ("emission maximum", Of(20d)))], [], [], [], [], Stated());
        ParticleEffect effect = new(system, seed: Seed);

        effect.Step(ParticleControlPoint.Unset, 0.1f);

        effect.Particles.Count.ShouldBe(3);
    }

    /// <summary>`C_OP_ContinuousEmitter`: the rate by the highest point set, or by the parent's particles.</summary>
    [TestCase(false, 40)]
    [TestCase(true, 10)]
    public void Step_EmitScaledToPoints_MultipliesTheRate(bool byParent, int expected)
    {
        ParticleSystem system = new(
            "test",
            [Fn("emit_continuously", ("emission_rate", Of(100d)), ("scale emission to used control points", Of(1d)), ("use parent particles for emission scaling", Of(byParent ? 1d : 0d)))],
            [], [], [], [], Stated());
        ParticleEffect effect = new(system, seed: Seed);

        effect.SetControlPoint(4, ParticleControlPoint.Unset);
        effect.Step(ParticleControlPoint.Unset, 0.1f);

        effect.Particles.Count.ShouldBe(expected, "with no parent the scale is its own share, 1");
    }

    /// <summary>`C_INIT_RandomColor`: toward the light at the point by the share, the light clamped first.</summary>
    [Test]
    public void Step_AColorTintedByTheLight_GoesTowardIt()
    {
        ParticleEffect effect = Stepped(
            initializers: [Fn("Color Random", ("tint_perc", Of(0.5d)), ("tint clamp max", At(255f, 100f, 255f)))],
            query: new ParticleQuery { Light = static at => at.X > 0f ? new Vector3(55.9f, 200f, 255f) : default });

        effect.Particles.Tint[0].ShouldBe(new Vector3(155f, 177.5f, 255f));
    }

    /// <summary>`C_INIT_PositionWarp` over a time: stretched about the point in its own frame, by how late it was born.</summary>
    [Test]
    public void Spawn_PositionWarpOverTime_StretchesAboutThePoint()
    {
        ParticleStore store = Born(
            Fn("Position Modify Warp Random", ("warp min", At(3f, 1f, 1f)), ("warp transition time (treats min/max as start/end sizes)", Of(1d))),
            offset: new Vector3(0f, 2f, 1f));

        store.Position[0].ShouldBe(Turned.At + new Vector3(0f, 6f, 1f), "x is its forward, +Y; born at the start of the change");
    }

    /// <summary>`LightDesc_t`: half the color at the 50% distance and 1/256 of it at the other, over the tint times its bias.</summary>
    [TestCase(10d, 90d, TestName = "Operate_ControlPointLight_AddsHalfAtFiftyPercent")]
    [TestCase(2d, 10.625d, TestName = "Operate_ControlPointLight_AddsNextToNothingAtTheEnd")]
    public void Operate_ControlPointLight_AddsByTheFalloff(double half, double expected)
    {
        ParticleStore store = Two();
        store.Tint[0] = new Vector3(20f);

        ParticleLights.Operate(
            store,
            Fn("x", ("Initial Color Bias", Of(0.5d)), ("Light 1 Color", At(160f, 0f, 0f)), ("Light 1 50% Distance", Of(half)), ("Light 1 0% Distance", Of(half * 5d))),
            static _ => ParticleControlPoint.Unset);

        store.Tint[0].X.ShouldBe((float)expected, 1e-3f);
        store.Tint[0].Y.ShouldBe(10f);
    }

    /// <summary>`C_INIT_GeneralCylinder`: within the tube's radius, along the points, going as they go.</summary>
    [Test]
    public void Spawn_WithinACurvedCylinder_IsInTheTubeAndTakesThePointsSpeed()
    {
        ParticleStore store = Born(
            Fn(
                "Random position within a curved cylinder",
                ("min scale factor for mapping cp velocity to particle velocity", Of(1d)), ("max scale factor for mapping cp velocity to particle velocity", Of(1d))),
            new BirthSources(static _ => default, null, 0f, [])
            {
                Highest = 1,
                Now = static number => ParticleControlPoint.Unset with { At = new Vector3(100f * number, 0f, 0f) },
                Carried = static _ => new CarriedPoint(new Vector3(20f, 0f, 0f), 4f, 1f),
            });
        Vector3 at = store.Position[0];

        at.X.ShouldBe(100f * ParticleRandom.Sample(Seed, 0, 0), 1e-3f);
        new Vector2(at.Y, at.Z).Length().ShouldBe(4f * ParticleRandom.Sample(Seed, 2, 0), 1e-3f);
        (at - store.Previous[0]).X.ShouldBe(1f, 1e-3f);
    }

    private static float[] Across(ParticleFunction one, List<ParticleControlPoint> points, int count)
    {
        ParticleStore store = new() { Seed = Seed };

        for (int made = 0; made < count; made++)
        {
            store.Add(Vector3.Zero, 1f);
        }

        ParticleSystems.Initialize(Declaring([one]), store, 0, count, _ => (points[0], points), 0.05f, null);

        return Array.ConvertAll(store.Position[..count], static at => MathF.Round(at.X, 3));
    }

    /// <summary>A wall across x at 2, facing back.</summary>
    private static BspTrace Wall(Vector3 from, Vector3 to, int mask)
    {
        float along = (2f - from.X) / (to.X - from.X);

        return from.X < 2f && to.X > 2f ? new BspTrace(along, -1, (-1f, 0f, 0f), false) : new BspTrace(1f, -1, default, false);
    }

    private static ParticleStore Flying()
    {
        ParticleStore store = new();
        store.Add(new Vector3(4f, 0f, 0f), 5f);
        store.Previous[0] = Vector3.Zero;

        return store;
    }

    /// <summary>One at x 10 and one at x 30, a step of 1 s behind them.</summary>
    private static ParticleStore Two()
    {
        ParticleStore store = new() { Seed = Seed };

        store.Tick(1f);
        store.Add(new Vector3(10f, 0f, 0f), 10f, born: 0f);
        store.Add(new Vector3(30f, 0f, 0f), 10f, born: 0f);

        return store;
    }

    private static readonly ParticleControlPoint Turned = new(new Vector3(10f, 20f, 30f), Vector3.UnitY, Vector3.UnitX, Vector3.UnitZ);

    /// <summary>
    /// `InitializeNewParticles` (B1072): of a radius's two initializers the first alone runs, as a damaged building's smoke, 1 to 2 across and
    /// then a noise of 0 to 111, needs; two that write different attributes both do.
    /// </summary>
    [TestCase(true, 3f)]
    [TestCase(false, 50f)]
    public void Initialize_TwoThatWriteOneAttribute_RunsTheFirst(bool drawnFirst, float radius)
    {
        ParticleFunction drawn = Fn("Radius Random", ("radius_min", Of(3d)), ("radius_max", Of(3d)));
        ParticleFunction noise = Fn("Remap Noise to Scalar", ("output field", Of(3d)), ("output minimum", Of(50d)), ("output maximum", Of(50d)));
        ParticleFunction alpha = Fn("Remap Noise to Scalar", ("output field", Of(7d)), ("output minimum", Of(0.5d)), ("output maximum", Of(0.5d)));

        ParticleStore store = BornOf(drawnFirst ? [drawn, noise, alpha] : [noise, alpha, drawn]);

        (store.Radius[0], store.Alpha[0]).ShouldBe((radius, 0.5f));
    }

    /// <summary>The bound a landing replays by counts the lifetime that runs, the first, and not one that never does (B1072).</summary>
    [Test]
    public void LongestParticle_TwoLifetimes_IsTheFirst() => ParticleEffect.LongestParticle(
        Declaring([Fn("Lifetime Random", ("lifetime_max", Of(9d))), Fn("Lifetime Random", ("lifetime_max", Of(2d)))], [Fn("Lifespan Decay")]), null).ShouldBe(9d);

    /// <summary>A name in neither table is told of, and neither runs nor counts as a modifier.</summary>
    [Test]
    public void Unknown_ANameNothingHereRuns_IsNamed()
    {
        ParticleFunction[] declared = [Fn("Radius Random"), Fn("Lifetime From Sequence"), Fn("Something New")];

        ParticleInitializers.Unknown(declared).ShouldBe(["Something New"]);
        ParticleInitializers.Running(declared).ShouldBe(declared[..2]);
    }

    /// <summary>One with `InitMultipleOverride` changes what is there, so it runs after all without, wherever it is declared (B1072).</summary>
    [Test]
    public void Initialize_AnOffsetDeclaredBeforeThePlace_IsAddedToThePlace()
    {
        ParticleFunction offset = Fn("Position Modify Offset Random", ("offset min", At(0f, 0f, 9f)), ("offset max", At(0f, 0f, 9f)));

        BornOf([offset, Fn("Position Within Box Random")]).Position[0].ShouldBe(Turned.At + new Vector3(0f, 0f, 9f));
    }

    /// <summary>
    /// `C_OP_WorldTraceConstraint::InitParams` (B1076): "collision group" by its name in any case, and none for a name it does not know
    /// (`particlesystemquery.cpp:551-572`). A wall the group's trace alone meets stops what flies at it.
    /// </summary>
    [TestCase("DEBRIS", true)]
    [TestCase("debris", true)]
    [TestCase("NONE", false)]
    [TestCase("nonsense", false)]
    public void Step_ACollisionOfAGroup_TracesAsThatGroup(string group, bool stopped)
    {
        ParticleFunction flying = Fn(
            "Position Within Sphere Random",
            ("speed_in_local_coordinate_system_min", At(900f, 0f, 0f)), ("speed_in_local_coordinate_system_max", At(900f, 0f, 0f)));
        ParticleSystem system = Declaring([flying], [Fn("Movement Basic")]) with
        {
            Constraints = [Fn("Collision via traces", ("collision group", new DmxValue(DmxAttributeType.Text, Text: group)))],
        };
        ParticleEffect effect = new(system, seed: Seed, query: new ParticleQuery
        {
            Trace = static (_, _, _) => new BspTrace(1f, -1, default, false),
            DebrisTrace = static (_, _, _) => new BspTrace(0f, -1, (0f, -1f, 0f), false),
        });

        for (int step = 0; step < 4; step++)
        {
            effect.Step(Turned, 0.05f);
        }

        (MathF.Abs(effect.Particles.Position[0].Y - Turned.At.Y) < 1f).ShouldBe(stopped);
    }

    private static ParticleStore BornOf(ParticleFunction[] initializers)
    {
        ParticleStore store = new() { Seed = Seed };
        store.Add(Vector3.Zero, 3f);
        ParticleSystems.Initialize(Declaring(initializers), store, 0, 1, static _ => (Turned, null), 0.05f, null);
        return store;
    }

    private static ParticleStore Born(ParticleFunction one, BirthSources? sources = null, Vector3 offset = default)
    {
        ParticleStore store = new() { Seed = Seed };

        store.Add(Turned.At + offset, 3f);
        ParticleSystems.Initialize(Declaring([one]), store, 0, 1, static _ => (Turned, null), 0.05f, null, sources: sources);

        return store;
    }

    private static ParticleEffect Stepped(
        IReadOnlyList<ParticleFunction>? initializers = null, IReadOnlyList<ParticleFunction>? operators = null, ParticleQuery? query = null)
    {
        ParticleEffect effect = new(Declaring(initializers, operators), seed: Seed, query: query);

        effect.Step(Turned, 0.05f);

        return effect;
    }

    /// <summary>
    /// `CParticleCollection::SkipToTime` (`particles.obj`) clears the first-frame flag, so an effect skipped as it is made has no initial
    /// particles; a burst more than two seconds past its start is owed nothing, and one less is owed all it was (B986).
    /// </summary>
    [TestCase(0f, 8, 0.05f)]
    [TestCase(1f, 5, 1.05f)]
    [TestCase(3f, 0, 3.05f)]
    public void SkipToTime_BeforeItsFirstFrame_HasNoFirstFrame(float to, int particles, float age)
    {
        ParticleEffect effect = new(new ParticleSystem(
            "test", [Fn("emit_instantaneously", ("num_to_emit", Of(5d)))], [], [], [], [], Stated(("initial_particles", Of(3d)))));

        effect.SkipToTime(to);
        effect.Step(ParticleControlPoint.Unset, 0.05f);

        effect.Particles.Count.ShouldBe(particles);
        effect.Particles.Age.ShouldBe(age, 1e-5f);
    }

    /// <summary>The longest life among a system's particles and its children's, a child not supplied left out.</summary>
    [Test]
    public void LongestParticle_AChildThatOutlivesItsParent_IsTheChilds()
    {
        static ParticleFunction[] Living(double seconds) => [Fn("Lifetime Random", ("lifetime_min", Of(0.2d)), ("lifetime_max", Of(seconds)))];
        ParticleSystem kid = Declaring(Living(27d), [Fn("Lifespan Decay")]);
        ParticleSystem parent = Declaring(Living(3d), [Fn("Lifespan Decay")]) with { Children = [new ParticleChild("kid", 0f)] };

        (ParticleEffect.LongestParticle(parent, new Dictionary<string, ParticleSystem>(StringComparer.Ordinal) { ["kid"] = kid }),
            ParticleEffect.LongestParticle(parent, null)).ShouldBe((27d, 3d));
    }

    /// <summary>A child is skipped to the time less its delay, and one that would still wait is left waiting.</summary>
    [TestCase(3f, 2f)]
    [TestCase(0.25f, -0.75f)]
    public void SkipToTime_AChildWithADelay_IsThatMuchBehind(float to, float age)
    {
        ParticleSystem kid = new("kid", [], [], [], [], [], Stated());
        ParticleEffect effect = new(
            new ParticleSystem("test", [], [], [], [], [new ParticleChild("kid", 1f)], Stated()),
            new Dictionary<string, ParticleSystem>(StringComparer.OrdinalIgnoreCase) { ["kid"] = kid });

        effect.SkipToTime(to);

        effect.Children[0].Particles.Age.ShouldBe(age, 1e-5f);
    }

    /// <summary>A system that makes one particle at once.</summary>
    private static ParticleSystem Declaring(IReadOnlyList<ParticleFunction>? initializers = null, IReadOnlyList<ParticleFunction>? operators = null) =>
        new("test", [Fn("emit_instantaneously", ("num_to_emit", Of(1d)))], initializers ?? [], operators ?? [], [], [], Stated());

    private static ParticleFunction Fn(string named, params (string Key, DmxValue Value)[] stated) => new(named, named, Stated(stated));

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
}
