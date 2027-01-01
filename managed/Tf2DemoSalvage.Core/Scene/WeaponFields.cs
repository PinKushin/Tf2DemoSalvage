using System;
using System.Numerics;
using System.Runtime.CompilerServices;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A TF weapon's predicted fields that are in its send table (`FTYPEDESC_INSENDTABLE`): `CBaseCombatWeapon`'s
/// (`basecombatweapon_shared.cpp`, `BEGIN_PREDICTION_DATA`) and `CTFWeaponBase`'s (`tf_weaponbase.cpp:231-248`). All but
/// `m_iState`, `m_bLowered`, `m_iReloadMode`, `m_bReloadedThroughAnimEvent` and `m_flEnergy` are sent to the owner alone
/// (`DT_LocalWeaponData`, `DT_LocalActiveWeaponData`, `DT_LocalTFWeaponData`), so only the recorder's weapons hold them.
/// </summary>
/// <param name="NextPrimaryAttack">`m_flNextPrimaryAttack`.</param>
/// <param name="NextSecondaryAttack">`m_flNextSecondaryAttack`.</param>
/// <param name="TimeWeaponIdle">`m_flTimeWeaponIdle`.</param>
/// <param name="Clip1">`m_iClip1`, -1 for a weapon without a clip (`SendPropIntWithMinusOneFlag` sends it plus one).</param>
/// <param name="Clip2">`m_iClip2`, likewise.</param>
/// <param name="PrimaryAmmoType">`m_iPrimaryAmmoType`, -1 for none.</param>
/// <param name="SecondaryAmmoType">`m_iSecondaryAmmoType`, -1 for none.</param>
/// <param name="State">`m_iState`: `WEAPON_NOT_CARRIED`, `WEAPON_IS_CARRIED_BY_PLAYER` or `WEAPON_IS_ACTIVE`.</param>
/// <param name="Lowered">`m_bLowered`.</param>
/// <param name="ReloadMode">`m_iReloadMode`.</param>
/// <param name="ReloadedThroughAnimEvent">`m_bReloadedThroughAnimEvent`.</param>
/// <param name="LastCritCheckTime">`m_flLastCritCheckTime`.</param>
/// <param name="ReloadPriorNextFire">`m_flReloadPriorNextFire`.</param>
/// <param name="Energy">`m_flEnergy`.</param>
/// <param name="EffectBarRegenTime">`m_flEffectBarRegenTime`.</param>
/// <param name="ChargeBeginTime">
/// A pipebomb launcher's (and so a bow's) `m_flChargeBeginTime`, predicted (`tf_weapon_pipebomblauncher.cpp:59-63`) and sent
/// to its owner alone (`DT_PipebombLauncherLocalData`, `:40-48`); a flamethrower's, predicted and sent to everyone
/// (`DT_WeaponFlameThrower`, `tf_weapon_flamethrower.cpp:198-219`); a flare gun's, sent and not predicted
/// (`DT_WeaponFlareGun`, `tf_weapon_flaregun.cpp:26-35`); a particle cannon's, likewise (`DT_ParticleCannon`,
/// `tf_weapon_particle_cannon.cpp`); 0, the constructors', for any other class.
/// </param>
/// <param name="WeaponState">
/// A minigun's `m_iWeaponState`, `MinigunState_t` (`tf_weapon_minigun.h:27-35`): predicted (`tf_weapon_minigun.cpp:56-60`)
/// and sent to everyone (`DT_WeaponMinigun`, `:44-54`); a flamethrower's, `FlameThrowerState_t`, likewise
/// (`DT_WeaponFlameThrower`, `tf_weapon_flamethrower.cpp:198-219`); 0, idle in both, for any other class.
/// </param>
/// <param name="ChargedDamage">
/// A sniper rifle's `m_flChargedDamage`, predicted and sent to its owner alone (`DT_SniperRifleLocalData`,
/// `tf_weapon_sniperrifle.cpp:59-65`, `:75-82`); 0, the constructor's (`:148`), for any other class.
/// </param>
/// <param name="Healing">
/// A medigun's `m_bHealing`, predicted and sent to everyone (`DT_WeaponMedigun`, `tf_weapon_medigun.cpp:146-190`); false at
/// `WeaponReset` (`:280`) and for any other class. Likewise the next four.
/// </param>
/// <param name="Attacking">A medigun's `m_bAttacking`.</param>
/// <param name="ChargeRelease">A medigun's `m_bChargeRelease`: an übercharge draining.</param>
/// <param name="ChargeLevel">
/// A medigun's `m_flChargeLevel`, 0 to 1, sent in full to its owner (`DT_LocalTFWeaponMedigunData`) and at 12 bits to
/// everyone else (`DT_TFWeaponMedigunDataNonLocal`, `:124-141`).
/// </param>
/// <param name="HealingTarget">A medigun's `m_hHealingTarget`, resolved; null for none.</param>
/// <param name="NoFire">
/// A bow's `m_bNoFire`, predicted and sent to everyone (`DT_WeaponCompoundBow`, `tf_weapon_compound_bow.cpp:31-46`): set
/// as a drawn arrow is lowered, until both attack buttons are up. False at construction (`:70`) and for any other class.
/// </param>
/// <param name="ReadyToBackstab">
/// A knife's `m_bReadyToBackstab`, predicted and sent (`DT_TFWeaponKnife`, `tf_weapon_knife.cpp:30-48`): the hand raised
/// for a backstab. False at construction (`:64`) and for any other class.
/// </param>
/// <param name="DetonateTime">
/// A grenade launcher's `m_flDetonateTime`, predicted and sent (`DT_WeaponGrenadeLauncher`,
/// `tf_weapon_grenadelauncher.cpp:50-67`): the Loose Cannon's lit fuse, 0 when unlit (`ResetDetonateTime`, `:549-556`).
/// </param>
/// <param name="FirstHit">
/// The Hot Hand's `m_bFirstHit`, predicted and sent (`DT_TFWeaponSlap`, `tf_weapon_slap.cpp:34-50`): the next smack is
/// the slap's first, which schedules its second (`:146-156`). False for any other class.
/// </param>
/// <param name="Charging">
/// The Classic's `m_bCharging`, predicted and sent (`DT_TFSniperRifleClassic`, `tf_weapon_sniperrifle.cpp`): the attack button
/// held down since the charge began; false at `WeaponReset` and for any other class.
/// </param>
/// <param name="InitLaunchTime">
/// The Thermal Thruster's `m_flInitLaunchTime`, predicted and sent (`DT_TFWeaponRocketPack`, `tf_weapon_rocketpack.cpp:34-56`):
/// when the launch was asked for, 0 when none is waiting.
/// </param>
/// <param name="LaunchTime">The Thermal Thruster's `m_flLaunchTime`, likewise: when a pre-launched pack fires, 0 when none.</param>
/// <param name="ToggleEndTime">
/// The Thermal Thruster's `m_flToggleEndTime`, likewise: `IsInTransition` while at or above 0. The constructor's -1
/// (`:81-99`) arrives on the wire; a weapon that never sends it reads 0.
/// </param>
/// <param name="LastFireTime">`m_flLastFireTime`, which the next shot's first bullet reads (B945).</param>
public record struct WeaponSent(
    float NextPrimaryAttack,
    float NextSecondaryAttack,
    float TimeWeaponIdle,
    int Clip1,
    int Clip2,
    int PrimaryAmmoType,
    int SecondaryAmmoType,
    int State,
    bool Lowered,
    int ReloadMode,
    bool ReloadedThroughAnimEvent,
    float LastCritCheckTime,
    float ReloadPriorNextFire,
    float Energy,
    float EffectBarRegenTime,
    float ChargeBeginTime = 0f,
    int WeaponState = 0,
    float ChargedDamage = 0f,
    bool Healing = false,
    bool Attacking = false,
    bool ChargeRelease = false,
    float ChargeLevel = 0f,
    int? HealingTarget = null,
    bool NoFire = false,
    bool ReadyToBackstab = false,
    float DetonateTime = 0f,
    bool FirstHit = false,
    bool Charging = false,
    float InitLaunchTime = 0f,
    float LaunchTime = 0f,
    float ToggleEndTime = 0f,
    float LastFireTime = 0f)
{
    /// <summary>
    /// `CPredictionCopy`'s compare of the networked fields (`predictioncopy.cpp:900-934`): the times that have one within
    /// `TD_MSECTOLERANCE`, 0.001 (`basecombatweapon_shared.cpp:2578-2580`, `tf_weaponbase.cpp:238-246`), the rest exactly.
    /// </summary>
    /// <remarks>
    /// **Only `FTYPEDESC_INSENDTABLE` fields** (`predictioncopy.cpp:1053-1056`). Several fields are sent and predicted without the flag,
    /// so TF2 keeps its own value and calls no error on them: `m_flChargedDamage` and the Classic's `m_bCharging`
    /// (`tf_weapon_sniperrifle.cpp:80`, `:121`), and those declared with `DEFINE_FIELD`, which is `FTYPEDESC_SAVE` (`datamap.h:137`):
    /// `m_flDetonateTime`, `m_bFirstHit`, a minigun's `m_iWeaponState` and every `m_flChargeBeginTime` but the bow's, which declares it
    /// again with the flag (`tf_weapon_compound_bow.cpp:43`). *Not compared, though the engine does:* the fields this record does
    /// not hold (B946).
    /// </remarks>
    /// <param name="networked">What the packet left.</param>
    /// <param name="className">The weapon's class.</param>
    /// <returns>Whether nothing differs.</returns>
    public readonly bool Agrees(WeaponSent networked, string? className) =>
        (this with
        {
            ChargedDamage = networked.ChargedDamage,
            Charging = networked.Charging,
            DetonateTime = networked.DetonateTime,
            FirstHit = networked.FirstHit,
            WeaponState = className == "CTFMinigun" ? networked.WeaponState : WeaponState,
            ChargeBeginTime = className == "CTFCompoundBow" ? ChargeBeginTime : networked.ChargeBeginTime,
            NextPrimaryAttack = Within(NextPrimaryAttack, networked.NextPrimaryAttack),
            NextSecondaryAttack = Within(NextSecondaryAttack, networked.NextSecondaryAttack),
            TimeWeaponIdle = Within(TimeWeaponIdle, networked.TimeWeaponIdle),
            LastCritCheckTime = Within(LastCritCheckTime, networked.LastCritCheckTime),
            ReloadPriorNextFire = Within(ReloadPriorNextFire, networked.ReloadPriorNextFire),
            LastFireTime = Within(LastFireTime, networked.LastFireTime),
            EffectBarRegenTime = Within(EffectBarRegenTime, networked.EffectBarRegenTime),
        }) == networked;

    private static float Within(float predicted, float networked) => MathF.Abs(predicted - networked) <= 0.001f ? networked : predicted;
}

