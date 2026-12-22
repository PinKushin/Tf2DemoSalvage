using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One crit-boost glow a player holds, or one stopped that still has particles.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Weapon">The weapon entity it was created on: his active weapon when it began, kept through a switch.</param>
/// <param name="Team">His team, which picks the colour.</param>
/// <param name="Made">The tick of the frame that made it.</param>
/// <param name="OnViewModel">
/// The local player's: on view model 0 (<paramref name="Weapon"/> is <see cref="CritBoostGlow.ViewModelEntity"/>), in
/// `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (`tf_player_shared.cpp:7555-7557`, `:7587-7593`).
/// </param>
/// <param name="Released">
/// The tick its weapon was deleted, or null: its property released it (`particle_property.cpp:69-74`), so emission stops
/// there and its points, which nothing moves any more, stay where the weapon last was.
/// </param>
/// <param name="Rearmed">
/// The tick an update restarted a released effect's emission (`StartEmission`, `tf_player_shared.cpp:7595-7598`), or null.
/// </param>
/// <param name="Stop">
/// The tick a released effect was stopped by a refresh or the display ending, from which it only fades (`StopEmission()`,
/// `tf_player_shared.cpp:7533-7536`), or null: an owned effect's every end destroys it at once.
/// </param>
public readonly record struct CritBoostRun(
    int Entity, int Weapon, int Team, int Made, bool OnViewModel = false, int? Released = null, int? Rearmed = null, int? Stop = null);

/// <summary>A player's `Weapon_General.CritPower` loop, `m_pCritBoostSoundLoop` (`tf_player_shared.cpp:7603-7611`).</summary>
/// <param name="Entity">The player, whose entity it plays from.</param>
/// <param name="Made">The tick it was made: one remade by a refresh is a new loop, started again.</param>
public readonly record struct CritPowerLoop(int Entity, int Made);

/// <summary>What the crit boosts leave behind on the client outside any player, kept by the host across entity lists.</summary>
public sealed class CritBoostFeed
{
    private readonly List<ChargeCritEdge> _chargeCrits = [];

    /// <summary>Every demo charge's crit added or removed so far, in tick order (B906).</summary>
    public IReadOnlyList<ChargeCritEdge> ChargeCrits => _chargeCrits;

    /// <summary>The effects whose emission `StopEmission()` ended, which the particle manager still holds as they fade.</summary>
    private readonly List<CritBoostRun> _fading = [];

    /// <summary>A demo charge's crit added or removed.</summary>
    /// <param name="edge">The change.</param>
    internal void Add(ChargeCritEdge edge) => _chargeCrits.Add(edge);

    /// <summary>A released effect stopped for good.</summary>
    /// <param name="run">The effect, with its stop.</param>
    internal void Fade(CritBoostRun run)
    {
        _fading.RemoveAll(old => old.Stop + CritBoostGlow.WindowTicks <= run.Stop);
        _fading.Add(run);
    }

    /// <summary>Adds each stopped effect that still has particles.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="into">Where to add them.</param>
    internal void Into(int tick, IList<CritBoostRun> into)
    {
        foreach (CritBoostRun run in _fading)
        {
            if (tick < run.Stop + CritBoostGlow.WindowTicks)
            {
                into.Add(run);
            }
        }
    }
}

/// <summary>The install's answers about a player's active weapon that `UpdateCritBoostEffect` asks.</summary>
/// <param name="WeaponCrits">`IsCritBoosted`'s active-weapon branches (`tf_player_shared.cpp:8075-8091`), or null for no install.</param>
/// <param name="CanBeCritBoosted">`CTFWeaponBase::CanBeCritBoosted` (`tf_weaponbase.cpp:6640-6645`), or null for yes.</param>
public readonly record struct CritWeaponRules(Func<ScenePlayer, bool>? WeaponCrits, Func<ScenePlayer, bool>? CanBeCritBoosted);

