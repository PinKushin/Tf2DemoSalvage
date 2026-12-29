using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

using static Tf2DemoSalvage.Core.Tests.Scene.EntityWorld;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_TFObjectiveResource`'s Mann vs. Machine wave (c_tf_objective_resource.cpp:15-37, :166-233), B1235.</summary>
public sealed class SceneWaveReadTests
{
    private const string Table = "DT_TFObjectiveResource.";

    /// <summary>Its names come as one array and the rest by element; the thirteenth kind is the first of the second set.</summary>
    [Test]
    public void Read_AWave_IsWhatTheServerSaysOfIt()
    {
        EntityState resource = Resource();
        SceneWave wave = SceneWave.Read(resource, null).ShouldNotBeNull();

        (wave.Count, wave.MaxCount, wave.EnemyCount, wave.BetweenWaves, wave.EventPopfileType).ShouldBe((5, 8, 40, true, 1));
        wave.Classes.Count.ShouldBe(24);
        wave.Classes[1].ShouldBe(new SceneWaveClass("heavy_giant", 3, SceneWave.MiniBoss, true));
        wave.Classes[12].ShouldBe(new SceneWaveClass("spy", 2, SceneWave.Mission, true));
        wave.Classes.Count(static kind => kind.Icon.Length > 0).ShouldBe(2);
    }

    /// <summary>A frame that changes nothing hands the same object back.</summary>
    [Test]
    public void Read_TheSameAgain_IsTheLastAnswer()
    {
        SceneWave first = SceneWave.Read(Resource(), null).ShouldNotBeNull();

        SceneWave.Read(Resource(), first).ShouldBeSameAs(first);
        SceneWave.Read(null, first).ShouldBeNull();
    }

    private static EntityState Resource() => new EntityWorld().Add(
        "CTFObjectiveResource", 1, 1,
        Int(Table + "m_nMannVsMachineWaveCount", 5),
        Int(Table + "m_nMannVsMachineMaxWaveCount", 8),
        Int(Table + "m_nMannVsMachineWaveEnemyCount", 40),
        Int(Table + "m_bMannVsMachineBetweenWaves", 1),
        Int(Table + "m_nMvMEventPopfileType", 1),
        Texts(Table + "m_iszMannVsMachineWaveClassNames", string.Empty, "heavy_giant"),
        Int("m_nMannVsMachineWaveClassCounts.001", 3),
        Int("m_nMannVsMachineWaveClassFlags.001", SceneWave.MiniBoss),
        Int("m_bMannVsMachineWaveClassActive.001", 1),
        Texts(Table + "m_iszMannVsMachineWaveClassNames2", "spy"),
        Int("m_nMannVsMachineWaveClassCounts2.000", 2),
        Int("m_nMannVsMachineWaveClassFlags2.000", SceneWave.Mission),
        Int("m_bMannVsMachineWaveClassActive2.000", 1));

    private static (string Key, PropertyValue Value) Texts(string key, params string[] values) =>
        (key, PropertyValue.FromArray([.. values.Select(PropertyValue.FromString)]));
}
