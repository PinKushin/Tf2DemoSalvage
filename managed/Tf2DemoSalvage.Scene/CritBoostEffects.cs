using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One stretch of a player's crit-boost glow.</summary>
/// <param name="Entity">The player.</param>
/// <param name="Weapon">The weapon entity it was created on: his active weapon when it began, kept through a switch.</param>
/// <param name="Team">His team, which picks the colour.</param>
/// <param name="From">The tick the effect is stepped from: its first, or one second before a seek met it.</param>
/// <param name="Stop">
/// The tick a released effect ended — a refresh or the display ending, from which it only fades (`StopEmission()`,
/// `tf_player_shared.cpp:7533-7536`), or its finish — or null while it lasts: an owned effect's every end destroys it at once.
/// </param>
/// <param name="Made">The tick the effect was made, before <paramref name="From"/> when a seek met it already running.</param>
/// <param name="OnViewModel">
/// The local player's: on view model 0 (<paramref name="Weapon"/> is <see cref="ViewmodelScene.ArmsEntityIndex"/>), in
/// `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT` (`tf_player_shared.cpp:7555-7557`, `:7587-7593`).
/// </param>
/// <param name="Released">
/// The tick its weapon was deleted, or null: its property released it (`particle_property.cpp:69-74`), so emission stops
/// there and its points, which nothing moves any more, stay where the weapon last was.
/// </param>
/// <param name="Rearmed">
/// The tick an update restarted a released effect's emission (`StartEmission`, `tf_player_shared.cpp:7595-7598`), or null.
/// </param>
public readonly record struct CritBoostRun(
    int Entity, int Weapon, int Team, int From, int? Stop, int Made, bool OnViewModel = false, int? Released = null, int? Rearmed = null);

/// <summary>A player's `Weapon_General.CritPower` loop, `m_pCritBoostSoundLoop` (`tf_player_shared.cpp:7603-7611`).</summary>
/// <param name="Entity">The player, whose entity it plays from.</param>
/// <param name="Made">The tick it was made: one remade by a refresh is a new loop, started again.</param>
public readonly record struct CritPowerLoop(int Entity, int Made);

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
/// - **It does not fade, but for one case.** A display that ends calls `StopEmissionAndDestroyImmediately`, so a run is
///   dropped the tick it stops; only a weapon deleted under it releases it (`Glow.Released`): stopped, it is restarted by
///   the next update that displays, fades when a refresh or the display ending stops it, and if left alone finishes and is
///   made again by the next update. A seek steps the particles of a run met already going from one second back, the
///   `_glow` child's longest life.
///
/// The local player's glow goes on view model 0 (<see cref="CritBoostRun.OnViewModel"/>), and every player's
/// `Weapon_General.CritPower` loop lives with his effect (<see cref="Loops"/>).
/// </remarks>
public sealed class CritBoostEffects
{
    /// <summary>How far back a seek steps a running effect's particles: one second, their longest life.</summary>
    public const int WindowTicks = 66;

    /// <summary>`TF_TEAM_RED`.</summary>
    private const int Red = 2;

    /// <summary>The attribute class `CanBeCritBoosted` hooks.</summary>
    private const string NoCritBoost = "no_crit_boost";

    /// <summary>
    /// Each player's glow by team: a run per stretch the effect exists, an ended one reported a second on so a released one
    /// can fade.
    /// </summary>
    private TickRuns<(int Entity, Glow Effect)> _runsOf = new(WindowTicks, WindowTicks);

    /// <summary>What <see cref="At"/> hands back, reused.</summary>
    private readonly List<CritBoostRun> _runs = [];

    /// <summary><see cref="Gather"/>, made once rather than each frame.</summary>
    private readonly Action<int, ISet<(int Entity, Glow Effect)>> _gather;

    /// <summary>Makes an empty set of effects.</summary>
    public CritBoostEffects() => _gather = Gather;