/// <summary>A TF weapon's predicted fields that are not in its send table, from the same two blocks.</summary>
/// <param name="InReload">`m_bInReload`.</param>
/// <param name="FireOnEmpty">`m_bFireOnEmpty`.</param>
/// <param name="NextEmptySoundTime">`m_flNextEmptySoundTime`.</param>
/// <param name="Activity">`m_Activity`.</param>
/// <param name="FireDuration">`m_fFireDuration`.</param>
/// <param name="InAttack">`m_bInAttack`.</param>
/// <param name="InAttack2">`m_bInAttack2`.</param>
/// <param name="CurrentAttackIsCrit">`m_bCurrentAttackIsCrit`.</param>
/// <param name="CurrentSeed">`m_iCurrentSeed`.</param>
/// <param name="ReloadsSingly">
/// `m_bReloadsSingly` (`basecombatweapon_shared.cpp:2604`), never sent: the class's constructor sets it, and the scattergun's
/// `Reload` clears it under an attribute (`tf_weapon_shotgun.cpp:299-307`).
/// </param>
/// <param name="UnzoomTime">
/// A sniper rifle's `m_flUnzoomTime` (`tf_weapon_sniperrifle.cpp:75-82`): when a zoomed shot unzooms. -1 at `Spawn`'s
/// `ResetTimers` (`:168-195`), which every weapon is given here; only the rifle reads it.
/// </param>
/// <param name="RezoomTime">A sniper rifle's `m_flRezoomTime`, likewise -1 at `Spawn`.</param>
/// <param name="RezoomAfterShot">A sniper rifle's `m_bRezoomAfterShot`, false at `Spawn`.</param>
/// <param name="CanChangeTarget">
/// A medigun's `m_bCanChangeTarget` (`tf_weapon_medigun.cpp:180`), the autoheal's latch on the attack button: true at
/// `WeaponReset` (`:286`), which every weapon is given here; only the medigun reads it.
/// </param>
/// <param name="ComboCount">
/// The Gunslinger's `m_iComboCount`, predicted and not sent (`tf_weapon_wrench.cpp:64-68`): hits in a row. 0 at
/// construction (`:379`) and for any other class.
/// </param>
/// <param name="LastComboHit">The Gunslinger's `m_flLastComboHit`, likewise: when the last hit of the combo landed.</param>
/// <param name="LastAccuracyCheck">
/// A revolver's `m_flLastAccuracyCheck`, predicted and not sent (`tf_weapon_revolver.cpp:30`): its last shot, which the
/// Ambassador's spread reads (`:187-201`). 0 at construction (`:51`) and for any other class.
/// </param>
/// <param name="FiringWholeClip">
/// `m_bFiringWholeClip` (`basecombatweapon_shared.cpp:2593`): the Beggar's Bazooka is firing what it loaded, until the clip is empty.
/// </param>
public record struct WeaponHeld(
    bool InReload,
    bool FireOnEmpty,
    float NextEmptySoundTime,
    int Activity,
    float FireDuration,
    bool InAttack,
    bool InAttack2,
    bool CurrentAttackIsCrit,
    int CurrentSeed,
    bool ReloadsSingly,
    float UnzoomTime = -1f,
    float RezoomTime = -1f,
    bool RezoomAfterShot = false,
    bool CanChangeTarget = true,
    int ComboCount = 0,
    float LastComboHit = 0f,
    float LastAccuracyCheck = 0f,
    bool FiringWholeClip = false);

