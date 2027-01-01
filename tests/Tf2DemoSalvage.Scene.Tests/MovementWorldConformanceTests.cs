using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// What the POV recorder's movement trace meets besides the world: <c>CTFGameMovement::TracePlayerBBox</c>'s
/// <c>CTraceFilterObject</c> over <c>CTraceFilterSimple</c> (<c>tf_gamemovement.cpp:2223-2328</c>, <c>util_shared.cpp:241-314</c>)
/// with <c>COLLISION_GROUP_PLAYER_MOVEMENT</c> (8).
/// </summary>
/// <remarks>
/// <c>MASK_PLAYERSOLID</c> holds <c>CONTENTS_MONSTER</c>, <c>CONTENTS_WINDOW</c> and <c>CONTENTS_MOVEABLE</c>
/// (<c>bspflags.h:108</c>), so <c>StandardFilterRules</c> passes every entity; what decides is the entity's
/// <c>ShouldCollide</c> and <c>CTFGameRules::ShouldCollide</c> (<c>tf_gamerules.cpp:18000</c>, falling to
/// <c>gamerules.cpp:676</c>). Collision groups count from <c>const.h:398</c>: DEBRIS 1, PLAYER 5, PLAYER_MOVEMENT 8,
/// PASSABLE_DOOR 15, PUSHAWAY 17; TF's from <c>tf_shareddefs.h:1317</c>: OBJECT 21, RESPAWNROOMS 25.
/// </remarks>
public sealed class MovementWorldConformanceTests
{
    private const int RedPlayerMask = MovementWorld.MaskPlayerSolid | MovementWorld.ContentsBlueTeam;
    private const int RoundRunning = 4;

    /// <param name="solidType">`SOLID_BSP`, or `SOLID_VPHYSICS` as every door of a real match is.</param>
    [TestCase(1)]
    [TestCase(6)]
    public void ShouldCollide_ASolidDoor_Blocks(int solidType) =>
        MovementWorld.ShouldCollide("CBaseDoor", Bsp() with { SolidType = solidType }, team: 0, RoundRunning, RedPlayerMask).ShouldBeTrue();

    [Test]
    public void ShouldCollide_ADoorFlaggedNotSolid_DoesNotBlock()
    {
        // FSOLID_NOT_SOLID (4, const.h:252) takes an entity out of the solid partition the trace enumerates.
        MovementWorld.ShouldCollide("CBaseDoor", Bsp() with { SolidFlags = 4 }, 0, RoundRunning, RedPlayerMask).ShouldBeFalse();
    }

    [Test]
    public void ShouldCollide_ABrushWithNoSolidType_DoesNotBlock() =>
        MovementWorld.ShouldCollide("CBaseEntity", Bsp() with { SolidType = 0 }, 0, RoundRunning, RedPlayerMask).ShouldBeFalse();

    [Test]
    public void ShouldCollide_ADebrisBrush_DoesNotBlock()
    {
        // CBaseEntity::ShouldCollide (baseentity_shared.cpp:621): DEBRIS needs CONTENTS_DEBRIS in the mask, and
        // MASK_PLAYERSOLID has none.
        MovementWorld.ShouldCollide("CBaseEntity", Bsp() with { CollisionGroup = 1 }, 0, RoundRunning, RedPlayerMask).ShouldBeFalse();
    }

    [Test]
    public void ShouldCollide_APushawayBrush_DoesNotBlock()
    {
        // gamerules.cpp:685: PLAYER_MOVEMENT against PUSHAWAY is refused.
        MovementWorld.ShouldCollide("CBaseEntity", Bsp() with { CollisionGroup = 17 }, 0, RoundRunning, RedPlayerMask).ShouldBeFalse();
    }

    [Test]
    public void ShouldCollide_APassableDoor_StillBlocksPlayerMovement()
    {
        // gamerules.cpp:710 refuses PASSABLE_DOOR to COLLISION_GROUP_PLAYER alone; PLAYER_MOVEMENT falls through to true.
        MovementWorld.ShouldCollide("CBaseDoor", Bsp() with { CollisionGroup = 15 }, 0, RoundRunning, RedPlayerMask).ShouldBeTrue();
    }

