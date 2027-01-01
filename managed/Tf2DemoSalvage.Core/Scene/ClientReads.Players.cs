using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <content>The players: what the wire and the player resource say of each.</content>
internal static partial class ClientReads
{
    /// <summary>`TF_CLASS_HEAVYWEAPONS` (tf_shareddefs.h:212), whose minigun freezes the air-walk while it spins.</summary>
    private const int HeavyClass = 6;

    /// <summary>`MedicGetChargeLevel`'s medigun (tf_player_shared.cpp:13038): the first `CWeaponMedigun` in `m_hMyWeapons`.</summary>
    /// <remarks>
    /// The charge is sent twice — `DT_LocalTFWeaponMedigunData` to the owner, the 12-bit `DT_TFWeaponMedigunDataNonLocal` to
    /// everyone else (tf_weapon_medigun.cpp:124, :135) — into one member; the non-local table is declared second, so where
    /// both arrive it is the value left.
    /// </remarks>
    private static (float Charge, int Quality, int? Definition)? MedigunOf(EntityState player, EntityStateTable entities)
    {
        foreach (int slot in player.MyWeapons())
        {
            if (entities.TryGet(slot, out EntityState? weapon) && weapon.ClassName == HealBeamFeed.MedigunClassName)
            {
                float charge = weapon.Number("DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel")
                    ?? weapon.Number("DT_LocalTFWeaponMedigunData.m_flChargeLevel")
                    ?? 0f;

                return (charge, weapon.Integer("DT_ScriptCreatedItem.m_iEntityQuality") ?? 0, weapon.ItemDefinitionIndex());
            }
        }

        return null;
    }

    /// <summary>Whether a player winds up to throw Pass Time's ball: `CPasstimeGun::GetCurrentCharge() > 0` (`tf_weapon_passtime_gun.cpp:226-231`; B1079).</summary>
    /// <remarks>
    /// Above 0 as soon as the clock is past `m_fChargeBeginTime`, whatever `GetChargeMaxTime` divides by, which is 0 in TF2 as shipped (`:218-223`).
    /// The engine asks the gun of his utility slot, in his hands or not (`tf_playeranimstate.cpp:530`). The server has it idle before he takes another weapon
    /// (`:698-702`), so one in no throw is asked of what is in his hands alone, and `m_hMyWeapons` is walked for the rest.
    /// </remarks>
    /// <param name="index">His entity.</param>
    /// <param name="entities">The entities.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="throwing">Whether his throw's animation is in any state but none.</param>
    /// <returns>Whether he does; null for one in a throw who has no gun, whose state stays as it is (`tf_playeranimstate.cpp:531-534`).</returns>
    internal static bool? ChargesPasstimeThrow(int index, EntityStateTable entities, float curTime, bool throwing)
    {
        // `THROWSTATE_CHARGING` and `THROWSTATE_CHARGED` (`tf_weapon_passtime_gun.h:94-102`).
        const int Charging = 1, Charged = 2;

        if (!entities.TryGet(index, out EntityState? player))
        {
            return null;
        }

        bool? charges = entities.Resolve(player.ActiveWeaponHandle()) is { } held ? Charges(held) : null;
        if (!throwing)
        {
            return charges ?? false;
        }

        foreach (int carried in charges is null ? player.MyWeapons() : [])
        {
            charges ??= Charges(carried);
        }

        return charges;

        bool? Charges(int slot) =>
            entities.TryGet(slot, out EntityState? gun) && gun.Integer("DT_PasstimeGun.m_eThrowState") is { } state
                ? state is Charging or Charged && curTime > (gun.Number("DT_PasstimeGun.m_fChargeBeginTime") ?? 0f)
                : null;
    }

    /// <summary>The items a player carries and wears — the attribute providers `ProvideTo` registers — or null for none.</summary>
    /// <remarks>Weapons first, then wearables; `m_hMyWeapons` is sent to every player (`basecombatcharacter.cpp:204`).</remarks>
    private static List<SceneItem>? CarriedItems(EntityState player, EntityStateTable entities, Dictionary<int, RememberedItem> remembered)
    {
        IReadOnlyList<int> weapons = player.MyWeapons();

        if (weapons.Count == 0)
        {
            return null;
        }

        IReadOnlyList<int> wearables = player.MyWearables();
        List<SceneItem> items = new(weapons.Count + wearables.Count);

        foreach ((IReadOnlyList<int> slots, bool isWeapon) in new[] { (weapons, true), (wearables, false) })
        {
            foreach (int slot in slots)
            {
                if (entities.TryGet(slot, out EntityState? item))
                {
                    items.Add(RememberedItemOf(remembered, slot, item, isWeapon));
                }
            }
        }

        return items;
    }

    /// <summary>What <see cref="ItemFields.ItemOf"/> answered for one item entity, and at which of its versions.</summary>
    private readonly record struct RememberedItem(EntityState State, long Version, bool IsWeapon, SceneItem Item);

    /// <summary><see cref="ItemFields.ItemOf"/>, handed back as last made while the item entity is unchanged since (its version).</summary>
    /// <remarks>
    /// **The frame build made every player's every item afresh, every frame** (z1800, 2026-12-05): an item reads only its
    /// own entity, so an unchanged entity makes an equal record, and <see cref="SameAsBefore{T}"/> then kept the earlier
    /// list anyway. The records are immutable and compare by value, so the instance handed out is unobservable.
    /// </remarks>
    private static SceneItem RememberedItemOf(Dictionary<int, RememberedItem> remembered, int slot, EntityState item, bool isWeapon)
    {
        if (remembered.TryGetValue(slot, out RememberedItem held)
            && ReferenceEquals(held.State, item)
            && held.Version == item.Version
            && held.IsWeapon == isWeapon)
        {
            return held.Item;
        }

        SceneItem made = ItemFields.ItemOf(slot, item, isWeapon);
        remembered[slot] = new RememberedItem(item, item.Version, isWeapon, made);
        return made;
    }

    /// <summary>The list this player had last frame when every element equals this frame's, else this frame's.</summary>
    /// <remarks>
    /// **Every frame's player keeps its lists for the life of the demo, and they almost never change** (B433): on z1800 the
    /// per-frame item copies were 2.19 million `SceneItem`s, 2.21 million wires and 315 thousand lists — ~340 MB of the
    /// 1.1 GB then held for the whole demo — and the gesture slots another 315 thousand. Both element types are immutable records with
    /// structural equality (an item's wire compares by value), so handing one instance to two frames is indistinguishable
    /// to every reader.
    /// </remarks>
    private static List<T>? SameAsBefore<T>(Dictionary<int, List<T>> before, int player, List<T>? now)
    {
        if (now is null)
        {
            return null;
        }

        if (before.TryGetValue(player, out List<T>? last) && last.SequenceEqual(now))
        {
            return last;
        }

        now.TrimExcess();
        before[player] = now;
        return now;
    }

    /// <summary>The list held when it has the same elements, so frames share one copy (D217); otherwise the one just read.</summary>
    internal static IReadOnlyList<T>? Shared<T>(IReadOnlyList<T>? held, IReadOnlyList<T>? now) =>
        held is not null && now is not null && held.SequenceEqual(now) ? held : now;

