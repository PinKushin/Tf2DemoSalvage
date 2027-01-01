using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Text;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests.Prediction;

/// <summary>
/// What a predicted shot or swing plays and draws (B945), which the server sends everyone but him: `PlayWeaponShootSound`
/// (`tf_weaponbase_gun.cpp:829-839`), `FireBullet`'s call of `FX_FireBullets` (`:492-507`), `DoFireEffects` (`:1008-1018`),
/// `UpdatePunchAngles` (`:473-485`), `GetWeaponSpread` (`:844-886`) and `PlaySwingSound` (`tf_weaponbase_melee.cpp:256-266`).
/// </summary>
public sealed partial class TfWeaponPredictionConformanceTests
{
    private const float Spread = 0.0675f;
    private const int PrecisionBit = RunePrecision - 96;

    /// <summary>A gun's script with a spread and a punch, and as many bullets as asked.</summary>
    private static TfWeaponData Guns(int bullets = 10, int punch = 0, string projectile = "projectile_bullet")
    {
        byte[] script = Encoding.UTF8.GetBytes($$"""
            WeaponData
            {
                "clip_size" "6"
                "primary_ammo" "TF_AMMO_PRIMARY"
                "secondary_ammo" "None"
                "TimeFireDelay" "0.625"
                "Damage" "6"
                "BulletsPerShot" "{{bullets}}"
                "Spread" "0.0675"
                "PunchAngle" "{{punch}}"
                "ProjectileType" "{{projectile}}"
            }
            """);
        byte[] unclipped = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(script).Replace("\"clip_size\" \"6\"", "\"clip_size\" \"-1\"", StringComparison.Ordinal));
        return new TfWeaponData(path => path.Contains("minigun", StringComparison.Ordinal) || path.Contains("sniperrifle", StringComparison.Ordinal) ? unclipped : script);
    }

    /// <summary>A command turned and placed, whose move left his eyes 65 above his origin.</summary>
    private static PredictedCommand Aimed(float now, int buttons = InAttack, int number = 5, float roll = 0f) =>
        new(0, (100f, 200f, 300f), Command: new UserCommand(number, 5, 10f, 20f, roll, 0f, 0f, 0f, (uint)buttons, 0, 0, 0, 0, 0, 0), CurTime: now)
        {
            EyeHeight = 65f,
        };

    /// <summary>
    /// `FX_FireBullets( this, entindex(), Weapon_ShootPosition(), EyeAngles() + GetPunchAngle(), GetWeaponID(), m_iWeaponMode,
    /// GetPredictionRandomSeed() &amp; 255, GetWeaponSpread(), …, IsCurrentAttackACrit() )`, and `WeaponSound( BURST )` for a
    /// crit or `SINGLE`. The client has no unsynced server seed (`baseentity_shared.h:121-128`).
    /// </summary>
    [TestCase(false, "single_shot")]
    [TestCase(true, "burst")]
    public void Run_AScattergunFiring_FiresFromHisEyesAndSounds(bool boosted, string slot)
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFScatterGun", reloadsSingly: true);
        player.Team = Blue;
        player.Conditions = boosted ? new PlayerConditions(1 << CritBoosted, 0, 0, 0, 0) : default;
        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate) >= 200);

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f, number: number), firstTime: true);

        OwnShot fired = list.OwnShots.ShouldHaveSingleItem();
        fired.FirstTime.ShouldBeTrue();
        (fired.Shot with { Own = null }).ShouldBe(new SceneShot(
            0, Player, (100f, 200f, 365f), 10f, 20f, 16, 0, SharedRandom.CommandSeed(number) & 255, Spread, boosted, new ShotShooter(Blue, WeaponIndex, null)));
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, slot)]);
    }

    /// <summary>
    /// A command run again: `te->CanPredict()` and the sound filter's prediction rules let nothing through
    /// (`c_recipientfilter.cpp:96-111`), but `FX_FireBullets` still runs and `tracerCount` still moves, so the shot is handed on.
    /// </summary>
    [Test]
    public void Run_AShotPredictedAgain_IsSilentAndMarked()
    {
        (ClientEntityList list, _, _, _) = Build("CTFScatterGun", reloadsSingly: true);

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f), firstTime: false);

        list.OwnShots.ShouldHaveSingleItem().FirstTime.ShouldBeFalse();
        list.OwnSounds.ShouldBeEmpty();
    }

    /// <summary>
    /// `FireNail` (`tf_weaponbase_gun.cpp:604-642`, B1032): one syringe from his eyes with an offset of (16, 6, -8), the pitch's spread drawn
    /// before the yaw's, from the stream the crit's roll left. Predicted again it is not dispatched (`c_te.cpp:140-143`), but it takes its round.
    /// </summary>
    [TestCase(true, false, 6f)]
    [TestCase(true, true, -6f)]
    [TestCase(false, false, 6f)]
    public void Run_ASyringeGunFiring_LeavesOneSyringe(bool firstTime, bool flipped, float aside)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFSyringeGun", reloadsSingly: false, clip: 5);
        player.Team = Blue;
        list.IntervalPerTick = 0.015f;

        new TfWeaponPrediction(Guns(projectile: "projectile_syringe"), hooks: null, items: null) { FlipViewModels = () => flipped }
            .Run(list, Aimed(10f), firstTime);

        weapon.Weapon.Clip1.ShouldBe(4);
        list.OwnShots.ShouldBeEmpty("it is no bullet");

        if (!firstTime)
        {
            list.OwnSyringes.ShouldBeEmpty();
            return;
        }

        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "single_shot")]);
        UniformRandomStream stream = new();
        stream.MoveTo(new RandomStreamPosition(list.RandomStream.Seed, list.RandomStream.Drawn - 2));
        (float pitch, float yaw) = (stream.RandomFloat(-1.5f, 1.5f), stream.RandomFloat(-1.5f, 1.5f));
        list.OwnSyringes.ShouldHaveSingleItem().ShouldBe(new OwnSyringe(
            Player, Blue, 667, 10f, new Vector3(100f, 200f, 365f), new Vector3(10f, 20f, 0f), new Vector3(16f, aside, -8f), (pitch, yaw), false));
        pitch.ShouldNotBe(yaw, "the control: the order can be told");
    }

    /// <summary>`GetSpreadAngles` draws three of `rand()` for `projectile_spread_angle`, beside the shot's two of vstdlib's stream, and `centerfire_projectile` 1 puts it in the middle.</summary>
    [Test]
    public void Run_ASyringeGunWithItsOwnSpread_DrawsItsAnglesFirst()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFSyringeGun", reloadsSingly: false, clip: 5);
        list.IntervalPerTick = 0.015f;

        new TfWeaponPrediction(Guns(projectile: "projectile_syringe"), OwnAttribute(player, "projectile_spread_angle", 4f), items: null)
            .Run(list, Aimed(10f), firstTime: true);

        UniformRandomStream stream = new();
        stream.MoveTo(new RandomStreamPosition(list.RandomStream.Seed, list.RandomStream.Drawn - 2));
        OwnSyringe fired = list.OwnSyringes.ShouldHaveSingleItem();

        // `rand()` from the start: 41, 18467 and 6334, the three numbers every program of Microsoft's that seeds nothing draws first.
        const float Most = 32767f;
        Vector3.Distance(fired.Angles, new Vector3(10f - 4f + (41 / Most * 8f), 20f - 4f + (18467 / Most * 8f), 0f)).ShouldBeLessThan(0.00001f);
        list.Rand(0f, Most).ShouldBe(26500f, 0.01f, "the fourth: three were drawn");
        fired.Spread.Pitch.ShouldBe(stream.RandomFloat(-1.5f, 1.5f));

        (list, player, _, _) = Build("CTFSyringeGun", reloadsSingly: false, clip: 5);
        list.IntervalPerTick = 0.015f;
        new TfWeaponPrediction(Guns(projectile: "projectile_syringe"), OwnAttribute(player, "centerfire_projectile", 1f), items: null)
            .Run(list, Aimed(10f), firstTime: true);
        list.OwnSyringes.ShouldHaveSingleItem().Offset.Y.ShouldBe(0f);
    }

    /// <summary>A refused command plays nothing: the port cannot say what the engine's left. The control is the test above it.</summary>
    [Test]
    public void Run_ARefusedShot_PlaysNothing()
    {
        // `last_shot_crits` with the boost on, which no shipped item has.
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRevolver", reloadsSingly: false);
        player.Conditions = default(PlayerConditions).With(PlayerConditions.CritBoosted, set: true);
        int clip = weapon.Weapon.Clip1;

        new TfWeaponPrediction(Guns(), OwnAttribute(player, "last_shot_crits", 1f), items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldBeEmpty();
        list.OwnSounds.ShouldBeEmpty();
        weapon.Weapon.Clip1.ShouldBe(clip);
    }

    /// <summary>
    /// The first bullet's `flVariance` (`tf_fx_shared.cpp:344-367`): with no `mult_spread_scale_first_shot`, 0 more than 0.25
    /// after the last shot for a gun of many bullets and more than 1.25 for one of one; 0.5 before that. The time is the shot
    /// BEFORE this one's, which this shot then replaces.
    /// </summary>
    [TestCase(10, 9.75f, 0.5f)]
    [TestCase(10, 9.5f, 0f)]
    [TestCase(1, 8.75f, 0.5f)]
    [TestCase(1, 8.5f, 0f)]
    public void Run_AShotAfterAPause_SendsItsFirstBulletDownTheMiddle(int bullets, float lastFire, float variance)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { LastFireTime = lastFire };

        new TfWeaponPrediction(Guns(bullets), hooks: null, items: null).Run(list, Aimed(10f), firstTime: true);

        OwnShotWeapon own = list.OwnShots.ShouldHaveSingleItem().Shot.Own.ShouldNotBeNull();
        (own.Bullets, own.FirstVariance).ShouldBe((bullets, variance));
        weapon.Weapon.LastFireTime.ShouldBe(10f);
    }

    /// <summary>
    /// The weapon's attributes in `FX_FireBullets`: `fixed_shot_pattern` (`tf_fx_shared.cpp:425-431`) and `mult_bullets_per_shot`,
    /// truncated into the int (`:303-306`). The hooks here add.
    /// </summary>
    [TestCase("fixed_shot_pattern", 1f, 10, true)]
    [TestCase("mult_bullets_per_shot", 2.9f, 12, false)]
    public void Run_AShotOfAnItem_AsksItsAttributes(string attribute, float value, int bullets, bool pattern)
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFScatterGun", reloadsSingly: true);

        new TfWeaponPrediction(Guns(), OwnAttribute(player, attribute, value), items: null).Run(list, Aimed(10f), firstTime: true);

        OwnShotWeapon own = list.OwnShots.ShouldHaveSingleItem().Shot.Own.ShouldNotBeNull();
        (own.Bullets, own.FixedPattern).ShouldBe((bullets, pattern));
    }

    /// <summary>
    /// `GetWeaponSpread`: the script's, `mult_spread_scale`, the precision rune's tenth, and the shot count's growth from 1.125 at
    /// the second shot to 1.5 at the sixth under `mult_spread_scales_consecutive`, whose own value scales nothing (`:873-882`).
    /// The hooks add. The count then moves on.
    /// </summary>
    [TestCase(null, 0f, false, 0, Spread)]
    [TestCase("mult_spread_scale", 0.5f, false, 0, Spread + 0.5f)]
    [TestCase(null, 0f, true, 0, Spread * 0.1f)]
    [TestCase("mult_spread_scales_consecutive", 1f, false, 0, Spread)]
    [TestCase("mult_spread_scales_consecutive", 1f, false, 1, Spread * 1.125f)]
    [TestCase("mult_spread_scales_consecutive", 1f, false, 3, Spread * 1.3125f)]
    [TestCase(null, 0f, false, 3, Spread)]
    public void Run_AShot_SpreadsByItsItemRuneAndCount(string? attribute, float value, bool precision, int shots, float spread)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true);
        weapon.ConsecutiveShots = shots;
        player.Conditions = precision ? new PlayerConditions(0, 0, 0, 1 << PrecisionBit, 0) : default;

        new TfWeaponPrediction(Guns(), attribute is null ? null : OwnAttribute(player, attribute, value), items: null)
            .Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldHaveSingleItem().Shot.Spread.ShouldBe(spread, 0.000001f);
        weapon.ConsecutiveShots.ShouldBe(shots + 1);
    }

    /// <summary>
    /// `CTFWeaponBase::Reload` (`tf_weaponbase.cpp:1810`) and an elapsed idle (`:2793`) put `m_iConsecutiveShots` back to 0; an
    /// idle not yet due leaves it.
    /// </summary>
    [TestCase(1 << 13, 6, 20f, 0)]
    [TestCase(0, 6, 5f, 0)]
    [TestCase(0, 6, 20f, 4)]
    public void Run_AReloadOrAnIdle_ForgetsTheShotCount(int buttons, int clip, float idle, int left)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true, clip: clip);
        weapon.ConsecutiveShots = 4;
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = idle };

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f, buttons), firstTime: true);

        weapon.ConsecutiveShots.ShouldBe(left);
    }

    /// <summary>
    /// `ReloadSingly` (`tf_weaponbase.cpp:2030-2036`) and `DefaultReload` (`:2210-2216`) play `WeaponSound( RELOAD )` on the client
    /// for the classes whose `ShouldPlayClientReloadSound` is true (`tf_weapon_pistol.h:88`, `tf_weapon_flaregun.h:95`,
    /// `tf_weapon_particle_cannon.h:77`, `tf_weapon_raygun.h:68`), once a shell or a clip; the rest leave it to the view model's
    /// animation. A command run again is silent.
    /// </summary>
    [TestCase("CTFParticleCannon", true, true, true)]
    [TestCase("CTFRaygun", true, true, true)]
    [TestCase("CTFDRGPomson", true, true, true)]
    [TestCase("CTFFlareGun", false, true, true)]
    [TestCase("CTFPistol_ScoutPrimary", false, true, true)]
    [TestCase("CTFPistol_ScoutPrimary", false, false, false)]
    [TestCase("CTFRocketLauncher", true, true, false)]
    [TestCase("CTFScatterGun", true, true, false)]
    [TestCase("CTFShotgun_Soldier", true, true, false)]
    [TestCase("CTFSMG", false, true, false)]
    [TestCase("CTFRevolver", false, true, false)]
    public void Run_AReload_SoundsOnTheClientForFourWeapons(string className, bool reloadsSingly, bool firstTime, bool sounds)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly, clip: 0);
        weapon.Weapon = weapon.Weapon with { ReloadMode = reloadsSingly ? 1 : 0, Energy = 20f };

        Prediction().Run(list, Command(10f, 1 << 13), firstTime);

        (weapon.Sequence, list.OwnSounds.SequenceEqual(sounds ? [new OwnSound(WeaponIndex, "reload")] : [])).ShouldBe((ReloadLoop, true));
    }

    /// <summary>
    /// `CTFRevolver::GetWeaponSpread` (`tf_weapon_revolver.cpp:187-201`): an Ambassador (`set_weapon_mode` 1) is dead straight a
    /// second after its last shot, spreads in full at half a second, and half at three quarters. The stock revolver spreads in
    /// full. `m_flLastAccuracyCheck` is then this shot's time (`:157`).
    /// </summary>
    [TestCase(1f, 9f, 0f)]
    [TestCase(1f, 9.5f, Spread)]
    [TestCase(1f, 9.25f, Spread / 2f)]
    [TestCase(0f, 9f, Spread)]
    public void Run_ARevolverFiring_SpreadsByItsLastShot(float mode, float lastCheck, float spread)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRevolver", reloadsSingly: false);
        weapon.WeaponLocal = weapon.WeaponLocal with { LastAccuracyCheck = lastCheck };

        new TfWeaponPrediction(Guns(1), OwnAttribute(player, "set_weapon_mode", mode), items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldHaveSingleItem().Shot.Spread.ShouldBe(spread, 0.000001f);
        weapon.WeaponLocal.LastAccuracyCheck.ShouldBe(10f);
    }

    /// <summary>
    /// `CTFMinigun::GetWeaponSpread` (`tf_weapon_minigun.cpp:1019-1037`): 1.5 of the spread falling to 1 over the first second of
    /// firing, or of spinning past the 0.75 wind-up, whichever is longer. Its `PlayWeaponShootSound` is empty and it does no
    /// muzzle flash (`tf_weapon_minigun.h:78`, `:153`).
    /// </summary>
    [TestCase(null, null, 1.5f)]
    [TestCase(9.5f, null, 1.25f)]
    [TestCase(9f, null, 1f)]
    [TestCase(9.5f, 8.5f, 1.125f)]
    public void Run_AMinigunFiring_TightensOverItsFirstSecondInSilence(float? firingAt, float? windUpAt, float scale)
    {
        (ClientEntityList list, _, ClientEntity weapon, ClientEntity viewModel) = BuildMinigun(MinigunFiring);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { StartedFiringAt = firingAt, StartedWindUpAt = windUpAt };

        new TfWeaponPrediction(Guns(4), hooks: null, items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldHaveSingleItem().Shot.Spread.ShouldBe(Spread * scale, 0.000001f);
        weapon.WeaponUnpredicted.StartedFiringAt.ShouldBe(firingAt ?? 10f);
        list.OwnSounds.ShouldBeEmpty();
        (viewModel.MuzzleFlashParity, weapon.MuzzleFlashParity).ShouldBe((0, 0));
    }

    /// <summary>
    /// `WindUp` stamps the wind-up's start only when none stands (`tf_weapon_minigun.cpp:774-777`), and neither the start nor the spin
    /// moves it. A host that joined after it has none, and the attack `SharedAttack` set `TF_MINIGUN_SPINUP_TIME` later is sent
    /// (`:259-275`). Spinning unfired forgets the firing (`:415`).
    /// </summary>
    [TestCase(MinigunStarting, null, 10.5f, 9.75f)]
    [TestCase(MinigunStarting, 8f, 10.5f, 8f)]
    [TestCase(MinigunSpinning, 8f, 10f, 8f)]
    public void Run_AMinigunSpun_KnowsWhenItBegan(int state, float? windUpAt, float nextAttack, float began)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMinigun(state);
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = nextAttack, NextSecondaryAttack = 10f };
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { StartedFiringAt = 7f, StartedWindUpAt = windUpAt };

        new TfWeaponPrediction(Guns(4), hooks: null, items: null).Run(list, Aimed(10f, InAttack2), firstTime: true);

        (weapon.WeaponUnpredicted.StartedFiringAt, weapon.WeaponUnpredicted.StartedWindUpAt).ShouldBe((null, began));
    }

    /// <summary>
    /// A projectile weapon's client half is its sound and its flash (`FireRocket`, `FirePipeBomb`, `tf_weaponbase_gun.cpp:512-546`,
    /// `:647-649`): the projectile is the server's. `CPlayer::DoMuzzleFlash` (`baseplayer_shared.cpp:1771-1783`) raises every
    /// view model's parity and then the weapon's, two bits wide.
    /// </summary>
    [Test]
    public void Run_ARocketFired_SoundsAndFlashesWithNoBullet()
    {
        (ClientEntityList list, _, ClientEntity weapon, ClientEntity viewModel) = Build("CTFRocketLauncher", reloadsSingly: true);
        viewModel.MuzzleFlashParity = 3;

        new TfWeaponPrediction(Guns(projectile: "projectile_rocket"), hooks: null, items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldBeEmpty();
        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, "single_shot")]);
        (viewModel.MuzzleFlashParity, weapon.MuzzleFlashParity).ShouldBe((0, 1));
    }

    /// <summary>
    /// `CTFSniperRifle::PlayWeaponShootSound` (`tf_weapon_sniperrifle.cpp:437-456`): `SPECIAL3` for a rifle that gains by a full
    /// charge and has none. The hooks add to 1. The charge is read before the shot spends it.
    /// </summary>
    [TestCase(0f, 100f, "single_shot")]
    [TestCase(0.5f, 100f, "special3")]
    [TestCase(0.5f, 150f, "single_shot")]
    public void Run_ASniperRifleFired_SoundsByItsCharge(float bonus, float charge, string slot)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        player.Conditions = new PlayerConditions(Aiming | Zoomed, 0, 0, 0, 0);
        weapon.Weapon = weapon.Weapon with { ChargedDamage = charge };

        new TfWeaponPrediction(Guns(1), OwnAttribute(player, "sniper_full_charge_damage_bonus", bonus), items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnShots.ShouldHaveSingleItem().Shot.WeaponId.ShouldBe(17);
        list.OwnSounds.Where(static sound => sound.Switch is null).ShouldBe([new OwnSound(WeaponIndex, slot)], "but for the bell of a full charge");
    }

    /// <summary>`WeaponSound( EMPTY )` on the first trigger pull of an empty gun (`basecombatweapon_shared.cpp:1833-1837`), not within half a second of the last.</summary>
    [TestCase(9f, 1)]
    [TestCase(11f, 0)]
    public void Run_AnEmptyGunFired_ClicksOnce(float nextEmptySound, int clicks)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true, clip: 0, ammo: 0);
        weapon.WeaponLocal = weapon.WeaponLocal with { NextEmptySoundTime = nextEmptySound };

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f), firstTime: true);

        list.OwnSounds.ShouldBe(Enumerable.Repeat(new OwnSound(WeaponIndex, "empty"), clicks));
        list.OwnShots.ShouldBeEmpty();
    }

    /// <summary>`PlaySwingSound`: `BURST` for a crit, else `MELEE_MISS`, whether or not it goes on to hit.</summary>
    [TestCase(false, "melee_miss")]
    [TestCase(true, "burst")]
    public void Run_ASwing_SoundsAsItsCrit(bool boosted, string slot)
    {
        (ClientEntityList list, ClientEntity player, _, _) = BuildMelee();
        player.Conditions = boosted ? new PlayerConditions(1 << CritBoosted, 0, 0, 0, 0) : default;
        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate, MeleeMask) >= 1500);

        Prediction().Run(list, Command(10f, InAttack, number: number), firstTime: true);

        list.OwnSounds.ShouldBe([new OwnSound(WeaponIndex, slot)]);
        list.OwnShots.ShouldBeEmpty();
    }

    /// <summary>
    /// `Smack` once its time has passed (`tf_weaponbase_melee.cpp:374-389`), from his eyes along his view: 48 reach (72 for a sword's
    /// class or `is_a_sword`, 128 charging behind a shield), a cube of 18, both through his model's scale above 1. A run again finds
    /// `m_flSmackTime` spent, which is no predicted field.
    /// </summary>
    [TestCase("CTFShovel", null, 1f, false, 48f, 18f)]
    [TestCase("CTFShovel", "is_a_sword", 1f, false, 72f, 18f)]
    [TestCase("CTFShovel", null, 1.5f, false, 72f, 27f)]
    [TestCase("CTFShovel", null, 0.5f, false, 48f, 18f)]
    [TestCase("CTFShovel", null, 1f, true, 128f, 18f)]
    [TestCase("CTFKatana", null, 1f, false, 72f, 18f)]
    public void Run_ASwingLanding_SmacksFromHisEyes(string className, string? attribute, float scale, bool charging, float range, float half)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(className: className);
        player.Team = Blue;
        player.ModelScale = scale;
        player.Conditions = charging ? new PlayerConditions(1 << PlayerConditions.ShieldCharge, 0, 0, 0, 0) : default;
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 9.9f };
        TfWeaponPrediction prediction = new(Guns(), attribute is null ? null : OwnAttribute(player, attribute, 1f), items: null);

        prediction.Run(list, Aimed(10f, buttons: 0), firstTime: true);
        prediction.Run(list, Aimed(10f, buttons: 0), firstTime: false);

        OwnSmack smack = list.OwnSmacks.ShouldHaveSingleItem();
        (smack.Shooter, smack.Team, smack.Weapon, smack.Start).ShouldBe((Player, Blue, WeaponIndex, new Vector3(100f, 200f, 365f)));
        (smack.Range, smack.HalfExtent, smack.Wrench, smack.Sappers, smack.Sounds).ShouldBe((range, half, false, false, null));
        smack.Forward.Z.ShouldBe(-MathF.Sin(10f * MathF.PI / 180f), 0.0001f);
    }

    /// <summary>Before its time a swing has not landed.</summary>
    [Test]
    public void Run_ASwingStillInTheAir_SmacksNothing()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(className: "CTFShovel");
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 10.1f };

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f, buttons: 0), firstTime: true);

        list.OwnSmacks.ShouldBeEmpty();
    }

    /// <summary>`CTFWrench` looks for a building first, and `set_dmg_apply_to_sapper` for a sapped one.</summary>
    [TestCase("CTFWrench", null, true, false)]
    [TestCase("CTFFireAxe", "set_dmg_apply_to_sapper", false, true)]
    public void Run_ASwingLanding_SaysWhatItLooksForFirst(string className, string? attribute, bool wrench, bool sappers)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(className: className);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 9.9f };

        new TfWeaponPrediction(Guns(), attribute is null ? null : OwnAttribute(player, attribute, 1f), items: null)
            .Run(list, Aimed(10f, buttons: 0), firstTime: true);

        OwnSmack smack = list.OwnSmacks.ShouldHaveSingleItem();
        (smack.Wrench, smack.Sappers).ShouldBe((wrench, sappers));
    }

    /// <summary>`CTFSlap::GetShootSound` (`tf_weapon_slap.cpp:231-243`): the open hand, then the back of it, by `m_bFirstHit` as the smack starts.</summary>
    [TestCase(true, "Weapon_Slap.OpenHand")]
    [TestCase(false, "Weapon_Slap.BackHand")]
    public void Run_AHotHandLanding_NamesItsHand(bool first, string sound)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(className: "CTFSlap");
        weapon.Weapon = weapon.Weapon with { FirstHit = first };
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 9.9f };

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f, buttons: 0), firstTime: true);

        list.OwnSmacks.ShouldHaveSingleItem().Sounds.ShouldBe((sound, sound + "HitWorld"));
    }

    /// <summary>
    /// The punch: `UpdatePunchAngles` takes `SharedRandomInt( "ShotgunPunchAngle", punch - 1, punch + 1 )` off the pitch after the
    /// shot, so only the next one leaves along it, decayed by that command's `DecayPunchAngle` (`gamemovement.cpp:1211-1241`): with
    /// no velocity the angle stays for one command, and the spring gives it `-angle · 65 · frametime`.
    /// </summary>
    [Test]
    public void Run_AShotWithAPunch_TurnsTheNextShotByWhatIsLeft()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true);
        list.IntervalPerTick = 0.015f;
        TfWeaponPrediction prediction = new(Guns(punch: 3), hooks: null, items: null);
        float kick = SharedRandom.RandomInt(SharedRandom.CommandSeed(5), "ShotgunPunchAngle", 2, 4);

        prediction.Run(list, Aimed(10f), firstTime: true);
        list.OwnShots.ShouldHaveSingleItem().Shot.Pitch.ShouldBe(10f);
        (player.PlayerNetworked.PunchAngle, player.PlayerNetworked.PunchVelocity).ShouldBe((new Vector3(-kick, 0f, 0f), Vector3.Zero));

        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 0f };
        prediction.Run(list, Aimed(11f), firstTime: true);
        list.OwnShots[1].Shot.Pitch.ShouldBe(10f - kick);
        player.PlayerNetworked.PunchVelocity.X.ShouldBe(kick * 0.975f, 0.0001f);
    }

    /// <summary>
    /// `PlayerRoughLandingEffects` (`gamemovement.cpp:4001-4006`) sets the punch's roll and caps its pitch at 8, in the move, before
    /// the weapon fires; and a punch too small to matter is cleared (`:1236-1240`).
    /// </summary>
    [Test]
    public void Run_AShotFromALanding_LeavesRolled()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFScatterGun", reloadsSingly: true);
        player.PlayerNetworked = player.PlayerNetworked with { PunchAngle = new Vector3(20f, 0f, 0f) };

        new TfWeaponPrediction(Guns(), hooks: null, items: null)
            .Run(list, Aimed(10f, roll: 1f) with { LandingPunchRoll = 6.5f }, firstTime: true);

        SceneShot shot = list.OwnShots.ShouldHaveSingleItem().Shot;
        (shot.Pitch, shot.Own.ShouldNotBeNull().Roll).ShouldBe((18f, 7.5f));
    }

    /// <summary>`ParticleTracerCallback`'s `vright` is his view's, which the punch does not turn (`fx_tracer.cpp:163-168`).</summary>
    [Test]
    public void Run_AShotWithAPunch_KeepsHisViewsRight()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFScatterGun", reloadsSingly: true);
        player.PlayerNetworked = player.PlayerNetworked with { PunchAngle = new Vector3(0f, 90f, 0f) };

        new TfWeaponPrediction(Guns(), hooks: null, items: null).Run(list, Aimed(10f), firstTime: true);

        Vector3 right = list.OwnShots.ShouldHaveSingleItem().Shot.Own.ShouldNotBeNull().ViewRight;
        right.X.ShouldBe(MathF.Sin(20f * MathF.PI / 180f), 0.0001f);
        right.Y.ShouldBe(-MathF.Cos(20f * MathF.PI / 180f), 0.0001f);
    }
}