/// <summary>A player's crit-boost effect and its loop, `m_pCritBoostEffect` — <c>UpdateCritBoostEffect</c> (B903).</summary>
/// <remarks>
/// The engine's function is quoted in `CritBoostGlowConformanceTests`. Kept on the host's player, as `CTFPlayerShared`
/// keeps it, and goes with him. Three things about it decide the shape here:
///
/// - **It never moves an effect.** `CTFCondition_CritBoost::OnThink` means to transfer it on a weapon switch, but calls the
///   update with `kCritBoost_Ignore`, which only restarts emission on the effect that exists, so the glow stays on the
///   weapon that was active when it began. Only a fresh start (the boost beginning, or an uncloak's `ForceRefresh`) picks
///   the weapon held then.
/// - **It runs on events, not every frame**: a condition added or removed, a refresh, and the think a packet runs before its
///   data lands. Between them the effect keeps what it was, even where a fresh evaluation would answer otherwise (a health
///   crossing the low-health percent, a switch away from a primary under the rage buff).
/// - **It does not fade, but for one case.** A display that ends calls `StopEmissionAndDestroyImmediately`; only a weapon
///   deleted under it releases it: stopped, it is restarted by the next update that displays, fades when a refresh or the
///   display ending stops it, and if left alone finishes and is made again by the next update.
/// </remarks>
public sealed class CritBoostGlow
{
    /// <summary>How long a stopped effect still has particles, and how far back a landing steps one: the `_glow` child's one second.</summary>
    public const int WindowTicks = 66;

    /// <summary>The entity index view model 0's props are given, above every edict.</summary>
    public const int ViewModelEntity = 4096;

    /// <summary>
    /// `m_pCritBoostEffect`: null for none. <c>Released</c> while its weapon is deleted and he lives:
    /// `m_pCritBoostEffect` still names it, so an update that displays restarts its emission (:7595-7598, <c>Rearmed</c>)
    /// and a refresh or a display ending only stops it (:7533-7536), its owner reading null (`particles_new.h:152`).
    /// </summary>
    private CritBoostRun? _effect;

    /// <summary>`m_pCritBoostSoundLoop`'s make, or null for none: made with the effect and destroyed only by an update.</summary>
    private int? _loop;

    /// <summary>The client's own `m_flHolsterAnimTime`, which a completed switch clears.</summary>
    private float _holster;

    /// <summary>`m_flHolsterAnimTime` as last received.</summary>
    private float _sentHolster;

    /// <summary>The player as his last update left him, which the next one's think reads; null while nothing it does could need him.</summary>
    private ScenePlayer? _before;

    /// <summary>The conditions whose `OnConditionAdded` and `OnConditionRemoved` call `UpdateCritBoostEffect()`.</summary>
    /// <remarks>
    /// `tf_player_shared.cpp:1614-1635` and `:1904-1925` (the crit boosts, through `OnAddCritBoost`/`OnRemoveCritBoost`),
    /// `:1618`/`:1908` (35, `OnAddDemoCharge`/`OnRemoveDemoCharge`), `:1699` (19, the energy drink), and 11 through the
    /// condition list (`CTFCondition_CritBoost::OnAdded`/`OnRemoved`, `tf_condition.cpp:351-368`).
    /// </remarks>
    private static readonly int[] UpdatingConditions =
        [.. PlayerConditions.AllWeaponCritConditions, PlayerConditions.EnergyBuff, PlayerConditions.CritBoostedRageBuff,
         PlayerConditions.SniperChargeRageBuff];

    /// <summary>`CTFPlayerShared::IsCritBoosted` on the client (`tf_player_shared.cpp:8056-8095`).</summary>
    /// <param name="player">The player.</param>
    /// <param name="weaponCrits">The active weapon's branches (<see cref="CritWeaponRules.WeaponCrits"/>), or null where nothing can read them.</param>
    /// <returns>Whether he is crit-boosted.</returns>
    public static bool IsCritBoosted(ScenePlayer player, Func<ScenePlayer, bool>? weaponCrits) =>
        player.Conditions.AllWeaponCritBoosted || (weaponCrits?.Invoke(player) ?? false);

