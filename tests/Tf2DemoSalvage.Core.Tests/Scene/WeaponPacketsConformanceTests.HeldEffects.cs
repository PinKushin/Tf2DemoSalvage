using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What a weapon's own `OnDataChanged` makes on it (B1310), from the packets.</summary>
public sealed partial class WeaponPacketsConformanceTests
{
    private const string Bow = "CTFCompoundBow", BowTable = "DT_WeaponCompoundBow", Alight = "m_bArrowAlight";
    private const string Rifle = "CTFSniperRifleClassic", RifleTable = "DT_TFSniperRifleClassic", Charging = "m_bCharging";
    private const string Cannon = "CTFParticleCannon", CannonTable = "DT_ParticleCannon", ChargeEffect = "m_iChargeEffect";
    private const string Pack = "CTFRocketPack", PackTable = "DT_TFWeaponRocketPack", Launched = "m_flInitLaunchTime";
    private const string Reset = "m_bResetParity", Weapons = "DT_TFWeaponBase";

    /// <summary>
    /// `CTFCompoundBow::OnDataChanged` (`tf_weapon_compound_bow.cpp:584-607`): alight, one flame on the weapon, another's name on the view model and
    /// one sound, however often it is told again; out, both stop.
    /// </summary>
    [Test]
    public void Apply_AnArrowLit_BurnsOnceUntilItIsOut()
    {
        Held held = new(Bow);
        held.Effects.ShouldBeEmpty("the control");

        held.Update((BowTable, Alight, 1));
        held.Update((BowTable, Alight, 1));
        held.Effects.ShouldBe([("flaming_arrow", "muzzle", null, false, false), ("v_flaming_arrow", null, "muzzle", false, false)]);
        held.List.OwnSounds.Select(static sound => (sound.Script, sound.FromWeapon)).ShouldBe([("ArrowLight", true)]);

        held.Update((BowTable, Alight, 0));
        held.Effects.ShouldBe([("flaming_arrow", "muzzle", null, true, false), ("v_flaming_arrow", null, "muzzle", true, false)]);
    }

    /// <summary>The holder's own shot put it out (`:169`): it stays out through an update that does not name it.</summary>
    [Test]
    public void Apply_AnArrowTheClientPutOut_StaysOutUntilOneIsSent()
    {
        Held held = new(Bow);
        held.Update((BowTable, Alight, 1));
        held.Gun.ArrowAlight = false;

        held.Update((BowTable, "m_bNoFire", 1));
        held.Effects.ShouldAllBe(static made => made.Stopped);

        held.Update((BowTable, Alight, 1));
        held.Effects.Count(static made => !made.Stopped).ShouldBe(2);
    }

    /// <summary>`WeaponReset` puts it out, before the same `OnDataChanged` asks (`:85-95`).</summary>
    [Test]
    public void Apply_AResetOfALitBow_PutsItOut()
    {
        Held held = new(Bow);
        held.Update((BowTable, Alight, 1));

        held.Update((Weapons, Reset, 1));

        held.Effects.ShouldAllBe(static made => made.Stopped);
    }

    /// <summary>`ManageChargeBeam` (`tf_weapon_sniperrifle.cpp:2047-2064`): one beam in its team's color while it charges, gone at once after.</summary>
    [TestCase(SceneTeams.Red, "tfc_sniper_charge_red")]
    [TestCase(SceneTeams.Blu, "tfc_sniper_charge_blue")]
    public void Apply_AClassicCharging_HasItsBeamAndThenNone(int team, string beam)
    {
        Held held = new(Rifle, ("DT_BaseEntity", "m_iTeamNum", team));
        held.Update((RifleTable, Charging, 1));
        held.Update((RifleTable, Charging, 1));
        held.Effects.ShouldBe([(beam, "laser", null, false, false), (beam, null, "laser", false, false)]);

        held.Update((RifleTable, Charging, 0));

        held.Effects.ShouldAllBe(static made => made.Stopped && made.Removed);
    }

    /// <summary>
    /// `CTFParticleCannon::OnDataChanged` (`tf_weapon_particle_cannon.cpp:365-378`): once for each change of the count, in the hand of one alive, and
    /// kept for when it is in his hand; in his team's colors.
    /// </summary>
    [Test]
    public void Apply_ACowManglersCharge_GlowsOnceForEach()
    {
        Held held = new(Cannon);
        held.Update((CannonTable, ChargeEffect, 1));
        held.Update((CannonTable, "m_flChargeBeginTime", 1));
        held.Effects.Select(static made => made.System).ShouldBe(["drg_cowmangler_muzzleflash_chargeup", "drg_cowmangler_muzzleflash_chargeup"]);

        held.Update((CannonTable, ChargeEffect, 2), ("DT_BaseCombatWeapon", "m_iState", 1));
        held.Effects.Count().ShouldBe(2, "it is put away");
        held.Update(("DT_BaseCombatWeapon", "m_iState", 2));
        held.Effects.Count().ShouldBe(4);

        held.Own(("DT_BasePlayer", "m_iHealth", 0));
        held.Update((CannonTable, ChargeEffect, 3));
        held.Effects.Count().ShouldBe(4, "he is dead");
    }