    /// <summary>
    /// One player as the wire describes him (D293): every field read
    /// off his entity, the player resource and the entities he names. What a client keeps across updates and the wire does
    /// not carry (the feet, the jump, the gestures, the burn clock) is the caller's, applied with `with`.
    /// </summary>
    /// <param name="player">His entity.</param>
    /// <param name="origin">Where he is drawn: the received origin, or the host's placed one.</param>
    /// <param name="entities">The entity table his handles resolve in.</param>
    /// <param name="resource">The player resource, or null.</param>
    /// <param name="recorderTeam">The local player's team, which `IsEnemyPlayer` compares with.</param>
    /// <param name="detail">His detail half, from <see cref="ReceivedDetail"/>.</param>
    /// <returns>The player.</returns>
    internal static ScenePlayer Received(
        EntityState player,
        (float X, float Y, float Z) origin,
        EntityStateTable entities,
        EntityState? resource,
        int? recorderTeam,
        ScenePlayerDetail detail)
    {
        int slot = player.EntityIndex;
        int? life = player.LifeState();

        // **The weapon in hand, dereferenced once as `GetActiveWeapon()` does** (B105): the handle's serial is checked
        // against the slot's occupant (B231), so a slot that has changed hands names no weapon.
        int? activeSlot = entities.Resolve(player.ActiveWeaponHandle());
        EntityState? active = activeSlot is { } inHand && entities.TryGet(inHand, out EntityState? held) ? held : null;

        // The eyes when the demo sends them, `m_angRotation` when it does not, normalised to (-180, 180]: the wire carries
        // this one as 0..360, and the same direction held as two numbers a turn apart compares wrong at the wrap.
        float facing = Normalize(player.EyeAngles() is { } eyes ? eyes.Yaw : player.Angles()?.Yaw ?? 0f);

        return new ScenePlayer(
            slot,
            origin.X,
            origin.Y,
            origin.Z,
            PlayerTeam(player, resource),
            resource?.Integer(ResourceKey.Health[slot]) ?? First(player, HealthProperties),
            resource?.Integer(ResourceKey.Class[slot]),
            LifeState: life,
            EyeYaw: facing,

            // Null on a POV demo for everyone but the recorder: the send prop is in DT_LocalPlayerExclusive.
            Flags: player.Flags(),

            // **What the engine itself uses to decide whether a view is first person** (B225), in `DT_BasePlayer` proper.
            ObserverMode: player.ObserverMode(),

            // Whose eyes an in-eye observer is in (B417), nobody's once the slot has changed hands.
            ObserverTarget: entities.Resolve(player.ObserverTargetHandle()),

            // **EF_NODRAW, which is how the engine hides a corpse** (`tf_player.cpp:15637`), ANDed with the life state:
            // `StateThinkDYING` re-shows the body only once `m_hRagdoll` exists (`tf_player.cpp:13934`).
            Drawn: player.IsDrawn && life is null or 0,

            // `ComputePoseParam_AimPitch`'s `m_flEyePitch`.
            EyePitch: player.EyeAngles() is { } view ? Normalize(view.Pitch) : null,
            WaterLevel: player.WaterLevel(),
            MaxSpeed: player.MaxSpeed(),
            ActiveWeapon: activeSlot,
            WeaponClass: active?.ClassName,
            WeaponItem: active?.ItemDefinitionIndex(),

            // **The disguise, and whose side we are on**: `ValidateModelIndex` and `GetSkin` both branch on
            // `InCond( TF_COND_DISGUISED ) && IsEnemyPlayer()`, which asks about the LOCAL player (`c_tf_player.cpp:5384`).
            Conditions: player.Conditions(),
            DisguiseClass: player.DisguiseClass(),
            DisguiseTeam: player.DisguiseTeam(),
            DisguiseMaskClass: player.DisguiseMaskClass(),
            IsEnemy: IsEnemyOfRecorder(recorderTeam, PlayerTeam(player, resource)),

            // **The three per-BONE scales** (B312), 1 as `C_TFPlayer`'s own members default (`c_tf_player.cpp:577`).
            HeadScale: player.BoneScales().Head ?? 1f,
            TorsoScale: player.BoneScales().Torso ?? 1f,
            HandScale: player.BoneScales().Hand ?? 1f,

            // Which C_TFPlayer this is: a newcomer in the slot is another object (B727).
            SerialNumber: player.SerialNumber)
        {
            Detail = detail,

            // Inline, not in the shared half: on a SourceTV demo they change almost every tick (D217).
            Velocity = player.LocalVelocity(),
            GroundEntity = entities.Resolve(player.GroundEntityHandle()),
            Movement = player.LocalMovement(),
        };
    }

    /// <summary>What a client's own code keeps on a player that the wire does not carry, for <see cref="ReceivedDetail"/>.</summary>
    /// <param name="ScreenOverlay">The local player's screen overlay, stepped by `SyncConditions`; null for the rest.</param>
    /// <param name="OverheadEffects">`m_mapOverheadEffects` (B765), or null for none.</param>
    internal readonly record struct PlayerClientDetail(string? ScreenOverlay, IReadOnlyList<OverheadIcon>? OverheadEffects);

