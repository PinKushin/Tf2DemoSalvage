using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The recorder's networked state that prediction restores and reads (`CPrediction::_Update`, `prediction.cpp:1781-1786`):
/// one record, so the timeline's player and the host's client entity can each hand it over (D283 group G). Each member
/// is the <see cref="ScenePlayer"/> member of the same name.
/// </summary>
public sealed record RecorderInputs
{
    /// <summary>His entity index.</summary>
    public required int EntityIndex { get; init; }

    /// <summary>`m_vecOrigin`'s X.</summary>
    public float X { get; init; }

    /// <summary>`m_vecOrigin`'s Y.</summary>
    public float Y { get; init; }

    /// <summary>`m_vecOrigin`'s Z.</summary>
    public float Z { get; init; }

    /// <summary>`m_vecVelocity`; the timeline's form is null when unsent, the host's never (his zeroed field).</summary>
    public (float X, float Y, float Z)? Velocity { get; init; }

    /// <summary>`m_fFlags`; null when unsent.</summary>
    public int? Flags { get; init; }

    /// <summary>`m_flMaxspeed`; null when unsent.</summary>
    public float? MaxSpeed { get; init; }

    /// <summary>Whether `m_lifeState` is `LIFE_ALIVE`.</summary>
    public bool IsAlive { get; init; }

    /// <summary>His class.</summary>
    public int? PlayerClass { get; init; }

    /// <summary>His conditions.</summary>
    public PlayerConditions Conditions { get; init; }

    /// <summary>`m_nPlayerState`.</summary>
    public int? PlayerState { get; init; }

    /// <summary>`m_nWaterLevel`.</summary>
    public int? WaterLevel { get; init; }

    /// <summary>His team.</summary>
    public int? Team { get; init; }

    /// <summary>`m_nDisguiseTeam`.</summary>
    public int? DisguiseTeam { get; init; }

    /// <summary>`m_flGravity`.</summary>
    public float Gravity { get; init; }

    /// <summary>`m_flHypeMeter`.</summary>
    public float? HypeMeter { get; init; }

    /// <summary>`m_hActiveWeapon`'s entity.</summary>
    public int? ActiveWeapon { get; init; }

    /// <summary>The active weapon's class.</summary>
    public string? WeaponClass { get; init; }

    /// <summary>His weapons, then his wearables: the providers his attribute hooks visit.</summary>
    public IReadOnlyList<SceneItem>? Items { get; init; }

    /// <summary>His own `m_AttributeList`.</summary>
    public IReadOnlyList<EconAttributeValue>? OwnAttributes { get; init; }

    /// <summary>`DT_Local`'s movement state.</summary>
    public SceneLocalMovement? Movement { get; init; }

    /// <summary>`m_vecViewOffset`'s Z.</summary>
    public float? ViewOffsetZ { get; init; }

    /// <summary>The stun's index.</summary>
    public int? StunIndex { get; init; }

    /// <summary>The stun's flags.</summary>
    public int? StunFlags { get; init; }

    /// <summary>`m_iMovementStunAmount`.</summary>
    public int? MovementStunAmount { get; init; }

    /// <summary>`m_flMovementStunTime`.</summary>
    public float? MovementStunTime { get; init; }

    /// <summary>`m_iMovementStunParity`.</summary>
    public int? MovementStunParity { get; init; }

    /// <summary>`HasTheFlag()`.</summary>
    public bool HasTheFlag { get; init; }

    /// <summary>`m_bAllowMoveDuringTaunt`.</summary>
    public bool AllowMoveDuringTaunt { get; init; }

    /// <summary>`m_nActiveTauntSlot`.</summary>
    public int? ActiveTauntSlot { get; init; }

    /// <summary>`m_iTauntItemDefIndex`.</summary>
    public int? TauntItemDefIndex { get; init; }

    /// <summary>`m_flCurrentTauntMoveSpeed`.</summary>
    public float? CurrentTauntMoveSpeed { get; init; }

    /// <summary>`m_flVehicleReverseTime`.</summary>
    public float? VehicleReverseTime { get; init; }

    /// <summary>`m_hGrapplingHookTarget`'s entity.</summary>
    public int? GrapplingHookTarget { get; init; }

    /// <summary>`GetActiveTFWeapon()`'s item, as <see cref="ScenePlayer.ActiveWeaponItem"/>.</summary>
    /// <returns>The item, or null.</returns>
    public SceneItem? ActiveWeaponItem() => ScenePlayer.ActiveOf(Items, ActiveWeapon);

