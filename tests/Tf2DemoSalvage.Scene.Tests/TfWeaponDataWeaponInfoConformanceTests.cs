using System.Collections.Generic;
using System.Text;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFWeaponInfo::Parse` (tf_weapon_parse.cpp:68-132) and `FileWeaponInfo_t::Parse`'s `SoundData` (weapon_parse.cpp:20-38, 437-460).</summary>
public sealed class TfWeaponDataWeaponInfoConformanceTests
{
    private static readonly Dictionary<string, byte[]> Files = new()
    {
        ["scripts/tf_weapon_rocketlauncher.txt"] = Encoding.UTF8.GetBytes("""
            WeaponData
            {
                "clip_size" "4"
                "primary_ammo" "TF_AMMO_PRIMARY"
                "secondary_ammo" "None"
                "Damage" "90"
                "TimeFireDelay" "0.8"
                "TimeIdleEmpy" "0.25"
                "TimeReload" "0.92"
                "ProjectileType" "PROJECTILE_ROCKET"
                "Secondary_TimeFireDelay" "0.5"
                "Secondary_UseRapidFireCrits" "1"
                "SoundData"
                {
                    "single_shot" "Weapon_RPG.Single"
                    "burst" "Weapon_RPG.SingleCrit"
                }
            }
            """),
        ["scripts/tf_weapon_minigun.txt"] = Encoding.UTF8.GetBytes("""
            WeaponData
            {
                "item_flags" "1"
                "ITEM_FLAG_SELECTONEMPTY" "0"
                "ITEM_FLAG_NOAUTORELOAD" "1"
                "MeleeWeapon" "1"
                "ProjectileType" "projectile_bullet"
                "Secondary_ProjectileType" "projectile_none"
            }
            """),
    };

    [Test]
    public void WeaponInfo_PrimaryKeys_ReadTheirValuesAndDefaults()
    {
        TfWeaponScript info = new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFRocketLauncher", 3).ShouldNotBeNull();

        // `TimeIdleEmpy` is Valve's spelling (:75); Range 8192, AmmoPerShot 1, SmackDelay 0.2 are the defaults (:69, :79, :96).
        // `FStrEq` is case-insensitive (cdll_util.h:162), so "PROJECTILE_ROCKET" is `TF_PROJECTILE_ROCKET`, 2.
        (info.Primary.Damage, info.Primary.TimeFireDelay, info.Primary.TimeIdleEmpty, info.Primary.Range, info.Primary.AmmoPerShot,
                info.Primary.SmackDelay, info.Primary.ProjectileType, info.MaxClip1, info.MaxClip2, info.PrimaryAmmo, info.SecondaryAmmo)
            .ShouldBe((90, 0.8f, 0.25f, 8192f, 1, 0.2f, 2, 4, -1, 1, -1));
    }

    [Test]
    public void WeaponInfo_SecondaryKeys_InheritThePrimaryButTheCritsAndSpeed()
    {
        TfWeaponScript info = new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFRocketLauncher", 3).ShouldNotBeNull();

        // Inherited: damage, idle-empty, reload, projectile (:108-122). Own: fire delay. Never inherited: rapid-fire crits (:120).
        (info.Secondary.Damage, info.Secondary.TimeIdleEmpty, info.Secondary.TimeReload, info.Secondary.ProjectileType,
                info.Secondary.TimeFireDelay, info.Secondary.UseRapidFireCrits, info.Primary.UseRapidFireCrits)
            .ShouldBe((90, 0.25f, 0.92f, 2, 0.5f, true, false));
    }

    [Test]
    public void WeaponInfo_SecondaryProjectileNone_KeepsThePrimarys()
    {
        TfWeaponScript info = new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFMinigun", 6).ShouldNotBeNull();

        // `g_szProjectileNames[0]` is "", so "projectile_none" matches nothing and the inherited value stays (:122-132).
        (info.Primary.ProjectileType, info.Secondary.ProjectileType).ShouldBe((1, 1));
    }

    [Test]
    public void WeaponInfo_SoundData_IsByWeaponSoundCategory()
    {
        TfWeaponScript info = new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFRocketLauncher", 3).ShouldNotBeNull();

        (info.ShootSounds[(int)WeaponSound.SingleShot], info.ShootSounds[(int)WeaponSound.Burst], info.ShootSounds[(int)WeaponSound.Empty])
            .ShouldBe(("Weapon_RPG.Single", "Weapon_RPG.SingleCrit", string.Empty));
    }

    [Test]
    public void WeaponInfo_ItemFlags_TakeTheNumberThenTheNamedKeys()
    {
        TfWeaponData data = new(Files.GetValueOrDefault);
        TfWeaponScript minigun = data.WeaponInfo("CTFMinigun", 6).ShouldNotBeNull();
        TfWeaponScript rocket = data.WeaponInfo("CTFRocketLauncher", 3).ShouldNotBeNull();

        // `item_flags` 1 (SELECTONEMPTY), cleared by its named 0 and NOAUTORELOAD set by its named 1 (:392-405); a script
        // with neither is `ITEM_FLAG_LIMITINWORLD`, 8. `MeleeWeapon` is 0 by default (:413).
        (minigun.ItemFlags, minigun.MeleeWeapon, rocket.ItemFlags, rocket.MeleeWeapon).ShouldBe((TfWeaponScript.NoAutoReload, true, 8, false));
    }

    /// <summary>
    /// `W_Precache` runs `PrecacheFileWeaponInfoDatabase` at level start (`c_world.cpp:149`): every `file` in
    /// `scripts/weapon_manifest.txt`, by its base name, read and parsed then (`weapon_parse.cpp`,
    /// `ReadWeaponDataFromFileForSlot`), so a weapon's first frame reads no file. The control: without the precache the
    /// first question reads the rocket launcher's script.
    /// </summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Precache_TheManifestsScripts_LeavesNothingToReadAtTheFirstQuestion(bool precached, int readsAfter)
    {
        Dictionary<string, byte[]> files = new(Files)
        {
            ["scripts/weapon_manifest.txt"] = Encoding.UTF8.GetBytes("""
                weaponscripts
                {
                    "file" "scripts/tf_weapon_rocketlauncher.txt"
                    "file" "scripts/tf_weapon_minigun.txt"
                }
                """),
        };
        List<string> reads = [];
        TfWeaponData data = new(path =>
        {
            reads.Add(path);
            return files.GetValueOrDefault(path);
        });
        if (precached)
        {
            data.Precache();
        }

        int before = reads.Count;
        data.WeaponInfo("CTFRocketLauncher", 3).ShouldNotBeNull();

        (reads.Count - before).ShouldBe(readsAfter);
    }

    [Test]
    public void WeaponInfo_NoScript_IsNull()
    {
        new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFFlameThrower", 7).ShouldBeNull();
    }
}