/// <summary>
/// A weapon's fields outside its prediction data (`basecombatweapon_shared.cpp:2569-2617`, `tf_weaponbase.cpp:231-248`) and
/// its send table: the predicted commands write them and no restore puts them back.
/// </summary>
/// <param name="IdealActivity">`m_IdealActivity` (`SetIdealActivity`, `basecombatweapon_shared.cpp:2393-2427`).</param>
/// <param name="SmackTime">
/// A melee weapon's `m_flSmackTime` (`tf_weaponbase_melee.cpp:322`): -1 at `WeaponReset` (`:78`), and 0 here, which the
/// smack's `> 0` test reads the same (`:377`).
/// </param>
/// <param name="SecondaryAnimTime">
/// A flamethrower's `m_flSecondaryAnimTime`, the airblast's end (`tf_weapon_flamethrower.cpp:982`), 0 at construction (`:257`).
/// </param>
/// <param name="FiredBothAttacks">A flamethrower's `m_bFiredBothAttacks` (`tf_weapon_flamethrower.cpp:563-589`).</param>
/// <param name="WasTaunting">
/// A knife's `m_bWasTaunting` (`tf_weapon_knife.cpp:560-590`): the owner taunted on an earlier frame. False at
/// `ResetVars` (`:75-82`).
/// </param>
/// <param name="StartedFiringAt">A minigun's `m_flStartedFiringAt` (`tf_weapon_minigun.h:161`), its -1 as null: only its spread reads it.</param>
/// <param name="StartedWindUpAt">A minigun's `m_flStartedWindUpAt`, likewise.</param>
/// <param name="LastDenySoundTime">A sticky launcher's `m_flLastDenySoundTime` (`tf_weapon_pipebomblauncher.cpp:449-452`), 0 at construction.</param>
/// <param name="TossTick">The tick a thrown jar's `TossJarThink` waits for (`tf_weapon_jar.cpp:136`), or null for none.</param>
/// <param name="MinBurstUntil">A flamethrower's `m_flMinPrimaryAttackBurstTime` (`tf_weapon_flamethrower.cpp:591-593`, `:757-760`), its 0 as null.</param>
/// <param name="NextIdleRoll">A sword's `m_flNextIdleWavRoll` (`tf_weapon_sword.h:109`), null from the switch away until its next idle.</param>
/// <param name="IdleRollHeads">A sword's `m_iPrevWavDecap` (`tf_weapon_sword.h:110`): the heads it had at its last idle.</param>
/// <param name="PlayedBell">A sniper rifle's `m_bPlayedBell` (`tf_weapon_sniperrifle.cpp:144`): its full charge has been told of.</param>
/// <remarks>
/// Not kept, as nothing here reads them (D180): `m_iReloadStartClipAmount`, read only to pick the player's reload animation
/// event, and `m_nIdealSequence`, read only by `MaintainIdealActivity`, whose transition refuses (B947).
/// </remarks>
public readonly record struct WeaponUnpredicted(
    int IdealActivity, float SmackTime = 0f, float SecondaryAnimTime = 0f, bool FiredBothAttacks = false,
    bool WasTaunting = false, float? StartedFiringAt = null, float? StartedWindUpAt = null, float LastDenySoundTime = 0f, int? TossTick = null,
    float? MinBurstUntil = null, float? NextIdleRoll = null, int IdleRollHeads = 0, bool PlayedBell = false);