    /// <summary>A player's detail half as the wire describes it (D293), with what his client keeps (<paramref name="client"/>).</summary>
    /// <param name="player">His entity.</param>
    /// <param name="entities">The entity table his handles resolve in.</param>
    /// <param name="resource">The player resource, or null.</param>
    /// <param name="recorderSlot">The local player's slot, whose local data alone arrives.</param>
    /// <param name="items">The items he carries and wears, or null.</param>
    /// <param name="client">What his client keeps.</param>
    /// <param name="last">His last detail, or null: a list with the same elements is its list, so an unchanged detail equals it.</param>
    /// <returns>The detail.</returns>
    internal static ScenePlayerDetail ReceivedDetail(
        EntityState player,
        EntityStateTable entities,
        EntityState? resource,
        int? recorderSlot,
        IReadOnlyList<SceneItem>? items,
        PlayerClientDetail client,
        ScenePlayerDetail? last)
    {
        int slot = player.EntityIndex;
        bool local = slot == recorderSlot + 1;
        EntityState? active = entities.Resolve(player.ActiveWeaponHandle()) is { } inHand && entities.TryGet(inHand, out EntityState? held)
            ? held
            : null;

        return new ScenePlayerDetail
        {
            MaxHealth = resource?.Integer(ResourceKey.MaxHealth[slot]),
            MaxHealthForBuffing = resource?.Integer(ResourceKey.MaxBuffedHealth[slot]),
            EntityHealth = player.Integer("DT_BasePlayer.m_iHealth"),
            HideHud = player.Integer("DT_Local.m_iHideHUD"),
            // `SendPropIntWithMinusOneFlag`: sent through `SendProxy_IntAddOne`, so the wire holds the clip plus one
            // and `RecvProxy_IntSubOne` takes it off (sendproxy.cpp:39, recvproxy.cpp:26) — -1, no clip, sends 0.
            WeaponClip1 = active?.Integer("DT_LocalWeaponData.m_iClip1") - 1,
            WeaponPrimaryAmmoType = active?.Integer("DT_LocalWeaponData.m_iPrimaryAmmoType"),
            Ammo = Shared(last?.Ammo, AmmoCounts(player)),
            Items = items,
            OwnAttributes = player.EconAttributes(EconAttributeList.Local) is { Count: > 0 } own ? Shared(last?.OwnAttributes, own) : null,
            DisguiseTarget = EntityState.Slot(player.DisguiseTargetHandle()),
            DisguiseHealth = player.Integer("DT_TFPlayerShared.m_iDisguiseHealth"),
            PlayerState = player.PlayerState(),
            DeadFlag = player.Integer("DT_PlayerState.deadflag") is > 0,
            ModelScale = player.ModelScale(),
            CarryingObject = player.Integer(CarryingObjectProperty) is > 0,
            StunFlags = player.StunFlags(),
            StunIndex = player.StunIndex(),
            DesiredPlayerClass = player.Integer(DesiredClassProperty),
            IsCoaching = IsCoaching(player),
            Student = Student(entities, player),
            Currency = player.Integer($"{CoachTable}.m_nCurrency"),
            IsMiniBoss = player.Integer("DT_TFPlayer.m_bIsMiniBoss") is > 0,
            ActiveWeaponClip = player.Integer("DT_TFSendHealersDataTable.m_nActiveWpnClip"),
            Gravity = player.Gravity() ?? 0f,
            KillStreak = player.Integer("m_nStreaks.000"),
            InvisChangeCompleteTime = player.Number("DT_TFPlayerShared.m_flInvisChangeCompleteTime"),
            ScreenOverlayMaterial = local ? client.ScreenOverlay : null,
            CloakMeter = player.Number("DT_TFPlayerShared.m_flCloakMeter"),
            DisguiseWeapon = EntityState.Slot(player.Integer("DT_TFPlayerShared.m_hDisguiseWeapon")),
            DisguiseWeaponItem = DisguiseWeaponItem(player, entities),
            Decapitations = player.Integer("DT_TFPlayerShared.m_iDecapitations"),
            RageMeter = player.Number("DT_TFPlayerSharedLocal.m_flRageMeter"),
            RageDraining = player.Integer("DT_TFPlayerSharedLocal.m_bRageDraining") is > 0,
            ItemChargeMeter = Shared(last?.ItemChargeMeter, ItemChargeMeters(player)),
            // Local data: only the recorder's arrives, so only his is looked for.
            DominatingMe = local ? DominatingMe(player) : null,
            Dominated = local ? FlagsOf(player, DominatedKeys) : null,
            HypeMeter = player.HypeMeter(),
            ChargeMeter = player.Number("DT_TFPlayerShared.m_flChargeMeter"),
            NextMeleeCrit = player.Integer("DT_TFPlayerShared.m_iNextMeleeCrit"),
            HolsterAnimTime = player.Number("DT_TFPlayerShared.m_flHolsterAnimTime"),
            SwitchTo = entities.Resolve(player.Integer("DT_TFPlayerShared.m_hSwitchTo")),
            RevengeCrits = player.Integer("DT_TFPlayerShared.m_iRevengeCrits"),
            RuneCharge = player.Number("DT_TFPlayerShared.m_flRuneCharge"),
            KartNextAvailableBoost = player.Number("DT_TFPlayer.m_flKartNextAvailableBoost"),
            KartHealth = player.Integer("DT_TFPlayer.m_iKartHealth"),
            SpawnCounter = player.Integer("DT_TFPlayer.m_iSpawnCounter"),
            DeathTime = player.Number("DT_LocalPlayerExclusive.m_flDeathTime") ?? 0f,
            PlayerSkinOverride = player.Integer("DT_TFPlayer.m_iPlayerSkinOverride"),
            UsingVRHeadset = player.Integer("DT_TFPlayer.m_bUsingVRHeadset") is > 0,
            CustomModel = player.CustomModel(),
            CustomModelOffset = player.CustomModelOffset(),
            // `IsLocalPlayer()` first (`c_tf_player.cpp:8008-8012`): only the recorder hides his own.
            CustomModelHiddenFromSelf = local && player.CustomModel() is not null && !player.CustomModelVisibleToSelf(),
            OverheadEffects = client.OverheadEffects,
            DisguiseSkinOverride = player.Integer("DT_TFPlayerShared.m_nDisguiseSkinOverride"),
            WeaponAccountId = active?.Integer("DT_ScriptCreatedItem.m_iAccountID") is { } account
                ? unchecked((uint)account)
                : null,
            WeaponQuality = active?.Integer("DT_ScriptCreatedItem.m_iEntityQuality"),
            HasTheFlag = player.HeldItem() is { } heldItem
                && entities.TryGet(heldItem, out EntityState? heldEntity)
                && heldEntity.ClassName == SceneFlags.FlagClass,
            Medigun = MedigunOf(player, entities),
            ActiveMedigun = active is { ClassName: "CWeaponMedigun" } medigun
                ? (EntityState.Slot(medigun.Integer("DT_WeaponMedigun.m_hHealingTarget")),
                    medigun.Number("DT_TFWeaponMedigunDataNonLocal.m_flChargeLevel")
                        ?? medigun.Number("DT_LocalTFWeaponMedigunData.m_flChargeLevel") ?? 0f)
                : null,
            Fov = player.Integer("DT_BasePlayer.m_iFOV"),
            FovStart = player.Integer("DT_BasePlayer.m_iFOVStart"),
            FovTime = player.Number("DT_BasePlayer.m_flFOVTime"),
            FovRate = player.Number("DT_Local.m_flFOVRate"),
            DefaultFov = player.Integer("DT_BasePlayer.m_iDefaultFOV"),
            ViewOffsetZ = player.ViewOffsetZ(),
            MovementStunTime = player.MovementStunTime(),
            MovementStunAmount = player.MovementStunAmount(),
            MovementStunParity = player.MovementStunParity(),
            AllowMoveDuringTaunt = player.AllowMoveDuringTaunt(),
            CurrentTauntMoveSpeed = player.CurrentTauntMoveSpeed(),
            VehicleReverseTime = player.VehicleReverseTime(),
            GrapplingHookTarget = EntityState.Slot(player.GrapplingHookTarget()),
            TauntItemDefIndex = player.Integer("DT_TFPlayer.m_iTauntItemDefIndex"),
            ActiveTauntSlot = player.Integer("DT_TFPlayer.m_nActiveTauntSlot"),
            // Received under both names (c_tf_player.cpp:3803-3804); a demo carries one.
            LastDamageTimeMvMOnly = player.Number("DT_TFPlayer.m_flMvMLastDamageTime")
                ?? player.Number("DT_TFPlayer.m_flLastDamageTime"),
            ForcedSkin = player.Integer("DT_TFPlayer.m_bForcedSkin") is > 0
                ? player.Integer("DT_TFPlayer.m_nForcedSkin") ?? 0
                : null,
        };
    }

