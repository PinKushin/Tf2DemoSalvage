using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What the install answers for a crit boost (B903): its particle systems and the active weapon's branches.</summary>
/// <remarks>Which players' weapons glow, since when and on which weapon is the host's player's own (<see cref="CritBoostGlow"/>).</remarks>
public static class CritBoostEffects
{
    /// <summary>`TF_TEAM_RED`.</summary>
    private const int Red = 2;

    /// <summary>The attribute class `CanBeCritBoosted` hooks.</summary>
    private const string NoCritBoost = "no_crit_boost";

    /// <summary>`TF_WPN_TYPE_PRIMARY`.</summary>
    private const int PrimaryWeaponType = 0;

    /// <summary>The attribute class of the low-health crits.</summary>
    private const string CritHealthPercent = "mult_crit_when_health_is_below_percent";

    /// <summary>The system for a team: red for `TF_TEAM_RED`, blue for any other.</summary>
    /// <param name="team">The team number.</param>
    /// <returns>The particle system's name.</returns>
    public static string EffectName(int team) => team == Red ? "critgun_weaponmodel_red" : "critgun_weaponmodel_blu";

    /// <summary>`IsCritBoosted`'s active-weapon branches, `tf_player_shared.cpp:8075-8091`.</summary>
    /// <param name="weapons">The weapon scripts, for `m_iWeaponType`.</param>
    /// <param name="hooks">The attribute hooks, or null before the schema is read, which hooks nothing.</param>
    /// <returns>Whether a player's active weapon makes him crit-boosted.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="weapons"/> is null.</exception>
    /// <remarks>
    /// <code>
    /// if ( InCond( TF_COND_CRITBOOSTED_RAGE_BUFF ) &amp;&amp; pWeapon-&gt;GetTFWpnData().m_iWeaponType == TF_WPN_TYPE_PRIMARY ) return true;
    /// CALL_ATTRIB_HOOK_FLOAT_ON_OTHER( pWeapon, flCritHealthPercent, mult_crit_when_health_is_below_percent );   // from 1
    /// if ( flCritHealthPercent &lt; 1.0f &amp;&amp; m_pOuter-&gt;HealthFraction() &lt; flCritHealthPercent ) return true;
    /// </code>
    /// No active weapon, or one with no script, is no `CTFWeaponBase` and neither branch runs. `HealthFraction` is
    /// `GetHealth() / GetMaxHealth()` clamped to [0, 1], one with no maximum (`baseentity_shared.cpp:2254-2262`); a full
    /// one cannot be below a percent under one, so the hook is asked only of a hurt player.
    /// </remarks>
    public static Func<ScenePlayer, bool> WeaponCrits(WeaponModels weapons, AttributeHooks? hooks)
    {
        ArgumentNullException.ThrowIfNull(weapons);

        return player =>
        {
            if (player.WeaponClass is not { } weapon)
            {
                return false;
            }

            // The type is asked only when it can decide: a script is read under a lock.
            if (player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) &&
                weapons.WeaponType(weapon, player.PlayerClass) is PrimaryWeaponType)
            {
                return true;
            }

            if (hooks is null || player.MaxHealth is not ({ } max and not 0) || (player.EntityHealth ?? player.Health) is not { } health)
            {
                return false;
            }

            float fraction = Math.Clamp((float)health / max, 0f, 1f);

            if (fraction >= 1f || weapons.WeaponType(weapon, player.PlayerClass) is null)
            {
                return false;
            }

            float percent = player.ActiveWeaponItem() is { } item
                ? hooks.OnItem(player, item, CritHealthPercent, 1f)
                : hooks.OnItemWithoutAttributes(player, CritHealthPercent, 1f);

            return percent < 1f && fraction < percent;
        };
    }

    /// <summary>`CTFWeaponBase::CanBeCritBoosted` of a player's active weapon (`tf_weaponbase.cpp:6640-6645`).</summary>
    /// <param name="hooks">The attribute hooks, or null before the schema is read, which answers yes.</param>
    /// <param name="player">The weapon's owner.</param>
    /// <returns>Whether its `no_crit_boost` hook, taken into an int, is zero.</returns>
    public static bool CanBeCritBoosted(AttributeHooks? hooks, ScenePlayer player)
    {
        if (hooks is null)
        {
            return true;
        }

        // `int iNoCritBoost = 0; CALL_ATTRIB_HOOK_FLOAT( iNoCritBoost, no_crit_boost )`: the float result truncated.
        float hooked = player.ActiveWeaponItem() is { } item
            ? hooks.OnItem(player, item, NoCritBoost, 0f)
            : hooks.OnItemWithoutAttributes(player, NoCritBoost, 0f);

        return (int)hooked == 0;
    }
}