/// <summary>The game rules the weapons read (B862).</summary>
/// <param name="RoundState">`m_iRoundState`; `GR_STATE_TEAM_WIN` is 5.</param>
/// <param name="WinningTeam">`m_iWinningTeam`.</param>
/// <param name="PowerupMode">`m_bPowerupMode`.</param>
/// <param name="MatchGroup">`m_nMatchGroupType` (`tf_gamerules.cpp:1536`), `k_eTFMatchGroup_Invalid` (-1) unsent.</param>
/// <param name="Exists">
/// Whether a game rules proxy has been received: `TFGameRules()` is null without one, which `IsLoser` asks (`:13659`).
/// </param>
/// <param name="MannVsMachine">`m_bPlayingMannVsMachine` (`tf_gamerules.cpp:1517`).</param>
/// <param name="ForceUpgrades">`m_nForceUpgrades` (`tf_gamerules.cpp:1480`): 1 a map's logic turned upgrades off, 2 on, 0 the mode decides.</param>
/// <param name="MapHoliday">`m_nMapHolidayType` (`tf_gamerules.h:595`).</param>
/// <param name="ShowMatchSummary">`m_bShowMatchSummary` (`tf_gamerules.cpp:1540`).</param>
public readonly record struct GameRulesState(
    int RoundState, int WinningTeam, bool PowerupMode, int MatchGroup = -1, bool Exists = false, bool MannVsMachine = false, int ForceUpgrades = 0,
    int MapHoliday = 0, bool ShowMatchSummary = false)
{
    /// <summary>`GameModeUsesUpgrades()` (`tf_gamerules.cpp:2156`); `IsBountyMode()` is always false (`tf_gamerules.h:716`).</summary>
    public bool UsesUpgrades => Upgrades(ForceUpgrades, MannVsMachine);

    /// <summary>The rule behind <see cref="UsesUpgrades"/>.</summary>
    /// <param name="forced">`m_nForceUpgrades`.</param>
    /// <param name="mannVsMachine">`m_bPlayingMannVsMachine`.</param>
    /// <returns>Whether upgrades are in use.</returns>
    public static bool Upgrades(int forced, bool mannVsMachine) => forced switch { 1 => false, 2 => true, _ => mannVsMachine };
}

