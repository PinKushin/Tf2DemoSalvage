using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One stretch of a player's crit-boost glow.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Weapon">The weapon entity it was created on: his active weapon when it began, kept through a switch.</param>
/// <param name="Team">His team, which picks the colour.</param>
/// <param name="From">The tick the effect is stepped from: its first, or one second before a seek met it.</param>
/// <param name="Stop">Always null: the engine destroys the effect the moment it stops.</param>
public readonly record struct CritBoostRun(int Entity, int Weapon, int Team, int From, int? Stop);

/// <summary>Which players' weapons glow crit-boosted, since when and on which weapon — <c>UpdateCritBoostEffect</c> (B903).</summary>
/// <remarks>
/// The engine's function is quoted in `CritBoostEffectsConformanceTests`. Two things about it decide the shape here:
///
/// - **It never moves an effect.** `CTFCondition_CritBoost::OnThink` means to transfer it on a weapon switch, but calls the
///   update with `kCritBoost_Ignore`, which only restarts emission on the effect that exists — so the glow stays on the
///   weapon that was active when it began. Only a fresh start (the boost beginning, or an uncloak's `ForceRefresh`) picks
///   the weapon held then. A seek met inside a run walks back to the event that decided it.
/// - **It runs on events, not every frame** — a condition added or removed, a refresh, the condition think after a
///   switch (see `Step`). Between them the effect keeps what it was.
/// - **It never fades.** A display that ends calls `StopEmissionAndDestroyImmediately`, so a run is dropped the tick it
///   stops, and a seek replays one second: the `_glow` child's longest life.
///
/// *Not built:* the local player's glow, which goes on view model 0 in `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT`; and the
/// `Weapon_General.CritPower` loop.
/// </remarks>
public sealed class CritBoostEffects
{
    /// <summary>How far back a seek replays: one second, the longest life of the effect's particles.</summary>
    public const int WindowTicks = 66;

    /// <summary>`TF_TEAM_RED`.</summary>
    private const int Red = 2;

    /// <summary>The attribute class `CanBeCritBoosted` hooks.</summary>
    private const string NoCritBoost = "no_crit_boost";

    /// <summary>Each player's glow by team: a run per stretch the effect exists.</summary>
    private readonly TickRuns<(int Entity, int Team)> _runsOf = new(WindowTicks, 0);

    /// <summary>What <see cref="At"/> hands back, reused.</summary>
    private readonly List<CritBoostRun> _runs = [];

    /// <summary>The system for a team: red for `TF_TEAM_RED`, blue for any other.</summary>
    /// <param name="team">The team number.</param>
    /// <returns>The particle system's name.</returns>
    public static string EffectName(int team) => team == Red ? "critgun_weaponmodel_red" : "critgun_weaponmodel_blu";

    /// <summary>Whether, and in which team's colour, a player other than the local one shows the glow on his world weapon.</summary>
    /// <param name="player">The player.</param>
    /// <param name="localEntity">The local player's entity — the recorder — or null when the demo has none.</param>
    /// <param name="canBeCritBoosted">`CanBeCritBoosted` of his active weapon: its `no_crit_boost` hook is zero.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches (<see cref="WeaponCrits"/>), or null.</param>
    /// <returns>His team, or null when he shows none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="canBeCritBoosted"/> is null.</exception>
    /// <remarks>
    /// The disguise-team colour at :7576-7580 is unreachable for anyone but the local player: a disguised non-local player
    /// is not displayed at all (:7517-7520).
    /// </remarks>
    public static int? ShownTeam(
        ScenePlayer player, int? localEntity, Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits = null)
    {
        ArgumentNullException.ThrowIfNull(canBeCritBoosted);

        PlayerConditions conditions = player.Conditions;

        if (player.EntityIndex == localEntity ||
            player.ActiveWeapon is null ||
            player.Team is not { } team ||
            !(IsCritBoosted(player, weaponCrits) ||
              conditions.Has(PlayerConditions.EnergyBuff) ||
              conditions.Has(PlayerConditions.SniperChargeRageBuff)) ||
            !canBeCritBoosted(player) ||
            conditions.IsStealthed ||
            conditions.Has(PlayerConditions.Disguised) ||
            (player.IsEnemy && conditions.Has(PlayerConditions.StealthedBlink)))
        {
            return null;
        }

        return team;
    }

    /// <summary>`CTFPlayerShared::IsCritBoosted` on the client (`tf_player_shared.cpp:8056-8095`).</summary>
    /// <param name="player">The player.</param>
    /// <param name="weaponCrits">The active weapon's branches (<see cref="WeaponCrits"/>), or null where nothing can read them.</param>
    /// <returns>Whether he is crit-boosted.</returns>
    public static bool IsCritBoosted(ScenePlayer player, Func<ScenePlayer, bool>? weaponCrits) =>
        player.Conditions.AllWeaponCritBoosted || (weaponCrits?.Invoke(player) ?? false);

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
            if (player.WeaponClass is not { } weapon || weapons.WeaponType(weapon, player.PlayerClass) is not { } type)
            {
                return false;
            }