    /// <summary>A received player's overhead icon inputs for the host (B765, D293): this update's frame-wide half, then his own.</summary>
    /// <param name="player">His entity.</param>
    /// <param name="entities">The entity table as the client holds it.</param>
    /// <param name="recorderSlot">The local player's slot.</param>
    /// <param name="server">The server's convars.</param>
    /// <param name="watcher">The watcher's own, or null for defaults.</param>
    /// <returns>The inputs.</returns>
    internal static OverheadInputs HostOverheadInputs(
        EntityState player, EntityStateTable entities, int? recorderSlot, ServerConVars server, Func<string, string?>? watcher)
    {
        EntityState? resource = entities.OfClass(ResourceClass).FirstOrDefault();
        EntityState? rules = entities.OfClass(GameRulesClass).FirstOrDefault();
        return OverheadInputsFor(
            player, resource, recorderSlot, LocalTeam(entities, resource, recorderSlot),
            OverheadFrameOf(entities, recorderSlot, rules, server)) with
        {
            ColorblindAssist = LocalVisionFlags.IsTrue(watcher?.Invoke("tf_colorblindassist")),
        };
    }

    /// <summary>
    /// The host's players from the one builder (D293), sharing copies: each item
    /// remembered by its entity's version, and a list or detail unchanged since the last frame handed back as it was (B433, D217).
    /// </summary>
    internal sealed class ReceivedPlayers
    {
        private readonly Dictionary<int, RememberedItem> _items = [];
        private readonly Dictionary<int, List<SceneItem>> _carried = [];
        private readonly Dictionary<int, ScenePlayerDetail> _details = [];
        private EntityStateTable? _entities;
        private EntityState? _resource;
        private int? _recorderSlot;

        /// <summary>The local player's team this frame, which `IsEnemyPlayer` compares with.</summary>
        internal int? RecorderTeam { get; private set; }

        /// <summary>Reads the frame-wide inputs once: the player resource and the local team.</summary>
        /// <param name="entities">The entity table as the client holds it this frame.</param>
        /// <param name="recorderSlot">The local player's slot.</param>
        internal void Begin(EntityStateTable entities, int? recorderSlot)
        {
            _entities = entities;
            _resource = entities.OfClass(ResourceClass).FirstOrDefault();
            _recorderSlot = recorderSlot;
            RecorderTeam = LocalTeam(entities, _resource, recorderSlot);
        }

        /// <summary>One player as the wire and his client describe him, after <see cref="Begin"/>.</summary>
        /// <param name="player">His entity.</param>
        /// <param name="origin">Where the host placed him.</param>
        /// <param name="client">What his client keeps.</param>
        /// <returns>The player.</returns>
        internal ScenePlayer Of(EntityState player, (float X, float Y, float Z) origin, PlayerClientDetail client)
        {
            EntityStateTable entities = _entities ?? throw new InvalidOperationException("Begin reads the frame first.");
            int slot = player.EntityIndex;
            Dictionary<int, Made> made = _made ??= [];

            // He is a function of the table and what his client keeps, and several frames are drawn between two packets.
            if (made.TryGetValue(slot, out Made held) && held.Edits == entities.Edits && held.RecorderSlot == _recorderSlot &&
                held.Client == client && ReferenceEquals(held.State, player))
            {
                return held.Player with { X = origin.X, Y = origin.Y, Z = origin.Z };
            }

            ScenePlayerDetail? last = _details.GetValueOrDefault(slot);
            ScenePlayerDetail detail = ReceivedDetail(
                player, entities, _resource, _recorderSlot, SameAsBefore(_carried, slot, CarriedItems(player, entities, _items)), client, last);
            if (detail == last)
            {
                detail = last;
            }

            _details[slot] = detail;
            ScenePlayer now = Received(player, origin, entities, _resource, RecorderTeam, detail);
            made[slot] = new Made(player, entities.Edits, _recorderSlot, client, now);
            return now;
        }

        /// <summary>A player as last made, and all he was made from but his origin.</summary>
        private readonly record struct Made(
            EntityState State, long Edits, int? RecorderSlot, PlayerClientDetail Client, ScenePlayer Player);

        /// <summary>Each slot's <see cref="Made"/>; null until the first, and in a copied host.</summary>
        [StateCopy.NotCopied]
        private Dictionary<int, Made>? _made;
    }

    /// <summary>`m_Shared.GetDisguiseWeapon()`'s item (tf_hud_playerstatus.cpp:457), or null.</summary>
    private static SceneItem? DisguiseWeaponItem(EntityState player, EntityStateTable entities) =>
        EntityState.Slot(player.Integer("DT_TFPlayerShared.m_hDisguiseWeapon")) is { } slot && entities.TryGet(slot, out EntityState? weapon)
            ? ItemFields.ItemOf(slot, weapon, isWeapon: true)
            : null;

    /// <summary>`m_flItemChargeMeter`, one per slot through `LAST_LOADOUT_SLOT_WITH_CHARGE_METER` (tf_player_shared.h:1124); null unsent.</summary>
    private static float[]? ItemChargeMeters(EntityState player)
    {
        // `LOADOUT_POSITION_MISC2` is 10 (tf_item_constants.h:66, :85).
        float[]? meters = null;

        for (int slot = 0; slot <= 10; slot++)
        {
            if (player.Number(ItemChargeMeterKeys[slot]) is { } meter)
            {
                meters ??= new float[11];
                meters[slot] = meter;
            }
        }

        return meters;
    }

    /// <summary>`m_bPlayerDominatingMe` as bits by slot (tf_player_shared.cpp:523); null when none of it was sent.</summary>
    private static UInt128? DominatingMe(EntityState player) => FlagsOf(player, DominatingMeKeys);

    private static UInt128? FlagsOf(EntityState player, ElementKeys keys)
    {
        UInt128? bits = null;

        for (int slot = 0; slot < DominatingMeSlots; slot++)
        {
            if (player.Integer(keys[slot]) is { } flag)
            {
                bits = (bits ?? UInt128.Zero) | (flag != 0 ? UInt128.One << slot : UInt128.Zero);
            }
        }

        return bits;
    }

    /// <summary>`m_iAmmo`, sent to its owner alone (`DT_BCCLocalPlayerExclusive`); null when this player's never arrived.</summary>
    private static int[]? AmmoCounts(EntityState player)
    {
        // `MAX_AMMO_SLOTS` is 32 (shareddefs.h); TF uses the first seven, `TF_AMMO_COUNT`.
        int[]? counts = null;

        for (int slot = 0; slot < 32; slot++)
        {
            if (player.Integer(AmmoKeys[slot]) is { } count)
            {
                counts ??= new int[32];
                counts[slot] = count;
            }
        }

        return counts;
    }

    // Each element's key built once, not per packet (B613, ElementKeys).
    private static readonly ElementKeys ItemChargeMeterKeys = new("m_flItemChargeMeter", 11);

    private static readonly ElementKeys AmmoKeys = new("m_iAmmo", 32);

    /// <summary>`MAX_PLAYERS_ARRAY_SAFE`: `m_bPlayerDominatingMe`'s length.</summary>
    private const int DominatingMeSlots = 102;

    private static readonly ElementKeys DominatingMeKeys = new("m_bPlayerDominatingMe", DominatingMeSlots);

    /// <summary>`m_bPlayerDominated` (tf_player_shared.cpp:522), as long.</summary>
    private static readonly ElementKeys DominatedKeys = new("m_bPlayerDominated", DominatingMeSlots);

