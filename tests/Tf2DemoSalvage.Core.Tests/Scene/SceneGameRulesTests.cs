using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The game rules the kill feed tests, read per frame: `IsMannVsMachineMode`, `IsHalloweenScenario`, player destruction.</summary>
public sealed class SceneGameRulesTests
{
    [Test]
    public void RulesAt_AMannVsMachineHightowerRound_ReadsBoth() =>
        PlayedDemo.Build(SyntheticPlayer.DemoWithGameRules(mannVsMachine: true, halloweenScenario: 4, playerDestruction: false))
            .RulesAt(100)
            .ShouldBe(new SceneGameRules(MannVsMachine: true, HalloweenScenario: 4, PlayerDestruction: false) { Present = true });

    [TestCase(true)]
    [TestCase(false)]
    public void RulesAt_ATrainingFlagSent_IsInTrainingAsSent(bool inTraining) =>
        // `IsInTraining()` is `m_bIsInTraining` (tf_gamerules.h:678), which the spectator bar's hint asks first (B733).
        PlayedDemo.Build(SyntheticPlayer.DemoWithGameRules(mannVsMachine: false, halloweenScenario: 0, playerDestruction: false, inTraining))
            .RulesAt(100).InTraining.ShouldBe(inTraining);

    /// <remarks>`GameModeUsesUpgrades()` (`tf_gamerules.cpp:2156-2168`): the map's force first, then the mode.</remarks>
    [TestCase(0, false, false)]
    [TestCase(0, true, true)]
    [TestCase(1, true, false)]
    [TestCase(2, false, true)]
    public void UsesUpgrades_ForcedOrByMode_IsGameModeUsesUpgrades(int force, bool mannVsMachine, bool uses) =>
        new SceneGameRules(mannVsMachine, 0, false) { ForceUpgrades = force }.UsesUpgrades.ShouldBe(uses);

    /// <remarks>
    /// **Before the first frame the rules are the client's unsent ones, not a zeroed struct** (B856): `default` skipped the
    /// initializers, reading match group 0 (MvM practice) for -1, respawn wave times 0 for -1 and the ropes' holiday
    /// lights off for the constructor's on (`tf_gamerules.cpp:1644`).
    /// </remarks>
    [Test]
    public void RulesAt_BeforeTheFirstFrame_IsTheUnsentDefaults()
    {
        SceneGameRules rules = PlayedDemo.Build(SyntheticPlayer.DemoAtServerTick(tick: 66, serverTick: 13_557)).RulesAt(-1_000);

        (rules.MatchGroup, rules.TeamRespawnWaveTimes, rules.RopesHolidayLightsAllowed).ShouldBe((-1, (-1f, -1f), true));
    }

    /// <summary>What the panel before a match reads (B1309): `teamplayroundbased_gamerules.cpp:93-102`, `tf_gamerules.cpp:1454`.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void ReadFrame_ATournamentsRules_SayWhoIsReadyAndWhenItBegins(bool sent)
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, "CTFGameRulesProxy");
        table.Apply(new DecodedEntity(6, 1, 1, EntityUpdateType.Enter, sent
            ?
            [
                Property("DT_TeamplayRoundBasedRules", "m_bAwaitingReadyRestart", PropertyValue.FromInt(1), SendPropType.Int),
                Property("DT_TeamplayRoundBasedRules", "m_flRestartRoundTime", PropertyValue.FromFloat(42.5f), SendPropType.Float),
                Property("DT_TeamplayRoundBasedRules", "m_flCountdownTime", PropertyValue.FromFloat(7.5f), SendPropType.Float),
                Property("m_bTeamReady", "003", PropertyValue.FromInt(1), SendPropType.Int),
                Property("m_bPlayerReady", "001", PropertyValue.FromInt(1), SendPropType.Int),
                Property("m_bPlayerReady", "002", PropertyValue.FromInt(0), SendPropType.Int),
                Property("m_bPlayerReady", "101", PropertyValue.FromInt(1), SendPropType.Int),
                Property("DT_TFGameRules", "m_bHaveMinPlayersToEnableReady", PropertyValue.FromInt(1), SendPropType.Int),
            ]
            : []));

        SceneGameRules rules = ClientReads.ReadFrame(
            1, table, null, null, static _ => false, static _ => null, new NameTable(), 0f, new MannVsMachineTally(), 0).Rules;

        (rules.AwaitingReadyRestart, rules.RestartRoundTime, rules.CountdownTime, rules.TeamReady, rules.HaveMinPlayersToEnableReady)
            .ShouldBe(sent ? (true, 42.5f, 7.5f, (false, true), true) : (false, -1f, -1f, (false, false), false));
        (rules.IsPlayerReady(1), rules.IsPlayerReady(2), rules.IsPlayerReady(101), rules.IsPlayerReady(-1), rules.IsPlayerReady(129))
            .ShouldBe((sent, false, sent, false, false));

        static DecodedProperty Property(string owner, string name, PropertyValue value, SendPropType type) =>
            new(0, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), owner, null), value);
    }

    [Test]
    public void ServerTickAt_AfterANetTick_IsTheServersTickNotTheDemos() =>
        PlayedDemo.Build(SyntheticPlayer.DemoAtServerTick(tick: 66, serverTick: 13_557)).ServerTickAt(66).ShouldBe(13_557);

    [Test]
    public void RulesAt_WithAPlayerDestructionLogic_SaysSo() =>
        PlayedDemo.Build(SyntheticPlayer.DemoWithGameRules(mannVsMachine: false, halloweenScenario: 0, playerDestruction: true))
            .RulesAt(100)
            .ShouldBe(new SceneGameRules(MannVsMachine: false, HalloweenScenario: 0, PlayerDestruction: true)
            {
                // Player destruction's logic derives from robot destruction's, so it is `GetRobotDestructionLogic()`; its
                // respawn scales are unsent here.
                RobotDestructionRespawnScale = (0f, 0f),
                Present = true,
            });
}
