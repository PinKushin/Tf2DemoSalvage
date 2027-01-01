using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// TF2's projectiles at creation (D283 step 6, group A). `C_TFBaseRocket::PostDataUpdate` and `C_TFBaseProjectile::PostDataUpdate`
/// clear the origin and rotation histories on `DATA_UPDATE_CREATED` and put back an origin one second behind by
/// `m_vInitialVelocity` and the current one, and the angles twice, both a second back (`tf_weaponbase_rocket.cpp:187-216`,
/// `tf_projectile_base.cpp:257-286`); `C_TFWeaponBaseGrenadeProj::OnDataChanged` does the origin half a render later
/// (`tf_weaponbase_grenadeproj.cpp:179-199`). `DrawModel` draws nothing for the first 0.2 s of a rocket
/// (`tf_weaponbase_rocket.cpp:237-244`), 0.1 s of a base projectile (`tf_projectile_base.cpp:292-299`), and 0.1 s of a pipebomb
/// from its `OnDataChanged` (`tf_weapon_grenade_pipebomb.cpp:246`, `:379-385`).
/// </summary>
public sealed class ClientEntityProjectileConformanceTests
{
    private const int Index = 40;
    private const float SimulationTime = 5f;
    private static readonly float[] Velocity = [300f, -60f, 12f];
    private static readonly float[] Position = [100f, 200f, 50f];
    private static readonly float[] Facing = [10f, 90f, 0f];

    /// <summary>
    /// A projectile the wire has just created: received, then <see cref="ClientEntityList.PostDataUpdate"/>. Every one is a
    /// `C_BaseAnimating` (`baseprojectile.h:35-39`).
    /// </summary>
    private static (ClientEntityList List, ClientEntity Entity) Created(ProjectileKind kind, float curtime = 10f)
    {
        ClientEntityList list = new(_ => true);
        ClientEntity entity = list.Create(Index, animating: true);
        entity.Projectile = kind;
        entity.ProjectileSpawnTime = kind is ProjectileKind.Rocket or ProjectileKind.BaseProjectile ? curtime : null;
        ClientEntityList.PreDataUpdate(entity, created: true);
        Position.CopyTo(entity.NetworkOrigin, 0);
        Facing.CopyTo(entity.NetworkAngles, 0);
        Velocity.CopyTo(entity.InitialVelocity, 0);
        entity.SimulationTime = SimulationTime;
        list.PostDataUpdate(entity, created: true, new ClientFrameClock(curtime, 0.1f, curtime));
        return (list, entity);
    }

