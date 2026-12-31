using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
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

    /// <summary>The ground's credits, the next wave and the bomb's carrier (c_tf_objective_resource.cpp:18-24), and each wave's credits (tf_mann_vs_machine_stats.cpp:81-90).</summary>
    [Test]
    public void Read_TheRestOfAWave_IsWhatTheServerSaysOfIt()
    {
        EntityState stats = new EntityWorld().Add(
            "CMannVsMachineStats", 2, 1,
            Int("DT_MannVsMachineStats.m_iCurrentWaveIdx", 2), Int("DT_MannVsMachineStats.m_nRespecsAwardedInWave", 1),
            Int("m_currentWaveStats.nCreditsDropped", 1), Int("m_currentWaveStats.nCreditsAcquired", 2), Int("m_currentWaveStats.nCreditsBonus", 3),
            Int("m_previousWaveStats.nCreditsDropped", 600), Int("m_previousWaveStats.nCreditsAcquired", 200), Int("m_previousWaveStats.nCreditsBonus", 100),
            Int("m_runningTotalWaveStats.nCreditsDropped", 1000));
        EntityState resource = new EntityWorld().Add(
            "CTFObjectiveResource", 1, 1,
            Int(Table + "m_nMvMWorldMoney", 400), Float(Table + "m_flMannVsMachineNextWaveTime", 12.5f), Int(Table + "m_nFlagCarrierUpgradeLevel", 2),
            Float(Table + "m_flMvMBaseBombUpgradeTime", 3f), Float(Table + "m_flMvMNextBombUpgradeTime", 4f));
        SceneBoss tank = new(40, "tank", 0.5f);
        SceneWave wave = SceneWave.Read(resource, null, stats, [tank]).ShouldNotBeNull();

        (wave.WorldMoney, wave.BombLevel, wave.Times, wave.Stats.Respecs, wave.Bosses.Single()).ShouldBe((400, 2, new SceneWaveTimes(12.5f, 3f, 4f), 1, tank));
        (wave.Stats.Of(2), wave.Stats.Of(1), wave.Stats.Of(-1), wave.Stats.Of(0)).ShouldBe(
            (new SceneWaveCredits(1, 2, 3), new SceneWaveCredits(600, 200, 100), new SceneWaveCredits(1601, 202, 103), default));
        SceneWave.Read(resource, wave, stats, [tank]).ShouldBeSameAs(wave);
        SceneWave.Read(resource, wave, stats, [tank with { Progress = 0.4f }]).ShouldNotBeSameAs(wave);
    }

    /// <summary>What the scoreboard asks besides: the mission's file, the credits toward a refund, and what the recorder spent, by the wave the stats say it is.</summary>
    [Test]
    public void Read_WhatTheScoreboardAsks_IsWhatTheServerSaysOfIt()
    {
        EntityState stats = new EntityWorld().Add(
            "CMannVsMachineStats", 2, 1, Int("DT_MannVsMachineStats.m_iCurrentWaveIdx", 2), Int("DT_MannVsMachineStats.m_iCurrencyCollectedForRespec", 750));
        EntityState resource = new EntityWorld().Add("CTFObjectiveResource", 1, 1, Str(Table + "m_iszMvMPopfileName", "scripts/population/mvm_decoy.pop"));
        SceneWave wave = SceneWave.Read(resource, null, stats, tally: new MannVsMachineTally(), account: 1).ShouldNotBeNull();

        (wave.PopFile, wave.Stats.ForRespec, wave.Spending.Wave).ShouldBe(("scripts/population/mvm_decoy.pop", 750, 2));
    }

    /// <summary>
    /// The host hears a wave's end, what was spent in it and whose account the recorder's is, and reads them into the frame; so does one resumed from a
    /// checkpoint, and a level begun anew has none of it (c_tf_playerresource.cpp:325, tf_mann_vs_machine_stats.cpp:112). A player with no team yet is a
    /// defender (c_tf_playerresource.cpp:86). His score is `m_ScoreData`'s.
    /// </summary>
    [Test]
    public void Frame_OfAWave_HasWhatTheHostHeard()
    {
        const uint Account = 1234;
        int spent = Enumerable.Range(0, 256).Single(static id => UserMessageNames.Lookup(id, SyntheticDemo.DefaultProtocol) == "MVMLocalPlayerWaveSpendingValue");
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoOfAWave(Account, spent, newLevelAt: 200));

        DemoHost host = played.At(105);
        SceneScoreboardPlayer before = host.Frame.ShouldNotBeNull().ScoreboardPlayers.ShouldNotBeNull().ShouldHaveSingleItem();
        (before.Team, before.Stats.Damage, Spent(host)).ShouldBe((SceneTeams.Red, 100, 0));
        (host.LocalScore.Captures, host.LocalScore.KillAssists, host.ServerName).ShouldBe((3, 11, "synthetic"));

        DemoHost after = played.At(125);
        (Damage(after), Spent(after)).ShouldBe((130, 400));

        // An event has the resource as it stood when it was read (B1321).
        after.HudHeard.Events[^1].World.ShouldNotBeNull().Resource.ShouldNotBeNull().ShouldHaveSingleItem().Team.ShouldBe(SceneTeams.Red);
        using DemoHost resumed = DemoHost.FromCheckpoint(after.Checkpoint());
        (Damage(resumed), Spent(resumed)).ShouldBe((130, 400));

        DemoHost anew = played.At(205);
        (Damage(anew), Spent(anew)).ShouldBe((100, 0));

        static int Damage(DemoHost of) => of.Frame.ShouldNotBeNull().ScoreboardPlayers.ShouldNotBeNull().ShouldHaveSingleItem().Stats.Damage;
        static int Spent(DemoHost of) => of.Frame.ShouldNotBeNull().Wave.ShouldNotBeNull().Spending.Current.Upgrades;
    }

    /// <summary>`m_ScoreData` as the board's strip reads it (tf_player_shared.cpp:487-508), each number from its own.</summary>
    [Test]
    public void Read_ARecordersScore_IsWhatTheServerSentHim()
    {
        string[] names =
        [
            "m_iCaptures", "m_iDefenses", "m_iDominations", "m_iRevenge", "m_iBuildingsDestroyed", "m_iHeadshots",
            "m_iBackstabs", "m_iHealPoints", "m_iInvulns", "m_iTeleports", "m_iKillAssists", "m_iBonusPoints",
        ];
        EntityState player = new EntityWorld().Add("CTFPlayer", 1, 1, [.. names.Select(static (name, at) => Int("DT_TFPlayerScoringDataExclusive." + name, at + 1))]);

        SceneLocalScore.Read(player).ShouldBe(new SceneLocalScore(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12));
    }

    /// <summary>
    /// A robot told to by its own share of health and its class' picture, then the tanks as they came whatever their numbers; nobody dormant
    /// (tf_hud_mann_vs_machine_status.cpp:300-313, c_tf_player.cpp:10754-10772, c_tf_base_boss.h).
    /// </summary>
    [Test]
    public void BossesOf_ATankOfALowerNumberComeLater_StandsAfter()
    {
        EntityWorld world = new();
        EntityState resource = world.Add("CTFPlayerResource", 1, 1, Int("m_iMaxHealth.003", 5000), Int("m_iMaxHealth.004", 300));
        world.Add(
            "CTFPlayer", 3, 1, Int("DT_TFPlayer.m_bUseBossHealthBar", 1), Int("DT_BasePlayer.m_iHealth", 1250), Str("DT_TFPlayerClassShared.m_iszClassIcon", "heavy_giant"));
        world.Add("CTFPlayer", 4, 1, Int("DT_TFPlayer.m_bUseBossHealthBar", 0), Int("DT_BasePlayer.m_iHealth", 300));
        world.Add("CTFTankBoss", 90, 1, Float("DT_TFBaseBoss.m_lastHealthPercentage", 0.75f));

        List<SceneBoss> first = SceneWave.BossesOf(world.Table, resource, null, null).ShouldNotBeNull();
        first.ShouldBe([new SceneBoss(3, "heavy_giant", 0.25f), new SceneBoss(90, "tank", 0.75f)]);

        world.Add("CTFTankBoss", 80, 1, Float("DT_TFBaseBoss.m_lastHealthPercentage", 1f));
        SceneWave before = SceneWave.Read(Resource(), null, null, first).ShouldNotBeNull();
        SceneWave.BossesOf(world.Table, resource, before, null).ShouldNotBeNull().Select(static boss => boss.Entity).ShouldBe([3, 90, 80]);
        SceneWave.BossesOf(world.Table, resource, before, static index => index is 3 or 90).ShouldNotBeNull().Select(static boss => boss.Entity).ShouldBe([80]);
        SceneWave.BossesOf(new EntityWorld().Table, null, before, null).ShouldBeNull();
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
