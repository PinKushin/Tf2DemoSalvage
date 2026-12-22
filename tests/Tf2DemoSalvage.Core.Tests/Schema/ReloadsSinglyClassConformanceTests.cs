using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Schema;

/// <summary>
/// Which weapon classes start with `m_bReloadsSingly` set, from the table chain. Every assignment in TF's source: true in
/// `CTFShotgun::CTFShotgun` (`tf_weapon_shotgun.cpp:68`), `CTFRocketLauncher` (`tf_weapon_rocketlauncher.cpp:159`),
/// `CTFGrenadeLauncher` (`tf_weapon_grenadelauncher.cpp:100`) and `CTFPipebombLauncher` (`tf_weapon_pipebomblauncher.cpp:86`);
/// false in `CTFCompoundBow`'s (`tf_weapon_compound_bow.cpp:71`), which runs after its base's; and the base's false
/// (`basecombatweapon_shared.cpp:76`). A subclass's table embeds its base's (`CREATE_SIMPLE_WEAPON_TABLE`,
/// `tf_weaponbase_gun.h:16`).
/// </summary>
public sealed class ReloadsSinglyClassConformanceTests
{
    private static readonly DemoSchema Weapons = new(
        [
            Table("DT_TFScatterGun", "DT_TFShotgun"),
            Table("DT_TFShotgun", "DT_TFWeaponBaseGun"),
            Table("DT_WeaponRocketLauncher_DirectHit", "DT_WeaponRocketLauncher"),
            Table("DT_WeaponRocketLauncher", "DT_TFWeaponBaseGun"),
            Table("DT_WeaponGrenadeLauncher", "DT_TFWeaponBaseGun"),
            Table("DT_WeaponCompoundBow", "DT_WeaponPipebombLauncher"),
            Table("DT_WeaponPipebombLauncher", "DT_TFWeaponBaseGun"),
            Table("DT_WeaponPistol", "DT_TFWeaponBaseGun"),
            Table("DT_TFWeaponBaseGun", "DT_TFWeaponBase"),
            Table("DT_TFWeaponBase", null),
        ],
        []);

    [TestCase("DT_TFShotgun", true)]
    [TestCase("DT_TFScatterGun", true)]
    [TestCase("DT_WeaponRocketLauncher_DirectHit", true)]
    [TestCase("DT_WeaponGrenadeLauncher", true)]
    [TestCase("DT_WeaponPipebombLauncher", true)]
    [TestCase("DT_WeaponCompoundBow", false)]
    [TestCase("DT_WeaponPistol", false)]
    [TestCase("DT_TFWeaponBase", false)]
    public void ReloadsSingly_AWeaponTable_IsItsConstructorsValue(string table, bool expected) =>
        SchemaClasses.ReloadsSingly(Weapons, table).ShouldBe(expected);

    private static SendTable Table(string name, string? parent) =>
        new(name, NeedsDecoder: false, parent is null ? [] : [new SendProperty(SendPropType.DataTable, "baseclass", 0, parent, 0f, 0f, 0, 0)]);
}
