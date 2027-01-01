using System.Collections.Generic;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The weapon and player fields prediction copies (B862, weapon prediction layer 2), as the receive leaves them. A TF
/// weapon's are `CBaseCombatWeapon`'s and `CTFWeaponBase`'s prediction data (`basecombatweapon_shared.cpp`,
/// `tf_weaponbase.cpp:231-248`); `m_iClip1` arrives plus one (`SendPropIntWithMinusOneFlag`); a field never sent keeps the
/// constructor's value (`m_iClip1 = -1`, `m_iPrimaryAmmoType = -1`, `m_iCurrentSeed = -1`). The player's are
/// `m_flNextAttack` and `m_iAmmo` (`C_BaseCombatCharacter`'s prediction data, `DT_BCCLocalPlayerExclusive`).
/// </summary>
public sealed class ClientEntityWeaponFieldsConformanceTests
{
    private const int Player = 3;
    private const int Weapon = 70;
    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static DecodedProperty Property(int index, string table, string name, PropertyValue value, SendPropType type = SendPropType.Int) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);

    private static ClientEntity Received(int index, bool player, params DecodedProperty[] properties)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: _ => player, tfWeapon: _ => !player);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity entity = new(index, 1, 5, EntityUpdateType.Enter, properties);
        table.Apply(entity);
        packets.Apply([entity], table, Clock);
        return list.Get(index)!;
    }

    [Test]
    public void Apply_ATfWeapon_TakesItsPredictedNetworkedFields()
    {
        ClientEntity weapon = Received(
            Weapon,
            player: false,
            Property(0, "DT_LocalActiveWeaponData", "m_flNextPrimaryAttack", PropertyValue.FromFloat(2.5f), SendPropType.Float),
            Property(1, "DT_LocalActiveWeaponData", "m_flTimeWeaponIdle", PropertyValue.FromFloat(3.25f), SendPropType.Float),
            Property(2, "DT_LocalWeaponData", "m_iClip1", PropertyValue.FromInt(7)),
            Property(3, "DT_LocalWeaponData", "m_iPrimaryAmmoType", PropertyValue.FromInt(1)),
            Property(4, "DT_BaseCombatWeapon", "m_iState", PropertyValue.FromInt(2)),
            Property(5, "DT_TFWeaponBase", "m_iReloadMode", PropertyValue.FromInt(3)),
            Property(6, "DT_TFWeaponBase", "m_bLowered", PropertyValue.FromInt(1)),
            Property(7, "DT_LocalTFWeaponData", "m_flReloadPriorNextFire", PropertyValue.FromFloat(1.75f), SendPropType.Float));

        WeaponSent sent = weapon.Weapon;
        (sent.NextPrimaryAttack, sent.TimeWeaponIdle, sent.Clip1, sent.PrimaryAmmoType, sent.State, sent.ReloadMode, sent.Lowered, sent.ReloadPriorNextFire)
            .ShouldBe((2.5f, 3.25f, 6, 1, 2, 3, true, 1.75f));
    }

    /// <summary>The control: a weapon whose local tables never arrived, as anyone's but the recorder's.</summary>
    [Test]
    public void Apply_ATfWeaponWithoutItsLocalData_KeepsTheConstructorsValues()
    {
        ClientEntity weapon = Received(Weapon, player: false);

        (weapon.Weapon.Clip1, weapon.Weapon.Clip2, weapon.Weapon.PrimaryAmmoType, weapon.Weapon.SecondaryAmmoType, weapon.WeaponLocal.CurrentSeed)
            .ShouldBe((-1, -1, -1, -1, -1));
    }

    /// <summary>
    /// `m_bReloadsSingly` is a constructor's value the wire never carries: false in `CBaseCombatWeapon`'s
    /// (`basecombatweapon_shared.cpp:76`), true in the shotgun's and the launchers' (`tf_weapon_shotgun.cpp:68`,
    /// `tf_weapon_rocketlauncher.cpp:159`, `tf_weapon_grenadelauncher.cpp:100`, `tf_weapon_pipebomblauncher.cpp:86`).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Apply_ATfWeapon_TakesItsClassesReloadsSingly(bool reloadsSingly)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, tfWeapon: _ => true, reloadsSingly: _ => reloadsSingly);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity entity = new(Weapon, 1, 5, EntityUpdateType.Enter, []);
        table.Apply(entity);
        packets.Apply([entity], table, Clock);

        list.Get(Weapon)!.WeaponLocal.ReloadsSingly.ShouldBe(reloadsSingly);
    }

    /// <summary>
    /// Every econ entity keeps its item, which its attribute hooks read (`CAttributeContainer::ApplyAttributeFloat`,
    /// `attribute_manager.cpp:730-745`) and its owner's `m_Providers` walk (D295): a TF weapon whoever owns it, and a
    /// wearable, which is no weapon but carries `CEconEntity`'s attribute container. A player keeps his own attribute list, whoever
    /// he is (`CAttributeContainerPlayer::ApplyAttributeFloat`, `:751-768`, B1305). The control is an entity with neither, which keeps no item.
    /// </summary>
    [TestCase(Player)]
    [TestCase(Player + 1)]
    public void Apply_AnEconEntity_KeepsItsItemWhoeverOwnsIt(int localPlayer)
    {
        const int Wearable = 71;
        const int Plain = 72;
        ClientEntityList list = new(_ => true) { LocalPlayer = localPlayer };
        ClientEntityPackets packets = new(list, _ => false, player: state => state.EntityIndex == Player, tfWeapon: state => state.EntityIndex == Weapon);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity player = new(Player, 1, 5, EntityUpdateType.Enter, []);
        DecodedEntity weapon = new(
            Weapon,
            1,
            5,
            EntityUpdateType.Enter,
            [
                Property(0, "DT_BaseCombatWeapon", "m_hOwner", PropertyValue.FromInt(Player | (5 << 11))),
                Property(1, "DT_ScriptCreatedItem", "m_iItemDefinitionIndex", PropertyValue.FromInt(13)),
            ]);
        DecodedEntity wearable = new(
            Wearable,
            2,
            5,
            EntityUpdateType.Enter,
            [
                Property(0, "DT_ScriptCreatedItem", "m_iItemDefinitionIndex", PropertyValue.FromInt(30)),
                Property(1, "DT_AttributeContainer", "m_iReapplyProvisionParity", PropertyValue.FromInt(1)),
            ]);
        DecodedEntity plain = new(Plain, 3, 5, EntityUpdateType.Enter, [Property(0, "DT_ScriptCreatedItem", "m_iItemDefinitionIndex", PropertyValue.FromInt(40))]);
        DecodedEntity[] all = [player, weapon, wearable, plain];
        foreach (DecodedEntity each in all)
        {
            table.Apply(each);
        }

        packets.Apply(all, table, Clock);

        (list.Get(Weapon)!.Item?.DefinitionIndex, list.Get(Wearable)!.Item?.DefinitionIndex, list.Get(Wearable)!.Item?.IsWeapon,
            list.Get(Plain)!.Item, list.Get(Player)!.OwnAttributes is not null)
            .ShouldBe((13, 30, false, null, true));
    }

    /// <summary>
    /// What the weapon machine's refusals read: a weapon's `m_nInspectStage` (`tf_weaponbase.cpp:208`), a player's
    /// `m_hOffHandWeapon` (`c_tf_player.cpp:3836`) and `m_nNumHealers` (`tf_player_shared.cpp:361`); the control is an
    /// update that sends none of them, which leaves -1, null and 0.
    /// </summary>
    [TestCase(true, 2, Weapon, 1)]
    [TestCase(false, -1, null, 0)]
    public void Apply_ThePlayerAndHisWeapon_TakeTheFieldsTheMachineRefusesOn(bool sent, int inspect, int? offHand, int healers)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: state => state.EntityIndex == Player, tfWeapon: state => state.EntityIndex == Weapon);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity weapon = new(Weapon, 1, 5, EntityUpdateType.Enter, sent ? [Property(0, "DT_TFWeaponBase", "m_nInspectStage", PropertyValue.FromInt(2))] : []);
        DecodedEntity player = new(
            Player,
            1,
            5,
            EntityUpdateType.Enter,
            sent
                ? [
                    Property(0, "DT_TFPlayer", "m_hOffHandWeapon", PropertyValue.FromInt(Weapon | (5 << 11))),
                    Property(1, "DT_TFPlayerShared", "m_nNumHealers", PropertyValue.FromInt(1)),
                ]
                : []);
        table.Apply(player);
        table.Apply(weapon);
        packets.Apply([player, weapon], table, Clock);

        (list.Get(Weapon)!.InspectStage, list.Get(Player)!.OffHandWeapon, list.Get(Player)!.NumHealers).ShouldBe((inspect, offHand, healers));
    }

    /// <summary>
    /// What `CTFWeaponBaseGun::PrimaryAttack` reads past the refusals (B862 layer 3a): the player's `m_iCritMult`
    /// (`tf_player_shared.cpp:362`), `m_flStealthNoAttackExpire` (`:337`), `m_bFeignDeathReady` (`:406`),
    /// `m_bHasPasstimeBall` (`:430`) and `m_bViewingCYOAPDA` (`c_tf_player.cpp:3834`); the weapon's
    /// `m_nKillComboCount` (`tf_weaponbase.cpp:206-209`) and `m_flObservedCritChance` (`:175`). None is in the prediction
    /// data (`:231-248`), so each is a plain field. The control sends none, which leaves the constructors' zeros.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Apply_ThePlayerAndHisWeapon_TakeTheFieldsTheAttackReads(bool sent)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: state => state.EntityIndex == Player, tfWeapon: state => state.EntityIndex == Weapon);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity weapon = new(
            Weapon,
            1,
            5,
            EntityUpdateType.Enter,
            sent
                ? [
                    Property(1, "DT_TFWeaponBase", "m_nKillComboCount", PropertyValue.FromInt(2)),
                    Property(2, "DT_LocalTFWeaponData", "m_flObservedCritChance", PropertyValue.FromFloat(0.125f), SendPropType.Float),
                    Property(3, "DT_TFWeaponBase", "m_iConsecutiveShots", PropertyValue.FromInt(5)),
                    Property(4, "DT_PipebombLauncherLocalData", "m_flChargeBeginTime", PropertyValue.FromFloat(9.25f), SendPropType.Float),
                    Property(5, "DT_WeaponMinigun", "m_iWeaponState", PropertyValue.FromInt(3)),
                ]
                : []);
        DecodedEntity player = new(
            Player,
            1,
            5,
            EntityUpdateType.Enter,
            sent
                ? [
                    Property(0, "DT_TFPlayerShared", "m_iCritMult", PropertyValue.FromInt(160)),
                    Property(1, "DT_TFPlayerSharedLocal", "m_flStealthNoAttackExpire", PropertyValue.FromFloat(7.5f), SendPropType.Float),
                    Property(2, "DT_TFPlayerShared", "m_bFeignDeathReady", PropertyValue.FromInt(1)),
                    Property(3, "DT_TFPlayerShared", "m_bHasPasstimeBall", PropertyValue.FromInt(1)),
                    Property(4, "DT_TFPlayer", "m_bViewingCYOAPDA", PropertyValue.FromInt(1)),
                    Property(5, "DT_TFPlayerShared", "m_iDecapitations", PropertyValue.FromInt(3)),
                    Property(6, "DT_TFPlayerShared", "m_iRevengeCrits", PropertyValue.FromInt(6)),
                    Property(7, "DT_TFPlayer", "m_bIsMiniBoss", PropertyValue.FromInt(1)),
                ]
                : []);
        table.Apply(player);
        table.Apply(weapon);
        packets.Apply([player, weapon], table, Clock);

        ClientEntity held = list.Get(Weapon)!;
        ClientEntity owner = list.Get(Player)!;
        (held.KillComboCount, held.ObservedCritChance, held.ConsecutiveShots, held.Weapon.ChargeBeginTime, held.Weapon.WeaponState)
            .ShouldBe(sent ? (2, 0.125f, 5, 9.25f, 3) : (0, 0f, 0, 0f, 0));
        (owner.CritMult, owner.StealthNoAttackExpire, owner.FeignDeathReady, owner.HasPasstimeBall, owner.ViewingCyoaPda, owner.Decapitations, owner.RevengeCrits)
            .ShouldBe(sent ? (160, 7.5f, true, true, true, 3, 6) : (0, 0f, false, false, false, 0, 0));
        owner.IsMiniBoss.ShouldBe(sent);
    }

    /// <summary>
    /// What a shot of his own reads (B945): `m_flLastFireTime` and `m_nMuzzleFlashParity` of the weapon, and his punch angle and
    /// its velocity, which `DT_Local` sends whole in one build and by element in another (`playerlocaldata.cpp:38-52`).
    /// `m_iConsecutiveShots` is networked and not predicted (`tf_weaponbase.cpp:209`), so the count his client has raised stands
    /// through an update without it, and one that carries it writes it over.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Apply_ThePlayerAndHisWeapon_TakeTheFieldsHisShotReads(bool whole)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: state => state.EntityIndex == Player, tfWeapon: state => state.EntityIndex == Weapon);
        EntityStateTable table = new(EntityBaselines.None);
        void Update(EntityUpdateType type, DecodedProperty[] weapon, DecodedProperty[] player)
        {
            DecodedEntity[] entities = [new(Player, 1, 5, type, player), new(Weapon, 1, 5, type, weapon)];
            foreach (DecodedEntity entity in entities)
            {
                table.Apply(entity);
            }

            packets.Apply(entities, table, Clock);
        }

        Update(
            EntityUpdateType.Enter,
            [
                Property(0, "DT_LocalTFWeaponData", "m_flLastFireTime", PropertyValue.FromFloat(8.5f), SendPropType.Float),
                Property(1, "DT_BaseAnimating", "m_nMuzzleFlashParity", PropertyValue.FromInt(2)),
                Property(2, "DT_TFWeaponBase", "m_iConsecutiveShots", PropertyValue.FromInt(1)),
            ],
            whole
                ? [
                    Property(0, "DT_Local", "m_vecPunchAngle", PropertyValue.FromVector(-3f, 1f, 6f), SendPropType.Vector),
                    Property(1, "DT_Local", "m_vecPunchAngleVel", PropertyValue.FromVector(4f, 5f, 7f), SendPropType.Vector),
                ]
                : [
                    Property(0, "DT_Local", "m_vecPunchAngle[0]", PropertyValue.FromFloat(-3f), SendPropType.Float),
                    Property(1, "DT_Local", "m_vecPunchAngle[1]", PropertyValue.FromFloat(1f), SendPropType.Float),
                    Property(2, "DT_Local", "m_vecPunchAngle[2]", PropertyValue.FromFloat(6f), SendPropType.Float),
                    Property(3, "DT_Local", "m_vecPunchAngleVel[0]", PropertyValue.FromFloat(4f), SendPropType.Float),
                    Property(4, "DT_Local", "m_vecPunchAngleVel[1]", PropertyValue.FromFloat(5f), SendPropType.Float),
                    Property(5, "DT_Local", "m_vecPunchAngleVel[2]", PropertyValue.FromFloat(7f), SendPropType.Float),
                ]);
        ClientEntity held = list.Get(Weapon)!;
        (held.Weapon.LastFireTime, held.MuzzleFlashParity).ShouldBe((8.5f, 2));
        (list.Get(Player)!.PlayerNetworked.PunchAngle, list.Get(Player)!.PlayerNetworked.PunchVelocity)
            .ShouldBe((new System.Numerics.Vector3(-3f, 1f, 6f), new System.Numerics.Vector3(4f, 5f, 7f)));

        held.ConsecutiveShots = 4;
        Update(EntityUpdateType.Delta, [Property(1, "DT_BaseAnimating", "m_nMuzzleFlashParity", PropertyValue.FromInt(3))], []);
        int kept = held.ConsecutiveShots;
        Update(EntityUpdateType.Delta, [Property(2, "DT_TFWeaponBase", "m_iConsecutiveShots", PropertyValue.FromInt(2))], []);

        (kept, held.ConsecutiveShots).ShouldBe((4, 2));
    }

    /// <summary>
    /// A flamethrower's `m_iWeaponState` and `m_flChargeBeginTime` (`DT_WeaponFlameThrower`, `tf_weapon_flamethrower.cpp:198-219`)
    /// land in the fields the minigun's and the sticky launcher's do; the control sends neither.
    /// </summary>
    [TestCase(true, 3, 4.5f)]
    [TestCase(false, 0, 0f)]
    public void Apply_AFlamethrower_TakesItsStateAndCharge(bool sent, int state, float charge)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: _ => false, tfWeapon: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity weapon = new(
            Weapon,
            1,
            5,
            EntityUpdateType.Enter,
            sent
                ? [
                    Property(0, "DT_WeaponFlameThrower", "m_iWeaponState", PropertyValue.FromInt(3)),
                    Property(1, "DT_WeaponFlameThrower", "m_flChargeBeginTime", PropertyValue.FromFloat(4.5f), SendPropType.Float),
                ]
                : [Property(0, "DT_TFWeaponBase", "m_iConsecutiveShots", PropertyValue.FromInt(1))]);
        table.Apply(weapon);
        packets.Apply([weapon], table, Clock);

        WeaponSent held = list.Get(Weapon)!.Weapon;
        (held.WeaponState, held.ChargeBeginTime).ShouldBe((state, charge));
    }

    /// <summary>
    /// A sniper rifle's `m_flChargedDamage` is predicted and sent to its owner (`DT_SniperRifleLocalData`,
    /// `tf_weapon_sniperrifle.cpp:59-65`, `:75-82`). Its `m_flUnzoomTime` and `m_flRezoomTime` are predicted and never sent,
    /// so they keep `Spawn`'s `ResetTimers` (`:168-195`): -1 each, which the cancelled rezoom's `m_flRezoomTime + 0.3` reads
    /// (`:313-319`). The control sends no charge.
    /// </summary>
    [TestCase(true, 37.5f)]
    [TestCase(false, 0f)]
    public void Apply_ASniperRifle_TakesItsChargeAndStartsItsZoomTimersAtMinusOne(bool sent, float charge)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: _ => false, tfWeapon: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity weapon = new(
            Weapon,
            1,
            5,
            EntityUpdateType.Enter,
            sent
                ? [Property(0, "DT_SniperRifleLocalData", "m_flChargedDamage", PropertyValue.FromFloat(37.5f), SendPropType.Float)]
                : [Property(0, "DT_TFWeaponBase", "m_iConsecutiveShots", PropertyValue.FromInt(1))]);
        table.Apply(weapon);
        packets.Apply([weapon], table, Clock);

        ClientEntity held = list.Get(Weapon)!;
        (held.Weapon.ChargedDamage, held.WeaponLocal.UnzoomTime, held.WeaponLocal.RezoomTime, held.WeaponLocal.RezoomAfterShot)
            .ShouldBe((charge, -1f, -1f, false));
    }

    /// <summary>
    /// A medigun's `m_bHealing`, `m_bAttacking`, `m_bChargeRelease` and `m_hHealingTarget` are predicted and sent to
    /// everyone (`DT_WeaponMedigun`, `tf_weapon_medigun.cpp:146-190`), its `m_flChargeLevel` in full to the owner and at 12
    /// bits to the rest (`:124-141`), and `m_nChargeResistType` is networked alone. The handle resolves through its serial
    /// (5 here, the weapon's own slot): a stale serial names nothing. `m_bCanChangeTarget` is predicted, never sent, and
    /// `WeaponReset`'s true (`:286`). The control sends none of them and keeps the constructor's values.
    /// </summary>
    [TestCase(0, true, 0.75f)]
    [TestCase(1, false, 0.5f)]
    [TestCase(2, false, 0f)]
    public void Apply_AMedigun_TakesItsHealingChargeAndTarget(int sent, bool resolved, float charge)
    {
        const int Handle = Weapon | (5 << 11);
        List<DecodedProperty> properties = sent switch
        {
            0 =>
            [
                Property(0, "DT_WeaponMedigun", "m_bHealing", PropertyValue.FromInt(1)),
                Property(1, "DT_WeaponMedigun", "m_bAttacking", PropertyValue.FromInt(1)),
                Property(2, "DT_WeaponMedigun", "m_bChargeRelease", PropertyValue.FromInt(1)),
                Property(3, "DT_WeaponMedigun", "m_hHealingTarget", PropertyValue.FromInt(Handle)),
                Property(4, "DT_WeaponMedigun", "m_nChargeResistType", PropertyValue.FromInt(2)),
                Property(5, "DT_LocalTFWeaponMedigunData", "m_flChargeLevel", PropertyValue.FromFloat(0.75f), SendPropType.Float),
            ],
            1 =>
            [
                Property(0, "DT_WeaponMedigun", "m_bHealing", PropertyValue.FromInt(1)),
                Property(1, "DT_WeaponMedigun", "m_bAttacking", PropertyValue.FromInt(1)),
                Property(2, "DT_WeaponMedigun", "m_bChargeRelease", PropertyValue.FromInt(1)),
                Property(3, "DT_WeaponMedigun", "m_hHealingTarget", PropertyValue.FromInt(Weapon | (4 << 11))),
                Property(4, "DT_WeaponMedigun", "m_nChargeResistType", PropertyValue.FromInt(2)),
                Property(5, "DT_TFWeaponMedigunDataNonLocal", "m_flChargeLevel", PropertyValue.FromFloat(0.5f), SendPropType.Float),
            ],
            _ => [Property(0, "DT_TFWeaponBase", "m_iConsecutiveShots", PropertyValue.FromInt(1))],
        };

        ClientEntity held = Received(Weapon, player: false, [.. properties]);

        bool on = sent != 2;
        (held.Weapon.Healing, held.Weapon.Attacking, held.Weapon.ChargeRelease, held.Weapon.ChargeLevel).ShouldBe((on, on, on, charge));
        (held.Weapon.HealingTarget, held.MedigunResistType, held.WeaponLocal.CanChangeTarget).ShouldBe((resolved ? Weapon : (int?)null, on ? 2 : 0, true));
    }

    /// <summary>
    /// A bow's `m_bNoFire` is predicted and sent to everyone (`DT_WeaponCompoundBow`, `tf_weapon_compound_bow.cpp:31-46`);
    /// the control sends another field and keeps the constructor's false (`:70`).
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Apply_ABow_TakesNoFire(bool sent, bool noFire)
    {
        ClientEntity bow = Received(
            Weapon,
            player: false,
            sent
                ? Property(0, "DT_WeaponCompoundBow", "m_bNoFire", PropertyValue.FromInt(1))
                : Property(0, "DT_WeaponCompoundBow", "m_bArrowAlight", PropertyValue.FromInt(1)));

        bow.Weapon.NoFire.ShouldBe(noFire);
    }

    /// <summary>
    /// A knife's `m_bReadyToBackstab` is predicted and sent (`DT_TFWeaponKnife`, `tf_weapon_knife.cpp:30-48`); the control
    /// sends another field and keeps the constructor's false (`:64`).
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Apply_AKnife_TakesReadyToBackstab(bool sent, bool ready)
    {
        ClientEntity knife = Received(
            Weapon,
            player: false,
            sent
                ? Property(0, "DT_TFWeaponKnife", "m_bReadyToBackstab", PropertyValue.FromInt(1))
                : Property(0, "DT_TFWeaponKnife", "m_bKnifeExists", PropertyValue.FromInt(1)));

        knife.Weapon.ReadyToBackstab.ShouldBe(ready);
    }

    /// <summary>
    /// A grenade launcher's `m_flDetonateTime` is predicted and sent (`DT_WeaponGrenadeLauncher`,
    /// `tf_weapon_grenadelauncher.cpp:50-67`), the Loose Cannon's fuse; the control sends another field and keeps 0.
    /// </summary>
    [TestCase(true, 11.5f)]
    [TestCase(false, 0f)]
    public void Apply_AGrenadeLauncher_TakesDetonateTime(bool sent, float detonate)
    {
        ClientEntity cannon = Received(
            Weapon,
            player: false,
            sent
                ? Property(0, "DT_WeaponGrenadeLauncher", "m_flDetonateTime", PropertyValue.FromFloat(11.5f), SendPropType.Float)
                : Property(0, "DT_WeaponGrenadeLauncher", "m_iGoalTube", PropertyValue.FromInt(1)));

        cannon.Weapon.DetonateTime.ShouldBe(detonate);
    }

    /// <summary>
    /// A flare gun's `m_flChargeBeginTime` is sent and not predicted (`DT_WeaponFlareGun`, `tf_weapon_flaregun.cpp:26-35`),
    /// the Manmelter's charge, which stops a flare gun's attack; the control sends no field and keeps 0.
    /// </summary>
    [TestCase(true, 7.5f)]
    [TestCase(false, 0f)]
    public void Apply_AFlareGun_TakesChargeBeginTime(bool sent, float charge)
    {
        ClientEntity flareGun = Received(
            Weapon,
            player: false,
            sent
                ? Property(0, "DT_WeaponFlareGun", "m_flChargeBeginTime", PropertyValue.FromFloat(7.5f), SendPropType.Float)
                : Property(0, "DT_WeaponGrenadeLauncher", "m_iGoalTube", PropertyValue.FromInt(1)));

        flareGun.ChargeBegan.ShouldBe(charge);
    }

    /// <summary>
    /// The Cow Mangler's `m_flChargeBeginTime` is sent and not predicted (`DT_ParticleCannon`,
    /// `tf_weapon_particle_cannon.cpp`'s tables): its charged shot's start; the control sends no field and keeps 0.
    /// </summary>
    [TestCase(true, 7.5f)]
    [TestCase(false, 0f)]
    public void Apply_AParticleCannon_TakesChargeBeginTime(bool sent, float charge)
    {
        ClientEntity cannon = Received(
            Weapon,
            player: false,
            sent
                ? Property(0, "DT_ParticleCannon", "m_flChargeBeginTime", PropertyValue.FromFloat(7.5f), SendPropType.Float)
                : Property(0, "DT_ParticleCannon", "m_iChargeEffect", PropertyValue.FromInt(1)));

        cannon.ChargeBegan.ShouldBe(charge);
    }

    /// <summary>
    /// The Classic's `m_bCharging` is sent and predicted (`DT_TFSniperRifleClassic`, `tf_weapon_sniperrifle.cpp`'s tables);
    /// the control sends 0 and reads false.
    /// </summary>
    [TestCase(1, true)]
    [TestCase(0, false)]
    public void Apply_AClassicSniperRifle_TakesCharging(int sent, bool charging)
    {
        ClientEntity rifle = Received(
            Weapon, player: false, Property(0, "DT_TFSniperRifleClassic", "m_bCharging", PropertyValue.FromInt(sent)));

        rifle.Weapon.Charging.ShouldBe(charging);
    }

    /// <summary>
    /// The Thermal Thruster's launch and toggle times are sent and predicted (`DT_TFWeaponRocketPack`,
    /// `tf_weapon_rocketpack.cpp:34-56`); each is its own property, so three distinct values tell them apart.
    /// </summary>
    [Test]
    public void Apply_AThermalThruster_TakesItsLaunchAndToggleTimes()
    {
        ClientEntity pack = Received(
            Weapon, player: false,
            Property(0, "DT_TFWeaponRocketPack", "m_flInitLaunchTime", PropertyValue.FromFloat(3f)),
            Property(1, "DT_TFWeaponRocketPack", "m_flLaunchTime", PropertyValue.FromFloat(4f)),
            Property(2, "DT_TFWeaponRocketPack", "m_flToggleEndTime", PropertyValue.FromFloat(-1f)));

        (pack.Weapon.InitLaunchTime, pack.Weapon.LaunchTime, pack.Weapon.ToggleEndTime).ShouldBe((3f, 4f, -1f));
    }

    /// <summary>
    /// The Hot Hand's `m_bFirstHit` is predicted and sent (`DT_TFWeaponSlap`, `tf_weapon_slap.cpp:34-50`): whether the
    /// next smack is the slap's first; the control sends another field and keeps false.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Apply_ASlap_TakesFirstHit(bool sent, bool firstHit)
    {
        ClientEntity slap = Received(
            Weapon,
            player: false,
            sent
                ? Property(0, "DT_TFWeaponSlap", "m_bFirstHit", PropertyValue.FromInt(1))
                : Property(0, "DT_TFWeaponSlap", "m_nNumKills", PropertyValue.FromInt(1)));

        slap.Weapon.FirstHit.ShouldBe(firstHit);
    }

    /// <summary>
    /// `m_Shared.m_bJumping` is predicted and sent to everyone (`DT_TFPlayerShared`, `tf_player_shared.cpp:360`, `:454`),
    /// and the sniper rifle reads it (`tf_weapon_sniperrifle.cpp:367-379`); the control sends another field, which leaves the constructor's false.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Apply_APlayer_TakesJumping(bool sent, bool jumping)
    {
        ClientEntity player = Received(
            Player,
            player: true,
            sent
                ? Property(0, "DT_TFPlayerShared", "m_bJumping", PropertyValue.FromInt(1))
                : Property(0, "DT_TFPlayerShared", "m_iCritMult", PropertyValue.FromInt(1)));

        player.PlayerNetworked.Jumping.ShouldBe(jumping);
    }

    /// <summary>
    /// `m_iNextMeleeCrit` (`tf_player_shared.cpp:380`) is networked and not predicted, so the `MELEE_NOCRIT` a predicted
    /// smack writes (`tf_weaponbase_melee.cpp:384`) is overwritten only by an update that carries the field; the control is
    /// a delta carrying another field, which leaves the smack's 0.
    /// </summary>
    [TestCase(true, 2)]
    [TestCase(false, 0)]
    public void Apply_ADeltaAfterAPredictedSmack_WritesTheNextMeleeCritOnlyWhenCarried(bool carried, int expected)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false, player: _ => true, tfWeapon: _ => false);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedProperty crit = Property(0, "DT_TFPlayerShared", "m_iNextMeleeCrit", PropertyValue.FromInt(2));
        DecodedEntity enter = new(Player, 1, 5, EntityUpdateType.Enter, [crit, Property(1, "DT_TFPlayerShared", "m_iCritMult", PropertyValue.FromInt(10))]);
        table.Apply(enter);
        packets.Apply([enter], table, Clock);
        list.Get(Player)!.NextMeleeCrit.ShouldBe(2);

        list.Get(Player)!.NextMeleeCrit = 0;
        DecodedEntity delta = new(Player, 1, 5, EntityUpdateType.Delta, [carried ? crit : Property(1, "DT_TFPlayerShared", "m_iCritMult", PropertyValue.FromInt(20))]);
        table.Apply(delta);
        packets.Apply([delta], table, Clock);

        list.Get(Player)!.NextMeleeCrit.ShouldBe(expected);
    }

    /// <summary>
    /// `CTFGameRulesProxy` carries `m_iRoundState` and `m_iWinningTeam` (`teamplayroundbased_gamerules.cpp:87-89`) and
    /// `m_bPowerupMode` and `m_nMatchGroupType` (`tf_gamerules.cpp:1536`) into the list, and that it exists, which is
    /// `TFGameRules()` being non-null; the control is the same table on another class, which leaves the list's rules
    /// untouched, with no proxy.
    /// </summary>
    [TestCase("CTFGameRulesProxy", 5, 3, true, 2, true)]
    [TestCase("CTFPlayer", 0, 0, false, -1, false)]
    public void Apply_TheGameRulesProxy_TakesTheRulesTheAttackReads(
        string className, int roundState, int winningTeam, bool powerup, int matchGroup, bool exists)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity rules = new(
            40,
            1,
            5,
            EntityUpdateType.Enter,
            [
                Property(0, "DT_TeamplayRoundBasedRules", "m_iRoundState", PropertyValue.FromInt(5)),
                Property(1, "DT_TeamplayRoundBasedRules", "m_iWinningTeam", PropertyValue.FromInt(3)),
                Property(2, "DT_TFGameRules", "m_bPowerupMode", PropertyValue.FromInt(1)),
                Property(3, "DT_TFGameRules", "m_nMatchGroupType", PropertyValue.FromInt(2)),
            ]);
        table.SetClassName(1, className);
        table.Apply(rules);
        packets.Apply([rules], table, Clock);

        list.GameRules.ShouldBe(new GameRulesState(roundState, winningTeam, powerup, matchGroup, exists));
    }

    /// <summary>
    /// Every entity carries `m_Collision`'s solid type and flags and `m_CollisionGroup` (`collisionproperty.cpp:388-389`,
    /// `c_baseentity.cpp:459`) into the list, which the host's movement trace reads (B450, D283 group G); the control is an
    /// entity whose collision never arrived, which holds none.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Apply_AnEntitysCollision_IsWhatTheMovementTraceReads(bool sent)
    {
        ClientEntityList list = new(_ => true);
        ClientEntityPackets packets = new(list, _ => false);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity door = new(
            60,
            1,
            5,
            EntityUpdateType.Enter,
            sent
                ?
                [
                    Property(0, "DT_CollisionProperty", "m_nSolidType", PropertyValue.FromInt(1)),
                    Property(1, "DT_CollisionProperty", "m_usSolidFlags", PropertyValue.FromInt(4)),
                    Property(2, "DT_BaseEntity", "m_CollisionGroup", PropertyValue.FromInt(15)),
                    Property(3, "DT_BaseEntity", "m_clrRender", PropertyValue.FromInt(0x40FFFFFF)),
                ]
                : []);
        table.SetClassName(1, "CBaseDoor");
        table.Apply(door);
        packets.Apply([door], table, Clock);

        list.Get(60).ShouldNotBeNull().Collision.ShouldBe(sent ? new SceneCollision(1, 4, 15) : null);
        list.Get(60)!.RenderAlpha.ShouldBe(sent ? (byte)0x40 : (byte)255);
    }

    /// <summary>
    /// A TF weapon is made with `m_flCritTokenBucket = tf_weapon_criticals_bucket_default` and `m_nCritChecks = 1`
    /// (`basecombatweapon_shared.cpp:104-105`): the server's value where it sent one, else the declared 300.
    /// </summary>
    [TestCase(null, 300f)]
    [TestCase("120", 120f)]
    public void Apply_ANewTfWeapon_FillsItsBucketFromTheConVar(string? sent, float bucket)
    {
        ServerConVars conVars = new();
        if (sent is not null)
        {
            conVars.Apply(new SetConVarMessage([new KeyValuePair<string, string>("tf_weapon_criticals_bucket_default", sent)]));
        }

        ClientEntityList list = new(_ => true) { ConVars = conVars };
        ClientEntityPackets packets = new(list, _ => false, tfWeapon: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity entity = new(Weapon, 1, 5, EntityUpdateType.Enter, []);
        table.Apply(entity);
        packets.Apply([entity], table, Clock);

        (list.Get(Weapon)!.WeaponCrits.TokenBucket, list.Get(Weapon)!.WeaponCrits.Checks).ShouldBe((bucket, 1));
    }

    [Test]
    public void Apply_APlayer_TakesNextAttackAndAmmo()
    {
        ClientEntity player = Received(
            Player,
            player: true,
            Property(0, "DT_BCCLocalPlayerExclusive", "m_flNextAttack", PropertyValue.FromFloat(4.5f), SendPropType.Float),
            Property(1, "m_iAmmo", "001", PropertyValue.FromInt(32)),
            Property(2, "m_iAmmo", "031", PropertyValue.FromInt(9)));

        (player.PlayerNetworked.NextAttack, player.PlayerNetworked.Ammo[0], player.PlayerNetworked.Ammo[1], player.PlayerNetworked.Ammo[31])
            .ShouldBe((4.5f, 0, 32, 9));
    }

    /// <summary>
    /// The copy restores each part by what the entity is: a weapon's networked fields from the original, its local ones from
    /// a command's slot (`PreEntityPacketReceived`, `c_baseentity.cpp:4613-4639`); likewise the player's. `m_vecNetworkOrigin`,
    /// `m_angNetworkAngles` and `m_vecVelocity` are networked (`FTYPEDESC_INSENDTABLE`, `:519`, `:520`, `:498`); `m_vecOrigin`
    /// and `m_angRotation` are not (`DEFINE_FIELD`, `:523`, `:524`).
    /// </summary>
    [Test]
    public void RestorePredicted_NetworkedOnly_TakesOnlyTheSentHalf()
    {
        ClientEntity weapon = Received(Weapon, player: false);
        PredictedSlot original = weapon.SavePredictedSlot();
        weapon.Weapon.NextPrimaryAttack = 9f;
        weapon.WeaponLocal.InReload = true;
        weapon.Cycle[0] = original.Fields.Cycle + 0.5f;
        (weapon.NetworkOrigin[0], weapon.NetworkAngles[1], weapon.Velocity[0], weapon.Origin[0], weapon.Angles[1]) = (7f, 5f, 6f, 8f, 4f);

        weapon.RestorePredicted(original, PredictionCopy.NetworkedOnly);

        weapon.ShouldSatisfyAllConditions(
            () => weapon.Cycle[0].ShouldBe(original.Fields.Cycle, "`m_flCycle`, `c_baseanimating.cpp:216`"),
            () => (weapon.Weapon.NextPrimaryAttack, weapon.WeaponLocal.InReload).ShouldBe((0f, true)),
            () => (weapon.NetworkOrigin[0], weapon.NetworkAngles[1], weapon.Velocity[0])
                .ShouldBe((original.NetworkOrigin.X, original.NetworkAngles.Y, original.Velocity.X)),
            () => (weapon.Origin[0], weapon.Angles[1]).ShouldBe((8f, 4f)));
    }

    [Test]
    public void RestorePredicted_NonNetworkedOnlyOnAPlayer_TakesTheButtonsOriginAndRotation()
    {
        ClientEntity player = Received(Player, player: true);
        PredictedSlot original = player.SavePredictedSlot();
        player.PlayerNetworked.NextAttack = 9f;
        player.PlayerLocal.Buttons = 1;
        player.Cycle[0] = original.Fields.Cycle + 0.5f;
        (player.NetworkOrigin[0], player.NetworkAngles[1], player.Velocity[0], player.Origin[0], player.Angles[1]) = (7f, 5f, 6f, 8f, 4f);

        player.RestorePredicted(original, PredictionCopy.NonNetworkedOnly);

        player.ShouldSatisfyAllConditions(
            () => player.Cycle[0].ShouldBe(original.Fields.Cycle + 0.5f, "a TF player's `m_flCycle` is private, `c_tf_player.cpp:3846`"),
            () => (player.PlayerNetworked.NextAttack, player.PlayerLocal.Buttons).ShouldBe((9f, 0)),
            () => (player.NetworkOrigin[0], player.NetworkAngles[1], player.Velocity[0]).ShouldBe((7f, 5f, 6f)),
            () => (player.Origin[0], player.Angles[1]).ShouldBe((original.Origin.X, original.Angles.Y)));
    }
}