    /// <summary>Which `UpdateCritBoostEffect` calls a frame's condition changes make: a plain update, and a forced refresh.</summary>
    /// <param name="was">The conditions before the data.</param>
    /// <param name="now">The conditions after it.</param>
    /// <returns>Whether any runs, and whether one forces a refresh.</returns>
    /// <remarks>
    /// A condition above added or removed calls it plainly, and a cloak added (`OnAddStealthed`, `:6966`); a cloak removed
    /// (`:7073`) or a disguise added or removed (`:3388`, `:7256`) forces a refresh. A player arriving has his conditions
    /// diffed against none (a created player's `SyncConditions`, `:1417-1421`), so one arriving with no condition that updates
    /// makes none even where his weapon would crit.
    /// </remarks>
    internal static (bool Update, bool Refresh) Events(PlayerConditions was, PlayerConditions now)
    {
        bool update = false;

        foreach (int condition in UpdatingConditions)
        {
            update |= Added(condition) || Removed(condition);
        }

        bool cloaked = Added(PlayerConditions.Stealthed) || Added(PlayerConditions.StealthedUserBuff);
        bool refresh = Removed(PlayerConditions.Stealthed) || Removed(PlayerConditions.StealthedUserBuff) ||
            Added(PlayerConditions.Disguised) || Removed(PlayerConditions.Disguised);

        return (update || cloaked || refresh, refresh);

        bool Added(int condition) => !was.Has(condition) && now.Has(condition);

        bool Removed(int condition) => was.Has(condition) && !now.Has(condition);
    }

    /// <summary>One frame's data for a player: the think his first packet ran before it, then what it changed.</summary>
    /// <param name="update">What the frame's data did.</param>
    /// <param name="player">The player.</param>
    /// <param name="received">He as received, asked only when something here reads him; null, or null for him, leaves the effect as it is.</param>
    /// <param name="rules">What the install answers of his active weapon.</param>
    /// <param name="feed">Where a stopped effect goes on.</param>
    internal void DataChanged(
        in CritBoostUpdate update, ClientEntity player, Func<ClientEntity, ScenePlayer?>? received, CritWeaponRules rules, CritBoostFeed feed)
    {
        bool local = update.Local;

        // `OnPreDataChanged` → `SharedThink`, before the first packet's data lands (`tf_player_shared.cpp:1413-1430`), and
        // only on a packet: a dormant player receives none and does not think, so a switch that came due while he was away
        // completes on his return.
        if (_before is { } before)
        {
            before = before with { Conditions = update.Was };

            // `ConditionThink` (:3170): `CTFCondition_CritBoost::OnThink` updates while TF_COND_CRITBOOSTED holds, an effect
            // is set, and its owner is not `pWeapon` (`tf_condition.cpp:370-393`), all as held. `pWeapon` is the view model
            // for the local player, his effect's owner, so his think never updates, and the active weapon for another. A
            // released effect's owner is null (`particles_new.h:152`): a new weapon held updates it, as indices differ; one
            // still naming the deleted index reads null and does not, as indices match. Holding none, TF2 does not update
            // where indices differ, but an update then keeps the effect and restarts nothing: TF_COND_CRITBOOSTED with no
            // weapon displays (:7503-7511), `pWeapon` is null (:7572), and a cloak or a disguise was its own event first.
            int? owner = local ? ViewModelEntity : before.ActiveWeapon;

            if (_effect is { } effect && !Finished(effect, update.Tick) && update.Was.Has(PlayerConditions.CritBoosted) && owner != effect.Weapon)
            {
                Update(before, refresh: false, update, rules, feed);
            }

            // `InvisibilityThink` (:3096, :7979-7988) finds nothing here: the same check after the last data (:1497) cleared
            // the bit, on the same class, and nothing between changes either.

            // A delayed switch due by curtime completes on the client's own copy of the time: `Weapon_Switch` clears it,
            // switches to `m_hSwitchTo` and updates the effect (:11819-11836, :11891). A ghost cannot switch: it returns
            // before clearing the time or updating (:11792-11796), and the think retries. A null target leaves the active
            // weapon (`basecombatcharacter_shared.cpp:40-41`). *Interpolated:* `Weapon_CanSwitchTo` and `Holster`
            // refusing (:51-60) are not modelled.
            if (_holster > 0f && update.ThinkTime >= _holster && !update.Was.Has(PlayerConditions.HalloweenGhostMode))
            {
                _holster = 0f;
                Update(SwitchedTo(before), refresh: false, update, rules, feed);
            }
        }

        // The data lands. The client's copy of a value takes the server's only when the server sent a new one, so one time
        // completes once. The same time is the same bits, as sent.
        if (BitConverter.SingleToInt32Bits(_sentHolster) != BitConverter.SingleToInt32Bits(update.HolsterAnimTime))
        {
            _holster = _sentHolster = update.HolsterAnimTime;
        }

        (bool updates, bool refresh) = Events(update.Was, update.Landed);

        if (!updates && !update.Uncloaked && _effect is null && _loop is null && _holster <= 0f)
        {
            _before = null;

            return;
        }

        if (received?.Invoke(player) is not { } now)
        {
            return;
        }

        if (updates)
        {
            Update(now with { Conditions = update.Landed }, refresh, update, rules, feed);
        }

        // `InvisibilityThink` again after the data (:1497): `OnRemoveStealthed` forces a refresh (:1950-1952, :7073).
        if (update.Uncloaked)
        {
            Update(now with { Conditions = update.Now }, refresh: true, update, rules, feed);
        }

        _before = now;
    }

