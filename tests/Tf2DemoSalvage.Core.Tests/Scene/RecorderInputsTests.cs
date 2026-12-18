using System;
using System.Linq;
using System.Reflection;

using Tf2DemoSalvage.Core.Scene;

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
}