    /// <summary>Drops every player's remembered effect and run, so the next tick replays afresh.</summary>
    private void Forget()
    {
        _changes.Clear();
        _now.Clear();
        _seen.Clear();
        _chargeCrits.Clear();
        _localTeam = null;
        _deletes.Clear();
        _weaponDeletes.Clear();
        _replayedTo = null;
        _lastPacket = null;
        _runsOf = new(WindowTicks, WindowTicks);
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
    /// <param name="packetAt">
    /// The tick of the packet <paramref name="playersAt"/> answers from at a tick, the same until the next packet; null
    /// takes every tick as a packet.
    /// </param>
    /// <returns>The effects, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// Another <paramref name="playersAt"/>, <paramref name="localEntity"/>, <paramref name="firstTick"/> or
    /// <paramref name="weaponCrits"/> forgets everything replayed: the last is made anew when the weapon scripts or the item
    /// schema arrive, and an effect decided before then was decided without them. <paramref name="curtimeAt"/>,
    /// <paramref name="deletedAfter"/>, <paramref name="packetAt"/> and <paramref name="canBeCritBoosted"/> belong to the
    /// timeline and the schema those name, and are not compared.
    /// </remarks>
    public IReadOnlyList<CritBoostRun> At(
        int tick,
        Func<int, IReadOnlyList<ScenePlayer>> playersAt,
        int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits = null,
        int firstTick = 0,
        Func<int, float>? curtimeAt = null,
        Func<int, int, int?>? deletedAfter = null,
        Func<int, int?>? packetAt = null)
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

        ReplayTo(tick, playersAt, canBeCritBoosted, weaponCrits, curtimeAt, deletedAfter, packetAt);

        foreach (TickRun<(int Entity, Glow Effect)> run in _runsOf.At(tick, _gather))
        {
            (int entity, Glow glow) = run.Key;

            // Its state then: now, or on its last tick. A run that ended was destroyed at once
            // (`StopEmissionAndDestroyImmediately`, :7530), unless its weapon's deletion had released it: with no owner
            // the destroy only stops it (:7533-7536), and it fades on its last points. One that finished is deleted.
            Glow? last = run.Stop is { } stop ? LastOf(entity, glow.Made, stop) : EffectAt(entity, tick);

            if (last is not { Released: not null, Deleted: false } && run.Stop is not null)
            {
                continue;
            }

            _runs.Add(new CritBoostRun(
                entity, glow.Weapon, glow.Team, run.From, run.Stop, glow.Made, glow.OnViewModel, last?.Released, last?.Rearmed));
        }

        return _runs;
    }

    /// <summary>Every player's `Weapon_General.CritPower` loop at a tick <see cref="At"/> has replayed to.</summary>
    /// <param name="tick">The tick, at or before the last one <see cref="At"/> was asked for.</param>
    /// <returns>The loops, valid until the next call.</returns>
    /// <remarks>
    /// A loop lasts until a refresh or the display ending destroys it (`tf_player_shared.cpp:7524-7548`): a weapon's deletion
    /// stops the particles, and a released effect that finishes is deleted, but neither touches the loop.
    /// </remarks>
    public IReadOnlyList<CritPowerLoop> Loops(int tick)
    {
        _loops.Clear();

        foreach (int entity in _changes.Keys)
        {
            if (EffectAt(entity, tick) is { Loop: { } made })
            {
                _loops.Add(new CritPowerLoop(entity, made));
            }
        }

        return _loops;
    }

    /// <summary>Every demo charge's crit added or removed, in tick order, up to the last tick <see cref="At"/> replayed to.</summary>
    public IReadOnlyList<ChargeCritEdge> ChargeCrits => _chargeCrits;

    /// <inheritdoc cref="ChargeCrits"/>
    private readonly List<ChargeCritEdge> _chargeCrits = [];

    /// <summary>Where a player's record has him.</summary>
    private static (float X, float Y, float Z) Where(ScenePlayer player) => (player.X, player.Y, player.Z);

    /// <summary>What <see cref="Loops"/> hands back, reused.</summary>
    private readonly List<CritPowerLoop> _loops = [];

    /// <summary>The effects that draw at a replayed tick.</summary>
    /// <remarks>
    /// Every effect the log holds, a dormant player's included: the engine keeps it through dormancy, emission stopped
    /// (`particle_property.cpp:465-475`), so his run and its age carry on and the draw offers it undrawn and dormant. A
    /// deleted player's ended in the log at his deletion. One whose weapon was deleted is the same effect, released, until a
    /// refresh or the display ending stops it or it finishes.
    /// </remarks>
    private void Gather(int walked, ISet<(int Entity, Glow Effect)> showing)
    {
        foreach (int entity in _changes.Keys)
        {
            // Without its loop or its release: a loop made later, the local player's, and a weapon deleted under it do not
            // make the effect a new run.
            if (EffectAt(entity, walked) is { Deleted: false } glow)
            {
                showing.Add((entity, glow with { Loop = null, Released = null, Rearmed = null }));
            }
        }
    }

