using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What `CTFHudWeaponAmmo` reads of the local player's active weapon.</summary>
/// <param name="HasWeapon">Whether there is an active weapon.</param>
/// <param name="Shown">`CTFHudWeaponAmmo::ShouldDraw`'s own refusals passed: a weapon, not the medigun, using primary ammo, not metal, no ubercharge cost.</param>
/// <param name="UsesPrimaryAmmo">`UsesPrimaryAmmo()`.</param>
/// <param name="UsesClips">`UsesClipsForAmmo1()`: `GetMaxClip1() != WEAPON_NOCLIP`.</param>
/// <param name="Clip1">`Clip1()`.</param>
/// <param name="Reserve">`GetAmmoCount( GetPrimaryAmmoType() )`.</param>
/// <param name="MaxAmmo">`GetMaxAmmo( GetPrimaryAmmoType() )`.</param>
/// <param name="MaxClip1">`GetMaxClip1()`.</param>
public readonly record struct TfAmmoState(
    bool HasWeapon, bool Shown, bool UsesPrimaryAmmo, bool UsesClips, int Clip1, int Reserve, int MaxAmmo, int MaxClip1);

/// <summary>The weapon rules the ammo HUD calls, ported.</summary>
/// <remarks>
/// <list type="bullet">
/// <item>`CBaseCombatWeapon::Precache` (basecombatweapon_shared.cpp:254): the ammo type is the script's `primary_ammo`,
/// or `TF_AMMO_METAL` when `mod_use_metal_ammo_type` says so — only for a script that names one. The networked
/// `m_iPrimaryAmmoType` wins when it arrived.</item>
/// <item>`CTFWeaponBase::GetMaxClip1` (tf_weaponbase.cpp:563): the script's `clip_size`, or `mod_max_primary_clip_override`;
/// then `mult_clipsize`; then, for a blast weapon, `mult_clipsize_upgrade_atomic` and `clipsize_increase_on_kill` projectiles
/// added, otherwise `mult_clipsize_upgrade`.</item>
/// <item>`CTFPlayer::GetMaxAmmo` (tf_player_shared.cpp:12979): the class's `AmmoMax`, through the ammo's `mult_maxammo_*`;
/// `TF_AMMO_GRENADES3` is 1; then the haste rune doubles it.</item>
/// <item>`UsesPrimaryAmmo` is false for an energy weapon; `UberChargeAmmoPerShot` is `ubercharge_ammo` × 0.01.</item>
/// </list>
/// **Not modelled:** the decapitations `clipsize_increase_on_kill` counts, which are not read yet — it changes only the
/// low-ammo warning's threshold, never a number drawn.
/// </remarks>
public static class TfAmmo
{
    private const int AmmoGrenades3 = 6;

    // `IsEnergyWeapon` overrides (tf_weapon_*.h): the Manmelter, the Cow Mangler, the Righteous Bison, the Pomson, the
    // Bison's revenge variant, and the PASS Time gun.
    private static readonly HashSet<string> EnergyWeapons = new(StringComparer.Ordinal)
    {
        "CTFFlareGun_Revenge", "CTFParticleCannon", "CTFRaygun", "CTFDRGPomson", "CTFRaygun_Revenge", "CPasstimeGun",
    };

    // `IsBlastImpactWeapon`: the grenade launcher and its cannon, the rocket launcher and every class derived from it
    // (the rocket launcher's override is `!IsEnergyWeapon()`, which excludes the three energy weapons derived from it).
    private static readonly HashSet<string> BlastWeapons = new(StringComparer.Ordinal)
    {
        "CTFGrenadeLauncher", "CTFCannon", "CTFRocketLauncher", "CTFRocketLauncher_DirectHit", "CTFRocketLauncher_AirStrike",
        "CTFRocketLauncher_Mortar", "CTFCrossbow",
    };