    [Test]
    public void ShouldCollide_TheEnemysRespawnWall_Blocks()
    {
        // C_FuncRespawnRoomVisualizer::ShouldCollide (c_func_respawnroom.cpp:69-97): a BLU wall stops a mask carrying
        // CONTENTS_BLUETEAM, which is a RED player's (tf_gamemovement.cpp:273-275).
        MovementWorld.ShouldCollide("CFuncRespawnRoomVisualizer", Bsp() with { CollisionGroup = 25 }, team: 3, RoundRunning, RedPlayerMask)
            .ShouldBeTrue();
    }

    [Test]
    public void ShouldCollide_HisOwnTeamsRespawnWall_DoesNotBlock() =>
        MovementWorld.ShouldCollide("CFuncRespawnRoomVisualizer", Bsp() with { CollisionGroup = 25 }, team: 2, RoundRunning, RedPlayerMask)
            .ShouldBeFalse();

    [Test]
    public void ShouldCollide_TheEnemysRespawnWallWhilePassingThroughEnemies_DoesNotBlock()
    {
        // m_isPassingThroughEnemies drops the team contents from the mask (:269), and the wall asks for exactly that bit.
        MovementWorld.ShouldCollide("CFuncRespawnRoomVisualizer", Bsp(), team: 3, RoundRunning, MovementWorld.MaskPlayerSolid)
            .ShouldBeFalse();
    }

    [Test]
    public void ShouldCollide_TheEnemysRespawnWallOnATeamWin_DoesNotBlock()
    {
        // :72: GR_STATE_TEAM_WIN (5) opens every respawn room.
        MovementWorld.ShouldCollide("CFuncRespawnRoomVisualizer", Bsp(), team: 3, roundState: 5, RedPlayerMask).ShouldBeFalse();
    }

    [Test]
    public void ShouldCollide_AnUnassignedRespawnWall_DoesNotBlock() =>
        MovementWorld.ShouldCollide("CFuncRespawnRoomVisualizer", Bsp(), team: 0, RoundRunning, RedPlayerMask).ShouldBeFalse();

    [Test]
    public void ShouldCollide_TheEnemysForceField_Blocks()
    {
        // C_FuncForceField::ShouldCollide (c_func_forcefield.cpp:45-73) is the same rule.
        MovementWorld.ShouldCollide("CFuncForceField", Bsp(), team: 3, RoundRunning, RedPlayerMask).ShouldBeTrue();
        MovementWorld.ShouldCollide("CFuncForceField", Bsp(), team: 2, RoundRunning, RedPlayerMask).ShouldBeFalse();
    }

    [Test]
    public void Sweep_FromInsideABoxStayingInside_IsAllSolid()
    {
        // CM_ClipBoxToBrush: never out at either end is allsolid, fraction 0, and the entity is the trace's.
        MovementBox box = new(new Vector3(-10f), new Vector3(10f), 40, 0);

        BspTrace trace = MovementWorld.Sweep(Vector3.Zero, new Vector3(1f, 0f, 0f), Vector3.Zero, Vector3.Zero, box).ShouldNotBeNull();

        trace.AllSolid.ShouldBeTrue();
        trace.StartSolid.ShouldBeTrue();
        trace.Fraction.ShouldBe(0f);
        trace.BrushEntity.ShouldBe(40);
    }

    [Test]
    public void Sweep_FromInsideABoxLeavingIt_StartsSolidAtZeroWithTheConventionalPlane()
    {
        // IntersectRayWithBox (collisionutils.cpp:1240-1250): in at the start and out at the end is startsolid with
        // fraction 0, plane normal (1, 0, 0) and plane.dist startpos[0]. Leave (−9 + ε) / −49 is inside (0, 1): not allsolid.
        MovementBox box = new(new Vector3(-10f), new Vector3(10f), 40, 0);

        BspTrace trace = MovementWorld.Sweep(new Vector3(1f, 0f, 0f), new Vector3(50f, 0f, 0f), Vector3.Zero, Vector3.Zero, box).ShouldNotBeNull();

        trace.AllSolid.ShouldBeFalse();
        trace.StartSolid.ShouldBeTrue();
        trace.Fraction.ShouldBe(0f);
        trace.Normal.ShouldBe((1f, 0f, 0f));
        trace.Distance.ShouldBe(1f);
        trace.BrushEntity.ShouldBe(40);
    }