    /// <summary>A player's effect: the team colour it was created in and the weapon it was created on.</summary>
    /// <remarks>
    /// And the tick it was made, which is what makes it this effect: one remade by a refresh or for a new player in the
    /// slot is a new effect whose particles start afresh, even on the same weapon in the same colour.
    /// <c>Loop</c> is the tick its player's `Weapon_General.CritPower` loop was made, or null for none (<see cref="Loops"/>).
    /// <c>Released</c> is the tick its weapon was deleted while its player lives: the weapon's property stops it
    /// (`particle_property.cpp:69-74`, :259-279), but `m_pCritBoostEffect` still names it, so an update that displays
    /// restarts its emission (:7595-7598, <c>Rearmed</c>) and a refresh or a display ending only stops it (:7533-7536),
    /// its owner reading null (`particles_new.h:152`). <c>Deleted</c> is a released effect that finished while stopped:
    /// the manager deleted it and the `CUtlReference` nulled (`particlemgr.cpp:1582-1585`, `particles_new.h:334`), so only
    /// the loop is left and the next update that displays makes a new effect (:7572-7584).
    /// </remarks>
    private readonly record struct Glow(
        int Team, int Weapon, int Made, bool OnViewModel = false, int? Loop = null, int? Released = null, int? Rearmed = null, bool Deleted = false);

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
    /// Each player as last recorded, up to <see cref="_replayedTo"/>, and the client's own `m_flHolsterAnimTime` and
    /// condition bits after it.
    /// </summary>
    private readonly Dictionary<int, (ScenePlayer Player, float Holster, PlayerConditions Conditions)> _seen = [];

    /// <summary>The tick each player seen with an effect is next deleted, or <see cref="int.MaxValue"/> for never.</summary>
    private readonly Dictionary<int, int> _deletes = [];

    /// <summary>
    /// For each player whose effect draws, the weapon it is on and the tick that weapon is next deleted, or
    /// <see cref="int.MaxValue"/> for never.
    /// </summary>
    private readonly Dictionary<int, (int Weapon, int Tick)> _weaponDeletes = [];

    /// <summary>`TF_TEAM_SPECTATOR`: a SourceTV recording's local player's team (`GetLocalPlayerTeam`).</summary>
    private const int SpectatorTeam = 1;

    /// <summary>`TF_CLASS_SPY`.</summary>
    private const int Spy = 8;

    /// <summary>The condition list's bit in the first condition word as decoded (B902).</summary>
    private const int ListBit = 1 << PlayerConditions.CritBoosted;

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

    /// <summary>The tick of the last walked packet, or null before any.</summary>
    private int? _lastPacket;

    /// <summary>The weapon branches the log was replayed with.</summary>
    private Func<ScenePlayer, bool>? _weaponCrits;