    /// <summary>The player resource's per-slot arrays, keyed by entity index (B613, <see cref="ElementKeys"/>).</summary>
    internal static class ResourceKey
    {
        // `MAX_PLAYERS` (101) slots plus element zero, which the arrays carry and no player uses.
        private const int Slots = 102;

        public static readonly ElementKeys Connected = new("m_bConnected", Slots);
        public static readonly ElementKeys Valid = new("m_bValid", Slots);
        public static readonly ElementKeys Team = new("m_iTeam", Slots);
        public static readonly ElementKeys Alive = new("m_bAlive", Slots);
        public static readonly ElementKeys Score = new("m_iScore", Slots);
        public static readonly ElementKeys TotalScore = new("m_iTotalScore", Slots);
        public static readonly ElementKeys Deaths = new("m_iDeaths", Slots);
        public static readonly ElementKeys Ping = new("m_iPing", Slots);
        public static readonly ElementKeys Class = new("m_iPlayerClass", Slots);
        public static readonly ElementKeys ActiveDominations = new("m_iActiveDominations", Slots);

        /// <summary>`m_iStreaks`: `kTFStreak_COUNT`, 4, of each player (c_tf_playerresource.cpp:131-139).</summary>
        public static readonly ElementKeys Streaks = new("m_iStreaks", Slots * StreakKinds);

        public const int StreakKinds = 4;
        public static readonly ElementKeys Health = new("m_iHealth", Slots);
        public static readonly ElementKeys MaxHealth = new("m_iMaxHealth", Slots);
        public static readonly ElementKeys MaxBuffedHealth = new("m_iMaxBuffedHealth", Slots);
        public static readonly ElementKeys NextRespawnTime = new("m_flNextRespawnTime", Slots);
        public static readonly ElementKeys BuybackCredits = new("m_iBuybackCredits", Slots);
        public static readonly ElementKeys ChargeLevel = new("m_iChargeLevel", Slots);
        public static readonly ElementKeys PlayerClassWhenKilled = new("m_iPlayerClassWhenKilled", Slots);
        public static readonly ElementKeys ArenaSpectator = new("m_bArenaSpectator", Slots);
        public static readonly ElementKeys Damage = new("m_iDamage", Slots);
        public static readonly ElementKeys DamageAssist = new("m_iDamageAssist", Slots);
        public static readonly ElementKeys DamageBoss = new("m_iDamageBoss", Slots);
        public static readonly ElementKeys Healing = new("m_iHealing", Slots);
        public static readonly ElementKeys HealingAssist = new("m_iHealingAssist", Slots);
        public static readonly ElementKeys DamageBlocked = new("m_iDamageBlocked", Slots);
        public static readonly ElementKeys CurrencyCollected = new("m_iCurrencyCollected", Slots);
        public static readonly ElementKeys BonusPoints = new("m_iBonusPoints", Slots);
    }

    private static readonly string[] HealthProperties =
    [
        "DT_BasePlayer.m_iHealth",
        "DT_TFPlayerScoringDataExclusive.m_iHealth",
    ];

    /// <summary>What the player named by a gesture event was doing when it fired (B437).</summary>
    /// <param name="effect">The gesture event.</param>
    /// <param name="entities">The entity table.</param>
    /// <param name="alwaysLoser">`tf_always_loser.GetBool()`.</param>
    /// <param name="classes">The class scripts and models, whose crouch walk decides the duck; null for none.</param>
    /// <returns>The context the activity choice is made against.</returns>
    /// <remarks>
    /// **Five of the seven context fields; the feed fills the other two** (B112). `NData` is the event's own
    /// `m_nData`, and `InAirWalk` is `m_bInAirWalk` — the anim state's memory rather than anything on the player —
    /// which `PlayerGestureFeed.Record` reads from the latch it keeps. Each field changes WHICH activity a gesture
    /// resolves to, and an activity that resolves to no sequence draws nothing at all — so a field left unread is a
    /// missing animation rather than a slightly wrong one. `InAirWalk` and `IsLoser` were left false until B112's
    /// residual: every reload begun mid-rocket-jump stood, and a losing scout's air dash was the winner's.
    ///
    /// **The weapon in hand answers two of them**, exactly as the engine asks
    /// (`tf_playeranimstate.cpp:987`): `bIsMinigun` is
    /// `pWpn->GetWeaponID() == TF_WEAPON_MINIGUN` and `bIsSniperRifle` is
    /// `WeaponID_IsSniperRifleOrBow( … )`, which covers the rifle, its decapitation and classic
    /// variants and the bow (`tf_weaponbase.cpp:6328`). A demo does not carry a weapon ID, but it
    /// carries the weapon entity's SERVER CLASS, which is one-to-one with it.
    ///
    /// **`TF_COND_ZOOMED` is condition bit 1** (`tf_shareddefs.h:691`), and the zoom matters as
    /// much as the rifle: an unzoomed sniper fires the ordinary stand activity.
    ///
    /// **`IsLoser` is asked of the live entities as the event arrives** — the double jump asks
    /// `m_Shared.IsLoser()` when it fires (`tf_playeranimstate.cpp:1196`). The game rules entity gives the round
    /// state, the winning team and the match group; the player gives his own team and class, conditions, disguise
    /// team and stun. The rule is <see cref="LoserState.IsLoser"/>, which the HUD asks too.
    /// </remarks>
    internal static GestureContext PostureOf(
        DecodedTempEntity effect, EntityStateTable entities, bool alwaysLoser, IClassAnimationScripts? classes)
    {
        int player = 0;

        foreach (DecodedProperty property in effect.State)
        {
            if (string.Equals(
                property.Definition.Property.Name,
                PlayerGestureFeed.PlayerIndexProperty,
                StringComparison.Ordinal))
            {
                player = (int)property.Value.AsInt;
                break;
            }
        }

        return ContextOf(player, entities, alwaysLoser, classes);
    }

    /// <summary><see cref="PostureOf"/> for a player by entity index.</summary>
    /// <param name="player">The player's entity index.</param>
    /// <param name="entities">The entity table.</param>
    /// <param name="alwaysLoser">`tf_always_loser.GetBool()`.</param>
    /// <param name="classes">The class scripts and models, or null.</param>
    /// <returns>The context, or the default when the player is not held.</returns>
    internal static GestureContext ContextOf(int player, EntityStateTable entities, bool alwaysLoser, IClassAnimationScripts? classes)
    {
        if (player <= 0 || !entities.TryGet(player, out EntityState? state))
        {
            return default;
        }

        EntityState? carried = entities.Resolve(state.ActiveWeaponHandle()) is { } held &&
            entities.TryGet(held, out EntityState? inHand)
                ? inHand
                : null;
        string? weapon = carried?.ClassName;

        EntityState? rules = entities.OfClass(GameRulesClass).FirstOrDefault();
        PlayerActivityOverride table = ActivityTableOf(state, rules, alwaysLoser);

        return new GestureContext(
            // `bInDuck`, dropped when the model lacks the translated crouch walk (`tf_playeranimstate.cpp:971-975`).
            InDuck: state.Flags() is { } flags &&
                (flags & PlayerActivityState.Ducking) != 0 &&
                ModelCrouchWalks(state, entities, classes, table),
            InSwim: state.WaterLevel() >= PlayerActivityState.WaistDeepWaterLevel,
            IsLoser: IsLoser(state, rules, alwaysLoser),
            IsMinigun: string.Equals(weapon, MinigunClass, StringComparison.Ordinal),
            IsSniperZoomed: IsSniperRifleOrBow(weapon) &&
                state.Conditions().Has(PlayerConditions.Zoomed),
            Holder: HolderOf(state, carried, table));
    }

