using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One kind of robot of a wave, `m_iszMannVsMachineWaveClassNames` and what stands beside it.</summary>
/// <param name="Icon">Its icon's name: `leaderboard_class_` and this under `hud/`.</param>
/// <param name="Count">How many are still to be destroyed.</param>
/// <param name="Flags">`MVM_CLASS_FLAG_*` (tf_shareddefs.h:1943-1949).</param>
/// <param name="Active">Whether any is about.</param>
public readonly record struct SceneWaveClass(string Icon, int Count, int Flags, bool Active);

/// <summary>A `C_TFMvMBossProgressUser` whose health the HUD shows (c_tf_mvm_boss_progress_user.h): a tank, or a robot told to.</summary>
/// <param name="Entity">Its entity index.</param>
/// <param name="Icon">`GetBossProgressImageName()`, named as a <see cref="SceneWaveClass"/>'s.</param>
/// <param name="Progress">`GetBossStatusProgress()`: how much of its health is left, of 1.</param>
public readonly record struct SceneBoss(int Entity, string Icon, float Progress);

/// <summary>Three times of a wave, on the server's clock; 0 for none.</summary>
/// <param name="NextWave">`m_flMannVsMachineNextWaveTime`: when the next wave starts.</param>
/// <param name="BombBase">`m_flMvMBaseBombUpgradeTime`: since when the bomb's carrier grows.</param>
/// <param name="BombNext">`m_flMvMNextBombUpgradeTime`: when he will have.</param>
public readonly record struct SceneWaveTimes(float NextWave, float BombBase, float BombNext);

/// <summary>What a wave's credits came to, `CMannVsMachineWaveStats` (tf_mann_vs_machine_stats.h:90).</summary>
/// <param name="Dropped">`nCreditsDropped`.</param>
/// <param name="Acquired">`nCreditsAcquired`, without the bonus.</param>
/// <param name="Bonus">`nCreditsBonus`.</param>
public readonly record struct SceneWaveCredits(int Dropped, int Acquired, int Bonus);

/// <summary>`C_MannVsMachineStats` as sent (tf_mann_vs_machine_stats.cpp:72-93).</summary>
/// <param name="Wave">`m_iCurrentWaveIdx`, from 0.</param>
/// <param name="Current">`m_currentWaveStats`.</param>
/// <param name="Previous">`m_previousWaveStats`.</param>
/// <param name="Running">`m_runningTotalWaveStats`: every wave before those two.</param>
/// <param name="Respecs">`m_nRespecsAwardedInWave`.</param>
public readonly record struct SceneWaveStats(int Wave, SceneWaveCredits Current, SceneWaveCredits Previous, SceneWaveCredits Running, int Respecs)
{
    /// <summary>`GetWaveStats` (:1466): this wave's or the last's; of -1 all of them together, of any other nothing.</summary>
    /// <param name="wave">The wave, from 0.</param>
    /// <returns>Its credits.</returns>
    public SceneWaveCredits Of(int wave) =>
        wave switch
        {
            _ when wave == Wave => Current,
            >= 0 when wave == Wave - 1 => Previous,
            -1 => new SceneWaveCredits(
                Running.Dropped + Previous.Dropped + Current.Dropped, Running.Acquired + Previous.Acquired + Current.Acquired, Running.Bonus + Previous.Bonus + Current.Bonus),
            _ => default,
        };

    /// <summary>`GetAcquiredCreditsForRespec()`: `m_iCurrencyCollectedForRespec`.</summary>
    public int ForRespec { get; init; }

    /// <summary>`m_iCurrentWaveIdx`.</summary>
    /// <param name="stats">The `tf_mann_vs_machine_stats`.</param>
    /// <returns>The wave, from 0.</returns>
    internal static int CurrentOf(EntityState stats) => stats.Integer("DT_MannVsMachineStats.m_iCurrentWaveIdx") ?? 0;
}

/// <summary>What `C_TFObjectiveResource` holds of a Mann vs. Machine wave (c_tf_objective_resource.cpp:15-37), B1235.</summary>
/// <param name="Classes">`MVM_CLASS_TYPES_PER_WAVE_MAX_NEW` places, those with no icon empty.</param>
/// <param name="Count">`m_nMannVsMachineWaveCount`: which wave it is.</param>
/// <param name="MaxCount">`m_nMannVsMachineMaxWaveCount`: of how many.</param>
/// <param name="EnemyCount">`m_nMannVsMachineWaveEnemyCount`: how many robots the wave has, support left out.</param>
/// <param name="BetweenWaves">`m_bMannVsMachineBetweenWaves`.</param>
/// <param name="EventPopfileType">`m_nMvMEventPopfileType`; 1 is Halloween's.</param>
public sealed record SceneWave(IReadOnlyList<SceneWaveClass> Classes, int Count, int MaxCount, int EnemyCount, bool BetweenWaves, int EventPopfileType)
{
    /// <summary>`MVM_CLASS_FLAG_NORMAL`.</summary>
    public const int Normal = 1 << 0;