    /// <summary>Replays every player's effect forward to a tick, from where the recording's players begin.</summary>
    /// <remarks>
    /// ponytail: the first seek deep into a recording walks every tick of every player once; incremental after.
    /// </remarks>
    private void ReplayTo(
        int tick, Func<int, IReadOnlyList<ScenePlayer>> playersAt, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, Func<int, float>? curtimeAt, Func<int, int, int?>? deletedAfter,
        Func<int, int?>? packetAt)
    {
        // From the recording's first tick, where every player arrives with no effect to keep.
        int replayedTo = _replayedTo ?? _firstTick - 1;

        if (tick <= replayedTo)
        {
            return;
        }

        for (int walked = replayedTo + 1; walked <= tick; walked++)
        {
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
                // `RemoveAllCond` removes the charge with the rest (B906).
                if (_seen.TryGetValue(entity, out (ScenePlayer Player, float Holster, PlayerConditions Conditions) gone) &&
                    gone.Conditions.Has(PlayerConditions.CritBoostedDemoCharge))
                {
                    _chargeCrits.Add(new ChargeCritEdge(walked, entity, Added: false, Where(gone.Player)));
                }

                _deletes.Remove(entity);
                _weaponDeletes.Remove(entity);
                _seen.Remove(entity);
                Record(entity, walked, null);
            }

            // A weapon deleted while its player lives stops its particles and keeps the effect (`Glow.Released`).
            _deleted.Clear();

            foreach ((int entity, (int _, int at)) in _weaponDeletes)
            {
                if (at <= walked)
                {
                    _deleted.Add(entity);
                }
            }

            foreach (int entity in _deleted)
            {
                if (_now.GetValueOrDefault(entity) is { } glow && glow.Weapon == _weaponDeletes[entity].Weapon)
                {
                    Record(entity, walked, glow with { Released = walked });
                }

                _weaponDeletes.Remove(entity);
            }

            // A released effect still stopped finishes and is deleted, its reference nulling; the loop is not its own.
            // *Interpolated:* when its last particle dies is the particles' question, which nothing here simulates — one
            // second after the stop, the `_glow` child's longest life, bounds it.
            _deleted.Clear();

            foreach ((int entity, Glow? effect) in _now)
            {
                if (effect is { Released: { } stopped, Rearmed: null, Deleted: false } && stopped + WindowTicks <= walked)
                {
                    _deleted.Add(entity);
                }
            }

            foreach (int entity in _deleted)
            {
                Glow finished = _now[entity]!.Value;
                Record(entity, walked, finished with { Deleted = true });
            }

            // Everything below runs on a packet: `PlayersAt` answers the last frame at or before a tick, so a tick with
            // no packet answers the same one and nothing thinks or lands (`tf_player_shared.cpp:1425-1430`).
            int packet = packetAt is null ? walked : packetAt(walked) ?? int.MinValue;

            if (packet == _lastPacket)
            {
                continue;
            }

            _lastPacket = packet;
            IReadOnlyList<ScenePlayer> frame = playersAt(walked);
            float? curtime = curtimeAt?.Invoke(walked);
            int localTeam = LocalTeam(frame);

            foreach (ScenePlayer player in frame)
            {
                Land(player, walked, curtime, localTeam, canBeCritBoosted, weaponCrits, deletedAfter);
            }
        }