    /// <summary>What `TranslateActivity` reads off a player (B619): the weapon in hand, its item, the player's own tables.</summary>
    /// <param name="player">The player.</param>
    /// <param name="active">The weapon `GetActiveWeapon()` resolves to, or null.</param>
    /// <param name="table">The player's own activity table, <see cref="ActivityTableOf"/>.</param>
    /// <returns>The holder a gesture is stamped with.</returns>
    /// <remarks>
    /// **The player's own class and team, off the entity**, as the engine's `GetPlayerClass()` and `GetTeamNumber()`
    /// read them. One place, asked where an event fires and where a landing is raised in the sample.
    /// </remarks>
    private static GestureHolder HolderOf(EntityState player, EntityState? active, PlayerActivityOverride table) =>
        new(
            active?.ClassName,
            active?.ItemDefinitionIndex(),
            table,
            player.Conditions().Has(PlayerConditions.CompetitiveWinner),
            player.PlayerClass(),
            First(player, TeamProperties),
            player.DisguiseClass());

    /// <summary>`m_Shared.IsLoser()` of one player against the game rules, by <see cref="LoserState.IsLoser"/>.</summary>
    /// <param name="state">The player.</param>
    /// <param name="rules">The game rules entity, or null.</param>
    /// <param name="alwaysLoser">`tf_always_loser.GetBool()`.</param>
    /// <returns>Whether the player is a loser.</returns>
    /// <remarks>One place, asked by the gesture context and by the activity table alike (B437).</remarks>
    private static bool IsLoser(EntityState state, EntityState? rules, bool alwaysLoser) =>
        LoserState.IsLoser(
            alwaysLoser,
            SceneGameRules.MatchTypeCompetitive(rules?.Integer(MatchGroupProperty) ?? -1),
            rules?.Integer(RoundStateProperty),
            rules?.Integer(WinningTeamProperty),
            First(state, TeamProperties),
            state.PlayerClass(),
            state.Conditions(),
            state.DisguiseTeam(),
            state.StunIndex(),
            state.StunFlags());

    /// <summary>`CTFPlayerAnimState::ActivityOverride`'s table for one player now, by <see cref="PlayerActivityOverrides.For"/>.</summary>
    private static PlayerActivityOverride ActivityTableOf(EntityState player, EntityState? rules, bool alwaysLoser) =>
        PlayerActivityOverrides.For(
            player.Conditions(),
            IsLoser(player, rules, alwaysLoser),
            player.Integer(CarryingObjectProperty) is > 0);

    /// <summary>
    /// `SelectWeightedSequence( TranslateActivity( ACT_MP_CROUCHWALK ) ) &gt;= 0` — the half of `bInDuck` that is the
    /// model's (B437). True without the install, which leaves the flag alone.
    /// </summary>
    /// <remarks>
    /// The weapon is `GetActiveWeapon()` — the handle resolved through its serial — and its item and the player's
    /// team are what `TranslateActivity` hands the weapon's table and the item's `GetActivityOverride` (`:130-139`).
    /// </remarks>
    private static bool ModelCrouchWalks(
        EntityState player, EntityStateTable entities, IClassAnimationScripts? classes, PlayerActivityOverride table)
    {
        if (classes is null)
        {
            return true;
        }

        EntityState? weapon = entities.Resolve(player.ActiveWeaponHandle()) is { } held &&
            entities.TryGet(held, out EntityState? holding)
                ? holding
                : null;

        return classes.HasCrouchWalk(
            player.PlayerClass(), table, weapon?.ClassName, weapon?.ItemDefinitionIndex(), First(player, TeamProperties) ?? 0);
    }

    /// <summary>`CTFPlayerShared::IsAiming` (`tf_player_shared.cpp:11429-11441`).</summary>
    /// <param name="player">The player.</param>
    /// <param name="weaponClass">The active weapon's server class, or null.</param>
    /// <returns>`TF_COND_AIMING` on anyone but a soldier; for a sniper with the classic rifle, `TF_COND_ZOOMED` instead.</returns>
    private static bool IsAiming(EntityState player, string? weaponClass)
    {
        PlayerConditions conditions = player.Conditions();

        if (player.PlayerClass() == SniperClass && string.Equals(weaponClass, ClassicSniperRifleClass, StringComparison.Ordinal))
        {
            return conditions.Has(PlayerConditions.Zoomed);
        }

        return conditions.Has(PlayerConditions.Aiming) && player.PlayerClass() != SoldierClass;
    }

    /// <summary>
    /// What `CalcMainActivity` and `HandleJumping` read off a player beyond his flags, speed and water (B437): the inputs the
    /// host's anim state asks for (D283 step 6).
    /// </summary>
    /// <param name="player">The player's entity index.</param>
    /// <param name="entities">The entity table.</param>
    /// <param name="alwaysLoser">`tf_always_loser.GetBool()`.</param>
    /// <param name="classes">The class scripts and models, or null.</param>
    /// <returns>The inputs, or null when the player is not held.</returns>
    internal static PlayerBody? PlayerBodyOf(int player, EntityStateTable entities, bool alwaysLoser, IClassAnimationScripts? classes)
    {
        if (player <= 0 || !entities.TryGet(player, out EntityState? state))
        {
            return null;
        }

        EntityState? rules = entities.OfClass(GameRulesClass).FirstOrDefault();
        PlayerActivityOverride table = ActivityTableOf(state, rules, alwaysLoser);
        string? weapon = entities.Resolve(state.ActiveWeaponHandle()) is { } held && entities.TryGet(held, out EntityState? inHand)
            ? inHand.ClassName
            : null;
        bool crouchWalks = ModelCrouchWalks(state, entities, classes, table);

        return new PlayerBody(
            ContextOf(player, entities, alwaysLoser, classes),
            new TfPosture(
                IsLoser: IsLoser(state, rules, alwaysLoser),
                IsAiming: IsAiming(state, weapon),
                AimsMinigun: string.Equals(weapon, MinigunClass, StringComparison.Ordinal),
                AirDashing: state.AirDash() > 0,
                LacksCrouchWalk: !crouchWalks),
            FiringHeavy: state.PlayerClass() == HeavyClass && state.Conditions().Has(PlayerConditions.Aiming),
            Grappling: entities.Resolve(state.GrapplingHookTarget()) is not null,
            Script: classes?.ScriptOf(state.PlayerClass()) ?? default,
            CrouchWalks: crouchWalks);
    }

    /// <summary>`TF_CLASS_SNIPER`.</summary>
    private const int SniperClass = 2;

    /// <summary>`TF_CLASS_SOLDIER`.</summary>
    private const int SoldierClass = 3;