    /// <summary>
    /// `CTFFlareGun_Revenge::OnDataChanged` (`tf_weapon_flaregun.cpp:602-617`): the gun's own update finds more crits than its last did; one spent is
    /// none, and is remembered.
    /// </summary>
    [Test]
    public void Apply_AManmelterWithMoreCrits_PullsFlamesIn()
    {
        Held held = new("CTFFlareGun_Revenge");
        held.Own(("DT_TFPlayerShared", "m_iRevengeCrits", 1));
        held.Effects.ShouldBeEmpty("the gun is not told");

        held.Update(("DT_WeaponFlareGun", "m_flChargeBeginTime", 1));
        held.Effects.Select(static made => made.System).ShouldBe(["drg_manmelter_vacuum_flames", "drg_manmelter_vacuum_flames"]);
        held.List.WeaponSounds.Acts.ShouldContain(static act => act.Slot == "special1");

        held.Own(("DT_TFPlayerShared", "m_iRevengeCrits", 0));
        held.Update(("DT_WeaponFlareGun", "m_flChargeBeginTime", 0));
        held.Effects.Count().ShouldBe(2);

        held.Own(("DT_TFPlayerShared", "m_iRevengeCrits", 1));
        held.Update(("DT_WeaponFlareGun", "m_flChargeBeginTime", 1));
        held.Effects.Count().ShouldBe(4);
    }

    /// <summary>
    /// `CTFRocketPack::OnDataChanged` (`tf_weapon_rocketpack.cpp:268-303`): a trail at each of its pack's nozzles as he presses, two more as he goes
    /// and the time is 0 again, the first two stopped; and the last with his landing (`:351-365`), which another's does not end.
    /// </summary>
    [Test]
    public void Apply_ARocketPack_TrailsFromThePressToTheLanding()
    {
        (string?, string?, string?, bool, bool) left = ("rocketpack_exhaust", "charge_LA", null, false, false), right = left with { Item2 = "charge_RA" };
        Held held = new(Pack);
        held.Wear();
        held.Effects.ShouldBeEmpty("the control");

        held.Update((PackTable, Launched, 1));
        held.Effects.ShouldBe([left, right]);
        held.List.Particles.Created.ShouldAllBe(static made => made.Entity == Worn && made.WhoeverWatches);

        held.Update((PackTable, Launched, 0));
        held.Effects.ShouldBe([left with { Item4 = true }, right with { Item4 = true }, left, right]);

        held.List.BodiesHear(Landed(userId: 9));
        held.Effects.Count(static made => !made.Stopped).ShouldBe(2, "somebody else's");
        held.List.BodiesHear(Landed(userId: 7));
        held.Effects.ShouldAllBe(static made => made.Stopped);
    }

    /// <summary>`CleanupParticles` of a weapon taken away, whose pack may stay (`:310-317`).</summary>
    [Test]
    public void Remove_ARocketPackInTheAir_EndsItsTrails()
    {
        Held held = new(Pack);
        held.Wear();
        held.Update((PackTable, Launched, 1));

        held.Effects.Count(static made => !made.Stopped).ShouldBe(2, "the control");
        held.List.Remove(Weapon);

        held.List.Get(Worn).ShouldNotBeNull();
        held.Effects.ShouldAllBe(static made => made.Stopped);
    }

    /// <summary>`WeaponReset` of a pack (`:105-131`).</summary>
    [Test]
    public void Apply_AResetOfARocketPack_EndsItsTrails()
    {
        Held held = new(Pack);
        held.Wear();
        held.Update((PackTable, Launched, 1));

        held.Update((Weapons, Reset, 1), (PackTable, Launched, 0));

        held.Effects.ShouldBe([("rocketpack_exhaust", "charge_LA", null, true, false), ("rocketpack_exhaust", "charge_RA", null, true, false)]);
    }

    /// <summary>`GetParticleColor( 1 )` and `( 2 )` (`tf_weaponbase.cpp:6592-6634`, `tf_weaponbase.h:256-259`): his team's who holds it, not the gun's.</summary>
    [TestCase(SceneTeams.Red, 0.72f, 0.22f, 0.23f, 0.5f, 0.18f, 0.125f)]
    [TestCase(SceneTeams.Blu, 0.345f, 0.52f, 0.635f, 0.145f, 0.427f, 0.55f)]
    public void Apply_AGlowInColor_HasItsHoldersTwo(int team, float r, float g, float b, float r2, float g2, float b2)
    {
        foreach ((string className, string table, string field) in (ReadOnlySpan<(string, string, string)>)
            [(Cannon, CannonTable, ChargeEffect), ("CTFFlareGun_Revenge", "DT_WeaponFlareGun", "m_flChargeBeginTime")])
        {
            Held held = new(className, ("DT_BaseEntity", "m_iTeamNum", team == SceneTeams.Red ? SceneTeams.Blu : SceneTeams.Red));
            held.Own(("DT_BaseEntity", "m_iTeamNum", team), ("DT_TFPlayerShared", "m_iRevengeCrits", 1));

            held.Update((table, field, 1));

            held.List.Particles.Created.Select(static made => (made.CustomColours, made.ColourOne, made.ColourTwo)).Distinct()
                .ShouldBe([(true, (r, g, b), (r2, g2, b2))], className);
        }
    }

