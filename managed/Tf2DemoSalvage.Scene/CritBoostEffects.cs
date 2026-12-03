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

    /// <summary>Drops every player's remembered effect, so the next tick settles afresh.</summary>
    /// <remarks>Call it when the weapon scripts or the item schema arrive: an effect remembered from before was decided without them.</remarks>
    public void Forget()
    {
        _changes.Clear();
        _now.Clear();
        _seen.Clear();
        _replayedFrom = null;
    }

    /// <summary>The system for a team: red for `TF_TEAM_RED`, blue for any other.</summary>
    /// <param name="team">The team number.</param>
    /// <returns>The particle system's name.</returns>
    public static string EffectName(int team) => team == Red ? "critgun_weaponmodel_red" : "critgun_weaponmodel_blu";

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
    /// <param name="firstTick">The recording's first tick, where the replay of every player's effect starts.</param>
    /// <returns>The effects, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<CritBoostRun> At(
        int tick,
        Func<int, IReadOnlyList<ScenePlayer>> playersAt,
        int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits = null,
        int firstTick = 0)
    {
        ArgumentNullException.ThrowIfNull(playersAt);
        ArgumentNullException.ThrowIfNull(canBeCritBoosted);

        _runs.Clear();

        if (!Equals(playersAt, _playersAt) || localEntity != _localEntity || firstTick != _firstTick)
        {
            Forget();
            _playersAt = playersAt;
            _localEntity = localEntity;
            _firstTick = firstTick;
        }

        ReplayTo(tick, firstTick, playersAt, localEntity, canBeCritBoosted, weaponCrits);

        foreach (TickRun<(int Entity, int Team)> run in _runsOf.At(tick, (walked, showing) =>
        {
            foreach (ScenePlayer player in playersAt(walked))
            {
                if (EffectAt(player.EntityIndex, walked) is { } glow)
                {
                    showing.Add((player.EntityIndex, glow.Team));
                }
            }
        }))
        {
            _runs.Add(new CritBoostRun(run.Key.Entity, EffectAt(run.Key.Entity, tick)?.Weapon ?? 0, run.Key.Team, run.From, null));
        }

        return _runs;
    }

    /// <summary>A player's effect: the team colour it was created in and the weapon it was created on.</summary>
    private readonly record struct Glow(int Team, int Weapon);

    /// <summary>Each player's effect, every change in tick order, from <see cref="_replayedFrom"/> to <see cref="_replayedTo"/>.</summary>
    /// <remarks>
    /// The effect has no lifetime: it lasts until an event destroys it, which may be any time before the shown tick. So a
    /// seek reads the state the playthrough reached rather than replaying a window (D270): the walk runs forward once,
    /// as playback would, and a seek back is a search.
    /// </remarks>
    private readonly Dictionary<int, List<(int Tick, Glow? Effect)>> _changes = [];

    /// <summary>Each player's effect after <see cref="_replayedTo"/>.</summary>
    private readonly Dictionary<int, Glow?> _now = [];

    /// <summary>Each player as last recorded, up to <see cref="_replayedTo"/>.</summary>
    private readonly Dictionary<int, ScenePlayer> _seen = [];

    /// <summary>The first tick replayed, or null before any.</summary>
    private int? _replayedFrom;

    /// <summary>The last tick replayed.</summary>
    private int _replayedTo;

    /// <summary>The players the log was replayed over, and the local player it left out.</summary>
    private Func<int, IReadOnlyList<ScenePlayer>>? _playersAt;

    /// <inheritdoc cref="_playersAt"/>
    private int? _localEntity;

    /// <summary>The recording's first tick the log was replayed from.</summary>
    private int _firstTick;

    /// <summary>Replays every player's effect forward to a tick, from where the recording's players begin.</summary>
    private void ReplayTo(
        int tick, int firstTick, Func<int, IReadOnlyList<ScenePlayer>> playersAt, int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits)
    {
        if (_replayedFrom is null)
        {
            // From the recording's first tick, where every player arrives with no effect to keep.
            _replayedFrom = firstTick;
            _replayedTo = firstTick - 1;
        }

        if (tick <= _replayedTo)
        {
            return;
        }

        for (int walked = _replayedTo + 1; walked <= tick; walked++)
        {
            foreach (ScenePlayer player in playersAt(walked))
            {
                int entity = player.EntityIndex;

                if (entity == localEntity)
                {
                    continue;
                }

                // The same C_TFPlayer seen last, across any dormancy: the effect is kept through it, and the conditions
                // are diffed against those it last had (`SyncConditions`, `tf_player_shared.cpp:1417-1421`).
                ScenePlayer? earlier = _seen.TryGetValue(entity, out ScenePlayer seen) && seen.SerialNumber == player.SerialNumber
                    ? seen
                    : null;
                _seen[entity] = player;

                Glow? held = _now.GetValueOrDefault(entity);
                Glow? next = Step(held, player, earlier, canBeCritBoosted, weaponCrits);

                if (next != held)
                {
                    _now[entity] = next;

                    if (!_changes.TryGetValue(entity, out List<(int Tick, Glow? Effect)>? changes))
                    {
                        changes = [];
                        _changes[entity] = changes;
                    }

                    changes.Add((walked, next));
                }
            }
        }

        _replayedTo = tick;
    }

    /// <summary>A player's effect at a replayed tick.</summary>
    private Glow? EffectAt(int entity, int tick)
    {
        if (!_changes.TryGetValue(entity, out List<(int Tick, Glow? Effect)>? changes))
        {
            return null;
        }

        int low = 0;
        int high = changes.Count - 1;
        Glow? found = null;

        while (low <= high)
        {
            int middle = (low + high) / 2;

            if (changes[middle].Tick <= tick)
            {
                found = changes[middle].Effect;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return found;
    }

    /// <summary>The conditions whose `OnConditionAdded` and `OnConditionRemoved` call `UpdateCritBoostEffect()`.</summary>
    /// <remarks>
    /// `tf_player_shared.cpp:1614-1635` and `:1904-1925` (the crit boosts, through `OnAddCritBoost`/`OnRemoveCritBoost`),
    /// `:1618`/`:1908` (35, `OnAddDemoCharge`/`OnRemoveDemoCharge`), `:1699` (19, the energy drink), and 11 through the
    /// condition list (`CTFCondition_CritBoost::OnAdded`/`OnRemoved`, `tf_condition.cpp:351-368`).
    /// </remarks>
    private static readonly int[] UpdatingConditions =
        [.. PlayerConditions.AllWeaponCritConditions, PlayerConditions.EnergyBuff, PlayerConditions.CritBoostedRageBuff,
         PlayerConditions.SniperChargeRageBuff];

    /// <summary>
    /// One tick of `UpdateCritBoostEffect`'s callers for a player other than the local one: the effect he holds after it.
    /// </summary>
    /// <remarks>
    /// The engine updates on events, never every frame. A condition above added or removed calls it plainly; a cloak
    /// added does too (`OnAddStealthed`, `:6966`); a cloak removed (`:7073`) or a disguise added or removed (`:3388`,
    /// `:7256`) forces a refresh, which destroys the effect and makes it again on the weapon held now; and
    /// `CTFCondition_CritBoost::OnThink` (`tf_condition.cpp:370-393`) calls it while TF_COND_CRITBOOSTED holds and the
    /// effect sits on a weapon that is not the active one. `Weapon_Switch`'s call (`:11891`) is reached by anyone else's
    /// switch only when a delayed (`holster_anim_time`) one completes in `SharedThink` (`:3099-3101`); an instant switch
    /// by anyone but the local player is no event. Between events the effect keeps whatever it was, even where a fresh
    /// evaluation would answer otherwise (a health crossing the low-health percent, a switch away from a primary under
    /// the rage buff). A player with no earlier record, or a new one in his slot, arrives with no effect.
    /// *Interpolated:* the condition think as running every tick, and a delayed switch as completing on the tick its
    /// networked time clears rather than when the client's curtime passes it.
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

        // `SharedThink` (:3099-3101) retries a delayed switch for every player; the one that completes reaches
        // `Weapon_Switch`'s update (:11819-11825, :11891). Taken on the tick the pending time clears.
        bool switched = earlier.HolsterAnimTime > 0f && now.HolsterAnimTime is not > 0f;

        return (update || cloaked || refresh || switched, refresh);
    }
}
