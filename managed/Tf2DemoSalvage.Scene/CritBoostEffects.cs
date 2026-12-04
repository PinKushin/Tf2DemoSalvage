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
///   the weapon held then.
/// - **It runs on events, not every frame** — a condition added or removed, a refresh (see `Step`), and the think a
///   packet runs before its data lands (see `ReplayTo`). Between them the effect keeps what it was, however long, so every player's effect is replayed
///   from the recording's first tick and a seek reads what the playthrough reached (D270).
/// - **It never fades.** A display that ends calls `StopEmissionAndDestroyImmediately`, so a run is dropped the tick it
///   stops; a seek steps the particles of a run met already going from one second back, the `_glow` child's longest
///   life.
///
/// *Not built:* the local player's glow, which goes on view model 0 in `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT`; and the
/// `Weapon_General.CritPower` loop.
/// </remarks>
public sealed class CritBoostEffects
{
    /// <summary>How far back a seek steps a running effect's particles: one second, their longest life.</summary>
    public const int WindowTicks = 66;

    /// <summary>`TF_TEAM_RED`.</summary>
    private const int Red = 2;

    /// <summary>The attribute class `CanBeCritBoosted` hooks.</summary>
    private const string NoCritBoost = "no_crit_boost";

    /// <summary>Each player's glow by team: a run per stretch the effect exists.</summary>
    private TickRuns<(int Entity, Glow Effect)> _runsOf = new(WindowTicks, 0);

    /// <summary>What <see cref="At"/> hands back, reused.</summary>
    private readonly List<CritBoostRun> _runs = [];

