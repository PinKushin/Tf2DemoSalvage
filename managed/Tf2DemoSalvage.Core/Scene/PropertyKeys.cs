using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The key an entity's property is stored under — <c>Table.Prop</c>, or the element path. The one rule for it.</summary>
/// <remarks>
/// **Built once per class, not once per write** (D217 step 4, part 3): every entity kept its own copy of every key it held,
/// so strings were 254 MB of what rgl-pug's checkpoints kept of the entity table. The decoder builds each class's keys
/// with this and keeps them (<c>EntityDecoder.KeysFor</c>), scoped to itself, so one demo's keys go with its decoder.
/// </remarks>
internal static class PropertyKeys
{
    /// <summary>`CMannVsMachineStats` holds this table three times, for all waves, the last and this one (tf_mann_vs_machine_stats.cpp:74-76, B1235).</summary>
    internal const string WaveStatsTable = "DT_CMannVsMachineWaveStats";

    /// <summary>`m_ScoreData`'s table, which `m_RoundScoreData` is too (tf_player_shared.cpp:524-525, B1235): the plain name is `m_ScoreData`'s.</summary>
    internal const string ScoreTable = "DT_TFPlayerScoringDataExclusive";

    /// <summary>The key a decoded property is stored under.</summary>
    /// <param name="definition">The property's flattened definition.</param>
    /// <returns>The path for a property whose flat name stands for several: an element-scoped one, a wave's stats, the round's score; otherwise <c>Table.Prop</c>.</returns>
    public static string Of(in FlatProperty definition) =>
        ByPath(definition) && definition.Path.Length > 0
            ? definition.Path
            : $"{definition.OwnerTable}.{definition.Property.Name}";

    private static bool ByPath(in FlatProperty definition) =>
        definition.ElementScoped || definition.OwnerTable == WaveStatsTable
        || (definition.OwnerTable == ScoreTable && definition.Path.Contains("m_RoundScoreData.", System.StringComparison.Ordinal));
}
