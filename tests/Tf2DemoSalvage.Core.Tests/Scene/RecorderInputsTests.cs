using System;
using System.Linq;
using System.Reflection;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The record of the recorder's networked state prediction reads (D283 group G): every member arrives from the timeline's
/// player, by reflection, so a member added and not copied, or copied from the wrong field, fails here.
/// </summary>
public sealed class RecorderInputsTests
{
    [Test]
    public void From_APlayerWithEveryMemberSet_CarriesEachUnderItsName()
    {
        SceneItem weapon = new(30, "CTFMinigun", 15, new EconAttributeWire([], [], false), IsWeapon: true);
        ScenePlayer player = new(
            7, 1f, 2f, 3f, Team: 3, Health: 300, PlayerClass: 6, Flags: 5, Conditions: new PlayerConditions(1, 2, 3, 4, 5),
            DisguiseTeam: 2, WaterLevel: 1, ActiveWeapon: 30, WeaponClass: "CTFMinigun", MaxSpeed: 230f)
        {
            Velocity = (4f, 5f, 6f),
            PlayerState = 2,
            Gravity = 0.5f,
            HypeMeter = 41.5f,
            Items = [weapon],
            OwnAttributes = [new EconAttributeValue(107, 1)],
            Movement = new SceneLocalMovement { Ducked = true, TickBase = 4000 },
            ViewOffsetZ = 68f,
            StunIndex = 0,
            StunFlags = 1,
            MovementStunAmount = 60,
            MovementStunTime = 2.5f,
            MovementStunParity = 3,
            HasTheFlag = true,
            AllowMoveDuringTaunt = true,
            ActiveTauntSlot = -1,
            TauntItemDefIndex = 1157,
            CurrentTauntMoveSpeed = 120f,
            VehicleReverseTime = 9f,
            GrapplingHookTarget = 12,
        };

        RecorderInputs inputs = RecorderInputs.From(player);

        foreach (PropertyInfo member in typeof(RecorderInputs).GetProperties().Where(member => member.Name != "EqualityContract"))
        {
            object? value = member.GetValue(inputs);
            object? unset = member.PropertyType.IsValueType && Nullable.GetUnderlyingType(member.PropertyType) is null
                ? Activator.CreateInstance(member.PropertyType)
                : null;

            value.ShouldNotBe(unset, $"{member.Name} is unset: the test gives every member a value");
            value.ShouldBe(typeof(ScenePlayer).GetProperty(member.Name)!.GetValue(player), member.Name);
        }

        inputs.ActiveWeaponItem().ShouldBeSameAs(weapon);
    }

    private const int Recorder = 1;
    private const int Minigun = 70;
    private const int Flag = 71;
    private const int Hooked = 72;
    private const int Serial = 5;