    /// <summary>`TF_WEAPON_SNIPERRIFLE_CLASSIC`'s server class.</summary>
    private const string ClassicSniperRifleClass = "CTFSniperRifleClassic";

    /// <summary>`m_Shared.m_bCarryingObject`, which the HUD and the activity table both read.</summary>
    private const string CarryingObjectProperty = "DT_TFPlayerShared.m_bCarryingObject";

    /// <summary>The server class of the weapon <c>bIsMinigun</c> tests for.</summary>
    private const string MinigunClass = "CTFMinigun";

    /// <summary>Whether a weapon class is one <c>WeaponID_IsSniperRifleOrBow</c> accepts.</summary>
    /// <param name="weaponClass">The weapon entity's server class, or null.</param>
    /// <returns>Whether it is a sniper rifle or the bow.</returns>
    /// <remarks>
    /// **`tf_weaponbase.cpp:6328` and `:6338`**, by class rather than by weapon ID: the rifle, the
    /// decapitation rifle, the classic rifle and the compound bow. A demo carries the class and not
    /// the ID, and the two are one-to-one.
    /// </remarks>
    private static bool IsSniperRifleOrBow(string? weaponClass) =>
        weaponClass is "CTFSniperRifle"
            or "CTFSniperRifleDecap"
            or "CTFSniperRifleClassic"
            or "CTFCompoundBow";

    /// <summary>Whether a player is on the opposite team from the recorder.</summary>
    /// <param name="recorderTeam">The recording player's team, or null when it is not known.</param>
    /// <param name="team">The player being asked about.</param>
    /// <returns>Whether a disguise is meant to fool us.</returns>
    /// <remarks>
    /// **`C_TFPlayer::IsEnemyPlayer`, `c_tf_player.cpp:5384`**, which switches on the LOCAL player's
    /// team and answers true only for the opposite one:
    ///
    /// <code>
    ///   case TF_TEAM_RED:  return ( GetTeamNumber() == TF_TEAM_BLUE );
    ///   case TF_TEAM_BLUE: return ( GetTeamNumber() == TF_TEAM_RED );
    ///   default: break;
    ///   return false;
    /// </code>
    ///
    /// **The default matters and is kept.** A recorder who is a spectator, unassigned or unknown is
    /// on NEITHER team and the engine answers false — so a SourceTV recording sees every spy
    /// undisguised, which is what a spectator sees in game.
    ///
    /// **The recorder's team is resolved BEFORE the player loop, not from the list being built.**
    /// A first version searched the players added so far, so everybody with an entity index below
    /// the recorder's answered false regardless of team — measured on `cp_fulgur`, entities 1 and 2
    /// reported friendly while on the opposite side. That is an ordering bug of exactly the kind
    /// this project keeps shipping, and it was caught by reading the output rather than by the
    /// tests, which had no ordering to get wrong.
    ///
    /// **The coaching branch is not implemented**: the engine substitutes the student's team when
    /// `m_hStudent` is set and `m_bIsCoaching`. Neither field is read here, so a coached recording
    /// reports the coach's own team.
    ///
    /// **The fields ARE on the wire, which the note did not used to say.** `m_bIsCoaching` and
    /// `m_hCoach` sit in `DT_TFLocalPlayerExclusive` — sent only to the local player, who in a POV
    /// demo is the recorder, so a coached recording carries exactly what this would need.
    ///
    /// **Measured inert on the corpus rather than assumed so:** `m_bIsCoaching` is 0 on all 33 of
    /// its appearances in `z1800`, with `m_hCoach` at the 2097151 invalid-handle sentinel
    /// throughout. A coaching demo is what would exercise this, and the corpus has none — so the
    /// gap is real and unranked rather than fixed, and the number is written with the dump that
    /// produced it so it can be re-measured when the corpus grows.
    /// </remarks>
    private static bool IsEnemyOfRecorder(int? recorderTeam, int? team) => IsEnemyTeam(recorderTeam, team);

    /// <summary>The STUDENT's team when the recorder is coaching, else null.</summary>
    /// <param name="entities">The entity table, for looking the student up by index.</param>
    /// <param name="recorder">The recording player.</param>
    /// <param name="resource">The player resource, whose team array is preferred where it exists.</param>
    /// <returns>The student's team number, or null when nobody is being coached.</returns>
    /// <remarks>
    /// **`iMyApparentTeam = m_hStudent->GetTeamNumber();`** under
    /// <c>if ( m_bIsCoaching &amp;&amp; m_hStudent )</c> (`c_tf_player.cpp:10136`), and it repeats
    /// where the disguise colour is chosen (`:5394`) under a comment saying *"if we are coaching,
    /// use the team of the student"*.
    ///
    /// **A coach has no team of their own that means anything.** They are on `TEAM_SPECTATOR` while
    /// attached to a player, so the recorder's own team answers "neither", and every player in the
    /// demo then reads as friendly — including the enemies the coach can see.
    ///
    /// **Both fields are `DT_TFLocalPlayerExclusive`**, sent only to the local player. That is
    /// exactly the recorder in a POV demo, so a coached recording carries what this needs and no
    /// other player's copy is ever consulted.
    ///
    /// **Null rather than a fallback when the student cannot be resolved.** A handle naming an
    /// entity the table does not hold is a coach whose student has left, and answering with the
    /// coach's own spectator team is what the caller already does.
    ///
    /// **Measured inert on the corpus** (B313): `m_bIsCoaching` is 0 on all 33 of its appearances
    /// in `z1800` and `m_hCoach` sits at the 2097151 invalid-handle sentinel throughout. There is no
    /// coaching demo here, so this is written from the engine and exercised only by its tests.
    /// </remarks>
    internal static int? Coached(
        EntityStateTable entities, EntityState recorder, EntityState? resource)
    {
        if (!IsCoaching(recorder) || Student(entities, recorder) is not { } student ||
            !entities.TryGet(student, out EntityState? taught))
        {
            return null;
        }

        return PlayerTeam(taught, resource);
    }

    /// <summary>`m_bIsCoaching` (`DT_TFLocalPlayerExclusive`, sent only to the local player).</summary>
    private static bool IsCoaching(EntityState player) => player.Integer($"{CoachTable}.m_bIsCoaching") is (int and not 0);

    /// <summary>`m_hStudent` resolved to its entity index, or null for none — the flag NOT tested (B733).</summary>
    /// <param name="entities">The entity table.</param>
    /// <param name="player">The player, in practice the recorder: the field is local-exclusive.</param>
    /// <returns>The student's entity index.</returns>
    /// <remarks>
    /// **Through `Resolve`, not by masking, and this nearly went the other way** (B231). A handle is an index AND a
    /// serial; masking alone resolves a DANGLING handle to a real, existing, different entity — measured once as a
    /// resupply locker composed onto a door. Worse here: the invalid sentinel is 21 bits of ones whose low 11 mask to
    /// 2047, a perfectly ordinary-looking slot, so every non-coaching player in the corpus would have resolved to entity
    /// 2047 rather than to nothing.
    /// </remarks>
    internal static int? Student(EntityStateTable entities, EntityState player) =>
        player.Integer($"{CoachTable}.m_hStudent") is { } handle ? entities.Resolve(handle) : null;