    [Test]
    public void Sweep_FromInsideWithinTheEpsilonOfAFaceAndLeaving_IsAllSolid()
    {
        // d1 = −0.01 on +x, d2 = 9.99: leave (−0.01 + ε) / −10 is below 0, and `t2 <= 0` is allsolid (:1242).
        BspTrace trace = MovementWorld.Sweep(new Vector3(9.99f, 0f, 0f), new Vector3(20f, 0f, 0f), Vector3.Zero, Vector3.Zero, Cube())
            .ShouldNotBeNull();

        trace.StartSolid.ShouldBeTrue();
        trace.AllSolid.ShouldBeTrue();
        trace.Fraction.ShouldBe(0f);
    }

    [Test]
    public void Sweep_AStepShorterThanTheGapIntoABox_IsKeptAtZero()
    {
        // d1 = 0.01, d2 = −0.005 on −x: f = max(0.01 − ε, 0) / 0.015 = 0 (:1178-1183), and `t1 >= 0` keeps it (:1201).
        BspTrace trace = MovementWorld.Sweep(new Vector3(-10.01f, 0f, 0f), new Vector3(-9.995f, 0f, 0f), Vector3.Zero, Vector3.Zero, Cube())
            .ShouldNotBeNull();

        trace.Fraction.ShouldBe(0f);
        trace.Normal.ShouldBe((-1f, 0f, 0f));
        trace.StartSolid.ShouldBeFalse();
    }

    [Test]
    public void Sweep_TwoFacesInsideTheEpsilonAtACorner_KeepsTheFirstInSourcesFaceOrder()
    {
        // Faces in IntersectRayWithBox's order: −x, −y, −z, then +x, +y, +z (:1144-1155). +x is 0.02 off and −y 0.01; both
        // clamp to 0 and the first, −y, is kept. The raw entries (−0.01125 for +x, −0.02125 for −y) would answer +x.
        BspTrace trace = MovementWorld.Sweep(new Vector3(10.02f, -10.01f, 0f), new Vector3(9.02f, -9.01f, 0f), Vector3.Zero, Vector3.Zero, Cube())
            .ShouldNotBeNull();

        trace.Fraction.ShouldBe(0f);
        trace.Normal.ShouldBe((0f, -1f, 0f));
    }

    [Test]
    public void Sweep_EnteredAtZeroButLeftAtOrBeforeZero_Misses()
    {
        // +x entered at 0 (d1 = 0.01); +y left at (−0.02 + ε) / −1 = −0.01125. `t1 < t2` on the clamped t1 fails.
        MovementWorld.Sweep(new Vector3(10.01f, 9.98f, 0f), new Vector3(9.01f, 10.98f, 0f), Vector3.Zero, Vector3.Zero, Cube())
            .ShouldBeNull();
    }

    [Test]
    public void Sweep_EndingExactlyOnAFacePlane_EntersAnEpsilonShort()
    {
        // d1 = 1, d2 = 0: the early return is `d1 > 0 && d2 > 0` (:1158), so it crosses at (1 − ε) / 1.
        MovementWorld.Sweep(new Vector3(-11f, 0f, 0f), new Vector3(-10f, 0f, 0f), Vector3.Zero, Vector3.Zero, Cube())
            .ShouldNotBeNull().Fraction.ShouldBe(1f - 0.03125f);
    }

    /// <summary>The box ±10 on every axis, entity 40.</summary>
    private static MovementBox Cube() => new(new Vector3(-10f), new Vector3(10f), 40, 0);

    [Test]
    public void Sweep_IntoABox_StopsAnEpsilonShortOfIt()
    {
        // (start distance − DIST_EPSILON) / travel: (40 − 0.03125) / 60.
        MovementBox box = new(new Vector3(40f, -10f, -10f), new Vector3(60f, 10f, 10f), 40, 0);

        BspTrace trace = MovementWorld.Sweep(Vector3.Zero, new Vector3(60f, 0f, 0f), Vector3.Zero, Vector3.Zero, box).ShouldNotBeNull();

        trace.Fraction.ShouldBe((40f - 0.03125f) / 60f, 1e-6f);
        trace.Normal.ShouldBe((-1f, 0f, 0f));
        trace.BrushEntity.ShouldBe(40);
    }