/// <summary>
/// A TF weapon's crit roll state the client keeps for itself (B862): neither sent nor in the prediction data
/// (`basecombatweapon_shared.cpp:564-574`; `tf_weaponbase.h:682-730`), so a re-predicted command moves it again.
/// </summary>
/// <param name="TokenBucket">`m_flCritTokenBucket`: `tf_weapon_criticals_bucket_default` at construction (`:104`).</param>
/// <param name="Checks">`m_nCritChecks`, 1 at construction (`:105`).</param>
/// <param name="SeedRequests">`m_nCritSeedRequests`, 0 at construction (`:106`).</param>
/// <param name="CritTime">`m_flCritTime`: a rapid-fire weapon crits until it.</param>
/// <param name="LastCritCheckFrame">`m_iLastCritCheckFrame`: one check per `gpGlobals->framecount`.</param>
/// <param name="LastRapidFireCritCheckTime">`m_flLastRapidFireCritCheckTime`, under `tf_weapon_criticals_nopred`.</param>
/// <remarks>
/// `m_bCurrentCritIsRandom` is not kept: only `IsCurrentAttackARandomCrit` reads it (`tf_weaponbase.h:365`), and nothing
/// this port runs asks that (D180).
/// </remarks>
public readonly record struct WeaponCrits(
    float TokenBucket,
    int Checks,
    int SeedRequests,
    float CritTime,
    int LastCritCheckFrame,
    float LastRapidFireCritCheckTime);