        _replayedTo = tick;
    }

    /// <summary>
    /// `GetLocalPlayerTeam()` (`cdll_util.cpp:167-175`): the local player's team, which on a SourceTV recording is the
    /// SourceTV client's own spectator. A local player whose team was never sent is on `m_iTeamNum`'s default, 0.
    /// </summary>
    /// <remarks>
    /// The engine's `TEAM_UNASSIGNED` (0) is for no local player at all, which playback never has: a recorder missing from
    /// a frame is still held by the client with the team he last had, or `m_iTeamNum`'s default, 0, before any. A SourceTV
    /// recording names no local entity here, and its local player is the spectator, team 1.
    /// </remarks>
    private int LocalTeam(IReadOnlyList<ScenePlayer> frame)
    {
        if (_localEntity is null)
        {
            return SpectatorTeam;
        }

        for (int index = 0; index < frame.Count; index++)
        {
            if (frame[index].EntityIndex == _localEntity)
            {
                _localTeam = frame[index].Team ?? 0;

                break;
            }
        }

        return _localTeam ?? 0;
    }

    /// <summary>The team the local player last had in a frame, or null before one.</summary>
    private int? _localTeam;

    /// <summary>One packet for one player other than the local one: the think before its data, then the data.</summary>
    private void Land(
        ScenePlayer player, int walked, float? curtime, int localTeam, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, Func<int, int, int?>? deletedAfter)
    {
        int entity = player.EntityIndex;
        bool local = entity == _localEntity;

        // The same C_TFPlayer seen last, across any dormancy: the effect is kept through it, and the conditions are diffed
        // against those it last had (`SyncConditions`, `tf_player_shared.cpp:1417-1421`).
        bool same = _seen.TryGetValue(entity, out (ScenePlayer Player, float Holster, PlayerConditions Conditions) seen) &&
            seen.Player.SerialNumber == player.SerialNumber;
        ScenePlayer? earlier = same ? seen.Player with { Conditions = seen.Conditions } : null;
        float holster = same ? seen.Holster : 0f;

        // A player with no earlier record, or a new one in his slot, arrives with no effect.
        Glow? held = earlier is null ? null : _now.GetValueOrDefault(entity);

        // The client's condition bits: the server's, except where the think removed one the server has not changed since.
        PlayerConditions conditions = earlier?.Conditions ?? default;

        // `OnPreDataChanged` → `SharedThink`, before this packet's data lands (`tf_player_shared.cpp:1413-1430`), and only on
        // a packet: a dormant player receives none and does not think, so a switch that came due while he was away completes
        // on his return. The old conditions the data is diffed against are taken first (:1417-1421).
        if (earlier is { } before)
        {
            // `ConditionThink` (:3170): `CTFCondition_CritBoost::OnThink` updates while TF_COND_CRITBOOSTED holds, an effect
            // is set, and its owner is not `pWeapon` (`tf_condition.cpp:370-393`), all as held. `pWeapon` is the view model
            // for the local player — his effect's owner, so his think never updates — and the active weapon for another. A
            // released effect's owner is null (`particles_new.h:152`): a new weapon held updates it, as indices differ; one
            // still naming the deleted index reads null and does not, as indices match. Holding none, TF2 does not update
            // where indices differ, but an update then keeps the effect and restarts nothing: TF_COND_CRITBOOSTED with no
            // weapon displays (:7503-7511), `pWeapon` is null (:7572), and a cloak or a disguise was its own event first.
            int? owner = local ? ViewmodelScene.ArmsEntityIndex : before.ActiveWeapon;

            if (held is { Deleted: false } effect && before.Conditions.Has(PlayerConditions.CritBoosted) && owner != effect.Weapon)
            {
                held = Update(held, before, false, localTeam, canBeCritBoosted, weaponCrits, walked, local);
            }

            // `InvisibilityThink` (:3096, :7979-7988) finds nothing here: the same check after the last packet's data
            // (:1497, below) cleared the bit, on the same class, and nothing between changes either.

            // A delayed switch due by curtime completes on the client's own copy of the time: `Weapon_Switch` clears it,
            // switches to `m_hSwitchTo` and updates the effect (:11819-11836, :11891). A ghost cannot switch: it returns
            // before clearing the time or updating (:11792-11796), and the think retries. A null target leaves the active
            // weapon (`basecombatcharacter_shared.cpp:40-41`). *Interpolated:* `Weapon_CanSwitchTo` and `Holster`
            // refusing (:51-60) are not modelled.
            if (holster > 0f && curtime >= holster && !conditions.Has(PlayerConditions.HalloweenGhostMode))
            {
                holster = 0f;
                ScenePlayer switched = SwitchedTo(before with { Conditions = conditions });
                held = Update(held, switched, false, localTeam, canBeCritBoosted, weaponCrits, walked, local);
            }
        }

        // The data lands. The client's copy of a value takes the server's only when the server sent a new one, so one time
        // completes once, and a condition word the think cleared stays cleared until the server changes it. The same time
        // is the same bits, as sent.
        if (earlier is not { HolsterAnimTime: { } sent } ||
            BitConverter.SingleToInt32Bits(sent) != BitConverter.SingleToInt32Bits(player.HolsterAnimTime ?? 0f))
        {
            holster = player.HolsterAnimTime ?? 0f;
        }

        bool charged = conditions.Has(PlayerConditions.CritBoostedDemoCharge);

        // A new player in a slot whose last one's deletion was never reached: that one's `RemoveAllCond` came first.
        if (!same && _seen.TryGetValue(entity, out (ScenePlayer Player, float Holster, PlayerConditions Conditions) replaced) &&
            replaced.Conditions.Has(PlayerConditions.CritBoostedDemoCharge))
        {
            _chargeCrits.Add(new ChargeCritEdge(walked, entity, Added: false, Where(replaced.Player)));
        }

        conditions = same ? Received(conditions, player.Conditions, seen.Player.Conditions) : player.Conditions;
        ScenePlayer now = player with { Conditions = conditions };

        // `OnConditionAdded`/`OnConditionRemoved` for 35 (:1618, :1908), as the data lands (B906).
        if (conditions.Has(PlayerConditions.CritBoostedDemoCharge) != charged)
        {
            _chargeCrits.Add(new ChargeCritEdge(walked, entity, Added: !charged, Where(player)));
        }
        Glow? next = Step(held, now, earlier, localTeam, canBeCritBoosted, weaponCrits, walked, local);

        // `InvisibilityThink` again after the data (:1497).
        (next, conditions) = Uncloak(next, now, localTeam, canBeCritBoosted, weaponCrits, walked, local);
        _seen[entity] = (player, holster, conditions);
        Record(entity, walked, next);

        // A charging player's deletion removes the charge (B906), whether or not he holds an effect.
        if ((next is not null || conditions.Has(PlayerConditions.CritBoostedDemoCharge)) && !_deletes.ContainsKey(entity))
        {
            _deletes[entity] = deletedAfter?.Invoke(entity, walked) ?? int.MaxValue;
        }

        // The view model is not deleted under the local player's glow.
        if (next is { Released: null, OnViewModel: false } glow &&
            (!_weaponDeletes.TryGetValue(entity, out (int Weapon, int Tick) weapon) || weapon.Weapon != glow.Weapon))
        {
            _weaponDeletes[entity] = (glow.Weapon, deletedAfter?.Invoke(glow.Weapon, walked) ?? int.MaxValue);
        }
    }

    /// <summary>
    /// `InvisibilityThink`'s safety net (`tf_player_shared.cpp:7979-7988`): a player not a spy who is stealthed has it
    /// removed by the client, and `OnRemoveStealthed` forces a refresh (:1950-1952, :7073).
    /// </summary>
    private static (Glow? Held, PlayerConditions Conditions) Uncloak(
        Glow? held, ScenePlayer player, int localTeam, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, int tick, bool local)
    {
        PlayerConditions conditions = player.Conditions;

        // A class not yet known (the resource's, `DemoTimeline`) is not taken for anything but a spy.
        if (player.PlayerClass is null or Spy || !conditions.Has(PlayerConditions.Stealthed))
        {
            return (held, conditions);
        }

        // TF_COND_STEALTHED is bit 4 of `m_nPlayerCond`.
        conditions = conditions with { Cond = conditions.Cond & ~(1 << PlayerConditions.Stealthed) };

        return (Update(held, player with { Conditions = conditions }, true, localTeam, canBeCritBoosted, weaponCrits, tick, local), conditions);
    }

    /// <summary>
    /// The client's condition bits after a packet: each networked word (`m_nPlayerCond`, `…Ex` to `…Ex4`) takes the
    /// server's value where the server changed it since the last one received, and keeps the client's own otherwise.
    /// </summary>
    /// <remarks>
    /// The first word as decoded also carries the condition list's TF_COND_CRITBOOSTED (B902), which `AddCond` never
    /// sets in `m_nPlayerCond` (`tf_player_shared.cpp:1135-1139`): that bit is the list's, always the server's, and a change
    /// to it alone is not a new `m_nPlayerCond`. *Interpolated:* a PVS re-entry, which writes a word that differs from the
    /// baseline whether or not it changed, is taken as an ordinary packet.
    /// </remarks>
    private static PlayerConditions Received(PlayerConditions client, PlayerConditions sent, PlayerConditions last) =>
        new(
            ((((sent.Cond ^ last.Cond) & ~ListBit) != 0 ? sent.Cond : client.Cond) & ~ListBit) | (sent.Cond & ListBit),
            sent.Ex != last.Ex ? sent.Ex : client.Ex,
            sent.Ex2 != last.Ex2 ? sent.Ex2 : client.Ex2,
            sent.Ex3 != last.Ex3 ? sent.Ex3 : client.Ex3,
            sent.Ex4 != last.Ex4 ? sent.Ex4 : client.Ex4);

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

    /// <summary>The last state of the effect made at <paramref name="made"/> at or before a tick its run stopped on.</summary>
    /// <remarks>
    /// Any change on that tick, not only its last: a deletion followed on the same tick by a destroy (a resupply's
    /// conditions in the same packet) is released, since an update on an ownerless effect only stops its emission
    /// (`tf_player_shared.cpp:7533-7536`).
    /// </remarks>
    private Glow? LastOf(int entity, int made, int stop)
    {
        List<(int Tick, Glow? Effect)> changes = _changes[entity];

        for (int at = changes.Count - 1; at >= 0; at--)
        {
            (int tick, Glow? effect) = changes[at];

            if (tick <= stop && effect is { } glow && glow.Made == made)
            {
                return glow;
            }

            if (tick < stop)
            {
                return null;
            }
        }

        return null;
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
        Glow? held, ScenePlayer now, ScenePlayer? earlier, int localTeam, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, int tick, bool local)
    {
        (bool update, bool refresh) = Events(now, earlier ?? now with { Conditions = default });

        return update ? Update(held, now, refresh, localTeam, canBeCritBoosted, weaponCrits, tick, local) : held;
    }

    /// <summary>`UpdateCritBoostEffect` (`tf_player_shared.cpp:7501-7613`).</summary>
    private static Glow? Update(
        Glow? held, ScenePlayer now, bool refresh, int localTeam, Func<ScenePlayer, bool> canBeCritBoosted,
        Func<ScenePlayer, bool>? weaponCrits, int tick, bool local)
    {
        bool display = Displays(now, canBeCritBoosted, weaponCrits, local);

        // :7524-7548 — a refresh, or nothing to display, destroys it, or only stops it when released, and the loop.
        if (refresh || !display)
        {
            held = null;
        }

        PlayerConditions conditions = now.Conditions;

        // :7562-7566 — one not on the local player's team (`GetTeamNumber() != GetLocalPlayerTeam()`, not `IsEnemyPlayer`,
        // so every player on a SourceTV recording) cloaked, blinking or disguised returns before making one, keeping any
        // that exists.
        if (!display ||
            (!local && (now.Team ?? 0) != localTeam &&
             (conditions.IsStealthed || conditions.Has(PlayerConditions.StealthedBlink) || conditions.Has(PlayerConditions.Disguised))))
        {
            return held;
        }

        // :7555-7557 — the local player's is on view model 0, his own team's colour (the disguise-team branch, :7576, is for
        // another player). *Interpolated:* his view model is taken to exist, as it does from his spawn.
        // :7572-7598 — one that exists only restarts emission, a released one's on its last points; one deleted is made
        // again, keeping the loop; neither without a weapon.
        Glow? glow = Restart(held, now, tick, local);

        // :7603-7611 — the CritPower loop, made where there is none and he holds a TF weapon, whether or not an effect was.
        // Never without an effect: both are made under one display and destroyed together (:7524-7548), and another
        // player's effect is made on that same weapon. *Interpolated:* `GetActiveTFWeapon` is taken as `m_hActiveWeapon`.
        return glow is { Loop: null } loopless && now.ActiveWeapon is not null ? loopless with { Loop = tick } : glow;
    }

    /// <summary>`if ( pWeapon )` (:7572-7598): the effect `StartEmission`'d where one exists, else made.</summary>
    private static Glow? Restart(Glow? held, ScenePlayer now, int tick, bool local)
    {
        if (!local && now.ActiveWeapon is null)
        {
            return held;
        }

        if (held is not { } effect)
        {
            return Create(now, tick, local);
        }

        if (effect.Deleted)
        {
            Glow? made = Create(now, tick, local);

            return made is { } fresh ? fresh with { Loop = effect.Loop } : held;
        }

        return effect is { Released: not null, Rearmed: null } ? effect with { Rearmed = tick } : held;
    }

    /// <summary>The effect `Create` makes where none exists: on view model 0 for the local player, else the active weapon.</summary>
    private static Glow? Create(ScenePlayer now, int tick, bool local)
    {
        // A team never sent is `m_iTeamNum`'s default, 0: not `TF_TEAM_RED`, so the BLU glow (:7583).
        int team = now.Team ?? 0;

        if (local)
        {
            return new Glow(team, ViewmodelScene.ArmsEntityIndex, tick, OnViewModel: true);
        }

        return now.ActiveWeapon is { } weapon ? new Glow(team, weapon, tick) : null;
    }

    /// <summary>
    /// `bShouldDisplayCritBoostEffect`'s conditions alone (`tf_player_shared.cpp:7503-7506`), without the weapon, cloak and
    /// disguise tests.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="weaponCrits">`IsCritBoosted`'s active-weapon branches, or null.</param>
    /// <returns>Whether he is crit-boosted, energy-buffed or sniper-rage-buffed.</returns>
    private static bool MayGlow(ScenePlayer player, Func<ScenePlayer, bool>? weaponCrits) =>
        IsCritBoosted(player, weaponCrits) ||
        player.Conditions.Has(PlayerConditions.EnergyBuff) ||
        player.Conditions.Has(PlayerConditions.SniperChargeRageBuff);

    /// <summary>`bShouldDisplayCritBoostEffect`, `tf_player_shared.cpp:7503-7520`: a disguise hides only another player's.</summary>
    private static bool Displays(
        ScenePlayer player, Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits, bool local)
    {
        PlayerConditions conditions = player.Conditions;

        return MayGlow(player, weaponCrits) &&
               (player.ActiveWeapon is null || canBeCritBoosted(player)) &&
               !conditions.IsStealthed &&
               (local || !conditions.Has(PlayerConditions.Disguised));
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
