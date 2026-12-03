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
///   the weapon held then. A seek met inside a run walks back to its true start for that weapon.
/// - **It never fades.** A display that ends calls `StopEmissionAndDestroyImmediately`, so a run is dropped the tick it
///   stops, and a seek replays one second: the `_glow` child's longest life.
///
/// *Not built:* the local player's glow, which goes on view model 0 in `RENDER_GROUP_VIEW_MODEL_TRANSLUCENT`; the
/// `Weapon_General.CritPower` loop; and `IsCritBoosted`'s weapon branches — `TF_COND_CRITBOOSTED_RAGE_BUFF` on a
/// primary-type weapon and `mult_crit_when_health_is_below_percent` (tf_player_shared.cpp:8075-8091).
/// </remarks>
public sealed class CritBoostEffects
{
    /// <summary>How far back a seek replays: one second, the longest life of the effect's particles.</summary>
    public const int WindowTicks = 66;

    /// <summary>`TF_TEAM_RED`.</summary>
    private const int Red = 2;

    /// <summary>`TF_COND_STEALTHED_BLINK`.</summary>
    private const int StealthedBlink = 9;

    /// <summary>`TF_COND_ENERGY_BUFF` and `TF_COND_SNIPERCHARGE_RAGE_BUFF`, shown beside `IsCritBoosted`.</summary>
    private const int EnergyBuff = 19, SniperChargeRageBuff = 46;

    /// <summary>The attribute class `CanBeCritBoosted` hooks.</summary>
    private const string NoCritBoost = "no_crit_boost";

    /// <summary>`IsCritBoosted`'s all-weapon conditions on the client, `tf_player_shared.cpp:8058-8069`.</summary>
    private static readonly int[] AllWeaponCrits = [11, 33, 34, 35, 37, 38, 39, 40, 56, 105];

    /// <summary>Each player's glow by team: a run per stretch the effect exists.</summary>
    private readonly TickRuns<(int Entity, int Team)> _runsOf = new(WindowTicks, 0);

    /// <summary>The weapon each running key's effect was created on, with the start it was found for.</summary>
    private readonly Dictionary<(int Entity, int Team), (int From, int Weapon)> _weapons = [];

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
    /// <returns>His team, or null when he shows none.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="canBeCritBoosted"/> is null.</exception>
    /// <remarks>
    /// The disguise-team colour at :7576-7580 is unreachable for anyone but the local player: a disguised non-local player
    /// is not displayed at all (:7517-7520).
    /// </remarks>
    public static int? ShownTeam(ScenePlayer player, int? localEntity, Func<ScenePlayer, bool> canBeCritBoosted)
    {
        ArgumentNullException.ThrowIfNull(canBeCritBoosted);

        PlayerConditions conditions = player.Conditions;

        if (player.EntityIndex == localEntity ||
            player.ActiveWeapon is null ||
            player.Team is not { } team ||
            !(IsCritBoosted(conditions) || conditions.Has(EnergyBuff) || conditions.Has(SniperChargeRageBuff)) ||
            !canBeCritBoosted(player) ||
            conditions.IsStealthed ||
            conditions.Has(PlayerConditions.Disguised) ||
            (player.IsEnemy && conditions.Has(StealthedBlink)))
        {
            return null;
        }

        return team;
    }

    /// <summary>`CTFPlayerShared::IsCritBoosted`'s all-weapon conditions on the client (`tf_player_shared.cpp:8058-8069`).</summary>
    /// <param name="conditions">The player's conditions.</param>
    /// <returns>Whether any of them is held.</returns>
    /// <remarks>*Not read:* the weapon branches at :8075-8091 (see the class remarks).</remarks>
    public static bool IsCritBoosted(PlayerConditions conditions) => Array.Exists(AllWeaponCrits, conditions.Has);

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
    /// <returns>The effects, valid until the next call.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<CritBoostRun> At(
        int tick,
        Func<int, IReadOnlyList<ScenePlayer>> playersAt,
        int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted)
    {
        ArgumentNullException.ThrowIfNull(playersAt);
        ArgumentNullException.ThrowIfNull(canBeCritBoosted);

        _runs.Clear();

        foreach (TickRun<(int Entity, int Team)> run in _runsOf.At(tick, (walked, showing) =>
        {
            foreach (ScenePlayer player in playersAt(walked))
            {
                if (ShownTeam(player, localEntity, canBeCritBoosted) is { } team)
                {
                    showing.Add((player.EntityIndex, team));
                }
            }
        }))
        {
            if (!_weapons.TryGetValue(run.Key, out (int From, int Weapon) known) || known.From != run.From)
            {
                known = (run.From, WeaponAtStart(run, playersAt, localEntity, canBeCritBoosted));
                _weapons[run.Key] = known;
            }

            _runs.Add(new CritBoostRun(run.Key.Entity, known.Weapon, run.Key.Team, run.From, null));
        }

        return _runs;
    }

    /// <summary>The active weapon on the tick a run truly began, walking back past a seek's window edge.</summary>
    private static int WeaponAtStart(
        TickRun<(int Entity, int Team)> run,
        Func<int, IReadOnlyList<ScenePlayer>> playersAt,
        int? localEntity,
        Func<ScenePlayer, bool> canBeCritBoosted)
    {
        int began = run.From;
        ScenePlayer? first = Of(playersAt(began), run.Key.Entity);

        // ponytail: a linear walk back, once per seek per run; bounded by the boost's own length, seconds at most.
        while (began > 0 &&
               Of(playersAt(began - 1), run.Key.Entity) is { } earlier &&
               ShownTeam(earlier, localEntity, canBeCritBoosted) == run.Key.Team)
        {
            began--;
            first = earlier;
        }

        return first?.ActiveWeapon ?? 0;
    }

    /// <summary>A player by entity among a tick's players, or null.</summary>
    private static ScenePlayer? Of(IReadOnlyList<ScenePlayer> players, int entity)
    {
        for (int index = 0; index < players.Count; index++)
        {
            if (players[index].EntityIndex == entity)
            {
                return players[index];
            }
        }

        return null;
    }
}