    private static DecodedProperty Int(int index, string table, string name, int value) =>
        new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));

    private static DecodedProperty Float(int index, string table, string name, float value) =>
        new(index, new FlatProperty(new SendProperty(SendPropType.Float, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromFloat(value));

    private static int Handle(int index) => index | (Serial << 11);

    /// <summary>
    /// The host's form (D283 group G step 3): what the recorder's client entity received, as the engine's prediction reads its
    /// own `C_TFPlayer` — the active weapon's and the held item's classes through their handles, `IsAlive()` from
    /// `m_lifeState` (`LIFE_ALIVE` 0), `HasTheFlag()` from `m_hItem` naming a `CCaptureFlag` (`tf_player_shared.cpp:11223-11239`).
    /// Every member but three has a value the packet put there, so one not carried, or carried from the wrong field, fails:
    /// `IsAlive` is the unsent life state's default (the control below sends a dead one), his own attributes are set
    /// directly, and his items are handed in, the timeline's until step 4 moves the provider list to the host. His drawn
    /// origin is moved off the network origin, so reading the wrong one fails.
    /// </summary>
    [Test]
    public void From_AClientEntityWithEveryInputReceived_CarriesEachUnderItsName()
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Recorder };
        ClientEntityPackets packets = new(list, _ => false, player: state => state.EntityIndex == Recorder);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, "CTFPlayer");
        table.SetClassName(2, "CTFMinigun");
        table.SetClassName(3, "CCaptureFlag");
        DecodedEntity[] entities =
        [
            new(Recorder, 1, Serial, EntityUpdateType.Enter,
            [
                new DecodedProperty(0, new FlatProperty(new SendProperty(SendPropType.Vector, "m_vecOrigin", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null), PropertyValue.FromVector(1f, 2f, 3f)),
                Float(1, "DT_LocalPlayerExclusive", "m_vecVelocity[0]", 4f),
                Float(2, "DT_LocalPlayerExclusive", "m_vecVelocity[1]", 5f),
                Float(3, "DT_LocalPlayerExclusive", "m_vecVelocity[2]", 6f),
                Int(4, "DT_BasePlayer", "m_fFlags", 5),
                Float(5, "DT_BasePlayer", "m_flMaxspeed", 230f),
                Int(6, "DT_TFPlayerClassShared", "m_iClass", 6),
                Int(7, "DT_TFPlayerShared", "m_nPlayerCond", 1),
                Int(8, "DT_TFPlayerShared", "m_nPlayerState", 2),
                Int(9, "DT_TFPlayer", "m_nWaterLevel", 1),
                Int(10, "DT_BaseEntity", "m_iTeamNum", 3),
                Int(11, "DT_TFPlayerShared", "m_nDisguiseTeam", 2),
                Float(12, "DT_BaseEntity", "m_flGravity", 0.5f),
                Float(13, "DT_TFPlayerShared", "m_flHypeMeter", 41.5f),
                Int(14, "DT_BaseCombatCharacter", "m_hActiveWeapon", Handle(Minigun)),
                Float(15, "DT_Local", "m_flDucktime", 200f),
                Float(16, "DT_LocalPlayerExclusive", "m_vecViewOffset[2]", 68f),
                Int(17, "DT_TFPlayerShared", "m_iStunIndex", 0),
                Int(18, "DT_TFPlayerShared", "m_iStunFlags", 1),
                Int(19, "DT_TFPlayerShared", "m_iMovementStunAmount", 60),
                Float(20, "DT_TFPlayerShared", "m_flMovementStunTime", 2.5f),
                Int(21, "DT_TFPlayerShared", "m_iMovementStunParity", 3),
                Int(22, "DT_TFPlayer", "m_hItem", Handle(Flag)),
                Int(23, "DT_TFPlayer", "m_bAllowMoveDuringTaunt", 1),
                Int(24, "DT_TFPlayer", "m_nActiveTauntSlot", -1),
                Int(25, "DT_TFPlayer", "m_iTauntItemDefIndex", 1157),
                Float(26, "DT_TFPlayer", "m_flCurrentTauntMoveSpeed", 120f),
                Float(27, "DT_TFPlayer", "m_flVehicleReverseTime", 9f),
                Int(28, "DT_TFPlayer", "m_hGrapplingHookTarget", Handle(Hooked)),
            ]),
            new(Minigun, 2, Serial, EntityUpdateType.Enter, []),
            new(Flag, 3, Serial, EntityUpdateType.Enter, []),
            new(Hooked, 1, Serial, EntityUpdateType.Enter, []),
        ];
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, new ClientFrameClock(1f, 0.1f, 1f));
        ClientEntity recorder = list.Get(Recorder)!;

        // His own list's receive is `ReceiveOwnAttributes`' own test; here it is only carried.
        recorder.OwnAttributes = [new EconAttributeValue(107, 1)];
        recorder.Origin[0] = recorder.Origin[1] = recorder.Origin[2] = 99f;
        SceneItem weapon = new(Minigun, "CTFMinigun", 15, new EconAttributeWire([], [], false), IsWeapon: true);
        SceneItem[] items = [weapon];

        RecorderInputs inputs = RecorderInputs.From(recorder, list, items);

        RecorderInputs expected = new()
        {
            EntityIndex = Recorder,
            X = 1f,
            Y = 2f,
            Z = 3f,
            Velocity = (4f, 5f, 6f),
            Flags = 5,
            MaxSpeed = 230f,
            IsAlive = true,
            PlayerClass = 6,
            Conditions = new PlayerConditions(1, 0, 0, 0, 0),
            PlayerState = 2,
            WaterLevel = 1,
            Team = 3,
            DisguiseTeam = 2,
            Gravity = 0.5f,
            HypeMeter = 41.5f,
            ActiveWeapon = Minigun,
            WeaponClass = "CTFMinigun",
            Items = items,
            OwnAttributes = recorder.OwnAttributes,
            Movement = recorder.Movement,
            ViewOffsetZ = 68f,
            StunIndex = 0,
            StunFlags = 1,
            MovementStunAmount = 60,
            MovementStunTime = 2.5f,
            MovementStunParity = 3,
            HasTheFlag = true,
            AllowMoveDuringTaunt = true,
            ActiveTauntSlot = -1,
            TauntItemDefIndex = 1157,
            CurrentTauntMoveSpeed = 120f,
            VehicleReverseTime = 9f,
            GrapplingHookTarget = Hooked,
        };
        recorder.Movement.ShouldNotBeNull().DuckTime.ShouldBe(200f);
        foreach (PropertyInfo member in typeof(RecorderInputs).GetProperties().Where(member => member.Name != "EqualityContract"))
        {
            object? value = member.GetValue(inputs);
            object? unset = member.PropertyType.IsValueType && Nullable.GetUnderlyingType(member.PropertyType) is null
                ? Activator.CreateInstance(member.PropertyType)
                : null;

            value.ShouldNotBe(unset, $"{member.Name} is unset: the test gives every member a value");
            value.ShouldBe(member.GetValue(expected), member.Name);
        }

        inputs.ActiveWeaponItem().ShouldBeSameAs(weapon);
    }

    /// <summary>
    /// The control for <see cref="From_AClientEntityWithEveryInputReceived_CarriesEachUnderItsName"/>'s two class reads and
    /// its life state: `m_hItem` naming anything but a `CCaptureFlag` is no flag, a handle naming no live entity has no
    /// class, and `m_lifeState` `LIFE_DEAD` (2) is not alive (`baseentity_shared.h:106-108`).
    /// </summary>
    [Test]
    public void From_ANoFlagItemADeadHandleAndADeadPlayer_HasNoFlagNoClassAndIsNotAlive()
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Recorder };
        ClientEntityPackets packets = new(list, _ => false, player: state => state.EntityIndex == Recorder);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, "CTFPlayer");
        table.SetClassName(2, "CTFMinigun");
        DecodedEntity[] entities =
        [
            new(Recorder, 1, Serial, EntityUpdateType.Enter,
            [
                Int(0, "DT_TFPlayer", "m_hItem", Handle(Minigun)),
                Int(1, "DT_BaseCombatCharacter", "m_hActiveWeapon", Handle(Flag)),
                Int(2, "DT_BasePlayer", "m_lifeState", 2),
            ]),
            new(Minigun, 2, Serial, EntityUpdateType.Enter, []),
        ];
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, new ClientFrameClock(1f, 0.1f, 1f));

        RecorderInputs inputs = RecorderInputs.From(list.Get(Recorder)!, list, null);

        (inputs.HasTheFlag, inputs.WeaponClass, inputs.IsAlive).ShouldBe((false, (string?)null, false));
    }
}
