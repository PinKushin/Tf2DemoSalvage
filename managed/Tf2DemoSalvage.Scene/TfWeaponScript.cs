using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene;

/// <summary>One fire mode of a TF weapon script, `WeaponData_t` as `CTFWeaponInfo::Parse` reads it (`tf_weapon_parse.cpp`).</summary>
/// <param name="Damage">`Damage`, 0 by default.</param>
/// <param name="Range">`Range`, 8192 by default.</param>
/// <param name="BulletsPerShot">`BulletsPerShot`, 0 by default.</param>
/// <param name="Spread">`Spread`, 0 by default.</param>
/// <param name="PunchAngle">`PunchAngle`, 0 by default.</param>
/// <param name="TimeFireDelay">`TimeFireDelay`, 0 by default.</param>
/// <param name="TimeIdle">`TimeIdle`, 0 by default.</param>
/// <param name="TimeIdleEmpty">`TimeIdleEmpy` — the key is spelled so in the parser — 0 by default.</param>
/// <param name="TimeReloadStart">`TimeReloadStart`, 0 by default.</param>
/// <param name="TimeReload">`TimeReload`, 0 by default.</param>
/// <param name="AmmoPerShot">`AmmoPerShot`, 1 by default.</param>
/// <param name="UseRapidFireCrits">`UseRapidFireCrits`, 0 by default.</param>
/// <param name="ProjectileType">`m_iProjectile`, the `ProjectileType_t` its `ProjectileType` names; `TF_PROJECTILE_NONE` by default.</param>
/// <param name="ProjectileSpeed">`ProjectileSpeed`, 0 by default.</param>
/// <param name="SmackDelay">`SmackDelay`, 0.2 by default.</param>
public sealed record TfWeaponMode(
    int Damage,
    float Range,
    int BulletsPerShot,
    float Spread,
    float PunchAngle,
    float TimeFireDelay,
    float TimeIdle,
    float TimeIdleEmpty,
    float TimeReloadStart,
    float TimeReload,
    int AmmoPerShot,
    bool UseRapidFireCrits,
    int ProjectileType,
    float ProjectileSpeed,
    float SmackDelay);

/// <summary>
/// What prediction reads of a TF weapon's script: `FileWeaponInfo_t::Parse` (`weapon_parse.cpp:382-460`) and
/// `CTFWeaponInfo::Parse` (`tf_weapon_parse.cpp`).
/// </summary>
/// <param name="Primary">`m_WeaponData[TF_WEAPON_PRIMARY_MODE]`.</param>
/// <param name="Secondary">`m_WeaponData[TF_WEAPON_SECONDARY_MODE]`, each key `Secondary_`-prefixed and the primary's value by default.</param>
/// <param name="MaxClip1">`clip_size`, `WEAPON_NOCLIP` (-1) by default.</param>
/// <param name="MaxClip2">`clip2_size`, -1 by default.</param>
/// <param name="PrimaryAmmo">`primary_ammo`'s index, -1 for none.</param>
/// <param name="SecondaryAmmo">`secondary_ammo`'s index, -1 for none.</param>
/// <param name="ShootSounds">`SoundData`, by `WeaponSound_t` (`weapon_parse.h:24-46`); "" where the script names none.</param>
/// <param name="LowerMainWeapon">`LowerMainWeapon`.</param>
/// <param name="ItemFlags">
/// `iFlags`: `item_flags`, `ITEM_FLAG_LIMITINWORLD` by default, then each `ITEM_FLAG_*` key set to 0 or 1 clearing or
/// setting its bit (`weapon_parse.cpp:392-405`).
/// </param>
/// <param name="MeleeWeapon">`m_bMeleeWeapon`: `MeleeWeapon`, 0 by default (`:413`).</param>
public sealed record TfWeaponScript(
    TfWeaponMode Primary,
    TfWeaponMode Secondary,
    int MaxClip1,
    int MaxClip2,
    int PrimaryAmmo,
    int SecondaryAmmo,
    IReadOnlyList<string> ShootSounds,
    bool LowerMainWeapon,
    int ItemFlags,
    bool MeleeWeapon)
{
    /// <summary>`ITEM_FLAG_SELECTONEMPTY` (`shareddefs.h:312`).</summary>
    public const int SelectOnEmpty = 1 << 0;

    /// <summary>`ITEM_FLAG_NOAUTORELOAD` (`shareddefs.h:313`).</summary>
    public const int NoAutoReload = 1 << 1;

    /// <summary>`ITEM_FLAG_NOAUTOSWITCHEMPTY` (`shareddefs.h:314`).</summary>
    public const int NoAutoSwitchEmpty = 1 << 2;
}

/// <summary>`WeaponSound_t` (`weapon_parse.h:24-46`), the index into <see cref="TfWeaponScript.ShootSounds"/>.</summary>
public enum WeaponSound
{
    /// <summary>`EMPTY`.</summary>
    Empty,

    /// <summary>`SINGLE`, the script's `single_shot`.</summary>
    SingleShot,

    /// <summary>`SINGLE_NPC`.</summary>
    SingleShotNpc,

    /// <summary>`WPN_DOUBLE`, the script's `double_shot`.</summary>
    DoubleShot,

    /// <summary>`DOUBLE_NPC`.</summary>
    DoubleShotNpc,

    /// <summary>`BURST`.</summary>
    Burst,

    /// <summary>`RELOAD`.</summary>
    Reload,

    /// <summary>`RELOAD_NPC`.</summary>
    ReloadNpc,

    /// <summary>`MELEE_MISS`.</summary>
    MeleeMiss,

    /// <summary>`MELEE_HIT`.</summary>
    MeleeHit,

    /// <summary>`MELEE_HIT_WORLD`.</summary>
    MeleeHitWorld,

    /// <summary>`SPECIAL1`.</summary>
    Special1,

    /// <summary>`SPECIAL2`.</summary>
    Special2,

    /// <summary>`SPECIAL3`.</summary>
    Special3,

    /// <summary>`TAUNT`.</summary>
    Taunt,

    /// <summary>`DEPLOY`.</summary>
    Deploy,
}
