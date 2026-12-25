using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests.Prediction;

/// <summary>
/// What the client alone plays for the recorder's launchers, jars and rifles beside the shot (B945): a detonation or its refusal,
/// a charge starting and stopping, a jar's toss, the upgraded shot of Mann vs. Machine, and the Machina's beam.
/// </summary>
public sealed partial class TfWeaponPredictionConformanceTests
{
    private const int Bomb = 60;
    private const string StickyCharge = "Weapon_StickyBombLauncher.ChargeUp", CannonCharge = "Weapon_LooseCannon.Charge";

    private static OwnSound Charging(string script, bool stops = false) =>
        new(WeaponIndex, string.Empty, script) { FromWeapon = true, Stops = stops };

    /// <summary>A demoman with his sticky launcher and one bomb of an age, 100 units before his eyes.</summary>
    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity Bomb) WithBomb(float age)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFPipebombLauncher", reloadsSingly: true, clip: 8);
        player.PlayerClass = 4;
        Place(player, new Vector3(100f, 200f, 300f));
        weapon.PipebombCount = 1;
        ClientEntity bomb = list.Create(Bomb);
        bomb.Launcher = WeaponIndex;
        bomb.ProjectileSpawnTime = 10f - age;
        (float x, float y, float z) = AngleVectors.Forward(10f, 20f);
        Place(bomb, new Vector3(100f, 200f, 365f) + (new Vector3(x, y, z) * 1000f));
        return (list, player, weapon, bomb);
    }

    private static void Place(ClientEntity entity, Vector3 at) => (entity.Origin[0], entity.Origin[1], entity.Origin[2]) = (at.X, at.Y, at.Z);

    /// <summary>
    /// `CTFPipebombLauncher::SecondaryAttack` (`tf_weapon_pipebomblauncher.cpp:428-469`): `SPECIAL3` when `DetonateRemotePipebombs`
    /// leaves none behind, `SPECIAL2` when one is younger than `GetLiveTime()`, 0.8 (`tf_weapon_grenade_pipebomb.cpp:1186-1210`), and
    /// nothing with no bomb out (`m_iPipebombCount`).
    /// </summary>
    [TestCase(1f, 1, 0f, "special3")]
    [TestCase(0.7f, 1, 0f, "special2")]
    [TestCase(1f, 0, 0f, null)]
    [TestCase(1f, 1, 0.5f, "special2")] // `sticky_arm_time`, here added
    public void Run_AStickyLaunchersDetonation_SoundsAsTheBombsGo(float age, int count, float armTime, string? slot)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = WithBomb(age);
        weapon.PipebombCount = count;

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "sticky_arm_time", armTime), items: null)
            .Run(list, Aimed(10f, InAttack2), firstTime: true);

        list.OwnSounds.ShouldBe(slot is null ? [] : [new OwnSound(WeaponIndex, slot)]);
    }

    /// <summary>A bomb gone off waits undrawn for the server to remove it, and holds back no detonation; another launcher's is not his.</summary>
    [TestCase(ClientEntity.NoDrawEffect, WeaponIndex)]
    [TestCase(0, OtherWeapon)]
    public void Run_AStickyLaunchersDetonation_AsksOnlyItsLiveBombs(int effects, int launcher)
    {
        (ClientEntityList list, _, _, ClientEntity bomb) = WithBomb(age: 0.1f);
        bomb.Effects = effects;
        bomb.Launcher = launcher;

        Prediction().Run(list, Aimed(10f, InAttack2), firstTime: true);

        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "special3")]);
    }

    /// <summary>`m_flLastDenySoundTime` (`:455-460`): the refusal sounds once a second, however long attack2 is held.</summary>
    [Test]
    public void Run_ADetonationRefusedAgain_IsSilentForASecond()
    {
        (ClientEntityList list, _, _, ClientEntity bomb) = WithBomb(age: 0f);
        TfWeaponPrediction prediction = Prediction();

        foreach (float now in (float[])[10f, 10.5f, 11f])
        {
            bomb.ProjectileSpawnTime = now;
            prediction.Run(list, Aimed(now, InAttack2), firstTime: true);
        }

        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "special2"), new OwnSound(WeaponIndex, "special2")]);
    }

    /// <summary>
    /// The Scottish Resistance (`set_detonate_mode` 1, `ModifyPipebombsInView`, `:585-655`) sets off a bomb within about 13 degrees
    /// of his crosshair, or within its damage radius of his feet, and denies the rest.
    /// </summary>
    [TestCase(0f, 1000f, "special3")]
    [TestCase(12f, 1000f, "special3")]
    [TestCase(14f, 1000f, "special2")]
    [TestCase(180f, 100f, "special3")]
    [TestCase(180f, 200f, "special2")]
    public void Run_AScottishResistancesDetonation_TakesTheBombInViewOrAtHisFeet(float aside, float distance, string slot)
    {
        (ClientEntityList list, ClientEntity player, _, ClientEntity bomb) = WithBomb(age: 1f);
        bool behind = aside > 90f;
        (float x, float y, float z) = AngleVectors.Forward(behind ? 0f : 10f, 20f + aside);
        Place(bomb, new Vector3(100f, 200f, behind ? 300f : 365f) + (new Vector3(x, y, z) * distance));

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "set_detonate_mode", 1f), items: null)
            .Run(list, Aimed(10f, InAttack2), firstTime: true);

        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, slot)]);
    }

    /// <summary>
    /// `TF_WEAPON_PIPEBOMB_LAUNCHER_CHARGE_SOUND` starts with the charge from the weapon (`:217`) and `LaunchGrenade` stops it
    /// (`:352`), after the shot's own sound.
    /// </summary>
    [Test]
    public void Run_AStickyCharge_SoundsUntilItIsLetGo()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFPipebombLauncher", reloadsSingly: true, clip: 8);
        player.PlayerClass = 4;

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);
        list.OwnSounds.ShouldBe([Charging(StickyCharge)]);

        Prediction().Run(list, Command(10.5f, 0), firstTime: true);
        list.OwnSounds.Skip(1).ShouldBe([new OwnSound(WeaponIndex, "single_shot"), Charging(StickyCharge, stops: true)]);
    }

    /// <summary>`TF_WEAPON_CANNON_CHARGE_SOUND`: as the fuse lights (`tf_weapon_grenadelauncher.cpp:194-203`), and until `PostFire`.</summary>
    [Test]
    public void Run_ALooseCannonsFuse_SoundsUntilItLaunches()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFCannon", reloadsSingly: true, clip: 4);
        TfWeaponPrediction prediction = new(Scripts(), OwnAttribute(player, "grenade_launcher_mortar_mode", 1f), items: null);

        prediction.Run(list, Command(10f, InAttack), firstTime: true);
        list.OwnSounds.ShouldBe([Charging(CannonCharge)]);

        prediction.Run(list, Command(10.5f, 0), firstTime: true);
        list.OwnSounds.Skip(1).ShouldBe([new OwnSound(WeaponIndex, "single_shot"), Charging(CannonCharge, stops: true)]);
    }

    /// <summary>
    /// A switch away holsters (`tf_weaponbase.cpp:1221`): the consecutive shots are forgotten, and a launcher charging goes quiet
    /// (`tf_weapon_pipebomblauncher.cpp:118-123`, `tf_weapon_grenadelauncher.cpp:131-134`). The controls: not charging, and run again.
    /// </summary>
    [TestCase("CTFPipebombLauncher", 9.5f, 0f, true, StickyCharge)]
    [TestCase("CTFCannon", 0f, 10.5f, true, CannonCharge)]
    [TestCase("CTFPipebombLauncher", 0f, 0f, true, null)]
    [TestCase("CTFPipebombLauncher", 9.5f, 0f, false, null)]
    [TestCase("CTFScatterGun", 9.5f, 0f, true, null)]
    public void Run_ASwitchAway_StopsTheChargeAndForgetsTheShots(string className, float charge, float detonate, bool firstTime, string? stopped)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = charge, DetonateTime = detonate };
        weapon.ConsecutiveShots = 4;

        Prediction().Run(list, Command(10f, 0, select: OtherWeapon), firstTime);

        weapon.ConsecutiveShots.ShouldBe(0);
        list.OwnSounds.ShouldBe(stopped is null ? [] : [Charging(stopped, stops: true)]);
    }

    /// <summary>
    /// `FireJar` sets `TossJarThink` a tenth of a second on (`tf_weapon_jar.cpp:133-139`), `TIME_TO_TICKS( curtime + 0.1 )`: at 0.015 a
    /// tick and 10 seconds, tick 673.
    /// </summary>
    [TestCase("CTFJar")]
    [TestCase("CTFCleaver")]
    public void Run_AJarThrown_TossesATenthOfASecondLater(string className)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: -1, ammo: 1);
        list.IntervalPerTick = 0.015f;

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        weapon.WeaponUnpredicted.TossTick.ShouldBe(673);
        list.OwnSounds.ShouldBeEmpty();
    }

    /// <summary>
    /// The think runs once its tick comes, here 0, whatever command brought it there, new or run again, and once only; its sound is
    /// the shot's, by the crit it was thrown with.
    /// </summary>
    [TestCase(0, false, true, "single_shot")]
    [TestCase(0, true, false, "burst")]
    [TestCase(1, false, true, null)]
    public void Run_AJarsTossDue_SoundsOnce(int due, bool crit, bool firstTime, string? slot)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFJar", reloadsSingly: false, clip: -1, ammo: 0);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { TossTick = due };
        weapon.WeaponLocal = weapon.WeaponLocal with { CurrentAttackIsCrit = crit };
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, 0), firstTime);
        prediction.Run(list, Command(10.015f, 0), firstTime);

        list.OwnSounds.ShouldBe(slot is null ? [] : [new OwnSound(WeaponIndex, slot)]);
    }

    /// <summary>
    /// `PlayUpgradedShootSound` (`tf_weaponbase.cpp:6681-6710`), where upgrades are in use: `RemapValClamped( mult_dmg, 1, 1.8, 1, 4 )`
    /// cut to a whole number, over the gun's own sound. The attribute here adds to 1.
    /// </summary>
    [TestCase("CTFScatterGun", 0.1f, 0, true, "Weapon_Upgrade.DamageBonus1")]
    [TestCase("CTFScatterGun", 0.4f, 0, true, "Weapon_Upgrade.DamageBonus2")]
    [TestCase("CTFScatterGun", 2f, 0, true, "Weapon_Upgrade.DamageBonus4")]
    [TestCase("CTFScatterGun", 0.4f, 2, false, "Weapon_Upgrade.DamageBonus2")]
    [TestCase("CTFScatterGun", 0.4f, 1, true, null)]
    [TestCase("CTFScatterGun", 0.4f, 0, false, null)]
    [TestCase("CTFScatterGun", 0f, 0, true, null)]
    [TestCase("CTFRevolver", 0.4f, 0, true, null)]
    public void Run_AShotWithMoreDamage_AddsItsUpgradeWhereUpgradesAre(string className, float damage, int forced, bool machine, string? upgrade)
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build(className, reloadsSingly: true);
        list.GameRules = new GameRulesState(0, 0, PowerupMode: false, MannVsMachine: machine, ForceUpgrades: forced);

        new TfWeaponPrediction(Guns(), OwnAttribute(player, "mult_dmg", damage), items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnSounds.Where(static own => own.Script is not null).ShouldBe(upgrade is null ? [] : [new OwnSound(WeaponIndex, string.Empty, upgrade)]);
        list.OwnSounds.Count(static own => own.Script is null).ShouldBe(1, "the gun's own");
    }

    /// <summary>
    /// `MaybeDrawRailgunBeam` (`tf_player_shared.cpp:10094-10140`): with `sniper_fires_tracer` or its hidden twin, in his weapon's team's
    /// color, from 60.9 ahead of his eyes, 13.1 to the gun's side and 15.1 down (`:10142-10162`). Level and looking along x, his
    /// right is -y. The control has no attribute.
    /// </summary>
    [TestCase("sniper_fires_tracer", 2, false, "dxhr_sniper_rail_red", -13.1f)]
    [TestCase("sniper_fires_tracer_HIDDEN", 3, false, "dxhr_sniper_rail_blue", -13.1f)]
    [TestCase("sniper_fires_tracer", 2, true, "dxhr_sniper_rail_red", 13.1f)]
    [TestCase("mult_dmg", 2, false, null, 0f)]
    public void Run_AMachinaFired_DrawsItsBeamFromBesideTheGun(string attribute, int team, bool flipped, string? system, float aside)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        player.Conditions = new PlayerConditions(Aiming | Zoomed, 0, 0, 0, 0);
        weapon.Team = team;
        PredictedCommand level = Command(10f, InAttack) with { EyeHeight = 65f };

        new TfWeaponPrediction(Guns(1), OwnAttribute(player, attribute, 1f), items: null) { FlipViewModels = () => flipped }
            .Run(list, level, firstTime: true);

        (string System, Vector3 From)? beam = list.OwnShots.ShouldHaveSingleItem().Shot.Own.ShouldNotBeNull().Beam;
        beam?.System.ShouldBe(system);
        (beam is null).ShouldBe(system is null);
        if (beam is { From: { } from })
        {
            Vector3.Distance(from, new Vector3(60.9f, aside, 65f - 15.1f)).ShouldBeLessThan(0.001f);
        }
    }

    /// <summary>
    /// `HandleNoScopeFireDeny` (`tf_weapon_sniperrifle.cpp:718-731`): `SPECIAL2` and a fizzle at the muzzle, once in half a second. The
    /// particle rule holds the fizzle back in a command run again.
    /// </summary>
    [TestCase(9f, true, 1, 1)]
    [TestCase(10.1f, true, 0, 0)]
    [TestCase(9f, false, 0, 0)]
    public void Run_ANoScopeRefused_FizzlesAtTheMuzzle(float quietUntil, bool firstTime, int sounds, int fizzles)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        weapon.WeaponLocal = weapon.WeaponLocal with { NextEmptySoundTime = quietUntil };
        weapon.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null) { LookupAttachment = static name => name == "muzzle" ? 1 : 0 };

        new TfWeaponPrediction(Guns(1), OwnAttribute(player, "sniper_only_fire_zoomed", 1f), items: null).Run(list, Aimed(10f), firstTime);

        list.OwnSounds.Count(static own => own.Slot == "special2").ShouldBe(sounds);
        list.Particles.Created.Count(static one => one.System == HitscanTracers.SniperFizzle).ShouldBe(fizzles);
        list.OwnShots.ShouldBeEmpty();
    }

    /// <summary>`FX_FireBullets`' weapon id is `GetWeaponID()`, the class's own (`tf_shareddefs.h`, `ETFWeaponType`).</summary>
    [TestCase("CTFShotgun", 12)]
    [TestCase("CTFShotgun_Soldier", 13)]
    [TestCase("CTFShotgun_HWG", 14)]
    [TestCase("CTFShotgun_Pyro", 15)]
    [TestCase("CTFScatterGun", 16)]
    [TestCase("CTFSMG", 19)]
    [TestCase("CTFPistol", 41)]
    [TestCase("CTFPistol_Scout", 42)]
    [TestCase("CTFRevolver", 43)]
    [TestCase("CTFShotgun_Revenge", 69)]
    [TestCase("CTFPistol_ScoutPrimary", 71)]
    [TestCase("CTFPistol_ScoutSecondary", 75)]
    [TestCase("CTFSodaPopper", 76)]
    [TestCase("CTFPEPBrawlerBlaster", 85)]
    [TestCase("CTFChargedSMG", 103)]
    public void Run_AGunFired_HandsItsOwnWeaponId(string className, int id)
    {
        (ClientEntityList list, _, _, _) = Build(className, reloadsSingly: false);

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldHaveSingleItem().Shot.WeaponId.ShouldBe(id);
    }

    /// <summary>
    /// `DecayPunchAngle` (`gamemovement.cpp:1211-1241`): the angle moves by the velocity; the velocity is damped by 9 a second, not
    /// below nothing, and pulled back by 65 a second, not over twice, of the NEW angle; the angle is then held to 89 (yaw 179). With
    /// both squares at most a thousandth, both are 0. *By hand:* at 0.02 of a second, 1 + 10 · 0.02 = 1.2, and
    /// 10 · 0.82 - 1.2 · 1.3 = 6.64.
    /// </summary>
    [TestCase(0.02f, 0, 1f, 10f, 1.2f, 6.64f)]
    [TestCase(0.1f, 0, 1f, 10f, 2f, -3f)] // the pull held to 2: 10 · 0.1 - 2 · 2
    [TestCase(0.2f, 0, 1f, 10f, 3f, -6f)] // the damping held to 0: 0 - 3 · 2
    [TestCase(0.02f, 0, 88f, 100f, 89f, -35f)] // 90, held; 82 - 90 · 1.3
    [TestCase(0.02f, 0, -88f, -100f, -89f, 35f)]
    [TestCase(0.02f, 1, 178f, 100f, 179f, -152f)]
    [TestCase(0.02f, 2, 88f, 100f, 89f, -35f)]
    [TestCase(0.02f, 0, 0.02f, 0.02f, 0f, 0f)]
    [TestCase(0.02f, 0, 0f, 0.1f, 0.002f, 0.0794f)] // still moving, though at rest
    public void Run_APunchedView_SpringsBack(float tick, int axis, float angle, float speed, float angleAfter, float speedAfter)
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFScatterGun", reloadsSingly: true);
        list.IntervalPerTick = tick;
        Vector3 along = new(axis == 0 ? 1f : 0f, axis == 1 ? 1f : 0f, axis == 2 ? 1f : 0f);
        player.PlayerNetworked = player.PlayerNetworked with { PunchAngle = along * angle, PunchVelocity = along * speed };

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f, buttons: 0), firstTime: true);

        Vector3.Distance(player.PlayerNetworked.PunchAngle, along * angleAfter).ShouldBeLessThan(0.0001f);
        Vector3.Distance(player.PlayerNetworked.PunchVelocity, along * speedAfter).ShouldBeLessThan(0.001f);
    }
}