    /// <summary>Drops every player's remembered effect and run, so the next tick replays afresh.</summary>
    private void Forget()
    {
        _changes.Clear();
        _now.Clear();
        _seen.Clear();
        _deletes.Clear();
        _replayedTo = null;
        _lastFrame = null;
        _runsOf = new(WindowTicks, 0);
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
    /// <param name="curtimeAt">`gpGlobals->curtime` at a tick, which a delayed weapon switch waits on; null completes none.</param>
    /// <param name="deletedAfter">
    /// The first tick after a given one that an entity index was deleted (`EntityDormancy.DeletedAfter`), or null where
    /// nothing is known, which deletes nothing.
    /// </param>
    /// <returns>The effects, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// Another <paramref name="playersAt"/>, <paramref name="localEntity"/>, <paramref name="firstTick"/> or
    /// <paramref name="weaponCrits"/> forgets everything replayed: the last is made anew when the weapon scripts or the item
    /// schema arrive, and an effect decided before then was decided without them. <paramref name="curtimeAt"/>,
    /// <paramref name="deletedAfter"/> and <paramref name="canBeCritBoosted"/> belong to the timeline and the schema those
    /// name, and are not compared.
    /// </remarks>
    public IReadOnlyList<CritBoostRun> At(
        int tick,
        Func<int, IReadOnlyList<ScenePlayer>> playersAt,
        int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits = null,
        int firstTick = 0,
        Func<int, float>? curtimeAt = null,
        Func<int, int, int?>? deletedAfter = null)
    {
        ArgumentNullException.ThrowIfNull(playersAt);
        ArgumentNullException.ThrowIfNull(canBeCritBoosted);

        _runs.Clear();

        if (!Equals(playersAt, _playersAt) || localEntity != _localEntity || firstTick != _firstTick ||
            !Equals(weaponCrits, _weaponCrits))
        {
            Forget();
            _playersAt = playersAt;
            _localEntity = localEntity;
            _firstTick = firstTick;
            _weaponCrits = weaponCrits;
        }

        ReplayTo(tick, playersAt, canBeCritBoosted, weaponCrits, curtimeAt, deletedAfter);

        // Every effect the log holds, a dormant player's included: the engine keeps it through dormancy, only not drawn
        // (`particle_property.cpp:465-475`), so his run and its age carry on and the draw skips him while he is absent. A
        // deleted player's ended in the log at his deletion.
        foreach (TickRun<(int Entity, Glow Effect)> run in _runsOf.At(tick, (walked, showing) =>
        {
            foreach (int entity in _changes.Keys)
            {
                if (EffectAt(entity, walked) is { } glow)
                {
                    showing.Add((entity, glow));
                }
            }
        }))
        {
            _runs.Add(new CritBoostRun(run.Key.Entity, run.Key.Effect.Weapon, run.Key.Effect.Team, run.From, null));
        }

        return _runs;
    }

    /// <summary>A player's effect: the team colour it was created in and the weapon it was created on.</summary>
    /// <remarks>
    /// And the tick it was made, which is what makes it this effect: one remade by a refresh or for a new player in the
    /// slot is a new effect whose particles start afresh, even on the same weapon in the same colour.
    /// </remarks>
    private readonly record struct Glow(int Team, int Weapon, int Made);

    /// <summary>Each player's effect, every change in tick order, from <see cref="_firstTick"/> to <see cref="_replayedTo"/>.</summary>
    /// <remarks>
    /// The effect has no lifetime: it lasts until an event destroys it, which may be any time before the shown tick. So a
    /// seek reads the state the playthrough reached rather than replaying a window (D270): the walk runs forward once,
    /// as playback would, and a seek back is a search.
    /// </remarks>
    private readonly Dictionary<int, List<(int Tick, Glow? Effect)>> _changes = [];

    /// <summary>Each player's effect after <see cref="_replayedTo"/>.</summary>
    private readonly Dictionary<int, Glow?> _now = [];

    /// <summary>
    /// Each player as last recorded, up to <see cref="_replayedTo"/>, and the client's own `m_flHolsterAnimTime` after it.
    /// </summary>
    private readonly Dictionary<int, (ScenePlayer Player, float Holster)> _seen = [];

    /// <summary>The tick each player seen with an effect is next deleted, where one is known.</summary>
    private readonly Dictionary<int, int> _deletes = [];

    /// <summary>Deletes reached on a walked tick, gathered before they are applied.</summary>
    private readonly List<int> _deleted = [];

    /// <summary>The last tick replayed, or null before any.</summary>
    private int? _replayedTo;

    /// <summary>The players the log was replayed over, and the local player it left out.</summary>
    private Func<int, IReadOnlyList<ScenePlayer>>? _playersAt;

    /// <inheritdoc cref="_playersAt"/>
    private int? _localEntity;

    /// <summary>The recording's first tick the log was replayed from.</summary>
    private int _firstTick;

    /// <summary>The frame the last walked packet handed over.</summary>
    private IReadOnlyList<ScenePlayer>? _lastFrame;

    /// <summary>The weapon branches the log was replayed with.</summary>
    private Func<ScenePlayer, bool>? _weaponCrits;

    /// <summary>Replays every player's effect forward to a tick, from where the recording's players begin.</summary>
    /// <remarks>
    /// ponytail: the first seek deep into a recording walks every tick of every player once; incremental after.
    /// </remarks>
    private void ReplayTo(
        int tick, Func<int, IReadOnlyList<ScenePlayer>> playersAt, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, Func<int, float>? curtimeAt, Func<int, int, int?>? deletedAfter)
    {
        // From the recording's first tick, where every player arrives with no effect to keep.
        int replayedTo = _replayedTo ?? _firstTick - 1;

        if (tick <= replayedTo)
        {
            return;
        }

        for (int walked = replayedTo + 1; walked <= tick; walked++)
        {
            float? curtime = curtimeAt?.Invoke(walked);

            // `UpdateOnRemove` removes every condition (`c_tf_player.cpp:4212`, `tf_player_shared.cpp:1545-1564`), each
            // removal updating the effect (`tf_condition.cpp:363-368`): a deletion ends it, where dormancy keeps it.
            // *Interpolated:* an effect held by a weapon branch alone dies with the weapon, taken as the same tick.
            // Before the players, so a new one in the slot on the same tick arrives fresh.
            _deleted.Clear();

            foreach ((int entity, int at) in _deletes)
            {
                if (at <= walked)
                {
                    _deleted.Add(entity);
                }
            }

            foreach (int entity in _deleted)
            {
                _deletes.Remove(entity);
                _seen.Remove(entity);
                Record(entity, walked, null);
            }

            // Everything below runs on a packet: `PlayersAt` answers the last frame at or before a tick, so a tick with
            // no packet hands back the same frame and nothing thinks or lands (`tf_player_shared.cpp:1425-1430`).
            IReadOnlyList<ScenePlayer> frame = playersAt(walked);

            if (ReferenceEquals(frame, _lastFrame))
            {
                continue;
            }

            _lastFrame = frame;

            foreach (ScenePlayer player in frame)
            {
                int entity = player.EntityIndex;

                if (entity == _localEntity)
                {
                    continue;
                }

                // The same C_TFPlayer seen last, across any dormancy: the effect is kept through it, and the conditions
                // are diffed against those it last had (`SyncConditions`, `tf_player_shared.cpp:1417-1421`).
                bool same = _seen.TryGetValue(entity, out (ScenePlayer Player, float Holster) seen) &&
                    seen.Player.SerialNumber == player.SerialNumber;
                (ScenePlayer? earlier, float holster) = same ? (seen.Player, seen.Holster) : ((ScenePlayer?)null, 0f);

                // A player with no earlier record, or a new one in his slot, arrives with no effect.
                Glow? held = earlier is null ? null : _now.GetValueOrDefault(entity);

                // `OnPreDataChanged` → `SharedThink`, before this packet's data lands (`tf_player_shared.cpp:1413-1430`),
                // and only on a packet: a dormant player receives none and does not think, so a switch that came due while
                // he was away completes on his return. A delayed switch due by curtime completes on the client's own copy of
                // the time: `Weapon_Switch` clears it, switches to `m_hSwitchTo` and updates the effect (:11819-11825,
                // :11891).
                if (earlier is { } before)
                {
                    // `ConditionThink` first (:3170): `CTFCondition_CritBoost::OnThink` updates while TF_COND_CRITBOOSTED
                    // holds and the effect is not on the active weapon (`tf_condition.cpp:370-393`), both as held.
                    if (held is { } effect && before.Conditions.Has(PlayerConditions.CritBoosted) && before.ActiveWeapon != effect.Weapon)
                    {
                        held = Update(held, before, false, canBeCritBoosted, weaponCrits, walked);
                    }

                    // A ghost cannot switch: `Weapon_Switch` returns before clearing the time or updating (:11792-11796),
                    // and the think retries. The switch is to `m_hSwitchTo` as held; a null one leaves the active weapon
                    // (`basecombatcharacter_shared.cpp:40-41`). *Interpolated:* `Weapon_CanSwitchTo` refusing is not
                    // modelled.
                    if (holster > 0f && curtime >= holster && !before.Conditions.Has(PlayerConditions.HalloweenGhostMode))
                    {
                        holster = 0f;
                        ScenePlayer switched = before with { ActiveWeapon = before.SwitchTo ?? before.ActiveWeapon };
                        held = Update(held, switched, false, canBeCritBoosted, weaponCrits, walked);
                    }
                }

                // The data lands: the client's copy takes the server's time only when the server sent a new one, so one time
                // completes once. The same time is the same bits, as sent.
                if (earlier is not { HolsterAnimTime: { } sent } ||
                    BitConverter.SingleToInt32Bits(sent) != BitConverter.SingleToInt32Bits(player.HolsterAnimTime ?? 0f))
                {
                    holster = player.HolsterAnimTime ?? 0f;
                }

                _seen[entity] = (player, holster);

                Glow? next = Step(held, player, earlier, canBeCritBoosted, weaponCrits, walked);
                Record(entity, walked, next);

                if (next is not null && !_deletes.ContainsKey(entity) && deletedAfter?.Invoke(entity, walked) is { } deleted)
                {
                    _deletes[entity] = deleted;
                }
            }
        }

        _replayedTo = tick;
    }

    /// <summary>Notes a player's effect at a walked tick, logging it where it changed.</summary>
    private void Record(int entity, int tick, Glow? effect)
    {
        if (_now.GetValueOrDefault(entity) == effect)
        {
            return;
        }

        _now[entity] = effect;

        if (!_changes.TryGetValue(entity, out List<(int Tick, Glow? Effect)>? changes))
        {
            changes = [];
            _changes[entity] = changes;
        }

        changes.Add((tick, effect));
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
    /// The `UpdateCritBoostEffect` calls a packet's data makes for a player other than the local one, once it has landed
    /// (`OnDataChanged`, after the think <see cref="ReplayTo"/> runs before it): the effect he holds after them.
    /// </summary>
    /// <remarks>
    /// The engine updates on events, never every frame. A condition above added or removed calls it plainly; a cloak
    /// added does too (`OnAddStealthed`, `:6966`); a cloak removed (`:7073`) or a disguise added or removed (`:3388`,
    /// `:7256`) forces a refresh, which destroys the effect and makes it again on the weapon held now. The other two
    /// callers run in the think before the data: `CTFCondition_CritBoost::OnThink` and a delayed switch completing
    /// (`Weapon_Switch`, `:11891`); an instant switch by anyone but the local player is no event. Between events the
    /// effect keeps whatever it was, even where a fresh evaluation would answer otherwise (a health crossing the low-health
    /// percent, a switch away from a primary under the rage buff). A player arriving has his conditions diffed against
    /// none (a created player's `SyncConditions`, `:1417-1421`), so one arriving with no condition that updates makes none
    /// even where his weapon would crit.
    /// </remarks>
    private static Glow? Step(
        Glow? held, ScenePlayer now, ScenePlayer? earlier, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, int tick)
    {
        (bool update, bool refresh) = Events(now, earlier ?? now with { Conditions = default });

        return update ? Update(held, now, refresh, canBeCritBoosted, weaponCrits, tick) : held;
    }

    /// <summary>`UpdateCritBoostEffect` (`tf_player_shared.cpp:7501-7613`) for a player other than the local one.</summary>
    private static Glow? Update(
        Glow? held, ScenePlayer now, bool refresh, Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits,
        int tick)
    {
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
        return held ?? (now.ActiveWeapon is { } weapon && now.Team is { } team ? new Glow(team, weapon, tick) : null);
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
}