    /// <summary>
    /// The effect's weapon was deleted: its property stops the particles (`particle_property.cpp:69-74`, :259-279) and the
    /// effect is kept. The view model is not deleted under the local player's.
    /// </summary>
    /// <param name="weapon">The deleted entity.</param>
    /// <param name="tick">The tick.</param>
    internal void WeaponRemoved(int weapon, int tick)
    {
        if (_effect is { Released: null, OnViewModel: false } effect && effect.Weapon == weapon)
        {
            _effect = effect with { Released = tick };
        }
    }

    /// <summary>
    /// `UpdateOnRemove` removes every condition (`c_tf_player.cpp:4212`, `tf_player_shared.cpp:1545-1564`), each removal
    /// updating the effect (`tf_condition.cpp:363-368`): an owned one goes with him, a released one fades.
    /// </summary>
    /// <param name="tick">The tick.</param>
    /// <param name="feed">Where a stopped effect goes on.</param>
    /// <remarks>*Interpolated:* an effect held by a weapon branch alone dies with the weapon, taken as the same tick.</remarks>
    internal void Removed(int tick, CritBoostFeed feed) => Destroy(tick, feed);

    /// <summary>Adds the effect, a dormant player's included: it is kept through dormancy, emission stopped (`particle_property.cpp:465-475`).</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="into">Where to add it.</param>
    internal void Into(int tick, IList<CritBoostRun> into)
    {
        if (_effect is { } effect && !Finished(effect, tick))
        {
            into.Add(effect);
        }
    }

    /// <summary>Adds the loop: a weapon's deletion stops the particles, and a released effect finishes, but neither touches it.</summary>
    /// <param name="entity">The player.</param>
    /// <param name="into">Where to add it.</param>
    internal void LoopInto(int entity, IList<CritPowerLoop> into)
    {
        if (_loop is { } made)
        {
            into.Add(new CritPowerLoop(entity, made));
        }
    }

    /// <summary>
    /// Whether a released effect still stopped has finished: the manager deleted it and the `CUtlReference` nulled
    /// (`particlemgr.cpp:1582-1585`, `particles_new.h:334`), so only the loop is left and the next update that displays makes
    /// a new one (:7572-7584). *Interpolated:* when its last particle dies is the particles' question, which nothing here
    /// simulates; one second after the stop, the `_glow` child's longest life, bounds it.
    /// </summary>
    private static bool Finished(CritBoostRun effect, int tick) =>
        effect is { Released: { } stopped, Rearmed: null } && stopped + WindowTicks <= tick;

    /// <summary>`:7524-7548`: the effect destroyed, or only stopped when released, and the loop.</summary>
    private void Destroy(int tick, CritBoostFeed feed)
    {
        if (_effect is { Released: not null } released && !Finished(released, tick))
        {
            feed.Fade(released with { Stop = tick });
        }

        _effect = null;
        _loop = null;
    }