    /// <summary>`MVM_CLASS_FLAG_SUPPORT`.</summary>
    public const int Support = 1 << 1;

    /// <summary>`MVM_CLASS_FLAG_MISSION`.</summary>
    public const int Mission = 1 << 2;

    /// <summary>`MVM_CLASS_FLAG_MINIBOSS`.</summary>
    public const int MiniBoss = 1 << 3;

    /// <summary>`MVM_CLASS_FLAG_ALWAYSCRIT`.</summary>
    public const int AlwaysCrit = 1 << 4;

    /// <summary>`MVM_CLASS_FLAG_SUPPORT_LIMITED`.</summary>
    public const int SupportLimited = 1 << 5;

    /// <summary>`MVM_CLASS_TYPES_PER_WAVE_MAX`: how many each of the two sets of arrays has.</summary>
    private const int PerSet = 12;

    private const string Table = "DT_TFObjectiveResource.";

    private static readonly ElementKeys[] Counts = [new("m_nMannVsMachineWaveClassCounts", PerSet), new("m_nMannVsMachineWaveClassCounts2", PerSet)];
    private static readonly ElementKeys[] Flags = [new("m_nMannVsMachineWaveClassFlags", PerSet), new("m_nMannVsMachineWaveClassFlags2", PerSet)];
    private static readonly ElementKeys[] Active = [new("m_bMannVsMachineWaveClassActive", PerSet), new("m_bMannVsMachineWaveClassActive2", PerSet)];
    private static readonly string[] Names = [Table + "m_iszMannVsMachineWaveClassNames", Table + "m_iszMannVsMachineWaveClassNames2"];

    /// <summary>`GetMvMInWorldMoney()`: `m_nMvMWorldMoney`, the credits that lie on the ground.</summary>
    public int WorldMoney { get; init; }

    /// <summary>When its changes come.</summary>
    public SceneWaveTimes Times { get; init; }

    /// <summary>`m_nFlagCarrierUpgradeLevel`: how strong the bomb's carrier has grown, to 3; 4 is a giant's.</summary>
    public int BombLevel { get; init; }

    /// <summary>`C_MannVsMachineStats`; all 0 without it, as `MannVsMachineStats_Get…Credits` answer.</summary>
    public SceneWaveStats Stats { get; init; }

    /// <summary>What the recorder spent, which the client counts itself.</summary>
    public SceneWaveSpending Spending { get; init; }

    /// <summary>`GetMvMPopFileName()`: `m_iszMvMPopfileName`, the mission's file.</summary>
    public string PopFile { get; init; } = string.Empty;

    /// <summary>`ITFMvMBossProgressUserAutoList` without the dormant and those that name no image.</summary>
    public IReadOnlyList<SceneBoss> Bosses { get; init; } = [];

    /// <summary>Which of the recording's levels it is of (<see cref="MannVsMachineTally.Level"/>).</summary>
    public int Level { get; init; }

