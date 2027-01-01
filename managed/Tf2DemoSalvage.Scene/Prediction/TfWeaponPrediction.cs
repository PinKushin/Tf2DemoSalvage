using System;
using System.Collections.Frozen;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Prediction;

/// <summary>
/// What `CPrediction::RunCommand` (`prediction.cpp:882-980`) does to the local player's weapons, for the weapon classes
/// whose frame functions are `CTFWeaponBase`'s and `CBaseCombatWeapon`'s alone (B862, layer 2c): the button state, the
/// holster, busy and post frames, reloading, idling, and the view model sequence each of those sends.
/// </summary>
/// <remarks>
/// <para>
/// **A command that reaches a path not ported is REFUSED, not approximated**: the weapons keep what the restore left, which
/// is the last packet's or the last predicted command's state, and only the button state moves. The command runs on value
/// copies and commits only when no refusal was reached. Refused: a weapon switch, `DoClassSpecialSkill`
/// for a spy, an engineer with a building of his in reach or a demoman with a shield and no sticky launcher, an off-hand or passive weapon, an inspect,
/// an automatic weapon other than a rocket launcher (`auto_fires_full_clip`, `can_overload`), `auto_fires_when_full`, `last_shot_crits`, an
/// activity outside the shared list, an animation through a transition sequence, a weapon class outside
/// <see cref="Supported"/>; and in a shot, a projectile other than a bullet or a rocket, and the two health-scaled attributes
/// (`mult_postfiredelay_with_reduced_health`, `mult_crit_when_health_is_below_percent`), whose `HealthFraction` the list does
/// not hold. B947 (`docs/RISKS.md`) keeps the list of what is left and why.
/// </para>
/// <para>
/// **A swing is `CTFWeaponBaseMelee`'s weapon state (layer 4):** `Swing`'s times and view model animation, the melee crit
/// roll, the smack's `m_flSmackTime` and its reset of `m_iNextMeleeCrit`, `PlaySwingSound`, and `SecondaryAttack`'s hold. The
/// smack itself goes on the list (<see cref="ClientEntityList.OwnSmacks"/>), whose receiver traces, sounds and marks it (B945).
/// `SendPlayerAnimEvent` is not run.
/// </para>
/// <para>
/// **A shot is `CTFWeaponBaseGun::PrimaryAttack`'s weapon state (layer 3a)** — the clip, the fire delay, the crit roll and
/// its bucket and the fire animation — **and what it plays (B945):** `PlayWeaponShootSound`, `FireBullet`'s call of
/// `FX_FireBullets`, `DoFireEffects`' muzzle flash and `UpdatePunchAngles`. The machine traces and sounds nothing: a command
/// that commits leaves its shot and its sounds on the list (<see cref="ClientEntityList.OwnShots"/>,
/// <see cref="ClientEntityList.OwnSounds"/>), which the host hands to the receivers of everyone else's.
/// </para>
/// <para>
/// **Not ported, and not refused, because nothing this port holds reads what they write:** `DoAnimationEvent` on the
/// player, `UpdateItemChargeMeters`, the reload bodygroup, `SetViewModel`, `m_flLastPrimaryAttackTime`, `SetFiredWeapon`, and
/// a view model animation event's `AE_WPN_INCREMENTAMMO`.
/// </para>
/// <para>
/// **Interpolated:** the weapon is asked for its sequences through its view model's model, with its pose parameters empty;
/// `m_iWeaponMode` is the primary mode; `m_nViewModelIndex` is 0; a player hook's providers are his weapons, not his
/// wearables; movement leaves `m_nButtons` as the command set it; a demo's client is in no match group, so random crits
/// follow `tf_weapon_criticals` and the powerup mode alone.
/// </para>
/// </remarks>
/// <param name="scripts">The weapon scripts.</param>
/// <param name="hooks">The attribute hooks; null for none, every hook returning its value.</param>
/// <param name="items">The item schema, for the hands' activities; null for none.</param>
public sealed class TfWeaponPrediction(TfWeaponData scripts, AttributeHooks? hooks, ItemSchema? items)
{
    /// <summary>
    /// The classes run: `CTFShotgun` and its subclasses without a frame function of their own, the scattergun family with
    /// its `Reload` and `FinishReload` (`tf_weapon_shotgun.cpp:299-307`, `:414-428`), the pistols and the SMG
    /// (`tf_weapon_shotgun.h`, `tf_weapon_pistol.h`, `tf_weapon_smg.h`); the plain melee classes (<see cref="Melee"/>); and
    /// the rocket launcher with the Direct Hit and the Air Strike, whose client overrides act only under refused attributes
    /// (`auto_fires_full_clip`, `can_overload`) or play sounds (`tf_weapon_rocketlauncher.cpp:195-372`). The Beggar's
    /// Bazooka is the first of those; the Mortar has its own attack and frames. And `CTFGrenadeLauncher`, whose own attack is
    /// <c>GrenadePrimaryAttack</c>; `CTFCannon` charges and is not run. And `CTFPipebombLauncher`, whose charge is
    /// <c>StickyPrimaryAttack</c>; its subclass the bow is below. And `CTFMinigun`, whose state machine is
    /// <c>SharedAttack</c>. And `CTFFlameThrower`, whose frame is <c>FlamePostFrame</c>: its airblasts and idles, while
    /// a due flame refuses at its wall trace. And `CTFSniperRifle` with the Bazaar Bargain's `CTFSniperRifleDecap`, whose
    /// frame is <c>SniperPostFrame</c>: the zooms, the charge and the shot;
    /// `CTFSniperRifleClassic`'s is <c>ClassicPostFrame</c>. And `CWeaponMedigun`, whose frame is <c>MedigunPostFrame</c>:
    /// detaching, the autoheal latch, the übercharge's denial and the idle, while a heal refuses at its trace and a release
    /// at its conditions. And `CTFCompoundBow`, whose frame is <c>BowPostFrame</c>: an arrow nocked,
    /// held, released or lowered. And `CTFKnife`, whose frame is
    /// <c>KnifePostFrame</c> over the melee one: the hand lowered when it cannot attack, the raised hand's idle and the
    /// taunt's latch and a stab, while a back in reach, the cloak and a disguise refuse. And the Gunslinger's `CTFRobotArm`, a
    /// wrench whose swing counts a combo (`tf_weapon_wrench.cpp:468-542`), while its smack refuses with an enemy in reach to count.
    /// And <see cref="Pdas"/>, whose attack switches away and refuses, and `CTFWeaponBuilder` and `CTFWeaponSapper`, whose
    /// attack is the server's placement and refuses, and whose secondary latches like a PDA's (`c_tf_weapon_builder.cpp:143-158`).
    /// And the Frontier Justice's `CTFShotgun_Revenge`, a shotgun whose shot spends a revenge crit, and
    /// the Loose Cannon's `CTFCannon`, the grenade launcher whose charge lights a fuse. And `CTFSyringeGun`, whose shot leaves
    /// a client projectile on the list (<c>FireNail</c>). And the Shortstop's `CTFPistol_ScoutPrimary`, a pistol
    /// whose secondary shoves. And `CTFRevolver`, whose crit, reload and shot follow its own rules. And the Cleaner's
    /// Carbine's `CTFChargedSMG`, the SMG whose secondary adds a condition and refuses with every gun's. And the Crusader's
    /// Crossbow's `CTFCrossbow`, the rocket launcher whose held secondary blocks the shot and whose milk bolt refuses. And
    /// `CTFFlareGun`, whose secondary is the server's detonation and whose lit charge refuses. And <see cref="Jars"/>, whose
    /// throw starts the effect bar's recharge. And the Hot Hand's `CTFSlap`, a melee weapon whose first smack schedules a
    /// second. And the Ullapool Caber's `CTFStickBomb`, whose smack refuses. And the Sandman's `CTFBat_Wood` and the Wrap
    /// Assassin's `CTFBat_Giftwrap`, whose ball in hand asks for `_SPECIAL` activities and whose launch refuses. And the
    /// banners' `CTFBuffItem`, whose horn refuses, as does an idle or attack in the hands. And the Righteous Bison's
    /// `CTFRaygun`, the Pomson's `CTFDRGPomson` and the Cow Mangler's `CTFParticleCannon`, energy weapons, whose
    /// clip is their charge. And the Dragon's Fury's `CTFWeaponFlameBall`,
    /// predicted only idling. And the Manmelter's `CTFFlareGun_Revenge`, an energy weapon at the base's shot cost whose
    /// flare is the flare gun's, and whose vacuum refuses. And the Gas Passer's `CTFJarGas`, predicted only
    /// with both attacks up. And the Wrangler's `CTFLaserPointer`, whose attacks order the sentry on the server alone.
    /// And the lunchboxes, `CTFLunchBox` and the drink's `CTFLunchBox_Drink`, whose eating is the server's taunt and whose
    /// sandvich drop refuses. And the Short Circuit's `CTFMechanicalArm`, whose metal the server alone
    /// takes. And the Thermal Thruster's `CTFRocketPack`, predicted only idling.
    /// </summary>
    public static readonly FrozenSet<string> Supported = new[]
    {
        "CTFShotgun", "CTFShotgun_Soldier", "CTFShotgun_HWG", "CTFShotgun_Pyro", "CTFShotgunBuildingRescue", "CTFScatterGun",
        "CTFPEPBrawlerBlaster", "CTFPistol", "CTFPistol_Scout", "CTFPistol_ScoutSecondary", "CTFSMG",
        "CTFBat", "CTFBat_Fish", "CTFClub", "CTFFireAxe", "CTFCrowbar", "CTFBottle", "CTFBreakableSign", "CTFShovel", "CTFBonesaw", "CTFFists", "CTFWrench",
        "CTFSword", "CTFKatana", "CTFRocketLauncher", "CTFRocketLauncher_DirectHit", "CTFRocketLauncher_AirStrike", "CTFGrenadeLauncher",
        "CTFPipebombLauncher", "CTFMinigun", "CTFFlameThrower", "CTFSniperRifle", "CTFSniperRifleDecap", "CWeaponMedigun",
        "CTFCompoundBow", "CTFKnife", "CTFRobotArm", "CTFWeaponPDA_Engineer_Build", "CTFWeaponPDA_Engineer_Destroy",
        "CTFWeaponPDA_Spy", "CTFWeaponBuilder", "CTFWeaponSapper", "CTFShotgun_Revenge", "CTFCannon", "CTFSyringeGun", "CTFPistol_ScoutPrimary", "CTFSodaPopper", "CTFRevolver", "CTFChargedSMG",
        "CTFCrossbow", "CTFFlareGun", "CTFJar", "CTFJarMilk", "CTFCleaver",
        "CTFSlap", "CTFStickBomb", "CTFBat_Wood", "CTFBat_Giftwrap", "CTFBuffItem", "CTFRaygun", "CTFDRGPomson", "CTFParticleCannon",
        "CTFSniperRifleClassic", "CTFWeaponFlameBall", "CTFFlareGun_Revenge", "CTFJarGas", "CTFLaserPointer",
        "CTFLunchBox", "CTFLunchBox_Drink", "CTFMechanicalArm", "CTFRocketPack",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// `C_TFWeaponBuilder` and its `C_TFWeaponSapper` (`c_tf_weapon_builder.h`), whose client overrides no `PrimaryAttack`
    /// or frame; `SecondaryAttack` is the PDA's body with 0.2 for its delay (`c_tf_weapon_builder.cpp:143-158`).
    /// </summary>
    private static readonly FrozenSet<string> Builders =
        new[] { "CTFWeaponBuilder", "CTFWeaponSapper" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// `CTFWeaponPDA`'s classes (`tf_weapon_pda.h`), which differ on the client only in their menu: `PrimaryAttack`'s
    /// `SelectLastItem` and `SecondaryAttack` (`tf_weapon_pda.cpp:89-119`). The disguise kit's impulse is read before the
    /// command (<c>Prepare</c>).
    /// </summary>
    private static readonly FrozenSet<string> Pdas =
        new[] { "CTFWeaponPDA_Engineer_Build", "CTFWeaponPDA_Engineer_Destroy", "CTFWeaponPDA_Spy" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// `CTFJar` and the subclasses that change nothing in a frame on the client: Mad Milk's `CTFJarMilk` only stops
    /// particles (`tf_weapon_jar.cpp:863-898`), and `CTFCleaver` changes the speed, the recharge and the secondary
    /// (`:931-957`). The Gas Passer's `CTFJarGas` never throws here: its attacks refuse.
    /// </summary>
    private static readonly FrozenSet<string> Jars = new[] { "CTFJar", "CTFJarMilk", "CTFCleaver" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>`KNIFE_DISGUISE_ONKILL`, Your Eternal Reward's `set_weapon_mode` (`tf_weapon_knife.h:20-26`).</summary>
    private const int KnifeDisguiseOnKill = 1;

    /// <summary>
    /// The `CTFWeaponBaseMelee` classes run: none overrides a frame, attack or crit function on the client
    /// (`tf_weapon_bat.h:33`, `:57`, `tf_weapon_club.h:23`, `tf_weapon_fireaxe.h:23`, `tf_weapon_crowbar.h:23`); `CTFBat::Smack`'s
    /// deflection is the server's (`tf_weapon_bat.cpp:149-167`). The <see cref="Breakable"/> classes override `Smack` alone.
    /// `CTFShovel` overrides `PrimaryAttack` for `air_jump_on_attack` alone (`tf_weapon_shovel.cpp:49-91`); its `GetSpeedMod`
    /// is the movement's maximum speed, set by a think (`:123-188`). `CTFBonesaw`'s `SecondaryAttack` taunts on the server
    /// alone (`tf_weapon_bonesaw.cpp:45-61`); its `DoMeleeDamage` counts a head on a hit. `CTFFists` punches with either
    /// button (<c>Punch</c>). `CTFWrench`'s client `Smack` traces for a building and plays effects
    /// (`tf_weapon_wrench.cpp:145-199`); the Gunslinger's `CTFRobotArm` has its own attack and is run apart.
    /// </summary>
    private static readonly FrozenSet<string> Melee = new[]
    {
        "CTFBat", "CTFBat_Fish", "CTFClub", "CTFFireAxe", "CTFCrowbar", "CTFBottle", "CTFBreakableSign", "CTFShovel", "CTFBonesaw", "CTFFists", "CTFWrench",
        "CTFSword", "CTFKatana",
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Whether a class derives from `CTFWeaponBaseMelee`: <see cref="Melee"/> and those with a frame, an attack or a smack of their own.</summary>
    private static bool IsMelee(string? className) =>
        className is "CTFKnife" or "CTFRobotArm" or "CTFSlap" or "CTFBat_Wood" or "CTFBat_Giftwrap" or "CTFBuffItem" or "CTFStickBomb"
        || Melee.Contains(className ?? string.Empty);

    /// <summary>
    /// `CTFBreakableMelee`'s classes (`tf_weapon_bottle.h:18-75`), whose only override in a frame is `Smack`; the Ullapool
    /// Caber's `CTFStickBomb` detonates in its own and is not run.
    /// </summary>
    private static readonly FrozenSet<string> Breakable = new[] { "CTFBottle", "CTFBreakableSign" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// `CTFDecapitationMeleeWeaponBase`'s classes (`tf_weapon_sword.h:33-136`): a demoman's view-model activities are their
    /// own, and `CTFSword::WeaponIdle` rolls a sound. `CTFKatana::GetActivityWeaponRole` is the player's animation's.
    /// </summary>
    private static readonly FrozenSet<string> Decapitation = new[] { "CTFSword", "CTFKatana" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// `CTFScatterGun` and the classes that inherit its `Reload`, `FireBullet` and `FinishReload` unchanged
    /// (`tf_weapon_shotgun.h:112-164`). `CTFSodaPopper`'s own `SecondaryAttack` adds the hype condition on the movement's
    /// meter (`tf_weapon_shotgun.cpp:484-494`), and refuses with every gun's secondary.
    /// </summary>
    private static readonly FrozenSet<string> ScatterGuns =
        new[] { "CTFScatterGun", "CTFPEPBrawlerBlaster", "CTFSodaPopper" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>
    /// `CTFRocketLauncher` and the classes run that inherit its `FireProjectile` and `ShouldBlockPrimaryFire` (`tf_weapon_rocketlauncher.h`,
    /// `tf_weapon_particle_cannon.h:28`, `tf_weapon_raygun.h`).
    /// </summary>
    private static readonly FrozenSet<string> Rockets = new[]
    {
        "CTFRocketLauncher", "CTFRocketLauncher_DirectHit", "CTFRocketLauncher_AirStrike", "CTFCrossbow", "CTFParticleCannon", "CTFRaygun",
        "CTFDRGPomson",
    }.ToFrozenSet(StringComparer.Ordinal);

    private const int LifeAlive = 0;

    private readonly TfWeaponData _scripts = scripts;
    private readonly AttributeHooks? _hooks = hooks;
    private readonly ItemSchema? _items = items;

    /// <summary>
    /// vstdlib's global stream, which `RandomSeed` and `RandomInt` draw from (`random.h:17-115`); the crit roll reseeds it
    /// only when its seed changes (`tf_weaponbase.cpp:1685-1689`).
    /// </summary>
    /// <remarks>
    /// Each run starts at its list's <see cref="ClientEntityList.RandomStream"/> and leaves its position there, so hosts
    /// sharing this machine do not continue one another's stream.
    /// ponytail: the client's other draws from the same stream (`FX_FireBullets`' spread, particles) are not mirrored; only a
    /// roll whose seed matches the weapon's last one continues the stream, which needs two commands with one seed.
    /// </remarks>
    private readonly UniformRandomStream _random = new();

    /// <summary>`ShouldAutoReload()`: the watcher's `cl_autoreload`, 1 by default.</summary>
    public Func<bool> AutoReload { get; init; } = static () => true;

    /// <summary>`ShouldAutoRezoom()`: the watcher's `cl_autorezoom`, 1 by default (`c_tf_player.cpp:208`, `c_tf_player.h:298`).</summary>
    public Func<bool> AutoRezoom { get; init; } = static () => true;

    /// <summary>
    /// `TeamFortress_ShouldFlipClientViewModel()` for a player who is not spectating: the watcher's `cl_flipviewmodels`,
    /// 0 by default (`c_baseviewmodel.cpp:96-109`).
    /// </summary>
    public Func<bool> FlipViewModels { get; init; } = static () => false;

    /// <summary>
    /// `GetMedigunAutoHeal()` on the client: the watcher's `tf_medigun_autoheal`, 0 by default
    /// (`tf_weapon_medigun.cpp:82`, `c_tf_player.h:297`).
    /// </summary>
    public Func<bool> MedigunAutoHeal { get; init; } = static () => false;

    /// <summary>One command, as <see cref="ClientEntityList.CommandSimulation"/> runs it.</summary>
    /// <param name="list">The entities.</param>
    /// <param name="command">The command.</param>
    /// <param name="firstTime">`IsFirstTimePredicted`, which only effects read.</param>
    /// <exception cref="ArgumentNullException"><paramref name="list"/> is null.</exception>
    public void Run(ClientEntityList list, PredictedCommand command, bool firstTime)
    {
        ArgumentNullException.ThrowIfNull(list);

        if (list.Get(list.LocalPlayer) is not { } player || command.Command is not { } usercmd)
        {
            return;
        }

        // `SelectItem` of the active weapon is a no-op (`Weapon_ShouldSelectItem`, `baseplayer_shared.cpp:1009`); any
        // other is a switch, refused below.
        bool switches = usercmd.WeaponSelect != 0 && usercmd.WeaponSelect != player.ActiveWeapon;
        if (switches && player.ActiveWeapon is { } held && list.Get(held) is { } holstered)
        {
            // All of the switch that is run: `CTFWeaponBase::Holster` (`tf_weaponbase.cpp:1221`), and the launchers' over it, which
            // stop a charge's sound (`tf_weapon_pipebomblauncher.cpp:118-123`, `tf_weapon_grenadelauncher.cpp:131-134`).
            // And a melee weapon's (`tf_weaponbase_melee.cpp:140-161`): the swing in the air is forgotten, and a crit owed to it.
            holstered.ConsecutiveShots = 0;
            if (IsMelee(holstered.Item?.ClassName))
            {
                holstered.WeaponUnpredicted = holstered.WeaponUnpredicted with { SmackTime = -1f, NextIdleRoll = null };
                player.NextMeleeCrit = 0; // MELEE_NOCRIT
            }

            holstered.WeaponUnpredicted = holstered.WeaponUnpredicted with { PlayedBell = false }; // tf_weapon_sniperrifle.cpp:247
            holstered.Held?.Holster(list, holstered);

            if (firstTime && ChargeSound(holstered.Item?.ClassName) is { } charging && (holstered.Weapon.ChargeBeginTime > 0f || holstered.Weapon.DetonateTime > 0f))
            {
                list.AddOwnSound(new OwnSound(held, string.Empty, charging) { FromWeapon = true, Stops = true });
            }
        }

        // `CTFWeaponPDA_Spy::Deploy` (`tf_weapon_pda.cpp:316-329`): `spy_pda_reset`, at which the menu shows the other team's nine (B1309). As the holster above,
        // it asks nothing of what may refuse the switch (`Weapon_CanSwitchTo`).
        if (switches && firstTime && list.Get(usercmd.WeaponSelect)?.Item?.ClassName == "CTFWeaponPDA_Spy")
        {
            list.DisguiseMenuTeam = player.Team == SceneTeams.Red ? SceneTeams.Blu : SceneTeams.Red;
        }

        // `UpdateButtonState` (`baseplayer_shared.cpp:752-765`), which every command runs.
        ref PlayerHeld buttons = ref player.PlayerLocal;
        buttons.ButtonLast = buttons.Buttons;
        buttons.Buttons = (int)usercmd.Buttons;
        int changed = buttons.ButtonLast ^ buttons.Buttons;
        buttons.ButtonPressed = changed & buttons.Buttons;
        buttons.ButtonReleased = changed & ~buttons.Buttons;

        // His move, before any weapon, forgets the Force-A-Nature's push as it finds the ground (`tf_gamemovement.cpp:2950-2957`).
        buttons.ScattergunJump &= player.GroundEntity is null;

        // `gpGlobals->frametime` as the command runs: 0 when it ran paused (`prediction.cpp:895`, B949).
        float frameTime = command.Paused ? 0f : list.IntervalPerTick;
        MovePunch(ref player.PlayerNetworked, frameTime, command.LandingPunchRoll);
        if (!switches && Prepare(list, player, (command.ChangeTime(list.IntervalPerTick), frameTime), SharedRandom.CommandSeed(usercmd.CommandNumber), command, usercmd, firstTime) is { } run && run.Run())
        {
            run.Commit();
        }

        TossJars(list, player);
    }

    /// <summary>
    /// `CTFJar::TossJarThink` (`tf_weapon_jar.cpp:163-171`), whose client half is the throw's sound: a weapon's think, which
    /// `RunSimulation` runs after the player's command (`prediction.cpp:1224-1275`), when the client's `tickcount` reaches its tick
    /// (`PhysicsRunSpecificThink`). His command is finished by then, so no prediction rule holds the sound back, and a think is spent
    /// as it runs. **The server's copy reaches him too, for the same reason**, so TF2 plays both. A throw run again after its toss
    /// tosses again there too: `FireJar` sets the think whether or not the command is new, and no prediction table holds it.
    /// </summary>
    /// <remarks>
    /// ponytail: every entity is asked, a pointer and a flag each, where the engine walks its predictables; the list keeps no list of his weapons.
    /// </remarks>
    private static void TossJars(ClientEntityList list, ClientEntity player)
    {
        foreach (ClientEntity weapon in list.All)
        {
            if (weapon.IsTfWeapon && weapon.WeaponOwner == player.Index && weapon.WeaponUnpredicted.TossTick is { } due && due <= list.PredictionTickCount)
            {
                weapon.WeaponUnpredicted = weapon.WeaponUnpredicted with { TossTick = null };
                list.AddOwnSound(new OwnSound(weapon.Index, weapon.WeaponLocal.CurrentAttackIsCrit ? "burst" : "single_shot"));
            }
        }
    }

    /// <summary>`TF_WEAPON_PIPEBOMB_LAUNCHER_CHARGE_SOUND` and `TF_WEAPON_CANNON_CHARGE_SOUND`, or null for a weapon with no charge to hear.</summary>
    private static string? ChargeSound(string? className) => className switch
    {
        "CTFPipebombLauncher" => "Weapon_StickyBombLauncher.ChargeUp",
        "CTFCannon" => "Weapon_LooseCannon.Charge",
        _ => null,
    };

    /// <summary>
    /// What the command's move did to the punch angle before any weapon ran: `DecayPunchAngle` (`gamemovement.cpp:1211-1241`),
    /// then a landing's `PlayerRoughLandingEffects` (`:4001-4006`).
    /// </summary>
    private static void MovePunch(ref PlayerSent player, float frameTime, float? landingRoll)
    {
        const float Damping = 9f, Spring = 65f; // PUNCH_DAMPING, PUNCH_SPRING_CONSTANT
        const float LandingPitch = 8f;
        const double Still = 0.001;

        if (player.PunchAngle.LengthSquared() > Still || player.PunchVelocity.LengthSquared() > Still)
        {
            Vector3 angle = player.PunchAngle + (player.PunchVelocity * frameTime);
            Vector3 velocity = player.PunchVelocity * Math.Max(1f - (Damping * frameTime), 0f);
            player.PunchVelocity = velocity - (angle * Math.Clamp(Spring * frameTime, 0f, 2f));
            player.PunchAngle = Vector3.Clamp(angle, new Vector3(-89f, -179f, -89f), new Vector3(89f, 179f, 89f));
        }
        else
        {
            player.PunchAngle = Vector3.Zero;
            player.PunchVelocity = Vector3.Zero;
        }

        if (landingRoll is { } roll)
        {
            player.PunchAngle = player.PunchAngle with { X = Math.Min(player.PunchAngle.X, LandingPitch), Z = roll };
        }
    }

    /// <summary>
    /// `CBasePlayer::ItemPreFrame` (`baseplayer_shared.cpp:161-195`), whose holster frames are `CheckEffectBarRegen`
    /// (`tf_weaponbase.cpp:2647-2652`) and whose active `ItemPreFrame` is `MaintainIdealActivity`, which acts only in
    /// `ACT_TRANSITION`, never held here because a transition refuses; then what `CTFPlayer::ItemPostFrame`
    /// runs before the active weapon (`tf_player_shared.cpp:11617-11680`), only while alive (`c_baseplayer.cpp:2082-2097`).
    /// </summary>
    /// <returns>The active weapon's command, or null when nothing runs or a refusal is reached.</returns>
    private WeaponCommand? Prepare(
        ClientEntityList list, ClientEntity player, (float Now, float FrameTime) time, int seed, PredictedCommand command, UserCommand usercmd, bool firstTime)
    {
        List<ClientEntity> weapons = [.. list.All.Where(entity => entity.IsTfWeapon && entity.WeaponOwner == player.Index)];
        ClientEntity? active = weapons.FirstOrDefault(weapon => weapon.Index == player.ActiveWeapon);

        // The disguise kit's and Your Eternal Reward's `ProcessDisguiseImpulse` run in their pre, busy and holster frames
        // alike, so active or holstered, and disguise on an impulse above 200 (`tf_weapon_pda.cpp:263-294`,
        // `tf_weapon_knife.cpp:551-632`, `tf_player_shared.cpp:8686-8725`): a condition, not predicted. The knife asks
        // for a disguise first. The impulse is the command's (`prediction.cpp:912-923`).
        if (usercmd.Impulse > 200 && weapons.Any(weapon => weapon.Item is { ClassName: "CTFWeaponPDA_Spy" }
                || (weapon.Item is { ClassName: "CTFKnife" } knife && player.Conditions.Has(PlayerConditions.Disguised)
                    && Int(OnItem(player, knife, "set_weapon_mode", 0f)) == KnifeDisguiseOnKill)))
        {
            return null;
        }

        // A holstered medigun's `ItemHolsterFrame` drains a released übercharge (`DrainCharge`, `tf_weapon_medigun.cpp:1422-1432`),
        // which this port does not run.
        if (weapons.Any(weapon => weapon != active
                && weapon.Weapon.ChargeRelease && weapon.Item?.ClassName == "CWeaponMedigun")
            || player.LifeState != LifeAlive
            || player.OffHandWeapon is not null
            || weapons.Any(weapon => weapon.Item is { } item && Int(OnItem(player, item, "is_passive_weapon", 0f)) != 0))
        {
            return null;
        }

        ClientEntity? viewModel = ViewModelOf(list, player, 0);
        if (active is not { Item: { ClassName: { } className } item, InspectStage: -1 } || !Supported.Contains(className)
            || _scripts.WeaponInfo(className, player.PlayerClass) is not { } script
            || viewModel?.Model is not { SelectWeightedSequence: { } select, FindTransitionSequence: { } transition, SequenceDuration: { } duration, ActivityTotalWeight: { } weight })
        {
            return null;
        }

        return new WeaponCommand(
            this, list, player, (active, weapons), item, script, new SequenceFacts(select, transition, duration, weight), time, seed, firstTime)
        {
            Eye = new Vector3(command.Origin.X, command.Origin.Y, command.Origin.Z + (command.EyeHeight ?? 0f)),
            ViewAngles = new Vector3(usercmd.Pitch, usercmd.Yaw, usercmd.Roll),
        };
    }

    private float OnItem(ClientEntity player, SceneItem item, string attributeClass, float value) =>
        _hooks?.OnOwnedItem(player.OwnAttributes, item, attributeClass, value) ?? value;

    private static ClientEntity? ViewModelOf(ClientEntityList list, ClientEntity player, int slot) =>
        list.All.FirstOrDefault(entity => entity.ViewModelOwner == player.Index && entity.ViewModelSlot == slot);

    private static int Int(float value) => AttributeHooks.RoundFloatToInt(value);

    /// <summary>`GetWeaponID()` of each class run here that fires bullets (`tf_weapon_*.h`), an `ETFWeaponType` (`tf_shareddefs.h:401`).</summary>
    private static readonly FrozenDictionary<string, int> BulletWeaponIds = new Dictionary<string, string>
    {
        ["CTFShotgun"] = "TF_WEAPON_SHOTGUN_PRIMARY",
        ["CTFShotgun_Soldier"] = "TF_WEAPON_SHOTGUN_SOLDIER",
        ["CTFShotgun_HWG"] = "TF_WEAPON_SHOTGUN_HWG",
        ["CTFShotgun_Pyro"] = "TF_WEAPON_SHOTGUN_PYRO",
        ["CTFShotgun_Revenge"] = "TF_WEAPON_SENTRY_REVENGE",
        ["CTFScatterGun"] = "TF_WEAPON_SCATTERGUN",
        ["CTFSodaPopper"] = "TF_WEAPON_SODA_POPPER",
        ["CTFPEPBrawlerBlaster"] = "TF_WEAPON_PEP_BRAWLER_BLASTER",
        ["CTFPistol"] = "TF_WEAPON_PISTOL",
        ["CTFPistol_Scout"] = "TF_WEAPON_PISTOL_SCOUT",
        ["CTFPistol_ScoutPrimary"] = "TF_WEAPON_HANDGUN_SCOUT_PRIMARY",
        ["CTFPistol_ScoutSecondary"] = "TF_WEAPON_HANDGUN_SCOUT_SECONDARY",
        ["CTFSMG"] = "TF_WEAPON_SMG",
        ["CTFChargedSMG"] = "TF_WEAPON_CHARGED_SMG",
        ["CTFRevolver"] = "TF_WEAPON_REVOLVER",
        ["CTFMinigun"] = "TF_WEAPON_MINIGUN",
        ["CTFSniperRifle"] = "TF_WEAPON_SNIPERRIFLE",
        ["CTFSniperRifleDecap"] = "TF_WEAPON_SNIPERRIFLE_DECAP",
        ["CTFSniperRifleClassic"] = "TF_WEAPON_SNIPERRIFLE_CLASSIC",
    }.ToFrozenDictionary(static pair => pair.Key, static pair => TfWeaponAliases.All.ToList().IndexOf(pair.Value), StringComparer.Ordinal);


    /// <summary>The weapon's model's answers the animation reads.</summary>
    private sealed record SequenceFacts(
        Func<string, int, ulong, int> SelectWeightedSequence,
        Func<int, int, int> FindTransitionSequence,
        Func<int, IReadOnlyList<float>, float> SequenceDuration,
        Func<string, long> ActivityTotalWeight);

    /// <summary>One command's run on copies of the player's and his active weapon's state.</summary>
    private sealed class WeaponCommand
    {
        private const int InAttack = 1 << 0, InAttack2 = 1 << 11, InReload = 1 << 13; // in_buttons.h:14, :25, :27
        private const int ReloadStart = 0, Reloading = 1, ReloadingContinue = 2, ReloadFinish = 3; // tf_weaponbase.h:61-67
        private const int EffectNoDraw = 0x020; // EF_NODRAW, const.h
        private const int ClassDemoman = 4, ClassSpy = 8, ClassEngineer = 9; // TF_CLASS_*, tf_shareddefs.h
        private const int ActTransition = 2; // ai_activity.h
        private const int Phase = 14, BlastJumping = 81; // TF_COND_PHASE, TF_COND_BLASTJUMPING, tf_shareddefs.h:704, :771
        private const int RoundStateTeamWin = 5; // GR_STATE_TEAM_WIN, teamplayroundbased_gamerules.h:44-63
        private const int PrimaryWeaponType = 0, ProjectileBullet = 1, ProjectileRocket = 2; // TF_WPN_TYPE_PRIMARY; tf_shareddefs.h:549-550

        // TF_PROJECTILE_PIPEBOMB, _REMOTE, _PRACTICE, CANNONBALL (tf_shareddefs.h:551-565), every one `FirePipeBomb`.
        private const int ProjectilePipe = 3, ProjectilePipeRemote = 4, ProjectilePipePractice = 14, ProjectileCannonball = 17;

        // TF_PROJECTILE_FLARE, `FireFlare`; TF_PROJECTILE_ARROW, _HEALING_BOLT, _BUILDING_REPAIR_BOLT, _FESTIVE_ARROW,
        // _FESTIVE_HEALING_BOLT (tf_shareddefs.h:554-571), every one `FireArrow`.
        // TF_PROJECTILE_JAR, _JAR_MILK, _CLEAVER, _THROWABLE, _FESTIVE_JAR, _BREADMONSTER_JARATE, _BREADMONSTER_MADMILK,
        // _JAR_GAS (tf_shareddefs.h:555-577), every one `FireJar`.
        private const int ProjectileJar = 7, ProjectileJarMilk = 10, ProjectileCleaver = 15, ProjectileThrowable = 20, ProjectileFestiveJar = 22,
            ProjectileBreadJarate = 24, ProjectileBreadMadMilk = 25, ProjectileJarGas = 29;

        private const int ProjectileSyringe = 5; // TF_PROJECTILE_SYRINGE, `FireNail`

        // TF_PROJECTILE_ENERGY_BALL and _ENERGY_RING, both `FireEnergyBall` (`tf_weaponbase_gun.cpp:551-599`). The ball is the server's, and
        // so is the ring but in an old demo (`ClientEntity.ServerRing`), whose client-made one is not here (B947).
        private const int ProjectileEnergyBall = 12, ProjectileEnergyRing = 13;

        private const int ProjectileFlare = 6, ProjectileArrow = 8, ProjectileHealingBolt = 11, ProjectileRepairBolt = 18, ProjectileFestiveArrow = 19, ProjectileFestiveHealingBolt = 23;
        private const float CritChance = 0.02f, CritDurationRapid = 2f, CritMultiplier = 3f; // TF_DAMAGE_CRIT_*, tf_shareddefs.h:146-156
        private const float RandomRange = 10000f; // WEAPON_RANDOM_RANGE, tf_weaponbase.h:809
        private const float CritChanceMelee = 0.15f, NextSecondaryAttackDelay = 0.5f; // tf_shareddefs.h:149; basecombatweapon_shared.h:533
        private const float EnergyMaxCharge = 20f, RaygunShotCost = 5f, BaseShotCost = 4f; // tf_weaponbase.h:254, :509; tf_weapon_raygun.h
        private const float ParticleChargeTime = 2f; // TF_PARTICLE_MAX_CHARGE_TIME, tf_weapon_particle_cannon.h
        private const float BuilderSecondaryAttackDelay = 0.2f; // c_tf_weapon_builder.cpp:157
        private const float ShortstopShoveShotDelay = 0.6f, ShortstopShoveDelay = 1.5f; // tf_weapon_pistol.cpp:109-110
        private const float MechanicalArmShockDelay = 0.67f; // tf_weapon_mechanical_arm.cpp, SecondaryAttack
        private const int MeleeNoCrit = 0, MeleeCrit = 2; // tf_player_shared.h:51-53
        private const float RoboArmComboTimeout = 1f; // ROBOARM_COMBO_TIMEOUT, tf_weapon_wrench.cpp:32
        private const int CondStunned = 15, StunControls = 1 << 1; // TF_COND_STUNNED, TF_STUN_CONTROLS, tf_shareddefs.h

        private const float MinigunSpinUpTime = 0.75f, MinigunPenaltyPeriod = 1f; // TF_MINIGUN_*, tf_weapon_minigun.cpp:35-36

        // MinigunState_t (tf_weapon_minigun.h:27-35).
        private const int MinigunIdle = 0, MinigunStarting = 1, MinigunFiring = 2, MinigunSpinning = 3, MinigunDryFire = 4;

        // FlameThrowerState_t (tf_weapon_flamethrower.h).
        private const int FlameIdle = 0, FlameStartFiring = 1, FlameFiring = 2, FlameSecondary = 3;
        private const int WaterLevelEyes = 3; // WL_Eyes

        // TF_COND_AIMING, TF_COND_ZOOMED, TF_COND_SNIPERCHARGE_RAGE_BUFF (tf_shareddefs.h:690-691, :736).
        private const int Aiming = 0, Zoomed = 1, SniperChargeRage = 46;

        // TF_WEAPON_SNIPERRIFLE_CHARGE_PER_SEC, _UNCHARGE_PER_SEC (doubles), _DAMAGE_MAX, _ZOOM_TIME (tf_weapon_sniperrifle.cpp:34-39).
        private const double ChargePerSec = 50.0, UnchargePerSec = 75.0;
        private const float ChargedDamageMax = 150f, ZoomTime = 0.3f;

        // WEAPON_IS_ACTIVE (shareddefs.h:298); MEDIGUN_RESIST (tf_weapon_medigun.h:23-29); MEDIGUN_CHARGE_BULLET_RESIST,
        // MEDIGUN_NUM_RESISTS (tf_shareddefs.h:588-597, tf_weapon_medigun.h:31-37); TF_COND_MEDIGUN_UBER_BULLET_RESIST, the
        // first of three in g_MedigunResistConditions' order (tf_shareddefs.h:748-750, tf_weapon_medigun.cpp:66-71).
        private const int WeaponIsActive = 2, MedigunResist = 3, ChargeBulletResist = 3, NumResists = 3, UberBulletResist = 58;

        private static readonly int ActVmDraw = SharedActivities.IndexOf("ACT_VM_DRAW");
        private static readonly int ActVmIdle = SharedActivities.IndexOf("ACT_VM_IDLE");
        private static readonly int ActVmIdleLowered = SharedActivities.IndexOf("ACT_VM_IDLE_LOWERED");
        private static readonly int ActVmIdleToLowered = SharedActivities.IndexOf("ACT_VM_IDLE_TO_LOWERED");
        private static readonly int ActVmLoweredToIdle = SharedActivities.IndexOf("ACT_VM_LOWERED_TO_IDLE");
        private static readonly int ActVmPrimaryAttack = SharedActivities.IndexOf("ACT_VM_PRIMARYATTACK");
        private static readonly int ActItem2VmIdle3 = SharedActivities.IndexOf("ACT_ITEM2_VM_IDLE_3");
        private static readonly int ActItem2VmChargeIdle3 = SharedActivities.IndexOf("ACT_ITEM2_VM_CHARGE_IDLE_3");

        /// <summary>The activities `CTFKnife::BackstabVMThink` runs in (`tf_weapon_knife.cpp:650-654`).</summary>
        private static readonly FrozenSet<int> KnifeIdles = new[]
        {
            "ACT_VM_IDLE", "ACT_BACKSTAB_VM_IDLE", "ACT_MELEE_VM_IDLE", "ACT_ITEM1_VM_IDLE", "ACT_ITEM1_BACKSTAB_VM_IDLE",
            "ACT_ITEM2_VM_IDLE", "ACT_ITEM2_BACKSTAB_VM_IDLE",
        }.Select(SharedActivities.IndexOf).ToFrozenSet();

        private readonly TfWeaponPrediction _owner;
        private readonly ClientEntityList _list;
        private readonly ClientEntity _player;
        private readonly ClientEntity _weapon;
        private readonly SceneItem _item;
        private readonly string _className;
        private readonly TfWeaponScript _script;
        private readonly SequenceFacts _facts;
        private readonly float _now;

        /// <summary>`gpGlobals->frametime` as the command runs: 0 when it ran paused (B949).</summary>
        private readonly float _frameTime;
        private readonly int _seed;
        private readonly bool _firstTime;
        private readonly List<Action> _viewModelSends = [];

        /// <summary>What the command played, handed on as it commits: a refused one's is not known.</summary>
        private readonly List<OwnSound> _sounds = [];
        private SceneShot? _shot;
        private OwnSyringe? _syringe;
        private readonly List<OwnSmack> _smacks = [];

        /// <summary>`Weapon_ShootPosition()` after the command's move (`baseplayer_shared.cpp:817-820`).</summary>
        public Vector3 Eye { get; init; }

        /// <summary>`EyeAngles()`: the command's pitch, yaw and roll.</summary>
        public Vector3 ViewAngles { get; init; }

        private int _consecutiveShots;

        /// <summary><see cref="ClientEntity.ChargeBegan"/>.</summary>
        private float _chargeBegan;

        /// <summary>`m_Shared`'s conditions as the command has left them so far, which a weapon adds to and takes from (B947).</summary>
        private PlayerConditions Conditions => _playerSent.Conditions;

        private WeaponSent _sent;
        private WeaponHeld _local;
        private PlayerSent _playerSent;
        private PlayerHeld _buttons;
        private int _sequence;
        private WeaponUnpredicted _unpredicted;
        private WeaponCrits _crits;
        private int _nextMeleeCrit;
        private readonly bool _melee;
        private readonly bool _grenade;
        private readonly bool _fists;
        private readonly bool _sticky;
        private readonly bool _minigun;
        private readonly bool _flame;
        private readonly bool _sniper;

        /// <summary>A `CTFSniperRifle` of any kind: those <see cref="_sniper"/> frames, and the Classic with a frame of its own.</summary>
        private bool Rifle => _sniper || _className == "CTFSniperRifleClassic";

        private readonly bool _medigun;
        private readonly bool _bow;
        private readonly bool _knife;
        private readonly bool _robotArm;
        private readonly bool _pda;
        private readonly bool _builder;
        private readonly bool _slap;
        private readonly bool _sandman;
        private readonly bool _buffItem;
        private readonly bool _energy;
        private bool _refused;

        /// <summary>`AutoFiresFullClip()` and `CanOverload()` (`tf_weaponbase.cpp:1867-1893`), the Beggar's Bazooka's.</summary>
        private bool _autoFires, _overloads;

        /// <summary>`IsBackstab()`: this command's stab has a back to go in.</summary>
        private bool _backstab;

        /// <summary>His `m_hMyWeapons`.</summary>
        private readonly List<ClientEntity> _weapons;

        public WeaponCommand(
            TfWeaponPrediction owner, ClientEntityList list, ClientEntity player, (ClientEntity Active, List<ClientEntity> All) weapons, SceneItem item,
            TfWeaponScript script, SequenceFacts facts, (float Now, float FrameTime) time, int seed, bool firstTime)
        {
            (ClientEntity weapon, _weapons) = weapons;
            (float now, _frameTime) = time;
            _firstTime = firstTime;
            _crits = weapon.WeaponCrits;
            owner._random.MoveTo(list.RandomStream);
            _nextMeleeCrit = player.NextMeleeCrit;
            _knife = item.ClassName == "CTFKnife";
            _robotArm = item.ClassName == "CTFRobotArm";
            _builder = Builders.Contains(item.ClassName ?? string.Empty);
            _pda = Pdas.Contains(item.ClassName ?? string.Empty) || _builder;
            _slap = item.ClassName == "CTFSlap";
            _sandman = item.ClassName is "CTFBat_Wood" or "CTFBat_Giftwrap";
            _buffItem = item.ClassName == "CTFBuffItem";
            _energy = item.ClassName is "CTFRaygun" or "CTFDRGPomson" or "CTFParticleCannon" or "CTFFlareGun_Revenge";
            _melee = IsMelee(item.ClassName);
            _grenade = item.ClassName is "CTFGrenadeLauncher" or "CTFCannon";
            _fists = item.ClassName == "CTFFists";
            _sticky = item.ClassName == "CTFPipebombLauncher";
            _minigun = item.ClassName == "CTFMinigun";
            _flame = item.ClassName == "CTFFlameThrower";
            _sniper = item.ClassName is "CTFSniperRifle" or "CTFSniperRifleDecap";
            _medigun = item.ClassName == "CWeaponMedigun";
            _bow = item.ClassName == "CTFCompoundBow";
            _owner = owner;
            _list = list;
            _player = player;
            _weapon = weapon;
            _item = item;
            _className = item.ClassName ?? string.Empty;
            _script = script;
            _facts = facts;
            _now = now;
            _seed = seed;
            _sent = weapon.Weapon;
            _local = weapon.WeaponLocal;
            _sequence = weapon.Sequence;
            _playerSent = player.PlayerNetworked;
            _buttons = player.PlayerLocal;
            _unpredicted = weapon.WeaponUnpredicted;
            _consecutiveShots = weapon.ConsecutiveShots;
            _chargeBegan = weapon.ChargeBegan;
        }

        /// <summary>`CBasePlayer::ItemPostFrame`'s dispatch (`baseplayer_shared.cpp:268-288`); false when refused.</summary>
        public bool Run()
        {
            _autoFires = WeaponHook("auto_fires_full_clip");
            _overloads = WeaponHook("can_overload");

            // The Beggar's Bazooka's alone among the items, whose frame is the rocket launcher's.
            if (((_autoFires || _overloads) && _className != "CTFRocketLauncher")
                || (_grenade && WeaponHook("auto_fires_full_clip_all_at_once"))
                // `CTFWrench::ItemPostFrame` opens the teleport menu on a reload (`tf_weapon_wrench.cpp:205-240`).
                || (_className is "CTFWrench" or "CTFRobotArm" && (_buttons.Buttons & InReload) != 0 && WeaponHook("alt_fire_teleport_to_spawn"))
                // The minigun's ring of fire and ammo drain time themselves on fields the client neither predicts nor
                // receives (`tf_weapon_minigun.cpp:438-467`).
                || (_minigun && (WeaponHook("ring_of_fire_while_aiming") || Int(OnWeapon("uses_ammo_while_aiming", 0f)) > 0))
                // A flamethrower's spin-up times itself on `m_flSpinupBeginTime`, which is neither sent nor received
                // (`tf_weapon_flamethrower.cpp:664-699`, `:597-627`).
                || (_flame && OnWeapon("mod_flamethrower_spinup_time", 0f) > 0f)
                // `ubercharge_ammo` makes the syringe gun's ammo the medigun's charge (`tf_weapon_syringegun.cpp:83-122`).
                || (_className == "CTFSyringeGun" && OnWeapon("ubercharge_ammo", 0f) > 0f)
                // The Gas Passer's `CanAttack` asks for a full secondary item charge meter (`tf_weapon_jar_gas.cpp:278-290`),
                // which the prediction does not hold; only an attack asks it.
                || (_className == "CTFJarGas" && (_buttons.Buttons & (InAttack | InAttack2)) != 0)
                // `energy_weapon_no_drain` makes the shot cost 0, which `Energy_GetMaxEnergy` divides by.
                || (_energy && WeaponHook("energy_weapon_no_drain")))
            {
                return false;
            }

            HolsterFrames();

            // `CTFWeaponBaseMelee::ItemPreFrame` (`tf_weaponbase_melee.cpp:354-368`), asked once he may attack again
            // (`baseplayer_shared.cpp:182-194`): the Escape Plan marks him every command it is out.
            if (_melee && _now >= _playerSent.NextAttack && WeaponHook("self_mark_for_death"))
            {
                AddCond(PlayerConditions.MarkedForDeathSilent);
            }

            // "cache buttons because some weapons' ItemPostFrame could change m_nButtons against other weapons".
            int cached = _buttons.Buttons;
            if (_now < _playerSent.NextAttack)
            {
                ItemBusyFrame();
            }
            else if (_flame)
            {
                FlamePostFrame();
            }
            else if (_sniper)
            {
                SniperPostFrame();
            }
            else if (_className == "CTFSniperRifleClassic")
            {
                ClassicPostFrame();
            }
            else if (_className == "CTFWeaponFlameBall")
            {
                FlameBallPostFrame();
            }
            else if (_className == "CTFRocketPack")
            {
                RocketPackPostFrame();
            }
            else if (_medigun)
            {
                MedigunPostFrame();
            }
            else if (_bow)
            {
                BowPostFrame();
            }
            else if (_knife)
            {
                KnifePostFrame();
            }
            else if (_className == "CTFParticleCannon")
            {
                // `CTFParticleCannon::ItemPostFrame` (`tf_weapon_particle_cannon.cpp:149-181`): a charge two seconds old fires.
                ItemPostFrame();
                if (!_refused && _chargeBegan > 0f && _now - _chargeBegan >= ParticleChargeTime)
                {
                    FireChargedShot();
                }
            }
            else
            {
                ItemPostFrame();
                if (_sticky && !_refused)
                {
                    StickyPostFrame();
                }
                else if (_grenade && !_refused)
                {
                    GrenadePostFrame();
                }
                else if (_className is "CTFFlareGun" or "CTFFlareGun_Revenge" && _chargeBegan > 0f && !_refused && (_buttons.Buttons & InAttack2) == 0)
                {
                    // `CTFFlareGun::ItemPostFrame` after the base's (`tf_weapon_flaregun.cpp:248-266`). While it pulls, `ChargePostFrame` puts out a
                    // friend, which is the server's to tell.
                    _chargeBegan = 0f;
                    _viewModelSends.Add(() => _weapon.Held?.Pull(_list, _weapon, on: false));
                }
            }

            _buttons.Buttons = cached;
            return !_refused;
        }

        /// <summary>Writes the copies back, then sends the view model what the command sent it, in order.</summary>
        public void Commit()
        {
            _weapon.Weapon = _sent;
            _weapon.WeaponLocal = _local;
            _weapon.Sequence = _sequence;
            _player.PlayerNetworked = _playerSent;
            _player.PlayerLocal = _buttons;
            _weapon.WeaponUnpredicted = _unpredicted;
            _weapon.WeaponCrits = _crits;
            _list.RandomStream = _owner._random.Position;
            _player.NextMeleeCrit = _nextMeleeCrit;
            _weapon.ConsecutiveShots = _consecutiveShots;
            _weapon.ChargeBegan = _chargeBegan;
            foreach (Action send in _viewModelSends)
            {
                send();
            }

            // `filter.UsePredictionRules()` (`c_recipientfilter.cpp:96-111`): a sound reaches him the first time alone.
            foreach (OwnSound sound in _firstTime ? _sounds : [])
            {
                _list.AddOwnSound(sound);
            }

            if (_shot is { } shot)
            {
                _list.AddOwnShot(new OwnShot(shot, _firstTime));
            }

            // `te->DispatchEffect` is held back when predicted again, as a sound is (`c_te.cpp:140-143`).
            if (_firstTime && _syringe is { } syringe)
            {
                _list.AddOwnSyringe(syringe);
            }

            foreach (OwnSmack smack in _firstTime ? _smacks : [])
            {
                _list.AddOwnSmack(smack);
            }
        }

        /// <summary>`WeaponSound( slot )` (`basecombatweapon_shared.cpp:1902-1959`), by the slot's script name.</summary>
        private void WeaponSound(string slot) => _sounds.Add(new OwnSound(_weapon.Index, slot));

        /// <summary>
        /// `ParticleProp()->Create( "dxhr_sniper_fizzle", PATTACH_POINT_FOLLOW, "muzzle" )`: four white sparks that fall. Its control point 1, at the muzzle too, nothing
        /// in its definition reads. *Interpolated:* once for a command, however often it is run.
        /// </summary>
        private void Fizzle()
        {
            if (_firstTime)
            {
                _viewModelSends.Add(() => _list.CreateFollowing(_weapon, HitscanTracers.SniperFizzle, "muzzle"));
            }
        }

        /// <summary>
        /// A charge's `EmitSound` as it begins, or `StopSound` as it is let go, which the client alone makes. *Interpolated:* a command
        /// run again, after an error, would begin it again in the engine, whose filter has no prediction rules; here it is once.
        /// </summary>
        private void Charge(bool stops)
        {
            if (ChargeSound(_className) is { } script)
            {
                _sounds.Add(new OwnSound(_weapon.Index, string.Empty, script) { FromWeapon = true, Stops = stops });
            }
        }

        /// <summary>
        /// `PlayUpgradedShootSound( "Weapon_Upgrade.DamageBonus" )` (`tf_weaponbase.cpp:6681-6710`): where upgrades are in use, one of
        /// four sounds by how much more damage the weapon does, over its own.
        /// </summary>
        private void UpgradedShootSound()
        {
            if (_list.GameRules.UsesUpgrades && OnWeapon("mult_dmg", 1f) is > 1f and float damage)
            {
                int level = (int)TfGameMovement.RemapValClamped(damage, 1f, 1.8f, 1f, 4f);
                _sounds.Add(new OwnSound(_weapon.Index, string.Empty, $"Weapon_Upgrade.DamageBonus{level.ToString(System.Globalization.CultureInfo.InvariantCulture)}"));
            }
        }

        /// <summary>`GetWaterLevel() == WL_Eyes`, which the weapons that will not fire under water ask themselves.</summary>
        private bool UnderWater => _player.WaterLevel == WaterLevelEyes;

        private bool Refuse()
        {
            _refused = true;
            return true;
        }

        /// <summary>
        /// `CBaseCombatWeapon::UpdateAutoFire` (`basecombatweapon_shared.cpp:2237-2283`): held, the attack loads; let go with anything loaded,
        /// or while a clip is being fired, it fires. The reload key does nothing.
        /// </summary>
        private void UpdateAutoFire()
        {
            if (!_autoFires)
            {
                return;
            }

            _local.FiringWholeClip &= _sent.Clip1 != 0;
            _buttons.Buttons &= _local.FiringWholeClip ? ~(InAttack | InReload) : ~InReload;
            if (_sent.Clip1 > 0 && (_buttons.Buttons & InAttack) == 0)
            {
                _buttons.Buttons |= InAttack;
            }
            else if ((_buttons.Buttons & InAttack) != 0)
            {
                // A clip being fired has no attack held here, so `CanReload` is true.
                _buttons.Buttons = (_buttons.Buttons & ~InAttack) | InReload;
            }
        }

        /// <summary>`CTFWeaponBase::ItemBusyFrame` (`tf_weaponbase.cpp:2377-2438`).</summary>
        private void ItemBusyFrame()
        {
            UpdateAutoFire();
            if ((_buttons.Buttons & InAttack2) != 0 && !_local.InAttack2)
            {
                if (!DoClassSpecialSkill())
                {
                    return;
                }

                _local.InAttack2 = true;
            }
            else if ((_buttons.Buttons & InAttack2) == 0 && _local.InAttack2)
            {
                _local.InAttack2 = false;
            }

            if ((_buttons.Buttons & InAttack) != 0 && Loaded > 0)
            {
                bool abort = false;
                if (_local.ReloadsSingly)
                {
                    if (_sent.ReloadMode != ReloadStart)
                    {
                        _sent.ReloadMode = ReloadStart;
                        abort = true;
                    }
                }
                else if (_local.InReload && _now >= _sent.ReloadPriorNextFire)
                {
                    abort = true;
                }

                if (abort)
                {
                    AbortReload();
                    _local.InReload = false;
                    _playerSent.NextAttack = _now;
                    _sent.NextPrimaryAttack = Math.Max(_now, _sent.ReloadPriorNextFire);
                    _sent.TimeWeaponIdle = _now + _script.Primary.TimeIdle;
                }
            }

            CheckEffectBarRegen();
        }

        /// <summary>`CTFWeaponBase::ItemPostFrame` (`tf_weaponbase.cpp:2443-2497`).</summary>
        private void ItemPostFrame()
        {
            // `CTFMinigun::ItemPostFrame` keeps the base from playing an empty sound (`tf_weapon_minigun.cpp:191-213`); its
            // attack3 is the server's.
            if (_minigun)
            {
                _local.NextEmptySoundTime = _now + 1f;
            }

            // `CTFWeaponBaseMelee::ItemPostFrame` (`tf_weaponbase_melee.cpp:374-389`). `m_bConnected` has no reader here.
            if (_melee && _unpredicted.SmackTime > 0f && _now > _unpredicted.SmackTime)
            {
                // A smack whose client effect needs the trace: `CTFBreakableMelee::Smack` breaks on a crit's `ConnectedHit`
                // (`tf_weapon_bottle.cpp:176-184`), and `CTFStickBomb::Smack` detonates on the first one and writes `m_iDetonated`,
                // sent and not predicted (`:83-92`, `:219-274`); once detonated its smack is the base's,
                // but `m_iDetonated` is not received, so every one refuses. `CTFBonesaw::DoMeleeDamage` takes a head on an enemy hit
                // (`tf_weapon_bonesaw.cpp:81-118`), and `CTFRobotArm::Smack` counts its combo on one
                // (`tf_weapon_wrench.cpp:490-527`).
                bool heads = _className == "CTFBonesaw" && (WeaponHook("add_head_on_hit") || OnWeapon("ubercharge_preserved_on_spawn_max", 0f) is not 0f);
                bool breaks = (Breakable.Contains(_className) && _local.CurrentAttackIsCrit) || _className == "CTFStickBomb";
                (bool known, bool? hit, ClientEntity? enemy) = heads || breaks || _robotArm ? SwingMeets() : (true, null, null);
                if ((breaks && hit is not false) || !known || (heads && enemy is not null))
                {
                    // The smack is over all the same, and the crit owed to it: left standing, its time would refuse every command after this one.
                    _weapon.WeaponUnpredicted = _weapon.WeaponUnpredicted with { SmackTime = -1f };
                    _player.NextMeleeCrit = MeleeNoCrit;
                    Refuse();
                    return;
                }

                if (_robotArm)
                {
                    _local.ComboCount = enemy is null ? 0 : (_local.ComboCount + 1) % 3;
                    _local.LastComboHit = enemy is null ? _local.LastComboHit : _now;
                }

                _unpredicted = _unpredicted with { SmackTime = -1f };
                Smack();
                _nextMeleeCrit = MeleeNoCrit;

                // `CTFSlap::Smack` after the base's: the first hit schedules the second, in the secondary mode's smack delay
                // (`tf_weapon_slap.cpp:146-156`, `tf_weaponbase_melee.cpp:792-795`).
                if (_slap && _sent.FirstHit)
                {
                    _sent.FirstHit = false;
                    _unpredicted = _unpredicted with { SmackTime = _now + _script.Secondary.SmackDelay };
                }
            }

            bool needsReload = NeedsReloadForAmmo1(MaxClip1()) || Recharges;
            if (!_autoFires && _owner.AutoReload() && UsesClipsForAmmo1() && (_buttons.Buttons & (InAttack | InAttack2)) == 0 && needsReload)
            {
                _buttons.Buttons |= InReload;
            }

            if (_local.InAttack && (_buttons.Buttons & InAttack) == 0)
            {
                _local.InAttack = false;
            }

            if (_local.InAttack2 && (_buttons.Buttons & InAttack2) == 0)
            {
                _local.InAttack2 = false;
            }

            CheckEffectBarRegen();
            if (_refused || _sent.Lowered)
            {
                return;
            }

            BaseItemPostFrame();
            if (!_refused && _local.ReloadsSingly)
            {
                ReloadSinglyPostFrame();
            }
        }

        /// <summary>
        /// `CBaseCombatWeapon::ItemPostFrame` (`basecombatweapon_shared.cpp:1692-1821`). Its two branches for a weapon that does not
        /// fire under water are never taken: `CTFWeaponBase`'s constructor sets `m_bFiresUnderwater` and `m_bAltFiresUnderwater`
        /// (`tf_weaponbase.cpp:295-296`) and nothing in TF clears them.
        /// </summary>
        private void BaseItemPostFrame()
        {
            UpdateAutoFire();
            _local.FireDuration = (_buttons.Buttons & InAttack) != 0 ? _local.FireDuration + _frameTime : 0f;
            if (UsesClipsForAmmo1())
            {
                CheckReload();
            }

            // `bFired`, which only the crossbow's `ShouldBlockPrimaryFire` sets among the classes run.
            bool blocked = false;
            if ((_buttons.Buttons & InAttack2) != 0)
            {
                if (_sent.SecondaryAmmoType >= 0 && AmmoCount(_sent.SecondaryAmmoType) <= 0)
                {
                    if (_local.NextEmptySoundTime < _now)
                    {
                        WeaponSound("empty");
                        _sent.NextSecondaryAttack = _local.NextEmptySoundTime = _now + 0.5f;
                    }
                }
                else if (_grenade)
                {
                    // `CTFGrenadeLauncher::SecondaryAttack` is `GAME_DLL` alone (`tf_weapon_grenadelauncher.cpp:491-502`) and
                    // `ShouldBlockPrimaryFire` is false, so whether `CanPerformSecondaryAttack` says yes changes nothing.
                }
                else if (_minigun)
                {
                    // `CTFMinigun::SecondaryAttack` (`tf_weapon_minigun.cpp:489-496`); `ShouldBlockPrimaryFire` is false.
                    if (_sent.NextSecondaryAttack <= _now)
                    {
                        SharedAttack();
                    }
                }
                else if (_bow)
                {
                    // `CTFCompoundBow::SecondaryAttack` lowers the bow (`tf_weapon_compound_bow.cpp:330-333`).
                    if (_sent.NextSecondaryAttack <= _now)
                    {
                        BowLower();
                    }
                }
                else if (_className == "CTFPistol_ScoutPrimary")
                {
                    // The Shortstop's shove (`tf_weapon_pistol.cpp:94-114`). `m_flPushTime` is read only by its `Push`, whose
                    // client body counts a statistic (`:119-213`), so it is not held (D180).
                    if (_sent.NextSecondaryAttack <= _now && CanAttack())
                    {
                        SendWeaponAnim("ACT_SECONDARY_VM_ALTATTACK");
                        _sent.NextPrimaryAttack = _now + ShortstopShoveShotDelay;
                        _sent.NextSecondaryAttack = _now + ShortstopShoveDelay;
                    }
                }
                else if (_className == "CTFCrossbow")
                {
                    // `CTFRocketLauncher::ShouldBlockPrimaryFire` is `!AutoFiresFullClip()`, refused before the frame
                    // (`tf_weapon_rocketlauncher.cpp:283-286`). `CTFCrossbow::SecondaryAttack`'s milk bolt (`:699-726`) fires
                    // and writes `m_flRegenerateDuration` and `m_flLastUsedTimestamp`, received and not predicted
                    // (`:128-141`), behind a progress read from them. Without it the secondary does nothing.
                    if (DemoShield() || _sent.NextSecondaryAttack <= _now)
                    {
                        blocked = true;
                        if (WeaponHook("fires_milk_bolt") && CanAttack() && _sent.NextPrimaryAttack <= _now && Refuse())
                        {
                            return;
                        }
                    }
                }
                else if (_className == "CTFCleaver")
                {
                    // `CTFCleaver::SecondaryAttack` is `PrimaryAttack()` (`tf_weapon_jar.cpp:936-940`), `CTFJar`'s, which
                    // returns with no jar left or under water (`:114-128`). `ShouldBlockPrimaryFire` is false, and the primary
                    // after it waits the time this one set.
                    if (_sent.NextSecondaryAttack <= _now && AmmoCount(_sent.PrimaryAmmoType) != 0 && !UnderWater)
                    {
                        PrimaryAttack();
                    }
                }
                else if (_className == "CTFLaserPointer")
                {
                    // `CTFLaserPointer::SecondaryAttack` is `CanAttack` alone on the client; the sentry's rocket is
                    // `GAME_DLL` (`tf_weapon_laser_pointer.cpp`). `ShouldBlockPrimaryFire` is the base's false.
                }
                else if (_className == "CTFMechanicalArm")
                {
                    // `CTFMechanicalArm::SecondaryAttack` (`tf_weapon_mechanical_arm.cpp:222-290`): the metal guard's other half never
                    // returns, since `GetAmmoPerShot` is 0. `ShockAttack`'s metal, the orb and the
                    // fizzle are the server's or effects, so with or without the orb's cost the frame is the same.
                    if (_sent.NextSecondaryAttack <= _now && UnderWater && _sent.PrimaryAmmoType == TfWeaponData.AmmoMetal)
                    {
                        WeaponSound("empty");
                        _sent.NextSecondaryAttack = _now + MechanicalArmShockDelay;
                    }
                    else if (_sent.NextSecondaryAttack <= _now && CanAttack())
                    {
                        // "so they have some kind of visual feedback that something happened" (`:295-299`).
                        Fizzle();
                        SendWeaponAnim("ACT_VM_PRIMARYATTACK");
                        _sent.NextPrimaryAttack = _sent.NextSecondaryAttack = _now + MechanicalArmShockDelay;
                    }
                }
                else if (_className is "CTFLunchBox" or "CTFLunchBox_Drink")
                {
                    // `CTFLunchBox::SecondaryAttack` (`tf_weapon_lunchbox.cpp`) returns while `DropAllowed` is false, the
                    // drink's always and a taunting owner's, or without `HasAmmo`. Past them it takes the ammo, switches
                    // weapon and empties the secondary item charge meter on both sides after the server's throw.
                    // `ShouldBlockPrimaryFire` is the base's false.
                    if ((DemoShield() || _sent.NextSecondaryAttack <= _now) && _className == "CTFLunchBox"
                        && !Conditions.Has(PlayerConditions.Taunting) && HasAmmo() && Refuse())
                    {
                        return;
                    }
                }
                else if (_className == "CTFFlareGun")
                {
                    // `CTFFlareGun::SecondaryAttack` is the Detonator's guards on the client; the detonation is `GAME_DLL`
                    // alone (`tf_weapon_flaregun.cpp:147-173`). `ShouldBlockPrimaryFire` is the base's false.
                }
                else if (_pda)
                {
                    if (_sent.NextSecondaryAttack <= _now)
                    {
                        SpecialSkillSecondaryAttack(_builder ? BuilderSecondaryAttackDelay : NextSecondaryAttackDelay);
                    }
                }
                else if (_sticky)
                {
                    if (DemoShield() || _sent.NextSecondaryAttack <= _now)
                    {
                        StickySecondaryAttack(_weapon);
                    }
                }
                else if (!_melee)
                {
                    if (DemoShield() || _sent.NextSecondaryAttack <= _now)
                    {
                        // `CTFRocketLauncher::ShouldBlockPrimaryFire` is `!AutoFiresFullClip()` (`tf_weapon_rocketlauncher.cpp:283-286`),
                        // the Cow Mangler's too; every other gun's is the base's false. It is asked before the attack.
                        blocked = Rockets.Contains(_className) && !_autoFires;
                        GunSecondaryAttack();
                        if (_refused)
                        {
                            return;
                        }
                    }
                }
                else if (DemoShield() || _sent.NextSecondaryAttack <= _now)
                {
                    // `ShouldBlockPrimaryFire` is false (`basecombatweapon_shared.h:253`), so the primary may fire after it.
                    if (_fists)
                    {
                        Punch(secondary: true);
                    }
                    else if (_knife)
                    {
                        SpecialSkillSecondaryAttack(NextSecondaryAttackDelay);
                    }
                    else if (_sandman)
                    {
                        // `CTFBat_Wood::SecondaryAttack` (`tf_weapon_bat.cpp:255-287`) launches only with a ball and
                        // `CanCreateBall`, false without `set_weapon_mode` or under water (`:422-430`) and otherwise a hull
                        // trace and a context think; it never latches.
                        if (CanAttack() && _sent.NextPrimaryAttack <= _now && AmmoCount(TfWeaponData.AmmoGrenades1) > 0 && !UnderWater
                            && Int(OnWeapon("set_weapon_mode", 0f)) != 0 && Refuse())
                        {
                            return;
                        }
                    }
                    else if (!_slap)
                    {
                        // `CTFSlap::SecondaryAttack` asks `CanAttack` and does nothing (`tf_weapon_slap.cpp:113-117`).
                        MeleeSecondaryAttack();
                    }
                }
            }

            if (!blocked && (_buttons.Buttons & InAttack) != 0 && _sent.NextPrimaryAttack <= _now)
            {
                if (!_script.MeleeWeapon && ((UsesClipsForAmmo1() && _sent.Clip1 <= 0) || (!UsesClipsForAmmo1() && AmmoCount(_sent.PrimaryAmmoType) <= 0)))
                {
                    // `CTFMinigun::HandleFireOnEmpty` (`tf_weapon_minigun.cpp:978-991`) calls no base. A spun minigun dry-fires
                    // and then spins in `m_iWeaponMode`, the last attack's: the secondary's for a gun spinning and the primary's for one
                    // firing, since `SharedAttack` moves the state to the mode's before either is left standing (`:297-463`).
                    if (!_minigun)
                    {
                        HandleFireOnEmpty();
                    }
                    else if (_sent.WeaponState is MinigunFiring or MinigunSpinning)
                    {
                        _sent.WeaponState = _sent.WeaponState == MinigunFiring ? MinigunDryFire : MinigunSpinning;
                        SendWeaponAnim("ACT_VM_SECONDARYATTACK");
                    }
                }
                else
                {
                    if ((_buttons.ButtonPressed & InAttack) != 0 || (_buttons.ButtonReleased & InAttack2) != 0)
                    {
                        _sent.NextPrimaryAttack = _now;
                    }

                    // `CTFShotgun::PrimaryAttack` asks `CanAttack` first (`tf_weapon_shotgun.cpp:74-83`); the base asks it again
                    // after checks that change nothing, so the order changes nothing. `SetFiredWeapon` has no reader here.
                    if (_melee)
                    {
                        // `CTFShovel::PrimaryAttack`'s air jump pushes an airborne owner (`tf_weapon_shovel.cpp:49-87`); the
                        // ground flag is the movement's, so the attribute refuses whatever it says.
                        if (_className == "CTFShovel" && WeaponHook("air_jump_on_attack") && Refuse())
                        {
                            return;
                        }

                        if (_fists)
                        {
                            Punch(secondary: false);
                        }
                        else if (_slap)
                        {
                            // `CTFSlap::PrimaryAttack` and `Slap` (`tf_weapon_slap.cpp:102-108`, `:161-173`), which replace the
                            // melee base's attack, so no `EndClassSpecialSkill` and no `OnAttack`.
                            if (CanAttack())
                            {
                                _sent.FirstHit = true;
                                Swing(secondaryMode: false);
                                _sent.NextSecondaryAttack = _sent.NextPrimaryAttack;
                            }
                        }
                        else if (_buffItem)
                        {
                            // `CTFBuffItem::PrimaryAttack` (`tf_weapon_buff_item.cpp:96-115`) blows the horn at a full rage
                            // meter, which is not held, through a context think, so it refuses once it can attack.
                            if (CanAttack())
                            {
                                Refuse();
                            }
                        }
                        else if (_knife)
                        {
                            KnifeStab();
                        }
                        else
                        {
                            MeleePrimaryAttack();
                        }
                    }
                    else if (_grenade)
                    {
                        GrenadePrimaryAttack();
                    }
                    else if (_className == "CTFLaserPointer")
                    {
                        // `CTFLaserPointer::PrimaryAttack` is `CanAttack` alone on the client; the sentry's order is
                        // `GAME_DLL` (`tf_weapon_laser_pointer.cpp`).
                    }
                    else if (_className == "CTFMechanicalArm")
                    {
                        // `CTFMechanicalArm::PrimaryAttack` (`tf_weapon_mechanical_arm.cpp`): no crit roll and no clip; the
                        // metal, the statistic and the projectile are `GAME_DLL`. Its metal guard returns only under water, as
                        // the secondary's does. `m_iWeaponMode` is the primary, which is the only mode read here.
                        float delay = ApplyFireDelay(_script.Primary.TimeFireDelay);
                        if (UnderWater && _sent.PrimaryAmmoType == TfWeaponData.AmmoMetal)
                        {
                            WeaponSound("empty");
                            _sent.NextPrimaryAttack = _now + delay;
                        }
                        else if (_sent.NextPrimaryAttack <= _now && CanAttack())
                        {
                            Fizzle(); // `:478-484`
                            WeaponSound("single_shot");
                            SendWeaponAnim("ACT_VM_PRIMARYATTACK");
                            _sent.NextPrimaryAttack = _now + delay;
                            _sent.TimeWeaponIdle = _now + SequenceDuration();
                        }
                    }
                    else if (_className is "CTFLunchBox" or "CTFLunchBox_Drink")
                    {
                        // `CTFLunchBox::PrimaryAttack` on the client: "this will be corrected by the game server", whose
                        // taunt eats (`tf_weapon_lunchbox.cpp`).
                        if (HasAmmo())
                        {
                            _sent.NextPrimaryAttack = _now + 2f;
                        }
                    }
                    else if (_sticky)
                    {
                        StickyPrimaryAttack();
                    }
                    else if (_bow)
                    {
                        BowPrimaryAttack();
                    }
                    else if (_pda)
                    {
                        // `CTFWeaponPDA::PrimaryAttack`'s `SelectLastItem` (`tf_weapon_pda.cpp:89-98`), or the builder's base
                        // attack, which the server's `CTFWeaponBuilder::PrimaryAttack` replaces with the placement.
                        Refuse();
                    }
                    else if (_minigun)
                    {
                        SharedAttack();
                    }
                    else if (_className == "CTFRevolver" && WeaponHook("last_shot_crits") && Conditions.Has(PlayerConditions.CritBoosted) && CanAttack())
                    {
                        // `CTFRevolver::PrimaryAttack` after the shot (`tf_weapon_revolver.cpp:143-155`): `last_shot_crits`, which no
                        // shipped item has, adds or removes `TF_COND_CRITBOOSTED` by the clip.
                        Refuse();
                    }
                    else if (_className is "CTFFlareGun" or "CTFFlareGun_Revenge" && _chargeBegan > 0f)
                    {
                        // `CTFFlareGun::PrimaryAttack` returns while a Manmelter pulls (`tf_weapon_flaregun.cpp:122-123`).
                    }
                    else if (UnderWater && _className is "CTFFlareGun" or "CTFFlareGun_Revenge")
                    {
                        // `CTFFlareGun::PrimaryAttack` under water (`tf_weapon_flaregun.cpp:115-142`) sounds a denial once a second and
                        // clears `m_bReadyToFire`; the Manmelter's asks `CanAttack` before it (`:480-483`).
                        if (_className == "CTFFlareGun" || CanAttack())
                        {
                            if (_now > _unpredicted.LastDenySoundTime)
                            {
                                WeaponSound("special2");
                                _unpredicted = _unpredicted with { LastDenySoundTime = _now + 1f };
                            }

                            _viewModelSends.Add(() => _weapon.Sparks?.AttackedUnderWater());
                        }
                    }
                    else if (Jars.Contains(_className) && (UnderWater || AmmoCount(_sent.PrimaryAmmoType) == 0))
                    {
                        // `CTFJar::PrimaryAttack` returns with none left, which the frame did not ask of a script that says
                        // `MeleeWeapon`, and under water: no jar's `CanThrowUnderWater` is true (`tf_weapon_jar.cpp:114-128`,
                        // `tf_weapon_jar.h:77`).
                    }
                    else if (_className is "CTFRaygun" or "CTFDRGPomson" or "CTFParticleCannon" && (_sent.Energy < ShotCost() || _chargeBegan > 0f))
                    {
                        // Their `PrimaryAttack` returns short of a shot's charge (`tf_weapon_raygun.cpp:93-99`), and the Cow Mangler's
                        // with a charged shot under way (`tf_weapon_particle_cannon.cpp:186-196`).
                    }
                    else
                    {
                        // `m_bChargedShot = false`, whether or not it can fire (`tf_weapon_particle_cannon.cpp:194`).
                        if (_weapon.ChargedShot)
                        {
                            _viewModelSends.Add(() => _weapon.ChargedShot = false);
                        }

                        PrimaryAttack();
                    }

                    SpendRevengeCrit();
                    _local.FiringWholeClip |= _autoFires;
                }
            }

            if (_refused)
            {
                return;
            }

            if ((_buttons.Buttons & InReload) != 0 && _sent.NextPrimaryAttack <= _now && UsesClipsForAmmo1() && !_local.InReload)
            {
                Reload();
                _local.FireDuration = 0f;
            }

            // `CanReload()` is false only while a clip is being fired (`:1579-1587`), when `UpdateAutoFire` has taken the reload key off.
            if ((_buttons.Buttons & (InAttack | InAttack2 | InReload)) == 0 && !ReloadOrSwitchWeapons() && !_local.InReload)
            {
                if (_minigun)
                {
                    MinigunWeaponIdle();
                }
                else
                {
                    WeaponIdle();
                }

                if (_className == "CTFSword" && WeaponHook("decapitate_type"))
                {
                    ThirstForHeads();
                }
            }
        }

        /// <summary>
        /// `SetRevengeCrits( n - 1 )` (`tf_player_shared.cpp:14472-14488`) after the attack of a gun that keeps them: the Frontier Justice's
        /// (`tf_weapon_shotgun.cpp:132-146`), the Manmelter's (`tf_weapon_flaregun.cpp:480-494`), and the Diamondback's with any left
        /// (`tf_weapon_revolver.cpp:159-171`), each behind its `CanAttack`. A last one spent asks `TF_COND_CRITBOOSTED` off, which on a
        /// client does nothing: the boost is the condition list's, whose `Add` and `Remove` leave it to the server (`tf_condition.cpp:48-55`,
        /// `:98-111`).
        /// </summary>
        /// <remarks>`m_iRevengeCrits` is received and in no prediction table, so no restore gives one back.</remarks>
        private void SpendRevengeCrit()
        {
            const int Most = 35;

            bool keeps = _className is "CTFShotgun_Revenge" or "CTFFlareGun_Revenge"
                || (_className == "CTFRevolver" && _player.RevengeCrits > 0 && Int(OnWeapon("sapper_kills_collect_crits", 0f)) == 1);
            if (_refused || !keeps || !CanAttack())
            {
                return;
            }

            int left = Math.Clamp(_player.RevengeCrits - 1, 0, Most);
            _viewModelSends.Add(() => _player.RevengeCrits = left);
        }

        /// <summary>
        /// `CTFSword::WeaponIdle` after the base's (`tf_weapon_sword.cpp:472-511`), a sword that takes heads: now and then it speaks to its
        /// holder, sooner after a head and more surely with more of them. The draws are the client's own, which no demo carries, so the
        /// moments are not the recorder's.
        /// </summary>
        /// <remarks>
        /// *Interpolated:* the first roll's wait is `Deploy`'s (`:439-447`), drawn at the first idle after the sword comes out, because the
        /// switch itself is refused.
        /// </remarks>
        private void ThirstForHeads()
        {
            float next = _unpredicted.NextIdleRoll
                ?? _now + (_owner._random.RandomInt(1, 4) == 1 ? 3f : _owner._random.RandomFloat(5f, 30f));
            int heads = _player.Decapitations;
            if (_unpredicted.IdleRollHeads < heads)
            {
                next = Math.Min(next, _now + _owner._random.RandomFloat(3f, 5f));
            }

            if (next < _now)
            {
                if (_owner._random.RandomFloat(0f, 1f) <= TfGameMovement.RemapValClamped(heads, 0f, 10f, 0.25f, 0.9f))
                {
                    WeaponSound(_owner._random.RandomFloat(0f, 1f) <= TfGameMovement.RemapValClamped(heads, 0f, 10f, 0.1f, 0.75f) ? "special2" : "special1");
                }

                next = _now + _owner._random.RandomFloat(30f, 60f);
            }

            _unpredicted = _unpredicted with { NextIdleRoll = next, IdleRollHeads = heads };
        }

        /// <summary>`CTFWeaponBaseGun::PrimaryAttack` (`tf_weaponbase_gun.cpp:74-216`).</summary>
        private void PrimaryAttack()
        {
            if (OnWeapon("ubercharge_ammo", 0f) * 0.01f > 0f && !HasPrimaryAmmo())
            {
                return;
            }

            if ((_sent.Clip1 <= 0 && _sent.Clip1 != -1) || _sent.NextPrimaryAttack > _now || !CanAttack())
            {
                return;
            }

            float delay = OnPlayer("hwn_mult_postfiredelay", ApplyFireDelay(_script.Primary.TimeFireDelay));

            // The health remap needs `HealthFraction`, which the list does not hold.
            if (OnWeapon("mult_postfiredelay_with_reduced_health", 1f) is not 1f && Refuse())
            {
                return;
            }

            delay = Conditions.Has(BlastJumping)
                ? OnWeapon("rocketjump_attackrate_bonus", delay)
                : OnWeapon("mul_nonrocketjump_attackrate", delay);

            // The Widowmaker short of a shot's metal (`:122-130`).
            if (_sent.PrimaryAmmoType == TfWeaponData.AmmoMetal && AmmoPerShot() > AmmoCount(TfWeaponData.AmmoMetal))
            {
                WeaponSound("empty");
                _sent.NextPrimaryAttack = _now + delay;
                return;
            }

            CalcIsAttackCritical();

            // `Event_PlayerFiredWeapon` keeps statistics; `C_TFPlayer::SetAnimation` does nothing (`c_tf_player.cpp:7262-7269`).
            // `CTFMinigun::SendWeaponAnim` lets a fire animation already playing loop on (`tf_weapon_minigun.cpp:961-970`).
            if (!_minigun || _local.Activity != ActVmPrimaryAttack)
            {
                SendWeaponAnim("ACT_VM_PRIMARYATTACK");
            }

            FireProjectile();

            // `ModifyProjectile`, which takes the charge with a projectile or without (`tf_weapon_raygun.cpp:104-118`,
            // `tf_weapon_particle_cannon.cpp:287-308`). The Manmelter's is the base's nothing.
            if (_className is "CTFRaygun" or "CTFDRGPomson" or "CTFParticleCannon")
            {
                _sent.Energy -= ShotCost();
            }

            // "Sniper rifles and such don't actually reload, so we hook reduced reload here."
            if (!UsesClipsForAmmo1())
            {
                float baseDelay = delay;
                delay = OnWeapon("fast_reload", delay);
                SetViewModelsPlaybackRate(delay is 0f ? 0f : baseDelay / delay);
            }

            _sent.NextPrimaryAttack = _now + delay;
            _sent.TimeWeaponIdle = _now + SequenceDuration();
            if (_local.ReloadsSingly)
            {
                _sent.ReloadMode = ReloadStart;
            }

            // `m_flLastPrimaryAttackTime` has no reader here.
            if (!WeaponHook("keep_disguise_on_attack"))
            {
                RemoveDisguise();
            }

            OnAttack();
        }

        /// <summary>`CTFPlayerShared::AddCond` (`tf_player_shared.cpp:1106-1156`), the bit alone: what a condition plays is its caller's.</summary>
        private void AddCond(int condition) => _playerSent.Conditions = Conditions.With(condition, set: true);

        /// <summary>`CTFPlayerShared::RemoveCond` (`:1161-1205`), likewise.</summary>
        private void RemoveCond(int condition) => _playerSent.Conditions = Conditions.With(condition, set: false);

        /// <summary>
        /// `CTFPlayer::RemoveDisguise` (`tf_player_shared.cpp:12898-12905`) over `CTFPlayerShared::RemoveDisguise` (`:8374-8390`). His
        /// own client hears the disguise go the first time it is predicted (`OnRemoveDisguised`, `:7230-7258`); the packet that
        /// confirms it says nothing, as it returns first for a predictable player.
        /// </summary>
        /// <remarks>
        /// *Not ported:* `TeamFortress_SetSpeed` (B1107).
        /// </remarks>
        private void RemoveDisguise()
        {
            bool disguised = Conditions.Has(PlayerConditions.Disguised);
            if (!disguised && !Conditions.Has(PlayerConditions.Disguising))
            {
                return;
            }

            if (_player.DisguiseTeam != _player.Team)
            {
                RemoveCond(PlayerConditions.Teleported);
            }

            RemoveCond(PlayerConditions.Disguised);
            RemoveCond(PlayerConditions.Disguising);
            AddCond(PlayerConditions.DisguiseWearingOff);
            if (disguised)
            {
                _sounds.Add(new OwnSound(_weapon.Index, string.Empty, "Player.Spy_Disguise"));
            }
        }

        /// <summary>
        /// `CTFWeaponBaseGun::SecondaryAttack` (`tf_weaponbase_gun.cpp:234-250`), "semi-auto behaviour", and the overrides of the guns
        /// that reach it: the Soda Popper's hype, the Cleaner's Carbine's minicrits, the Cow Mangler's charge and the Manmelter's vacuum.
        /// </summary>
        private void GunSecondaryAttack()
        {
            const float Full = 100f; // DAMAGE_TO_FILL_MINICRIT_METER, and `CTFSodaPopper::SecondaryAttack`'s own 100

            switch (_className)
            {
                case "CTFSodaPopper":
                    // `tf_weapon_shotgun.cpp:484-494`, and what his client hears as the condition comes (`OnAddSodaPopperHype`,
                    // `tf_player_shared.cpp:7619-7627`). The meter's drain while it lasts (`:14057-14076`) is not run.
                    if (!Conditions.Has(PlayerConditions.SodaPopperHype) && _player.HypeMeter >= Full)
                    {
                        AddCond(PlayerConditions.SodaPopperHype);
                        _sounds.Add(new OwnSound(_weapon.Index, string.Empty, "DisciplineDevice.PowerUp"));
                    }

                    return;
                case "CTFChargedSMG" when _item.MinicritCharge < Full:
                    // `CanPerformSecondaryAttack` (`tf_weapon_smg.cpp:101-104`) says no short of a full meter.
                    return;
                case "CTFParticleCannon":
                    // `tf_weapon_particle_cannon.cpp:195-240`: the whole charge, let go two seconds on.
                    if (Recharges)
                    {
                        Reload();
                    }
                    else if (_sent.NextPrimaryAttack <= _now && _chargeBegan <= 0f && CanAttack())
                    {
                        _chargeBegan = _now;
                        SendWeaponAnim("ACT_PRIMARY_VM_PRIMARYATTACK_3");
                        WeaponSound("special1");
                        AddCond(Aiming);

                        // Neither is a predicted field, and nor is the charge's start, so a command run again finds it charging and raises nothing.
                        _viewModelSends.Add(() =>
                        {
                            _weapon.ChargedShot = true;
                            _weapon.ChargeEffect++;
                        });
                    }

                    return;
                case "CTFFlareGun_Revenge":
                    // `tf_weapon_flaregun.cpp:494-516`: it pulls until he lets go.
                    if (_sent.NextSecondaryAttack <= _now)
                    {
                        if (_chargeBegan is 0f)
                        {
                            _chargeBegan = _now;
                            _viewModelSends.Add(() => _weapon.Held?.Pull(_list, _weapon, on: true));
                        }

                        _sent.NextSecondaryAttack = _now + NextSecondaryAttackDelay;
                    }

                    return;
                default:
                    if (!_local.InAttack2 && DoClassSpecialSkill())
                    {
                        _local.InAttack2 = true;
                        _sent.NextSecondaryAttack = _now + NextSecondaryAttackDelay;
                    }

                    // `CTFChargedSMG::SecondaryAttack` after the base's (`tf_weapon_smg.cpp:155-173`). The meter it empties is the
                    // packet's here, so until the next one a second press adds again what is there already.
                    if (_className == "CTFChargedSMG" && OnWeapon("minicrit_boost_when_charged", 0f) > 0f)
                    {
                        AddCond(PlayerConditions.EnergyBuff);
                    }

                    return;
            }
        }

        /// <summary>
        /// `CTFParticleCannon::FireChargedShot` (`tf_weapon_particle_cannon.cpp:258-285`): no crit roll and no animation, in silence
        /// (`PlayWeaponShootSound`, `:466-476`), and the whole charge gone.
        /// </summary>
        private void FireChargedShot()
        {
            RemoveCond(Aiming);
            FireProjectile();
            _sent.Energy -= MaxEnergy();
            _sent.NextPrimaryAttack = _now + ApplyFireDelay(_script.Primary.TimeFireDelay);
            _sent.TimeWeaponIdle = _now + SequenceDuration();
            _sent.ReloadMode = ReloadStart;
            _chargeBegan = 0f;
        }

        /// <summary>
        /// `CTFGrenadeLauncher::PrimaryAttack` (`tf_weapon_grenadelauncher.cpp:176-215`). `CanCharge` is the Loose Cannon's
        /// with `grenade_launcher_mortar_mode` (`:518-526`, `:559-564`): its press lights the fuse, and once lit only plays
        /// the client's charge effects. The charge sound is the client's too.
        /// </summary>
        private void GrenadePrimaryAttack()
        {
            if ((_sent.Clip1 <= 0 && _sent.Clip1 != -1) || _sent.NextPrimaryAttack > _now)
            {
                return;
            }

            if (!CanAttack())
            {
                ResetDetonateTime();
                return;
            }

            float mortar = _className == "CTFCannon" ? OnWeapon("grenade_launcher_mortar_mode", 0f) : 0f;
            if (mortar <= 0f)
            {
                LaunchPipe();
            }
            else if (_sent.DetonateTime is 0f)
            {
                _sent.DetonateTime = _now + mortar;
                SendWeaponAnim("ACT_VM_PULLBACK");
                Charge(stops: false);
            }
            else
            {
                _viewModelSends.Add(() => _weapon.Held?.LightFuse(_list, _weapon, lit: true));
            }
        }

        /// <summary>`ResetDetonateTime` (`tf_weapon_grenadelauncher.cpp:549-556`).</summary>
        private void ResetDetonateTime()
        {
            _sent.DetonateTime = 0f;
            _viewModelSends.Add(() => _weapon.Held?.LightFuse(_list, _weapon, lit: false));
        }

        /// <summary>
        /// `CTFPipebombLauncher::SecondaryAttack` (`tf_weapon_pipebomblauncher.cpp:428-469`) on the client, where the detonation is
        /// `GAME_DLL` and what is left is its sound: `SPECIAL3`, or `SPECIAL2` once a second when a bomb would not go. It writes no
        /// predicted field, so a shot with attack2 held is still a shot.
        /// </summary>
        /// <remarks>
        /// Every command with attack2 down asks again until the server's count comes back 0, as the engine's does. Another weapon in his
        /// hands asks through <see cref="DoClassSpecialSkill"/>, but the grenade launcher, whose own `SecondaryAttack` is `GAME_DLL`.
        /// </remarks>
        /// <param name="launcher">The sticky launcher, held or not.</param>
        private void StickySecondaryAttack(ClientEntity launcher)
        {
            if (launcher.PipebombCount == 0 || !CanAttack())
            {
                return;
            }

            const int DetonateInView = 1; // TF_DETONATE_MODE_DOT
            bool failed = Int(OnLauncher(launcher, "set_detonate_mode", 0f)) == DetonateInView ? !AnyBombGoesInView(launcher) : AnyBombWouldNotGo(launcher);
            bool held = ReferenceEquals(launcher, _weapon);
            if (!failed)
            {
                _sounds.Add(new OwnSound(launcher.Index, "special3"));
            }
            else if ((held ? _unpredicted : launcher.WeaponUnpredicted).LastDenySoundTime <= _now)
            {
                _sounds.Add(new OwnSound(launcher.Index, "special2"));
                if (held)
                {
                    _unpredicted = _unpredicted with { LastDenySoundTime = _now + 1f };
                }
                else
                {
                    _viewModelSends.Add(() => launcher.WeaponUnpredicted = launcher.WeaponUnpredicted with { LastDenySoundTime = _now + 1f });
                }
            }
        }

        /// <summary>
        /// `CTFPlayer::DoClassSpecialSkill` (`tf_player_shared.cpp:12311-12384`), which acts for three classes. A demoman's is his sticky
        /// launcher's `SecondaryAttack` (`Weapon_OwnsThisID`), and with none a shield's charge, whose conditions are not predicted here
        /// (B947), as a spy's cloak is not. An engineer's asks for a building in reach (<see cref="OwnBuildingInReach"/>).
        /// </summary>
        /// <returns>False when it refused.</returns>
        private bool DoClassSpecialSkill()
        {
            if (Conditions.Has(PlayerConditions.HalloweenKart))
            {
                return true;
            }

            switch (_player.PlayerClass)
            {
                case ClassSpy when !Conditions.Has(PlayerConditions.Taunting):
                    return !Refuse();
                case ClassEngineer when !_player.HasPasstimeBall && OwnBuildingInReach():
                    return !Refuse();
                case ClassDemoman when !_player.HasPasstimeBall:
                    if (StickyLauncher() is { } launcher)
                    {
                        StickySecondaryAttack(launcher);
                        return true;
                    }

                    return !DemoShield() || !Refuse();
                default:
                    return true;
            }
        }

        /// <summary>
        /// Whether `CTFPlayer::TryToPickupBuilding` (`tf_player_shared.cpp:12517-12620`) could find anything: it passes over every
        /// building of his whose origin is farther from his than 150 units, or than 5500 with `building_teleporting_pickup`
        /// (`:12571-12573`). With none left it picks up nothing and sounds nothing, whatever his crosshair is on.
        /// </summary>
        /// <remarks>
        /// One in reach refuses, because whether it is under the crosshair takes a trace against his entities, and the denial it may
        /// sound (`Player.UseDeny`, `:12603-12611`) hangs on the answer.
        /// </remarks>
        private bool OwnBuildingInReach()
        {
            const float Reach = 150f, RescueReach = 5500f; // TF_BUILDING_PICKUP_RANGE, TF_BUILDING_RESCUE_MAX_RANGE, :217-219

            float reach = WeaponHook("building_teleporting_pickup") ? RescueReach : Reach;
            Vector3 feet = new(_player.LocalOrigin.X, _player.LocalOrigin.Y, _player.LocalOrigin.Z);
            return _list.All.Any(entity => entity.Builder == _player.Index
                && Vector3.DistanceSquared(feet, new Vector3(entity.LocalOrigin.X, entity.LocalOrigin.Y, entity.LocalOrigin.Z)) <= reach * reach);
        }

        /// <summary>
        /// `HasDemoShieldEquipped()` (`tf_player_shared.cpp:626-639`, `:6117-6120`), under which `CanPerformSecondaryAttack` is true whatever
        /// the time (`tf_weaponbase.cpp:5851-5860`). *Interpolated:* the shield is found by what it is parented to, not by `m_hMyWearables`.
        /// </summary>
        private bool DemoShield() => _player.PlayerClass == ClassDemoman && Shield() is not null;

        private ClientEntity? Shield() =>
            _list.All.FirstOrDefault(entity => entity.ClassName == "CTFWearableDemoShield" && ReferenceEquals(entity.MoveParent, _player));

        /// <summary>`Weapon_OwnsThisID( TF_WEAPON_PIPEBOMBLAUNCHER )`.</summary>
        private ClientEntity? StickyLauncher() =>
            _list.All.FirstOrDefault(entity => entity.WeaponOwner == _player.Index && entity.Item?.ClassName == "CTFPipebombLauncher");

        private float OnLauncher(ClientEntity launcher, string attributeClass, float value) =>
            launcher.Item is { } item ? _owner.OnItem(_player, item, attributeClass, value) : value;

        /// <summary>The launcher's `m_Pipebombs`: every bomb naming it, but those gone off, which are `EF_NODRAW`.</summary>
        private IEnumerable<(ClientEntity Bomb, float Age)> Bombs(ClientEntity launcher) =>
            from entity in _list.All
            where entity.Launcher == launcher.Index && entity.ProjectileSpawnTime is not null && (entity.Effects & ClientEntity.NoDrawEffect) == 0
            select (entity, _now - entity.ProjectileSpawnTime!.Value);

        /// <summary>`DetonateRemotePipebombs( false )` (`:523-580`): whether one is younger than `GetLiveTime()`.</summary>
        private bool AnyBombWouldNotGo(ClientEntity launcher)
        {
            float live = LiveTime(launcher);
            return Bombs(launcher).Any(bomb => bomb.Age < live);
        }

        /// <summary>
        /// `ModifyPipebombsInView( TF_PIPEBOMB_DETONATE )` (`:585-655`), the Scottish Resistance's: an armed bomb under the crosshair, or
        /// within its damage radius of his feet.
        /// </summary>
        /// <remarks>
        /// The client also calls the bomb's `Detonate()` (`:624`), which does nothing there: `Explode` has no body
        /// (`basegrenade_shared.cpp:112-114`) and `UTIL_ScreenShake` is empty (`cdll_util.cpp:337-340`).
        /// </remarks>
        private bool AnyBombGoesInView(ClientEntity launcher)
        {
            const float UnderCrosshair = 0.975f;

            // `CTFWeaponBaseGrenadeProj::GetDamageRadius` (`tf_weaponbase_grenadeproj.cpp:137-142`) over `TF_ROCKET_RADIUS`.
            float radius = OnLauncher(launcher, "mult_explosion_radius", 146f);
            float live = LiveTime(launcher);
            (float x, float y, float z) = AngleVectors.Forward(ViewAngles.X, ViewAngles.Y);
            Vector3 forward = new(x, y, z);
            Vector3 feet = new(_player.LocalOrigin.X, _player.LocalOrigin.Y, _player.LocalOrigin.Z);
            return Bombs(launcher).Any(bomb =>
            {
                Vector3 at = new(bomb.Bomb.LocalOrigin.X, bomb.Bomb.LocalOrigin.Y, bomb.Bomb.LocalOrigin.Z);
                return bomb.Age > live &&
                    (Vector3.Dot(Vector3.Normalize(at - Eye), forward) > UnderCrosshair || Vector3.Distance(feet, at) < radius);
            });
        }

        /// <summary>
        /// `CTFGrenadePipebombProjectile::GetLiveTime` (`tf_weapon_grenade_pipebomb.cpp:1186-1210`): `tf_grenadelauncher_livetime`, 0.8,
        /// through `sticky_arm_time`, and in powerup mode half it for haste and three quarters for a king or his buffed.
        /// </summary>
        private float LiveTime(ClientEntity launcher)
        {
            const int RuneHaste = 91, RuneKing = 109, KingBuffed = 113;

            float live = OnLauncher(launcher, "sticky_arm_time", 0.8f);
            if (!_list.GameRules.PowerupMode)
            {
                return live;
            }

            if (Conditions.Has(RuneHaste))
            {
                return live * 0.5f;
            }

            return Conditions.Has(RuneKing) || Conditions.Has(KingBuffed) ? live * 0.75f : live;
        }

        /// <summary>
        /// `CTFGrenadeLauncher::ItemPostFrame` after the base frame (`:220-243`): a lit fuse launches on attack's release
        /// with a pipe loaded, and past its time `Misfire`s (`:248-253`), whose base rolls the crit
        /// (`tf_weaponbase.cpp:1470-1473`) before launching. Unlit, as every launcher but a charging cannon is, it does nothing.
        /// </summary>
        private void GrenadePostFrame()
        {
            if (_sent.DetonateTime <= 0f)
            {
                return;
            }

            if (_sent.DetonateTime <= _now)
            {
                CalcIsAttackCritical();
                LaunchPipe();
            }
            else if (_sent.Clip1 > 0 && (_buttons.Buttons & InAttack) == 0)
            {
                LaunchPipe();
            }
        }

        /// <summary>
        /// `CTFGrenadeLauncher::LaunchGrenade` (`:381-431`) and `PostFire` (`:347-376`), which puts the fuse out (`ResetDetonateTime`,
        /// `:549-556`). `SetAnimation`, `DoAnimationEvent` and the statistics change nothing here.
        /// </summary>
        /// <remarks>
        /// `SendWeaponAnim`'s override also sets `m_iGoalTube` and `m_flBarrelRotateBeginTime` (`:320-327`); only the
        /// client's entity draws the chamber from them, so nothing here reads a predicted copy.
        /// </remarks>
        private void LaunchPipe()
        {
            CalcIsAttackCritical();

            // "If we're already playing the fire anim, let it continue. It loops." `GetActivity()` is the translated
            // `m_Activity`, against the untranslated activity.
            if (_local.Activity != ActVmPrimaryAttack)
            {
                SendWeaponAnim("ACT_VM_PRIMARYATTACK");
            }

            FireProjectile();

            _sent.NextPrimaryAttack = _now + ApplyFireDelay(_script.Primary.TimeFireDelay);
            _sent.TimeWeaponIdle = _now + SequenceDuration();
            if (_local.ReloadsSingly)
            {
                _sent.ReloadMode = ReloadStart;
            }

            ResetDetonateTime();
            Charge(stops: true);
            UpgradedShootSound();
        }

        /// <summary>
        /// `CTFPipebombLauncher::PrimaryAttack` (`tf_weapon_pipebomblauncher.cpp:185-232`). `m_iWeaponMode` is the primary
        /// already, as this port runs no other mode; the charge sound is the client's effect. The client's
        /// `TF_DETONATE_MODE_DOT` think highlights the bombs in view (`:224-230`, `:238-248`), on bombs the list does not hold.
        /// </summary>
        private void StickyPrimaryAttack()
        {
            if ((_sent.Clip1 <= 0 && _sent.Clip1 != -1) || _sent.NextPrimaryAttack > _now)
            {
                return;
            }

            if (!CanAttack())
            {
                _sent.ChargeBeginTime = 0f;
                return;
            }

            if (_sent.ChargeBeginTime <= 0f)
            {
                _sent.ChargeBeginTime = _now;
                SendWeaponAnim("ACT_VM_PULLBACK");
                Charge(stops: false);
            }
            else if (_now - _sent.ChargeBeginTime >= ChargeMaxTime())
            {
                LaunchGrenade();
            }
        }

        /// <summary>
        /// `CTFPipebombLauncher::ItemPostFrame` after the base (`:156-180`): a released charge launches, and a held one at its
        /// maximum, `m_bNoAutoRelease` being the bow's.
        /// </summary>
        /// <remarks>
        /// `CTFPipebombLauncher::WeaponIdle` (`:251-273`) launches a release first, on the same condition: it runs only with
        /// no attack held. Launching here instead leaves the same state, since the launch writes over all the base idle
        /// writes and `ReloadSinglyPostFrame` between them waits for the idle time or meets the charge's refused
        /// `Reload`. `m_bWantsToShoot` is set and cleared in that one call, so no command begins with it set.
        /// </remarks>
        private void StickyPostFrame()
        {
            if (_sent.ChargeBeginTime <= 0f)
            {
                return;
            }

            if ((_sent.Clip1 > 0 && (_buttons.Buttons & InAttack) == 0 && (_buttons.ButtonReleased & InAttack) != 0)
                || _now - _sent.ChargeBeginTime >= ChargeMaxTime())
            {
                LaunchGrenade();
            }
        }

        /// <summary>`GetChargeMaxTime` (`tf_weapon_pipebomblauncher.h:75`): `TF_PIPEBOMB_MAX_CHARGE_TIME`, 4.</summary>
        private float ChargeMaxTime() => OnWeapon("stickybomb_charge_rate", 4f);

        /// <summary>
        /// `CTFPipebombLauncher::LaunchGrenade` (`:278-351`). The client's `FirePipeBomb` returns no projectile, so the charge
        /// time is not given to one; `m_flLastDenySoundTime` is read only by the refused detonation, and the statistics,
        /// sounds and player animation change nothing here.
        /// </summary>
        private void LaunchGrenade()
        {
            CalcIsAttackCritical();
            SendWeaponAnim("ACT_VM_PRIMARYATTACK");
            FireProjectile();
            _sent.NextPrimaryAttack = _now + ApplyFireDelay(_script.Primary.TimeFireDelay);
            _sent.TimeWeaponIdle = _now + SequenceDuration();
            if (_local.ReloadsSingly)
            {
                _sent.ReloadMode = ReloadStart;
            }

            _sent.ChargeBeginTime = 0f;
            _unpredicted = _unpredicted with { LastDenySoundTime = _now };
            Charge(stops: true);
            UpgradedShootSound();
        }

        /// <summary>
        /// `CTFMinigun::SharedAttack` (`tf_weapon_minigun.cpp:226-469`), whose `m_iWeaponMode` is attack's over attack2's;
        /// one of them is always held here. `m_bRageDraining` is kept for the sounds, even by a frame refused later. `m_flStartedFiringAt` and
        /// `m_flStartedWindUpAt` are read by the shot's spread and damage alone, and `m_bCritShot` by the muzzle effect
        /// (`:1413`); none is held. The ring of fire and the ammo drain were refused before the frame ran.
        /// </summary>
        /// <remarks>The timers add a double to curtime and store a float, as `gpGlobals->curtime + 0.1` does.</remarks>
        private void SharedAttack()
        {
            if (!CanAttack())
            {
                MinigunWeaponIdle();
                return;
            }

            _weapon.FiresOnRage = _player.RageDraining;

            bool secondaryMode = (_buttons.Buttons & InAttack) == 0;
            switch (_sent.WeaponState)
            {
                case MinigunStarting:
                    // A host that began after the wind-up has not seen it: it set the attack its spin-up after its own curtime
                    // (`:259-275`), which is sent.
                    _unpredicted = _unpredicted with
                    {
                        StartedFiringAt = null,
                        StartedWindUpAt = _unpredicted.StartedWindUpAt ?? (_sent.NextPrimaryAttack - OnWeapon("mult_minigun_spinup_time", MinigunSpinUpTime)),
                    };
                    if (_sent.NextPrimaryAttack <= _now)
                    {
                        _sent.WeaponState = secondaryMode ? MinigunSpinning : MinigunFiring;
                        _sent.NextSecondaryAttack = _sent.NextPrimaryAttack = _sent.TimeWeaponIdle = (float)(_now + 0.1);
                    }

                    break;
                case MinigunFiring:
                    if (secondaryMode)
                    {
                        _sent.WeaponState = MinigunSpinning;
                        _sent.NextSecondaryAttack = _sent.NextPrimaryAttack = _sent.TimeWeaponIdle = (float)(_now + 0.1);
                    }
                    else if (AmmoCount(_sent.PrimaryAmmoType) <= 0)
                    {
                        _sent.WeaponState = MinigunDryFire;
                    }
                    else
                    {
                        _unpredicted = _unpredicted with { StartedFiringAt = _unpredicted.StartedFiringAt ?? _now };
                        PrimaryAttack();
                        if (_refused)
                        {
                            return;
                        }

                        CalcIsAttackCritical();
                        _sent.TimeWeaponIdle = (float)(_now + 0.2);
                    }

                    break;
                case MinigunDryFire:
                    _unpredicted = _unpredicted with { StartedFiringAt = null, StartedWindUpAt = null };
                    if (AmmoCount(_sent.PrimaryAmmoType) > 0)
                    {
                        _sent.WeaponState = MinigunFiring;
                    }
                    else if (secondaryMode)
                    {
                        _sent.WeaponState = MinigunSpinning;
                    }

                    SendWeaponAnim("ACT_VM_SECONDARYATTACK");
                    break;
                case MinigunSpinning:
                    _unpredicted = _unpredicted with { StartedFiringAt = null };
                    if (!secondaryMode)
                    {
                        _sent.WeaponState = AmmoCount(_sent.PrimaryAmmoType) > 0 ? MinigunFiring : MinigunDryFire;
                    }

                    SendWeaponAnim("ACT_VM_SECONDARYATTACK");
                    break;
                default:
                    // `AC_STATE_IDLE` and any other value wind up (`:255-277`).
                    WindUp();
                    float spinUp = OnWeapon("mult_minigun_spinup_time", MinigunSpinUpTime);
                    SetViewModelsPlaybackRate(MinigunSpinUpTime / Math.Max(spinUp, 0.00001f));
                    _sent.NextPrimaryAttack = _sent.NextSecondaryAttack = _sent.TimeWeaponIdle = _now + spinUp;
                    _unpredicted = _unpredicted with { StartedFiringAt = null };
                    break;
            }
        }

        /// <summary>
        /// `CTFMinigun::WindUp` (`:749-782`): the pre-fire animation, whose activity turns the barrel, the state, `TF_COND_AIMING` and
        /// the wind-up's sound. *Not ported:* `TeamFortress_SetSpeed` (<see cref="RemoveDisguise"/>).
        /// </summary>
        private void WindUp()
        {
            SendWeaponAnim("ACT_MP_ATTACK_STAND_PREFIRE");
            _sent.WeaponState = MinigunStarting;
            AddCond(Aiming);
            _viewModelSends.Add(() => _list.WindBarrel(_weapon, MinigunBarrel.FullSpinVelocity, stopsFiring: false));
            _unpredicted = _unpredicted with { StartedWindUpAt = _unpredicted.StartedWindUpAt ?? _now };
        }

        /// <summary>
        /// `CTFMinigun::WindDown` (`:848-894`): the post-fire animation, idle, no more aim, and the barrel left to stop. Its
        /// `localplayer_winddown` event is an achievement's.
        /// </summary>
        private void WindDown()
        {
            SendWeaponAnim("ACT_MP_ATTACK_STAND_POSTFIRE");
            bool fired = _sent.WeaponState == MinigunBarrel.Firing;
            _sent.WeaponState = MinigunIdle;
            RemoveCond(Aiming);
            _sent.TimeWeaponIdle = _now + 2f;

            // Once the state is on the entity, which its sounds read.
            _viewModelSends.Add(() => _list.WindBarrel(_weapon, 0f, stopsFiring: fired));
            _unpredicted = _unpredicted with { StartedWindUpAt = null };
        }

        /// <summary>
        /// `CTFMinigun::WeaponIdle` (`tf_weapon_minigun.cpp:899-920`): "always wind down if we've hit here".
        /// </summary>
        private void MinigunWeaponIdle()
        {
            if (_now < _sent.TimeWeaponIdle)
            {
                return;
            }

            if (_sent.WeaponState != MinigunIdle)
            {
                WindDown();
                return;
            }

            WeaponIdle();
            _sent.TimeWeaponIdle = _now + 12.5f;
        }

        /// <summary>
        /// `CTFFlameThrower::ItemPostFrame` (`tf_weapon_flamethrower.cpp:536-657`), which calls no base. The effects think,
        /// `DoAnimationEvent`, the flame manager and the sounds are the flame drawn. The spin-up was refused before the frame.
        /// </summary>
        /// <remarks>
        /// A frame that starts with the flame lit and fires no airblast refuses, so the post-fire branch (`:604-611`), which needs a lit flame, is
        /// never reached. `m_flMinPrimaryAttackBurstTime` forces fire for a fifth of a second from the lighting (`:591-593`, `:757-760`), and an
        /// airblast in it leaves it set: until it is over the frame tries the flame and neither reloads nor idles (`:630`). The lighting frame
        /// refuses at its wall trace, so it is marked there; going idle clears it (`:1083`), and a frame that starts idle has none.
        /// </remarks>
        private void FlamePostFrame()
        {
            if (_sent.Lowered)
            {
                return;
            }

            bool lit = _sent.WeaponState is FlameStartFiring or FlameFiring;

            if (_sent.WeaponState == FlameIdle)
            {
                _unpredicted = _unpredicted with { MinBurstUntil = null };
            }

            // `m_bFiredSecondary` is false at every frame's start, so it is this frame's alone.
            int ammo = AmmoCount(_sent.PrimaryAmmoType);
            bool firedSecondary = (_buttons.Buttons & InAttack2) != 0 && FlameSecondaryAttack();
            if (_refused)
            {
                return;
            }

            // An airblast puts out a flame held and passes over what is left of the frame (`:595`); any other lit frame is the flame's.
            if (lit && !firedSecondary)
            {
                Refuse();
                return;
            }

            // "Fixes an exploit where the airblast effect repeats while +attack is active".
            if (_unpredicted.FiredBothAttacks)
            {
                if ((_buttons.Buttons & InAttack) != 0 && (_buttons.Buttons & InAttack2) == 0)
                {
                    _buttons.Buttons &= ~InAttack;
                }

                _unpredicted = _unpredicted with { FiredBothAttacks = false };
            }

            if ((_buttons.Buttons & InAttack) != 0 && (_buttons.Buttons & InAttack2) != 0)
            {
                _unpredicted = _unpredicted with { FiredBothAttacks = true };
            }

            bool forced = _now < _unpredicted.MinBurstUntil;

            if (!firedSecondary && ((_buttons.Buttons & InAttack) != 0 || forced) && ammo > 0)
            {
                FlamePrimaryAttack();
                if (_refused)
                {
                    return;
                }
            }

            if ((_buttons.Buttons & (InAttack | InReload | InAttack2)) == 0 && !firedSecondary && !forced
                && !ReloadOrSwitchWeapons() && !_local.InReload && _unpredicted.SecondaryAnimTime < _now)
            {
                // `CTFFlameThrower::WeaponIdle` (`:480-485`).
                WeaponIdle();
                SetFlameState(FlameIdle);
            }

            if (!_refused && WeaponHook("set_charged_airblast") && _sent.ChargeBeginTime > 0f && (_buttons.Buttons & InAttack2) == 0)
            {
                FireAirBlast(AirblastCost());
            }
        }

        /// <summary>
        /// `CTFFlameThrower::PrimaryAttack` (`:662-945`) up to its wall trace from the eye to the muzzle (`:723-741`), against
        /// the world and its entities, which this machine does not run: a due flame refuses, its burst's end (`:757-760`) kept past the refusal.
        /// </summary>
        private void FlamePrimaryAttack()
        {
            if (_sent.NextPrimaryAttack > _now)
            {
                return;
            }

            if (!CanAttack())
            {
                SetFlameState(FlameIdle);
                return;
            }

            if (_sent.WeaponState == FlameIdle)
            {
                _weapon.WeaponUnpredicted = _weapon.WeaponUnpredicted with { MinBurstUntil = _now + 0.2f };
            }

            Refuse();
        }

        /// <summary>
        /// `CTFFlameThrower::SecondaryAttack` (`:1152-1224`). `UseRage` (`:1120-1147`) asks `IsAllowedToTaunt`, so
        /// `set_buff_type` refuses; the charge's start and its sound are the server's (`:1214-1223`).
        /// </summary>
        /// <returns>`m_bFiredSecondary`: a charge held or an airblast fired.</returns>
        private bool FlameSecondaryAttack()
        {
            if (_sent.ChargeBeginTime > 0f)
            {
                return true;
            }

            if (_sent.NextSecondaryAttack > _now || _player.WaterLevel == WaterLevelEyes)
            {
                return false;
            }

            if (!CanAttack())
            {
                SetFlameState(FlameIdle);
                return false;
            }

            int ammo = AmmoCount(_sent.PrimaryAmmoType);
            bool charged = WeaponHook("set_charged_airblast");
            int cost = AirblastCost();
            if (Int(OnWeapon("set_buff_type", 0f)) != 0)
            {
                return !Refuse();
            }

            if (ammo < cost)
            {
                return false;
            }

            // `CanAirBlast` (`:353-363`).
            if (!charged && !WeaponHook("airblast_disabled"))
            {
                FireAirBlast(cost);
                return true;
            }

            SetFlameState(FlameSecondary);
            return false;
        }

        /// <summary>`tf_flamethrower_burstammo` (20, `:70`) times `mult_airblast_cost`, truncated.</summary>
        private int AirblastCost() =>
            (int)((_list.ConVars?.GetInt("tf_flamethrower_burstammo") ?? 20) * OnWeapon("mult_airblast_cost", 1f));

        /// <summary>
        /// `CTFFlameThrower::FireAirBlast` (`:965-1049`) on the client. The deflection, the dash and the charge's reset are
        /// the server's; `StartFlame` and `DoAnimationEvent` are the blast drawn. Its `m_bFiredSecondary` is the caller's.
        /// </summary>
        private void FireAirBlast(int cost)
        {
            SetFlameState(FlameSecondary);
            SendWeaponAnim("ACT_VM_SECONDARYATTACK");
            _unpredicted = _unpredicted with { SecondaryAnimTime = _now + SequenceDuration() };
            _sounds.Add(new OwnSound(_weapon.Index, "double_shot") { FromWeapon = true });

            float refire = OnWeapon("mult_airblast_refire_time", 1f);
            if (refire <= 0f)
            {
                refire = 1f;
            }

            float primaryRefire = OnWeapon("mult_airblast_primary_refire_time", 1f);
            if (primaryRefire <= 0f)
            {
                primaryRefire = 1f;
            }

            if (TfAmmo.CarryingRuneType(Conditions) == TfAmmo.RuneHaste)
            {
                refire *= 0.5f;
            }

            _sent.NextSecondaryAttack = _now + (0.75f * refire);
            _sent.NextPrimaryAttack = _now + (refire * primaryRefire);
            RemoveAmmo(cost, _sent.PrimaryAmmoType);
        }

        /// <summary>
        /// `CTFFlameThrower::SetWeaponState` (`:1065-1115`). `firing_forward_pull` removes `TF_COND_SPEED_BOOST` as the state
        /// goes idle, a condition this port does not predict, so it refuses; the lit states are never set here.
        /// </summary>
        private void SetFlameState(int state)
        {
            if (_sent.WeaponState == state)
            {
                return;
            }

            if (state == FlameIdle && OnWeapon("firing_forward_pull", 0f) is not 0f)
            {
                Refuse();
                return;
            }

            _sent.WeaponState = state;
        }

        /// <summary>
        /// `CTFCompoundBow::ItemPostFrame` (`tf_weapon_compound_bow.cpp:435-477`) over `CTFPipebombLauncher`'s
        /// (`tf_weapon_pipebomblauncher.cpp:156-180`), whose release launches; `m_bNoAutoRelease` keeps a held arrow
        /// from releasing itself (`:85-95`).
        /// </summary>
        /// <remarks>
        /// **Two of its idles never come on the client** (`:462-471`): each waits for `IsViewModelSequenceFinished`, and nothing sets a
        /// client view model's `m_bSequenceFinished`. Only `FrameAdvance` and `StudioFrameAdvance` do (`c_baseanimating.cpp:5371`, `:5543`),
        /// called for client-side animation and for the player himself.
        /// </remarks>
        private void BowPostFrame()
        {
            if (!CanAttack())
            {
                BowLower();
            }

            // `SwitchToNextBestWeapon` once the last arrow is gone.
            if (_sent.ReloadedThroughAnimEvent && _sent.Clip1 <= 0 && AmmoCount(_sent.PrimaryAmmoType) <= 0)
            {
                Refuse();
                return;
            }

            ItemPostFrame();
            if (_refused)
            {
                return;
            }

            // The release the base's idle did not reach (`CTFPipebombLauncher::ItemPostFrame`).
            if (BowReleased())
            {
                BowLaunch();
            }

            // "Both buttons released. The player can draw the bow again."
            if ((_buttons.Buttons & (InAttack | InAttack2)) == 0)
            {
                _sent.NoFire = false;
            }

            if (_sent.NoFire)
            {
                WeaponIdle();
            }
        }

        /// <summary>A nocked arrow let go of in this command.</summary>
        private bool BowReleased() =>
            _sent.ChargeBeginTime > 0f && _sent.Clip1 > 0 && (_buttons.Buttons & InAttack) == 0 && (_buttons.ButtonReleased & InAttack) != 0;

        /// <summary>
        /// `CTFCompoundBow::PrimaryAttack` (`:179-264`). A held arrow changes nothing, its maximum being commented out.
        /// </summary>
        private void BowPrimaryAttack()
        {
            if ((_sent.Clip1 <= 0 && _sent.Clip1 != -1) || _sent.NextPrimaryAttack > _now || _sent.NoFire)
            {
                return;
            }

            if (!CanAttack())
            {
                _sent.ChargeBeginTime = 0f;
                return;
            }

            if (_sent.ChargeBeginTime > 0f)
            {
                return;
            }

            // The nock: the draw plays, and sounds to him alone, faster by the fire rate. *Not carried:* the sound's pitch, which rises
            // with the same rate (`:232-247`).
            _sent.ChargeBeginTime = _now;
            SendWeaponAnim("ACT_VM_PULLBACK");
            float rate = BowRefire(ApplyFireDelay(1f));
            SetViewModelsPlaybackRate(rate > 0f ? 1f / rate : rate);
            _sounds.Add(new OwnSound(_weapon.Index, string.Empty, "Weapon_CompoundBow.SinglePull"));
            AddCond(Aiming);
        }

        /// <summary>`LaunchGrenade` (`:105-174`): the arrow is the server's, and the fire animation draws the next one.</summary>
        private void BowLaunch()
        {
            CalcIsAttackCritical();
            SendWeaponAnim("ACT_VM_PRIMARYATTACK");
            FireProjectile();

            float delay = BowRefire(ApplyFireDelay(_script.Primary.TimeFireDelay));
            float rate = _script.Primary.TimeFireDelay / delay;
            SetViewModelsPlaybackRate(rate);
            _sent.NextPrimaryAttack = _now + delay;
            _unpredicted = _unpredicted with { LastDenySoundTime = _now };
            _sent.TimeWeaponIdle = _sent.NextPrimaryAttack + (0.5f * rate);
            RemoveCond(Aiming);
            _sent.ChargeBeginTime = 0f;
            _viewModelSends.Add(() => _weapon.ArrowAlight = false);
            _sent.ReloadedThroughAnimEvent = false;
        }

        /// <summary>`LowerBow` (`:338-358`): nothing with no arrow nocked.</summary>
        private void BowLower()
        {
            if (BowCharge() is 0f)
            {
                return;
            }

            _sent.ChargeBeginTime = 0f;
            RemoveCond(Aiming);
            _sent.NextPrimaryAttack = _now + 1f;
            _sent.NoFire = true;
            SendWeaponAnim("ACT_ITEM2_VM_DRYFIRE");
        }

        /// <summary>`ApplyRefireSpeedModifications` (`:508-527`).</summary>
        private float BowRefire(float delay) =>
            TfAmmo.BowRefire(OnWeapon("fast_reload", delay), OnPlayer("ability_master_sniper", 0f), Conditions);

        /// <summary>
        /// `CTFCompoundBow::SendWeaponAnim`'s activity (`:390-430`): a draw is its own, and an idle with an arrow drawn is the drawn hand's,
        /// tiring after `TF_ARROW_MAX_CHARGE_TIME`.
        /// </summary>
        private string BowActivity(string activity)
        {
            const float Tired = 5f; // TF_ARROW_MAX_CHARGE_TIME

            if (activity == "ACT_VM_PULLBACK")
            {
                return "ACT_ITEM2_VM_CHARGE";
            }

            if (activity != "ACT_VM_IDLE" || BowCharge() is not > 0f)
            {
                return activity;
            }

            if (_now - _sent.ChargeBeginTime < Tired)
            {
                return "ACT_ITEM2_VM_IDLE_2";
            }

            return _local.Activity == ActItem2VmIdle3 || _local.Activity == ActItem2VmChargeIdle3 ? "ACT_ITEM2_VM_IDLE_3" : "ACT_ITEM2_VM_CHARGE_IDLE_3";
        }

        /// <summary>`GetCurrentCharge` (`:281-287`).</summary>
        private float BowCharge() => _sent.ChargeBeginTime is 0f ? 0f : Math.Min(_now - _sent.ChargeBeginTime, 1f);

        /// <summary>
        /// `CWeaponMedigun::ItemPostFrame` (`tf_weapon_medigun.cpp:1531-1631`), which calls no base. `PrimaryAttack`
        /// (`:1752-1802`) finds its patient by `FindAndHealTargets`' traces, which this machine does not run, so every heal
        /// refuses; the heal sounds are effects. The shield (`CreateMedigunShield`) and `CycleResistType` are the server's,
        /// so `m_bAttack3Down` and `m_bReloadDown` change nothing here, and `m_bAttack2Down` is read only by the
        /// Vaccinator's drain.
        /// </summary>
        private void MedigunPostFrame()
        {
            if (!CanAttack())
            {
                RemoveHealingTarget();
                return;
            }

            _sent.Attacking = false;
            bool attack = (_buttons.Buttons & InAttack) != 0;
            if (_owner.MedigunAutoHeal())
            {
                if (!attack)
                {
                    _local.CanChangeTarget = true;
                }
                else if (_local.CanChangeTarget)
                {
                    // "can't change again until we release the attack button".
                    RemoveHealingTarget();
                    _local.CanChangeTarget = false;
                }

                if (_sent.Healing && (_sent.State != WeaponIsActive || Conditions.Has(PlayerConditions.Taunting)))
                {
                    RemoveHealingTarget();
                }
                else if (_sent.Healing || attack)
                {
                    Refuse();
                    return;
                }
            }
            else if (attack)
            {
                Refuse();
                return;
            }
            else if (_sent.Healing)
            {
                // "Detach from the player if they release the attack button."
                RemoveHealingTarget();
            }

            if ((_buttons.Buttons & InAttack2) != 0)
            {
                MedigunSecondaryAttack();
                if (_refused)
                {
                    return;
                }
            }

            // `CWeaponMedigun::WeaponIdle` (`:2017-2030`). Its welding loop needs `m_bHealing`, which only a refused heal
            // leaves set, so the base's idle is all that is reached.
            if (_now > _sent.TimeWeaponIdle)
            {
                WeaponIdle();
            }
        }

        /// <summary>
        /// `CWeaponMedigun::RemoveHealingTarget` (`:1655-1746`) on the client. `DoAnimationEvent` is the player drawn.
        /// </summary>
        /// <remarks>
        /// ponytail: a released charge's `m_DetachedTargets` (`:1663-1680`) and `m_hLastHealingTarget` (`:1726`) are not held:
        /// the list's one reader is `DrainCharge`, and the handle's are the server's. Porting `DrainCharge` needs the list.
        /// </remarks>
        private void RemoveHealingTarget()
        {
            _sent.HealingTarget = null;
            if (_sent.Healing)
            {
                SendWeaponAnim("ACT_MP_ATTACK_STAND_POSTFIRE");
            }

            _sent.Healing = false;
        }

        /// <summary>
        /// `CWeaponMedigun::SecondaryAttack` (`:1807-1877`), behind the frame's `CanAttack`. A denied übercharge flashes and
        /// sounds alone; a release adds conditions, through `CanRecieveMedigunChargeEffect` or after it, so it refuses.
        /// </summary>
        private void MedigunSecondaryAttack()
        {
            bool resist = Int(OnWeapon("set_weapon_mode", 0f)) == MedigunResist;
            if (resist)
            {
                // `GetResistType` (`:906-915`) of `GetChargeType` (`:818-833`), as C++'s `%` truncates.
                int uber = UberBulletResist + ((Int(OnWeapon("set_charge_type", 0f)) + _weapon.MedigunResistType - ChargeBulletResist) % NumResists);
                if (Conditions.Has(uber)
                    && (_sent.HealingTarget is not { } target || _list.Get(target) is not { IsPlayer: true } patient || patient.Conditions.Has(uber)))
                {
                    return;
                }
            }

            // `GetMinChargeAmount` (`:803-813`): the whole bar, or the Vaccinator's chunk.
            float needed = resist ? 1f / (_list.ConVars?.GetInt("weapon_medigun_resist_num_chunks") ?? 4) : 1f;
            if (_sent.ChargeLevel < needed || _sent.ChargeRelease)
            {
                return;
            }

            Refuse();
        }

        /// <summary>
        /// `CTFWeaponFlameBall::ItemPostFrame` (`tf_weapon_dragons_fury.cpp:245-278`), which calls no base, so it never asks
        /// `m_bLowered` or `m_bInReload`. The secondary when it can attack and the attack when due each need full pressure,
        /// `m_flItemChargeMeter`, which is not held here; at full pressure they airblast and launch the server's fireball. So
        /// each refuses, whatever the pressure. Anything else idles, `CTFFlameThrower::WeaponIdle` (`:480-485`).
        /// </summary>
        private void FlameBallPostFrame()
        {
            if (((_buttons.Buttons & InAttack2) != 0 && CanAttack()) || ((_buttons.Buttons & InAttack) != 0 && _sent.NextPrimaryAttack <= _now))
            {
                Refuse();
                return;
            }

            if (!ReloadOrSwitchWeapons())
            {
                WeaponIdle();
                SetFlameState(FlameIdle);
            }
        }

        /// <summary>
        /// `CTFRocketPack::ItemPostFrame` (`tf_weapon_rocketpack.cpp`), which calls no base. A transition writes
        /// `m_flLaunchTime` and ends in `ResetTransition`; a waiting launch is `PreLaunch` or a cancel that removes
        /// `TF_COND_PARACHUTE_ACTIVE`; a due one is `Launch`; a press is `InitiateLaunch`, whose `CanFire` reads
        /// `m_flRefireTime`, client-local and not held, and the rocket pack meter. Each refuses. Anything else is
        /// `WeaponIdle`. The buttons it clears are restored after the frame.
        /// </summary>
        private void RocketPackPostFrame()
        {
            if (_sent.ToggleEndTime >= 0f || _sent.InitLaunchTime > 0f || (_sent.LaunchTime > 0f && _sent.LaunchTime <= _now)
                || (_buttons.ButtonPressed & (InAttack | InAttack2)) != 0)
            {
                Refuse();
                return;
            }

            WeaponIdle();
        }

        /// <summary>
        /// `CTFSniperRifleClassic::ItemPostFrame` (`tf_weapon_sniperrifle.cpp:1870-1965`), which calls no base: its own zooms
        /// (`:1824-1856`), a charge that builds while the attack is held, and on its release a shot from the ground or a denial from the
        /// air. Its taunt branches are behind `CanAttack`, which a taunt fails. The full-charge bell and the beam of its laser are not
        /// made here.
        /// </summary>
        private void ClassicPostFrame()
        {
            if (_sent.Lowered)
            {
                return;
            }

            if (!CanAttack())
            {
                if (Conditions.Has(Zoomed))
                {
                    ToggleZoom();
                }

                ClassicReset();
                return;
            }

            if ((_buttons.Buttons & InAttack2) != 0 && _sent.NextSecondaryAttack <= _now)
            {
                ToggleZoom();
                _sent.NextSecondaryAttack = _now + ZoomTime;
            }

            if ((_buttons.Buttons & InAttack) != 0 && _sent.NextPrimaryAttack <= _now)
            {
                AddCond(Aiming);
                _sent.Charging = true;
                _sent.ChargedDamage = Math.Min(_sent.ChargedDamage + (_frameTime * SniperChargeRate()), ChargedDamageMax);
                RingBell();
            }
            else if (_sent.Charging)
            {
                if (_player.GroundEntity is not null)
                {
                    SniperFire();
                }
                else
                {
                    _sounds.Add(new OwnSound(_weapon.Index, string.Empty, "Player.DenyWeaponSelection"));
                }

                ClassicReset();
            }
            else if (!ReloadOrSwitchWeapons() && !_local.InReload)
            {
                WeaponIdle();
            }
        }

        /// <summary>`CTFSniperRifleClassic::WeaponReset` (`:1998-2027`) over `CTFWeaponBase`'s (`tf_weaponbase.cpp:2986-2993`).</summary>
        private void ClassicReset()
        {
            _unpredicted = _unpredicted with { PlayedBell = false };
            _sent.ChargedDamage = 0f;
            _sent.Charging = false;
            _viewModelSends.Add(() => _weapon.Held?.ManageChargeBeam(_list, _weapon, charging: false));
            RemoveCond(Aiming);
            _sent.ReloadMode = ReloadStart;
            _sent.Energy = MaxEnergy();
        }

        /// <summary>
        /// `CTFWeaponBaseGun::ToggleZoom` (`tf_weaponbase_gun.cpp:1023-1041`), in or out by `GetFOV() >= 75`: `m_iFOV`, or with none his
        /// default, which the server keeps at 75 or more. In prediction the client lerps nothing (`c_baseplayer.cpp:2473-2475`).
        /// </summary>
        private void ToggleZoom()
        {
            if (!ZoomedIn)
            {
                ZoomIn();
            }
            else
            {
                ZoomOut();
            }

            _sent.NextSecondaryAttack = (float)(_now + 1.2);
        }

        private bool ZoomedIn => _playerSent.Fov is > 0 and < 75;

        /// <summary>
        /// `CTFSniperRifle::ZoomIn` (`tf_weapon_sniperrifle.cpp:523-545`) over `CTFWeaponBaseGun`'s (`tf_weaponbase_gun.cpp:1046-1067`); the
        /// Classic's aims only as it charges (`:1807-1819`). The view itself still zooms with the packet, as its field of view is read
        /// from there (B947).
        /// </summary>
        private void ZoomIn()
        {
            const int ZoomFov = 20; // TF_WEAPON_ZOOM_FOV

            if (AmmoCount(_sent.PrimaryAmmoType) <= 0)
            {
                return;
            }

            _playerSent.Fov = ZoomFov;
            AddCond(Zoomed);
            if (_sniper)
            {
                AddCond(Aiming);
            }
        }

        /// <summary>
        /// `CTFSniperRifle::ZoomOut` (`tf_weapon_sniperrifle.cpp:575-602`) over `CTFWeaponBaseGun`'s (`tf_weaponbase_gun.cpp:1072-1090`), which
        /// is all of the Classic's (`:1799-1802`): the aim, the timers and the charge go with the zoom.
        /// </summary>
        private void ZoomOut()
        {
            if (Conditions.Has(Zoomed))
            {
                _playerSent.Fov = 0;
                RemoveCond(Zoomed);
            }

            if (_sniper)
            {
                RemoveCond(Aiming);
                _local.UnzoomTime = -1f;
                _local.RezoomTime = -1f;
                _local.RezoomAfterShot = false;
                _sent.ChargedDamage = 0f;
                _unpredicted = _unpredicted with { PlayedBell = false };
            }
        }

        /// <summary>
        /// "play the recharged bell if we're fully charged" (`tf_weapon_sniperrifle.cpp:387-395`, `:1932-1940`), once until he unzooms, fires or puts it
        /// away; on by default since 2026-12-15 (B1372).
        /// </summary>
        private void RingBell()
        {
            if (_sent.ChargedDamage >= ChargedDamageMax && !_unpredicted.PlayedBell)
            {
                _unpredicted = _unpredicted with { PlayedBell = true };
                _sounds.Add(new OwnSound(_weapon.Index, string.Empty, "TFPlayer.ReCharged") { Switch = "tf_sniper_fullcharge_bell" });
            }
        }

        /// <summary>
        /// `CTFSniperRifle::ItemPostFrame` (`tf_weapon_sniperrifle.cpp:329-432`), which calls no base. The sniper dot is the server's.
        /// </summary>
        private void SniperPostFrame()
        {
            if (_sent.Lowered)
            {
                return;
            }

            if (!CanAttack())
            {
                if (Conditions.Has(Zoomed))
                {
                    ToggleZoom();
                }

                return;
            }

            SniperHandleZooms();
            if (_playerSent.Jumping)
            {
                // "Unzoom if we're jumping".
                if (Conditions.Has(Zoomed))
                {
                    ToggleZoom();
                }

                _sent.ChargedDamage = 0f;
                _local.RezoomAfterShot = false;
                _local.RezoomTime = -1f;
            }
            else if (_sent.NextSecondaryAttack <= _now)
            {
                // "Don't start charging in the time just after a shot before we unzoom to play rack anim."
                if (Conditions.Has(Aiming) && !_local.RezoomAfterShot)
                {
                    float rate = SniperChargeRate();
                    if (_refused)
                    {
                        return;
                    }

                    _sent.ChargedDamage = Math.Min(_sent.ChargedDamage + (_frameTime * rate), ChargedDamageMax);
                    RingBell();
                }
                else
                {
                    // `MAX( 0, charged - frametime * 75.0 )`, in double.
                    _sent.ChargedDamage = (float)Math.Max(0d, _sent.ChargedDamage - (_frameTime * UnchargePerSec));
                }
            }

            if ((_buttons.Buttons & InAttack) != 0)
            {
                SniperFire();
                if (_refused)
                {
                    return;
                }
            }

            if ((_buttons.Buttons & (InAttack | InAttack2)) == 0 && !ReloadOrSwitchWeapons() && !_local.InReload)
            {
                WeaponIdle();
            }

            // The Hitman's Heatmaker's `ActivateRageBuff` with any rage to spend: its conditions and its drain are not ported.
            if ((_buttons.Buttons & InReload) != 0 && _player.RageMeter > 1f && Int(OnWeapon("set_buff_type", 0f)) > 0)
            {
                Refuse();
            }
        }

        /// <summary>
        /// `CTFSniperRifle::HandleZooms` (`:267-324`) with `ZoomOutIn` (`:499-518`) and `Zoom` (`:479-494`). Its taunt branch is behind
        /// `CanAttack`, which a taunt fails.
        /// </summary>
        private void SniperHandleZooms()
        {
            if (_local.UnzoomTime > 0f && _now > _local.UnzoomTime)
            {
                bool rezooms = _local.RezoomAfterShot;
                ZoomOut();
                if (rezooms && _owner.AutoRezoom())
                {
                    _local.RezoomTime = _now + (UsesClipsForAmmo1() ? 0.9f : ScopeSpeed(0.9f));
                }
                else if (rezooms)
                {
                    _sent.NextSecondaryAttack = _now + 1f;
                }
            }

            if (_local.RezoomTime > 0f && _now > _local.RezoomTime)
            {
                ZoomIn();
                _local.RezoomTime = -1f;
            }

            if ((_buttons.Buttons & InAttack2) != 0 && _sent.NextSecondaryAttack <= _now)
            {
                // "If we're in the process of rezooming, just cancel it", no sooner than the rezoom would have been.
                if (_local.RezoomTime > 0f || _local.UnzoomTime > 0f)
                {
                    _sent.NextSecondaryAttack = _local.RezoomTime + ZoomTime;
                    _local.RezoomTime = -1f;
                }
                else if (!_playerSent.Jumping || ZoomedIn)
                {
                    // `Zoom`: "don't allow the player to zoom in while jumping".
                    ToggleZoom();
                    _sent.NextPrimaryAttack = Math.Max(_sent.NextPrimaryAttack, (float)(_now + 0.1));
                    _sent.NextSecondaryAttack = _now + ZoomTime;
                }
            }
        }

        /// <summary>
        /// The charge rate (`:385-391`): `m_flChargePerSec`'s 50 through `ApplyChargeSpeedModifications` (`:643-703`), plus
        /// `SniperRifleChargeRateMod` (0, the Bazaar Bargain's `:1742-1745`), clamped to 0..100. The crosshair attribute
        /// needs the trace for an enemy (`:650-664`), which this machine does not run, so it refuses unless it is 1.
        /// </summary>
        private float SniperChargeRate()
        {
            float rate = OnWeapon("mult_sniper_charge_per_sec", (float)ChargePerSec);
            if (OnWeapon("mult_sniper_charge_per_sec_with_enemy_under_crosshair", 1f) is not 1f)
            {
                Refuse();
                return rate;
            }

            rate *= SniperRuneScale(precisionOrHaste: 3f, dominant: 2f, king: 1.5f, masterOne: 1.5f, masterTwo: 3f);
            if (_className == "CTFSniperRifleDecap")
            {
                // `( .25f * ( MIN( heads, MAX_HEAD_BONUS ) - 2 ) ) * 50.0`, a double returned as a float.
                rate += (float)(0.25f * (Math.Min(_player.Decapitations, 6) - 2) * ChargePerSec);
            }

            return Math.Clamp(rate, 0f, (float)(2f * ChargePerSec));
        }

        /// <summary>
        /// The rune and `ability_master_sniper` factors `ApplyChargeSpeedModifications` (`:671-702`) and
        /// `ApplyScopeSpeedModifications` (`:612-637`) share: the precision or haste rune's (another while dominant), the
        /// king rune's or `TF_COND_KING_BUFFED`'s, and the master's remapped from 1..2.
        /// </summary>
        private float SniperRuneScale(float precisionOrHaste, float dominant, float king, float masterOne, float masterTwo)
        {
            float scale = 1f;
            int rune = TfAmmo.CarryingRuneType(Conditions);
            if (rune is TfAmmo.RunePrecision or TfAmmo.RuneHaste)
            {
                scale = Conditions.Has(TfAmmo.PowerupModeDominant) ? dominant : precisionOrHaste;
            }
            else if (rune == TfAmmo.RuneKing || Conditions.Has(TfAmmo.KingBuffed))
            {
                scale = king;
            }

            int master = Int(OnPlayer("ability_master_sniper", 0f));
            return master != 0 ? scale * TfGameMovement.RemapValClamped(master, 1f, 2f, masterOne, masterTwo) : scale;
        }

        /// <summary>`CTFSniperRifle::ApplyScopeSpeedModifications` (`:607-638`): `fast_reload`, then the shared factors.</summary>
        private float ScopeSpeed(float delay) =>
            OnWeapon("fast_reload", delay) * SniperRuneScale(precisionOrHaste: 0.5f, dominant: 0.75f, king: 0.75f, masterOne: 0.6f, masterTwo: 0.3f);

        /// <summary>
        /// `CTFSniperRifle::Fire` (`:784-854`): the gun's shot, then a zoomed rifle's unzoom and rezoom (`SetRezoom`,
        /// `:859-865`; the jump it disables is the server's), or an unzoomed one's zoom held off for the fire animation.
        /// </summary>
        private void SniperFire()
        {
            bool zoomed = Conditions.Has(Zoomed);
            if (AmmoCount(_sent.PrimaryAmmoType) <= 0)
            {
                HandleFireOnEmpty();
                return;
            }

            // `MustBeZoomedToFire`, which the Classic answers no (`tf_weapon_sniperrifle.h:256`).
            if (_sniper && Int(OnWeapon("sniper_only_fire_zoomed", 0f)) != 0 && !zoomed)
            {
                // `HandleNoScopeFireDeny` (`:718-731`). `curtime + 0.5` in double is the float sum, since both are floats.
                if (_local.NextEmptySoundTime < _now)
                {
                    WeaponSound("special2");
                    Fizzle();

                    _local.NextEmptySoundTime = _now + 0.5f;
                }

                return;
            }

            if (_sent.NextPrimaryAttack > _now)
            {
                return;
            }

            PrimaryAttack();
            if (_refused)
            {
                return;
            }

            if (zoomed)
            {
                // "do not zoom out if we're under rage or about to enter it".
                if (AmmoCount(_sent.PrimaryAmmoType) > 0)
                {
                    if (!Conditions.Has(SniperChargeRage))
                    {
                        SetRezoom(rezoom: true, UsesClipsForAmmo1() ? 0.5f : ScopeSpeed(0.5f));
                    }
                }
                else
                {
                    SetRezoom(rezoom: false, 0.5f);
                }
            }
            else
            {
                _sent.NextSecondaryAttack = _now + ScopeSpeed(SequenceDuration());
            }

            _sent.ChargedDamage = 0f;
        }

        private void SetRezoom(bool rezoom, float delay)
        {
            _local.UnzoomTime = _now + delay;
            _local.RezoomAfterShot = rezoom;
        }

        /// <summary>
        /// `CTFPlayerShared::OnAttack`'s mark for death (`tf_player_shared.cpp:4644-4658`), whose client effect is the mark over his own
        /// head (`:4552-4557`).
        /// </summary>
        private void OnAttack()
        {
            if (Conditions.Has(PlayerConditions.EnergyBuff) && OnPlayer("mod_mark_attacker_for_death", 1f) > 1f)
            {
                AddCond(PlayerConditions.MarkedForDeathSilent);
            }
        }

        /// <summary>
        /// `CTFWeaponBaseMelee::PrimaryAttack` (`tf_weaponbase_melee.cpp:187-229`) on the client. `m_bConnected`,
        /// `m_bCurrentAttackIsDuringDemoCharge` and `m_bMiniCrit` have no reader here.
        /// </summary>
        private void MeleePrimaryAttack()
        {
            // `CTFRobotArm::PrimaryAttack` (`tf_weapon_wrench.cpp:468-485`): a stale combo restarts, and a third hit due
            // makes a melee crit, before the base asks `CanAttack`.
            if (_robotArm)
            {
                if (_now - _local.LastComboHit > RoboArmComboTimeout)
                {
                    _local.ComboCount = 0;
                }

                if (_local.ComboCount == 2 && CanAttack())
                {
                    _nextMeleeCrit = MeleeCrit;
                }
            }

            if (!CanAttack())
            {
                return;
            }

            // `EndClassSpecialSkill` ends a demoman's shield charge, and only a charge, unless he owns a sticky launcher or the shield
            // says an attack does not (`tf_player_shared.cpp:12389-12416`, `tf_wearable_weapons.cpp:72-87`). The crit it earns is
            // the server's (`CalcChargeCrit`, `:6125-6146`), and the charge meter it empties is not held.
            if (_player.PlayerClass == ClassDemoman && Conditions.Has(PlayerConditions.ShieldCharge) && Shield() is { } shield && StickyLauncher() is null
                && !(shield.Item is { } worn && Int(_owner.OnItem(_player, worn, "attack_not_cancel_charge", 0f)) > 0))
            {
                RemoveCond(PlayerConditions.ShieldCharge);
            }

            Swing(secondaryMode: false);
            OnAttack();
        }

        /// <summary>
        /// `CTFFists::PrimaryAttack` and `SecondaryAttack` (`tf_weapon_fists.cpp:52-96`) and `Punch` (`:109-132`): the mode
        /// is the button's, swapped by `IsViewModelFlipped` (`tf_weaponbase.cpp:5685-5704`). No `EndClassSpecialSkill` and no
        /// `OnAttack`; `Punch`'s next secondary is the next primary `Swing` already wrote.
        /// </summary>
        private void Punch(bool secondary)
        {
            // `IsControlStunned` (`tf_player_shared.h`): an active stun, `TF_COND_STUNNED` and `TF_STUN_CONTROLS`.
            if (!CanAttack() || (secondary && _player.StunIndex >= 0 && Conditions.Has(CondStunned) && (_player.StunFlags & StunControls) != 0))
            {
                return;
            }

            bool itemFlips = _item.DefinitionIndex is { } definition && _owner._items?.FlipsViewmodel(definition) is true;
            Swing(secondaryMode: secondary ^ (itemFlips != _owner.FlipViewModels()));
        }

        /// <summary>
        /// `CTFWeaponBaseMelee::Swing` (`:272-323`) in a mode's script data. `SendPlayerAnimEvent` and `PlaySwingSound` are
        /// the swing drawn; `SetNextStealthTime` writes `m_flStealthNextChangeTime`, which nothing here reads.
        /// </summary>
        private void Swing(bool secondaryMode)
        {
            CalcIsAttackCritical();

            if (_fists)
            {
                // `CTFFists::DoViewModelAnimation` (`tf_weapon_fists.cpp:154-178`).
                string hand = secondaryMode ? "ACT_VM_HITRIGHT" : "ACT_VM_HITLEFT";
                SendWeaponAnim(_local.CurrentAttackIsCrit ? "ACT_VM_SWINGHARD" : hand);
            }
            else if (_robotArm)
            {
                // `CTFRobotArm::DoViewModelAnimation` (`tf_weapon_wrench.cpp:532-542`), by the combo and not the crit.
                SendWeaponAnim(_local.ComboCount == 2 ? "ACT_ITEM2_VM_SWINGHARD" : "ACT_ITEM2_VM_HITCENTER");
            }
            else if (!(_local.CurrentAttackIsCrit && SendWeaponAnim("ACT_VM_SWINGHARD")))
            {
                // `DoViewModelAnimation` (`:328-342`): a crit's `ACT_VM_SWINGHARD` if the weapon has it. Only the fists swing
                // in the secondary mode here.
                SendWeaponAnim("ACT_VM_HITCENTER");
            }

            TfWeaponMode mode = secondaryMode ? _script.Secondary : _script.Primary;
            float delay = ApplyFireDelay(mode.TimeFireDelay);
            _sent.NextPrimaryAttack = _now + delay;
            _sent.NextSecondaryAttack = _now + delay;
            _sent.TimeWeaponIdle = _sent.NextPrimaryAttack + mode.TimeIdleEmpty;

            // `PlaySwingSound` (`:256-266`); `CTFSlap`'s own says the same (`tf_weapon_slap.cpp:179-198`).
            WeaponSound(_local.CurrentAttackIsCrit ? "burst" : "melee_miss");
            _unpredicted = _unpredicted with { SmackTime = _now + mode.SmackDelay };
        }

        /// <summary>
        /// `CTFWeaponBaseMelee::Smack` (`tf_weaponbase_melee.cpp:702-790`), what it swings: `DoSwingTraceInternal`'s range and box
        /// (`:392-425`) and `GetSwingRange` (`:164-180`, `CTFSword`'s `tf_weapon_sword.cpp:276-294`). The receiver traces it.
        /// </summary>
        /// <remarks>
        /// *Not ported:* `melee_cleave_attack`, which no shipped item has (read 2026-12-25), the filter for Mann vs. Machine's own team,
        /// and `hit_self_on_miss`, which on the client strikes only himself and marks nothing.
        /// </remarks>
        private void Smack()
        {
            bool wrench = _className is "CTFWrench" or "CTFRobotArm";
            if (wrench && !CanAttack())
            {
                return;
            }

            _smacks.Add(Swung() with { Wrench = wrench });
        }

        /// <summary>What `DoSwingTrace` sweeps.</summary>
        private OwnSmack Swung()
        {
            const float Charging = 128f, Sword = 72f, Fist = 48f, HalfBox = 18f;

            float range = _className is "CTFSword" or "CTFKatana" || WeaponHook("is_a_sword") ? Sword : Fist;
            if (Conditions.Has(PlayerConditions.ShieldCharge))
            {
                range = Charging;
            }

            float scale = Math.Max(_player.ModelScale, 1f);
            (float x, float y, float z) = AngleVectors.Forward(ViewAngles.X, ViewAngles.Y);
            return new OwnSmack(
                _player.Index, _player.Team, _weapon.Index, Eye, new Vector3(x, y, z),
                OnWeapon("melee_range_multiplier", range * scale), OnWeapon("melee_bounds_multiplier", HalfBox) * scale)
            {
                Sappers = WeaponHook("set_dmg_apply_to_sapper"),
                Sounds = SlapSounds(),
            };
        }

        /// <summary>
        /// The enemy player a swing now would meet, asked of the host's trace; and where it cannot say, whether there is one it could be.
        /// </summary>
        /// <returns>Whether the enemy is known; whether the swing meets anything, null for not known; and the enemy, null for none.</returns>
        private (bool Known, bool? Hit, ClientEntity? Enemy) SwingMeets()
        {
            if (_list.SwingTrace?.Invoke(Swung()) is not { } struck)
            {
                return (!EnemiesInReach().Any(), null, null);
            }

            ClientEntity? met = struck.Player is { } index ? _list.Get(index) : null;
            return (true, struck.Hit, met is not null && met.Team != _player.Team ? met : null);
        }

        /// <summary>`CTFSlap::GetShootSound` (`tf_weapon_slap.cpp:231-243`), asked before `CTFSlap::Smack` clears `m_bFirstHit`.</summary>
        private (string Flesh, string World)? SlapSounds()
        {
            if (!_slap)
            {
                return null;
            }

            return _sent.FirstHit ? ("Weapon_Slap.OpenHand", "Weapon_Slap.OpenHandHitWorld") : ("Weapon_Slap.BackHand", "Weapon_Slap.BackHandHitWorld");
        }

        /// <summary>
        /// `CTFWeaponBaseMelee::SecondaryAttack` (`:234-250`).
        /// </summary>
        private void MeleeSecondaryAttack()
        {
            if (!CanAttack())
            {
                return;
            }

            if (!DoClassSpecialSkill())
            {
                return;
            }

            // `GetNextSecondaryAttackDelay` (`tf_weaponbase.cpp:2630-2642`): "the demo needs fast-cycle secondary attacks".
            _local.InAttack2 = true;
            _sent.NextSecondaryAttack = _now + (_player.PlayerClass == ClassDemoman ? 0.1f : NextSecondaryAttackDelay);
        }

        /// <summary>
        /// `CTFKnife::SecondaryAttack` (`tf_weapon_knife.cpp:295-310`), which unlike the melee base asks no `CanAttack`, and
        /// `CTFWeaponPDA::SecondaryAttack` (`tf_weapon_pda.cpp:103-119`), the same body with the knife's delay written out,
        /// and `C_TFWeaponBuilder::SecondaryAttack` (`c_tf_weapon_builder.cpp:143-158`), which latches before the skill and
        /// waits 0.2; a refusal discards the latch, so the order changes nothing.
        /// </summary>
        private void SpecialSkillSecondaryAttack(float delay)
        {
            if (_local.InAttack2 || !DoClassSpecialSkill())
            {
                return;
            }

            _local.InAttack2 = true;
            _sent.NextSecondaryAttack = _now + delay;
        }

        /// <summary>
        /// `CTFKnife::ItemPostFrame` (`tf_weapon_knife.cpp:560-594`): the taunt's latch, then `BackstabVMThink`
        /// (`:637-692`), then the melee frame.
        /// </summary>
        /// <remarks>
        /// ponytail: `CanDeploy`'s write of `m_bKnifeExists` (`:521-532`) is not made, because <see cref="ClientEntity.Item"/>
        /// is rebuilt from the received state and nothing in prediction reads the field.
        /// </remarks>
        private void KnifePostFrame()
        {
            if (Conditions.Has(PlayerConditions.Taunting))
            {
                _unpredicted = _unpredicted with { WasTaunting = true };
            }
            else if (_unpredicted.WasTaunting)
            {
                // A Spy-cicle not regrown switches to the sapper (`CanDeploy`; the base's is true, `basecombatweapon_shared.h:230`).
                _unpredicted = _unpredicted with { WasTaunting = false };
                if (!(_now - _item.KnifeMeltTimestamp > _item.KnifeRegenerateDuration) && Refuse())
                {
                    return;
                }
            }

            if (KnifeIdles.Contains(_local.Activity))
            {
                BackstabThink();
            }

            if (!_refused)
            {
                ItemPostFrame();
            }
        }

        /// <summary>
        /// `BackstabVMThink` of an idling knife (`tf_weapon_knife.cpp:657-691`): the hand goes up for a back in reach, and comes down for an
        /// enemy who shows none and for a swing that would meet nothing. For a wall or a friend it stays as it is.
        /// </summary>
        private void BackstabThink()
        {
            if (CanAttack())
            {
                // A lowered hand with nobody to meet stays down whatever the trace says, and one costs half a millisecond.
                if (!_sent.ReadyToBackstab && !EnemiesInReach().Any())
                {
                    return;
                }

                (bool known, bool? hit, ClientEntity? enemy) = SwingMeets();
                bool? back = Backstab(known, enemy);
                if (back is null || (hit is null && _sent.ReadyToBackstab))
                {
                    Refuse();
                    return;
                }

                if (back is true)
                {
                    if (!_sent.ReadyToBackstab)
                    {
                        SendWeaponAnim("ACT_BACKSTAB_VM_UP");
                        _sent.ReadyToBackstab = true;
                    }

                    return;
                }

                if (enemy is null && hit is not false)
                {
                    return;
                }
            }

            if (_sent.ReadyToBackstab)
            {
                SendWeaponAnim("ACT_BACKSTAB_VM_DOWN");
                _sent.ReadyToBackstab = false;
            }
        }

        /// <summary>
        /// `CTFKnife::PrimaryAttack` (`tf_weapon_knife.cpp:176-290`): a swing that crits on a back and never else (`:487-500`), landing at
        /// once, the hand down and the disguise gone. Your Eternal Reward keeps it for a victim already dead (`:250-268`), which one
        /// just stabbed is not on the client.
        /// </summary>
        private void KnifeStab()
        {
            if (!CanAttack())
            {
                return;
            }

            (bool known, _, ClientEntity? enemy) = SwingMeets();
            if (Backstab(known, enemy) is not { } back)
            {
                Refuse();
                return;
            }

            _backstab = back;
            Swing(secondaryMode: false);
            Smack();
            _unpredicted = _unpredicted with { SmackTime = -1f };
            _sent.ReadyToBackstab = false;
            RemoveDisguise();
        }

        /// <summary>
        /// `CanPerformBackstabAgainstTarget` (`:390-434`) of the enemy the swing met, or where that is not known of every enemy it could.
        /// </summary>
        /// <returns>
        /// Whether it is a backstab; null where that hangs on what is not held: which enemy it met, and a grappling hook of powerup mode.
        /// </returns>
        /// <remarks>*Not asked:* `cannot_be_backstabbed`, which no shipped item has; the Razorback's is the server's.</remarks>
        private bool? Backstab(bool known, ClientEntity? enemy)
        {
            const int Sapped = 50, RadioWave = 71; // TF_COND_SAPPED, TF_COND_MVM_BOT_STUN_RADIOWAVE

            if (!known)
            {
                return EnemiesInReach().Any(near => Backstab(known: true, near) is not false) ? null : false;
            }

            if (enemy is null)
            {
                return false;
            }

            if (BehindAndFacing(enemy))
            {
                return _list.GameRules.PowerupMode ? null : true;
            }

            // A robot disabled (`:430-440`).
            return _list.GameRules.MannVsMachine && enemy.Team == SceneTeams.Blu
                && (enemy.Conditions.Has(RadioWave) || (enemy.Conditions.Has(Sapped) && !enemy.IsMiniBoss));
        }

        /// <summary>`IsBehindAndFacingTarget` (`:439-481`), all of it on the level.</summary>
        private bool BehindAndFacing(ClientEntity other)
        {
            Vector2 facing = Facing(ViewAngles.Y);
            Vector2 theirs = Facing(other.EyeYaw);
            Vector2 toward = new(other.LocalOrigin.X - _player.LocalOrigin.X, other.LocalOrigin.Y - _player.LocalOrigin.Y);
            toward = toward == Vector2.Zero ? toward : Vector2.Normalize(toward);
            return Vector2.Dot(toward, theirs) > 0f && Vector2.Dot(toward, facing) > 0.5f && Vector2.Dot(theirs, facing) > -0.3f;

            static Vector2 Facing(float yaw)
            {
                (float x, float y, _) = AngleVectors.Forward(0f, yaw);
                return new Vector2(x, y);
            }
        }

        /// <summary>
        /// The living enemies a swing could meet: `DoSwingTraceInternal`'s box (`tf_weaponbase_melee.cpp:392-425`), 18 each way, swept
        /// `GetSwingRange`'s 48, ends no farther from his eyes than its far corner; and where the world stopped it, `FindHullIntersection`'s
        /// lines go twice as far and on to a ducked player's corners (`tf_weaponbase.cpp:113-153`).
        /// </summary>
        private IEnumerable<ClientEntity> EnemiesInReach()
        {
            const float HalfWidth = 24f, Height = 82f; // VEC_HULL_MIN, VEC_HULL_MAX
            const float Corner = 70.7f; // the length of VEC_DUCK_HULL_MAX, (24, 24, 62)

            float scale = Math.Max(_player.ModelScale, 1f);
            float reach = (2f * OnWeapon("melee_range_multiplier", 48f * scale))
                + Math.Max(OnWeapon("melee_bounds_multiplier", 18f) * scale * MathF.Sqrt(3f), Corner);
            return _list.All.Where(other =>
            {
                if (!other.IsPlayer || other.IsDormant || other.LifeState != LifeAlive || other.Team == _player.Team)
                {
                    return false;
                }

                Vector3 at = new(other.LocalOrigin.X, other.LocalOrigin.Y, other.LocalOrigin.Z);
                float wide = HalfWidth * other.ModelScale;
                Vector3 nearest = Vector3.Clamp(Eye, at - new Vector3(wide, wide, 0f), at + new Vector3(wide, wide, Height * other.ModelScale));
                return Vector3.DistanceSquared(Eye, nearest) <= reach * reach;
            });
        }

        /// <summary>`CTFPlayer::CanAttack` (`tf_player_shared.cpp:12208-12271`), with no grappling hook flag.</summary>
        private bool CanAttack()
        {
            if (_player.ViewingCyoaPda)
            {
                return false;
            }

            if (_player.HasPasstimeBall)
            {
                return true;
            }

            PlayerConditions conditions = Conditions;
            GameRulesState rules = _list.GameRules;
            return !((_player.StealthNoAttackExpire > _now && !conditions.Has(PlayerConditions.StealthedUserBuff)) || conditions.Has(PlayerConditions.Stealthed))
                && !_player.FeignDeathReady
                && !conditions.Has(PlayerConditions.Taunting)
                && !conditions.Has(Phase)
                && !(rules.RoundState == RoundStateTeamWin && rules.WinningTeam != _player.Team)
                && !conditions.Has(PlayerConditions.HalloweenKart)
                && Int(OnPlayer("no_attack", 0f)) == 0;
        }

        /// <summary>
        /// `CTFWeaponBase::ApplyFireDelay` (`tf_weaponbase.cpp:1895-1929`). `TF_WEAPON_FLAREGUN` is `CTFFlareGun`'s ID alone;
        /// the Manmelter's is `TF_WEAPON_FLAREGUN_REVENGE`.
        /// </summary>
        private float ApplyFireDelay(float delay)
        {
            float multiplier = OnWeapon("mult_postfiredelay", 1f);
            multiplier -= OnWeapon("kill_combo_fire_rate_boost", 0f) * _weapon.KillComboCount;

            return delay * TfAmmo.PowerupFireDelay(multiplier, Conditions, _player.PlayerClass, _className);
        }

        /// <summary>`CTFWeaponBase::CalcIsAttackCritical` (`tf_weaponbase.cpp:1526-1577`) on the client.</summary>
        private void CalcIsAttackCritical()
        {
            if (_list.FrameCount == _crits.LastCritCheckFrame)
            {
                return;
            }

            _crits = _crits with { LastCritCheckFrame = _list.FrameCount };

            GameRulesState rules = _list.GameRules;
            if (rules.RoundState == RoundStateTeamWin && rules.WinningTeam == _player.Team)
            {
                _local.CurrentAttackIsCrit = true;
            }
            else if (!AreRandomCritsEnabled())
            {
                // `CTFWeaponBase::CalcIsAttackCriticalHelperNoCrits` (`tf_weaponbase.cpp:1582-1589`), or the melee override.
                _local.CurrentAttackIsCrit = _melee ? MeleeCriticalNoCrits() : IsCritBoosted();
            }
            else
            {
                _local.CurrentAttackIsCrit = _melee ? MeleeCriticalHelper() : CalcIsAttackCriticalHelper();
            }
        }

        private int MeleeCriticals => _list.ConVars?.GetInt("tf_weapon_criticals_melee") ?? 1;

        /// <summary>`CTFWeaponBaseMelee::CalcIsAttackCriticalHelperNoCrits` (`tf_weaponbase_melee.cpp:1040-1063`).</summary>
        private bool MeleeCriticalNoCrits()
        {
            // `CTFKnife`'s own two: "always crit from behind, never from front" (`tf_weapon_knife.cpp:487-500`).
            if (_knife)
            {
                return _backstab;
            }

            if (MeleeCriticals > 1)
            {
                return MeleeCriticalHelper();
            }

            return _nextMeleeCrit == MeleeCrit || IsCritBoosted();
        }

        /// <summary>
        /// `CTFWeaponBaseMelee::CalcIsAttackCriticalHelper` (`:1068-1132`): unlike the gun's, it counts every check, sets no
        /// random flag and asks no observed chance.
        /// </summary>
        private bool MeleeCriticalHelper()
        {
            if (MeleeCriticals == 0 || _knife)
            {
                return MeleeCriticalNoCrits();
            }

            if (!CanFireCriticalShot())
            {
                return false;
            }

            if (IsCritBoosted())
            {
                return true;
            }

            float critMult = TfGameMovement.RemapValClamped(_player.CritMult, 0f, 255f, 1f, 4f);
            float critChance = OnWeapon("mult_crit_chance", CritChanceMelee * critMult);
            Reseed((_weapon.Index << 16) | (_player.Index << 8));
            if (_nextMeleeCrit == MeleeCrit)
            {
                return true;
            }

            float damage = OnWeapon("mult_dmg", _script.Primary.Damage);
            AddToCritBucket(damage);
            _crits = _crits with { Checks = _crits.Checks + 1 };
            return _owner._random.RandomInt(0, (int)RandomRange - 1) < critChance * RandomRange && IsAllowedToWithdrawFromCritBucket(damage);
        }

        /// <summary>
        /// `CTFWeaponBase::AreRandomCritsEnabled` (`tf_weaponbase.cpp:5862-5878`). A client playing a demo is in no match, so
        /// `GetMatchGroupDescription` has none to ask (interpolated: the match group is not read).
        /// </summary>
        private bool AreRandomCritsEnabled() => !_list.GameRules.PowerupMode && (_list.ConVars?.GetBool("tf_weapon_criticals") ?? true);

        /// <summary>`CTFPlayerShared::IsCritBoosted` (`tf_player_shared.cpp:8053-8094`) with this weapon active.</summary>
        private bool IsCritBoosted()
        {
            if (Conditions.AllWeaponCritBoosted
                || (Conditions.Has(PlayerConditions.CritBoostedRageBuff) && _owner._scripts.WeaponType(_className, _player.PlayerClass) == PrimaryWeaponType))
            {
                return true;
            }

            // `HealthFraction` is not held, so a percent below one cannot be answered.
            if (OnWeapon("mult_crit_when_health_is_below_percent", 1f) < 1f)
            {
                Refuse();
            }

            return false;
        }

        /// <summary>`CTFWeaponBase::CalcIsAttackCriticalHelper` (`tf_weaponbase.cpp:1605-1783`) on the client.</summary>
        private bool CalcIsAttackCriticalHelper()
        {
            // `CTFCompoundBow`'s own (`tf_weapon_compound_bow.cpp:631-640`): "crit boosted players fire all crits", and no roll.
            if (_bow)
            {
                return IsCritBoosted();
            }

            float critMult = TfGameMovement.RemapValClamped(_player.CritMult, 0f, 255f, 1f, 4f);
            if (!CanFireCriticalShot())
            {
                return false;
            }

            if (IsCritBoosted())
            {
                return true;
            }

            TfWeaponMode mode = _script.Primary;
            bool rapidFire = mode.UseRapidFireCrits;
            if (rapidFire && _crits.CritTime > _now)
            {
                return true;
            }

            // `CALL_ATTRIB_HOOK_FLOAT` on an int truncates the hooked float back into it.
            int projectiles = mode.BulletsPerShot >= 1 ? (int)OnWeapon("mult_bullets_per_shot", mode.BulletsPerShot) : 1;
            float damage = OnWeapon("mult_dmg", mode.Damage) * projectiles;
            AddToCritBucket(damage);

            bool crit = false;
            float critChance = 0f;
            if (rapidFire)
            {
                if (_list.ConVars?.GetBool("tf_weapon_criticals_nopred") ?? true)
                {
                    if (_now < _crits.LastRapidFireCritCheckTime + 1f)
                    {
                        return false;
                    }

                    _crits = _crits with { LastRapidFireCritCheckTime = _now };
                }
                else
                {
                    if (_now < _sent.LastCritCheckTime + 1f)
                    {
                        return false;
                    }

                    _sent.LastCritCheckTime = _now;
                }

                float totalCritChance = Math.Clamp(CritChance * critMult, 0.01f, 0.99f);
                float nonCritDuration = (CritDurationRapid / totalCritChance) - CritDurationRapid;
                float startCritChance = OnWeapon("mult_crit_chance", 1f / nonCritDuration);
                if (Roll() < startCritChance * RandomRange)
                {
                    crit = true;
                    critChance = startCritChance;
                }
            }
            else
            {
                critChance = OnWeapon("mult_crit_chance", CritChance * critMult);
                crit = Roll() < critChance * RandomRange;
            }

            if (_firstTime)
            {
                _crits = _crits with { Checks = _crits.Checks + 1 };
            }

            if (!crit)
            {
                return false;
            }

            // `CanFireRandomCriticalShot` (`tf_weaponbase.cpp:4627-4664`): the client compares the networked chance only.
            if (_weapon.ObservedCritChance > critChance + 0.1f)
            {
                return false;
            }

            if (rapidFire)
            {
                damage *= CritDurationRapid / mode.TimeFireDelay;
                int cap = _list.ConVars?.GetInt("tf_weapon_criticals_bucket_cap") ?? 1000;
                if (damage * CritMultiplier > cap)
                {
                    damage = cap / CritMultiplier;
                }
            }

            crit = IsAllowedToWithdrawFromCritBucket(damage);
            if (crit && rapidFire)
            {
                _crits = _crits with { CritTime = _now + CritDurationRapid };
            }

            return crit;
        }

        /// <summary>The seed's mask and reseed, then `RandomInt( 0, WEAPON_RANDOM_RANGE - 1 )` (`tf_weaponbase.cpp:1685-1694`).</summary>
        private int Roll()
        {
            Reseed((_weapon.Index << 8) | _player.Index);
            return _owner._random.RandomInt(0, (int)RandomRange - 1);
        }

        /// <summary>The command's seed XOR the mask, reseeding the stream only when it changes.</summary>
        private void Reseed(int mask)
        {
            int seed = _seed ^ mask;
            if (seed != _local.CurrentSeed)
            {
                _local.CurrentSeed = seed;
                _owner._random.SetSeed(seed);
            }
        }

        /// <summary>
        /// `CTFWeaponBase::CanFireCriticalShot` (`:4597-4625`), and with no headshot `CTFSMG`'s (`tf_weapon_smg.cpp:80-96`,
        /// the Cleaner's Carbine's too),
        /// `CTFRevolver`'s (`tf_weapon_revolver.cpp:97-118`, no target so no distance) and `CTFSniperRifle`'s
        /// (`tf_weapon_sniperrifle.cpp:1004-1060`), which crits only when boosted. The rifle's clear of
        /// `m_bCurrentAttackIsCrit` is overwritten by the caller's result.
        /// </summary>
        private bool CanFireCriticalShot() =>
            Rifle ? IsCritBoosted() : _className is not ("CTFSMG" or "CTFChargedSMG" or "CTFRevolver") || IsCritBoosted() || Int(OnWeapon("set_weapon_mode", 0f)) != 1;

        /// <summary>`CBaseCombatWeapon::AddToCritBucket` (`basecombatweapon_shared.cpp:1589-1600`).</summary>
        private void AddToCritBucket(float amount)
        {
            float cap = _list.ConVars?.Number("tf_weapon_criticals_bucket_cap") ?? 1000f;
            if (_crits.TokenBucket < cap)
            {
                _crits = _crits with { TokenBucket = Math.Min(_crits.TokenBucket + amount, cap) };
            }
        }

        /// <summary>`CBaseCombatWeapon::IsAllowedToWithdrawFromCritBucket` (`:1609-1636`).</summary>
        private bool IsAllowedToWithdrawFromCritBucket(float damage)
        {
            _crits = _crits with { SeedRequests = _crits.SeedRequests + 1 };
            float multiplier = _script.MeleeWeapon ? 0.5f : TfGameMovement.RemapValClamped((float)_crits.SeedRequests / _crits.Checks, 0.1f, 1f, 1f, 3f);
            float cost = damage * CritMultiplier * multiplier;
            if (cost > _crits.TokenBucket)
            {
                return false;
            }

            float bottom = _list.ConVars?.Number("tf_weapon_criticals_bucket_bottom") ?? -250f;
            _crits = _crits with { TokenBucket = Math.Max(_crits.TokenBucket - cost, bottom) };
            return true;
        }

        /// <summary>
        /// `CTFWeaponBaseGun::FireProjectile` (`tf_weaponbase_gun.cpp:253-371`): what it fires, its ammo, its flash and its
        /// punch. `DoAnimationEvent` is not run.
        /// </summary>
        private void FireProjectile()
        {
            // The client's `FireRocket`, `FirePipeBomb`, `FireFlare` and `FireArrow` only play the shoot sound (`:512-546`,
            // `:647-649`, `:737-770`, `:775-807`); the projectile is the server's. The grappling hook's own `FireProjectile`
            // is not run. The base `FireJar` returns null (`:813-816`).
            int projectile = Int(OnWeapon("override_projectile_type", 0f));
            projectile = projectile == 0 ? _script.Primary.ProjectileType : projectile;
            bool jar = projectile is ProjectileJar or ProjectileJarMilk or ProjectileCleaver or ProjectileThrowable or ProjectileFestiveJar
                or ProjectileBreadJarate or ProjectileBreadMadMilk or ProjectileJarGas;
            if (!jar && projectile
                    is not (ProjectileBullet or ProjectileRocket or ProjectilePipe or ProjectilePipeRemote or ProjectilePipePractice or ProjectileCannonball
                        or ProjectileFlare or ProjectileArrow or ProjectileHealingBolt or ProjectileRepairBolt or ProjectileFestiveArrow or ProjectileFestiveHealingBolt
                        or ProjectileSyringe or ProjectileEnergyBall)
                && !(projectile == ProjectileEnergyRing && _weapon.ServerRing)
                && Refuse())
            {
                return;
            }

            // `CTFJar::FireJar` starts the effect bar's recharge; its `TossJarThink` is the shoot sound on the client
            // (`tf_weapon_jar.cpp:133-139`, `:163-221`). `StartEffectBarRegen` sets the timer when it has run out or the bar
            // was full (`tf_weaponbase.cpp:6525-6539`), before this one's ammo is taken.
            if (jar && Jars.Contains(_className))
            {
                if (_sent.EffectBarRegenTime < _now || AmmoCount(_sent.PrimaryAmmoType) + 1 == MaxAmmo(_sent.PrimaryAmmoType))
                {
                    _sent.EffectBarRegenTime = _now + EffectBarRechargeTime(_item);
                }

                _unpredicted = _unpredicted with { TossTick = (int)(0.5f + ((_now + 0.1f) / _list.IntervalPerTick)) }; // `TIME_TO_TICKS`
            }

            // `RemoveProjectileAmmo` (`:373-412`), primary mode.
            if (!jar)
            {
                PlayWeaponShootSound();
            }

            if (projectile == ProjectileBullet && BulletWeaponIds.TryGetValue(_className, out int weaponId))
            {
                if (ScattergunFires())
                {
                    FireBullet(weaponId);
                }
            }
            else if (projectile == ProjectileSyringe)
            {
                FireNail();
            }

            if (_sent.Clip1 != -1)
            {
                _sent.Clip1 -= AmmoPerShot();
            }
            else
            {
                RemoveAmmo(AmmoPerShot(), _sent.PrimaryAmmoType);
            }

            // `CTFRocketLauncher::FireProjectile` (`tf_weapon_rocketlauncher.cpp:330-335`) and its subclasses, after the base's.
            if (Rockets.Contains(_className))
            {
                UpgradedShootSound();
            }

            _sent.LastFireTime = _now;
            _consecutiveShots++;

            // `DoFireEffects` (`:1008-1018`) into `CBasePlayer::DoMuzzleFlash` (`baseplayer_shared.cpp:1771-1783`): every view
            // model of his, then the weapon (`c_basecombatcharacter.cpp:91-104`). The minigun and the bow answer
            // `ShouldDoMuzzleFlash` no.
            if (!_minigun && !_bow)
            {
                foreach (ClientEntity flashing in _list.All.Where(entity => entity.ViewModelOwner == _player.Index).Append(_weapon))
                {
                    _viewModelSends.Add(flashing.DoMuzzleFlash);
                }
            }

            // The base's `UpdatePunchAngles` (`:473-485`), which nothing overrides through this call; the script's float is
            // truncated into `SharedRandomInt`'s ints.
            float punch = _script.Primary.PunchAngle;
            if (punch > 0f)
            {
                int kick = SharedRandom.RandomInt(_seed, "ShotgunPunchAngle", (int)(punch - 1f), (int)(punch + 1f));
                _playerSent.PunchAngle = _playerSent.PunchAngle with { X = _playerSent.PunchAngle.X - kick };
            }

            // `CTFRevolver::PrimaryAttack` after the base's (`tf_weapon_revolver.cpp:157`), at the same curtime.
            if (_className == "CTFRevolver")
            {
                _local.LastAccuracyCheck = _now;
            }
        }

        /// <summary>
        /// `CTFScatterGun::FireBullet` before the base's (`tf_weapon_shotgun.cpp:317-361`): with `set_scattergun_has_knockback`, the first
        /// shot since he left the ground pushes him back (<see cref="ScattergunKnockback"/>), and the next command's move starts from there
        /// (<see cref="ClientEntityList.LocalAfter"/>).
        /// </summary>
        /// <returns>Whether the bullets fly: a knockback gun fires none in a round's freeze (`:327-329`).</returns>
        private bool ScattergunFires()
        {
            const int RoundStatePreround = 3; // GR_STATE_PREROUND, teamplayroundbased_gamerules.h:44-63

            if (!ScatterGuns.Contains(_className) || Int(OnWeapon("set_scattergun_has_knockback", 0f)) != 1)
            {
                return true;
            }

            if (_list.GameRules.RoundState == RoundStatePreround)
            {
                return false;
            }

            if (_player.GroundEntity is null && !_buttons.ScattergunJump)
            {
                _buttons.ScattergunJump = true;
                (PlayerConditions Conditions, int Index, (float ExpireTime, int Amount, int Flags) Active) stun =
                    ScattergunKnockback.Stun(Conditions, _playerSent.StunIndex, _player.ActiveStun, _now);
                _playerSent.Conditions = stun.Conditions;
                _playerSent.StunIndex = stun.Index;
                _viewModelSends.Add(() =>
                {
                    // `SetAbsVelocity` and `ApplyAbsVelocityImpulse` (`:343-356`), which his next move starts from.
                    _player.AbsVelocity = ScattergunKnockback.Push(_player.AbsVelocity, ViewAngles);

                    // `if ( prediction->IsFirstTimePredicted() ) m_ActiveStunInfo = stunEvent` (`tf_player_shared.cpp:9851-9854`).
                    if (_firstTime)
                    {
                        _player.ActiveStun = stun.Active;
                    }
                });
            }

            return true;
        }

        /// <summary>
        /// `PlayWeaponShootSound` (`tf_weaponbase_gun.cpp:829-839`); the minigun's is empty (`tf_weapon_minigun.h:153`) and the
        /// sniper rifle's asks its charge first (`tf_weapon_sniperrifle.cpp:437-456`). A sniper rifle, the shotgun's family and the
        /// Shortstop accent it (<see cref="UpgradedShootSound"/>; `tf_weapon_shotgun.cpp:100-108`, `tf_weapon_pistol.cpp:81-89`), the
        /// rifle before its own sound. *Not ported:* the Cow Mangler's silent charged shot, which refuses.
        /// </summary>
        private void PlayWeaponShootSound()
        {
            if (_minigun)
            {
                return;
            }

            if (Rifle)
            {
                UpgradedShootSound();
            }

            if (_className == "CTFParticleCannon")
            {
                // Its own: `SINGLE` even for a crit, and nothing for a charged shot, which alone fires with a charge under way.
                if (_chargeBegan <= 0f)
                {
                    WeaponSound("single_shot");
                }

                return;
            }

            bool uncharged = Rifle && _sent.ChargedDamage < ChargedDamageMax && OnWeapon("sniper_full_charge_damage_bonus", 1f) > 1f;
            string slot = _local.CurrentAttackIsCrit ? "burst" : "single_shot";
            WeaponSound(uncharged ? "special3" : slot);
            if (_className == "CTFPistol_ScoutPrimary" || ScatterGuns.Contains(_className) || _className.StartsWith("CTFShotgun", StringComparison.Ordinal))
            {
                UpgradedShootSound();
            }
        }

        /// <summary>
        /// `CTFWeaponBaseGun::FireBullet`'s `FX_FireBullets` (`tf_weaponbase_gun.cpp:492-507`), with what that asks of the
        /// weapon (<see cref="OwnShotWeapon"/>). `m_iWeaponMode` is the primary.
        /// </summary>
        private void FireBullet(int weaponId)
        {
            Vector3 angles = ViewAngles + _playerSent.PunchAngle;

            // `CALL_ATTRIB_HOOK_FLOAT_ON_OTHER` into the int count truncates.
            int bullets = (int)OnWeapon("mult_bullets_per_shot", _script.Primary.BulletsPerShot);
            float since = _now - _sent.LastFireTime;
            bool rested = (bullets > 1 && since > 0.25f) || (bullets == 1 && since > 1.25f);
            (float x, float y, float z) = AngleVectors.Right(ViewAngles.X, ViewAngles.Y, ViewAngles.Z);

            _shot = new SceneShot(
                Tick: 0, _player.Index, (Eye.X, Eye.Y, Eye.Z), angles.X, angles.Y, weaponId, Mode: 0, _seed & 255, WeaponSpread(),
                _local.CurrentAttackIsCrit, new ShotShooter(_player.Team, _weapon.Index, _item.DefinitionIndex))
            {
                Own = new OwnShotWeapon(
                    bullets,
                    rested ? OnWeapon("mult_spread_scale_first_shot", 0f) : FireBulletsSpread.Variance,
                    WeaponHook("fixed_shot_pattern"),
                    angles.Z,
                    new Vector3(x, y, z))
                {
                    Beam = Beam(new Vector3(x, y, z)),
                },
            };
        }

        /// <summary>
        /// `CTFWeaponBaseGun::FireNail` (`tf_weaponbase_gun.cpp:604-642`) with what of `GetProjectileFireSetup` (`tf_weaponbase.cpp:5745-5809`)
        /// needs no trace, and `GetSpreadAngles` (`:5814-5845`), whose draws come first. `GetProjectileSpread` is 0 and has no override
        /// a syringe gun reaches.
        /// </summary>
        private void FireNail()
        {
            const float Spread = 1.5f;
            Vector3 angles = ViewAngles;
            float wide = OnWeapon("projectile_spread_angle", 0f);
            if (wide != 0f)
            {
                // `RandomAngle` draws all three, and the roll is then zeroed; by the C library's `rand()` (`vector.h:556-562`, `:1939-1945`), so
                // vstdlib's stream does not move. The overload's penalty is a rocket launcher's.
                angles += new Vector3(_list.Rand(-wide, wide), _list.Rand(-wide, wide), 0f);
                _ = _list.Rand(-wide, wide);
            }

            float aside = OnWeapon("centerfire_projectile", 0f) is 1f ? 0f : 6f;
            bool itemFlips = _item.DefinitionIndex is { } definition && _owner._items?.FlipsViewmodel(definition) is true;
            Vector3 offset = new(16f, itemFlips != _owner.FlipViewModels() ? -aside : aside, -8f);

            float pitch = Drawn(Spread);
            float yaw = Drawn(Spread);
            _syringe = new OwnSyringe(
                _player.Index, _player.Team, (int)(0.5f + (_now / _list.IntervalPerTick)), _now, Eye, angles, offset, (pitch, yaw), _local.CurrentAttackIsCrit);

            float Drawn(float most) => _owner._random.RandomFloat(-most, most);
        }

        /// <summary>
        /// `MaybeDrawRailgunBeam` (`tf_player_shared.cpp:10094-10140`): the Machina's attribute, its hidden twin, or a sniper rifle under
        /// the Heatmaker's rage; from beside the gun along his view (`GetHorriblyHackedRailgunPosition`, `:10142-10162`), across from it
        /// with the view model flipped.
        /// </summary>
        private (string System, Vector3 From)? Beam(Vector3 right)
        {
            if (!WeaponHook("sniper_fires_tracer") && !WeaponHook("sniper_fires_tracer_HIDDEN") && !(Rifle && Conditions.Has(SniperChargeRage)))
            {
                return null;
            }

            (float fx, float fy, float fz) = AngleVectors.Forward(ViewAngles.X, ViewAngles.Y);
            (float ux, float uy, float uz) = AngleVectors.Up(ViewAngles.X, ViewAngles.Y, ViewAngles.Z);
            Vector3 aside = _owner.FlipViewModels() ? -right : right;
            return (
                HitscanTracers.RailgunBeam + (_weapon.Team == TfTeamBlue ? "_blue" : "_red"),
                Eye + (new Vector3(fx, fy, fz) * 60.9f) + (aside * 13.1f) - (new Vector3(ux, uy, uz) * 15.1f));
        }

        private const int TfTeamBlue = 3;

        /// <summary>
        /// `CTFWeaponBaseGun::GetWeaponSpread` (`:844-886`), the minigun's (`tf_weapon_minigun.cpp:1019-1037`) and the
        /// revolver's (`tf_weapon_revolver.cpp:187-201`) over it.
        /// </summary>
        /// <remarks>
        /// *Not ported:* `panic_attack_negative`, which scales by the health the list does not hold; no item in the shipped
        /// schema carries it (read 2026-12-25).
        /// </remarks>
        private float WeaponSpread()
        {
            float spread = OnWeapon("mult_spread_scale", _script.Primary.Spread);
            if (TfAmmo.CarryingRuneType(Conditions) == TfAmmo.RunePrecision)
            {
                spread *= _minigun ? 0.4f : 0.1f;
            }

            if (_consecutiveShots != 0 && OnWeapon("mult_spread_scales_consecutive", 0f) is not 0f)
            {
                spread *= TfGameMovement.RemapValClamped(_consecutiveShots, 1f, 5f, 1.125f, 1.5f);
            }

            if (_minigun)
            {
                // `GetWindUpDuration` and `GetFiringDuration` are 0 at -1 (`tf_weapon_minigun.h:97-98`).
                float wound = _unpredicted.StartedWindUpAt is { } windUp ? _now - windUp : 0f;
                float firing = _unpredicted.StartedFiringAt is { } started ? _now - started : 0f;
                float spun = Math.Max(wound - MinigunSpinUpTime, firing);
                if (spun < MinigunPenaltyPeriod)
                {
                    spread *= TfGameMovement.RemapValClamped(spun, 0f, MinigunPenaltyPeriod, 1.5f, 1f);
                }
            }
            else if (_className == "CTFRevolver" && Int(OnWeapon("set_weapon_mode", 0f)) == 1)
            {
                spread = TfGameMovement.RemapValClamped(_now - _local.LastAccuracyCheck, 1f, 0.5f, 0f, spread);
            }

            return spread;
        }

        /// <summary>`CTFWeaponBaseGun::GetAmmoPerShot` (`:455-471`): 0 for an energy weapon.</summary>
        private int AmmoPerShot()
        {
            if (_energy)
            {
                return 0;
            }

            int hooked = Int(OnWeapon("mod_ammo_per_shot", 0f));
            return hooked > 0 ? hooked : _script.Primary.AmmoPerShot;
        }

        /// <summary>`CBaseCombatWeapon::HasAmmo` (`basecombatweapon_shared.cpp`).</summary>
        private bool HasAmmo() =>
            (_sent.PrimaryAmmoType == -1 && _sent.SecondaryAmmoType == -1) || (_script.ItemFlags & TfWeaponScript.SelectOnEmpty) != 0
            || _sent.Clip1 > 0 || AmmoCount(_sent.PrimaryAmmoType) != 0 || _sent.Clip2 > 0 || AmmoCount(_sent.SecondaryAmmoType) != 0;

        /// <summary>`CTFWeaponBaseGun::HasPrimaryAmmo` (`:413-425`) without metal, over `CBaseCombatWeapon::HasPrimaryAmmo` (`:1249-1277`).</summary>
        private bool HasPrimaryAmmo() => (UsesClipsForAmmo1() && _sent.Clip1 > 0) || AmmoCount(_sent.PrimaryAmmoType) > 0;

        /// <summary>`CBaseCombatWeapon::HandleFireOnEmpty` (`:1823-1840`).</summary>
        private void HandleFireOnEmpty()
        {
            if (_local.FireOnEmpty)
            {
                ReloadOrSwitchWeapons();
                _local.FireDuration = 0f;
                return;
            }

            if (_local.NextEmptySoundTime < _now)
            {
                WeaponSound("empty");
                _local.NextEmptySoundTime = _now + 0.5f;
            }

            _local.FireOnEmpty = true;
        }

        /// <summary>`CBaseCombatWeapon::ReloadOrSwitchWeapons` (`:1376-1409`).</summary>
        private bool ReloadOrSwitchWeapons()
        {
            _local.FireOnEmpty = false;
            if (!HasAnyAmmo() && _sent.NextPrimaryAttack < _now && _sent.NextSecondaryAttack < _now)
            {
                // `SwitchToNextBestWeapon`.
                return (_script.ItemFlags & TfWeaponScript.NoAutoSwitchEmpty) == 0 && Refuse();
            }

            return UsesClipsForAmmo1() && !_autoFires && _sent.Clip1 == 0 && (_script.ItemFlags & TfWeaponScript.NoAutoReload) == 0
                && _sent.NextPrimaryAttack < _now && _sent.NextSecondaryAttack < _now && Reload();
        }

        /// <summary>`CTFWeaponBase::CheckReload` (`tf_weaponbase.cpp:6466-6504`): `CBaseCombatWeapon::CheckReload` (`:2140-2192`).</summary>
        private void CheckReload()
        {
            if (_energy)
            {
                CheckRecharge();
                return;
            }

            if (!_local.InReload || _sent.NextPrimaryAttack > _now)
            {
                return;
            }

            if (!_local.ReloadsSingly)
            {
                FinishReload();
                _sent.NextPrimaryAttack = _now;
                _sent.NextSecondaryAttack = _now;
                _local.InReload = false;
                return;
            }

            if ((_buttons.Buttons & (InAttack | InAttack2)) != 0 && _sent.Clip1 > 0)
            {
                _local.InReload = false;
            }
            else if (AmmoCount(_sent.PrimaryAmmoType) <= 0)
            {
                FinishReload();
            }
            else if (_sent.Clip1 < MaxClip1())
            {
                _sent.Clip1++;
                RemoveAmmo(1, _sent.PrimaryAmmoType);
                Reload();
            }
            else
            {
                FinishReload();
                _sent.NextPrimaryAttack = _now;
                _sent.NextSecondaryAttack = _now;
            }
        }

        /// <summary>`CTFWeaponBase::CheckReload`'s branch for an energy weapon (`tf_weaponbase.cpp:6466-6497`).</summary>
        private void CheckRecharge()
        {
            if (_sent.Energy < ShotCost())
            {
                Reload();
                return;
            }

            if (!_local.InReload || _sent.NextPrimaryAttack > _now)
            {
                return;
            }

            if ((_buttons.Buttons & (InAttack | InAttack2)) != 0)
            {
                _local.InReload = false;
            }
            else if (Recharges)
            {
                Reload();
            }
            else
            {
                _local.InReload = false;
                _sent.NextPrimaryAttack = _now;
                _sent.NextSecondaryAttack = _now;
            }
        }

        /// <summary>
        /// `CTFScatterGun::FinishReload` (`tf_weapon_shotgun.cpp:414-428`), which calls no base; else `CTFWeaponBase::FinishReload`
        /// (`tf_weaponbase.cpp:6434-6461`) over `CBaseCombatWeapon::FinishReload` (`basecombatweapon_shared.cpp:2197-2224`).
        /// </summary>
        private void FinishReload()
        {
            if (ScatterGuns.Contains(_className))
            {
                if (UsesClipsForAmmo1() && !_local.ReloadsSingly)
                {
                    _sent.Clip1 += Math.Min(MaxClip1() - _sent.Clip1, AmmoCount(_sent.PrimaryAmmoType));

                    // "Takes a whole clip worth of ammo to reload, causing us to lose whatever was chambered."
                    RemoveAmmo(MaxClip1(), _sent.PrimaryAmmoType);
                }

                return;
            }

            if (UsesClipsForAmmo1())
            {
                int primary = Math.Min(MaxClip1() - _sent.Clip1, AmmoCount(_sent.PrimaryAmmoType));
                _sent.Clip1 += primary;
                RemoveAmmo(primary, _sent.PrimaryAmmoType);
            }

            if (_script.MaxClip2 != -1)
            {
                int secondary = Math.Min(_script.MaxClip2 - _sent.Clip2, AmmoCount(_sent.SecondaryAmmoType));
                _sent.Clip2 += secondary;
                RemoveAmmo(secondary, _sent.SecondaryAmmoType);
            }

            if (_local.ReloadsSingly)
            {
                _local.InReload = false;
            }

            // `last_shot_crits` adds or removes `TF_COND_CRITBOOSTED` on the player.
            if (WeaponHook("last_shot_crits"))
            {
                Refuse();
            }
        }

        /// <summary>`CTFWeaponBase::AbortReload` (`:1841-1853`) over `CBaseCombatWeapon::AbortReload` (`:2229-2235`).</summary>
        private void AbortReload()
        {
            _local.InReload = false;
            _sent.ReloadMode = ReloadStart;
        }

        /// <summary>`CTFScatterGun::Reload`'s attribute, then `CTFWeaponBase::Reload` (`tf_weaponbase.cpp:1800-1836`).</summary>
        private bool Reload()
        {
            // `CTFPipebombLauncher::Reload` refuses while charging (`tf_weapon_pipebomblauncher.cpp:643-649`), and so does the
            // bow, its subclass. `CTFCompoundBow::Reload`'s wait for the next attack (`tf_weapon_compound_bow.cpp:621-626`)
            // is met already: every caller here asks it first.
            if ((_sticky || _bow) && _sent.ChargeBeginTime > 0f)
            {
                return false;
            }

            if (ScatterGuns.Contains(_className) && Int(OnWeapon("set_scattergun_no_reload_single", 0f)) == 1)
            {
                _local.ReloadsSingly = false;
            }

            _consecutiveShots = 0;

            if (Recharges)
            {
                return ReloadSingly();
            }

            if (_sent.ReloadMode == ReloadStart && (AmmoCount(_sent.PrimaryAmmoType) <= 0 || (!_overloads && Loaded >= MaxClip1())))
            {
                return false;
            }

            if (_local.ReloadsSingly)
            {
                return ReloadSingly();
            }

            DefaultReload(MaxClip1(), _script.MaxClip2, "ACT_VM_RELOAD");
            return true;
        }

        /// <summary>`CTFWeaponBase::ReloadSingly` (`:1935-2095`).</summary>
        private bool ReloadSingly()
        {
            if (_sent.NextPrimaryAttack > _now)
            {
                return false;
            }

            // "Force attack if we try to reload when we have ammo in the clip" (`:1945-1957`).
            if (_autoFires && _sent.Clip1 > 0 && _sent.ReloadMode == ReloadStart)
            {
                PrimaryAttack();
                _local.FiringWholeClip = true;
                return false;
            }

            // `auto_fires_when_full` fires instead.
            if (WeaponHook("auto_fires_when_full") && (_sent.Clip1 == MaxClip1() || AmmoCount(_sent.PrimaryAmmoType) <= 0))
            {
                return !Refuse();
            }

            switch (_sent.ReloadMode)
            {
                case ReloadStart:
                    SetReloadTimer(SendWeaponAnim("ACT_RELOAD_START") ? SequenceDuration() : _script.Primary.TimeReloadStart);
                    _sent.ReloadMode = Reloading;
                    return true;
                case Reloading:
                    if (_sent.TimeWeaponIdle > _now)
                    {
                        return false;
                    }

                    // A grenade launcher's loop is its script's time (`tf_weaponbase.cpp:2013-2021`).
                    _sent.ReloadedThroughAnimEvent = false;
                    float loop = _script.Primary.TimeReload;
                    if (SendWeaponAnim("ACT_VM_RELOAD") && _className != "CTFGrenadeLauncher")
                    {
                        loop = SequenceDuration();
                    }

                    SetReloadTimer(loop);
                    ReloadSound();
                    _sent.ReloadMode = ReloadingContinue;
                    return true;
                case ReloadingContinue:
                    if (_sent.TimeWeaponIdle > _now)
                    {
                        return false;
                    }

                    // The overload's misfire is the server's (`CheckReloadMisfire`, `tf_weapon_rocketlauncher.cpp:251-280`), so an
                    // overloading client goes on loading into a full clip.
                    IncrementAmmo();
                    bool full = _energy ? !Recharges : !_overloads && (_sent.Clip1 == MaxClip1() || AmmoCount(_sent.PrimaryAmmoType) <= 0);
                    _sent.ReloadMode = full ? ReloadFinish : Reloading;
                    return true;
                default:
                    SendWeaponAnim("ACT_RELOAD_FINISH");
                    _sent.ReloadMode = ReloadStart;
                    return true;
            }
        }

        /// <summary>
        /// `if ( ShouldPlayClientReloadSound() ) WeaponSound( RELOAD )` (`:2030-2036`, `:2210-2216`): true for
        /// `CTFPistol_ScoutPrimary`, `CTFFlareGun`, `CTFParticleCannon`, `CTFRaygun` and what derives from them
        /// (`tf_weapon_pistol.h:88`, `tf_weapon_flaregun.h:95`, `tf_weapon_particle_cannon.h:77`, `tf_weapon_raygun.h:68`).
        /// The rest sound by their view model's animation.
        /// </summary>
        private void ReloadSound()
        {
            // The Cow Mangler's last fifth has a sound of its own (`GetShootSound`, `tf_weapon_particle_cannon.cpp:481-493`).
#pragma warning disable S1244 // `(Energy_GetEnergy()+Energy_GetRechargeCost()) == Energy_GetMaxEnergy()`
            bool last = _className == "CTFParticleCannon" && _sent.Energy + ShotCost() == MaxEnergy();
#pragma warning restore S1244
            if (last)
            {
                _sounds.Add(new OwnSound(_weapon.Index, "reload", "Weapon_CowMangler.ReloadFinal"));
            }
            else if (_energy || _className is "CTFPistol_ScoutPrimary" or "CTFFlareGun")
            {
                WeaponSound("reload");
            }
        }

        /// <summary>`CTFWeaponBase::IncrementAmmo` (`:2097-2117`).</summary>
        private void IncrementAmmo()
        {
            if (_energy)
            {
                // `Energy_Recharge` (`:6416-6426`), whose cost is the shot's for each class.
                if (!_sent.ReloadedThroughAnimEvent)
                {
                    _sent.Energy = Math.Min(_sent.Energy + ShotCost(), MaxEnergy());
                }

                return;
            }

            if (!_sent.ReloadedThroughAnimEvent && AmmoCount(_sent.PrimaryAmmoType) > 0 && _sent.Clip1 < MaxClip1())
            {
                _sent.Clip1++;
                RemoveAmmo(1, _sent.PrimaryAmmoType);
            }
        }

        /// <summary>
        /// `CTFWeaponBase::DefaultReload` (`:2195-2243`), and `CTFRevolver`'s, which does not reload a cloaked spy's or a
        /// raised feign-death watch's (`tf_weapon_revolver.cpp:58-78`).
        /// </summary>
        private void DefaultReload(int clipSize1, int clipSize2, string activity)
        {
            if (_className == "CTFRevolver"
                && ((_player.PlayerClass == ClassSpy && Conditions.Has(PlayerConditions.Stealthed)) || _player.FeignDeathReady))
            {
                return;
            }

            bool reloadPrimary = NeedsReloadForAmmo1(clipSize1);
            bool reloadSecondary = _script.MaxClip2 != -1 && Math.Min(clipSize2 - _sent.Clip2, AmmoCount(_sent.SecondaryAmmoType)) != 0;
            if (!reloadPrimary && !reloadSecondary)
            {
                return;
            }

            ReloadSound();

            // "We consider the reload finished 0.2 sec before the anim is".
            float reloadTime;
            if (SendWeaponAnim(activity))
            {
                // `SequenceDuration() - 0.2`, a double, then stored as a float.
                reloadTime = (float)(SequenceDuration() - 0.2);
            }
            else
            {
                reloadTime = reloadSecondary ? _script.Secondary.TimeReload : _script.Primary.TimeReload;
            }

            SetReloadTimer(reloadTime);
            _local.InReload = true;
        }

        /// <summary>`CTFWeaponBase::SetReloadTimer` (`:2266-2345`).</summary>
        private void SetReloadTimer(float reloadTime)
        {
            float baseReloadTime = reloadTime;
            reloadTime = OnWeapon("mult_reload_time", reloadTime);
            reloadTime = OnWeapon("mult_reload_time_hidden", reloadTime);
            reloadTime = OnWeapon("fast_reload", reloadTime);
            reloadTime = OnPlayer("hwn_mult_reload_time", reloadTime);

            int rune = TfAmmo.CarryingRuneType(Conditions);
            if (rune == TfAmmo.RuneHaste)
            {
                reloadTime *= Conditions.Has(TfAmmo.PowerupModeDominant) ? 0.50f : 0.20f;
            }
            else if (rune == TfAmmo.RuneKing || Conditions.Has(TfAmmo.KingBuffed))
            {
                reloadTime *= 0.75f;
            }

            if (_player.NumHealers == 1)
            {
                reloadTime = OnPlayer("mult_reload_time_while_healed", reloadTime);
            }

            reloadTime = Math.Max(reloadTime, 0.00001f);
            SetViewModelsPlaybackRate(baseReloadTime / reloadTime);

            _sent.ReloadPriorNextFire = _sent.NextPrimaryAttack;
            float time = _now + reloadTime;
            _playerSent.NextAttack = time;
            _sent.NextPrimaryAttack = Math.Max(time, _sent.ReloadPriorNextFire);
            _sent.TimeWeaponIdle = time;
        }

        /// <summary>`GetViewModel( 0 )` and `( 1 )`'s `SetPlaybackRate`, sent at the commit.</summary>
        private void SetViewModelsPlaybackRate(float rate)
        {
            foreach (ClientEntity? viewModel in (ClientEntity?[])[ViewModelOf(_list, _player, 0), ViewModelOf(_list, _player, 1)])
            {
                if (viewModel is not null)
                {
                    _viewModelSends.Add(() => viewModel.PlaybackRate = rate);
                }
            }
        }

        /// <summary>`CTFWeaponBase::ReloadSinglyPostFrame` (`:2657-2674`).</summary>
        private void ReloadSinglyPostFrame()
        {
            if (_sent.TimeWeaponIdle > _now)
            {
                return;
            }

            if (_energy || (!_autoFires && _sent.Clip1 == 0 && AmmoCount(_sent.PrimaryAmmoType) > 0) || _sent.ReloadMode != ReloadStart)
            {
                Reload();
            }
        }

        /// <summary>`CTFWeaponBase::WeaponIdle` (`:2758-2796`), with `WeaponShouldBeLowered` (`:2679-2690`).</summary>
        private void WeaponIdle()
        {
            // `CTFPipebombLauncher::WeaponIdle` (`tf_weapon_pipebomblauncher.cpp:251-273`), the bow's: a release launches and does not idle.
            // It asks for no button held, which its callers have.
            if (_bow && BowReleased())
            {
                BowLaunch();
                return;
            }

            int ideal = _unpredicted.IdealActivity;
            bool lowered = _sent.Lowered && (ideal == ActVmIdleLowered || ideal == ActVmIdle || ideal == ActVmIdleToLowered || ideal == ActVmLoweredToIdle);
            if (lowered)
            {
                if ((_local.Activity != ActVmIdleLowered && _local.Activity != ActVmIdleToLowered && _local.Activity != ActTransition)
                    || _now > _sent.TimeWeaponIdle)
                {
                    SendWeaponAnim("ACT_VM_IDLE_LOWERED");
                }
            }
            else if (_local.Activity == ActVmIdleLowered)
            {
                SendWeaponAnim("ACT_VM_IDLE");
            }
            else if (_now > _sent.TimeWeaponIdle)
            {
                if (!(_local.ReloadsSingly && _sent.ReloadMode != ReloadStart))
                {
                    SendWeaponAnim("ACT_VM_IDLE");
                    _sent.TimeWeaponIdle = _now + SequenceDuration();
                }

                _consecutiveShots = 0;
            }
        }

        /// <summary>
        /// `CTFWeaponBase::SendWeaponAnim` (`:783-814`) with no inspect, `CBaseCombatWeapon::SendWeaponAnim` (`:1213-1229`)
        /// and `SetIdealActivity` (`:2393-2427`).
        /// </summary>
        private bool SendWeaponAnim(string activity)
        {
            if (_refused)
            {
                return false;
            }

            // `CTFKnife::SendWeaponAnim` (`tf_weapon_knife.cpp:697-716`): a raised hand idles as a backstab idle.
            if (_knife && _sent.ReadyToBackstab && activity is "ACT_VM_IDLE" or "ACT_ITEM1_VM_IDLE" or "ACT_ITEM2_VM_IDLE")
            {
                activity = "ACT_BACKSTAB_VM_IDLE";
            }

            if (_bow)
            {
                activity = BowActivity(activity);
            }

            // `CTFBat_Wood::SendWeaponAnim` (`tf_weapon_bat.cpp:543-592`): a ball in hand asks for the `_SPECIAL` activity.
            if (_sandman && AmmoCount(TfWeaponData.AmmoGrenades1) > 0)
            {
                activity = ViewModelActivities.Special(activity);
            }

            ItemSchema? schema = _owner._items;
            int? definition = _item.DefinitionIndex;
            int animSlot = definition is { } slot && schema is not null ? schema.AnimSlot(slot) : -1;

            // `CTFDecapitationMeleeWeaponBase` maps a demoman's activity first (`tf_weapon_sword.cpp:89-151`); outside the
            // hands no internal translation runs (`econ_entity.cpp:333-346`), which `Translate` returns unchanged.
            bool attaches = definition is { } hands && schema?.AttachesToHands(hands) is true;

            // `CTFBuffItem::TranslateViewmodelHandActivityInternal` (`tf_weapon_buff_item.cpp:381-425`) raises the flag on an
            // idle while `m_bPlayingHorn`, neither sent nor predicted (`:28-34`), so the idle refuses. Its `ACT_ITEM1_` map
            // reaches no other activity this port sends: a lowered frame stops before the idle, a switch refuses. So all
            // refuse in the hands.
            if (_buffItem && attaches)
            {
                return !Refuse();
            }

            string asked = Decapitation.Contains(_className) && _player.PlayerClass == ClassDemoman
                ? ViewModelActivities.ForDemomanDecapitation(activity, animSlot)
                : activity;
            string translated = ViewModelActivities.Translate(
                attaches ? asked : activity,
                attaches,
                definition is { } overridden && schema is not null ? name => schema.ActivityOverride(overridden, _player.Team, name) : null,
                _className == "CTFPistol_ScoutSecondary" ? 1 : _owner._scripts.WeaponType(_className, _player.PlayerClass) ?? 0,
                animSlot);
            int ideal = SharedActivities.IndexOf(translated);
            if (ideal < 0)
            {
                return !Refuse();
            }

            // `SelectWeightedSequence` draws its roll from `SharedRandomInt` in prediction (`animation.cpp:311-314`).
            long total = _facts.ActivityTotalWeight(translated);
            int roll = total > 0 ? SharedRandom.RandomInt(_seed, "SelectWeightedSequence", 0, (int)total - 1) : 0;
            int idealSequence = _facts.SelectWeightedSequence(translated, _sequence, (ulong)roll);
            if (idealSequence == -1)
            {
                return false;
            }

            _unpredicted = _unpredicted with { IdealActivity = ideal };
            int next = _facts.FindTransitionSequence(_sequence, idealSequence);
            bool visible = ViewModelOf(_list, _player, 0) is { } viewModel && (viewModel.Effects & EffectNoDraw) == 0;
            // Through a transition sequence the activity is `ACT_TRANSITION`, which only `MaintainIdealActivity` in the
            // active `ItemPreFrame` moves on once the view model's sequence ends (`basecombatweapon_shared.cpp:1642-1644`,
            // `:2370-2386`): not ported (B947).
            if (ideal != ActVmDraw && visible && next != idealSequence)
            {
                return !Refuse();
            }

            _local.Activity = ideal;
            _sequence = idealSequence;

            SendViewModelAnim(_sequence);
            _sent.TimeWeaponIdle = _now + SequenceDuration();
            return true;
        }

        /// <summary>`CBaseCombatWeapon::SendViewModelAnim` (`:1113-1136`), less `SetViewModel`.</summary>
        private void SendViewModelAnim(int sequence)
        {
            if (sequence >= 0 && ViewModelOf(_list, _player, 0) is { } viewModel)
            {
                float now = _now;
                _viewModelSends.Add(() => viewModel.SendViewModelMatchingSequence(sequence, now));
            }
        }

        /// <summary>`SequenceDuration()` of the weapon's sequence.</summary>
        private float SequenceDuration() => _facts.SequenceDuration(_sequence, []);

        /// <summary>The held weapon's `CheckEffectBarRegen`.</summary>
        private void CheckEffectBarRegen() => _sent.EffectBarRegenTime = EffectBarRegen(_sent, _item);

        /// <summary>
        /// Every other weapon's `ItemHolsterFrame` (`tf_weaponbase.cpp:2647-2652`), from `CBasePlayer::ItemPreFrame`
        /// (`baseplayer_shared.cpp:161-180`), whatever the held weapon's next attack.
        /// </summary>
        private void HolsterFrames()
        {
            foreach (ClientEntity weapon in _weapons)
            {
                if (weapon != _weapon && weapon.Item is { } item && weapon.Weapon.EffectBarRegenTime is not 0f)
                {
                    float regen = EffectBarRegen(weapon.Weapon, item);
                    _viewModelSends.Add(() => weapon.Weapon.EffectBarRegenTime = regen);
                }
            }
        }

        /// <summary>
        /// `CheckEffectBarRegen` and the client's `EffectBarRegenFinished` (`tf_weaponbase.cpp:6544-6590`): the timer stops with his
        /// ammo at its most, or past its time, when the client starts it again only if the one more the server will give still leaves
        /// him short. The ammo itself is the server's.
        /// </summary>
        /// <param name="sent">The weapon's fields.</param>
        /// <param name="item">Its item.</param>
        /// <returns>`m_flEffectBarRegenTime` after it.</returns>
        private float EffectBarRegen(WeaponSent sent, SceneItem item)
        {
            if (sent.EffectBarRegenTime is 0f)
            {
                return 0f;
            }

            // `GetEffectBarAmmo`: the primary's, but a ball's for the bats that hit one (`tf_weapon_bat.h:92`).
            int type = item.ClassName is "CTFBat_Wood" or "CTFBat_Giftwrap" ? TfWeaponData.AmmoGrenades1 : sent.PrimaryAmmoType;
            int count = AmmoCount(type), most = MaxAmmo(type);
            if (count == most)
            {
                return 0f;
            }

            if (sent.EffectBarRegenTime >= _now)
            {
                return sent.EffectBarRegenTime;
            }

            return count + 1 < most ? _now + EffectBarRechargeTime(item) : 0f;
        }

        /// <summary>
        /// `GetEffectBarRechargeTime` (`tf_weaponbase.h:629`) over each class's `InternalGetEffectBarRechargeTime`
        /// (`tf_weapon_bat.h:91`, `tf_weapon_jar.h:59`, `:120`, `tf_weapon_lunchbox.h:113`, `tf_weapon_throwable.cpp:107-114`).
        /// </summary>
        private float EffectBarRechargeTime(SceneItem item)
        {
            float most = item.ClassName switch
            {
                "CTFBat_Wood" or "CTFBat_Giftwrap" => 10f,
                "CTFJar" or "CTFJarMilk" => 20.1f,
                "CTFCleaver" => 5.1f,
                "CTFLunchBox_Drink" => 30f,
                "CTFThrowable" => _owner.OnItem(_player, item, "throwable_recharge_time", 0f) is not 0f and float own ? own : 10f,
                _ => 0f,
            };
            return _owner.OnItem(_player, item, "effectbar_recharge_rate", most);
        }

        /// <summary>`CTFPlayer::GetMaxAmmo`.</summary>
        private int MaxAmmo(int ammoType) => TfAmmo.MaxAmmo(Conditions, _player.PlayerClass, ammoType, _owner._scripts, _onPlayer ??= OnPlayer);

        /// <summary><see cref="OnPlayer"/> as a delegate, made once a command at most.</summary>
        private Func<string, float, float>? _onPlayer;

        /// <summary>`CTFWeaponBase::NeedsReloadForAmmo1` (`:2154-2170`).</summary>
        private bool NeedsReloadForAmmo1(int clipSize1) =>
            UsesClipsForAmmo1() && Math.Min(clipSize1 - _sent.Clip1, AmmoCount(_sent.PrimaryAmmoType)) != 0;

        /// <summary>`CBaseCombatWeapon::HasAnyAmmo` (`basecombatweapon_shared.cpp:1239-1247`) and its halves.</summary>
        private bool HasAnyAmmo()
        {
            // `CTFWeaponBase::UsesPrimaryAmmo` is false for an energy weapon (`tf_weaponbase.cpp:640-646`).
            if ((_energy || _sent.PrimaryAmmoType < 0) && _sent.SecondaryAmmoType < 0)
            {
                return true;
            }

            // A gun fed on metal has none short of a shot's (`CTFWeaponBaseGun::HasPrimaryAmmo`, `tf_weaponbase_gun.cpp:413-422`).
            bool starved = !_melee && _sent.PrimaryAmmoType == TfWeaponData.AmmoMetal && AmmoCount(TfWeaponData.AmmoMetal) < AmmoPerShot();
            bool hasPrimary = !starved && ((UsesClipsForAmmo1() && _sent.Clip1 > 0) || AmmoCount(_sent.PrimaryAmmoType) > 0);
            bool hasSecondary = (_script.MaxClip2 != -1 && _sent.Clip2 > 0) || AmmoCount(_sent.SecondaryAmmoType) > 0;
            return hasPrimary || hasSecondary;
        }

        /// <summary>`UsesClipsForAmmo1`: the Wrangler's is false (`tf_weapon_laser_pointer.h`).</summary>
        private bool UsesClipsForAmmo1() => _className != "CTFLaserPointer" && MaxClip1() != -1;

        /// <summary>`Clip1()`, an energy weapon's charge (`tf_weaponbase.h:301`), where the rest of the base reads `m_iClip1` itself.</summary>
        private int Loaded => _energy ? (int)_sent.Energy : _sent.Clip1;

        /// <summary>`IsEnergyWeapon() &amp;&amp; !Energy_FullyCharged()`.</summary>
        private bool Recharges => _energy && _sent.Energy < MaxEnergy();

        private int MaxClip1() => _energy
            ? (int)MaxEnergy()
            : TfAmmo.MaxClip1(OnWeapon, _className, _script.MaxClip1, Conditions, _player.Decapitations);

        /// <summary>
        /// `Energy_GetMaxEnergy` (`tf_weaponbase.cpp:6356-6366`): whole shots of `ENERGY_WEAPON_MAX_CHARGE`, 20
        /// (`tf_weaponbase.h:254`), times the shot cost. `CALL_ATTRIB_HOOK_FLOAT` assigns its float to the int `iNumShots`
        /// (`attribute_manager.h:44-48`), which truncates rather than rounds.
        /// </summary>
        private float MaxEnergy()
        {
            float cost = ShotCost();
            return (int)OnWeapon("mult_clipsize_upgrade", (int)(EnergyMaxCharge / cost)) * cost;
        }

        /// <summary>
        /// `Energy_GetShotCost`: 5 for `CTFRaygun` and `CTFParticleCannon` (`tf_weapon_raygun.h`,
        /// `tf_weapon_particle_cannon.h`), the base's 4 for the Manmelter (`tf_weaponbase.h:509`).
        /// </summary>
        private float ShotCost() => _className is "CTFRaygun" or "CTFDRGPomson" or "CTFParticleCannon" ? RaygunShotCost : BaseShotCost;

        /// <summary>`GetAmmoCount`: 0 for an index outside the slots (`basecombatcharacter_shared.cpp:173`).</summary>
        private int AmmoCount(int ammoType) => ammoType is >= 0 and < ClientEntity.MaxAmmoSlots ? _playerSent.Ammo[ammoType] : 0;

        /// <summary>`RemoveAmmo` (`basecombatcharacter_shared.cpp:129`): nothing for no count, never below zero.</summary>
        private void RemoveAmmo(int count, int ammoType)
        {
            if (count <= 0 || ammoType is < 0 or >= ClientEntity.MaxAmmoSlots)
            {
                return;
            }

            AmmoCounts ammo = _playerSent.Ammo;
            ammo[ammoType] = Math.Max(ammo[ammoType] - count, 0);
            _playerSent.Ammo = ammo;
        }

        private bool WeaponHook(string attributeClass) => Int(OnWeapon(attributeClass, 0f)) != 0;

        private float OnWeapon(string attributeClass, float value) => _owner.OnItem(_player, _item, attributeClass, value);

        private float OnPlayer(string attributeClass, float value) =>
            _owner._hooks?.OnOwner(
                _player.OwnAttributes,
                _weapons.Select(static weapon => weapon.Item).OfType<SceneItem>(),
                attributeClass,
                value) ?? value;
    }
}