            if (player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) && type == PrimaryWeaponType)
            {
                return true;
            }

            if (hooks is null || player.MaxHealth is not ({ } max and not 0) || (player.EntityHealth ?? player.Health) is not { } health)
            {
                return false;
            }

            float fraction = Math.Clamp((float)health / max, 0f, 1f);

            if (fraction >= 1f)
            {
                return false;
            }

            float percent = player.ActiveWeaponItem() is { } item
                ? hooks.OnItem(player, item, CritHealthPercent, 1f)
                : hooks.OnItemWithoutAttributes(player, CritHealthPercent, 1f);

            return percent < 1f && fraction < percent;
        };
    }

    /// <summary>`TF_WPN_TYPE_PRIMARY`.</summary>
    private const int PrimaryWeaponType = 0;

    /// <summary>The attribute class of the low-health crits.</summary>
    private const string CritHealthPercent = "mult_crit_when_health_is_below_percent";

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

    /// <summary>Every glow that exists at a tick.</summary>
    /// <param name="tick">The tick being shown.</param>
    /// <param name="playersAt">The recorded players on a tick.</param>
    /// <param name="localEntity">The local player's entity, or null.</param>
    /// <param name="canBeCritBoosted">`CanBeCritBoosted` of a player's active weapon.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches, or null.</param>
    /// <returns>The effects, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<CritBoostRun> At(
        int tick,
        Func<int, IReadOnlyList<ScenePlayer>> playersAt,
        int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits = null)
    {
        ArgumentNullException.ThrowIfNull(playersAt);
        ArgumentNullException.ThrowIfNull(canBeCritBoosted);

        _runs.Clear();

        foreach (TickRun<(int Entity, int Team)> run in _runsOf.At(tick, (walked, showing) =>
        {
            IReadOnlyList<ScenePlayer> before = playersAt(walked - 1);

            foreach (ScenePlayer player in playersAt(walked))
            {
                if (player.EntityIndex == localEntity)
                {
                    continue;
                }

                int entity = player.EntityIndex;
                Glow? held = _held.TryGetValue(entity, out (int Tick, Glow? Effect) known) && known.Tick == walked - 1
                    ? known.Effect
                    : Settle(entity, walked - 1, playersAt, canBeCritBoosted, weaponCrits);
                held = Step(held, player, Of(before, entity), canBeCritBoosted, weaponCrits);
                _held[entity] = (walked, held);

                if (held is { } glow)
                {
                    showing.Add((entity, glow.Team));
                }
            }
        }))
        {
            int weapon = _held.TryGetValue(run.Key.Entity, out (int Tick, Glow? Effect) known) && known.Effect is { } glow
                ? glow.Weapon
                : 0;
            _runs.Add(new CritBoostRun(run.Key.Entity, weapon, run.Key.Team, run.From, null));
        }

        return _runs;
    }

    /// <summary>A player's effect: the team colour it was created in and the weapon it was created on.</summary>
    private readonly record struct Glow(int Team, int Weapon);

    /// <summary>Each player's effect after the last tick walked.</summary>
    private readonly Dictionary<int, (int Tick, Glow? Effect)> _held = [];

    /// <summary>How far back a seek looks for the event that decided a player's effect: thirty seconds.</summary>
    private const int SettleTicks = 66 * 30;

    /// <summary>The conditions whose `OnConditionAdded` and `OnConditionRemoved` call `UpdateCritBoostEffect()`.</summary>
    /// <remarks>
    /// `tf_player_shared.cpp:1614-1635` and `:1904-1925` (the crit boosts, through `OnAddCritBoost`/`OnRemoveCritBoost`),
    /// `:1618`/`:1908` (35, `OnAddDemoCharge`/`OnRemoveDemoCharge`), `:1699` (19, the energy drink), and 11 through the
    /// condition list (`CTFCondition_CritBoost::OnAdded`/`OnRemoved`, `tf_condition.cpp:351-368`).
    /// </remarks>
    private static readonly int[] UpdatingConditions =
        [PlayerConditions.CritBoosted, PlayerConditions.EnergyBuff, 33, 34, 35, 37, 38, 39, 40, PlayerConditions.CritBoostedRageBuff,
         PlayerConditions.SniperChargeRageBuff, 56, 105];

    /// <summary>
    /// The effect at a tick a seek met, replayed from the last event that decided it: the player's arrival, a refresh,
    /// or an update that found nothing to display.
    /// </summary>
    private static Glow? Settle(
        int entity, int tick, Func<int, IReadOnlyList<ScenePlayer>> playersAt, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits)
    {
        int from = tick;

        // ponytail: a linear walk back per player per seek, capped at SettleTicks; an effect no event touched for longer
        // is taken as created at the cap's edge. Index condition changes per player if a seek ever shows it.
        while (from > tick - SettleTicks)
        {
            if (Of(playersAt(from), entity) is not { } now)
            {
                break;
            }

            if (Of(playersAt(from - 1), entity) is not { } earlier || Decided(now, earlier, canBeCritBoosted, weaponCrits))
            {
                break;
            }

            from--;
        }

        Glow? held = null;

        for (int walked = from; walked <= tick; walked++)
        {
            if (Of(playersAt(walked), entity) is { } now)
            {
                // The cap's edge is taken as an arrival: no player before it, so an update and no effect to keep.
                held = Step(held, now, walked == tick - SettleTicks ? null : Of(playersAt(walked - 1), entity), canBeCritBoosted, weaponCrits);
            }
        }

        return held;
    }

    /// <summary>Whether a tick's events fix the effect whatever it was before: a refresh, or an update with nothing to show.</summary>
    private static bool Decided(
        ScenePlayer now, ScenePlayer earlier, Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits)
    {
        (bool update, bool refresh) = Events(now, earlier);
        return refresh || (update && !Displays(now, canBeCritBoosted, weaponCrits));
    }

    /// <summary>
    /// One tick of `UpdateCritBoostEffect`'s callers for a player other than the local one: the effect he holds after it.
    /// </summary>
    /// <remarks>
    /// The engine updates on events, never every frame. A condition above added or removed calls it plainly; a cloak
    /// added does too (`OnAddStealthed`, `:6966`); a cloak removed (`:7073`) or a disguise added or removed (`:3388`,
    /// `:7256`) forces a refresh, which destroys the effect and makes it again on the weapon held now; and
    /// `CTFCondition_CritBoost::OnThink` (`tf_condition.cpp:370-393`) calls it while TF_COND_CRITBOOSTED holds and the
    /// effect sits on a weapon that is not the active one. `Weapon_Switch`'s call (`:11891`) runs on the client only for
    /// the local player's predicted switch, so a switch by anyone else is no event. Between events the effect keeps
    /// whatever it was, even where a fresh evaluation would answer otherwise (a health crossing the low-health percent,
    /// a switch away from a primary under the rage buff).
    /// *Interpolated:* a player with no record the tick before is taken as newly created, with no effect, and the
    /// condition think as running every tick.
    /// </remarks>
    private static Glow? Step(
        Glow? held, ScenePlayer now, ScenePlayer? earlier, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits)
    {
        (bool update, bool refresh) = earlier is { } before ? Events(now, before) : (true, false);

        if (earlier is null)
        {
            held = null;
        }

        update |= held is { } effect && now.Conditions.Has(PlayerConditions.CritBoosted) && now.ActiveWeapon != effect.Weapon;

        if (!update)
        {
            return held;
        }

        bool display = Displays(now, canBeCritBoosted, weaponCrits);

        // :7524-7539 — a refresh, or nothing to display, destroys it.
        if (refresh || !display)
        {
            held = null;
        }

        PlayerConditions conditions = now.Conditions;

        // :7562-7566 — an enemy cloaked, blinking or disguised returns before making one, keeping any that exists.
        if (!display ||
            (now.IsEnemy && (conditions.IsStealthed || conditions.Has(PlayerConditions.StealthedBlink) || conditions.Has(PlayerConditions.Disguised))))
        {
            return held;
        }

        // :7572-7598 — one that exists only restarts emission; none is made without a weapon.
        return held ?? (now.ActiveWeapon is { } weapon && now.Team is { } team ? new Glow(team, weapon) : null);
    }

    /// <summary>`bShouldDisplayCritBoostEffect` for a player other than the local one, `tf_player_shared.cpp:7503-7520`.</summary>
    private static bool Displays(ScenePlayer player, Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits)
    {
        PlayerConditions conditions = player.Conditions;

        return (IsCritBoosted(player, weaponCrits) ||
                conditions.Has(PlayerConditions.EnergyBuff) ||
                conditions.Has(PlayerConditions.SniperChargeRageBuff)) &&
               (player.ActiveWeapon is null || canBeCritBoosted(player)) &&
               !conditions.IsStealthed &&
               !conditions.Has(PlayerConditions.Disguised);
    }

    /// <summary>Which `UpdateCritBoostEffect` calls a tick's condition changes make: a plain update, and a forced refresh.</summary>
    private static (bool Update, bool Refresh) Events(ScenePlayer now, ScenePlayer earlier)
    {
        PlayerConditions current = now.Conditions;
        PlayerConditions was = earlier.Conditions;
        bool update = false;

        foreach (int condition in UpdatingConditions)
        {
            update |= current.Has(condition) != was.Has(condition);
        }

        bool uncloaked = (was.Has(PlayerConditions.Stealthed) && !current.Has(PlayerConditions.Stealthed)) ||
                         (was.Has(PlayerConditions.StealthedUserBuff) && !current.Has(PlayerConditions.StealthedUserBuff));
        bool cloaked = (!was.Has(PlayerConditions.Stealthed) && current.Has(PlayerConditions.Stealthed)) ||
                       (!was.Has(PlayerConditions.StealthedUserBuff) && current.Has(PlayerConditions.StealthedUserBuff));
        bool refresh = uncloaked || current.Has(PlayerConditions.Disguised) != was.Has(PlayerConditions.Disguised);

        return (update || cloaked || refresh, refresh);
    }

    /// <summary>A player by entity among a tick's players, or null.</summary>
    private static ScenePlayer? Of(IReadOnlyList<ScenePlayer> players, int entity) => PlayerLookup.Of(players, entity);
}