    /// <inheritdoc/>
    public bool Equals(SceneWave? other) =>
        other is not null && Count == other.Count && MaxCount == other.MaxCount && EnemyCount == other.EnemyCount && BetweenWaves == other.BetweenWaves &&
        EventPopfileType == other.EventPopfileType && WorldMoney == other.WorldMoney && Times == other.Times && BombLevel == other.BombLevel &&
        Stats == other.Stats && Spending == other.Spending && PopFile == other.PopFile && Level == other.Level && Bosses.SequenceEqual(other.Bosses) && Classes.SequenceEqual(other.Classes);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Count, MaxCount, EnemyCount, BetweenWaves);

    /// <summary>Reads the resource, handing the last answer back when nothing changed.</summary>
    /// <param name="resource">The objective resource; null for none.</param>
    /// <param name="last">The frame before's.</param>
    /// <param name="stats">The `tf_mann_vs_machine_stats`; null for none.</param>
    /// <param name="bosses">What <see cref="BossesOf"/> found; null for none.</param>
    /// <param name="tally">What the client counts itself, the spending among it; null for nothing.</param>
    /// <param name="account">The recorder's account; 0 for none.</param>
    /// <param name="present">Everyone's account; null for nobody's.</param>
    /// <returns>The wave; null with no resource.</returns>
    internal static SceneWave? Read(
        EntityState? resource, SceneWave? last, EntityState? stats = null, IReadOnlyList<SceneBoss>? bosses = null, MannVsMachineTally? tally = null, uint account = 0,
        IEnumerable<uint>? present = null)
    {
        if (resource is null)
        {
            return null;
        }

        SceneWaveClass[] classes = new SceneWaveClass[PerSet * 2];

        for (int at = 0; at < classes.Length; at++)
        {
            (int set, int place) = Math.DivRem(at, PerSet);
            classes[at] = new SceneWaveClass(
                resource.TextElement(Names[set], place) ?? string.Empty,
                resource.Integer(Counts[set][place]) ?? 0,
                resource.Integer(Flags[set][place]) ?? 0,
                resource.Integer(Active[set][place]) is > 0);
        }

        SceneWave now = new(
            classes,
            resource.Integer(Table + "m_nMannVsMachineWaveCount") ?? 0,
            resource.Integer(Table + "m_nMannVsMachineMaxWaveCount") ?? 0,
            resource.Integer(Table + "m_nMannVsMachineWaveEnemyCount") ?? 0,
            resource.Integer(Table + "m_bMannVsMachineBetweenWaves") is > 0,
            resource.Integer(Table + "m_nMvMEventPopfileType") ?? 0)
        {
            WorldMoney = resource.Integer(Table + "m_nMvMWorldMoney") ?? 0,
            Times = new SceneWaveTimes(
                resource.Number(Table + "m_flMannVsMachineNextWaveTime") ?? 0f,
                resource.Number(Table + "m_flMvMBaseBombUpgradeTime") ?? 0f,
                resource.Number(Table + "m_flMvMNextBombUpgradeTime") ?? 0f),
            BombLevel = resource.Integer(Table + "m_nFlagCarrierUpgradeLevel") ?? 0,
            Bosses = bosses ?? [],
            Stats = stats is null
                ? default
                : new SceneWaveStats(
                    SceneWaveStats.CurrentOf(stats),
                    Credits(stats, "m_currentWaveStats"), Credits(stats, "m_previousWaveStats"), Credits(stats, "m_runningTotalWaveStats"),
                    stats.Integer("DT_MannVsMachineStats.m_nRespecsAwardedInWave") ?? 0)
                {
                    ForRespec = stats.Integer("DT_MannVsMachineStats.m_iCurrencyCollectedForRespec") ?? 0,
                },
            Spending = stats is null || tally is null ? default : tally.Spending(account, SceneWaveStats.CurrentOf(stats), present),
            Level = tally?.Level ?? 0,
            PopFile = resource.Text(Table + "m_iszMvMPopfileName") ?? string.Empty,
        };

        return now.Equals(last) ? last : now;
    }

    /// <summary>Whose health the HUD shows, `CMvMBossStatusPanel::OnTick`'s own list (tf_hud_mann_vs_machine_status.cpp:300-313).</summary>
    /// <remarks>
    /// **Ours:** the players first, then the tanks as they came; the engine's list is in the order the client made them, so a player who joins while a
    /// tank rolls would stand after it.
    /// </remarks>
    /// <param name="entities">The frame's entities.</param>
    /// <param name="resource">`g_TF_PR`; null for none.</param>
    /// <param name="last">The frame before's.</param>
    /// <param name="isDormant">Whether an entity index is dormant this frame; null treats none as dormant.</param>
    /// <returns>Them, or null for none.</returns>
    internal static List<SceneBoss>? BossesOf(EntityStateTable entities, EntityState? resource, SceneWave? last, Func<int, bool>? isDormant)
    {
        List<SceneBoss>? bosses = null;

        foreach (EntityState player in entities.OfClass("CTFPlayer"))
        {
            // `C_TFPlayer::GetBossProgressImageName` and `GetBossStatusProgress` (c_tf_player.cpp:10754-10772).
            if (player.Integer("DT_TFPlayer.m_bUseBossHealthBar") is > 0 && isDormant?.Invoke(player.EntityIndex) is not true)
            {
                float most = resource is null ? 1 : resource.Integer(ClientReads.ResourceKey.MaxHealth[player.EntityIndex]) ?? 1;
                (bosses ??= []).Add(new SceneBoss(
                    player.EntityIndex, player.Text("DT_TFPlayerClassShared.m_iszClassIcon") ?? string.Empty, (player.Integer("DT_BasePlayer.m_iHealth") ?? 0) / most));
            }
        }

        List<SceneBoss>? tanks = null;

        // `C_TFTankBoss` is `"tank"`; another `C_TFBaseBoss` names nothing (c_tf_tank_boss.h, c_tf_base_boss.h).
        foreach (EntityState tank in entities.OfClass("CTFTankBoss"))
        {
            if (isDormant?.Invoke(tank.EntityIndex) is not true)
            {
                (tanks ??= []).Add(new SceneBoss(tank.EntityIndex, "tank", tank.Number("DT_TFBaseBoss.m_lastHealthPercentage") ?? 0f));
            }
        }

        if (tanks is not null)
        {
            (bosses ??= []).AddRange(tanks.OrderBy(tank => PlaceIn(last?.Bosses ?? [], tank.Entity)));
        }

        return bosses;
    }

    private static int PlaceIn(IReadOnlyList<SceneBoss> bosses, int entity)
    {
        for (int at = 0; at < bosses.Count; at++)
        {
            if (bosses[at].Entity == entity)
            {
                return at;
            }
        }

        return int.MaxValue;
    }

    private static SceneWaveCredits Credits(EntityState stats, string wave) => new(
        stats.Integer(wave + ".nCreditsDropped") ?? 0, stats.Integer(wave + ".nCreditsAcquired") ?? 0, stats.Integer(wave + ".nCreditsBonus") ?? 0);
}