    /// <summary>
    /// The host's client entity's inputs (D283 group G step 3): what his `C_TFPlayer` received, as the engine's prediction
    /// reads its own entity after `RestoreEntityToPredictedFrame` (`prediction.cpp:1781-1786`).
    /// </summary>
    /// <param name="player">His client entity.</param>
    /// <param name="list">The list his handles resolve in: the active weapon's class, and `HasTheFlag()`'s `m_hItem`.</param>
    /// <param name="items">
    /// The providers his hooks visit. The timeline's, weapons then wearables, until step 4 moves the provider list to the
    /// host with the vision flags that build it (`VisionStep`; D293: one builder).
    /// </param>
    /// <returns>His inputs.</returns>
    public static RecorderInputs From(ClientEntity player, ClientEntityList list, IReadOnlyList<SceneItem>? items)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(list);

        return new()
        {
            EntityIndex = player.Index,
            X = player.NetworkOrigin[0],
            Y = player.NetworkOrigin[1],
            Z = player.NetworkOrigin[2],
            Velocity = (player.Velocity[0], player.Velocity[1], player.Velocity[2]),
            Flags = player.Flags,
            MaxSpeed = player.MaxSpeed,

            // `IsAlive()`: `m_lifeState == LIFE_ALIVE` (`baseentity_shared.h:106-108`).
            IsAlive = player.LifeState == 0,
            PlayerClass = player.PlayerClass,
            Conditions = player.Conditions,
            PlayerState = player.PlayerState,
            WaterLevel = player.WaterLevel,
            Team = player.Team,
            DisguiseTeam = player.DisguiseTeam,
            Gravity = player.Gravity,
            HypeMeter = player.HypeMeter,
            ActiveWeapon = player.ActiveWeapon,
            WeaponClass = player.ActiveWeapon is { } active ? list.Get(active)?.ClassName : null,
            Items = items,
            OwnAttributes = player.OwnAttributes,
            Movement = player.Movement,
            ViewOffsetZ = player.ViewOffsetZ,
            StunIndex = player.StunIndex,
            StunFlags = player.StunFlags,
            MovementStunAmount = player.MovementStunAmount,
            MovementStunTime = player.MovementStunTime,
            MovementStunParity = player.MovementStunParity,

            // `HasTheFlag()` with no exceptions (`c_tf_player.h:364`): `m_hItem`'s `GetItemID()` is `TF_ITEM_CAPTURE_FLAG`
            // (`tf_player_shared.cpp:11223-11239`), by its class (SceneFlags.FlagClass).
            // ponytail: his handles (`m_hItem`, `m_hActiveWeapon`, `m_hGrapplingHookTarget`) were resolved at receive, where
            // the engine's `CHandle::Get()` resolves at read. The two differ if the named slot is reused between, or if the
            // named entity did not yet exist at receive (resolved null until his next update names it). Carry the serial on
            // the client entity and resolve here if that ever matters.
            HasTheFlag = player.HeldItem is { } held && list.Get(held)?.ClassName == SceneFlags.FlagClass,
            AllowMoveDuringTaunt = player.AllowMoveDuringTaunt,
            ActiveTauntSlot = player.ActiveTauntSlot,
            TauntItemDefIndex = player.TauntItemDefIndex,
            CurrentTauntMoveSpeed = player.CurrentTauntMoveSpeed,
            VehicleReverseTime = player.VehicleReverseTime,
            GrapplingHookTarget = player.GrapplingHookTarget,
        };
    }

    /// <summary>The timeline's player's inputs. Goes with the timeline (D283 step 3c).</summary>
    /// <param name="player">The player.</param>
    /// <returns>His inputs.</returns>
    public static RecorderInputs From(ScenePlayer player) => new()
    {
        EntityIndex = player.EntityIndex,
        X = player.X,
        Y = player.Y,
        Z = player.Z,
        Velocity = player.Velocity,
        Flags = player.Flags,
        MaxSpeed = player.MaxSpeed,
        IsAlive = player.IsAlive,
        PlayerClass = player.PlayerClass,
        Conditions = player.Conditions,
        PlayerState = player.PlayerState,
        WaterLevel = player.WaterLevel,
        Team = player.Team,
        DisguiseTeam = player.DisguiseTeam,
        Gravity = player.Gravity,
        HypeMeter = player.HypeMeter,
        ActiveWeapon = player.ActiveWeapon,
        WeaponClass = player.WeaponClass,
        Items = player.Items,
        OwnAttributes = player.OwnAttributes,
        Movement = player.Movement,
        ViewOffsetZ = player.ViewOffsetZ,
        StunIndex = player.StunIndex,
        StunFlags = player.StunFlags,
        MovementStunAmount = player.MovementStunAmount,
        MovementStunTime = player.MovementStunTime,
        MovementStunParity = player.MovementStunParity,
        HasTheFlag = player.HasTheFlag,
        AllowMoveDuringTaunt = player.AllowMoveDuringTaunt,
        ActiveTauntSlot = player.ActiveTauntSlot,
        TauntItemDefIndex = player.TauntItemDefIndex,
        CurrentTauntMoveSpeed = player.CurrentTauntMoveSpeed,
        VehicleReverseTime = player.VehicleReverseTime,
        GrapplingHookTarget = player.GrapplingHookTarget,
    };
}
