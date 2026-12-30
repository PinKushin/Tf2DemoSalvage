using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The rule for an entity property's storage key (B234, D217 step 4 part 3).</summary>
public sealed class PropertyKeysTests
{
    private static FlatProperty Definition(string table, string name, string path = "", bool elementScoped = false) =>
        new(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null, path, elementScoped);

    /// <remarks>**`Table.Prop`, or the path for an element-scoped property**, whose flat name collides by construction.</remarks>
    [Test]
    public void Of_FlatAndElementScoped_AreTableDotPropAndThePath()
    {
        (PropertyKeys.Of(Definition("DT_KeysTest", "m_iHealth")),
                PropertyKeys.Of(Definition("DT_KeysTest", "m_iRawValue32", "a.m_Attributes.001.m_iRawValue32", elementScoped: true)),
                PropertyKeys.Of(Definition("DT_KeysTest", "m_iRawValue32", "", elementScoped: true)))
            .ShouldBe(("DT_KeysTest.m_iHealth", "a.m_Attributes.001.m_iRawValue32", "DT_KeysTest.m_iRawValue32"));
    }

    /// <remarks>`m_ScoreData` and `m_RoundScoreData` are one table twice (tf_player_shared.cpp:524-525), B1235: the round's, sent last, stood in the other's place.</remarks>
    [TestCase("m_Shared.tfsharedlocaldata.m_ScoreData.m_iCaptures", "DT_TFPlayerScoringDataExclusive.m_iCaptures")]
    [TestCase("m_Shared.tfsharedlocaldata.m_RoundScoreData.m_iCaptures", "m_Shared.tfsharedlocaldata.m_RoundScoreData.m_iCaptures")]
    public void Of_ThePlayersScore_IsApartFromTheRounds(string path, string key) =>
        PropertyKeys.Of(Definition("DT_TFPlayerScoringDataExclusive", "m_iCaptures", path)).ShouldBe(key);

    /// <remarks>`CMannVsMachineStats` holds one table for all waves, the last and this one (tf_mann_vs_machine_stats.cpp:75-77), B1235.</remarks>
    [Test]
    public void Of_AWavesStats_NamesWhichOfTheThree() =>
        PropertyKeys.Of(Definition("DT_CMannVsMachineWaveStats", "nCreditsDropped", "m_previousWaveStats.nCreditsDropped")).ShouldBe("m_previousWaveStats.nCreditsDropped");
}
