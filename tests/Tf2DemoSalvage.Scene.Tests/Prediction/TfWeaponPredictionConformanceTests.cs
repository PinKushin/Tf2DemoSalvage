using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests.Prediction;

/// <summary>
/// What `CPrediction::RunCommand` does to the local player's weapon (B862 layer 2c): `UpdateButtonState`
/// (`baseplayer_shared.cpp:752-765`), `CTFWeaponBase::ItemBusyFrame` (`tf_weaponbase.cpp:2377-2438`) and `ItemPostFrame`
/// (`:2443-2497`) over `CBaseCombatWeapon::ItemPostFrame` (`basecombatweapon_shared.cpp:1692-1821`), reloading
/// (`ReloadSingly` `:1935-2095`, `DefaultReload` `:2195-2243`, `SetReloadTimer` `:2266-2345`, `CheckReload`
/// `basecombatweapon_shared.cpp:2140-2192`, `CTFScatterGun::FinishReload` `tf_weapon_shotgun.cpp:414-428`) and
/// `WeaponIdle` (`tf_weaponbase.cpp:2758-2796`). Every expected value is traced through those bodies by hand.
/// </summary>
[TestFixture]
public sealed partial class TfWeaponPredictionConformanceTests
{
    private const int Player = 1, WeaponIndex = 10, OtherWeapon = 11, ViewModel = 20;
    private const int InAttack = 1 << 0, InAttack2 = 1 << 11;
    private const int PrimaryAmmo = 1;
    private const int Idle = 1, ReloadStart = 3, ReloadLoop = 4, ReloadFinish = 5;

    private static readonly Dictionary<string, (int Sequence, float Duration)> Sequences = new()
    {
        ["ACT_VM_IDLE"] = (Idle, 2f),
        ["ACT_RELOAD_START"] = (ReloadStart, 0.5f),
        ["ACT_VM_RELOAD"] = (ReloadLoop, 0.25f),
        ["ACT_RELOAD_FINISH"] = (ReloadFinish, 0.5f),
        ["ACT_VM_PRIMARYATTACK"] = (Fire, 0.4f),
        ["ACT_VM_HITCENTER"] = (HitCenter, 0.6f),
        ["ACT_VM_SWINGHARD"] = (SwingHard, 0.7f),
        ["ACT_VM_HITLEFT"] = (HitLeft, 0.6f),
        ["ACT_VM_HITRIGHT"] = (HitRight, 0.6f),
        ["ACT_VM_IDLE_SPECIAL"] = (14, 2f),
        ["ACT_MELEE_VM_IDLE"] = (15, 2f),
        ["ACT_MELEE_ALLCLASS_VM_IDLE"] = (16, 2f),
        ["ACT_VM_PULLBACK"] = (Pullback, 0.3f),
        ["ACT_VM_SECONDARYATTACK"] = (Spin, 0.5f),
        ["ACT_MP_ATTACK_STAND_POSTFIRE"] = (PostFire, 0.3f),
        ["ACT_BACKSTAB_VM_DOWN"] = (BackstabDown, 0.4f),
        ["ACT_BACKSTAB_VM_IDLE"] = (BackstabIdle, 2f),
        ["ACT_ITEM2_VM_SWINGHARD"] = (ArmSwingHard, 0.7f),
        ["ACT_ITEM2_VM_HITCENTER"] = (ArmHitCenter, 0.6f),
        ["ACT_SECONDARY_VM_ALTATTACK"] = (Shove, 0.5f),
    };

    private const int Shove = 25;
    private const int HitLeft = 12, HitRight = 13, Pullback = 17, Spin = 18, PostFire = 19, BackstabDown = 21, BackstabIdle = 22;
    private const int ArmSwingHard = 23, ArmHitCenter = 24;
    private const int ClassSpy = 8; // TF_CLASS_SPY

    // TF_COND_TAUNTING, TF_COND_MEDIGUN_UBER_BULLET_RESIST (tf_shareddefs.h:697, :748); WEAPON_IS_ACTIVE (shareddefs.h:298).
    private const int Taunting = 7, UberBulletResist = 58, WeaponIsActive = 2;

    // MinigunState_t (tf_weapon_minigun.h:27-35).
    private const int MinigunIdle = 0, MinigunStarting = 1, MinigunFiring = 2, MinigunSpinning = 3;

    // FlameThrowerState_t (tf_weapon_flamethrower.h).
    private const int FlameIdle = 0, FlameFiring = 2, FlameSecondary = 3;

    private const int Fire = 6, HitCenter = 7, SwingHard = 8, Damage = 6, Bullets = 10, MeleeDamage = 35;
    private const int MeleeCrit = 2; // MELEE_CRIT, tf_player_shared.h:53
    private const int CritBoosted = 11, KingBuffed = 113; // TF_COND_CRITBOOSTED, TF_COND_KING_BUFFED, tf_shareddefs.h
    private const int Red = 2, Blue = 3;

    // TF_COND_AIMING and TF_COND_ZOOMED's bits, TF_COND_SNIPERCHARGE_RAGE_BUFF (tf_shareddefs.h:690-691, :736); the haste
    // and precision runes' conditions, RUNE_HASTE's and RUNE_PRECISION's (TfAmmo.CarryingRuneType).
    private const int Aiming = 1 << 0, Zoomed = 1 << 1, SniperChargeRage = 46, RuneHaste = 91, RunePrecision = 96;