    /// <summary>
    /// `m_bAnimatedEveryTick` and `m_bSimulatedEveryTick` are as sent, but for a player's second, which the client sets for the local one and clears for the
    /// rest (`c_baseplayer.cpp:845-851`, B861).
    /// </summary>
    [TestCase(false, 1, 1, 9, true, true)]
    [TestCase(false, 1, 0, 9, true, false)]
    [TestCase(false, 0, 1, Index, false, true)]
    [TestCase(true, 1, 1, 9, true, false)]
    [TestCase(true, 1, 0, Index, true, true)]
    public void Apply_WhatTheServerMovesEveryTick_IsAsSentButForAPlayersMoves(
        bool player, int animated, int simulated, int localPlayer, bool animatedHere, bool simulatedHere)
    {
        static DecodedProperty Flag(int index, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 1, 0), "DT_BaseEntity", null), PropertyValue.FromInt(value));

        ClientEntityList list = new(_ => false) { LocalPlayer = localPlayer };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => player);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity enter = new(
            Index, 1, 5, EntityUpdateType.Enter, [Flag(0, "m_bAnimatedEveryTick", animated), Flag(1, "m_bSimulatedEveryTick", simulated)]);
        table.Apply(enter);

        packets.Apply([enter], table, new ClientFrameClock(1f, 0.1f, 1f));

        ClientEntity entity = list.Get(Index)!;
        (entity.AnimatedEveryTick, entity.SimulatedEveryTick).ShouldBe((animatedHere, simulatedHere));
    }

    /// <summary>
    /// `GetInterpolationAmount( flags )` (`c_baseentity.cpp:5940-5960`, B861): in a locally recorded demo one tick for a variable whose kind the server
    /// moves every tick, and for every variable of what it moves and animates so; in any other demo the full amount always.
    /// </summary>
    [TestCase(true, false, true, ClientEntity.LatchSimulationVar, 0.015f)]
    [TestCase(true, false, true, ClientEntity.LatchAnimationVar, 0.1f)]
    [TestCase(true, true, false, ClientEntity.LatchAnimationVar, 0.015f)]
    [TestCase(true, true, false, ClientEntity.LatchSimulationVar, 0.1f)]
    [TestCase(true, true, true, 0, 0.015f)]
    [TestCase(true, true, false, 0, 0.1f)]
    [TestCase(false, true, true, ClientEntity.LatchSimulationVar, 0.1f)]
    public void InterpolationOf_AnEntityMovedEveryTick_IsOneTickInALocallyRecordedDemo(
        bool local, bool animated, bool simulated, int flags, float expected)
    {
        ClientEntityList list = new(_ => true) { LocallyRecorded = local, IntervalPerTick = 0.015f };
        ClientEntity entity = list.Create(Index, animating: true);
        (entity.AnimatedEveryTick, entity.SimulatedEveryTick) = (animated, simulated);

        list.InterpolationOf(entity, flags, 0.1f).ShouldBe(expected);
    }

    /// <summary>The same rocket a hundred units on, drawn a frame later: near its newest place in a locally recorded demo, near its first in any other.</summary>
    [TestCase(true, 200f)]
    [TestCase(false, 100f)]
    public void InterpolateServerEntities_ARocketInALocallyRecordedDemo_IsDrawnATickBehind(bool local, float x)
    {
        ClientEntityList list = new(_ => true) { LocallyRecorded = local, IntervalPerTick = 0.1f };
        ClientEntity entity = list.Create(Index, animating: true);
        entity.SimulatedEveryTick = true;

        foreach ((float at, float place, bool created) in new[] { (10f, 100f, true), (10.5f, 200f, false) })
        {
            ClientEntityList.PreDataUpdate(entity, created);
            entity.NetworkOrigin[0] = place;
            entity.SimulationTime = at;
            list.PostDataUpdate(entity, created, new ClientFrameClock(at, 0.5f, at));
        }

        list.InterpolateServerEntities(new ClientFrameClock(10.6f, 0.6f, 10.6f), interpolate: true, extrapolate: false);

        entity.Origin[0].ShouldBe(x, 0.5f);
    }

    private static float[] Behind() => [Position[0] - Velocity[0], Position[1] - Velocity[1], Position[2] - Velocity[2]];

    [TestCase(ProjectileKind.Rocket)]
    [TestCase(ProjectileKind.BaseProjectile)]
    public void PostDataUpdate_ACreatedRocketOrBaseProjectile_HoldsTheOriginASecondBackByItsInitialVelocity(ProjectileKind kind)
    {
        (_, ClientEntity entity) = Created(kind);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;

        (origin.Count, origin.ChangeTimeAt(0), origin.ChangeTimeAt(1)).ShouldBe((2, SimulationTime, SimulationTime - 1f));
        origin.ValuesAt(0).ToArray().ShouldBe(Position);
        origin.ValuesAt(1).ToArray().ShouldBe(Behind());
    }

    /// <summary>Both rotation samples are stamped a second back, the second by `flChangeTime - 1.0` (`:269`), as Valve wrote it.</summary>
    [TestCase(ProjectileKind.Rocket)]
    [TestCase(ProjectileKind.BaseProjectile)]
    public void PostDataUpdate_ACreatedRocketOrBaseProjectile_HoldsTheAnglesTwiceASecondBack(ProjectileKind kind)
    {
        (_, ClientEntity entity) = Created(kind);

        InterpolatedVar angles = entity.WatcherOf(entity.Angles)!;

        (angles.Count, angles.ChangeTimeAt(0), angles.ChangeTimeAt(1)).ShouldBe((2, SimulationTime - 1f, SimulationTime - 1f));
        angles.ValuesAt(0).ToArray().ShouldBe(Facing);
        angles.ValuesAt(1).ToArray().ShouldBe(Facing);
    }

    /// <summary>A grenade's `PostDataUpdate` is the base's: `ResetLatched` leaves three entries of the received origin.</summary>
    [Test]
    public void PostDataUpdate_ACreatedGrenade_LeavesTheResetUntilItsDataChangedEvent()
    {
        (_, ClientEntity entity) = Created(ProjectileKind.Grenade);

        entity.WatcherOf(entity.Origin)!.Count.ShouldBe(3);
    }

    [TestCase(ProjectileKind.Grenade)]
    [TestCase(ProjectileKind.Pipebomb)]
    public void ProcessOnDataChangedEvents_ACreatedGrenade_HoldsTheOriginASecondBackAndLeavesTheAngles(ProjectileKind kind)
    {
        (ClientEntityList list, ClientEntity entity) = Created(kind);

        list.ProcessOnDataChangedEvents(11f);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        (origin.Count, origin.ChangeTimeAt(0), origin.ChangeTimeAt(1)).ShouldBe((2, SimulationTime, SimulationTime - 1f));
        origin.ValuesAt(0).ToArray().ShouldBe(Position);
        origin.ValuesAt(1).ToArray().ShouldBe(Behind());
        entity.WatcherOf(entity.Angles)!.Count.ShouldBe(3);
    }

    /// <summary>
    /// A rocket's `OnDataChanged` reaches `C_BaseAnimating`'s with no override between (`tf_weaponbase_rocket.cpp:222-224`,
    /// `baseprojectile.h:35-39`), whose `ResetLatched` on creation (`c_baseanimating.cpp:5004-5006`) replaces the spawn
    /// history with three entries of the origin as drawn, at the frame's curtime (`interpolatedvar.h` `Reset`).
    /// </summary>
    [TestCase(ProjectileKind.Rocket)]
    [TestCase(ProjectileKind.BaseProjectile)]
    public void ProcessOnDataChangedEvents_ACreatedRocket_ResetsTheSpawnHistoryAtTheFrame(ProjectileKind kind)
    {
        (ClientEntityList list, ClientEntity entity) = Created(kind);

        list.ProcessOnDataChangedEvents(11f);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        (origin.Count, origin.ChangeTimeAt(0), origin.ChangeTimeAt(2)).ShouldBe((3, 11f, 11f));
        origin.ValuesAt(2).ToArray().ShouldBe(entity.Origin);
        entity.WatcherOf(entity.Angles)!.ChangeTimeAt(0).ShouldBe(11f);
    }

    /// <summary>
    /// `CreateTrails` runs in the creating `OnDataChanged`, after the frame's `InterpolateServerEntities`
    /// (`cdll_client_int.cpp:2156`, `:2194`), so the trail starts where the rocket is drawn, not where it was received (B1024).
    /// </summary>
    [Test]
    public void ProcessOnDataChangedEvents_ACreatedRocket_IsStampedWhereItIsDrawn()
    {
        (ClientEntityList list, ClientEntity entity) = Created(ProjectileKind.Rocket);
        entity.Origin[0] = Position[0] - 110f;

        list.ProcessOnDataChangedEvents(11f);

        entity.Created.ShouldBe((11f, Position[0] - 110f, Position[1], Position[2]));
    }

    /// <summary>A dropped ammo box (`C_TFAmmoPack::OnDataChanged`, `c_tf_ammo_pack.cpp:82-88`, B1089) holds its origin once, 0.15 seconds back, and its angles as the base left them.</summary>
    [Test]
    public void ProcessOnDataChangedEvents_ACreatedAmmoPack_HoldsItsOriginOnceAMomentBack()
    {
        (ClientEntityList list, ClientEntity entity) = Created(ProjectileKind.None);
        entity.ClassName = "CTFAmmoPack";

        list.ProcessOnDataChangedEvents(11f);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        (origin.Count, origin.ChangeTimeAt(0)).ShouldBe((1, SimulationTime - 0.15f));
        origin.ValuesAt(0).ToArray().ShouldBe(Position);
        entity.WatcherOf(entity.Angles)!.Count.ShouldBe(3);
    }

    /// <summary>`OnDataChanged( DATA_UPDATE_DATATABLE_CHANGED )` is not a creation: the history the packet latched stays.</summary>
    [TestCase(ProjectileKind.Grenade, "", 3)]
    [TestCase(ProjectileKind.None, "CTFAmmoPack", 2)]
    public void ProcessOnDataChangedEvents_OnlyChanged_KeepsItsHistory(ProjectileKind kind, string className, int held)
    {
        (ClientEntityList list, ClientEntity entity) = Created(kind);
        entity.ClassName = className;
        list.ProcessOnDataChangedEvents(11f);
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.SimulationTime = 6f;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(12f, 0.1f, 12f));

        list.ProcessOnDataChangedEvents(12f);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        (origin.Count, origin.ChangeTimeAt(0)).ShouldBe((held, 6f));
    }

    /// <summary>`GetLastChangeTime( LATCH_SIMULATION_VAR )` is curtime for an entity never sent a simulation time (`c_baseentity.cpp:5980-5986`).</summary>
    [Test]
    public void PostDataUpdate_ARocketWithNoSimulationTime_StampsItsHistoryAtCurtime()
    {
        ClientEntityList list = new(_ => true);
        ClientEntity entity = list.Create(Index);
        entity.Projectile = ProjectileKind.Rocket;
        ClientEntityList.PreDataUpdate(entity, created: true);

        list.PostDataUpdate(entity, created: true, new ClientFrameClock(10f, 0.1f, 10f));

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        (origin.ChangeTimeAt(0), origin.ChangeTimeAt(1)).ShouldBe((10f, 9f));
    }

    [TestCase(ProjectileKind.Rocket, 0.19f, true)]
    [TestCase(ProjectileKind.Rocket, 0.2f, false)]
    [TestCase(ProjectileKind.BaseProjectile, 0.09f, true)]
    [TestCase(ProjectileKind.BaseProjectile, 0.1f, false)]
    [TestCase(ProjectileKind.Grenade, 0f, false)]
    [TestCase(ProjectileKind.None, 0f, false)]
    public void HidesItsModel_ASpawnedProjectile_DrawsNothingUntilItsDelay(ProjectileKind kind, float sinceSpawn, bool hidden)
    {
        (_, ClientEntity entity) = Created(kind, curtime: 0f);

        entity.HidesItsModel(sinceSpawn).ShouldBe(hidden);
    }

    /// <summary>A pipebomb counts from `m_flCreationTime`, its `OnDataChanged`'s curtime, against the double `0.1`.</summary>
    [TestCase(0.09f, true)]
    [TestCase(0.1f, false)]
    public void HidesItsModel_APipebomb_CountsFromItsDataChangedEvent(float sinceEvent, bool hidden)
    {
        (ClientEntityList list, ClientEntity entity) = Created(ProjectileKind.Pipebomb, curtime: 0f);
        list.ProcessOnDataChangedEvents(0f);

        entity.HidesItsModel(sinceEvent).ShouldBe(hidden);
    }

    [Test]
    public void HidesItsModel_APipebombBeforeItsDataChangedEvent_IsNotYetHidden()
    {
        (_, ClientEntity entity) = Created(ProjectileKind.Pipebomb, curtime: 0f);

        entity.HidesItsModel(5f).ShouldBeFalse();
    }

    /// <summary>
    /// The receive takes `m_vInitialVelocity` from the family's own table, and `Spawn` runs inside `PreDataUpdate` on
    /// creation (`c_baseentity.cpp:2171-2173`) with the packet's curtime (`tf_weaponbase_rocket.cpp:144`).
    /// </summary>
    [Test]
    public void Apply_ARocketEnter_TakesItsKindInitialVelocityAndSpawnTime()
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, projectile: _ => ProjectileKind.Rocket);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedProperty velocity = new(
            0,
            new FlatProperty(new SendProperty(SendPropType.Vector, "m_vInitialVelocity", 0, string.Empty, 0f, 0f, 12, 0), "DT_TFBaseRocket", null),
            PropertyValue.FromVector(Velocity[0], Velocity[1], Velocity[2]));
        DecodedEntity enter = new(Index, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter, [velocity]);
        table.Apply(enter);

        packets.Apply([enter], table, new ClientFrameClock(7f, 0.1f, 7f));

        ClientEntity entity = list.Get(Index)!;
        (entity.Projectile, entity.ProjectileSpawnTime).ShouldBe((ProjectileKind.Rocket, 7f));
        entity.InitialVelocity.ShouldBe(Velocity);
    }
}
