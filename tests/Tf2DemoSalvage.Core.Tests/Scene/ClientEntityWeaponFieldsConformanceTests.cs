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
    /// The local player's weapon keeps its econ item, which its attribute hooks read (`CAttributeContainer::ApplyAttributeFloat`,
    /// `attribute_manager.cpp:730-745`), and he keeps his own attribute list; the control is a weapon another player owns.
    /// </summary>
    [TestCase(Player, 13, true)]
    [TestCase(Player + 1, null, false)]
    public void Apply_ALocalPlayersWeapon_KeepsItsEconItem(int localPlayer, int? definition, bool ownList)
    {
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
        table.Apply(player);
        table.Apply(weapon);
        packets.Apply([player, weapon], table, Clock);

        (list.Get(Weapon)!.Item?.DefinitionIndex, list.Get(Player)!.OwnAttributes is not null).ShouldBe((definition, ownList));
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
    /// a command's slot (`PreEntityPacketReceived`, `c_baseentity.cpp:4613-4639`); likewise the player's.
    /// </summary>
    [Test]
    public void RestorePredicted_NetworkedOnly_TakesOnlyTheSentHalf()
    {
        ClientEntity weapon = Received(Weapon, player: false);
        PredictedFields original = weapon.SavePredicted();
        weapon.Weapon.NextPrimaryAttack = 9f;
        weapon.WeaponLocal.InReload = true;

        weapon.RestorePredicted(original, PredictionCopy.NetworkedOnly);

        (weapon.Weapon.NextPrimaryAttack, weapon.WeaponLocal.InReload).ShouldBe((0f, true));
    }

    [Test]
    public void RestorePredicted_NonNetworkedOnlyOnAPlayer_TakesOnlyTheButtons()
    {
        ClientEntity player = Received(Player, player: true);
        PredictedFields original = player.SavePredicted();
        player.PlayerNetworked.NextAttack = 9f;
        player.PlayerLocal.Buttons = 1;

        player.RestorePredicted(original, PredictionCopy.NonNetworkedOnly);

        (player.PlayerNetworked.NextAttack, player.PlayerLocal.Buttons).ShouldBe((9f, 0));
    }
}