    /// <summary>
    /// A shot (`CTFWeaponBaseGun::PrimaryAttack`, `tf_weaponbase_gun.cpp:74-216`): the button's press resets the next attack
    /// to now, one shell leaves the clip (`RemoveProjectileAmmo`), the next attack waits the script's 0.625 through
    /// `ApplyFireDelay` (a king's buff takes a quarter off, `tf_weaponbase.cpp:1922-1925`), idle waits the fire animation's
    /// 0.4, a single reloader goes back to the reload's start, and the shot is counted. The Frontier Justice's
    /// `CTFShotgun_Revenge::PrimaryAttack` (`tf_weapon_shotgun.cpp:132-146`) is the shotgun's with no revenge crits and no
    /// crit boost, where `SetRevengeCrits( -1 )` clamps to the 0 it holds and changes no condition
    /// (`tf_player_shared.cpp:14472-14488`).
    /// </summary>
    [TestCase(false, 10.625f, "CTFShotgun_Soldier")]
    [TestCase(true, 10f + (0.625f * 0.75f), "CTFShotgun_Soldier")]
    [TestCase(false, 10.625f, "CTFShotgun_Revenge")]
    public void Run_AShotgunFiring_TakesAShellAndWaitsItsFireDelay(bool kingBuffed, float nextAttack, string className)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build(className, reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 1 };
        if (kingBuffed)
        {
            player.Conditions = new PlayerConditions(0, 0, 0, 1 << (KingBuffed - 96), 0);
        }

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.TimeWeaponIdle, weapon.Weapon.ReloadMode).ShouldBe((1, nextAttack, 10.4f, 0));
        (weapon.Sequence, viewModel.Sequence).ShouldBe((Fire, Fire));
    }

    /// <summary>
    /// `CTFPlayer::CanAttack` (`tf_player_shared.cpp:12208-12271`) saying no fires nothing, but the press already moved the
    /// next attack to now; the control is the same command uncloaked.
    /// </summary>
    [TestCase(true, 2, 10f)]
    [TestCase(false, 1, 10.625f)]
    public void Run_ACloakedSpyPressingAttack_FiresNothing(bool cloaked, int clip, float nextAttack)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        player.Conditions = cloaked ? new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0) : default;

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack).ShouldBe((clip, nextAttack));
    }

    public enum CritCase
    {
        Boosted,
        RoundWon,
        RoundLost,
        RandomCritsOff,
    }

    /// <summary>
    /// `CalcIsAttackCritical` (`tf_weaponbase.cpp:1526-1577`) before the roll: a round's winners crit, a boost crits, and with
    /// `tf_weapon_criticals 0` only a boost does. None of the four reaches the helper, so the bucket stays 300.
    /// </summary>
    [TestCase(CritCase.Boosted, true)]
    [TestCase(CritCase.RoundWon, true)]
    [TestCase(CritCase.RoundLost, false)]
    [TestCase(CritCase.RandomCritsOff, false)]
    public void Run_AShotBeforeTheRoll_IsCritAsTheRulesSay(CritCase crit, bool expected)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        player.Team = Red;
        Tf2DemoSalvage.Core.Net.ServerConVars conVars = new();
        conVars.Apply(new Tf2DemoSalvage.Core.Net.SetConVarMessage([new KeyValuePair<string, string>("tf_weapon_criticals", "0")]));
        list.ConVars = conVars;
        switch (crit)
        {
            case CritCase.Boosted:
                player.Conditions = new PlayerConditions(1 << CritBoosted, 0, 0, 0, 0);
                break;
            case CritCase.RoundWon:
                list.GameRules = new GameRulesState(5, Red, false);
                break;
            case CritCase.RoundLost:
                list.GameRules = new GameRulesState(5, Blue, false);
                break;
            default:
                break;
        }

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        // A lost round is `CanAttack`'s refusal: nothing fires and the flag keeps its false.
        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.WeaponCrits.TokenBucket, weapon.Weapon.Clip1).ShouldBe((expected, 300f, crit == CritCase.RoundLost ? 2 : 1));
    }

    /// <summary>
    /// The random roll (`CalcIsAttackCriticalHelper`, `tf_weaponbase.cpp:1605-1783`) for a single-shot weapon: 6 × 10 damage
    /// into the bucket (360), the stream reseeded with the command's seed XOR `( entindex() &lt;&lt; 8 ) | player`, a crit
    /// below 2% of 10000, one more check, and a crit's withdrawal of 60 × 3 × `RemapValClamped( 1 / 2, 0.1, 1, 1, 3 )`.
    /// The control is an observed crit chance above 0.02 + 0.1, which denies the crit before the bucket is asked.
    /// </summary>
    [TestCase(0f, true)]
    [TestCase(0.2f, false)]
    public void Run_ARollThatCrits_WithdrawsFromTheBucketUnlessTheObservedChanceIsHigh(float observed, bool crits)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        weapon.ObservedCritChance = observed;
        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate) < 200);
        int seed = Tf2DemoSalvage.Core.Primitives.SharedRandom.CommandSeed(number) ^ ((WeaponIndex << 8) | Player);

        Prediction().Run(list, Command(10f, InAttack, number: number), firstTime: true);

        float cost = Damage * Bullets * 3f * (1f + (2f * Math.Clamp((0.5f - 0.1f) / 0.9f, 0f, 1f)));
        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.WeaponLocal.CurrentSeed).ShouldBe((crits, seed));
        weapon.WeaponCrits.ShouldBe(default(WeaponCrits) with
        {
            TokenBucket = crits ? 360f - cost : 360f,
            Checks = 2,
            SeedRequests = crits ? 1 : 0,
            LastCritCheckFrame = 1,
        });
    }

    /// <summary>
    /// `CTFRevolver::CanFireCriticalShot` (`tf_weapon_revolver.cpp:97-118`): with no headshot an unboosted revolver crits
    /// only when it cannot headshot, "Base revolver still randomly crits. Ambassador doesn't." `CanHeadshot` is
    /// `set_weapon_mode` 1 (`tf_weapon_revolver.h:49`). The control is the stock revolver on the same critting roll.
    /// </summary>
    /// The Cleaner's Carbine inherits `CTFSMG`'s, the same rule (`tf_weapon_smg.cpp:83-96`).
    [TestCase("CTFRevolver", 1f, false)]
    [TestCase("CTFRevolver", 0f, true)]
    [TestCase("CTFChargedSMG", 1f, false)]
    [TestCase("CTFChargedSMG", 0f, true)]
    public void Run_AHeadshotWeaponRoll_NeverCritsUnboosted(string className, float mode, bool crits)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false);
        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate) < 200);

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "set_weapon_mode", mode), items: null)
            .Run(list, Command(10f, InAttack, number: number), firstTime: true);

        weapon.WeaponLocal.CurrentAttackIsCrit.ShouldBe(crits);
    }

    /// <summary>
    /// `CTFRevolver::DefaultReload` (`tf_weapon_revolver.cpp:58-78`) does not reload a cloaked spy's revolver, nor one
    /// whose feign-death watch is raised. The control is the same empty revolver in an uncloaked spy's hand.
    /// </summary>
    [TestCase(true, false, false)]
    [TestCase(false, true, false)]
    [TestCase(false, false, true)]
    public void Run_ARevolverThatCannotReload_KeepsItsClip(bool cloaked, bool feignReady, bool reloads)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRevolver", reloadsSingly: false, clip: 0, ammo: 24);
        player.PlayerClass = ClassSpy;
        player.Conditions = cloaked ? new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0) : default;
        player.FeignDeathReady = feignReady;

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.WeaponLocal.InReload.ShouldBe(reloads);
    }

    /// <summary>
    /// `DefaultReload` finishes "0.2 sec before the anim is": `SequenceDuration() - 0.2`, a double (`tf_weaponbase.cpp:2226`).
    /// The 0.25 reload at time 0 is 0.05000000075 in the float; subtracting a float 0.2 would give 0.04999999702.
    /// </summary>
    [Test]
    public void Run_ARevolverReloading_FinishesTwoTenthsBeforeTheAnimationInDouble()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFRevolver", reloadsSingly: false, clip: 0, ammo: 24);

        Prediction().Run(list, Command(0f, 0), firstTime: true);

        (weapon.WeaponLocal.InReload, weapon.Weapon.NextPrimaryAttack).ShouldBe((true, (float)(0.25f - 0.2)));
    }

    /// <summary>
    /// A roll that misses changes the bucket by the damage alone; a re-prediction (`IsFirstTimePredicted` false) adds no check
    /// (`tf_weaponbase.cpp:1730-1737`); and a second shot in the frame that already rolled keeps the frame's answer
    /// (`:1535-1537`), so its bucket and checks stay too.
    /// </summary>
    [TestCase(true, 0, 2)]
    [TestCase(false, 0, 1)]
    [TestCase(true, 1, 1)]
    public void Run_ARollThatMisses_CountsOnlyAFirstPredictionInANewFrame(bool firstTime, int lastFrame, int checks)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        weapon.WeaponCrits = weapon.WeaponCrits with { LastCritCheckFrame = lastFrame };
        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate) >= 200);

        Prediction().Run(list, Command(10f, InAttack, number: number), firstTime);

        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.WeaponCrits.Checks, weapon.WeaponCrits.TokenBucket).ShouldBe((false, checks, lastFrame == 1 ? 300f : 360f));
    }

    /// <summary>
    /// A rapid-fire weapon (`m_bUseRapidFireCrits`) asks once a second (`tf_weapon_criticals_nopred` 1 reads
    /// `m_flLastRapidFireCritCheckTime`, `tf_weaponbase.cpp:1656-1662`): a check half a second after the last one returns
    /// before the roll, leaving the seed unset; the control is a check a second and a half after.
    /// </summary>
    [TestCase(9.5f, -1)]
    [TestCase(8.5f, 0)]
    public void Run_ARapidFireWeapon_RollsOnceASecond(float lastCheck, int seedSet)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFSMG", reloadsSingly: false, clip: 25);
        weapon.WeaponCrits = weapon.WeaponCrits with { LastRapidFireCritCheckTime = lastCheck };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.CurrentSeed == -1 ? -1 : 0, weapon.WeaponCrits.LastRapidFireCritCheckTime).ShouldBe((seedSet, seedSet == -1 ? lastCheck : 10f));
    }

    /// <summary>
    /// A swing (`CTFWeaponBaseMelee::PrimaryAttack` and `Swing`, `tf_weaponbase_melee.cpp:187-323`): the next primary and
    /// secondary attacks wait the script's 0.5, idle waits that plus `TimeIdleEmpy`'s 1, the smack lands `SmackDelay`'s 0.2
    /// later, and `DoViewModelAnimation` (`:328-342`) sends `ACT_VM_HITCENTER`, or `ACT_VM_SWINGHARD` for a crit. The roll's
    /// command is one whose roll misses, so only the boost decides the crit.
    /// </summary>
    [TestCase(false, HitCenter)]
    [TestCase(true, SwingHard)]
    public void Run_ABatSwing_WaitsItsFireDelayAndSetsItsSmack(bool boosted, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = BuildMelee();
        if (boosted)
        {
            player.Conditions = new PlayerConditions(1 << CritBoosted, 0, 0, 0, 0);
        }

        int number = Enumerable.Range(1, 10000).First(candidate => RollFor(candidate, MeleeMask) >= 1500);
        Prediction().Run(list, Command(10f, InAttack, number: number), firstTime: true);

        (weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack, weapon.Weapon.TimeWeaponIdle, weapon.WeaponUnpredicted.SmackTime)
            .ShouldBe((10.5f, 10.5f, 11.5f, 10.2f));
        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.Sequence, viewModel.Sequence).ShouldBe((boosted, sequence, sequence));
    }

    /// <summary>
    /// The melee roll (`CTFWeaponBaseMelee::CalcIsAttackCriticalHelper`, `tf_weaponbase_melee.cpp:1068-1132`): the stream
    /// reseeded with the command's seed XOR `( entindex() &lt;&lt; 16 ) | ( player &lt;&lt; 8 )`, 35 damage into the bucket
    /// (335) with no bullets, a check counted on every prediction, a crit below 15% of 10000, and a crit's withdrawal of
    /// 35 × 3 × 0.5, melee's fixed multiplier (`basecombatweapon_shared.cpp:1621`).
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, true)]
    [TestCase(false, false)]
    public void Run_AMeleeRoll_CountsEveryPredictionAndWithdrawsHalfTheCost(bool firstTime, bool crits)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee();
        int number = Enumerable.Range(1, 10000).First(candidate => crits == RollFor(candidate, MeleeMask) < 1500);
        int seed = Tf2DemoSalvage.Core.Primitives.SharedRandom.CommandSeed(number) ^ MeleeMask;

        Prediction().Run(list, Command(10f, InAttack, number: number), firstTime);

        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.WeaponLocal.CurrentSeed).ShouldBe((crits, seed));
        weapon.WeaponCrits.ShouldBe(default(WeaponCrits) with
        {
            TokenBucket = crits ? 335f - (MeleeDamage * 3f * 0.5f) : 335f,
            Checks = 2,
            SeedRequests = crits ? 1 : 0,
            LastCritCheckFrame = 1,
        });
    }

    /// <summary>
    /// `m_iNextMeleeCrit` at `MELEE_CRIT` crits before the bucket: in the helper after its reseed (`:1092-1105`), and in
    /// `CalcIsAttackCriticalHelperNoCrits` (`:1040-1063`) when `tf_weapon_criticals` is 0, unless
    /// `tf_weapon_criticals_melee` 2 sends that back to the helper; `tf_weapon_criticals_melee` 0 sends the helper to the
    /// no-crits one. The control is no next crit with random crits off, which only a boost would crit.
    /// </summary>
    [TestCase("1", "1", MeleeCrit, true, true)]
    [TestCase("0", "1", MeleeCrit, true, false)]
    [TestCase("0", "2", MeleeCrit, true, true)]
    [TestCase("1", "0", MeleeCrit, true, false)]
    [TestCase("0", "1", 0, false, false)]
    public void Run_ANextMeleeCrit_CritsWithoutTheBucket(string criticals, string melee, int nextMeleeCrit, bool crit, bool reseeds)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee();
        player.NextMeleeCrit = nextMeleeCrit;
        Tf2DemoSalvage.Core.Net.ServerConVars conVars = new();
        conVars.Apply(new Tf2DemoSalvage.Core.Net.SetConVarMessage(
            [new KeyValuePair<string, string>("tf_weapon_criticals", criticals), new KeyValuePair<string, string>("tf_weapon_criticals_melee", melee)]));
        list.ConVars = conVars;

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.WeaponLocal.CurrentSeed != -1, weapon.WeaponCrits.TokenBucket, weapon.WeaponCrits.Checks)
            .ShouldBe((crit, reseeds, 300f, 1));
    }

    /// <summary>
    /// `CTFWeaponBaseMelee::ItemPostFrame` (`:374-389`): past the smack's time the smack runs once, its time goes back to -1
    /// and `m_iNextMeleeCrit` to `MELEE_NOCRIT`; the control is the smack's own time, which `curtime &gt; m_flSmackTime` lets
    /// pass.
    /// </summary>
    [TestCase(10.3f, -1f, 0)]
    [TestCase(10.2f, 10.2f, MeleeCrit)]
    public void Run_AMeleeFramePastItsSmack_ClearsTheNextMeleeCrit(float now, float smackTime, int nextMeleeCrit)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee();
        player.NextMeleeCrit = MeleeCrit;
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 10.2f };
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 10.5f, TimeWeaponIdle = 11.5f };

        Prediction().Run(list, Command(now, 0), firstTime: true);

        (weapon.WeaponUnpredicted.SmackTime, player.NextMeleeCrit).ShouldBe((smackTime, nextMeleeCrit));
    }

    /// <summary>
    /// The Hot Hand's `CTFSlap::PrimaryAttack` asks `CanAttack` and slaps (`tf_weapon_slap.cpp:102-108`): `Slap` marks the
    /// first hit, swings, and waits the next secondary as long as the primary (`:161-173`). It replaces the melee base's
    /// attack, so no `OnAttack`. The script's 0.5 fire delay and 0.2 smack delay.
    /// </summary>
    [Test]
    public void Run_ASlap_SwingsMarkingItsFirstHit()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: 7, className: "CTFSlap");

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.FirstHit, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack, weapon.WeaponUnpredicted.SmackTime)
            .ShouldBe((true, 10.5f, 10.5f, 10.2f));
    }

    /// <summary>
    /// `CTFSlap::Smack` (`tf_weapon_slap.cpp:146-156`) after the base's: the first hit schedules a second smack at
    /// `GetSmackTime( TF_WEAPON_SECONDARY_MODE )`, now plus the secondary mode's smack delay
    /// (`tf_weaponbase_melee.cpp:792-795`), 0.35 in this script, and the second clears the mark. The base sets the time to -1
    /// before the smack (`:374-389`), so the second smack's time stands. The control is the second smack, which leaves -1.
    /// </summary>
    [TestCase(true, 10.35f)]
    [TestCase(false, -1f)]
    public void Run_ASlapSmack_SchedulesASecondAfterTheFirst(bool firstHit, float smackTime)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: 7, className: "CTFSlap");
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 9.9f };
        weapon.Weapon = weapon.Weapon with { FirstHit = firstHit, NextPrimaryAttack = 10.5f, TimeWeaponIdle = 11.5f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.FirstHit, weapon.WeaponUnpredicted.SmackTime).ShouldBe((false, smackTime));
    }

    /// <summary>
    /// The Ullapool Caber's `CTFStickBomb` overrides no frame or attack on the client, only `Smack`
    /// (`tf_weapon_bottle.cpp:219-274`), so a demoman's frame with no button idles once due like any melee weapon's. The
    /// smack is the refusal test's `CaberSmack`.
    /// </summary>
    [Test]
    public void Run_ACaberDueItsIdle_Idles()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: 4, className: "CTFStickBomb");
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Sequence.ShouldBe(Idle);
    }

    /// <summary>
    /// `CTFBat_Wood::SendWeaponAnim` (`tf_weapon_bat.cpp:543-592`), the Wrap Assassin's too, asks for the `_SPECIAL`
    /// activity while the owner holds a ball, `TF_AMMO_GRENADES1`. The controls are the empty hand and the plain bat.
    /// </summary>
    [TestCase("CTFBat_Wood", 1, 14)]
    [TestCase("CTFBat_Giftwrap", 1, 14)]
    [TestCase("CTFBat_Wood", 0, Idle)]
    [TestCase("CTFBat", 1, Idle)]
    public void Run_ASandmanIdling_IdlesTheSpecialActivityWhileItHoldsABall(string className, int balls, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 1, className: className);
        GiveBalls(player, balls);
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    /// <summary>
    /// `CTFBat_Wood::SecondaryAttack` (`tf_weapon_bat.cpp:255-287`) replaces the melee base's, so it never latches; it
    /// launches only with a ball and `CanCreateBall`, which is false without `set_weapon_mode` (`:422-427`). With neither
    /// it does nothing, no latch, and the held primary swings. The launch is the refusal test's `SandmanBall`.
    /// </summary>
    [TestCase(1, false)]
    [TestCase(0, true)]
    public void Run_ASandmanSecondary_DoesNothingWithoutABallItCanLaunch(int balls, bool weaponMode)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 1, className: "CTFBat_Wood");
        GiveBalls(player, balls);
        AttributeHooks? hooks = weaponMode ? OwnAttribute(player, "set_weapon_mode", 1f) : null;

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        (weapon.WeaponLocal.InAttack2, weapon.Weapon.NextPrimaryAttack).ShouldBe((false, 10.5f));
    }

    /// <summary>
    /// `CTFBuffItem::TranslateViewmodelHandActivityInternal` (`tf_weapon_buff_item.cpp:381-425`) runs only in the hands
    /// (`econ_entity.cpp:333-346`). There an idle raises the flag while `m_bPlayingHorn`, which is neither sent nor
    /// predicted, so the idle refuses and the frame is left as it came. Out of the hands the banner idles as any melee does.
    /// </summary>
    [TestCase(false, Idle, 12f)]
    [TestCase(true, 0, 9f)]
    public void Run_ABannerDueItsIdle_IdlesUnlessItIsInTheHands(bool hands, int sequence, float timeWeaponIdle)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: 3, className: "CTFBuffItem");
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };

        new TfWeaponPrediction(Scripts(), hooks: null, BannerInHands(weapon, hands)).Run(list, Command(10f, 0), firstTime: true);

        (weapon.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((sequence, timeWeaponIdle));
    }

    /// <summary>
    /// An energy weapon's charge is `m_flEnergy` (`tf_weaponbase.cpp:6356-6420`): the most is `ENERGY_WEAPON_MAX_CHARGE` 20
    /// over the shot cost, 5 for `CTFRaygun` (`tf_weapon_raygun.h`), as whole shots times `mult_clipsize_upgrade`, times
    /// the cost. Short of it, `ItemPostFrame` presses reload and `ReloadSinglyPostFrame` reloads (`:2451`, `:2663-2669`), a
    /// recharge this port does not run, so the frame refuses and is left as it came. At the most, a frame with no button
    /// idles. The fixture's attribute adds: 1.5 makes 5.5 shots, held as 5, so 25 and not 27.5. An empty clip with no
    /// reserve still idles, since `UsesPrimaryAmmo` is false (`:640-646`) and so `HasAnyAmmo` is true: no switch. The
    /// Manmelter's `CTFFlareGun_Revenge` keeps the base's shot cost, 4 (`tf_weaponbase.h:509`), so 1.5 makes 6.5 shots, held
    /// as 6: 24, which a cost of 5 would leave short.
    /// </summary>
    [TestCase("CTFFlareGun_Revenge", 1, 20f, 0f, Idle)]
    [TestCase("CTFFlareGun_Revenge", 1, 16f, 0f, 0)]
    [TestCase("CTFFlareGun_Revenge", 1, 24f, 1.5f, Idle)]
    [TestCase("CTFRaygun", 4, 20f, 0f, Idle)]
    [TestCase("CTFDRGPomson", 4, 20f, 0f, Idle)]
    [TestCase("CTFParticleCannon", 4, 20f, 0f, Idle)]
    [TestCase("CTFRaygun", 4, 15f, 0f, 0)]
    [TestCase("CTFRaygun", 4, 20f, 1.5f, 0)]
    [TestCase("CTFRaygun", 4, 25f, 1.5f, Idle)]
    [TestCase("CTFRaygun", 0, 20f, 0f, Idle)]
    public void Run_AnEnergyWeaponDueItsIdle_IdlesOnlyFullyCharged(string className, int clip, float energy, float upgrade, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: true, clip: clip, ammo: 0);
        weapon.Weapon = weapon.Weapon with { Energy = energy, TimeWeaponIdle = 9f };
        AttributeHooks? hooks = upgrade is 0f ? null : OwnAttribute(player, "mult_clipsize_upgrade", upgrade);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, 0), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    /// <summary>
    /// A fully charged energy weapon's `Reload` is the base's (`tf_weaponbase.cpp:1812-1836`), but `GetMaxClip1` is its most
    /// charge, 20 (`:563-569`), so four rounds of reserve-backed clip are short of it and the reload starts. The control is
    /// the rocket launcher, whose four of four are full.
    /// </summary>
    [TestCase("CTFRaygun", ReloadStart)]
    [TestCase("CTFRocketLauncher", 0)]
    public void Run_AReloadFullyCharged_TakesTheChargeAsTheClip(string className, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: true, clip: 4, ammo: 32);
        weapon.Weapon = weapon.Weapon with { Energy = 20f };

        Prediction().Run(list, Command(10f, 1 << 13), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    private static Content.Assets.ItemSchema BannerInHands(ClientEntity weapon, bool hands)
    {
        weapon.Item = weapon.Item! with { DefinitionIndex = 5 };
        string attach = hands ? "\"attach_to_hands\" \"1\"" : string.Empty;
        return Content.Assets.ItemSchema.Read(Encoding.UTF8.GetBytes($$"""
            "items_game" { "items" { "5" { "name" "banner" {{attach}} } } }
            """));
    }

    private static void GiveBalls(ClientEntity player, int balls)
    {
        AmmoCounts counts = player.PlayerNetworked.Ammo;
        counts[AmmoGrenades1] = balls;
        player.PlayerNetworked = player.PlayerNetworked with { Ammo = counts };
    }

    private const int AmmoGrenades1 = 4; // TF_AMMO_GRENADES1, tf_shareddefs.h

    /// <summary>
    /// `CTFSlap::SecondaryAttack` asks `CanAttack` and does nothing (`tf_weapon_slap.cpp:113-117`). The control is the bat,
    /// whose melee base `SecondaryAttack` latches and waits 0.5 (`tf_weaponbase_melee.cpp:234-250`).
    /// </summary>
    [TestCase("CTFSlap", false, 0f)]
    [TestCase("CTFBat", true, 10.5f)]
    public void Run_AMeleeSecondary_LatchesUnlessItIsTheSlaps(string className, bool latched, float nextSecondaryAttack)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: 7, className: className);

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        (weapon.WeaponLocal.InAttack2, weapon.Weapon.NextSecondaryAttack).ShouldBe((latched, nextSecondaryAttack));
    }

    /// <summary>
    /// `CTFShovel::PrimaryAttack` (`tf_weapon_shovel.cpp:49-91`) is the melee swing unless `air_jump_on_attack` pushes an
    /// airborne owner up, which is movement; the attribute refuses, and without it the swing waits the script's 0.5.
    /// </summary>
    [TestCase(false, 10.5f)]
    [TestCase(true, 0f)]
    public void Run_AShovelSwing_IsTheMeleeSwingUnlessItAirJumps(bool airJump, float nextPrimary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 3, className: "CTFShovel");
        AttributeHooks? hooks = airJump ? OwnAttribute(player, "air_jump_on_attack", 1f) : null;

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        weapon.Weapon.NextPrimaryAttack.ShouldBe(nextPrimary);
    }

    /// <summary>
    /// `CTFWrench`'s client `Smack` traces for a building and plays effects (`tf_weapon_wrench.cpp:145-199`), so its swing
    /// is the melee one; its client `ItemPostFrame` (`:205-240`) opens the Eureka Effect's teleport menu on a reload under
    /// `alt_fire_teleport_to_spawn`, which refuses. The control is the same command without the attribute.
    /// </summary>
    [TestCase(false, 10.5f)]
    [TestCase(true, 0f)]
    public void Run_AWrenchSwingWithReload_SwingsUnlessReloadOpensTheTeleportMenu(bool eureka, float nextPrimary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 9, className: "CTFWrench");
        AttributeHooks? hooks = eureka ? OwnAttribute(player, "alt_fire_teleport_to_spawn", 1f) : null;

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack | (1 << 13)), firstTime: true);

        weapon.Weapon.NextPrimaryAttack.ShouldBe(nextPrimary);
    }

    /// <summary>
    /// `CTFDecapitationMeleeWeaponBase::TranslateViewmodelHandActivityInternal` (`tf_weapon_sword.cpp:89-151`) asks a
    /// demoman's hands for the `_SPECIAL` activity before the role's table, unless the item's animation slot is
    /// `TF_WPN_TYPE_MELEE_ALLCLASS`; any other class reads the table alone. An idle frame shows it.
    /// </summary>
    [TestCase(4, null, 14)]
    [TestCase(4, "melee_allclass", 16)]
    [TestCase(3, null, 15)]
    public void Run_ASwordIdling_AsksADemomansHandsForTheSpecialActivity(int playerClass, string? animSlot, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: playerClass, className: "CTFSword");
        weapon.Item = weapon.Item! with { DefinitionIndex = 5 };
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };
        string slot = animSlot is null ? string.Empty : $"\"anim_slot\" \"{animSlot}\"";
        Content.Assets.ItemSchema items = Content.Assets.ItemSchema.Read(Encoding.UTF8.GetBytes($$"""
            "items_game" { "items" { "5" { "name" "sword" "attach_to_hands" "1" {{slot}} } } }
            """));

        new TfWeaponPrediction(Scripts(), hooks: null, items).Run(list, Command(10f, 0), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    /// <summary>
    /// `CTFSword::WeaponIdle` (`tf_weapon_sword.cpp:472-511`) rolls `RandomFloat` for a sound when `CanDecapitate`
    /// (`decapitate_type`), a draw this machine does not mirror, so it refuses; the control idles as the base does, on
    /// `ACT_VM_IDLE` itself since no schema attaches it to the hands.
    /// </summary>
    [TestCase(false, Idle)]
    [TestCase(true, 0)]
    public void Run_ASwordThatDecapitatesIdling_IsRefusedForItsSoundRoll(bool decapitates, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 3, className: "CTFSword");
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };
        AttributeHooks? hooks = decapitates ? OwnAttribute(player, "decapitate_type", 1f) : null;

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, 0), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    public enum Flip
    {
        None,
        Watcher,
        Item,
        Both,
    }

    /// <summary>
    /// `CTFFists::PrimaryAttack` and `SecondaryAttack` (`tf_weapon_fists.cpp:52-96`) punch through `Swing` in the primary or
    /// secondary mode, swapped when `IsViewModelFlipped` (`tf_weaponbase.cpp:5685-5704`): the item's `flip_viewmodel` against
    /// the watcher's `cl_flipviewmodels`. The mode picks `DoViewModelAnimation`'s `ACT_VM_HITLEFT` or `ACT_VM_HITRIGHT`
    /// (`:154-178`) and the script's delays, the secondary's 0.8 against the primary's 0.5; `Punch` (`:109-132`) sets the
    /// next secondary to the next primary. Flipped both ways is not flipped.
    /// </summary>
    [TestCase(InAttack, Flip.None, HitLeft, 10.5f)]
    [TestCase(InAttack2, Flip.None, HitRight, 10.8f)]
    [TestCase(InAttack, Flip.Watcher, HitRight, 10.8f)]
    [TestCase(InAttack2, Flip.Item, HitLeft, 10.5f)]
    [TestCase(InAttack2, Flip.Both, HitRight, 10.8f)]
    public void Run_AFistsPunch_SwingsTheHandItsModeNames(int buttons, Flip flip, int sequence, float next)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee(playerClass: 6, className: "CTFFists");
        weapon.Item = weapon.Item! with { DefinitionIndex = 5 };
        Content.Assets.ItemSchema items = Content.Assets.ItemSchema.Read(Encoding.UTF8.GetBytes($$"""
            "items_game" { "items" { "5" { "name" "fists" "flip_viewmodel" "{{(flip is Flip.Item or Flip.Both ? 1 : 0)}}" } } }
            """));
        TfWeaponPrediction prediction = new(Scripts(), hooks: null, items) { FlipViewModels = () => flip is Flip.Watcher or Flip.Both };

        prediction.Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Sequence, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack, weapon.WeaponUnpredicted.SmackTime)
            .ShouldBe((sequence, next, next, 10.2f));
    }

    /// <summary>
    /// A fists crit sends `ACT_VM_SWINGHARD` (`tf_weapon_fists.cpp:158-161`); a control stun refuses the secondary punch
    /// (`:80-83`) but not the primary, which `CanAttack` alone guards.
    /// </summary>
    [TestCase(InAttack, false, true, SwingHard)]
    [TestCase(InAttack2, true, false, 0)]
    [TestCase(InAttack, true, false, HitLeft)]
    public void Run_AFistsPunch_CritsHardAndStunsOnlyTheSecondary(int buttons, bool stunned, bool boosted, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 6, className: "CTFFists");
        int conditions = (boosted ? 1 << CritBoosted : 0) | (stunned ? 1 << 15 : 0);
        player.Conditions = new PlayerConditions(conditions, 0, 0, 0, 0);
        if (stunned)
        {
            player.StunIndex = 0;
            player.StunFlags = 1 << 1; // TF_STUN_CONTROLS, tf_shareddefs.h
        }

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    /// <summary>
    /// A smack whose client effect needs the swing's trace (`OnSwingHit`, `DoMeleeDamage`, `m_bConnected`,
    /// `tf_weaponbase_melee.cpp:553-694`, `:959-966`) is refused, so the smack time stays: a bottle that crits breaks on a
    /// `ConnectedHit` (`CTFBreakableMelee::Smack`, `tf_weapon_bottle.cpp:176-184`), and a bonesaw with `add_head_on_hit` or
    /// `ubercharge_preserved_on_spawn_max` counts a head on an enemy hit (`CTFBonesaw::DoMeleeDamage`,
    /// `tf_weapon_bonesaw.cpp:81-118`). The controls are each class's plain smack, which runs as the bat's.
    /// </summary>
    [TestCase("CTFBottle", true, null, 10.2f)]
    [TestCase("CTFBottle", false, null, -1f)]
    [TestCase("CTFBonesaw", false, "add_head_on_hit", 10.2f)]
    [TestCase("CTFBonesaw", false, "ubercharge_preserved_on_spawn_max", 10.2f)]
    [TestCase("CTFBonesaw", true, null, -1f)]
    public void Run_ASmackThatNeedsTheTrace_IsRefused(string className, bool crit, string? attribute, float smackTime)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMelee(playerClass: 5, className: className);
        AttributeHooks? hooks = attribute is null ? null : OwnAttribute(player, attribute, 1f);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 10.2f };
        weapon.WeaponLocal = weapon.WeaponLocal with { CurrentAttackIsCrit = crit };
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 10.5f, TimeWeaponIdle = 11.5f };

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10.3f, 0), firstTime: true);

        weapon.WeaponUnpredicted.SmackTime.ShouldBe(smackTime);
    }

    /// <summary>
    /// `CTFWeaponBaseMelee::SecondaryAttack` (`:234-250`) for a class whose `DoClassSpecialSkill` does nothing: attack 2 is
    /// held and the next secondary waits `GetNextSecondaryAttackDelay`'s 0.5; the control is a secondary still waiting, which
    /// `CanPerformSecondaryAttack` refuses.
    /// </summary>
    [TestCase(0f, true, 10.5f)]
    [TestCase(11f, false, 11f)]
    public void Run_ABatsSecondaryAttack_HoldsAttack2AndWaitsHalfASecond(float nextSecondary, bool inAttack2, float after)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMelee();
        weapon.Weapon = weapon.Weapon with { NextSecondaryAttack = nextSecondary, TimeWeaponIdle = 20f };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        (weapon.WeaponLocal.InAttack2, weapon.Weapon.NextSecondaryAttack, weapon.Weapon.NextPrimaryAttack).ShouldBe((inAttack2, after, 0f));
    }

    /// <summary>
    /// A rocket (`FireProjectile`'s `TF_PROJECTILE_ROCKET`, `tf_weaponbase_gun.cpp:280-283`): the client's `FireRocket`
    /// only plays the shoot sound (`:512-546`), so the shot is the gun's: one rocket from the clip and the script's 0.8.
    /// The control, a projectile not ported, is the refusal test's `FlameRocketProjectile`.
    /// </summary>
    [Test]
    public void Run_ARocketLauncherFiring_TakesARocketAndWaitsItsFireDelay()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFRocketLauncher", reloadsSingly: true, clip: 4);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack, weapon.Sequence).ShouldBe((3, 10.8f, Fire));
    }

    /// <summary>
    /// `FireArrow`'s client body only plays the shoot sound (`tf_weaponbase_gun.cpp:775-807`), for every kind the switch
    /// sends it but the grappling hook, whose class overrides `FireProjectile` (`:313-321`, `tf_weapon_grapplinghook.h:36`):
    /// `override_projectile_type` 8, 11, 18, 19 and 23 are `TF_PROJECTILE_ARROW`, `_HEALING_BOLT`, `_BUILDING_REPAIR_BOLT`,
    /// `_FESTIVE_ARROW` and `_FESTIVE_HEALING_BOLT` (`tf_shareddefs.h:546-571`). The `FireJar` kinds, 7, 10, 15, 20, 22, 24,
    /// 25 and 29, go to the base `FireJar` on a class that is not a jar, which returns null (`tf_weaponbase_gun.cpp:813-816`),
    /// so they take the shot and start no recharge. The control, a projectile not ported, is the refusal test's
    /// `FlameRocketProjectile`.
    /// </summary>
    [TestCase(8f)]
    [TestCase(11f)]
    [TestCase(18f)]
    [TestCase(19f)]
    [TestCase(23f)]
    [TestCase(7f)]
    [TestCase(10f)]
    [TestCase(15f)]
    [TestCase(20f)]
    [TestCase(22f)]
    [TestCase(24f)]
    [TestCase(25f)]
    [TestCase(29f)]
    public void Run_ALauncherFiringAKindTheClientOnlySounds_TakesAShotAndStartsNoRecharge(float projectile)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketLauncher", reloadsSingly: true, clip: 4);

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "override_projectile_type", projectile), items: null)
            .Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.EffectBarRegenTime).ShouldBe((3, 10.8f, 0f));
    }

    /// <summary>
    /// The Crusader's Crossbow's `CTFCrossbow` is a rocket launcher (`tf_weapon_rocketlauncher.h:166`) firing a healing bolt.
    /// Its `SecondaryAttack` acts only with `fires_milk_bolt` (`tf_weapon_rocketlauncher.cpp:699-726`), but
    /// `CTFRocketLauncher::ShouldBlockPrimaryFire` is `!AutoFiresFullClip()` (`:283-286`), so a held secondary keeps the
    /// primary from firing that frame (`basecombatweapon_shared.cpp:1730-1757`). The control is the primary alone.
    /// </summary>
    [TestCase(InAttack, 0, 10.24f)]
    [TestCase(InAttack | InAttack2, 1, 0f)]
    public void Run_ACrossbowFiring_TakesABoltUnlessTheSecondaryIsHeld(int buttons, int clip, float nextPrimaryAttack)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFCrossbow", reloadsSingly: true, clip: 1);

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack).ShouldBe((clip, nextPrimaryAttack));
    }

    /// <summary>
    /// `CTFFlareGun::PrimaryAttack` is the base attack out of water (`tf_weapon_flaregun.cpp:115-142`), and the client's
    /// `FireFlare` only plays the shoot sound (`tf_weaponbase_gun.cpp:737-770`). Its `SecondaryAttack` is the Detonator's
    /// guards on the client, the detonation being the server's (`tf_weapon_flaregun.cpp:147-173`), and it keeps the base
    /// `ShouldBlockPrimaryFire`, false, so a held secondary does not stop the shot. The control is the primary alone.
    /// `ApplyFireDelay` gives a pyro's `TF_WEAPON_FLAREGUN` under the haste rune a quarter of its 2 seconds, where any
    /// other class takes half (`tf_weaponbase.cpp:1906-1921`).
    /// </summary>
    [TestCase(InAttack, 3, false, 12f)]
    [TestCase(InAttack | InAttack2, 3, false, 12f)]
    [TestCase(InAttack, 7, true, 10.5f)]
    [TestCase(InAttack, 3, true, 11f)]
    public void Run_AFlareGunFiring_TakesAFlareWhateverTheSecondaryAndWaitsItsDelay(int buttons, int playerClass, bool haste, float nextAttack)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFFlareGun", reloadsSingly: false, clip: 1);
        player.PlayerClass = playerClass;
        player.Conditions = new PlayerConditions(0, 0, haste ? 1 << (RuneHaste - 64) : 0, 0, 0);

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack).ShouldBe((0, nextAttack));
    }

    /// <summary>
    /// The Wrangler's `CTFLaserPointer` attacks are `CanAttack` alone on the client; the sentry's orders are `GAME_DLL`
    /// (`tf_weapon_laser_pointer.cpp`, `PrimaryAttack`, `SecondaryAttack`). So the base frame runs (`m_fFireDuration`
    /// grows, a press resets the next attack to now) and the secondary is not a gun's refused one. Its `UsesClipsForAmmo1`
    /// is false whatever the script's clip, so an empty clip with reserve still attacks rather than firing on empty. The
    /// control is the rocket launcher, whose secondary refuses.
    /// </summary>
    [TestCase("CTFLaserPointer", InAttack, 4, 0.25f, 10f, false)]
    [TestCase("CTFLaserPointer", InAttack | InAttack2, 4, 0.25f, 10f, false)]
    [TestCase("CTFLaserPointer", InAttack, 0, 0.25f, 10f, false)]
    [TestCase("CTFRocketLauncher", InAttack | InAttack2, 4, 0f, 5f, false)]
    public void Run_AWranglerAttacking_RunsTheBaseFrameAndOrdersNothing(
        string className, int buttons, int clip, float fireDuration, float nextAttack, bool fireOnEmpty)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: clip);
        list.IntervalPerTick = 0.25f;
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 5f };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.WeaponLocal.FireDuration, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.Clip1, weapon.WeaponLocal.FireOnEmpty)
            .ShouldBe((fireDuration, nextAttack, clip, fireOnEmpty));
    }

    /// <summary>
    /// **A command run paused adds no fire duration** (B949): `ItemPostFrame` grows `m_fFireDuration` by
    /// `gpGlobals->frametime` (`basecombatweapon_shared.cpp:1692-1821`), which `RunCommand` sets to 0 while the engine is
    /// paused (`prediction.cpp:895`). The control, not paused, grows by the 0.25 tick.
    /// </summary>
    [TestCase(false, 0.25f)]
    [TestCase(true, 0f)]
    public void Run_ACommandRunPaused_GrowsNoFireDuration(bool paused, float fireDuration)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFLaserPointer", reloadsSingly: false, clip: 4);
        list.IntervalPerTick = 0.25f;
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 5f };

        Prediction().Run(list, Command(10f, InAttack) with { Paused = paused }, firstTime: true);

        weapon.WeaponLocal.FireDuration.ShouldBe(fireDuration);
    }

    /// <summary>
    /// The Gas Passer's `CTFJarGas` changes nothing in a frame with both attacks up (`tf_weapon_jar_gas.cpp`): its
    /// `CanAttack` is asked only by an attack, so with no button it idles as `CTFJar` does, the reference case.
    /// </summary>
    [TestCase("CTFJarGas")]
    [TestCase("CTFJar")]
    public void Run_AGasPasserDueItsIdle_IdlesAsAJar(string className)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: -1);

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Sequence.ShouldBe(Idle);
    }

    /// <summary>
    /// `CTFLunchBox::PrimaryAttack` on the client is `m_flNextPrimaryAttack = curtime + 2.0f` with ammo left, and nothing
    /// else: the taunt that eats is the server's (`tf_weapon_lunchbox.cpp`). With none left the base frame fires on empty
    /// and never calls it. `SecondaryAttack` returns before the drop when `DropAllowed` is false, for the drink always
    /// and for a taunting owner, or when `HasAmmo` is false; `ShouldBlockPrimaryFire` is the base's false, so the primary
    /// still eats after it.
    /// </summary>
    [TestCase("CTFLunchBox", InAttack, 1, false, 12f, false)]
    [TestCase("CTFLunchBox_Drink", InAttack, 1, false, 12f, false)]
    [TestCase("CTFLunchBox", InAttack, 0, false, 0f, true)]
    [TestCase("CTFLunchBox_Drink", InAttack | InAttack2, 1, false, 12f, false)]
    [TestCase("CTFLunchBox", InAttack | InAttack2, 1, true, 12f, false)]
    [TestCase("CTFLunchBox", InAttack | InAttack2, 0, false, 0f, true)]
    public void Run_ALunchboxAttacking_WaitsTwoSecondsWithAmmoAndDropsNothing(
        string className, int buttons, int ammo, bool taunting, float nextAttack, bool fireOnEmpty)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: -1, ammo: ammo);
        player.Conditions = new PlayerConditions(taunting ? 1 << Taunting : 0, 0, 0, 0, 0);

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.NextPrimaryAttack, weapon.WeaponLocal.FireOnEmpty, player.PlayerNetworked.Ammo[PrimaryAmmo])
            .ShouldBe((nextAttack, fireOnEmpty, ammo));
    }

    /// <summary>
    /// The Thermal Thruster's `CTFRocketPack::ItemPostFrame` (`tf_weapon_rocketpack.cpp`) replaces the base frame: out of
    /// transition, with no launch waiting or due and neither attack pressed, it is `WeaponIdle` alone. A launch not yet
    /// due waits. The attack held from an earlier command is not a press.
    /// </summary>
    [TestCase(0f, 0)]
    [TestCase(12f, 0)]
    [TestCase(0f, InAttack | InAttack2)]
    public void Run_AThermalThrusterAtRest_Idles(float launchTime, int held)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketPack", reloadsSingly: false, clip: -1);
        player.PlayerLocal = player.PlayerLocal with { Buttons = held };
        weapon.Weapon = weapon.Weapon with { ToggleEndTime = -1f, LaunchTime = launchTime };

        Prediction().Run(list, Command(10f, held), firstTime: true);

        (weapon.Sequence, weapon.Weapon.LaunchTime).ShouldBe((Idle, launchTime));
    }

    /// <summary>
    /// The Short Circuit's `CTFMechanicalArm` (`tf_weapon_mechanical_arm.cpp`) fires metal, and takes none on the client:
    /// the primary's `mod_ammo_per_shot` and the orb's cost are `GAME_DLL`, and `GetAmmoPerShot` is 0. Its primary waits
    /// its fire delay after `CanAttack`; with no metal the base frame fires on empty first. Its secondary waits 0.67 for
    /// both attacks, with or without the orb's 65 metal, and the primary after it is not yet due. A taunt stops the
    /// primary after the base's press reset.
    /// </summary>
    [TestCase(InAttack, 200, false, 0.25f, -1f, Fire, false)]
    [TestCase(InAttack, 0, false, -1f, -1f, 0, true)]
    [TestCase(InAttack, 200, true, 0f, -1f, 0, false)]
    [TestCase(InAttack2, 200, false, 0.67f, 0.67f, Fire, false)]
    [TestCase(InAttack2, 10, false, 0.67f, 0.67f, Fire, false)]
    [TestCase(InAttack | InAttack2, 200, false, 0.67f, 0.67f, Fire, false)]
    public void Run_AShortCircuitAttacking_WaitsItsDelayAndTakesNoMetal(
        int buttons, int metal, bool taunting, float primaryDelay, float secondaryDelay, int sequence, bool fireOnEmpty)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFMechanicalArm", reloadsSingly: false, clip: -1, ammo: 0);
        player.PlayerClass = 9;
        player.Conditions = new PlayerConditions(taunting ? 1 << Taunting : 0, 0, 0, 0, 0);
        AmmoCounts counts = default;
        counts[TfWeaponData.AmmoMetal] = metal;
        player.PlayerNetworked = new PlayerSent(0f, counts);
        weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = TfWeaponData.AmmoMetal };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        static float After(float delay) => delay < 0f ? 0f : 10f + delay;
        (weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack, weapon.Sequence, weapon.WeaponLocal.FireOnEmpty, player.PlayerNetworked.Ammo[TfWeaponData.AmmoMetal])
            .ShouldBe((After(primaryDelay), After(secondaryDelay), sequence, fireOnEmpty, metal));
    }

    /// <summary>
    /// The Manmelter's `CTFFlareGun_Revenge::PrimaryAttack` (`tf_weapon_flaregun.cpp`) is the flare gun's with no revenge
    /// crit to spend. Its shot takes nothing from the clip, since an energy weapon's `GetAmmoPerShot` is 0
    /// (`tf_weaponbase_gun.cpp:455-471`), and nothing drains its energy. Its ID is `TF_WEAPON_FLAREGUN_REVENGE`, so a
    /// hasted pyro's delay is halved and not quartered (`tf_weaponbase.cpp:1906-1921`).
    /// </summary>
    [TestCase(false, 12f)]
    [TestCase(true, 11f)]
    public void Run_AManmelterFiring_TakesNothingAndWaitsItsDelay(bool haste, float nextAttack)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFFlareGun_Revenge", reloadsSingly: false, clip: 1);
        player.PlayerClass = 7;
        player.Conditions = new PlayerConditions(0, 0, haste ? 1 << (RuneHaste - 64) : 0, 0, 0);
        weapon.Weapon = weapon.Weapon with { Energy = 20f };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.Energy, weapon.Weapon.NextPrimaryAttack).ShouldBe((1, 20f, nextAttack));
    }

    /// <summary>
    /// With his eyes under water the Manmelter's `PrimaryAttack` fires nothing and clears `m_bReadyToFire` (`tf_weapon_flaregun.cpp:125-141`), once
    /// `CanAttack` lets it begin (`:479-484`) and its delay is over.
    /// </summary>
    [TestCase(3, InAttack, false, 0f, true)]
    [TestCase(3, 0, false, 0f, false)]
    [TestCase(3, InAttack, true, 0f, false)]
    [TestCase(3, InAttack, false, 11f, false)]
    [TestCase(2, InAttack, false, 0f, false)]
    public void Run_AManmelterUnderWater_IsNoLongerReady(int water, int buttons, bool taunting, float next, bool cleared)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFFlareGun_Revenge", reloadsSingly: false, clip: 1);
        player.PlayerClass = 7;
        player.WaterLevel = water;
        player.Conditions = new PlayerConditions(taunting ? 1 << PlayerConditions.Taunting : 0, 0, 0, 0, 0);
        weapon.Weapon = weapon.Weapon with { Energy = 20f, NextPrimaryAttack = next };
        weapon.Sparks = ClientWeaponSparks.For("CTFFlareGun_Revenge");
        weapon.Sparks!.Ready = 5f;

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Sparks.Ready is null).ShouldBe(cleared);
    }

    /// <summary>
    /// `CTFJar::PrimaryAttack` is the base attack while a jar is left (`tf_weapon_jar.cpp:114-128`). Its `FireJar` starts
    /// the effect bar's recharge and schedules `TossJarThink`, whose client body is the shoot sound (`:133-139`, `:163-221`).
    /// The timer is zero here, or the frame's `CheckEffectBarRegen` would have refused, so `StartEffectBarRegen` always
    /// sets it to now plus `InternalGetEffectBarRechargeTime`: 20.1 for a jar and 5.1 for the cleaver (`tf_weapon_jar.h:59`,
    /// `:120`, `tf_weaponbase.cpp:6525-6539`). The cleaver's `SecondaryAttack` is its `PrimaryAttack` (`:936-940`). The
    /// control for the secondary is the refusal test's `JarSpecialSkill`.
    /// </summary>
    [TestCase("CTFJar", InAttack, 30.1f)]
    [TestCase("CTFJarMilk", InAttack, 30.1f)]
    [TestCase("CTFCleaver", InAttack, 15.1f)]
    [TestCase("CTFCleaver", InAttack2, 15.1f)]
    public void Run_AJarThrown_TakesAJarAndStartsItsRecharge(string className, int buttons, float regen)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: -1, ammo: 1);

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (player.PlayerNetworked.Ammo[PrimaryAmmo], weapon.Weapon.NextPrimaryAttack, weapon.Weapon.EffectBarRegenTime)
            .ShouldBe((0, 12f, regen));
    }

    /// <summary>
    /// `clipsize_increase_on_kill` (`tf_weaponbase.cpp:594-600`): two kills grow a full Air Strike's clip of 4 to 6, so the
    /// autoreload starts a reload; the control is no kills, a full clip.
    /// </summary>
    [TestCase(2, 1)]
    [TestCase(0, 0)]
    public void Run_AFullAirStrikeAfterKills_ReloadsIntoTheClipTheKillsGrew(int decapitations, int reloadMode)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRocketLauncher_AirStrike", reloadsSingly: true, clip: 4);
        player.Decapitations = decapitations;
        AttributeHooks hooks = OwnAttribute(player, "clipsize_increase_on_kill", 4f);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, 0), firstTime: true);

        weapon.Weapon.ReloadMode.ShouldBe(reloadMode);
    }

    /// <summary>
    /// A pipe (`CTFGrenadeLauncher::PrimaryAttack` and `LaunchGrenade`, `tf_weapon_grenadelauncher.cpp:176-215`,
    /// `:381-431`): the client's `FirePipeBomb` only plays the shoot sound (`tf_weaponbase_gun.cpp:647-649`), and `PostFire`
    /// (`:347-376`) waits the script's 0.6, idles on the fire animation's 0.4 and returns a single reloader to the start.
    /// </summary>
    [Test]
    public void Run_AGrenadeLauncherFiring_TakesAPipeAndWaitsItsFireDelay()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFGrenadeLauncher", reloadsSingly: true, clip: 4);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 1 };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.TimeWeaponIdle, weapon.Weapon.ReloadMode, weapon.Sequence)
            .ShouldBe((3, 10.6f, 10.4f, 0, Fire));
    }

    /// <summary>
    /// The Loose Cannon's `CTFCannon` is the grenade launcher with `CanCharge` (`:518-526`): with
    /// `grenade_launcher_mortar_mode` the press lights the fuse, `m_flDetonateTime = curtime + length`, and plays the
    /// pull-back instead of launching (`:194-203`). The control is the cannon without the attribute, which fires.
    /// </summary>
    [TestCase(1f, 11f, 4, Pullback)]
    [TestCase(0f, 0f, 3, Fire)]
    public void Run_ALooseCannonPressed_LightsTheFuseWhenItCharges(float mortar, float detonate, int clip, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFCannon", reloadsSingly: true, clip: 4);

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "grenade_launcher_mortar_mode", mortar), items: null)
            .Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.DetonateTime, weapon.Weapon.Clip1, weapon.Sequence).ShouldBe((detonate, clip, sequence));
    }

    /// <summary>
    /// `CTFGrenadeLauncher::ItemPostFrame` (`:220-243`) after the base frame: a lit fuse launches when attack is released
    /// with a pipe loaded, and past its time misfires (`Misfire`, `:248-253`, whose base only rolls the crit,
    /// `tf_weaponbase.cpp:1470-1473`) and launches whatever is held. `PostFire` puts the fuse out (`:375`). Held and lit, the
    /// press only plays the client's charge effects (`:204-209`).
    /// </summary>
    [TestCase(11f, 0, 3, 0f)]
    [TestCase(11f, InAttack, 4, 11f)]
    [TestCase(9.9f, InAttack, 3, 0f)]
    public void Run_ALooseCannonFuseLit_LaunchesOnReleaseOrMisfire(float detonate, int buttons, int clip, float detonateAfter)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFCannon", reloadsSingly: true, clip: 4);
        weapon.Weapon = weapon.Weapon with { DetonateTime = detonate };

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "grenade_launcher_mortar_mode", 1f), items: null)
            .Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.DetonateTime).ShouldBe((clip, detonateAfter));
    }

    /// <summary>
    /// `CTFGrenadeLauncher::PrimaryAttack`'s `CanAttack` saying no puts a lit fuse out (`ResetDetonateTime`, `:186-190`), so
    /// the frame after launches nothing; the control is the same held press uncloaked, which keeps it lit.
    /// </summary>
    [TestCase(true, 0f)]
    [TestCase(false, 11f)]
    public void Run_ALooseCannonThatCannotAttack_PutsTheFuseOut(bool cloaked, float detonateAfter)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFCannon", reloadsSingly: true, clip: 4);
        player.Conditions = cloaked ? new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0) : default;
        weapon.Weapon = weapon.Weapon with { DetonateTime = 11f };

        new TfWeaponPrediction(Scripts(), OwnAttribute(player, "grenade_launcher_mortar_mode", 1f), items: null)
            .Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.DetonateTime).ShouldBe((4, detonateAfter));
    }

    /// <summary>
    /// `CTFGrenadeLauncher::SendWeaponAnim` (`:320-341`) lets a fire animation already playing continue: `GetActivity()`
    /// against the untranslated `ACT_VM_PRIMARYATTACK` skips the send, so the sequence stays and `PostFire`'s idle is the
    /// current sequence's length. The control is any other activity, which sends the fire animation.
    /// </summary>
    [TestCase(true, 0, 10f)]
    [TestCase(false, Fire, 10.4f)]
    public void Run_AGrenadeLauncherAlreadyFiring_LetsTheFireAnimationContinue(bool firing, int sequence, float idle)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFGrenadeLauncher", reloadsSingly: true, clip: 4);
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = firing ? SharedActivities.IndexOf("ACT_VM_PRIMARYATTACK") : 0 };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((3, sequence, idle));
    }

    /// <summary>
    /// `CTFGrenadeLauncher::SecondaryAttack` is the server's alone (`:491-502`) and `ShouldBlockPrimaryFire` is false, so a
    /// demoman's attack2 does nothing on the client and the pipe still fires. The control is a rocket launcher, whose gun
    /// `SecondaryAttack` is not ported.
    /// </summary>
    [TestCase("CTFGrenadeLauncher", 4, 3)]
    [TestCase("CTFRocketLauncher", 3, 4)]
    public void Run_AttackWithAttack2_FiresAGrenadeLauncherButRefusesAGunsSecondary(string className, int playerClass, int clip)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: true, clip: 4);
        player.PlayerClass = playerClass;

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        weapon.Weapon.Clip1.ShouldBe(clip);
    }

    /// <summary>
    /// `CTFPipebombLauncher::PrimaryAttack` (`tf_weapon_pipebomblauncher.cpp:185-232`) begins a charge on the press: the time,
    /// and the pull-back animation, with no bomb fired. The charge sound is the client's effect.
    /// </summary>
    [Test]
    public void Run_AStickyLauncherPressed_BeginsTheChargeOnThePullback()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build("CTFPipebombLauncher", reloadsSingly: true, clip: 8);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.ChargeBeginTime, weapon.Sequence).ShouldBe((8, 10f, Pullback));
    }

    /// <summary>
    /// A release launches the charge (`LaunchGrenade`, `:278-351`): the bomb, the script's 0.6 to the next, the fire
    /// animation's 0.4 to idle, the reload back to its start and the charge cleared. A full clip reaches it through
    /// `WeaponIdle` (`:251-273`); a short one is put in reload by `cl_autoreload`, which `Reload` refuses while charging
    /// (`:643-649`), so the player's next attack stays and `ItemPostFrame`'s release (`:156-180`) launches it after the base.
    /// The control holds the button, half a second into a four-second charge: nothing is launched.
    /// </summary>
    [TestCase(8, false, 7, 10.6f, 0f)]
    [TestCase(5, false, 4, 10.6f, 0f)]
    [TestCase(8, true, 8, 0f, 9.5f)]
    public void Run_AStickyLauncherReleased_LaunchesTheCharge(int clip, bool held, int clipAfter, float next, float charge)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFPipebombLauncher", reloadsSingly: true, clip: clip);
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 9.5f };
        player.PlayerLocal = player.PlayerLocal with { Buttons = InAttack };

        Prediction().Run(list, Command(10f, held ? InAttack : 0), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.ChargeBeginTime, weapon.Weapon.ReloadMode).ShouldBe((clipAfter, next, charge, 0));
        player.PlayerNetworked.NextAttack.ShouldBe(0f);
        if (!held)
        {
            (weapon.Weapon.TimeWeaponIdle, weapon.Sequence).ShouldBe((10.4f, Fire));
        }
    }

    /// <summary>
    /// A held charge launches itself at `GetChargeMaxTime` (`tf_weapon_pipebomblauncher.h:75`): `TF_PIPEBOMB_MAX_CHARGE_TIME`'s
    /// four seconds through `stickybomb_charge_rate`. Three seconds in, a launcher whose charge is 2.5 launches and one whose
    /// charge is four does not. A lowered weapon skips the base frame and its attack (`tf_weaponbase.cpp:2443-2497`), and
    /// `ItemPostFrame`'s own check after it (`tf_weapon_pipebomblauncher.cpp:169-178`) launches the same.
    /// </summary>
    [TestCase(0f, false, 8, 7f)]
    [TestCase(-1.5f, false, 7, 0f)]
    [TestCase(0f, true, 8, 7f)]
    [TestCase(-1.5f, true, 7, 0f)]
    public void Run_AStickyLauncherHeld_LaunchesAtItsMaximumCharge(float rate, bool lowered, int clip, float charge)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFPipebombLauncher", reloadsSingly: true, clip: 8);
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 7f, Lowered = lowered };
        player.PlayerLocal = player.PlayerLocal with { Buttons = InAttack };
        AttributeHooks hooks = OwnAttribute(player, "stickybomb_charge_rate", rate);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.Clip1, weapon.Weapon.ChargeBeginTime).ShouldBe((clip, charge));
    }

    /// <summary>
    /// `CTFPipebombLauncher::SecondaryAttack` (`:428-469`) writes no predicted field on the client and `ShouldBlockPrimaryFire` is
    /// false, so a press with attack2 held begins its charge and a release fires it, as with attack2 up (B945).
    /// </summary>
    [TestCase(InAttack | InAttack2, 0f, 10f, 8)]
    [TestCase(InAttack2, 9.5f, 0f, 7)]
    public void Run_AStickyLauncherWithAttack2Held_ChargesAndFires(int buttons, float charge, float chargeAfter, int clip)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFPipebombLauncher", reloadsSingly: true, clip: 8);
        player.PlayerClass = 4;
        player.PlayerLocal = player.PlayerLocal with { Buttons = charge > 0f ? InAttack | InAttack2 : InAttack2 };
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = charge };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.ChargeBeginTime, weapon.Weapon.Clip1).ShouldBe((chargeAfter, clip));
        list.OwnSounds.Any(static own => own.Slot == "single_shot").ShouldBe(clip == 7);
    }

    /// <summary>
    /// A firing minigun's `SharedAttack` (`tf_weapon_minigun.cpp:308-395`) fires through `CTFWeaponBaseGun::PrimaryAttack`
    /// (`tf_weaponbase_gun.cpp:77-216`): a round from the reserve, the script's 0.1 to the next, the fire animation, and
    /// an idle a fifth of a second away. Its `ItemPostFrame` holds the empty sound a second off (`:191-194`). A weapon
    /// without a clip takes `fast_reload` into the delay and plays its view models at the ratio (`:165-181`): an additive
    /// 0.1 doubles the delay and halves the rate.
    /// </summary>
    [TestCase(0f, 10.1f, 1f)]
    [TestCase(0.1f, 10.2f, 0.5f)]
    public void Run_AMinigunFiring_TakesARoundAndIdlesAFifthLater(float fastReload, float next, float rate)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = BuildMinigun(MinigunFiring);
        viewModel.PlaybackRate = 1f;
        AttributeHooks hooks = OwnAttribute(player, "fast_reload", fastReload);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (player.PlayerNetworked.Ammo[PrimaryAmmo], weapon.Weapon.NextPrimaryAttack, weapon.Weapon.TimeWeaponIdle, weapon.Sequence)
            .ShouldBe((199, next, 10.2f, Fire));
        (weapon.WeaponLocal.NextEmptySoundTime, viewModel.PlaybackRate, weapon.Weapon.WeaponState).ShouldBe((11f, rate, MinigunFiring));
    }

    /// <summary>
    /// `CTFMinigun::SendWeaponAnim` (`:961-970`) lets a fire animation already playing loop on, so the sequence stays; the
    /// control sends it.
    /// </summary>
    [TestCase(true, 0)]
    [TestCase(false, Fire)]
    public void Run_AMinigunAlreadyFiring_LetsTheFireAnimationLoop(bool firing, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMinigun(MinigunFiring);
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = firing ? SharedActivities.IndexOf("ACT_VM_PRIMARYATTACK") : 0 };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Sequence, weapon.Weapon.WeaponState).ShouldBe((sequence, MinigunFiring));
    }

    /// <summary>
    /// `AC_STATE_STARTFIRING` waits for the spin-up's next attack, then fires on attack or spins on attack2 alone, a tenth
    /// of a second to every timer (`:279-307`). `SecondaryAttack` falls through to the same (`:489-496`). The control
    /// spins before its next attack and stays.
    /// </summary>
    [TestCase(InAttack, 0f, MinigunFiring, 10.1f)]
    [TestCase(InAttack2, 0f, MinigunSpinning, 10.1f)]
    [TestCase(InAttack2, 10.5f, MinigunStarting, 10.5f)]
    public void Run_AMinigunStartingToFire_FiresOrSpinsOnItsButtons(int buttons, float nextAttack, int state, float next)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMinigun(MinigunStarting);
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = nextAttack };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Weapon.NextPrimaryAttack).ShouldBe((state, next));
    }

    /// <summary>
    /// A spinning minigun (`:413-435`) fires on attack and keeps spinning on attack2, on the spin animation either way. A
    /// firing one let go of attack spins (`:308-323`). Attack2 waits for `m_flNextSecondaryAttack`, the base's
    /// `CanPerformSecondaryAttack` (`basecombatweapon_shared.cpp:1730`).
    /// </summary>
    [TestCase(MinigunSpinning, InAttack, 0f, MinigunFiring, Spin)]
    [TestCase(MinigunSpinning, InAttack2, 0f, MinigunSpinning, Spin)]
    [TestCase(MinigunSpinning, InAttack2, 10.5f, MinigunSpinning, 0)]
    [TestCase(MinigunFiring, InAttack2, 0f, MinigunSpinning, 0)]
    public void Run_AMinigunSpinning_FiresOnAttackAndSpinsOnAttack2(int from, int buttons, float nextSecondary, int state, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMinigun(from);
        weapon.Weapon = weapon.Weapon with { NextSecondaryAttack = nextSecondary };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Sequence).ShouldBe((state, sequence));
    }

    /// <summary>
    /// `WindUp` and `WindDown` add and remove `TF_COND_AIMING` (`:749-778`, `:848-894`), a condition this port does not
    /// predict, so an attack from idle and an idle past its time while spinning (`WeaponIdle`, `:899-920`) refuse. The
    /// control idles at rest: the base idle, then 12.5 seconds to the next.
    /// </summary>
    [TestCase(MinigunIdle, InAttack, 0f)]
    [TestCase(MinigunSpinning, 0, 0f)]
    [TestCase(MinigunIdle, 0, 22.5f)]
    public void Run_AMinigunWindingUpOrDown_IsRefusedForTheAimingCondition(int from, int buttons, float idle)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMinigun(from);

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Weapon.TimeWeaponIdle).ShouldBe((from, idle));
    }

    /// <summary>
    /// Out of ammo, the primary is `CTFMinigun::HandleFireOnEmpty` (`:978-991`), which calls no base: a firing or spinning
    /// minigun dry-fires, then spins in the last command's mode, which the client keeps and this port does not, so it
    /// refuses. At rest it does nothing, and `ItemPostFrame`'s empty sound time still moves.
    /// </summary>
    [TestCase(MinigunFiring, 0f)]
    [TestCase(MinigunIdle, 11f)]
    public void Run_AMinigunOutOfAmmo_IsRefusedOnlyWhileSpun(int from, float emptySound)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMinigun(from, ammo: 0);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.WeaponLocal.NextEmptySoundTime).ShouldBe((from, emptySound));
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildMinigun(int state, int ammo = 200)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build("CTFMinigun", reloadsSingly: false, clip: -1, ammo: ammo);
        player.PlayerClass = 6;
        weapon.Weapon = weapon.Weapon with { WeaponState = state };
        return (list, player, weapon, viewModel);
    }

    /// <summary>
    /// `CTFFlameThrower::SecondaryAttack` (`tf_weapon_flamethrower.cpp:1152-1224`) and `FireAirBlast` (`:965-1049`): the
    /// airblast state, `ACT_VM_SECONDARYATTACK`, its animation's end, 0.75 to the next airblast and 1 to the next flame,
    /// each scaled by `mult_airblast_refire_time` (a scale at or below 0 is 1) and the flame's by
    /// `mult_airblast_primary_refire_time` too, and `tf_flamethrower_burstammo`'s 20 times `mult_airblast_cost`, truncated.
    /// Too little ammo or an airblast not yet due does nothing; `airblast_disabled` takes the state alone. The hooks here
    /// add to 1.
    /// </summary>
    [TestCase(null, 0f, 200, FlameSecondary, Spin, 10.75f, 11f, 180)]
    [TestCase("mult_airblast_refire_time", 0.5f, 200, FlameSecondary, Spin, 11.125f, 11.5f, 180)]
    [TestCase("mult_airblast_refire_time", -2f, 200, FlameSecondary, Spin, 10.75f, 11f, 180)]
    [TestCase("mult_airblast_primary_refire_time", 1f, 200, FlameSecondary, Spin, 10.75f, 12f, 180)]
    [TestCase("mult_airblast_cost", 0.52f, 200, FlameSecondary, Spin, 10.75f, 11f, 170)]
    [TestCase(null, 0f, 19, FlameIdle, 0, 0f, 0f, 19)]
    [TestCase("airblast_disabled", 1f, 200, FlameSecondary, 0, 0f, 0f, 200)]
    public void Run_AFlamethrowerAirblast_BlastsAndWaitsItsRefire(
        string? attribute, float value, int ammo, int state, int sequence, float nextSecondary, float nextPrimary, int left)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildFlamethrower(FlameIdle, ammo);
        AttributeHooks? hooks = attribute is null ? null : OwnAttribute(player, attribute, value);

        // As every host has them: a name `EngineConVars` does not declare throws, which stopped any demo of a pyro's airblast.
        list.ConVars = new Tf2DemoSalvage.Core.Net.ServerConVars();

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack2), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Sequence, weapon.Weapon.NextSecondaryAttack, weapon.Weapon.NextPrimaryAttack)
            .ShouldBe((state, sequence, nextSecondary, nextPrimary));
        (player.PlayerNetworked.Ammo[PrimaryAmmo], weapon.WeaponUnpredicted.SecondaryAnimTime)
            .ShouldBe((left, sequence == Spin ? 10.5f : 0f));
    }

    /// <summary>
    /// An airblast is tried before the flame (`:557-561`, `:595`), so one fired with the flame lit and attack held blasts, is heard, and
    /// marks both attacks (`:586-589`). The control: not yet due, the frame is the flame's, which refuses.
    /// </summary>
    [TestCase(0f, FlameSecondary, true, 1)]
    [TestCase(10.5f, FlameFiring, false, 0)]
    public void Run_AnAirblastWhileTheFlameIsHeld_BlastsAllTheSame(float nextSecondary, int state, bool both, int heard)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildFlamethrower(FlameFiring);
        weapon.Weapon = weapon.Weapon with { NextSecondaryAttack = nextSecondary };
        list.ConVars = new Tf2DemoSalvage.Core.Net.ServerConVars();

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.WeaponUnpredicted.FiredBothAttacks).ShouldBe((state, both));
        list.OwnSounds.Count(static own => own is { Slot: "double_shot", FromWeapon: true }).ShouldBe(heard);
    }

    /// <summary>
    /// The burst's end outlives the airblast that puts its flame out (`m_flMinPrimaryAttackBurstTime`, `:591-593`, `:757-760`): lit at 9.9, the
    /// flamethrower that has blasted does not idle at 10 with no button held (`:630`), and does once 10.1 is past.
    /// </summary>
    [TestCase(10f, FlameSecondary, 0)]
    [TestCase(10.2f, FlameIdle, Idle)]
    public void Run_AFlamethrowerAirblastWithinTheMinimumBurst_IdlesOnlyAfterIt(float now, int state, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildFlamethrower(FlameIdle);
        Prediction().Run(list, Command(9.9f, InAttack), firstTime: true);
        weapon.Weapon = weapon.Weapon with { WeaponState = FlameSecondary, NextPrimaryAttack = 11f, NextSecondaryAttack = 11f };

        Prediction().Run(list, Command(now, 0), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Sequence).ShouldBe((state, sequence));
    }

    /// <summary>
    /// `bForceFire` fires with no button held (`:593`, `:599`): after an airblast in the minimum burst a due flame is tried, and refuses at its wall
    /// trace, so the frame commits nothing, its cleared mark of both attacks among it. With the burst over the frame is an idle one and commits.
    /// </summary>
    [TestCase(10f, true)]
    [TestCase(10.2f, false)]
    public void Run_AFlamethrowerInItsMinimumBurstWithNoButton_IsForcedToFire(float now, bool refused)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildFlamethrower(FlameIdle);
        Prediction().Run(list, Command(9.9f, InAttack), firstTime: true);
        weapon.Weapon = weapon.Weapon with { WeaponState = FlameSecondary, NextPrimaryAttack = 0f };
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { FiredBothAttacks = true };

        Prediction().Run(list, Command(now, 0), firstTime: true);

        weapon.WeaponUnpredicted.FiredBothAttacks.ShouldBe(refused);
    }

    /// <summary>`CTFMinigun::SharedAttack` keeps whether his rage drains (`tf_weapon_minigun.cpp:238-240`), which nothing else writes.</summary>
    [TestCase(InAttack, true)]
    [TestCase(0, false)]
    public void Run_AMinigunFiredWhileRageDrains_KeepsThatItDoes(int buttons, bool kept)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMinigun(MinigunFiring);
        player.RageDraining = true;

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        weapon.FiresOnRage.ShouldBe(kept);
    }

    /// <summary>
    /// An airblast waits for `m_flNextSecondaryAttack` (`:1164-1173`; the state's reset there is the server's). The
    /// control is due.
    /// </summary>
    [TestCase(10.5f, FlameIdle)]
    [TestCase(10f, FlameSecondary)]
    public void Run_AFlamethrowerAirblastNotYetDue_DoesNothing(float nextSecondary, int state)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildFlamethrower(FlameIdle);
        weapon.Weapon = weapon.Weapon with { NextSecondaryAttack = nextSecondary };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        weapon.Weapon.WeaponState.ShouldBe(state);
    }

    /// <summary>
    /// A flame's `PrimaryAttack` traces from the eye to the muzzle and holds its fire behind a wall (`:723-741`), a trace
    /// against the world and its entities this machine does not run, so a due flame refuses. A flame not yet due returns
    /// first (`:702-703`). Both attacks held marks `m_bFiredBothAttacks` (`:586-589`), which a refused frame does not
    /// commit. A frame that starts while the flame burns refuses too: `m_flMinPrimaryAttackBurstTime`, set by the
    /// refused frame that lit it (`:757-760`), forces fire for a fifth of a second (`:591-593`).
    /// </summary>
    [TestCase(FlameIdle, 0f, false)]
    [TestCase(FlameIdle, 10.5f, true)]
    [TestCase(FlameFiring, 10.5f, false)]
    public void Run_AFlamethrowerFlame_IsRefusedAtTheWallTrace(int from, float nextPrimary, bool firedBoth)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildFlamethrower(from);
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = nextPrimary, NextSecondaryAttack = 10.5f };

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        weapon.WeaponUnpredicted.FiredBothAttacks.ShouldBe(firedBoth);
    }

    /// <summary>
    /// "Fixes an exploit where the airblast effect repeats while +attack is active" (`:562-570`): the frame after both
    /// attacks drops attack, so no flame and the idle (`WeaponIdle`, `:480-485`, the base's then the idle state). The
    /// buttons are put back after the frame (`baseplayer_shared.cpp:268-288`). The control holds no mark, so its flame
    /// reaches the trace and refuses.
    /// </summary>
    [TestCase(true, Idle)]
    [TestCase(false, 0)]
    public void Run_AFlamethrowerAfterBothAttacks_DropsAttackForAFrame(bool firedBoth, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildFlamethrower(FlameIdle);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { FiredBothAttacks = firedBoth };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Sequence, weapon.WeaponUnpredicted.FiredBothAttacks, player.PlayerLocal.Buttons).ShouldBe((sequence, false, InAttack));
    }

    /// <summary>
    /// With no button held the flamethrower idles once its airblast animation has ended (`:630-637`), and the idle sets
    /// the idle state. `firing_forward_pull` removes `TF_COND_SPEED_BOOST` as the state goes idle (`:1074-1084`), a
    /// condition this port does not predict, so it refuses.
    /// </summary>
    [TestCase(10.5f, 0f, FlameSecondary, 0)]
    [TestCase(9.5f, 0f, FlameIdle, Idle)]
    [TestCase(9.5f, 1f, FlameSecondary, 0)]
    public void Run_AFlamethrowerAfterAnAirblast_IdlesOnceItsAnimationEnds(float animEnd, float forwardPull, int state, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildFlamethrower(FlameSecondary);
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SecondaryAnimTime = animEnd };
        AttributeHooks hooks = OwnAttribute(player, "firing_forward_pull", forwardPull);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Sequence).ShouldBe((state, sequence));
    }

    /// <summary>
    /// `set_charged_airblast` (`:640-656`, `:1186-1224`): a held attack2 with no charge takes the airblast state (the
    /// charge's start is the server's), a held charge does nothing, and a charge let go blasts. The charge is sent
    /// (`DT_WeaponFlameThrower`, `:198-212`).
    /// </summary>
    [TestCase(InAttack2, 0f, FlameSecondary, 0, 200)]
    [TestCase(InAttack2, 9f, FlameIdle, 0, 200)]
    [TestCase(0, 9f, FlameSecondary, Spin, 180)]
    public void Run_AChargedFlamethrower_BlastsOnRelease(int buttons, float charge, int state, int sequence, int ammo)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildFlamethrower(FlameIdle);
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = charge };
        AttributeHooks hooks = OwnAttribute(player, "set_charged_airblast", 1f);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.WeaponState, weapon.Sequence, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((state, sequence, ammo));
    }

    /// <summary>
    /// `CTFSniperRifle::ItemPostFrame` (`tf_weapon_sniperrifle.cpp:329-432`) with the rifle due: aiming and not waiting to
    /// rezoom charges at `m_flChargePerSec`'s 50 (`:34`, `:149`) through `ApplyChargeSpeedModifications` (`:643-703`) and
    /// `SniperRifleChargeRateMod` (the Bazaar Bargain's `.25 * (min(heads, 6) - 2) * 50`, `:1742-1745`), clamped to 0..100,
    /// times `frametime`, up to 150 (`:381-394`); anything else uncharges at 75 (`:408-411`). The tick here is a quarter
    /// second, so every product is exact. The hooks add to the base.
    /// </summary>
    [TestCase("CTFSniperRifle", Aiming, 0, false, 0, null, 0f, 10f, 22.5f)]
    [TestCase("CTFSniperRifle", Aiming, 0, false, 0, null, 0f, 145f, 150f)]
    [TestCase("CTFSniperRifle", 0, 0, false, 0, null, 0f, 22.5f, 3.75f)]
    [TestCase("CTFSniperRifle", 0, 0, false, 0, null, 0f, 10f, 0f)]
    [TestCase("CTFSniperRifle", Aiming, 0, true, 0, null, 0f, 22.5f, 3.75f)]
    [TestCase("CTFSniperRifle", Aiming, 0, false, 0, "mult_sniper_charge_per_sec", 100f, 10f, 35f)]
    [TestCase("CTFSniperRifle", Aiming, 1 << (KingBuffed - 96), false, 0, null, 0f, 10f, 28.75f)]
    [TestCase("CTFSniperRifle", Aiming, 1 << (RunePrecision - 96), false, 0, null, 0f, 10f, 35f)]
    [TestCase("CTFSniperRifleDecap", Aiming, 0, false, 4, null, 0f, 10f, 28.75f)]
    [TestCase("CTFSniperRifleDecap", Aiming, 0, false, 1, null, 0f, 10f, 19.375f)]
    [TestCase("CTFSniperRifleDecap", Aiming, 0, false, 10, null, 0f, 10f, 35f)]
    public void Run_ASniperRifle_ChargesWhileAimingAndUnchargesOtherwise(
        string className, int conditions, int fourthWord, bool rezoomAfterShot, int heads, string? attribute, float value, float from, float charged)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper(className);
        player.Conditions = new PlayerConditions(conditions, 0, 0, fourthWord, 0);
        player.Decapitations = heads;
        weapon.Weapon = weapon.Weapon with { ChargedDamage = from };
        weapon.WeaponLocal = weapon.WeaponLocal with { RezoomAfterShot = rezoomAfterShot };
        AttributeHooks? hooks = attribute is null ? null : OwnAttribute(player, attribute, value);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, 0), firstTime: true);

        weapon.Weapon.ChargedDamage.ShouldBe(charged);
    }

    /// <summary>
    /// **A command run paused neither charges nor uncharges** (B949): both run by `gpGlobals->frametime`
    /// (`tf_weapon_sniperrifle.cpp`, `ItemPostFrame`), which `RunCommand` sets to 0 while the engine is paused
    /// (`prediction.cpp:895`). The controls are <see cref="Run_ASniperRifle_ChargesWhileAimingAndUnchargesOtherwise"/>'s.
    /// </summary>
    [TestCase(Aiming, 145f, false, 150f)]
    [TestCase(Aiming, 145f, true, 145f)]
    [TestCase(0, 22.5f, false, 3.75f)]
    [TestCase(0, 22.5f, true, 22.5f)]
    public void Run_ASniperRifleRunPaused_HoldsItsCharge(int conditions, float from, bool paused, float charged)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        player.Conditions = new PlayerConditions(conditions, 0, 0, 0, 0);
        weapon.Weapon = weapon.Weapon with { ChargedDamage = from };

        Prediction().Run(list, Command(10f, 0) with { Paused = paused }, firstTime: true);

        weapon.Weapon.ChargedDamage.ShouldBe(charged);
    }

    /// <summary>
    /// The charge waits for `m_flNextSecondaryAttack` (`:381`); jumping takes the charge and the rezoom away instead
    /// (`:367-379`), and only unzoomed, since a zoomed jump toggles the zoom. The control does not jump and uncharges.
    /// </summary>
    [TestCase(true, 0f, 0f, false, -1f)]
    [TestCase(false, 0f, 31.25f, true, 10.5f)]
    [TestCase(false, 10.5f, 50f, true, 10.5f)]
    public void Run_ASniperRifleJumpingOrNotDue_HoldsNoChargeOrKeepsIt(bool jumping, float nextSecondary, float charged, bool rezoom, float rezoomTime)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        player.PlayerNetworked = player.PlayerNetworked with { Jumping = jumping };
        weapon.Weapon = weapon.Weapon with { ChargedDamage = 50f, NextSecondaryAttack = nextSecondary };
        weapon.WeaponLocal = weapon.WeaponLocal with { RezoomAfterShot = true, RezoomTime = 10.5f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.ChargedDamage, weapon.WeaponLocal.RezoomAfterShot, weapon.WeaponLocal.RezoomTime).ShouldBe((charged, rezoom, rezoomTime));
    }

    /// <summary>
    /// `CTFSniperRifle::Fire` (`:784-854`): the gun's shot (1.5 to the next), then a zoomed rifle unzooms half a second on,
    /// to rezoom when it still has ammo and is not under `TF_COND_SNIPERCHARGE_RAGE_BUFF`, while an unzoomed one holds its
    /// zoom for the fire animation. `ApplyScopeSpeedModifications` (`:607-638`) scales both delays: `fast_reload`, which the
    /// gun's delay takes too (`tf_weaponbase_gun.cpp:165-181`), and the haste rune's half, which `ApplyFireDelay` halves the
    /// delay by too. The charge is spent.
    /// </summary>
    [TestCase(0, 0, 0, 25, null, 0f, -1f, false, 10.4f, 11.5f, 24)]
    [TestCase(Zoomed | Aiming, 0, 0, 25, null, 0f, 10.5f, true, 0f, 11.5f, 24)]
    [TestCase(Zoomed | Aiming, 0, 0, 1, null, 0f, 10.5f, false, 0f, 11.5f, 0)]
    [TestCase(Zoomed | Aiming, 1 << (SniperChargeRage - 32), 0, 25, null, 0f, -1f, false, 0f, 11.5f, 24)]
    [TestCase(Zoomed | Aiming, 0, 0, 25, "fast_reload", -0.25f, 10.25f, true, 0f, 11.25f, 24)]
    [TestCase(Zoomed | Aiming, 0, 1 << (RuneHaste - 64), 25, null, 0f, 10.25f, true, 0f, 10.75f, 24)]
    public void Run_ASniperRifleShot_SpendsTheChargeAndTimesTheRezoom(
        int conditions, int secondWord, int thirdWord, int ammo, string? attribute, float value,
        float unzoom, bool rezoom, float nextSecondary, float nextPrimary, int left)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper(ammo: ammo);
        player.Conditions = new PlayerConditions(conditions, secondWord, thirdWord, 0, 0);
        weapon.Weapon = weapon.Weapon with { ChargedDamage = 50f };
        AttributeHooks? hooks = attribute is null ? null : OwnAttribute(player, attribute, value);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.UnzoomTime, weapon.WeaponLocal.RezoomAfterShot, weapon.Weapon.NextSecondaryAttack, weapon.Weapon.NextPrimaryAttack)
            .ShouldBe((unzoom, rezoom, nextSecondary, nextPrimary));
        (weapon.Weapon.ChargedDamage, player.PlayerNetworked.Ammo[PrimaryAmmo], weapon.Sequence).ShouldBe((0f, left, Fire));
    }

    /// <summary>
    /// `CTFSniperRifle::CanFireCriticalShot` (`:1004-1060`), asked with no headshot (`tf_weaponbase.cpp:1605-1617`): a crit
    /// boost crits, and nothing else reaches the random roll, so the bucket never fills. The base would add the shot's 60.
    /// </summary>
    [TestCase(false, false)]
    [TestCase(true, true)]
    public void Run_ASniperRifleShot_RollsNoRandomCrit(bool boosted, bool crit)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper();
        player.Conditions = new PlayerConditions(boosted ? 1 << CritBoosted : 0, 0, 0, 0, 0);

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.CurrentAttackIsCrit, weapon.WeaponCrits.TokenBucket, weapon.WeaponCrits.Checks).ShouldBe((crit, 300f, 1));
    }

    /// <summary>
    /// `sniper_only_fire_zoomed` (`:708-713`) denies an unzoomed shot, its sound half a second apart
    /// (`HandleNoScopeFireDeny`, `:718-731`). The controls are zoomed, or without the attribute.
    /// </summary>
    [TestCase(0, 1f, 10.5f, 25)]
    [TestCase(Zoomed | Aiming, 1f, 0f, 24)]
    [TestCase(0, 0f, 0f, 24)]
    public void Run_ASniperRifleThatMustBeZoomed_DeniesAnUnzoomedShot(int conditions, float onlyZoomed, float emptySound, int left)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildSniper(ammo: 25);
        player.Conditions = new PlayerConditions(conditions, 0, 0, 0, 0);
        AttributeHooks hooks = OwnAttribute(player, "sniper_only_fire_zoomed", onlyZoomed);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.NextEmptySoundTime, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((emptySound, left));
    }

    /// <summary>
    /// `HandleZooms` (`:267-324`) without a zoom: attack2 due while a rezoom or an unzoom waits cancels the rezoom and holds
    /// the next zoom off to `m_flRezoomTime + 0.3`, -1 being `ResetTimers`'; a rezoom due with no ammo ends without zooming
    /// (`ZoomIn`, `:523-545`). The control's rezoom is not due.
    /// </summary>
    [TestCase(-1f, 10.5f, InAttack2, 25, 10.8f, -1f, -1f)]
    [TestCase(10.5f, -1f, InAttack2, 25, -0.7f, -1f, 10.5f)]
    [TestCase(-1f, 9.5f, 0, 0, 0f, -1f, -1f)]
    [TestCase(-1f, 10.5f, 0, 25, 0f, 10.5f, -1f)]
    public void Run_ASniperRifleRezoom_IsCancelledOrEndsWithoutAmmo(
        float unzoom, float rezoom, int buttons, int ammo, float nextSecondary, float rezoomAfter, float unzoomAfter)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildSniper(ammo: ammo);
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 11f };
        weapon.WeaponLocal = weapon.WeaponLocal with { UnzoomTime = unzoom, RezoomTime = rezoom };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.NextSecondaryAttack, weapon.WeaponLocal.RezoomTime, weapon.WeaponLocal.UnzoomTime).ShouldBe((nextSecondary, rezoomAfter, unzoomAfter));
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildSniper(string className = "CTFSniperRifle", int ammo = 25)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build(className, reloadsSingly: false, clip: -1, ammo: ammo);
        player.PlayerClass = 2;
        list.IntervalPerTick = 0.25f;
        weapon.WeaponLocal = weapon.WeaponLocal with { UnzoomTime = -1f, RezoomTime = -1f };
        return (list, player, weapon, viewModel);
    }

    /// <summary>
    /// `CTFSniperRifleClassic::ItemPostFrame` (`tf_weapon_sniperrifle.cpp`) idles whenever it neither charges nor fires: with
    /// no button, and with the attack held before `m_flNextPrimaryAttack`, since its idle asks only `ReloadOrSwitchWeapons`
    /// and `m_bInReload`. The control is the modern rifle, which idles only with both attacks up (`:420-424`).
    /// </summary>
    [TestCase("CTFSniperRifleClassic", 0, Idle)]
    [TestCase("CTFSniperRifleClassic", InAttack, Idle)]
    [TestCase("CTFSniperRifle", InAttack, 0)]
    public void Run_AClassicDueItsIdle_IdlesWithTheAttackHeldBeforeItIsDue(string className, int buttons, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildSniper(className);
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 20f };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
    }

    /// <summary>
    /// `CWeaponMedigun::ItemPostFrame` (`tf_weapon_medigun.cpp:1531-1631`) with the attack released: a healing gun detaches
    /// (`RemoveHealingTarget`, `:1655-1746`), clearing the target and `m_bHealing` and sending the post-fire, whose length
    /// times the next idle; `m_bAttacking` is false at every frame's start (`:1552`). The control is not healing: its target
    /// stays, and its idle is not due.
    /// </summary>
    [TestCase(true, null, PostFire, 10.3f)]
    [TestCase(false, Player, 0, 20f)]
    public void Run_AMedigunWithTheAttackReleased_DetachesWithThePostFire(bool healing, int? target, int sequence, float idle)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMedigun();
        weapon.Weapon = weapon.Weapon with { Healing = healing, Attacking = true, HealingTarget = Player, TimeWeaponIdle = 20f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.Healing, weapon.Weapon.Attacking, weapon.Weapon.HealingTarget).ShouldBe((false, false, target));
        (weapon.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((sequence, idle));
    }

    /// <summary>
    /// A medigun that cannot attack, here taunting, detaches and returns before anything else (`:1538-1542`): the target goes
    /// even when not healing, `m_bAttacking` keeps its value, and neither attack is reached, so the frame commits.
    /// </summary>
    [TestCase(true, PostFire)]
    [TestCase(false, 0)]
    public void Run_AMedigunThatCannotAttack_DetachesAndReturns(bool healing, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMedigun();
        player.Conditions = new PlayerConditions(1 << Taunting, 0, 0, 0, 0);
        weapon.Weapon = weapon.Weapon with { Healing = healing, Attacking = true, HealingTarget = Player, ChargeLevel = 1f, TimeWeaponIdle = 9f };

        Prediction().Run(list, Command(10f, InAttack | InAttack2), firstTime: true);

        (weapon.Weapon.Healing, weapon.Weapon.Attacking, weapon.Weapon.HealingTarget, weapon.Sequence).ShouldBe((false, true, (int?)null, sequence));
        player.PlayerLocal.Buttons.ShouldBe(InAttack | InAttack2);
    }

    /// <summary>
    /// `tf_medigun_autoheal` (`:82`, 0 by default) makes the attack a toggle (`:1553-1584`): a released button lets the next
    /// press change target, and a healing gun no longer the active weapon detaches. The control is the default, which reads
    /// no latch.
    /// </summary>
    [TestCase(true, false, WeaponIsActive, true, false, 0)]
    [TestCase(true, true, 1, true, false, PostFire)]
    [TestCase(false, false, WeaponIsActive, false, false, 0)]
    public void Run_AMedigunOnAutoHeal_LatchesTheButtonAndDetachesWhenPutAway(
        bool autoHeal, bool healing, int state, bool canChange, bool healingAfter, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMedigun();
        weapon.Weapon = weapon.Weapon with { Healing = healing, State = state, TimeWeaponIdle = 20f };
        weapon.WeaponLocal = weapon.WeaponLocal with { CanChangeTarget = false };

        new TfWeaponPrediction(Scripts(), hooks: null, items: null) { MedigunAutoHeal = () => autoHeal }.Run(list, Command(10f, 0), firstTime: true);

        (weapon.WeaponLocal.CanChangeTarget, weapon.Weapon.Healing, weapon.Sequence).ShouldBe((canChange, healingAfter, sequence));
    }

    /// <summary>
    /// `CWeaponMedigun::WeaponIdle` (`:2017-2030`) asks `HasWeaponIdleTimeElapsed` before the base, whose lowered branches
    /// do not wait for it (`tf_weaponbase.cpp:2758-2796`): an idle left on the lowered activity returns to idle only when due.
    /// </summary>
    [TestCase(20f, 0, 20f)]
    [TestCase(9f, Idle, 12f)]
    public void Run_AMedigunIdle_WaitsForTheIdleTimeFirst(float timeIdle, int sequence, float idleAfter)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildMedigun();
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = timeIdle };
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf("ACT_VM_IDLE_LOWERED") };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((sequence, idleAfter));
    }

    /// <summary>
    /// `CWeaponMedigun::SecondaryAttack` (`:1807-1877`): an übercharge short of full, or of the Vaccinator's quarter chunk
    /// (`GetMinChargeAmount`, `:803-813`, `weapon_medigun_resist_num_chunks` 4), or already draining, is denied with a flash
    /// and a sound alone; a Vaccinator (`set_weapon_mode` 3) already under its resist's übercharge (58 plus the resist,
    /// `:66-71`, `:818-833`, `:906-915`) returns unless a patient lacks it. Those frames commit, so the due idle is sent; a
    /// release adds conditions this port does not predict, so it refuses and nothing is sent.
    /// </summary>
    [TestCase(false, 0.5f, false, false, false, Idle)]
    [TestCase(false, 1f, true, false, false, Idle)]
    [TestCase(false, 1f, false, false, false, 0)]
    [TestCase(true, 0.2f, false, false, false, Idle)]
    [TestCase(true, 0.3f, false, false, false, 0)]
    [TestCase(true, 0.3f, false, true, null, Idle)]
    [TestCase(true, 0.3f, false, true, true, Idle)]
    [TestCase(true, 0.3f, false, true, false, 0)]
    public void Run_AMedigunUber_IsDeniedOrRefused(bool resist, float charge, bool release, bool ownerUber, bool? patientUber, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildMedigun();
        PlayerConditions uber = new(0, 1 << (UberBulletResist - 32), 0, 0, 0);
        player.Conditions = ownerUber ? uber : default;
        int? target = null;
        if (patientUber is { } patientInUber)
        {
            ClientEntity patient = list.Create(2);
            patient.IsPlayer = true;
            patient.Conditions = patientInUber ? uber : default;
            target = 2;
        }

        weapon.Weapon = weapon.Weapon with { ChargeLevel = charge, ChargeRelease = release, HealingTarget = target, TimeWeaponIdle = 9f };
        AttributeHooks? hooks = resist ? OwnAttribute(player, "set_weapon_mode", 3f) : null;

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack2), firstTime: true);

        weapon.Sequence.ShouldBe(sequence);
        weapon.Weapon.ChargeRelease.ShouldBe(release);
    }

    /// <summary>
    /// `CTFCompoundBow::ItemPostFrame` (`tf_weapon_compound_bow.cpp:435-477`): a lowered bow (`m_bNoFire`) does not draw
    /// again (`PrimaryAttack`, `:193-194`) until both buttons are up (`:457-466`), and idles meanwhile (`:473-476`). With
    /// both up the base's idle runs instead. The control holds attack2 without the flag: nothing to lower, no idle.
    /// </summary>
    [TestCase(InAttack, true, true, Idle)]
    [TestCase(0, true, false, Idle)]
    [TestCase(InAttack2, false, false, 0)]
    public void Run_ABowAfterLowering_DrawsNoArrowUntilBothButtonsAreUp(int buttons, bool noFire, bool noFireAfter, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildBow();
        weapon.Weapon = weapon.Weapon with { NoFire = noFire, TimeWeaponIdle = 9f };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Weapon.NoFire, weapon.Weapon.ChargeBeginTime, weapon.Sequence).ShouldBe((noFireAfter, 0f, sequence));
    }

    /// <summary>
    /// A nocked arrow held (`PrimaryAttack`'s else, `:254-263`) changes nothing but the fire duration. At a full charge,
    /// `GetCurrentCharge() == 1` asks whether the view model's sequence finished (`:468-471`), which this port does not
    /// hold, so it refuses and nothing commits.
    /// </summary>
    [TestCase(9.5f, 0.25f)]
    [TestCase(9f, 0f)]
    public void Run_ABowHeldDrawn_KeepsItsChargeUntilFull(float chargeBegin, float fireDuration)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildBow();
        weapon.Weapon = weapon.Weapon with { ChargeBeginTime = chargeBegin, NextPrimaryAttack = 9f };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.FireDuration, weapon.Weapon.ChargeBeginTime).ShouldBe((fireDuration, chargeBegin));
    }

    /// <summary>
    /// `CTFKnife::BackstabVMThink` (`tf_weapon_knife.cpp:637-692`): a raised hand on an idling knife that cannot attack
    /// (a taunt) comes down with `ACT_BACKSTAB_VM_DOWN`, without the swing trace mattering. A knife busy with another
    /// activity, or with its hand down, is left alone. The taunt latches `m_bWasTaunting` (`:565-568`) in every case.
    /// </summary>
    [TestCase("ACT_VM_IDLE", true, false, BackstabDown)]
    [TestCase("ACT_VM_IDLE", false, false, 0)]
    [TestCase("ACT_VM_HITCENTER", true, true, 0)]
    public void Run_AKnifeThatCannotAttack_LowersARaisedHandWhileIdling(string activity, bool ready, bool readyAfter, int sequence)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = BuildKnife();
        player.Conditions = new PlayerConditions(1 << Taunting, 0, 0, 0, 0);
        weapon.Weapon = weapon.Weapon with { ReadyToBackstab = ready, TimeWeaponIdle = 20f };
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf(activity) };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.ReadyToBackstab, weapon.Sequence, weapon.WeaponUnpredicted.WasTaunting).ShouldBe((readyAfter, sequence, true));
    }

    /// <summary>
    /// `CTFKnife::SendWeaponAnim` (`:697-716`): with the hand raised, the base idle's `ACT_VM_IDLE` is played as
    /// `ACT_BACKSTAB_VM_IDLE`. `ACT_BACKSTAB_VM_UP` is not one of the think's idles (`:651-654`), so no trace runs.
    /// </summary>
    [TestCase(true, BackstabIdle)]
    [TestCase(false, Idle)]
    public void Run_AKnifeWithTheHandRaised_IdlesAsABackstabIdle(bool ready, int sequence)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildKnife();
        weapon.Weapon = weapon.Weapon with { ReadyToBackstab = ready, TimeWeaponIdle = 9f };
        weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf("ACT_BACKSTAB_VM_UP") };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.ReadyToBackstab, weapon.Sequence).ShouldBe((ready, sequence));
    }

    /// <summary>
    /// The frame a taunt ends (`:569-589`) clears the latch and asks `CanDeploy` (`:521-532`): a Spy-cicle regrown since
    /// its melt (1.5 seconds against a 1 second regrowth) stays out, and the frame goes on to the base idle. One not yet
    /// regrown switches away, which refuses (a refusal case).
    /// </summary>
    [Test]
    public void Run_AKnifeRegrownAfterATaunt_ClearsTheLatchAndStaysOut()
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildKnife();
        weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { WasTaunting = true };
        weapon.Item = weapon.Item! with { KnifeExists = false, KnifeMeltTimestamp = 8.5f, KnifeRegenerateDuration = 1f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.WeaponUnpredicted.WasTaunting, weapon.Sequence).ShouldBe((false, Idle));
    }

    /// <summary>
    /// `CTFRobotArm::PrimaryAttack` (`tf_weapon_wrench.cpp:468-485`): a combo older than `ROBOARM_COMBO_TIMEOUT` (1 second,
    /// `:32`) restarts, and a third hit due makes the swing a melee crit. `DoViewModelAnimation` (`:532-542`) plays
    /// `ACT_ITEM2_VM_SWINGHARD` on that third hit and `ACT_ITEM2_VM_HITCENTER` otherwise, whatever the crit.
    /// </summary>
    [TestCase(2, 9.5f, 2, ArmSwingHard, true)]
    [TestCase(2, 8.5f, 0, ArmHitCenter, false)]
    [TestCase(1, 9.5f, 1, ArmHitCenter, false)]
    public void Run_ARobotArmSwing_PlaysTheCombosAnimation(int combo, float lastHit, int comboAfter, int sequence, bool thirdHit)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFRobotArm", reloadsSingly: false, clip: -1);
        player.PlayerClass = 9;
        weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = -1 };
        weapon.WeaponLocal = weapon.WeaponLocal with { ComboCount = combo, LastComboHit = lastHit };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.WeaponLocal.ComboCount, weapon.Sequence).ShouldBe((comboAfter, sequence));
        if (thirdHit)
        {
            weapon.WeaponLocal.CurrentAttackIsCrit.ShouldBeTrue();
        }
    }

    /// <summary>
    /// `CTFWeaponPDA::SecondaryAttack` (`tf_weapon_pda.cpp:103-119`) is semi-automatic: it latches attack2 and waits half
    /// a second, and with the latch already set it does nothing. `C_TFWeaponBuilder::SecondaryAttack`, the sapper's too,
    /// waits 0.2 (`c_tf_weapon_builder.cpp:143-158`). `DoClassSpecialSkill` acts only for a spy, demoman or engineer
    /// (`tf_player_shared.cpp:12311-12384`), so a scout's frame has nothing to refuse.
    /// </summary>
    [TestCase("CTFWeaponPDA_Spy", false, true, 10.5f)]
    [TestCase("CTFWeaponPDA_Spy", true, true, 0f)]
    [TestCase("CTFWeaponPDA_Engineer_Build", false, true, 10.5f)]
    [TestCase("CTFWeaponSapper", false, true, 10.2f)]
    [TestCase("CTFWeaponBuilder", true, true, 0f)]
    public void Run_APdaSecondary_LatchesUntilReleased(string className, bool latched, bool latchedAfter, float nextSecondary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: -1);
        player.PlayerClass = 1;
        weapon.WeaponLocal = weapon.WeaponLocal with { InAttack2 = latched };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        (weapon.WeaponLocal.InAttack2, weapon.Weapon.NextSecondaryAttack).ShouldBe((latchedAfter, nextSecondary));
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildKnife()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build("CTFKnife", reloadsSingly: false, clip: -1);
        player.PlayerClass = ClassSpy;
        weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = -1 };
        return (list, player, weapon, viewModel);
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildBow()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build("CTFCompoundBow", reloadsSingly: false, clip: 1, ammo: 12);
        player.PlayerClass = 2;
        list.IntervalPerTick = 0.25f;
        return (list, player, weapon, viewModel);
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildMedigun()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build("CWeaponMedigun", reloadsSingly: false, clip: -1);
        player.PlayerClass = 5;
        weapon.Weapon = weapon.Weapon with { State = WeaponIsActive };
        weapon.WeaponLocal = weapon.WeaponLocal with { CanChangeTarget = true };
        return (list, player, weapon, viewModel);
    }

    /// <summary>
    /// `CTFWeaponFlameBall::ItemPostFrame` (`tf_weapon_dragons_fury.cpp:245-278`) calls no base, so neither `m_bLowered`
    /// nor a held attack before `m_flNextPrimaryAttack` keeps it from `CTFFlameThrower::WeaponIdle` (`:480-485`), which
    /// idles the state. The control is the flamethrower lowered, whose base frame returns before its idle.
    /// </summary>
    [TestCase("CTFWeaponFlameBall", 0, false, Idle, FlameIdle)]
    [TestCase("CTFWeaponFlameBall", InAttack, false, Idle, FlameIdle)]
    [TestCase("CTFWeaponFlameBall", 0, true, Idle, FlameIdle)]
    [TestCase("CTFFlameThrower", 0, true, 0, FlameFiring)]
    public void Run_ADragonsFuryDueItsIdle_IdlesLoweredOrWithTheAttackHeldBeforeItIsDue(
        string className, int buttons, bool lowered, int sequence, int state)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = BuildFlamethrower(FlameFiring, className: className);
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 20f, Lowered = lowered };

        Prediction().Run(list, Command(10f, buttons), firstTime: true);

        (weapon.Sequence, weapon.Weapon.WeaponState).ShouldBe((sequence, state));
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildFlamethrower(
        int state, int ammo = 200, string className = "CTFFlameThrower")
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build(className, reloadsSingly: false, clip: -1, ammo: ammo);
        player.PlayerClass = 7;
        weapon.Weapon = weapon.Weapon with { WeaponState = state };
        return (list, player, weapon, viewModel);
    }

    /// <summary>Hooks over one additive attribute in the player's own list, which every hook he owns reads.</summary>
    private static AttributeHooks OwnAttribute(ClientEntity player, string attributeClass, float value)
    {
        player.OwnAttributes = [new EconAttributeValue(1, BitConverter.SingleToInt32Bits(value))];
        return new AttributeHooks(Content.Assets.ItemSchema.Read(Encoding.UTF8.GetBytes($$"""
            "items_game"
            {
                "attributes" { "1" { "name" "own" "attribute_class" "{{attributeClass}}" "description_format" "value_is_additive" } }
                "items" { }
            }
            """)));
    }

    /// <summary>
    /// vstdlib's stream is one per client (`random.h:17-115`), so a machine two hosts share keeps each host's position on its
    /// own list. Host A is at seed S with nothing drawn, and its weapon's `m_iCurrentSeed` is already S, so its roll does not
    /// reseed (`tf_weaponbase.cpp:1685-1689`) and draws its first number: A ends at (S, 1). The control: with no other host
    /// rolling first, the same. Before, B's roll left the one stream at (T, 1) and A continued it to (T, 2).
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Run_TwoHostsOnOneMachine_EachRollsFromItsOwnStream(bool otherRollsFirst)
    {
        TfWeaponPrediction machine = Prediction();
        (ClientEntityList a, _, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        (ClientEntityList b, _, _, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        int seed = Tf2DemoSalvage.Core.Primitives.SharedRandom.CommandSeed(7) ^ ((WeaponIndex << 8) | Player);
        weapon.WeaponLocal = weapon.WeaponLocal with { CurrentSeed = seed };
        a.RandomStream = new Tf2DemoSalvage.Core.Primitives.RandomStreamPosition(seed, 0);
        if (otherRollsFirst)
        {
            machine.Run(b, Command(10f, InAttack, number: 9), firstTime: true);
        }

        machine.Run(a, Command(10f, InAttack, number: 7), firstTime: true);

        a.RandomStream.ShouldBe(new Tf2DemoSalvage.Core.Primitives.RandomStreamPosition(seed, 1));
    }

    private const int MeleeMask = (WeaponIndex << 16) | (Player << 8);

    private static int RollFor(int commandNumber, int mask = (WeaponIndex << 8) | Player)
    {
        Tf2DemoSalvage.Core.Primitives.UniformRandomStream stream = new();
        stream.SetSeed(Tf2DemoSalvage.Core.Primitives.SharedRandom.CommandSeed(commandNumber) ^ mask);
        return stream.RandomInt(0, 9999);
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) BuildMelee(int playerClass = 1, string className = "CTFBat")
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build(className, reloadsSingly: false, clip: -1);
        player.PlayerClass = playerClass;
        weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = -1 };
        return (list, player, weapon, viewModel);
    }

    [Test]
    public void Run_AnyCommand_UpdatesTheButtonStateFromTheLastCommands()
    {
        (ClientEntityList list, ClientEntity player, _, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        player.PlayerLocal = player.PlayerLocal with { Buttons = InAttack };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        player.PlayerLocal.ShouldBe(new PlayerHeld(Buttons: InAttack2, ButtonLast: InAttack, ButtonPressed: InAttack2, ButtonReleased: InAttack));
    }

    [Test]
    public void Run_AShotgunShortOfItsClip_StartsAReloadOnTheStartAnimationsLength()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) = Build("CTFShotgun_Soldier", reloadsSingly: true);

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Weapon.ReloadMode.ShouldBe(1);
        weapon.Weapon.NextPrimaryAttack.ShouldBe(10.5f);
        weapon.Weapon.TimeWeaponIdle.ShouldBe(10.5f);
        weapon.Weapon.Clip1.ShouldBe(2);
        weapon.Sequence.ShouldBe(ReloadStart);
        viewModel.Sequence.ShouldBe(ReloadStart);
        player.PlayerNetworked.NextAttack.ShouldBe(10.5f);
        player.PlayerNetworked.Ammo[PrimaryAmmo].ShouldBe(32);

        // On the entity, where a host's checkpoint copies them (`tf_weaponbase.cpp:1991`, `basecombatweapon_shared.cpp:2402-2403`).
        weapon.WeaponUnpredicted.ShouldBe(new WeaponUnpredicted(IdealActivity: SharedActivities.IndexOf("ACT_RELOAD_START")));

        // `CTFPlayer::ItemPostFrame` restores the buttons the autoreload's IN_RELOAD was added to.
        player.PlayerLocal.Buttons.ShouldBe(0);
    }

    [Test]
    public void Run_ThreeCommandsOfAReloadingShotgun_LoadOneShellAndLoopAgain()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, 0), firstTime: true);
        prediction.Run(list, Command(10.5f, 0), firstTime: true);
        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack, weapon.Sequence).ShouldBe((2, 10.75f, ReloadLoop));

        // CONTINUE loads a shell, goes back to RELOADING, and `ReloadSinglyPostFrame` runs that at once.
        prediction.Run(list, Command(10.75f, 0), firstTime: true);
        (weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((3, 31));
        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack, player.PlayerNetworked.NextAttack).ShouldBe((2, 11f, 11f));
    }

    /// <summary>
    /// `ReloadSingly`'s loop times a grenade launcher by its script's `TimeReload`, 0.5, and every other class by the loop
    /// animation's length, 0.25 (`tf_weaponbase.cpp:2013-2021`).
    /// </summary>
    [TestCase("CTFGrenadeLauncher", 11f)]
    [TestCase("CTFShotgun_Soldier", 10.75f)]
    public void Run_ASingleReloadsLoop_TimesAGrenadeLauncherByItsScript(string className, float nextAttack)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(className, reloadsSingly: true);
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, 0), firstTime: true);
        prediction.Run(list, Command(10.5f, 0), firstTime: true);

        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack).ShouldBe((2, nextAttack));
    }

    /// <summary>
    /// `CTFScatterGun::FireBullet` with `set_scattergun_has_knockback` pushes an airborne firer back and stuns him
    /// (`tf_weapon_shotgun.cpp:317-361`), on the client too; not ported, so the shot refuses and nothing moves. The control:
    /// without the attribute it fires, one shell gone.
    /// </summary>
    [TestCase(1f, 2)]
    [TestCase(0f, 1)]
    public void Run_AScattergunWithKnockbackFiring_Refuses(float knockback, int clip)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFScatterGun", reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 1 };
        AttributeHooks hooks = OwnAttribute(player, "set_scattergun_has_knockback", knockback);

        new TfWeaponPrediction(Scripts(), hooks, items: null).Run(list, Command(10f, InAttack), firstTime: true);

        weapon.Weapon.Clip1.ShouldBe(clip);
    }

    /// <summary>
    /// An activity reached through a transition sequence leaves `ACT_TRANSITION`, which only `MaintainIdealActivity` in the
    /// active `ItemPreFrame` moves on once the view model's sequence ends (`basecombatweapon_shared.cpp:1642-1644`,
    /// `:2370-2386`); not ported, so the animation refuses and the reload does not start. The control: no transition, it starts.
    /// </summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Run_AnAnimationThroughATransitionSequence_Refuses(bool transition, int reloadMode)
    {
        (ClientEntityList list, _, ClientEntity weapon, _) = Build(
            "CTFShotgun_Soldier", reloadsSingly: true, transition: transition ? (_, _) => 99 : null);

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        weapon.Weapon.ReloadMode.ShouldBe(reloadMode);
    }

    [Test]
    public void Run_TheLastShellOfAShotgun_FinishesAndReturnsToStart()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { Clip1 = 5, ReloadMode = 2, TimeWeaponIdle = 10f, NextPrimaryAttack = 10f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((6, 31));
        (weapon.Weapon.ReloadMode, weapon.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((0, ReloadFinish, 10.5f));
    }

    /// <summary>
    /// The Shortstop's shove (`CTFPistol_ScoutPrimary::SecondaryAttack`, `tf_weapon_pistol.cpp:94-114`): the alt-attack
    /// animation, 0.6 to the next shot and 1.5 to the next shove. `m_flPushTime` is read only by its own `Push`, whose
    /// client body counts a statistic (`:119-213`), so nothing here holds it. Cloaked, `CanAttack` says no and nothing moves.
    /// </summary>
    [TestCase(false, Shove, 10.6f, 11.5f)]
    [TestCase(true, 0, 0f, 0f)]
    public void Run_AShortstopShove_WaitsItsOwnTimes(bool cloaked, int sequence, float nextPrimary, float nextSecondary)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFPistol_ScoutPrimary", reloadsSingly: false);
        player.PlayerClass = 1;
        player.Conditions = cloaked ? new PlayerConditions(1 << PlayerConditions.Stealthed, 0, 0, 0, 0) : default;
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 20f };

        Prediction().Run(list, Command(10f, InAttack2), firstTime: true);

        (weapon.Sequence, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.NextSecondaryAttack).ShouldBe((sequence, nextPrimary, nextSecondary));
    }

    /// <summary>
    /// The syringe gun reloads as the base does: `CTFSyringeGun` overrides only the switch's speed, the shot's ammo and
    /// `HasPrimaryAmmo` under `ubercharge_ammo` (`tf_weapon_syringegun.cpp:58-122`).
    /// </summary>
    [TestCase("CTFSMG")]
    [TestCase("CTFSyringeGun")]
    [TestCase("CTFChargedSMG")]
    public void Run_AClipGunReload_WaitsTheAnimationLessAFifthThenFillsTheClip(string className)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: 0, ammo: 75);
        TfWeaponPrediction prediction = Prediction();

        prediction.Run(list, Command(10f, 0), firstTime: true);
        float done = 10f + Math.Max(0.25f - 0.2f, 0.00001f);
        (weapon.WeaponLocal.InReload, weapon.Weapon.Clip1, player.PlayerNetworked.NextAttack, weapon.Weapon.NextPrimaryAttack).ShouldBe((true, 0, done, done));

        prediction.Run(list, Command(done, 0), firstTime: true);
        (weapon.WeaponLocal.InReload, weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((false, 25, 50));
    }

    [TestCase("CTFScatterGun", 26)]
    [TestCase("CTFSodaPopper", 26)]
    [TestCase("CTFShotgun_Soldier", 27)]
    public void Run_AClipReloadFinishing_TakesWhatTheClassTakes(string className, int ammoAfter)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build(className, reloadsSingly: false, clip: 1);
        weapon.WeaponLocal = weapon.WeaponLocal with { InReload = true };
        weapon.Weapon = weapon.Weapon with { NextPrimaryAttack = 10f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        // The scattergun "takes a whole clip worth of ammo to reload, causing us to lose whatever was chambered".
        (weapon.Weapon.Clip1, player.PlayerNetworked.Ammo[PrimaryAmmo]).ShouldBe((6, ammoAfter));
    }

    [Test]
    public void Run_AttackDuringASingleReload_AbortsItInTheBusyFrame()
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, _) = Build("CTFShotgun_Soldier", reloadsSingly: true);
        weapon.Weapon = weapon.Weapon with { ReloadMode = 1, ReloadPriorNextFire = 9f, NextPrimaryAttack = 11f };
        player.PlayerNetworked = player.PlayerNetworked with { NextAttack = 11f };

        Prediction().Run(list, Command(10f, InAttack), firstTime: true);

        (weapon.Weapon.ReloadMode, weapon.Weapon.NextPrimaryAttack, weapon.Weapon.TimeWeaponIdle).ShouldBe((0, 10f, 15f));
        player.PlayerNetworked.NextAttack.ShouldBe(10f);
    }

    [Test]
    public void Run_AFullWeaponPastItsIdleTime_SendsTheIdleAnimation()
    {
        (ClientEntityList list, _, ClientEntity weapon, ClientEntity viewModel) = Build("CTFShotgun_Soldier", reloadsSingly: true, clip: 6);
        weapon.Weapon = weapon.Weapon with { TimeWeaponIdle = 9f };

        Prediction().Run(list, Command(10f, 0), firstTime: true);

        (weapon.Sequence, viewModel.Sequence, weapon.Weapon.TimeWeaponIdle).ShouldBe((Idle, Idle, 12f));
    }

    public enum Refusal
    {
        AttackWhileDisguised,
        DemomanSwing,
        SelfMarkForDeath,
        FlameRocketProjectile,
        FullClipAllAtOnce,
        RingOfFire,
        AmmoWhileAiming,
        FlameSpinUp,
        FlameRage,
        SniperZoom,
        SniperUnzoom,
        SniperRezoom,
        SniperJumpWhileZoomed,
        SniperEnemyUnderCrosshair,
        SniperRage,
        MedigunHeal,
        MedigunAutoHealing,
        MedigunDrainingHolstered,
        BowDraw,
        BowRelease,
        BowLower,
        BowLowerWhenUnable,
        BowOutOfArrows,
        BowShotPlaying,
        KnifeStab,
        KnifeBackstabTrace,
        KnifeCloak,
        KnifeMeltedAfterATaunt,
        KnifeDisguiseImpulse,
        RobotArmSmack,
        RobotArmTeleport,
        PdaCancel,
        PdaCloak,
        PdaDisguiseImpulse,
        BuilderPrimary,
        SapperCloak,
        RevengeCritSpent,
        RevengeCritBoostRemoved,
        SyringeUberChargeAmmo,
        SodaPopperHype,
        RevolverLastShotCrits,
        RevolverSapperCrit,
        ChargedSmgMinicrit,
        CrossbowMilkBolt,
        FlareGunCharging,
        JarSpecialSkill,
        JarRecharging,
        GasPasserThrow,
        CaberSmack,
        SandmanBall,
        BannerHorn,
        EnergyShot,
        EnergyNoDrain,
        EnergyInReload,
        ParticleCannonCharging,
        ClassicCannotAttack,
        ClassicZoom,
        ClassicCharge,
        ClassicFire,
        FlameBallAirblast,
        FlameBallShot,
        ManmelterRevengeCrit,
        ManmelterCharging,
        ManmelterVacuum,
        LunchboxDrop,
        MetalAmmo,
        RocketPackTransition,
        RocketPackWaiting,
        RocketPackLaunch,
        RocketPackPress,
        Switch,
        Inspect,
        EffectBarOnAnotherWeapon,
        Dead,
        UnsupportedClass,
    }

    [TestCase(Refusal.AttackWhileDisguised)]
    [TestCase(Refusal.DemomanSwing)]
    [TestCase(Refusal.SelfMarkForDeath)]
    [TestCase(Refusal.FlameRocketProjectile)]
    [TestCase(Refusal.FullClipAllAtOnce)]
    [TestCase(Refusal.RingOfFire)]
    [TestCase(Refusal.AmmoWhileAiming)]
    [TestCase(Refusal.FlameSpinUp)]
    [TestCase(Refusal.FlameRage)]
    [TestCase(Refusal.SniperZoom)]
    [TestCase(Refusal.SniperUnzoom)]
    [TestCase(Refusal.SniperRezoom)]
    [TestCase(Refusal.SniperJumpWhileZoomed)]
    [TestCase(Refusal.SniperEnemyUnderCrosshair)]
    [TestCase(Refusal.SniperRage)]
    [TestCase(Refusal.MedigunHeal)]
    [TestCase(Refusal.MedigunAutoHealing)]
    [TestCase(Refusal.MedigunDrainingHolstered)]
    [TestCase(Refusal.BowDraw)]
    [TestCase(Refusal.BowRelease)]
    [TestCase(Refusal.BowLower)]
    [TestCase(Refusal.BowLowerWhenUnable)]
    [TestCase(Refusal.BowOutOfArrows)]
    [TestCase(Refusal.BowShotPlaying)]
    [TestCase(Refusal.KnifeStab)]
    [TestCase(Refusal.KnifeBackstabTrace)]
    [TestCase(Refusal.KnifeCloak)]
    [TestCase(Refusal.KnifeMeltedAfterATaunt)]
    [TestCase(Refusal.KnifeDisguiseImpulse)]
    [TestCase(Refusal.RobotArmSmack)]
    [TestCase(Refusal.RobotArmTeleport)]
    [TestCase(Refusal.PdaCancel)]
    [TestCase(Refusal.PdaCloak)]
    [TestCase(Refusal.PdaDisguiseImpulse)]
    [TestCase(Refusal.BuilderPrimary)]
    [TestCase(Refusal.SapperCloak)]
    [TestCase(Refusal.RevengeCritSpent)]
    [TestCase(Refusal.RevengeCritBoostRemoved)]
    [TestCase(Refusal.SyringeUberChargeAmmo)]
    [TestCase(Refusal.SodaPopperHype)]
    [TestCase(Refusal.RevolverLastShotCrits)]
    [TestCase(Refusal.RevolverSapperCrit)]
    [TestCase(Refusal.ChargedSmgMinicrit)]
    [TestCase(Refusal.CrossbowMilkBolt)]
    [TestCase(Refusal.FlareGunCharging)]
    [TestCase(Refusal.JarSpecialSkill)]
    [TestCase(Refusal.JarRecharging)]
    [TestCase(Refusal.GasPasserThrow)]
    [TestCase(Refusal.CaberSmack)]
    [TestCase(Refusal.SandmanBall)]
    [TestCase(Refusal.BannerHorn)]
    [TestCase(Refusal.EnergyShot)]
    [TestCase(Refusal.EnergyNoDrain)]
    [TestCase(Refusal.EnergyInReload)]
    [TestCase(Refusal.ParticleCannonCharging)]
    [TestCase(Refusal.ClassicCannotAttack)]
    [TestCase(Refusal.ClassicZoom)]
    [TestCase(Refusal.ClassicCharge)]
    [TestCase(Refusal.ClassicFire)]
    [TestCase(Refusal.FlameBallAirblast)]
    [TestCase(Refusal.FlameBallShot)]
    [TestCase(Refusal.ManmelterRevengeCrit)]
    [TestCase(Refusal.ManmelterCharging)]
    [TestCase(Refusal.ManmelterVacuum)]
    [TestCase(Refusal.LunchboxDrop)]
    [TestCase(Refusal.MetalAmmo)]
    [TestCase(Refusal.RocketPackTransition)]
    [TestCase(Refusal.RocketPackWaiting)]
    [TestCase(Refusal.RocketPackLaunch)]
    [TestCase(Refusal.RocketPackPress)]
    [TestCase(Refusal.Switch)]
    [TestCase(Refusal.Inspect)]
    [TestCase(Refusal.EffectBarOnAnotherWeapon)]
    [TestCase(Refusal.Dead)]
    [TestCase(Refusal.UnsupportedClass)]
    public void Run_ACommandReachingAPathNotPorted_ChangesNoWeaponButMovesTheButtons(Refusal refusal)
    {
        (ClientEntityList list, ClientEntity player, ClientEntity weapon, ClientEntity viewModel) =
            Build(
                refusal switch
                {
                    Refusal.UnsupportedClass => "CTFGrapplingHook",
                    Refusal.DemomanSwing or Refusal.SelfMarkForDeath => "CTFBat",
                    Refusal.FullClipAllAtOnce => "CTFGrenadeLauncher",
                    Refusal.RingOfFire or Refusal.AmmoWhileAiming => "CTFMinigun",
                    Refusal.FlameSpinUp or Refusal.FlameRage => "CTFFlameThrower",
                    >= Refusal.SniperZoom and <= Refusal.SniperRage => "CTFSniperRifle",
                    Refusal.MedigunHeal or Refusal.MedigunAutoHealing => "CWeaponMedigun",
                    >= Refusal.BowDraw and <= Refusal.BowShotPlaying => "CTFCompoundBow",
                    >= Refusal.KnifeStab and <= Refusal.KnifeDisguiseImpulse => "CTFKnife",
                    Refusal.RobotArmSmack or Refusal.RobotArmTeleport => "CTFRobotArm",
                    >= Refusal.PdaCancel and <= Refusal.PdaDisguiseImpulse => "CTFWeaponPDA_Spy",
                    Refusal.BuilderPrimary => "CTFWeaponBuilder",
                    Refusal.SapperCloak => "CTFWeaponSapper",
                    Refusal.RevengeCritSpent or Refusal.RevengeCritBoostRemoved => "CTFShotgun_Revenge",
                    Refusal.SyringeUberChargeAmmo => "CTFSyringeGun",
                    Refusal.SodaPopperHype => "CTFSodaPopper",
                    Refusal.RevolverLastShotCrits or Refusal.RevolverSapperCrit => "CTFRevolver",
                    Refusal.ChargedSmgMinicrit => "CTFChargedSMG",
                    Refusal.CrossbowMilkBolt => "CTFCrossbow",
                    Refusal.FlareGunCharging => "CTFFlareGun",
                    Refusal.JarSpecialSkill or Refusal.JarRecharging => "CTFJar",
                    Refusal.GasPasserThrow => "CTFJarGas",
                    Refusal.CaberSmack => "CTFStickBomb",
                    Refusal.SandmanBall => "CTFBat_Wood",
                    Refusal.BannerHorn => "CTFBuffItem",
                    Refusal.EnergyShot or Refusal.EnergyNoDrain or Refusal.EnergyInReload => "CTFRaygun",
                    Refusal.ParticleCannonCharging => "CTFParticleCannon",
                    >= Refusal.ClassicCannotAttack and <= Refusal.ClassicFire => "CTFSniperRifleClassic",
                    Refusal.FlameBallAirblast or Refusal.FlameBallShot => "CTFWeaponFlameBall",
                    >= Refusal.ManmelterRevengeCrit and <= Refusal.ManmelterVacuum => "CTFFlareGun_Revenge",
                    Refusal.LunchboxDrop => "CTFLunchBox",
                    >= Refusal.RocketPackTransition and <= Refusal.RocketPackPress => "CTFRocketPack",
                    _ => "CTFShotgun_Soldier",
                },
                reloadsSingly: true);
        if (refusal is >= Refusal.SniperZoom and <= Refusal.SniperRage)
        {
            // A charge, so the frame each refusal stops would uncharge it; the timers at `ResetTimers`' -1.
            player.PlayerClass = 2;
            weapon.Weapon = weapon.Weapon with { Clip1 = -1, ChargedDamage = 20f };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false, UnzoomTime = -1f, RezoomTime = -1f };
        }

        if (refusal is Refusal.MedigunHeal or Refusal.MedigunAutoHealing)
        {
            // Active and due its idle, so an unrefused frame would send it.
            player.PlayerClass = 5;
            weapon.Weapon = weapon.Weapon with { Clip1 = -1, State = WeaponIsActive };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false, CanChangeTarget = true };
        }

        if (refusal is >= Refusal.ClassicCannotAttack and <= Refusal.ClassicFire)
        {
            // A sniper's Classic due its idle, so an unrefused frame would send it.
            player.PlayerClass = 2;
            weapon.Weapon = weapon.Weapon with { Clip1 = -1 };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
        }

        if (refusal is >= Refusal.RocketPackTransition and <= Refusal.RocketPackPress)
        {
            // A Thermal Thruster out of transition and due its idle, so an unrefused frame would send it.
            weapon.Weapon = weapon.Weapon with { Clip1 = -1, ToggleEndTime = -1f };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
        }

        if (refusal is >= Refusal.ManmelterRevengeCrit and <= Refusal.ManmelterVacuum)
        {
            // A pyro's Manmelter, fully charged so the energy rules let it through, and due its idle.
            player.PlayerClass = 7;
            weapon.Weapon = weapon.Weapon with { Energy = 20f };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
        }

        if (refusal is Refusal.FlameBallAirblast or Refusal.FlameBallShot)
        {
            // A pyro's Dragon's Fury firing and due its idle, so an unrefused frame would idle both.
            player.PlayerClass = 7;
            weapon.Weapon = weapon.Weapon with { Clip1 = -1, WeaponState = FlameFiring };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
        }

        if (refusal is >= Refusal.BowDraw and <= Refusal.BowShotPlaying)
        {
            // One arrow, due its idle, so an unrefused frame would send it or move the fire duration.
            player.PlayerClass = 2;
            weapon.Weapon = weapon.Weapon with { Clip1 = 1 };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
        }

        if (refusal is >= Refusal.KnifeStab and <= Refusal.RobotArmTeleport)
        {
            // A spy's knife or an engineer's arm due its idle, so an unrefused frame would send it.
            player.PlayerClass = refusal is Refusal.RobotArmSmack or Refusal.RobotArmTeleport ? 9 : ClassSpy;
            weapon.Weapon = weapon.Weapon with { Clip1 = -1, PrimaryAmmoType = -1 };
            weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
        }

        AttributeHooks? hooks = null;
        bool autoHeal = false;
        int buttons = 0, select = 0, impulse = 0;
        switch (refusal)
        {
            case Refusal.MetalAmmo:
                // `CTFWeaponBaseGun::RemoveProjectileAmmo` takes metal from the owner on both sides
                // (`tf_weaponbase_gun.cpp:376-410`); only the Short Circuit's frame is ported with metal. The primary is
                // held, so an unrefused frame would fire.
                buttons = InAttack;
                weapon.Weapon = weapon.Weapon with { PrimaryAmmoType = TfWeaponData.AmmoMetal };
                break;
            case Refusal.RocketPackTransition:
                // A toggle running: the frame zeroes `m_flLaunchTime`, and at its end `ResetTransition`
                // (`tf_weapon_rocketpack.cpp`, `ItemPostFrame`).
                weapon.Weapon = weapon.Weapon with { ToggleEndTime = 12f };
                break;
            case Refusal.RocketPackWaiting:
                // A launch waiting: `PreLaunch` pushes the owner and adds conditions, or a jump cancels it.
                weapon.Weapon = weapon.Weapon with { InitLaunchTime = 9f };
                break;
            case Refusal.RocketPackLaunch:
                // A launch due: `Launch` pushes the owner.
                weapon.Weapon = weapon.Weapon with { LaunchTime = 9f };
                break;
            case Refusal.RocketPackPress:
                // `InitiateLaunch`'s `CanFire` reads `m_flRefireTime`, client-local and not held, the rocket pack meter,
                // the game rules' state and whether the owner can move.
                buttons = InAttack;
                break;
            case Refusal.SelfMarkForDeath:
                // A melee weapon's `ItemPreFrame` adds `TF_COND_MARKEDFORDEATH_SILENT` (`tf_weaponbase_melee.cpp:354-368`),
                // with no button held, so an unrefused frame would send the idle animation.
                hooks = OwnAttribute(player, "self_mark_for_death", 3f);
                break;
            case Refusal.FlameRocketProjectile:
                // `override_projectile_type` 9 is `TF_PROJECTILE_FLAME_ROCKET` (`tf_shareddefs.h:557`), whose `FireFlameRocket` is not
                // ported.
                buttons = InAttack;
                hooks = OwnAttribute(player, "override_projectile_type", 9f);
                break;
            case Refusal.FullClipAllAtOnce:
                // `LaunchGrenade` reseeds the stream once per pipe for the whole clip (`tf_weapon_grenadelauncher.cpp:395-414`).
                buttons = InAttack;
                hooks = OwnAttribute(player, "auto_fires_full_clip_all_at_once", 1f);
                break;
            case Refusal.RingOfFire:
                // The Huo-Long Heater's ring (`tf_weapon_minigun.cpp:438-448`, `:498-558`) times itself on fields the
                // client neither predicts nor receives; with no button held an unrefused frame would idle.
                hooks = OwnAttribute(player, "ring_of_fire_while_aiming", 12f);
                break;
            case Refusal.AmmoWhileAiming:
                // The drain (`:450-467`) removes ammo by a time the client neither predicts nor receives.
                hooks = OwnAttribute(player, "uses_ammo_while_aiming", 1f);
                break;
            case Refusal.FlameSpinUp:
                // A spin-up's `m_flSpinupBeginTime` is neither sent nor received (`tf_weapon_flamethrower.cpp:664-699`, `:597-627`);
                // with no button held an unrefused frame would idle.
                hooks = OwnAttribute(player, "mod_flamethrower_spinup_time", 0.5f);
                break;
            case Refusal.FlameRage:
                // `UseRage` asks `IsAllowedToTaunt` (`:1120-1147`).
                buttons = InAttack2;
                hooks = OwnAttribute(player, "set_buff_type", 1f);
                break;
            case Refusal.SniperZoom:
                // `Zoom` toggles the zoom's conditions and the field of view (`tf_weapon_sniperrifle.cpp:479-494`).
                buttons = InAttack2;
                break;
            case Refusal.SniperUnzoom:
                // A shot's unzoom come due (`:283-296`).
                weapon.WeaponLocal = weapon.WeaponLocal with { UnzoomTime = 9.5f };
                break;
            case Refusal.SniperRezoom:
                // A rezoom come due with ammo (`:298-305`, `ZoomIn` `:523-545`).
                weapon.WeaponLocal = weapon.WeaponLocal with { RezoomTime = 9.5f };
                break;
            case Refusal.SniperJumpWhileZoomed:
                // A zoomed jump toggles the zoom (`:367-379`).
                player.Conditions = new PlayerConditions(Zoomed | Aiming, 0, 0, 0, 0);
                player.PlayerNetworked = player.PlayerNetworked with { Jumping = true };
                break;
            case Refusal.SniperEnemyUnderCrosshair:
                // The charge rate's trace for an enemy (`:643-664`), which this machine does not run.
                player.Conditions = new PlayerConditions(Aiming, 0, 0, 0, 0);
                hooks = OwnAttribute(player, "mult_sniper_charge_per_sec_with_enemy_under_crosshair", 1f);
                break;
            case Refusal.MedigunHeal:
                // `PrimaryAttack`'s `FindAndHealTargets` traces for a patient (`tf_weapon_medigun.cpp:1752-1802`).
                buttons = InAttack;
                break;
            case Refusal.MedigunAutoHealing:
                // On autoheal a healing gun keeps healing with the button up (`:1579-1583`), which is the same trace.
                autoHeal = true;
                weapon.Weapon = weapon.Weapon with { Healing = true };
                break;
            case Refusal.MedigunDrainingHolstered:
                // A holstered medigun drains its übercharge in `ItemHolsterFrame` (`:1422-1427`), by targets `DrainCharge`
                // counts (`:1432`), which this port does not hold.
                ClientEntity medigun = list.Get(OtherWeapon)!;
                medigun.Item = new SceneItem(OtherWeapon, "CWeaponMedigun", null, new EconAttributeWire([], [], HasValidItemId: true), IsWeapon: true);
                medigun.Weapon = medigun.Weapon with { ChargeRelease = true };
                break;
            case Refusal.BowDraw:
                // Nocking adds `TF_COND_AIMING` (`tf_weapon_compound_bow.cpp:250-252`).
                buttons = InAttack;
                break;
            case Refusal.BowRelease:
                // The release's `LaunchGrenade` removes it and fires (`CTFPipebombLauncher::ItemPostFrame`, `:156-180`; `:105-174`).
                player.PlayerLocal = player.PlayerLocal with { Buttons = InAttack };
                weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 9.5f };
                break;
            case Refusal.BowLower:
                // `LowerBow` removes it (`:338-358`). Already lowered once, so a frame that did not lower would idle.
                buttons = InAttack2;
                weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 9.5f, NoFire = true };
                break;
            case Refusal.BowLowerWhenUnable:
                // A drawn bow that cannot attack lowers (`:441-444`).
                buttons = InAttack;
                player.Conditions = new PlayerConditions(1 << Taunting, 0, 0, 0, 0);
                weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 9.5f };
                break;
            case Refusal.BowOutOfArrows:
                // `SwitchToNextBestWeapon` once the last arrow is gone (`:449-453`).
                // Not due its next attack, so the base's own switch for no ammo (`ReloadOrSwitchWeapons`) waits.
                weapon.Weapon = weapon.Weapon with { Clip1 = 0, ReloadedThroughAnimEvent = true, NextPrimaryAttack = 11f };
                player.PlayerNetworked = player.PlayerNetworked with { Ammo = default };
                break;
            case Refusal.BowShotPlaying:
                // `IsViewModelSequenceFinished` after a shot (`:462-465`), which this port does not hold. Lowered and not
                // due its idle, so an unrefused frame would clear `m_bNoFire` and nothing else.
                weapon.Weapon = weapon.Weapon with { NoFire = true, TimeWeaponIdle = 20f };
                weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf("ACT_ITEM2_VM_PRIMARYATTACK") };
                break;
            case Refusal.SniperRage:
                // `ActivateRageBuff` adds conditions, and `GetRageMeter` is not held (`:419-431`).
                buttons = 1 << 13;
                hooks = OwnAttribute(player, "set_buff_type", 1f);
                break;
            case Refusal.DemomanSwing:
                // `EndClassSpecialSkill` ends a demoman's shield charge (`tf_player_shared.cpp:12389-12416`).
                buttons = InAttack;
                player.PlayerClass = 4;
                player.Conditions = new PlayerConditions(1 << PlayerConditions.ShieldCharge, 0, 0, 0, 0);
                break;
            case Refusal.AttackWhileDisguised:
                // `RemoveDisguise` changes conditions, which this port does not predict.
                buttons = InAttack;
                player.Conditions = new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0);
                break;
            case Refusal.KnifeStab:
                // `CTFKnife::PrimaryAttack` traces for a backstab and removes the disguise (`tf_weapon_knife.cpp:176-290`).
                buttons = InAttack;
                break;
            case Refusal.KnifeBackstabTrace:
                // An idling knife that can attack traces for a backstab every frame (`:650-686`).
                weapon.WeaponLocal = weapon.WeaponLocal with { Activity = SharedActivities.IndexOf("ACT_VM_IDLE") };
                break;
            case Refusal.KnifeCloak:
                // `CTFKnife::SecondaryAttack`'s `DoClassSpecialSkill` cloaks a spy (`:295-310`).
                buttons = InAttack2;
                break;
            case Refusal.KnifeMeltedAfterATaunt:
                // A taunt's end on a Spy-cicle not yet regrown switches to the sapper (`:569-589`).
                weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { WasTaunting = true };
                weapon.Item = weapon.Item! with { KnifeExists = false, KnifeMeltTimestamp = 9.5f, KnifeRegenerateDuration = 1f };
                break;
            case Refusal.KnifeDisguiseImpulse:
                // Your Eternal Reward's `ProcessDisguiseImpulse` disguises on an impulse above 200 (`:617-632`,
                // `tf_player_shared.cpp:8686-8725`), which the frames before the knife's own latch (`prediction.cpp:912-923`).
                hooks = OwnAttribute(player, "set_weapon_mode", 1f);
                player.Conditions = new PlayerConditions(1 << PlayerConditions.Disguised, 0, 0, 0, 0);
                impulse = 221;
                break;
            case Refusal.RobotArmSmack:
                // `CTFRobotArm::Smack` counts the combo from its swing trace (`tf_weapon_wrench.cpp:490-527`).
                weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 9.5f };
                break;
            case Refusal.RobotArmTeleport:
                // `CTFWrench::ItemPostFrame`, which the arm inherits, opens the teleport menu on a reload (`:205-240`). The
                // reload held skips the idle, so attack2's latch is what an unrefused frame would clear.
                buttons = 1 << 13;
                hooks = OwnAttribute(player, "alt_fire_teleport_to_spawn", 1f);
                weapon.WeaponLocal = weapon.WeaponLocal with { InAttack2 = true };
                break;
            case Refusal.PdaCancel:
                // `CTFWeaponPDA::PrimaryAttack`'s `SelectLastItem` switches away (`tf_weapon_pda.cpp:89-98`).
                buttons = InAttack;
                weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
                break;
            case Refusal.PdaCloak:
                // `DoClassSpecialSkill` cloaks a spy (`:103-119`).
                buttons = InAttack2;
                player.PlayerClass = ClassSpy;
                weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
                break;
            case Refusal.PdaDisguiseImpulse:
                // The disguise kit's `ProcessDisguiseImpulse` in its pre, busy and holster frames (`:263-294`), on any
                // impulse above 200 whether or not the spy is disguised.
                impulse = 221;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1 };
                weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
                break;
            case Refusal.BuilderPrimary:
                // The client builder has no `PrimaryAttack` of its own (`c_tf_weapon_builder.h`), so `CTFWeaponBase`'s runs,
                // whose base fires bullets; the server's places the building.
                buttons = InAttack;
                weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
                break;
            case Refusal.SapperCloak:
                // `DoClassSpecialSkill` cloaks a spy (`c_tf_weapon_builder.cpp:143-158`).
                buttons = InAttack2;
                player.PlayerClass = ClassSpy;
                weapon.WeaponLocal = weapon.WeaponLocal with { ReloadsSingly = false };
                break;
            case Refusal.RevengeCritSpent:
                // `SetRevengeCrits` spends one, a field the prediction does not hold, and may change `TF_COND_CRITBOOSTED`
                // (`tf_weapon_shotgun.cpp:140-145`, `tf_player_shared.cpp:14472-14488`).
                buttons = InAttack;
                player.RevengeCrits = 2;
                break;
            case Refusal.RevengeCritBoostRemoved:
                // With none left, a crit boost from anywhere is removed by the shot.
                buttons = InAttack;
                player.Conditions = new PlayerConditions(1 << PlayerConditions.CritBoosted, 0, 0, 0, 0);
                break;
            case Refusal.SyringeUberChargeAmmo:
                // `ubercharge_ammo` spends the medigun's charge, not the clip, and its `HasPrimaryAmmo` reads that charge
                // (`tf_weapon_syringegun.cpp:83-122`, `tf_weaponbase.h:299`); with no button an unrefused frame would idle.
                hooks = OwnAttribute(player, "ubercharge_ammo", 10f);
                break;
            case Refusal.SodaPopperHype:
                // `CTFSodaPopper::SecondaryAttack` adds `TF_COND_SODAPOPPER_HYPE` on a full meter
                // (`tf_weapon_shotgun.cpp:484-494`); the meter is the movement's, so every secondary refuses.
                buttons = InAttack2;
                break;
            case Refusal.RevolverLastShotCrits:
                // `last_shot_crits` removes `TF_COND_CRITBOOSTED` after the shot (`tf_weapon_revolver.cpp:143-155`).
                buttons = InAttack;
                hooks = OwnAttribute(player, "last_shot_crits", 1f);
                player.Conditions = new PlayerConditions(1 << PlayerConditions.CritBoosted, 0, 0, 0, 0);
                break;
            case Refusal.RevolverSapperCrit:
                // The Diamondback spends a revenge crit, which the prediction does not hold (`:159-171`).
                buttons = InAttack;
                hooks = OwnAttribute(player, "sapper_kills_collect_crits", 1f);
                player.RevengeCrits = 2;
                break;
            case Refusal.ChargedSmgMinicrit:
                // `CTFChargedSMG::SecondaryAttack` adds `TF_COND_ENERGY_BUFF` on a full `m_flMinicritCharge`, a field not
                // held, so every secondary refuses with every gun's (`tf_weapon_smg.cpp:101-172`).
                buttons = InAttack2;
                break;
            case Refusal.CrossbowMilkBolt:
                // `fires_milk_bolt` fires and writes `m_flRegenerateDuration` and `m_flLastUsedTimestamp`, received and not
                // predicted (`tf_weapon_rocketlauncher.cpp:128-141`, `:699-726`), behind a progress read from them. The
                // primary is held too, so an unrefused frame would move the fire duration.
                buttons = InAttack | InAttack2;
                hooks = OwnAttribute(player, "fires_milk_bolt", 10f);
                break;
            case Refusal.FlareGunCharging:
                // A lit `m_flChargeBeginTime`, received and not predicted (`tf_weapon_flaregun.cpp:28-35`), stops the attack
                // and its frame stops the charge (`:115-142`, `:248-276`). The primary is held, so an unrefused frame would
                // move the fire duration.
                buttons = InAttack;
                weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 5f };
                break;
            case Refusal.JarSpecialSkill:
                // A jar keeps `CTFWeaponBaseGun::SecondaryAttack`, whose `DoClassSpecialSkill` this port does not run
                // (`tf_weaponbase_gun.cpp:234-252`). The primary is held, so an unrefused frame would throw.
                buttons = InAttack | InAttack2;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1 };
                break;
            case Refusal.GasPasserThrow:
                // `CTFJarGas::CanAttack` asks for a full secondary item charge meter (`tf_weapon_jar_gas.cpp:278-290`),
                // which the prediction does not hold. The primary is held, so an unrefused frame would throw.
                buttons = InAttack;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1 };
                break;
            case Refusal.JarRecharging:
                // A recharge running: the frame's `CheckEffectBarRegen` gives the jar back when it ends, on the server
                // alone (`tf_weaponbase.cpp:6544-6590`). The primary is held, so an unrefused frame would throw.
                buttons = InAttack;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1, EffectBarRegenTime = 20f };
                break;
            case Refusal.CaberSmack:
                // `CTFStickBomb::Smack` detonates on the first `ConnectedHit`, which needs the swing trace, and writes
                // `m_iDetonated`, sent and not predicted (`tf_weapon_bottle.cpp:83-92`, `:219-274`). An unrefused frame would
                // clear the smack's time.
                weapon.Weapon = weapon.Weapon with { Clip1 = -1, PrimaryAmmoType = -1 };
                weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { SmackTime = 9.5f };
                break;
            case Refusal.SandmanBall:
                // `CTFBat_Wood::SecondaryAttack` traces a hull for the ball and schedules `LaunchBallThink`, a context think
                // (`tf_weapon_bat.cpp:255-287`, `:422-453`). The primary is held too, so an unrefused frame would swing.
                buttons = InAttack | InAttack2;
                player.PlayerClass = 1;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1, PrimaryAmmoType = -1 };
                GiveBalls(player, 1);
                hooks = OwnAttribute(player, "set_weapon_mode", 1f);
                break;
            case Refusal.BannerHorn:
                // `CTFBuffItem::PrimaryAttack` blows the horn at a full rage meter, not held, through a context think
                // (`tf_weapon_buff_item.cpp:96-115`). The press would move the next attack to now in an unrefused frame.
                buttons = InAttack;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1, PrimaryAmmoType = -1 };
                break;
            case Refusal.EnergyShot:
                // Fully charged, the shot fires an energy ring, a client projectile, and drains the charge through
                // `ModifyProjectile` (`tf_weaponbase_gun.cpp:332-338`, `tf_weapon_raygun.cpp:98-120`).
                buttons = InAttack;
                weapon.Weapon = weapon.Weapon with { Energy = 20f };
                break;
            case Refusal.EnergyNoDrain:
                // `energy_weapon_no_drain` makes the shot cost 0, and `Energy_GetMaxEnergy` divides by it
                // (`tf_weapon_raygun.h`, `tf_weaponbase.cpp:6356-6366`). Due its idle, so an unrefused frame would send it.
                weapon.Weapon = weapon.Weapon with { Energy = 20f };
                hooks = OwnAttribute(player, "energy_weapon_no_drain", 1f);
                break;
            case Refusal.EnergyInReload:
                // Fully charged mid-reload, `CheckReload`'s energy branch finishes the reload and resets both attacks to now
                // (`tf_weaponbase.cpp:6466-6497`), so an unrefused frame would end the reload.
                weapon.Weapon = weapon.Weapon with { Energy = 20f };
                weapon.WeaponLocal = weapon.WeaponLocal with { InReload = true };
                break;
            case Refusal.ParticleCannonCharging:
                // A charged shot under way: `CTFParticleCannon::ItemPostFrame` fires it when the charge runs out, a client
                // projectile, and `m_flChargeBeginTime` is received and not predicted (`tf_weapon_particle_cannon.cpp`).
                // Fully charged and due its idle, so an unrefused frame would send it.
                weapon.Weapon = weapon.Weapon with { Energy = 20f, ChargeBeginTime = 5f };
                break;
            case Refusal.ClassicCannotAttack:
                // A taunt fails `CanAttack`, and the frame toggles a zoom and runs `WeaponReset`, whose conditions and
                // field of view are not held here (`CTFSniperRifleClassic::ItemPostFrame`, `WeaponReset`).
                player.Conditions = new PlayerConditions(1 << Taunting, 0, 0, 0, 0);
                break;
            case Refusal.ClassicZoom:
                // `CTFSniperRifleClassic::HandleZooms`' `Zoom` toggles the zoom.
                buttons = InAttack2;
                break;
            case Refusal.ClassicCharge:
                // A due attack starts the charge, adding `TF_COND_AIMING`.
                buttons = InAttack;
                break;
            case Refusal.ClassicFire:
                // The attack released mid-charge fires, a hitscan shot this port does not trace.
                weapon.Weapon = weapon.Weapon with { Charging = true };
                break;
            case Refusal.FlameBallAirblast:
                // The secondary airblasts at full pressure, and the pressure, `m_flItemChargeMeter`, is not held here
                // (`tf_weapon_dragons_fury.cpp:196-234`).
                buttons = InAttack2;
                break;
            case Refusal.ManmelterRevengeCrit:
                // `CTFFlareGun_Revenge::PrimaryAttack` spends a revenge crit after the shot, a field the prediction does
                // not hold (`tf_weapon_flaregun.cpp`).
                buttons = InAttack;
                player.RevengeCrits = 2;
                break;
            case Refusal.ManmelterCharging:
                // A lit vacuum, `m_flChargeBeginTime`, received and not predicted: the frame runs `ChargePostFrame`'s
                // extinguish trace or stops the charge.
                weapon.Weapon = weapon.Weapon with { ChargeBeginTime = 5f };
                break;
            case Refusal.ManmelterVacuum:
                // The secondary lights the vacuum, `StartCharge`.
                buttons = InAttack2;
                break;
            case Refusal.LunchboxDrop:
                // `CTFLunchBox::SecondaryAttack` takes the ammo, switches weapon and empties the secondary item charge
                // meter on both sides after the server's throw (`tf_weapon_lunchbox.cpp`). The primary is held, so an
                // unrefused frame would eat.
                buttons = InAttack | InAttack2;
                weapon.Weapon = weapon.Weapon with { Clip1 = -1 };
                break;
            case Refusal.FlameBallShot:
                // A due attack at full pressure launches `tf_projectile_balloffire`, the server's (`:83-194`).
                buttons = InAttack;
                break;
            case Refusal.Switch:
                select = OtherWeapon;
                break;
            case Refusal.Inspect:
                weapon.InspectStage = 0;
                break;
            case Refusal.EffectBarOnAnotherWeapon:
                ClientEntity other = list.Get(OtherWeapon)!;
                other.Weapon = other.Weapon with { EffectBarRegenTime = 20f };
                break;
            case Refusal.Dead:
                player.LifeState = 2;
                break;
            default:
                break;
        }

        WeaponSent before = weapon.Weapon;
        WeaponHeld localBefore = weapon.WeaponLocal;
        PlayerSent playerBefore = player.PlayerNetworked;

        new TfWeaponPrediction(Scripts(), hooks, items: null) { MedigunAutoHeal = () => autoHeal }.Run(list, Command(10f, buttons, select, impulse: impulse), firstTime: true);

        // An attack's refusal comes after `m_fFireDuration` has grown, so the held copy is the one a partial commit moves.
        weapon.Weapon.ShouldBe(before);
        weapon.WeaponLocal.ShouldBe(localBefore);
        player.PlayerNetworked.ShouldBe(playerBefore);
        (weapon.Sequence, viewModel.Sequence).ShouldBe((0, 0));
        player.PlayerLocal.Buttons.ShouldBe(buttons);
    }

    private static TfWeaponPrediction Prediction() => new(Scripts(), hooks: null, items: null);

    private static TfWeaponData Scripts()
    {
        static byte[] Script(int clip, string fireDelay = "0.625", int rapid = 0, string projectile = "projectile_bullet") => Encoding.UTF8.GetBytes($$"""
            WeaponData
            {
                "clip_size" "{{clip}}"
                "primary_ammo" "TF_AMMO_PRIMARY"
                "secondary_ammo" "None"
                "TimeIdle" "5"
                "TimeReloadStart" "0.1"
                "TimeReload" "0.5"
                "TimeFireDelay" "{{fireDelay}}"
                "Damage" "{{Damage}}"
                "BulletsPerShot" "{{Bullets}}"
                "ProjectileType" "{{projectile}}"
                "UseRapidFireCrits" "{{rapid}}"
            }
            """);

        Dictionary<string, byte[]> files = new()
        {
            ["scripts/tf_weapon_shotgun_soldier.txt"] = Script(6),
            ["scripts/tf_weapon_sentry_revenge.txt"] = Script(6),
            ["scripts/tf_weapon_scattergun.txt"] = Script(6),
            ["scripts/tf_weapon_soda_popper.txt"] = Script(6),
            ["scripts/tf_weapon_revolver.txt"] = Script(6),
            ["scripts/tf_weapon_charged_smg.txt"] = Script(25, "0.1"),
            ["scripts/tf_weapon_crossbow.txt"] = Script(1, "0.24", projectile: "projectile_healing_bolt"),
            ["scripts/tf_weapon_flaregun.txt"] = Script(1, "2", projectile: "projectile_flare"),
            ["scripts/tf_weapon_jar.txt"] = Script(-1, "2", projectile: "projectile_jar"),
            ["scripts/tf_weapon_jar_gas.txt"] = Script(-1, "2", projectile: "projectile_jar_gas"),
            ["scripts/tf_weapon_laser_pointer.txt"] = Script(4),
            ["scripts/tf_weapon_lunchbox.txt"] = Script(-1, "0.5"),
            ["scripts/tf_weapon_lunchbox_drink.txt"] = Script(-1, "0.5"),
            ["scripts/tf_weapon_mechanical_arm.txt"] = Script(-1, "0.25"),
            ["scripts/tf_weapon_rocketpack.txt"] = Script(-1),
            ["scripts/tf_weapon_jar_milk.txt"] = Script(-1, "2", projectile: "projectile_jar_milk"),
            ["scripts/tf_weapon_cleaver.txt"] = Script(-1, "2", projectile: "projectile_cleaver"),
            ["scripts/tf_weapon_rocketlauncher.txt"] = Script(4, "0.8", projectile: "projectile_rocket"),
            ["scripts/tf_weapon_raygun.txt"] = Script(4, "0.8", projectile: "projectile_energy_ring"),
            ["scripts/tf_weapon_flaregun_revenge.txt"] = Script(1, "2", projectile: "projectile_flare"),
            ["scripts/tf_weapon_drg_pomson.txt"] = Script(4, "0.8", projectile: "projectile_energy_ring"),
            ["scripts/tf_weapon_particle_cannon.txt"] = Script(4, "0.8", projectile: "projectile_energy_ball"),
            ["scripts/tf_weapon_rocketlauncher_airstrike.txt"] = Script(4, "0.8", projectile: "projectile_rocket"),
            ["scripts/tf_weapon_grenadelauncher.txt"] = Script(4, "0.6", projectile: "projectile_pipe"),
            ["scripts/tf_weapon_cannon.txt"] = Script(4, "0.6", projectile: "projectile_pipe"),
            ["scripts/tf_weapon_pipebomblauncher.txt"] = Script(8, "0.6", projectile: "projectile_pipe_remote"),
            ["scripts/tf_weapon_minigun.txt"] = Script(-1, "0.1", rapid: 1),
            ["scripts/tf_weapon_flamethrower.txt"] = Script(-1, "0.04", rapid: 1),
            ["scripts/tf_weapon_rocketlauncher_fireball.txt"] = Script(-1, "0.8"),
            ["scripts/tf_weapon_smg.txt"] = Script(25, "0.1", rapid: 1),
            ["scripts/tf_weapon_handgun_scout_primary.txt"] = Script(4, "0.36"),
            ["scripts/tf_weapon_syringegun_medic.txt"] = Script(25, "0.1", rapid: 1, projectile: "projectile_syringe"),
            ["scripts/tf_weapon_sniperrifle.txt"] = Script(-1, "1.5"),
            ["scripts/tf_weapon_sniperrifle_decap.txt"] = Script(-1, "1.5"),
            ["scripts/tf_weapon_sniperrifle_classic.txt"] = Script(-1, "1.5"),
            ["scripts/tf_weapon_medigun.txt"] = Script(-1, "0.5"),
            ["scripts/tf_weapon_compound_bow.txt"] = Script(1, "0.5"),
            ["scripts/tf_weapon_pda_spy.txt"] = Script(-1),
            ["scripts/tf_weapon_pda_engineer_build.txt"] = Script(-1),
            ["scripts/tf_weapon_builder.txt"] = Script(-1),
            ["scripts/tf_weapon_sapper.txt"] = Script(-1),
        };
        byte[] melee = Encoding.UTF8.GetBytes($$"""
            WeaponData
            {
                "MeleeWeapon" "1"
                "primary_ammo" "None"
                "secondary_ammo" "None"
                "TimeFireDelay" "0.5"
                "TimeIdleEmpy" "1"
                "SmackDelay" "0.2"
                "Damage" "{{MeleeDamage}}"
            }
            """);
        files["scripts/tf_weapon_bat.txt"] = melee;
        files["scripts/tf_weapon_bottle.txt"] = melee;
        files["scripts/tf_weapon_shovel.txt"] = melee;
        files["scripts/tf_weapon_bonesaw.txt"] = melee;
        files["scripts/tf_weapon_wrench.txt"] = melee;
        files["scripts/tf_weapon_knife.txt"] = melee;
        files["scripts/tf_weapon_robot_arm.txt"] = melee;
        files["scripts/tf_weapon_stickbomb.txt"] = melee;
        files["scripts/tf_weapon_bat_wood.txt"] = melee;
        files["scripts/tf_weapon_bat_giftwrap.txt"] = melee;
        files["scripts/tf_weapon_buff_item.txt"] = melee;
        files["scripts/tf_weapon_slap.txt"] = Encoding.UTF8.GetBytes($$"""
            WeaponData
            {
                "MeleeWeapon" "1"
                "primary_ammo" "None"
                "secondary_ammo" "None"
                "TimeFireDelay" "0.5"
                "TimeIdleEmpy" "1"
                "SmackDelay" "0.2"
                "Secondary_SmackDelay" "0.35"
                "Damage" "{{MeleeDamage}}"
            }
            """);
        files["scripts/tf_weapon_sword.txt"] = Encoding.UTF8.GetBytes("""
            WeaponData
            {
                "MeleeWeapon" "1"
                "WeaponType" "melee"
                "primary_ammo" "None"
                "secondary_ammo" "None"
                "TimeFireDelay" "0.5"
            }
            """);
        files["scripts/tf_weapon_fists.txt"] = Encoding.UTF8.GetBytes($$"""
            WeaponData
            {
                "MeleeWeapon" "1"
                "primary_ammo" "None"
                "secondary_ammo" "None"
                "TimeFireDelay" "0.5"
                "Secondary_TimeFireDelay" "0.8"
                "TimeIdleEmpy" "1"
                "SmackDelay" "0.2"
                "Secondary_SmackDelay" "0.2"
                "Damage" "{{MeleeDamage}}"
            }
            """);
        return new TfWeaponData(files.GetValueOrDefault);
    }

    private static (ClientEntityList List, ClientEntity Player, ClientEntity Weapon, ClientEntity ViewModel) Build(
        string className, bool reloadsSingly, int clip = 2, int ammo = 32, Func<int, int, int>? transition = null)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Player, ClientPredicts = true };

        ClientEntity player = list.Create(Player);
        player.PlayerClass = 3;
        player.ActiveWeapon = WeaponIndex;
        AmmoCounts counts = default;
        counts[PrimaryAmmo] = ammo;
        player.PlayerNetworked = new PlayerSent(0f, counts);

        ClientEntity weapon = list.Create(WeaponIndex);
        weapon.IsTfWeapon = true;
        weapon.WeaponOwner = Player;
        weapon.Item = new SceneItem(WeaponIndex, className, null, new EconAttributeWire([], [], HasValidItemId: true), IsWeapon: true);
        weapon.Weapon = default(WeaponSent) with { Clip1 = clip, Clip2 = -1, PrimaryAmmoType = PrimaryAmmo, SecondaryAmmoType = -1 };
        weapon.WeaponLocal = default(WeaponHeld) with { CurrentSeed = -1, ReloadsSingly = reloadsSingly };
        weapon.WeaponCrits = default(WeaponCrits) with { TokenBucket = 300f, Checks = 1 };
        list.FrameCount = 1;

        ClientEntity other = list.Create(OtherWeapon);
        other.IsTfWeapon = true;
        other.WeaponOwner = Player;

        ClientEntity viewModel = list.Create(ViewModel, animating: true);
        viewModel.ViewModelOwner = Player;
        viewModel.ViewModelSlot = 0;
        viewModel.Model = new ModelFacts([], StaticProp: false, SequenceLoops: null)
        {
            SelectWeightedSequence = (activity, _, _) => Sequences.TryGetValue(activity, out (int Sequence, float Duration) found) ? found.Sequence : -1,
            FindTransitionSequence = transition ?? ((_, to) => to),
            SequenceDuration = (sequence, _) => Sequences.Values.FirstOrDefault(entry => entry.Sequence == sequence).Duration,
            ActivityTotalWeight = _ => 1,
        };
        return (list, player, weapon, viewModel);
    }

    private static PredictedCommand Command(float now, int buttons, int select = 0, int number = 5, int impulse = 0) =>
        new(0, default, Command: new UserCommand(number, 5, 0f, 0f, 0f, 0f, 0f, 0f, (uint)buttons, (byte)impulse, select, 0, 0, 0, 0), CurTime: now);
}
