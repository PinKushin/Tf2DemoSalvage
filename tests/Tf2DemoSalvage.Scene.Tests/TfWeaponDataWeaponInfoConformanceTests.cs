using System.Collections.Generic;
using System.Text;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFWeaponInfo::Parse` (tf_weapon_parse.cpp:68-132), the keys weapon prediction reads.</summary>
public sealed class TfWeaponDataWeaponInfoConformanceTests
{
    private static readonly Dictionary<string, byte[]> Files = new()
    {
        ["scripts/tf_weapon_rocketlauncher.txt"] = Encoding.UTF8.GetBytes("""
            WeaponData
            {
                "clip_size" "4"
                "Damage" "90"
                "TimeFireDelay" "0.8"
                "TimeIdleEmpy" "0.25"
                "TimeReload" "0.92"
                "ProjectileType" "PROJECTILE_ROCKET"
                "Secondary_TimeFireDelay" "0.5"
                "Secondary_UseRapidFireCrits" "1"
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

        // `TimeIdleEmpy` is Valve's spelling (:75); AmmoPerShot 1 and SmackDelay 0.2 are the defaults (:79, :96).
        // `FStrEq` is case-insensitive (cdll_util.h:162), so "PROJECTILE_ROCKET" is `TF_PROJECTILE_ROCKET`, 2.
        (info.Primary.Damage, info.Primary.TimeFireDelay, info.Primary.TimeIdleEmpty, info.Primary.AmmoPerShot,
                info.Primary.SmackDelay, info.Primary.ProjectileType, info.MaxClip1, info.MaxClip2)
            .ShouldBe((90, 0.8f, 0.25f, 1, 0.2f, 2, 4, -1));
    }

    [Test]
    public void WeaponInfo_SecondaryKeys_InheritThePrimaryButTheFireDelayAndCrits()
    {
        TfWeaponScript info = new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFRocketLauncher", 3).ShouldNotBeNull();

        // Inherited: damage, idle-empty, reload, projectile (:108-122). Own: fire delay. Never inherited: rapid-fire crits (:120).
        (info.Secondary.Damage, info.Secondary.TimeIdleEmpty, info.Secondary.TimeReload, info.Secondary.ProjectileType,
                info.Secondary.TimeFireDelay, info.Secondary.UseRapidFireCrits, info.Primary.UseRapidFireCrits)
            .ShouldBe((90, 0.25f, 0.92f, 2, 0.5f, true, false));
    }

    /// <summary>
    /// A file the game cannot read is one it does not have: `LoadFromFile` failing skips the manifest
    /// (`weapon_parse.cpp:169`), and `ReadWeaponDataFromFileForSlot` failing leaves that weapon without an entry (`:179`).
    /// So an archive that throws on both leaves the precache done and the rocket launcher with no script. The control: the
    /// same files readable give it its script.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Precache_AFileTheArchivesCannotRead_IsAMiss(bool unreadable, bool found)
    {
        TfWeaponData data = new(path => unreadable && path.StartsWith("scripts/", System.StringComparison.Ordinal)
            ? throw new System.IO.IOException("locked")
            : Files.GetValueOrDefault(path));

        data.Precache();

        (data.WeaponInfo("CTFRocketLauncher", 3) is not null).ShouldBe(found);
    }

    [Test]
    public void WeaponInfo_SecondaryProjectileNone_KeepsThePrimarys()
    {
        TfWeaponScript info = new TfWeaponData(Files.GetValueOrDefault).WeaponInfo("CTFMinigun", 6).ShouldNotBeNull();

        // `g_szProjectileNames[0]` is "", so "projectile_none" matches nothing and the inherited value stays (:122-132).
        (info.Primary.ProjectileType, info.Secondary.ProjectileType).ShouldBe((1, 1));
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