/// <summary>`m_iAmmo`, `MAX_AMMO_SLOTS` of them (`shareddefs.h`), held by value so a slot is a copy.</summary>
[InlineArray(ClientEntity.MaxAmmoSlots)]
public struct AmmoCounts : IEquatable<AmmoCounts>
{
    // The inline array's storage: the compiler reads it as every element, which Sonar does not see.
#pragma warning disable S1144
    private int _element;
#pragma warning restore S1144

    /// <summary>Two equal when every slot is.</summary>
    public static bool operator ==(AmmoCounts left, AmmoCounts right) => left.Equals(right);

    /// <summary>Two unequal when any slot is.</summary>
    public static bool operator !=(AmmoCounts left, AmmoCounts right) => !left.Equals(right);

    /// <inheritdoc/>
    public readonly bool Equals(AmmoCounts other) => ((ReadOnlySpan<int>)this).SequenceEqual(other);

    /// <inheritdoc/>
    public override readonly bool Equals(object? obj) => obj is AmmoCounts other && Equals(other);

    /// <inheritdoc/>
    public override readonly int GetHashCode()
    {
        HashCode hash = default;
        foreach (int count in (ReadOnlySpan<int>)this)
        {
            hash.Add(count);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// The player's predicted fields in his send table that the weapons and the anim state read: `C_BaseCombatCharacter`'s
/// (`c_basecombatcharacter.cpp`, `BEGIN_PREDICTION_DATA`), sent to him alone (`DT_BCCLocalPlayerExclusive`),
/// `m_Shared.m_bJumping` and `m_flTauntYaw`.
/// </summary>
/// <param name="NextAttack">`m_flNextAttack`.</param>
/// <param name="Ammo">`m_iAmmo`.</param>
/// <param name="Jumping">
/// `m_Shared.m_bJumping`, predicted and sent to everyone (`DT_TFPlayerShared`, `tf_player_shared.cpp:360`, `:454`). The
/// movement writes it (<c>PredictedPlayer.Jumping</c>); the sniper rifle reads it.
/// </param>
/// <param name="PunchAngle">
/// `m_Local.m_vecPunchAngle`, pitch, yaw and roll, predicted and sent to him alone (`c_baseplayer.cpp:333-337`,
/// `playerlocaldata.cpp:39-51`): every bullet leaves along it (`tf_weaponbase_gun.cpp:500`).
/// </param>
/// <param name="PunchVelocity">`m_Local.m_vecPunchAngleVel`, likewise.</param>
/// <param name="Conditions">
/// `m_Shared`'s `m_nPlayerCond` and its four extensions, predicted and sent to everyone (`tf_player_shared.cpp:445-481`): a weapon
/// adds and removes them (B947). The client times none out (`ConditionThink`, `:3108`), so one added stands until a packet's word
/// replaces it. `TF_COND_CRITBOOSTED`, in the first word here, is the engine's condition list's, which is in no prediction table: no
/// restore moves it, and no command does, as the list adds and removes nothing on a client (`tf_condition.cpp:48-55`, `:98-111`).
/// </param>
/// <param name="Fov">
/// `m_iFOV`, predicted and sent (`c_baseplayer.cpp:365`): the zoom a rifle sets, 0 for his default. *Not held:* `m_iFOVStart` and
/// `m_flFOVTime`, which only the view's lerp reads, and that reads the packet's (B947).
/// </param>
/// <param name="StunIndex">`m_Shared.m_iStunIndex`, predicted and sent (`tf_player_shared.cpp:480`): -1 for no active stun.</param>
/// <param name="TauntYaw">`m_flTauntYaw`, predicted and sent to everyone (`c_tf_player.cpp:3797`, `:3852`).</param>
/// <param name="ViewOffsetZ">`m_vecViewOffset[2]`, predicted and sent to him alone (`c_baseentity.cpp:505`, `c_baseplayer.cpp:229`); null when unsent.</param>
public record struct PlayerSent(
    float NextAttack, AmmoCounts Ammo, bool Jumping = false, Vector3 PunchAngle = default, Vector3 PunchVelocity = default,
    PlayerConditions Conditions = default, int Fov = 0, int StunIndex = -1, float TauntYaw = 0f, float? ViewOffsetZ = null)
{
    /// <summary>
    /// `CPredictionCopy`'s compare of them (`predictioncopy.cpp:900-934`): the punch and its velocity within 0.125 a component
    /// (`c_baseplayer.cpp:336-337`), the eye height within 0.25 (`c_baseentity.cpp:505`), the rest exactly. The condition list's boost is
    /// not compared, being in no prediction table.
    /// </summary>
    /// <param name="networked">What the packet left.</param>
    /// <returns>Whether nothing differs.</returns>
    public readonly bool Agrees(PlayerSent networked) =>
        Within(PunchAngle, networked.PunchAngle) && Within(PunchVelocity, networked.PunchVelocity) &&
        (this with
        {
            PunchAngle = networked.PunchAngle,
            PunchVelocity = networked.PunchVelocity,
            ViewOffsetZ = MathF.Abs((ViewOffsetZ - networked.ViewOffsetZ) ?? float.MaxValue) <= 0.25f ? networked.ViewOffsetZ : ViewOffsetZ,
            Conditions = Conditions.With(PlayerConditions.CritBoosted, networked.Conditions.Has(PlayerConditions.CritBoosted)),
        }) == networked;

    private static bool Within(Vector3 predicted, Vector3 networked)
    {
        Vector3 off = Vector3.Abs(predicted - networked);
        return MathF.Max(off.X, MathF.Max(off.Y, off.Z)) <= 0.125f;
    }
}

/// <summary>The player's button state, predicted and not networked (`C_BasePlayer`'s prediction data, `c_baseplayer.cpp`).</summary>
/// <param name="Buttons">`m_nButtons`.</param>
/// <param name="ButtonLast">`m_afButtonLast`.</param>
/// <param name="ButtonPressed">`m_afButtonPressed`.</param>
/// <param name="ButtonReleased">`m_afButtonReleased`.</param>
/// <param name="ScattergunJump">
/// `m_Shared.m_bScattergunJump`, predicted and not sent (`tf_player_shared.cpp:481`): the Force-A-Nature has pushed him since he last
/// stood on the ground (`tf_gamemovement.cpp:2957`).
/// </param>
public record struct PlayerHeld(int Buttons, int ButtonLast, int ButtonPressed, int ButtonReleased, bool ScattergunJump = false);