    /// <summary>`UpdateCritBoostEffect` (`tf_player_shared.cpp:7501-7613`).</summary>
    private void Update(ScenePlayer now, bool refresh, in CritBoostUpdate update, CritWeaponRules rules, CritBoostFeed feed)
    {
        PlayerConditions conditions = now.Conditions;
        bool local = update.Local;
        bool display = Displays(now, rules, local);

        // :7524-7548 — a refresh, or nothing to display.
        if (refresh || !display)
        {
            Destroy(update.Tick, feed);
        }

        // :7562-7566 — one not on the local player's team (`GetTeamNumber() != GetLocalPlayerTeam()`, not `IsEnemyPlayer`,
        // so every player on a SourceTV recording) cloaked, blinking or disguised returns before making one, keeping any
        // that exists.
        if (!display ||
            (!local && (now.Team ?? 0) != update.LocalTeam &&
             (conditions.IsStealthed || conditions.Has(PlayerConditions.StealthedBlink) || conditions.Has(PlayerConditions.Disguised))))
        {
            return;
        }

        // :7572-7598 — `if ( pWeapon )`, the view model for the local player: the effect `StartEmission`'d where one exists,
        // a released one's on its last points, else made. *Interpolated:* his view model is taken to exist, as it does from
        // his spawn.
        if (local || now.ActiveWeapon is not null)
        {
            if (_effect is not { } effect || Finished(effect, update.Tick))
            {
                // :7555-7557, :7576-7583 — a team never sent is `m_iTeamNum`'s default, 0: not `TF_TEAM_RED`, so the BLU glow.
                _effect = new CritBoostRun(
                    now.EntityIndex, local ? ViewModelEntity : now.ActiveWeapon ?? 0, now.Team ?? 0, update.Tick, OnViewModel: local);
            }
            else if (effect is { Released: not null, Rearmed: null })
            {
                _effect = effect with { Rearmed = update.Tick };
            }
        }

        // :7603-7611 — the CritPower loop, made where there is none and he holds a TF weapon. *Interpolated:*
        // `GetActiveTFWeapon` is taken as `m_hActiveWeapon`.
        if (_effect is not null && now.ActiveWeapon is not null)
        {
            _loop ??= update.Tick;
        }
    }

    /// <summary>`bShouldDisplayCritBoostEffect`, `tf_player_shared.cpp:7503-7520`: a disguise hides only another player's.</summary>
    private static bool Displays(ScenePlayer player, CritWeaponRules rules, bool local)
    {
        PlayerConditions conditions = player.Conditions;

        return (IsCritBoosted(player, rules.WeaponCrits) || conditions.Has(PlayerConditions.EnergyBuff) ||
                conditions.Has(PlayerConditions.SniperChargeRageBuff)) &&
               (player.ActiveWeapon is null || (rules.CanBeCritBoosted?.Invoke(player) ?? true)) &&
               !conditions.IsStealthed &&
               (local || !conditions.Has(PlayerConditions.Disguised));
    }

    /// <summary>
    /// A player after `BaseClass::Weapon_Switch( m_hSwitchTo )` set `m_hActiveWeapon` (`basecombatcharacter_shared.cpp:62`):
    /// the weapon, its class and its definition from among those he carries.
    /// </summary>
    private static ScenePlayer SwitchedTo(ScenePlayer player)
    {
        if (player.SwitchTo is not { } target)
        {
            return player;
        }

        foreach (SceneItem item in player.Items ?? [])
        {
            if (item.IsWeapon && item.EntityIndex == target)
            {
                return player with { ActiveWeapon = target, WeaponClass = item.ClassName, WeaponItem = item.DefinitionIndex };
            }
        }

        return player with { ActiveWeapon = target, WeaponClass = null, WeaponItem = null };
    }
}

/// <summary>What one frame's data did to a player's conditions, for <see cref="CritBoostGlow.DataChanged"/>.</summary>
/// <param name="Was">The conditions his client held before the frame's first packet.</param>
/// <param name="Landed">The conditions as the data left them.</param>
/// <param name="Now">The conditions after `InvisibilityThink`'s safety net.</param>
/// <param name="HolsterAnimTime">`m_flHolsterAnimTime` as received, 0 when unsent.</param>
/// <param name="ThinkTime">`gpGlobals->curtime` as his first packet of the frame was read, which `SharedThink` compares with.</param>
/// <param name="Tick">The frame's tick.</param>
/// <param name="Local">Whether he is the local player.</param>
/// <param name="LocalTeam">`GetLocalPlayerTeam()` (`cdll_util.cpp:167-175`), 0 for one never sent.</param>
internal readonly record struct CritBoostUpdate(
    PlayerConditions Was, PlayerConditions Landed, PlayerConditions Now, float HolsterAnimTime, float ThinkTime, int Tick, bool Local, int LocalTeam)
{
    /// <summary>Whether the safety net removed a cloak (`tf_player_shared.cpp:7979-7988`).</summary>
    public bool Uncloaked => Landed != Now;
}
