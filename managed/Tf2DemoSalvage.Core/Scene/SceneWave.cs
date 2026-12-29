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

    /// <inheritdoc/>
    public bool Equals(SceneWave? other) =>
        other is not null && Count == other.Count && MaxCount == other.MaxCount && EnemyCount == other.EnemyCount && BetweenWaves == other.BetweenWaves &&
        EventPopfileType == other.EventPopfileType && Classes.SequenceEqual(other.Classes);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Count, MaxCount, EnemyCount, BetweenWaves);

    /// <summary>Reads the resource, handing the last answer back when nothing changed.</summary>
    /// <param name="resource">The objective resource; null for none.</param>
    /// <param name="last">The frame before's.</param>
    /// <returns>The wave; null with no resource.</returns>
    internal static SceneWave? Read(EntityState? resource, SceneWave? last)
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
            resource.Integer(Table + "m_nMvMEventPopfileType") ?? 0);

        return now.Equals(last) ? last : now;
    }
}