    [Test]
    public void Nearer_ABoxHeStartsInBehindAClearWorld_NamesTheBoxAndStartsSolid()
    {
        // What CheckStuck reads (tf_gamemovement.cpp:1399): startsolid, and the entity it is in.
        BspTrace world = new(1f, -1, default, AllSolid: false);
        BspTrace box = new(1f, -1, default, AllSolid: false, BrushEntity: 5, StartSolid: true);

        BspTrace merged = MapLevel.Nearer(world, box);

        merged.StartSolid.ShouldBeTrue();
        merged.BrushEntity.ShouldBe(5);
        merged.Fraction.ShouldBe(1f);
    }

    [Test]
    public void Nearer_TwoHits_KeepsTheNearerOne()
    {
        BspTrace far = new(0.5f, -1, (0f, 0f, 1f), AllSolid: false);
        BspTrace near = new(0.25f, -1, (-1f, 0f, 0f), AllSolid: false, BrushEntity: 40);

        MapLevel.Nearer(far, near).ShouldBe(near);
        MapLevel.Nearer(near, far).ShouldBe(near);
    }

    /// <summary>
    /// The host's world (D283 group G) is its client entities as they stand, at their current origin (its network origin
    /// is set elsewhere and never met): a red recorder's box swept along x through
    /// entity 50, 100 units ahead, meets an alive enemy, a standing sentry and a solid door brush (`*1`, the slab of
    /// <see cref="RotatedBrushTraceConformanceTests.Level"/>), and nothing for a teammate, a dead or dormant enemy (out of
    /// the partition), a blueprint being placed (`FSOLID_NOT_SOLID`, `tf_obj.cpp:881`) or a dormant door. A building is
    /// met whatever its team: `CTraceFilterObject` hits his own (`tf_gamemovement.cpp:2234-2255`).
    /// </summary>
    /// <param name="what">The entity at 50.</param>
    /// <param name="hit">The entity the trace names; -1 for the world's clear trace.</param>
    [TestCase("enemy", 50)]
    [TestCase("mate", -1)]
    [TestCase("dead", -1)]
    [TestCase("dormant enemy", -1)]
    [TestCase("sentry", 50)]
    [TestCase("own sentry", 50)]
    [TestCase("blueprint", -1)]
    [TestCase("door", 50)]
    [TestCase("dormant door", -1)]
    [TestCase("carried door", 50)]
    public void At_TheHostsEntities_AreWhatTheTraceMeets(string what, int hit)
    {
        System.ArgumentNullException.ThrowIfNull(what);
        MapLevel level = RotatedBrushTraceConformanceTests.Level() with
        {
            BrushModels = [new BspModel(default, default, default, 0, 0, 0), new BspModel(default, default, default, 1, 0, 0)],
        };
        ClientEntityList list = new(_ => false);
        ClientEntity entity = list.Create(50);

        // Carried by a train that stands 60 along: its own place is what is left, and the slab is turned with it to face the same way.
        if (what == "carried door")
        {
            ClientEntity train = list.Create(51);
            train.Origin[0] = 60f;
            train.Angles[1] = 180f;
            entity.MoveParent = train;
        }

        entity.IsDormant = what.StartsWith("dormant", System.StringComparison.Ordinal);
        entity.Origin[0] = what == "carried door" ? -40f : 100f;

        // Where the last packet put it, far off: the trace meets the entity where it stands now, not where it was sent.
        entity.NetworkOrigin[0] = 1000f;

        if (what.EndsWith("door", System.StringComparison.Ordinal))
        {
            entity.ClassName = "CBaseDoor";
            entity.ModelPath = "*1";
            entity.Collision = Bsp();
        }
        else if (what is "sentry" or "own sentry" or "blueprint")
        {
            entity.ClassName = "CObjectSentrygun";
            entity.Team = what == "own sentry" ? 2 : 3;
            entity.Collision = new SceneCollision(SolidType: 2, SolidFlags: what == "blueprint" ? 4 : 0, CollisionGroup: 21)
            {
                Mins = (-20f, -20f, 0f),
                Maxs = (20f, 20f, 66f),
            };
        }
        else
        {
            entity.IsPlayer = true;
            entity.Team = what == "mate" ? 2 : 3;
            entity.LifeState = what == "dead" ? 2 : 0;
        }

        MovementWorld world = MovementWorld.At(list, level, new RecorderInputs { EntityIndex = 1, Team = 2 });

        world.Trace(new Vector3(0f, 0f, 10f), new Vector3(200f, 0f, 10f), new Vector3(-24f, -24f, 0f), new Vector3(24f, 24f, 82f), RedPlayerMask)
            .ShouldNotBeNull().BrushEntity.ShouldBe(hit);
    }

