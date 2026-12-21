using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The local player's charge-glow cool-down: the two branches of <c>CProxyModelGlowColor::OnBind</c> that read
/// <c>m_flLastNoChargeTime</c> (B903). Kept on the host's player, as `CTFPlayerShared` keeps it, and goes with him.
/// </summary>
/// <remarks>
/// `c_tf_player.cpp:2061-2109`, with the state it reads and writes:
///
/// - **<c>m_flLastNoChargeTime</c>**, constructed 0 (`tf_player_shared.cpp:876`) and written only by
///   `UpdateChargeMeter` (:6017-6064), which `ConditionThink` runs on the client for the LOCAL player alone (:3110-3119) and
///   which returns for anyone not a demoman: `curtime` while `TF_COND_SHIELD_CHARGE` holds, and `curtime` while the meter
///   is below 100 and `m_bChargeGlowing` is clear.
/// - **<c>m_bChargeGlowing</c>**, constructed false (:877) and written by the proxy itself: set by the charge branch,
///   cleared by the crit, hype and buff branches and by the fade reaching zero.
///
/// *Interpolated:* the proxy binds only while a material with it is drawn, taken here as every frame the local player is a
/// demoman.
/// </remarks>
public sealed class LocalChargeGlow
{
    /// <summary>`TF_CLASS_DEMOMAN` (`tf_shareddefs.h:210`), the only class `UpdateChargeMeter` runs for.</summary>
    internal const int Demoman = 4;

    /// <summary>`MELEE_NOCRIT` (`tf_player_shared.h:49`).</summary>
    private const int MeleeNoCrit = 0;

    /// <summary>`m_flLastNoChargeTime`.</summary>
    private float _last;

    /// <summary>`m_bChargeGlowing`.</summary>
    private bool _glowing;

    /// <summary>Whether the player as the last frame left him was a demoman charging, and one below a full meter.</summary>
    private (bool Charging, bool Recharging) _before;

    /// <summary>`flGlow` of whichever cool-down branch the last <see cref="Bind"/> took; null where neither did.</summary>
    public float? Glow { get; private set; }

    /// <summary>
    /// `OnPreDataChanged` → `SharedThink` → `ConditionThink` → `UpdateChargeMeter` (`tf_player_shared.cpp:1426-1430`), once a
    /// frame that reads a packet of him, on the player as the frame before left him.
    /// </summary>
    /// <param name="curtime">`gpGlobals->curtime` as the frame's first packet of him is read.</param>
    public void Think(float curtime)
    {
        if (_before.Charging || (_before.Recharging && !_glowing))
        {
            _last = curtime;
        }
    }

    /// <summary>The proxy's charge branches for the frame drawn.</summary>
    /// <param name="player">The local player as the frame left him.</param>
    /// <param name="curtime">The frame's `gpGlobals->curtime`.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches, or null.</param>
    public void Bind(ScenePlayer player, float curtime, Func<ScenePlayer, bool>? weaponCrits)
    {
        PlayerConditions conditions = player.Conditions;
        bool demoman = player.PlayerClass == Demoman;
        bool charging = conditions.Has(PlayerConditions.ShieldCharge);
        _before = (demoman && charging, demoman && (player.ChargeMeter ?? 100f) < 100f);
        Glow = null;

        if (CritBoostGlow.IsCritBoosted(player, weaponCrits) ||
            conditions.Has(PlayerConditions.SodaPopperHype) ||
            conditions.Has(PlayerConditions.OffenseBuff) ||
            conditions.Has(PlayerConditions.EnergyBuff))
        {
            _glowing = false;
        }
        else if (charging)
        {
            // The ramp is `ModelGlowColor`'s.
            _glowing = true;
        }
        else if ((player.NextMeleeCrit ?? MeleeNoCrit) != MeleeNoCrit)
        {
            // "Cool down the charge glow after charging." Above one for the first 1.5 s: `MIN` caps only from above.
            _glowing = true;
            Glow = 1f - MathF.Min((curtime - _last - 1.5f) / 0.3f, 1f);
        }
        else if (_glowing)
        {
            Glow = 1f - MathF.Min((curtime - _last) / 0.3f, 1f);
            _glowing = Glow > 0f;
        }
    }
}