    /// <summary>The ammo HUD's inputs for a player.</summary>
    /// <param name="player">The local player.</param>
    /// <param name="scripts">The weapon and class scripts.</param>
    /// <param name="hooks">The attribute hooks.</param>
    /// <returns>The state.</returns>
    public static TfAmmoState For(ScenePlayer player, TfWeaponData scripts, AttributeHooks hooks)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        ArgumentNullException.ThrowIfNull(hooks);

        SceneItem? weapon = null;

        foreach (SceneItem item in player.Items ?? [])
        {
            if (item.EntityIndex == player.ActiveWeapon)
            {
                weapon = item;
            }
        }

        if (weapon is not { ClassName: { } className })
        {
            return default;
        }

        int scriptClip = scripts.Weapon(className, player.PlayerClass).MaxClip1;
        int ammoType = player.WeaponPrimaryAmmoType ?? PrimaryAmmoType(player, weapon, scripts, hooks.OnItem);

        bool energy = EnergyWeapons.Contains(className);
        bool usesPrimary = !energy && ammoType >= 0;
        int maxClip = MaxClip1((name, value) => hooks.OnItem(player, weapon, name, value), className, scriptClip, player.Conditions);
        bool uberCost = hooks.OnItem(player, weapon, "ubercharge_ammo", 0f) * 0.01f > 0f;