    /// <summary>
    /// What a kart stands on (`tf_playeranimstate.cpp:447-453`, B899): a line from the driver's origin to 64 below it. The slab
    /// <see cref="RotatedBrushTraceConformanceTests.Level"/> makes, 4 to either side of its own x, is pitched 60 degrees up, so
    /// its face is (0.5, 0, 0.866) and lies 4.6 over the origin: met from 40 up, and not from 80. Another player under him stops
    /// nothing, as the mask holds no team's contents, and neither does he himself.
    /// </summary>
    [TestCase(40f, true)]
    [TestCase(80f, false)]
    public void GroundUnder_ARampBelowAKart_IsItsNormalWithin64(float height, bool met)
    {
        MapLevel level = RotatedBrushTraceConformanceTests.Level() with
        {
            BrushModels = [new BspModel(default, default, default, 0, 0, 0), new BspModel(default, default, default, 1, 0, 0)],
        };
        ClientEntityList list = new(_ => false);
        ClientEntity ramp = list.Create(50);
        ramp.ClassName = "CBaseDoor";
        ramp.ModelPath = "*1";
        ramp.Collision = Bsp();
        ramp.Angles[0] = -60f;
        ClientEntity kart = list.Create(1);
        kart.IsPlayer = true;
        kart.Team = 2;
        kart.Origin[2] = height;
        ClientEntity under = list.Create(2);
        under.IsPlayer = true;
        under.Team = 3;
        under.Origin[2] = height - 90f;
        (ramp.IsDormant, kart.IsDormant, under.IsDormant) = (false, false, false);

        // Asked with the other player, as one world answers for every kart.
        Vector3? normal = MovementWorld.GroundUnder(list, level, under)(kart);

        if (!met)
        {
            normal.ShouldBeNull();
            return;
        }

        Vector3.Distance(normal.ShouldNotBeNull(), new Vector3(0.5f, 0f, 0.8660254f)).ShouldBeLessThan(0.0001f);
    }

    /// <summary>
    /// What stops a blueprint (`baseobject_shared.cpp:576`, :698; B1370): where it fits, every living player and every building; what it is set down on,
    /// neither. The controls: a dead player, and nobody.
    /// </summary>
    [TestCase("nobody", false)]
    [TestCase("builder", true)]
    [TestCase("mate", true)]
    [TestCase("enemy", true)]
    [TestCase("dead", false)]
    [TestCase("building", true)]
    public void UnderBlueprint_WhoeverStandsThere_StopsItButIsNoGround(string what, bool stops)
    {
        ClientEntityList list = new(_ => false);
        ClientEntity builder = list.Create(1);
        (builder.IsPlayer, builder.Team, builder.Origin[0], builder.IsDormant) = (true, 2, what == "builder" ? 500f : 900f, false);

        if (what is not ("nobody" or "builder"))
        {
            ClientEntity other = list.Create(40);
            (other.Origin[0], other.IsDormant) = (500f, false);

            if (what == "building")
            {
                other.ClassName = "CObjectDispenser";
                other.Collision = new SceneCollision(SolidType: 2, SolidFlags: 0, CollisionGroup: 21) { Mins = (-20f, -20f, 0f), Maxs = (20f, 20f, 66f) };
            }
            else
            {
                (other.IsPlayer, other.Team, other.LifeState) = (true, what == "mate" ? 2 : 3, what == "dead" ? 2 : 0);
            }
        }

        BlueprintTrace trace = MovementWorld.UnderBlueprint(list, RotatedBrushTraceConformanceTests.Level(), builder);
        Vector3 at = new(500f, 0f, 10f), half = new(20f, 20f, 0f);

        trace(at, at, -half, half, true).StartSolid.ShouldBe(stops);
        trace(at with { Z = 200f }, at with { Z = 20f }, -half, half, false).Fraction.ShouldBe(1f);
    }

