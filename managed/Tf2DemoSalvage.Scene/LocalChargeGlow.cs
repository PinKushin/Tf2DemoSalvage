using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The local player's charge-glow cool-down: the two branches of <c>CProxyModelGlowColor::OnBind</c> that read
/// <c>m_flLastNoChargeTime</c> (B903), replayed from the recording.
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
/// **A seek is a playthrough** (D270), so the state is replayed from the recorded ticks rather than kept across frames:
/// from the charge or melee crit that began the glow, or from where its fade is surely out on the two clocks and
/// `m_bChargeGlowing` is clear whatever came before.
///
/// *Interpolated:* the engine binds once a FRAME and this binds once a tick, evaluated at the frame's clock;
/// and the proxy binds only while a material with it is drawn, taken here as every tick the local player is recorded.
/// </remarks>
public static class LocalChargeGlow
{
    /// <summary>`TF_CLASS_DEMOMAN` (`tf_shareddefs.h:210`), the only class `UpdateChargeMeter` runs for.</summary>
    private const int Demoman = 4;

    /// <summary>`MELEE_NOCRIT` (`tf_player_shared.h:49`).</summary>
    private const int MeleeNoCrit = 0;

    /// <summary>The fade's length, `/ 0.3f` in both cool-down branches (`c_tf_player.cpp:2074`, `:2089`).</summary>
    private const float FadeSeconds = 0.3f;

    /// <summary>`flGlow` of whichever cool-down branch binds at a tick, or null where neither does.</summary>
    /// <param name="tick">The tick being shown, fractional while playing.</param>
    /// <param name="localAt">The local player as recorded at a whole tick, or null where he is not.</param>
    /// <param name="curtimeAt">
    /// `gpGlobals->curtime` while the packet at a tick is read — its server tick (`CClientState::ProcessTick`), on the frame
    /// clock's base — where `UpdateChargeMeter` writes. On the client `SharedThink` runs only from `OnPreDataChanged`, outside
    /// prediction (`tf_player_shared.cpp:1426-1430`; `PreThink`'s `UpdateTimers`, `c_tf_player.cpp:5939`, runs only in
    /// prediction), so it reads the player as the PREVIOUS packet left him, at this packet's time.
    /// </param>
    /// <param name="frameTimeAt">`gpGlobals->curtime` of the frame drawing a tick, where the proxy binds: the client clock.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches, or null.</param>
    /// <returns>The cool-down's `flGlow`; null under a charge (its ramp is <see cref="MaterialProxies.ModelGlowColor"/>'s), or none.</returns>
    /// <exception cref="ArgumentNullException">A required delegate is null.</exception>
    public static float? At(
        double tick,
        Func<int, ScenePlayer?> localAt,
        Func<double, float> curtimeAt,
        Func<double, float> frameTimeAt,
        Func<ScenePlayer, bool>? weaponCrits = null)
    {
        ArgumentNullException.ThrowIfNull(localAt);
        ArgumentNullException.ThrowIfNull(curtimeAt);
        ArgumentNullException.ThrowIfNull(frameTimeAt);

        int now = (int)Math.Floor(tick);

        if (localAt(now) is not { PlayerClass: Demoman })
        {
            return null;
        }

        // Back to a quiet run whose fade is surely out at its last tick; the replay starts after it. A quiet tick answers a
        // quiet packet, so the fade's write — the first packet without the charge — is no later than the run's first tick's
        // curtime, and writes stop while it glows: once the run's last frame is a fade past that, the bind there cleared
        // it. Clocks, not a tick count: the frame clock trails the packet's by up to the drift limit and holds through a
        // server pause, which holds the fade with it. ponytail: a linear walk, the fade's length in play, a pause's length
        // or an unused melee crit's through one.
        int start = 0;
        int quietTo = now - 1;

        for (int earliest = now - 1; earliest >= 0; earliest--)
        {
            // A charge or a melee crit owed glows on: the quiet run, if any, begins after it.
            if (localAt(earliest) is { } earlier && Charging(earlier))
            {
                quietTo = earliest - 1;
                continue;
            }

            if (curtimeAt(earliest) <= frameTimeAt(quietTo) - FadeSeconds)
            {
                start = quietTo + 1;
                break;
            }
        }

        // `m_flLastNoChargeTime` going in needs no reading: a bind reads it only owing a melee crit or glowing, and either
        // follows a charge, which writes it first, inside the replay; before any write the constructor's 0 holds.
        float last = 0f;
        bool glowing = false;
        float? glow = null;

        for (int at = start; at <= now; at++)
        {
            // `OnPreDataChanged` → `SharedThink` → `ConditionThink` → `UpdateChargeMeter`, on the player before the
            // packet's data lands. A tick with no packet answers the same packet, state and curtime, so writing there too
            // changes nothing.
            if (localAt(at - 1) is { PlayerClass: Demoman } before &&
                (before.Conditions.Has(PlayerConditions.ShieldCharge) || ((before.ChargeMeter ?? 100f) < 100f && !glowing)))
            {
                last = curtimeAt(at);
            }

            if (localAt(at) is not { } player)
            {
                continue;
            }

            (glowing, glow) = Bind(player, frameTimeAt(at == now ? tick : at), last, glowing, weaponCrits);
        }

        return glow;
    }

    /// <summary>One bind of the proxy's charge branches: the next `m_bChargeGlowing` and the cool-down's `flGlow`.</summary>
    private static (bool Glowing, float? Glow) Bind(
        ScenePlayer player, float curtime, float last, bool glowing, Func<ScenePlayer, bool>? weaponCrits)
    {
        PlayerConditions conditions = player.Conditions;

        if (CritBoostEffects.IsCritBoosted(player, weaponCrits) ||
            conditions.Has(PlayerConditions.SodaPopperHype) ||
            conditions.Has(PlayerConditions.OffenseBuff) ||
            conditions.Has(PlayerConditions.EnergyBuff))
        {
            return (false, null);
        }

        if (conditions.Has(PlayerConditions.ShieldCharge))
        {
            return (true, null);
        }

        if ((player.NextMeleeCrit ?? MeleeNoCrit) != MeleeNoCrit)
        {
            // "Cool down the charge glow after charging." Above one for the first 1.5 s: `MIN` caps only from above.
            return (true, 1f - MathF.Min((curtime - last - 1.5f) / 0.3f, 1f));
        }

        if (glowing)
        {
            float fade = 1f - MathF.Min((curtime - last) / 0.3f, 1f);

            return (fade > 0f, fade);
        }

        return (false, null);
    }

    /// <summary>A tick that keeps the proxy in its charge branches: a charge, or a melee crit owed.</summary>
    private static bool Charging(ScenePlayer player) =>
        player.Conditions.Has(PlayerConditions.ShieldCharge) || (player.NextMeleeCrit ?? MeleeNoCrit) != MeleeNoCrit;
}
