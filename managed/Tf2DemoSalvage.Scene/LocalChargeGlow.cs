using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The local player's charge-glow cool-down: the two branches of <c>CProxyModelGlowColor::OnBind</c> that read
/// <c>m_flLastNoChargeTime</c> (B903), stepped from the recording.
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
/// **A seek is a playthrough** (D270): the state is stepped from the recorded ticks, kept from frame to frame, and after a
/// jump replayed from where `m_bChargeGlowing` is surely clear whatever came before — a quiet run whose fade is out on the
/// two clocks.
///
/// *Interpolated:* the engine binds once a FRAME and this binds once a tick, evaluated at the frame's clock;
/// and the proxy binds only while a material with it is drawn, taken here as every tick the local player is recorded.
/// </remarks>
public sealed class LocalChargeGlow
{
    /// <summary>`TF_CLASS_DEMOMAN` (`tf_shareddefs.h:210`), the only class `UpdateChargeMeter` runs for.</summary>
    private const int Demoman = 4;

    /// <summary>`MELEE_NOCRIT` (`tf_player_shared.h:49`).</summary>
    private const int MeleeNoCrit = 0;

    /// <summary>The fade's length, `/ 0.3f` in both cool-down branches (`c_tf_player.cpp:2074`, `:2089`).</summary>
    private const float FadeSeconds = 0.3f;

    /// <summary>
    /// The furthest ahead, in ticks, a frame steps on from the last; past it the state is found again by the walk back. A
    /// second at TF2's 66 ticks: ponytail, a forward jump costs at most this or a walk, whichever it takes.
    /// </summary>
    private const int MostStepped = 66;

    /// <summary>The last whole tick bound into the state below, or null before any or after a jump back.</summary>
    private int? _through;

    /// <summary>`m_flLastNoChargeTime` after <see cref="_through"/>.</summary>
    private float _last;

    /// <summary>`m_bChargeGlowing` after <see cref="_through"/>.</summary>
    private bool _glowing;

    /// <summary>The local player at <see cref="_through"/>, which the next tick's think reads.</summary>
    private ScenePlayer? _player;

    /// <summary>The active-weapon rule the state was bound with; another one binds it again.</summary>
    private Func<ScenePlayer, bool>? _weaponCritsOf;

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
    /// <remarks>
    /// The state through the tick before is kept from the last call, as the engine keeps its own: a frame a tick or a
    /// second on steps the ticks between, and only a jump back, or further ahead, finds it again by <see cref="StartOf"/>
    /// and replays from there. Stepped or replayed, it is the same walk over the same recorded ticks (D270).
    ///
    /// **One instance serves one recording**: the kept state is keyed on the tick and the active-weapon rule, so
    /// <paramref name="localAt"/> and both clocks must answer the same for a tick on every call.
    /// </remarks>
    public float? At(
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

        if (localAt(now) is not { PlayerClass: Demoman } local)
        {
            return null;
        }

        int from;

        if (_through is { } through && through < now && now - through <= MostStepped && ReferenceEquals(weaponCrits, _weaponCritsOf))
        {
            from = through + 1;
        }
        else
        {
            // `m_flLastNoChargeTime` going in needs no reading: a bind reads it only owing a melee crit or glowing, and either
            // follows a charge, which writes it first, inside the replay; before any write the constructor's 0 holds.
            from = StartOf(now, localAt, curtimeAt, frameTimeAt);
            (_last, _glowing, _player, _weaponCritsOf) = (0f, false, from > 0 ? localAt(from - 1) : null, weaponCrits);
        }

        for (int at = from; at < now; at++)
        {
            ScenePlayer? player = localAt(at);
            (_last, _glowing, _) = Step(_player, player, curtimeAt(at), frameTimeAt(at), _last, _glowing, weaponCrits);
            _player = player;
        }

        _through = now - 1;

        // The frame shown binds at its own moment, and is bound again whole when the next frame steps past it.
        return Step(_player, local, curtimeAt(now), frameTimeAt(tick), _last, _glowing, weaponCrits).Glow;
    }

    /// <summary>
    /// Where a replay to <paramref name="now"/> can start with the glow clear: just after a quiet run whose fade is surely out
    /// at its last tick, or the recording's start.
    /// </summary>
    /// <remarks>
    /// A quiet tick answers a quiet packet, so the fade's write — the first packet without the charge — is no later than the
    /// run's first tick's curtime, and writes stop while it glows: once the bind at the run's last tick reads a fade of
    /// nothing from that, it cleared it. The run must end on a bind, a tick the local player is recorded. Clocks, not a tick
    /// count: the frame clock trails the packet's by up to the drift limit and holds through a server pause, which holds the
    /// fade with it. ponytail: a linear walk, the fade's length in play, a pause's length or an unused melee crit's through
    /// one — on a jump only, which every frame of a rewind is; a checkpoint to step back from if rewinding through a pause
    /// measures slow.
    /// </remarks>
    private static int StartOf(int now, Func<int, ScenePlayer?> localAt, Func<double, float> curtimeAt, Func<double, float> frameTimeAt)
    {
        int quietTo = now - 1;
        float? quietEnd = null;

        for (int earliest = now - 1; earliest >= 0; earliest--)
        {
            ScenePlayer? earlier = localAt(earliest);

            // A charge or a melee crit owed glows on: the quiet run, if any, begins after it.
            if (earlier is { } recorded && Charging(recorded))
            {
                (quietTo, quietEnd) = (earliest - 1, null);
                continue;
            }

            // No bind where the player is not recorded: the run ends on the last tick he is.
            if (earlier is null && earliest == quietTo)
            {
                (quietTo, quietEnd) = (earliest - 1, null);
                continue;
            }

            quietEnd ??= frameTimeAt(quietTo);

            if (1f - MathF.Min((quietEnd.Value - curtimeAt(earliest)) / FadeSeconds, 1f) <= 0f)
            {
                return quietTo + 1;
            }
        }

        return 0;
    }

    /// <summary>One tick: the think's write, then the proxy's bind.</summary>
    /// <param name="before">The player as the previous packet left him, which the think reads; null where he was not.</param>
    /// <param name="player">The player as this tick records him, which the bind reads; null where he is not.</param>
    /// <param name="curtime">The packet's curtime, where the think writes.</param>
    /// <param name="frameTime">The frame's curtime, where the proxy binds.</param>
    /// <param name="last">`m_flLastNoChargeTime` going in.</param>
    /// <param name="glowing">`m_bChargeGlowing` going in.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches, or null.</param>
    private static (float Last, bool Glowing, float? Glow) Step(
        ScenePlayer? before, ScenePlayer? player, float curtime, float frameTime, float last, bool glowing,
        Func<ScenePlayer, bool>? weaponCrits)
    {
        // `OnPreDataChanged` → `SharedThink` → `ConditionThink` → `UpdateChargeMeter`, on the player before the packet's
        // data lands. On a tick with no packet `before` is the last packet's state AFTER its data, written at that
        // packet's curtime: harmless only because the next packet checks the same state and writes again, and no bind
        // between reads `m_flLastNoChargeTime` — a write needs a charge (the bind is the charge branch) or no glow.
        if (before is { PlayerClass: Demoman } thinking &&
            (thinking.Conditions.Has(PlayerConditions.ShieldCharge) || ((thinking.ChargeMeter ?? 100f) < 100f && !glowing)))
        {
            last = curtime;
        }

        if (player is not { } bound)
        {
            return (last, glowing, null);
        }

        (bool next, float? glow) = Bind(bound, frameTime, last, glowing, weaponCrits);

        return (last, next, glow);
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