    /// <summary>A brush is ground for a blueprint and keeps it from fitting: the ramp of <see cref="GroundUnder_ARampBelowAKart_IsItsNormalWithin64"/>, 4.6 over the origin.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void UnderBlueprint_ABrush_StopsEitherTrace(bool others)
    {
        MapLevel level = RotatedBrushTraceConformanceTests.Level() with
        {
            BrushModels = [new BspModel(default, default, default, 0, 0, 0), new BspModel(default, default, default, 1, 0, 0)],
        };
        ClientEntityList list = new(_ => false);
        ClientEntity ramp = list.Create(50);
        (ramp.ClassName, ramp.ModelPath, ramp.Collision, ramp.Angles[0]) = ("CBaseDoor", "*1", Bsp(), -60f);
        ClientEntity builder = list.Create(1);
        (builder.IsPlayer, builder.Team, builder.Origin[0]) = (true, 2, 900f);
        (ramp.IsDormant, builder.IsDormant) = (false, false);

        BlueprintHit met = MovementWorld.UnderBlueprint(list, level, builder)(new Vector3(0f, 0f, 40f), new Vector3(0f, 0f, -24f), Vector3.Zero, Vector3.Zero, others);

        met.NormalZ.ShouldBe(0.866f, 0.001f);
        (40f - (64f * met.Fraction)).ShouldBe(4.62f, 0.1f);
    }

    private static SceneCollision Bsp() => new(SolidType: 1, SolidFlags: 0, CollisionGroup: 0);
}

/// <summary>What prediction restores from the recorder's last networked state (<c>CPrediction::_Update</c>).</summary>
public sealed class RecorderPredictionRestoreTests
{
    [Test]
    public void Restore_TheDtLocalDuckState_IsWhatTheMovementStartsFrom()
    {
        // DT_Local (playerlocaldata.cpp:30-35, :49, :59) and DT_LocalPlayerExclusive (c_baseplayer.cpp:236, :246) are what
        // prediction restores before re-running the commands; FL_DUCKING stays the flag's.
        RecorderInputs recorder = new()
        {
            EntityIndex = 1,
            X = 10f,
            Y = 20f,
            Z = 30f,
            Team = 3,
            PlayerClass = 1,
            IsAlive = true,
            Flags = 1 | 2,
            MaxSpeed = 400f,
            Movement = new SceneLocalMovement
            {
                Ducked = true,
                Ducking = false,
                InDuckJump = true,
                DuckTime = 812.5f,
                DuckJumpTime = 3.5f,
                JumpTime = 7.5f,
                FallVelocity = 120.25f,
                AllowAutoMovement = false,
                BaseVelocity = (1f, 2f, 3f),
                AirDash = 1,
                AirDucked = 2,
                DuckTimer = 55.5f,
                TickBase = 4000,
            },
        };

        PredictedPlayer player = RecorderPrediction.Restore(recorder, intervalPerTick: 0.015f, packetTick: 3000);

        player.Ducked.ShouldBeTrue();
        player.Ducking.ShouldBeFalse();
        player.InDuckJump.ShouldBeTrue();
        player.FlDucking.ShouldBeTrue();
        player.DuckTime.ShouldBe(812.5f);
        player.DuckJumpTime.ShouldBe(3.5f);
        player.JumpTime.ShouldBe(7.5f);
        player.FallVelocity.ShouldBe(120.25f);
        player.AllowAutoMovement.ShouldBeFalse();
        player.BaseVelocity.ShouldBe(new Vector3(1f, 2f, 3f));
        player.AirDash.ShouldBe(1);
        player.AirDucked.ShouldBe(2);
        player.DuckTimer.ShouldBe(55.5f);
        player.CurTime.ShouldBe(4000 * 0.015f);
        player.Team.ShouldBe(3);
        player.EntityIndex.ShouldBe(1);
    }

    [Test]
    public void Restore_WithNoDtLocal_DucksFromTheFlagAndTimesFromThePacket()
    {
        // The control: a demo without DT_Local keeps the flag-only start, and curtime falls back to the packet's tick.
        RecorderInputs recorder = new() { EntityIndex = 1, Team = 2, PlayerClass = 1, IsAlive = true, Flags = 2, MaxSpeed = 400f };

        PredictedPlayer player = RecorderPrediction.Restore(recorder, intervalPerTick: 0.015f, packetTick: 3000);

        player.Ducked.ShouldBeTrue();
        player.FlDucking.ShouldBeTrue();
        player.DuckTime.ShouldBe(0f);
        player.AllowAutoMovement.ShouldBeTrue();
        player.CurTime.ShouldBe(3000 * 0.015f);
    }
}