    /// <summary>One player's team from the resource entity's array.</summary>
    /// <param name="resource">The <c>CTFPlayerResource</c>, or null when the demo has none.</param>
    /// <param name="entity">The player's ENTITY index, not their slot.</param>
    /// <returns>The team, or null when the resource does not carry one for them.</returns>
    /// <remarks>
    /// **The key is the entity index zero-padded to three digits** — `m_iTeam.003`, confirmed
    /// against a dump of `z1800`, whose keys run `m_iTeam.000` upward. Two things in that sentence
    /// were each got wrong once at the recorder's call site (B313): it passed the SLOT, and it did
    /// not pad.
    ///
    /// **The result was a lookup that could never match, hidden by a `??`.** It returned null every
    /// time and the fallback to the player's own `m_iTeamNum` answered instead — so the code read
    /// as "prefer the resource, fall back to the entity" while only ever doing the second half.
    /// That is `docs/memory/a-fallback-that-makes-sound-hides-itself.md`: a fallback that works
    /// stops anyone noticing the path in front of it is dead.
    ///
    /// **Extracted so the two callers cannot disagree.** The player loop had it right and the
    /// recorder's line had it wrong, sixty lines apart, for as long as both have existed.
    /// </remarks>
    private static int? ResourceTeam(EntityState? resource, int entity) =>
        resource?.Integer(ResourceKey.Team[entity]);

    /// <summary>The local player's team, with the player resource found in <paramref name="entities"/>.</summary>
    internal static int? LocalTeam(EntityStateTable entities, int? recorderSlot) =>
        LocalTeam(entities, entities.OfClass(ResourceClass).FirstOrDefault(), recorderSlot);

    private static int? LocalTeam(EntityStateTable entities, EntityState? resource, int? recorderSlot) =>
        recorderSlot is { } recording && entities.TryGet(recording + 1, out EntityState? recorder)
            ? Coached(entities, recorder, resource) ?? PlayerTeam(recorder, resource)
            : null;

    /// <summary>A player's `GetTeamNumber()`: his own entity's `m_iTeamNum`, then the resource's copy when he sent none.</summary>
    /// <remarks>
    /// **The entity first, because that is all `GetTeamNumber()` reads** — `return m_iTeamNum;`
    /// (`c_baseentity.cpp:3894`), and `GetSkin` (`c_tf_player.cpp:7795`), `IsEnemyPlayer` (`:5391`, `:5402`) and the
    /// overhead icons all ask it. The resource's `m_iTeam` is a copy the server takes per `ResourceThink`, every 0.1 s
    /// (`player_resource.cpp:100`, `:132`), so it trails a team switch; preferring it drew B65, a BLU player in RED.
    /// The resource is kept only for an entity that has not stated its team.
    /// </remarks>
    private static int? PlayerTeam(EntityState player, EntityState? resource) =>
        First(player, TeamProperties) ?? ResourceTeam(resource, player.EntityIndex);

    /// <summary>A player's team and class as the client holds them, null for one never sent (<see cref="FirstStatedRoster"/>).</summary>
    internal static (int? Team, int? PlayerClass) Stated(EntityState player, EntityStateTable entities)
    {
        EntityState? resource = entities.OfClass(ResourceClass).FirstOrDefault();
        return (PlayerTeam(player, resource), resource?.Integer(ResourceKey.Class[player.EntityIndex]));
    }

    /// <summary>The table carrying the coaching pair, sent only to the local player.</summary>
    private const string CoachTable = "DT_TFLocalPlayerExclusive";

    /// <summary>Worldspawn's entity index.</summary>
    private const int WorldEntity = 0;

    /// <summary>
    /// The ground entity a predicted move leaves: the one he had where it ends on the ground, the world's where he had
    /// none, and none where it ends off it. *Interpolated*: the port's movement says only whether he is on the ground,
    /// not which entity its trace hit.
    /// </summary>
    /// <param name="networked">The ground entity before the move.</param>
    /// <param name="onGround">Whether the move ended on the ground.</param>
    /// <returns>The ground entity's index, or null for none.</returns>
    internal static int? PredictedGround(int? networked, bool onGround) => onGround ? networked ?? WorldEntity : null;

    /// <summary>Brings an angle into −180 to 180.</summary>
    /// <param name="degrees">Any angle, including one several turns out.</param>
    /// <returns>The same direction, expressed once.</returns>
    /// <remarks>
    /// **One direction must have one representation, or nothing can compare two of them.** The wire
    /// sends yaw as 0..360 and everything here stores (−180, 180]; a player's facing was measured
    /// held as 220.997 and −139.003 at once, which is the same direction and a full turn apart. Any
    /// comparison or interpolation across that boundary is then wrong by 360 — and the boundary is
    /// due south, where players spend a great deal of time.
    ///
    /// Internal so the invariant can be asserted over the whole circle rather than at the one value
    /// somebody happened to measure. A wrap defect lives at a boundary, and a single example never
    /// sits on one.
    /// </remarks>
    internal static float NormalizeAngle(float degrees) => Normalize(degrees);

    private static float Normalize(float degrees)
    {
        float wrapped = degrees % 360f;

        if (wrapped > 180f)
        {
            wrapped -= 360f;
        }
        else if (wrapped < -180f)
        {
            wrapped += 360f;
        }

        return wrapped;
    }

    private static int? First(EntityState player, string[] keys)
    {
        foreach (string key in keys)
        {
            if (player.Integer(key) is { } value)
            {
                return value;
            }
        }

        return null;
    }

    /// <summary>
    /// The overhead icons' frame-wide inputs (B765): whom the recorder's nemeses are (`m_bPlayerDominatingMe`), who is
    /// IT (`m_itHandle`), and whether a tournament hides the domination icons.
    /// </summary>
    internal static OverheadFrame OverheadFrameOf(
        EntityStateTable entities, int? recorderSlot, EntityState? rules, ServerConVars server) =>
        new(
            recorderSlot is { } local && entities.TryGet(local + 1, out EntityState? localPlayer) ? DominatingMe(localPlayer) : null,
            entities.Resolve(rules?.Integer(ItHandleProperty)),
            HidesDominationIcons(server));

    /// <summary>What one update hands a player's overhead icons (B765).</summary>
    internal static OverheadInputs OverheadInputsFor(
        EntityState player, EntityState? resource, int? recorderSlot, int? recorderTeam, OverheadFrame frame)
    {
        int slot = player.EntityIndex;
        int? team = PlayerTeam(player, resource);

        return new OverheadInputs(
            IsLocal: slot == recorderSlot + 1,
            Team: team,
            DisguiseTeam: player.DisguiseTeam(),
            IsEnemy: IsEnemyTeam(recorderTeam, team),
            Conditions: player.Conditions(),
            Alive: player.LifeState() is null or 0,
            HasCustomModel: player.CustomModel() is not null,
            Connected: resource?.Integer(ResourceKey.Connected[slot]) is > 0,
            NemesisOfLocal: OverheadEffects.Dominates(frame.Nemeses, slot),
            IsIt: frame.It == slot,
            HideDominationIcons: frame.HideDominationIcons,
            IsSpy: player.PlayerClass() == LoserState.Spy);
    }
}