        return new TfAmmoState(
            HasWeapon: true,
            Shown: className != "CWeaponMedigun" && usesPrimary && ammoType != TfWeaponData.AmmoMetal && !uberCost,
            UsesPrimaryAmmo: usesPrimary,
            UsesClips: maxClip != -1,
            Clip1: player.WeaponClip1 ?? -1,
            Reserve: ammoType >= 0 && player.Ammo is { } ammo && ammoType < ammo.Count ? ammo[ammoType] : 0,
            MaxAmmo: ammoType >= 0 && player.PlayerClass is { } playerClass ? MaxAmmo(player, playerClass, ammoType, scripts, hooks.OnPlayer) : 0,
            MaxClip1: maxClip);
    }

    /// <summary>`CTFWeaponBase::GetMaxClip1` (`tf_weaponbase.cpp:563-626`) for a weapon with a player owner.</summary>
    /// <param name="onWeapon">`CALL_ATTRIB_HOOK_FLOAT` on the weapon.</param>
    /// <param name="className">The weapon's server class, which says whether it is a blast weapon.</param>
    /// <param name="scriptClip">The script's `clip_size`.</param>
    /// <param name="conditions">The owner's conditions, which carry his rune.</param>
    /// <param name="decapitations">The owner's `m_iDecapitations`, which `clipsize_increase_on_kill` adds.</param>
    /// <returns>The clip, `WEAPON_NOCLIP` (-1) for none.</returns>
    /// <remarks>
    /// **Not modelled:** an energy weapon's `Energy_GetMaxEnergy`, which the weapon prediction computes for itself and the
    /// HUD does not. The HUD's caller passes no
    /// decapitations: the drawn player does not carry them.
    /// </remarks>
    public static int MaxClip1(Func<string, float, float> onWeapon, string className, int scriptClip, PlayerConditions conditions, int decapitations = 0)
    {
        ArgumentNullException.ThrowIfNull(onWeapon);

        int overridden = Int(onWeapon("mod_max_primary_clip_override", 0f));
        float clip = overridden != 0 ? overridden : scriptClip;

        // `CALL_ATTRIB_HOOK_INT( flClip, … )`: the float passes through an int on the way in and on the way out.
        if (clip >= 0)
        {
            clip = Int(onWeapon("mult_clipsize", (int)clip));
        }

        if (clip < 0)
        {
            return (int)clip;
        }

        int rune = CarryingRuneType(conditions);
        if (BlastWeapons.Contains(className))
        {
            int projectiles = Int(onWeapon("mult_clipsize_upgrade_atomic", 0f));
            int onKills = Int(onWeapon("clipsize_increase_on_kill", 0f));
            if (onKills != 0)
            {
                projectiles += Math.Min(decapitations, onKills);
            }

            if (rune == RuneHaste)
            {
                clip *= 2;
            }

            if (!conditions.Has(PowerupModeDominant) && rune is RunePrecision or RuneVampire)
            {
                clip *= 1.5f;
            }

            return (int)(clip + projectiles);
        }

        clip = Int(onWeapon("mult_clipsize_upgrade", (int)clip));

        return (int)(rune == RuneHaste ? clip * 2 : clip);
    }

    /// <summary>
    /// `m_iPrimaryAmmoType` as `CBaseCombatWeapon::Precache` sets it (basecombatweapon_shared.cpp:254): the networked value
    /// when it arrived, otherwise the script's `primary_ammo`, or `TF_AMMO_METAL` for `mod_use_metal_ammo_type`.
    /// </summary>
    /// <param name="player">The weapon's owner.</param>
    /// <param name="weapon">The weapon.</param>
    /// <param name="scripts">The weapon and class scripts.</param>
    /// <param name="onWeapon">`CALL_ATTRIB_HOOK_FLOAT` on the weapon.</param>
    /// <returns>The ammo type, -1 for none.</returns>
    public static int PrimaryAmmoType(
        ScenePlayer player, SceneItem weapon, TfWeaponData scripts, Func<ScenePlayer, SceneItem, string, float, float> onWeapon)
    {
        ArgumentNullException.ThrowIfNull(weapon);
        ArgumentNullException.ThrowIfNull(scripts);
        ArgumentNullException.ThrowIfNull(onWeapon);

        if (weapon.PrimaryAmmoType is { } networked)
        {
            return networked;
        }

        (_, int scriptAmmo, bool namesAmmo) = scripts.Weapon(weapon.ClassName ?? string.Empty, player.PlayerClass);

        return namesAmmo && Int(onWeapon(player, weapon, "mod_use_metal_ammo_type", 0f)) != 0 ? TfWeaponData.AmmoMetal : scriptAmmo;
    }

    /// <summary>`CTFPlayer::GetMaxAmmo` (tf_player_shared.cpp:12979).</summary>
    /// <param name="player">The player.</param>
    /// <param name="playerClass">`m_PlayerClass`'s class.</param>
    /// <param name="ammoType">The ammo index.</param>
    /// <param name="scripts">The class scripts' `AmmoMax`.</param>
    /// <param name="onPlayer">`CALL_ATTRIB_HOOK_INT` on the player.</param>
    /// <returns>The maximum.</returns>
    public static int MaxAmmo(
        ScenePlayer player, int playerClass, int ammoType, TfWeaponData scripts, Func<ScenePlayer, string, float, float> onPlayer)
    {
        ArgumentNullException.ThrowIfNull(onPlayer);
        return MaxAmmo(player.Conditions, playerClass, ammoType, scripts, (name, value) => onPlayer(player, name, value));
    }

    /// <summary>The same for a player known by his conditions, as the prediction holds him (B947).</summary>
    /// <param name="conditions">The player's conditions.</param>
    /// <param name="playerClass">`m_PlayerClass`'s class.</param>
    /// <param name="ammoType">The ammo index.</param>
    /// <param name="scripts">The class scripts' `AmmoMax`.</param>
    /// <param name="onPlayer">`CALL_ATTRIB_HOOK_INT` on the player.</param>
    /// <returns>The maximum.</returns>
    public static int MaxAmmo(PlayerConditions conditions, int playerClass, int ammoType, TfWeaponData scripts, Func<string, float, float> onPlayer)
    {
        ArgumentNullException.ThrowIfNull(scripts);
        ArgumentNullException.ThrowIfNull(onPlayer);

        int max = scripts.AmmoMax(playerClass, ammoType);
        string? hook = ammoType switch
        {
            1 => "mult_maxammo_primary",
            2 => "mult_maxammo_secondary",
            TfWeaponData.AmmoMetal => "mult_maxammo_metal",
            4 => "mult_maxammo_grenades1",
            _ => null,
        };

        if (hook is not null)
        {
            max = Int(onPlayer(hook, max));
        }
        else if (ammoType == AmmoGrenades3)
        {
            // "All classes by default can carry a max of 1 'Grenade3' which is being used as ACTIONSLOT Throwables".
            max = 1;
        }

        // "Haste Powerup Rune adds multiplier to Max Ammo": `iMax *= 2.0f`, a float product truncated back.
        return CarryingRuneType(conditions) == RuneHaste ? (int)(max * 2.0f) : max;
    }

    // `RUNE_HASTE`, `RUNE_VAMPIRE`, `RUNE_PRECISION`, `RUNE_KING` (tf_shareddefs.h:2642-2650).
    internal const int RuneHaste = 1, RuneVampire = 4, RunePrecision = 6, RuneKing = 9;

    // `TF_COND_KING_BUFFED`, `TF_COND_POWERUPMODE_DOMINANT` (tf_shareddefs.h:803, :823).
    internal const int KingBuffed = 113, PowerupModeDominant = 129;

    /// <summary>
    /// `CTFPlayerShared::GetCarryingRuneType` (tf_player_shared.cpp:11498): the first rune, in `RuneTypes_t` order, whose
    /// condition is set — `GetConditionFromRuneType` maps them to `TF_COND_RUNE_STRENGTH` (90) through `TF_COND_RUNE_REGEN`
    /// (92) and on; -1 for none.
    /// </summary>
    /// <param name="conditions">The player's conditions.</param>
    /// <returns>The rune type.</returns>
    public static int CarryingRuneType(PlayerConditions conditions)
    {
        for (int rune = 0; rune < RuneConditions.Length; rune++)
        {
            if (conditions.Has(RuneConditions[rune]))
            {
                return rune;
            }
        }

        return -1;
    }

    // `GetConditionFromRuneType` (tf_shareddefs.h:2659), `RUNE_STRENGTH` through `RUNE_SUPERNOVA`, with the conditions'
    // numbers from `ETFCond` (tf_shareddefs.h:780-801).
    private static readonly int[] RuneConditions = [90, 91, 92, 93, 94, 95, 96, 97, 103, 109, 110, 111];

    /// <summary>What the power-ups make of `CTFWeaponBase::ApplyFireDelay`'s `flDelayMult` (tf_weaponbase.cpp:1906-1926).</summary>
    /// <param name="multiplier">What the attributes have made of it.</param>
    /// <param name="conditions">The owner's conditions.</param>
    /// <param name="playerClass">His class.</param>
    /// <param name="weaponClass">The weapon's class; `TF_WEAPON_FLAREGUN` is `CTFFlareGun`'s ID alone.</param>
    /// <returns>The multiplier.</returns>
    internal static float PowerupFireDelay(float multiplier, PlayerConditions conditions, int? playerClass, string? weaponClass)
    {
        const int Pyro = 7;
        int rune = CarryingRuneType(conditions);

        if (rune == RuneHaste)
        {
            float haste = conditions.Has(PowerupModeDominant) ? 0.75f : 0.50f;
            return multiplier * (playerClass == Pyro && weaponClass == "CTFFlareGun" ? 0.25f : haste);
        }

        return rune == RuneKing || conditions.Has(KingBuffed) ? multiplier * 0.75f : multiplier;
    }

    /// <summary>`CTFCompoundBow::ApplyRefireSpeedModifications` (tf_weapon_compound_bow.cpp:508-527), past its `fast_reload`.</summary>
    /// <param name="delay">The delay.</param>
    /// <param name="master">`ability_master_sniper` on the owner.</param>
    /// <param name="conditions">His conditions.</param>
    /// <returns>The delay as modified.</returns>
    internal static float BowRefire(float delay, float master, PlayerConditions conditions)
    {
        if (Int(master) is not 0 and int level)
        {
            return delay * Prediction.TfGameMovement.RemapValClamped(level, 1f, 2f, 0.6f, 0.3f);
        }

        return CarryingRuneType(conditions) == RuneHaste ? delay * 0.4f : delay;
    }

    private static int Int(float value) => AttributeHooks.RoundFloatToInt(value);
}
