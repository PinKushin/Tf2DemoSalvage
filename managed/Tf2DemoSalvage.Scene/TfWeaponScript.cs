namespace Tf2DemoSalvage.Scene;

/// <summary>One fire mode of a TF weapon script, `WeaponData_t` as `CTFWeaponInfo::Parse` reads it (`tf_weapon_parse.cpp`).</summary>
/// <param name="Damage">`Damage`, 0 by default.</param>
/// <param name="BulletsPerShot">`BulletsPerShot`, 0 by default.</param>
/// <param name="TimeFireDelay">`TimeFireDelay`, 0 by default.</param>
/// <param name="TimeIdle">`TimeIdle`, 0 by default.</param>
/// <param name="TimeIdleEmpty">`TimeIdleEmpy` — the key is spelled so in the parser — 0 by default.</param>
/// <param name="TimeReloadStart">`TimeReloadStart`, 0 by default.</param>
/// <param name="TimeReload">`TimeReload`, 0 by default.</param>
/// <param name="AmmoPerShot">`AmmoPerShot`, 1 by default.</param>
/// <param name="UseRapidFireCrits">`UseRapidFireCrits`, 0 by default.</param>
/// <param name="ProjectileType">`m_iProjectile`, the `ProjectileType_t` its `ProjectileType` names; `TF_PROJECTILE_NONE` by default.</param>
/// <param name="SmackDelay">`SmackDelay`, 0.2 by default.</param>
/// <param name="Spread">`m_flSpread`, `Spread`, 0 by default.</param>
/// <param name="PunchAngle">`m_flPunchAngle`, `PunchAngle`, 0 by default.</param>
/// <remarks>
/// Only what prediction reads (D180): `Range` is read by what traces a shot (<see cref="HitscanTracers"/>), and
/// `ProjectileSpeed` by the server.
/// </remarks>
public sealed record TfWeaponMode(
    int Damage,
    int BulletsPerShot,
    float TimeFireDelay,
    float TimeIdle,
    float TimeIdleEmpty,
    float TimeReloadStart,
    float TimeReload,
    int AmmoPerShot,
    bool UseRapidFireCrits,
    int ProjectileType,
    float SmackDelay,
    float Spread,
    float PunchAngle);

/// <summary>
/// What prediction reads of a TF weapon's script: `FileWeaponInfo_t::Parse` (`weapon_parse.cpp:382-460`) and
/// `CTFWeaponInfo::Parse` (`tf_weapon_parse.cpp`).
/// </summary>
/// <param name="Primary">`m_WeaponData[TF_WEAPON_PRIMARY_MODE]`.</param>
/// <param name="Secondary">`m_WeaponData[TF_WEAPON_SECONDARY_MODE]`, each key `Secondary_`-prefixed and the primary's value by default.</param>
/// <param name="MaxClip1">`clip_size`, `WEAPON_NOCLIP` (-1) by default.</param>
/// <param name="MaxClip2">`clip2_size`, -1 by default.</param>
/// <param name="ItemFlags">
/// `iFlags`: `item_flags`, `ITEM_FLAG_LIMITINWORLD` by default, then each `ITEM_FLAG_*` key set to 0 or 1 clearing or
/// setting its bit (`weapon_parse.cpp:392-405`).
/// </param>
/// <param name="MeleeWeapon">`m_bMeleeWeapon`: `MeleeWeapon`, 0 by default (`:413`).</param>
/// <remarks>
/// Only what prediction reads (D180): the ammo types are networked, and `SoundData` is read by what plays a sound
/// (<see cref="GameContent.WeaponSound"/>).
/// </remarks>
public sealed record TfWeaponScript(
    TfWeaponMode Primary,
    TfWeaponMode Secondary,
    int MaxClip1,
    int MaxClip2,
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