    /// <summary>A bow's fire stops and goes out (`UpdateOnRemove`, `tf_weapon_compound_bow.cpp:575-579`); a Classic's beam is gone at once (its destructor, `:1774-1784`).</summary>
    [TestCase(Bow, BowTable, Alight, false)]
    [TestCase(Rifle, RifleTable, Charging, true)]
    public void Remove_AWeaponThatGlows_EndsItsWay(string className, string table, string field, bool atOnce)
    {
        Held held = new(className);
        held.Update((table, field, 1));
        held.Effects.ShouldAllBe(static made => !made.Stopped && !made.Removed);

        held.List.Remove(Weapon);

        held.Effects.Count().ShouldBe(2);
        held.Effects.ShouldAllBe(made => made.Stopped && made.Removed == atOnce);
    }

    /// <summary>`CTFSniperRifleClassic::WeaponReset` (`tf_weapon_sniperrifle.cpp:1998-2004`) by the server's parity, whatever the last packet said of the charge.</summary>
    [Test]
    public void Apply_AResetOfAClassic_TakesItsBeam()
    {
        Held held = new(Rifle);
        held.Update((RifleTable, Charging, 1));

        held.Update((Weapons, Reset, 1));

        held.Effects.ShouldAllBe(static made => made.Removed);
    }

    /// <summary>With no `GetPlayerOwner()` nothing is asked or remembered (`tf_weapon_flaregun.cpp:606-607`): the crits are new to it once it has one.</summary>
    [Test]
    public void Apply_AManmelterWithNobody_WaitsForOne()
    {
        const int Nobody = 0x1FFFFF;
        Held held = new("CTFFlareGun_Revenge", ("DT_BaseCombatWeapon", "m_hOwner", Nobody));
        held.Own(("DT_TFPlayerShared", "m_iRevengeCrits", 1));
        held.Update(("DT_WeaponFlareGun", "m_flChargeBeginTime", 1));
        held.Effects.ShouldBeEmpty();

        held.Update(("DT_BaseCombatWeapon", "m_hOwner", Player | (Serial << 11)));

        held.Effects.Count().ShouldBe(2);
    }

    /// <summary>A pack without its `m_hExtraWearable` has nothing to trail from (`tf_weapon_rocketpack.cpp:276-284`), and is asked no more for that press.</summary>
    [Test]
    public void Apply_ARocketPackWithNoPackOnHisBack_TrailsNothing()
    {
        Held held = new(Pack);

        held.Update((PackTable, Launched, 1));
        held.Wear();

        held.Effects.ShouldBeEmpty();
    }

    /// <summary>`WeaponReset` of a pack nobody owns returns before it cleans up (`tf_weapon_rocketpack.cpp:108-110`).</summary>
    [Test]
    public void Apply_AResetOfARocketPackNobodyOwns_LeavesItsTrails()
    {
        const int Nobody = 0x1FFFFF;
        Held held = new(Pack);
        held.Wear();
        held.Update((PackTable, Launched, 1));

        held.Update((Weapons, Reset, 1), ("DT_BaseCombatWeapon", "m_hOwner", Nobody));

        held.Effects.ShouldAllBe(static made => !made.Stopped);
    }

    /// <summary>A Cow Mangler's count and its charge's start are each written only when sent: the holder's client writes both itself.</summary>
    [Test]
    public void Apply_ACowManglerToldOneOfTwo_KeepsTheOther()
    {
        Held held = new(Cannon);
        (held.Gun.ChargeEffect, held.Gun.ChargeBegan) = (3, 5f);

        held.Update((CannonTable, "m_flChargeBeginTime", 7));
        (held.Gun.ChargeEffect, held.Gun.ChargeBegan).ShouldBe((3, 7f));

        held.Gun.ChargeBegan = 9f;
        held.Update((CannonTable, ChargeEffect, 4));
        (held.Gun.ChargeEffect, held.Gun.ChargeBegan).ShouldBe((4, 9f));
    }

    private const int Worn = 71, UserId = 7;

    private static SceneGameEvent Landed(int userId) =>
        new(
            100, "rocketpack_landed", new Dictionary<string, object?> { ["userid"] = userId },
            new Dictionary<int, PlayerInfo> { [Player] = new("him", UserId, "a", Player, IsBot: false, IsSourceTv: false) }) { Read = 1 };
}
