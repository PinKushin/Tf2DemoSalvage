using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CTFTeam` (`DT_TFTeam`/`DT_Team`, `team.cpp:40-44`), decoded per frame.</summary>
public sealed class SceneTeamTests
{
    [Test]
    public void TeamsAt_RedAndBlue_ReadsScoreAndRoundsWon()
    {
        System.Collections.Generic.IReadOnlyList<SceneTeam> teams =
            PlayedDemo.Build(SyntheticPlayer.DemoWithTeams(redScore: 3, blueScore: 5, redRoundsWon: 1, blueRoundsWon: 2))
                .TeamsAt(100);

        teams.ShouldContain(new SceneTeam(2) { Score = 3, RoundsWon = 1, Name = "Red" });
        teams.ShouldContain(new SceneTeam(3) { Score = 5, RoundsWon = 2, Name = "Blue" });
    }

    [Test]
    public void TeamsAt_PlayerArraySent_ReadsEntityIndices()
    {
        System.Collections.Generic.IReadOnlyList<SceneTeam> teams =
            PlayedDemo.Build(SyntheticPlayer.DemoWithTeams(
                redScore: 0,
                blueScore: 0,
                redPlayers: [4, 7],
                bluePlayers: [2]))
                .TeamsAt(100);

        teams.ShouldContain(new SceneTeam(2) { Score = 0, Name = "Red", Players = [4, 7] });
        teams.ShouldContain(new SceneTeam(3) { Score = 0, Name = "Blue", Players = [2] });
    }

    /// <summary>What the panel at a round's end asks of a stopwatch (B1309): who attacks (tf_team.cpp:46), whose timer and whether it is won.</summary>
    [Test]
    public void ReadFrame_AStopwatchsRound_HasItsRolesAndItsTimer()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 5, 1, "CTFTeam", ("DT_Team", "m_iTeamNum", 3), ("DT_TFTeam", "m_iRole", 2), ("DT_TFTeam", "m_hLeader", (5 << 11) | 4));
        Put(table, 6, 2, "CTFGameRulesProxy", ("DT_TFGameRules", "m_bStopWatchWinner", 1), ("DT_TFGameRules", "m_nStopWatchState", 2));
        Put(table, 7, 3, "CTFObjectiveResource", ("DT_BaseTeamObjectiveResource", "m_iStopWatchTimer", 70));
        Put(table, 8, 4, "CMonsterResource", ("DT_MonsterResource", "m_iBossHealthPercentageByte", 51), ("DT_MonsterResource", "m_iBossState", 1));

        HostFrame frame = ClientReads.ReadFrame(1, table, null, null, static _ => false, static _ => null, new NameTable(), 0f, new MannVsMachineTally(), 0);
        SceneTeam team = frame.Teams.ShouldNotBeNull().ShouldHaveSingleItem();
        (team.Role, team.Leader).ShouldBe((2, 4));
        new SceneTeam(3) { Leader = 4 }.ShouldNotBe(new SceneTeam(3));
        new SceneTeam(3) { FlagCaptures = 1 }.ShouldNotBe(new SceneTeam(3));
        (frame.Rules.StopWatchWinner, frame.Rules.StopWatchTimer, frame.Rules.StopWatchState).ShouldBe((true, 70, 2));
        (frame.Rules.BossHealth, frame.Rules.BossState).ShouldBe((0.2f, 1), "a Halloween boss's, of the same frame");
        new SceneTeam(3) { Role = 2 }.ShouldNotBe(new SceneTeam(3));

        static void Put(EntityStateTable table, int index, int classId, string className, params (string Table, string Name, int Value)[] values)
        {
            table.SetClassName(classId, className);
            table.Apply(new DecodedEntity(index, classId, 1, EntityUpdateType.Enter,
            [
                .. System.Linq.Enumerable.Select(values, static value => new DecodedProperty(
                    0, new FlatProperty(new SendProperty(SendPropType.Int, value.Name, 0, string.Empty, 0f, 0f, 32, 0), value.Table, null), PropertyValue.FromInt(value.Value))),
            ]));
        }
    }

    [Test]
    public void TeamsAt_NoTeamEntity_IsEmpty() =>
        PlayedDemo.Build(SyntheticPlayer.Demo(new System.Collections.Generic.Dictionary<string, Tf2DemoSalvage.Core.Schema.PropertyValue>()))
            .TeamsAt(66).ShouldBeEmpty();
}
