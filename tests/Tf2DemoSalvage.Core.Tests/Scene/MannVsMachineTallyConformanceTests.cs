using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Core.Tests.Scene.EntityWorld;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What the client counts of Mann vs. Machine's waves (c_tf_playerresource.cpp:325-368, tf_mann_vs_machine_stats.cpp:112-290, :845-921), B1235.</summary>
public sealed class MannVsMachineTallyConformanceTests
{
    private const uint Mine = 1234, Theirs = 99;

    private const int Upgrade = 5, Bottle = 4, BuyBack = 3;

    /// <summary>A wave's end adds what the resource says then to the totals; a reset forgets them all, and a slot taken anew that slot's.</summary>
    [Test]
    public void Hear_TheWavesEnd_AddsWhatTheResourceSays()
    {
        MannVsMachineTally tally = new();
        EntityWorld world = Resource(damage: 100);

        tally.Hear("mvm_wave_complete", 0, world.Table);
        tally.Hear("mvm_wave_complete", 0, Resource(damage: 30).Table);

        tally.Before(3).ShouldBe(new SceneScoreStats(130, 2, 4, 6, 8, 10, 12, 14));
        (tally.Before(4), tally.Before(5).Damage).ShouldBe((default, 2 * 7), "4 is neither connected nor valid; 5 is valid");

        tally.Hear("player_connect_client", 2, world.Table);
        (tally.Before(3), tally.Before(5).Damage).ShouldBe((default, 14), "the event has the slot from 0");

        tally.Hear("mvm_reset_stats", 0, world.Table);
        tally.Before(5).ShouldBe(default);
    }

    /// <summary>Without a player resource nobody listens.</summary>
    [Test]
    public void Hear_WithNoResource_IsNothing()
    {
        MannVsMachineTally tally = new();
        tally.Hear("mvm_wave_complete", 0, Resource(damage: 100).Table);

        tally.Hear("mvm_reset_stats", 0, null);
        tally.Hear("mvm_reset_stats", 0, new EntityWorld().Table);

        tally.Before(3).Damage.ShouldBe(100);
    }

    /// <summary>
    /// The team's is of this wave and all before it, of those still here (:924-1050, :1098). What the upgrades they have cost is told of wave 0, so past the
    /// second wave it is not heard, and what was told before stands: TF2's own.
    /// </summary>
    [Test]
    public void Spending_OfTheTeam_IsOfThoseStillHere()
    {
        const int Active = 6;
        MannVsMachineTally tally = new();
        EntityWorld first = Stats(wave: 0), third = Stats(wave: 2);
        Tell(tally, first, Spent(Mine, 0, Upgrade, 400), Spent(Theirs, 0, Bottle, 9), Spent(Mine, 0, Active, 350), Spent(Theirs, 0, Active, 20));
        Tell(tally, first, Of("MVMResetPlayerWaveSpendingStats", 2));
        Tell(tally, third, Spent(Mine, 2, BuyBack, 5), Spent(Mine, 0, Active, 999));

        SceneWaveSpending all = tally.Spending(Mine, 2, [0, Mine, Theirs]);
        (all.Team, all.Active, all.TeamActive).ShouldBe((new SceneSpending(5, 9, 400), 350, 370));

        SceneWaveSpending left = tally.Spending(Mine, 2, [Mine]);
        (left.Team, left.TeamActive).ShouldBe((new SceneSpending(5, 0, 400), 350));

        Tell(tally, third, Of("MVMStatsReset"));
        tally.Spending(Mine, 2, [Mine, Theirs]).ShouldBe(new SceneWaveSpending(2, default, default, default));
    }

    /// <summary>
    /// Spending is told by its wave and its spender: this wave's and the last's are kept, any other's not (:878-921). A new wave has what was spent in
    /// the last and in all, and the same one begun again forgets it (:845-875).
    /// </summary>
    [Test]
    public void Hear_Spending_IsKeptByWave()
    {
        MannVsMachineTally tally = new();
        EntityWorld first = Stats(wave: 0), second = Stats(wave: 1);

        Tell(tally, first, Spent(Mine, 0, Upgrade, 400), Spent(Mine, 0, Upgrade, 100), Spent(Mine, 0, Bottle, 20), Spent(Theirs, 0, BuyBack, 9), Spent(Mine, 3, Upgrade, 7));
        tally.Spending(Mine, 0).ShouldBe(new SceneWaveSpending(0, new SceneSpending(0, 20, 500), default, default));

        // The server's message comes with the wave it goes on to, before the stats that say so.
        Tell(tally, first, Of("MVMResetPlayerWaveSpendingStats", 1));
        Tell(tally, second, Spent(Mine, 1, BuyBack, 50), Spent(Mine, 0, Upgrade, 1));

        SceneWaveSpending mine = tally.Spending(Mine, 1);
        mine.ShouldBe(new SceneWaveSpending(1, new SceneSpending(50, 0, 0), new SceneSpending(0, 20, 501), new SceneSpending(0, 20, 500)));
        (mine.Of(1), mine.Of(0), mine.Of(-1), mine.Of(2)).ShouldBe((mine.Current, mine.Previous, mine.Before, default));
        tally.Spending(Theirs, 1).Before.ShouldBe(new SceneSpending(9, 0, 0));

        Tell(tally, second, Of("MVMResetPlayerWaveSpendingStats", 1));
        tally.Spending(Mine, 1).ShouldBe(mine with { Current = default });
    }

    /// <summary>Refunded upgrades go from every wave (:378-406), of that player alone; a new mission forgets everything.</summary>
    [Test]
    public void Hear_ARefund_TakesHisUpgradesAlone()
    {
        MannVsMachineTally tally = new();
        EntityWorld stats = Stats(wave: 1);
        Tell(tally, stats, Spent(Mine, 1, Upgrade, 400), Spent(Mine, 1, Bottle, 20), Spent(Theirs, 1, Upgrade, 300), Spent(Mine, 0, Upgrade, 5));

        Tell(tally, stats, Of("MVMResetPlayerUpgradeSpending", 2));
        tally.Spending(Mine, 1).ShouldBe(new SceneWaveSpending(1, new SceneSpending(0, 20, 0), default, default));
        tally.Spending(Theirs, 1).Current.Upgrades.ShouldBe(300);
        tally.Spending(0, 1).ShouldBe(new SceneWaveSpending(1, default, default, default), "nobody's account");

        Tell(tally, stats, Of("MVMStatsReset"));
        tally.Spending(Theirs, 1).Current.ShouldBe(default);
    }

    /// <summary>Those here are whom the resource has as connected, each once: `userinfo` keeps one who left (4), and a bot (5) has no account.</summary>
    [Test]
    public void AccountsHere_AfterOneLeft_AreTheOthers()
    {
        EntityWorld world = new();
        world.Add("CTFPlayerResource", 1, 1, Int("m_bConnected.003", 1), Int("m_bConnected.004", 0), Int("m_bConnected.005", 1), Int("m_bConnected.006", 1));
        Dictionary<int, PlayerInfo> roster = new() { [3] = Player(3, Mine), [4] = Player(4, Theirs), [5] = Player(5, 0), [6] = Player(6, Mine) };

        ClientReads.AccountsHere(ClientReads.ResourceOf(world.Table), roster).ShouldBe([Mine]);
        ClientReads.AccountsHere(null, roster).ShouldBeEmpty();

        static PlayerInfo Player(int entity, uint account) =>
            new("p", UserId: 100 + entity, SteamId: "a", EntityIndex: entity, IsBot: account == 0, IsSourceTv: false) { FriendsId = account };
    }

    /// <summary>Another level has an objective resource of its own, so its wave is not the last one's, alike as the two may be.</summary>
    [Test]
    public void Clear_ForAnotherLevel_MakesItsWaveAnother()
    {
        MannVsMachineTally tally = new();
        EntityState resource = Resource(damage: 0).Table.OfClass("CTFPlayerResource").Single();
        SceneWave first = SceneWave.Read(resource, null, tally: tally).ShouldNotBeNull();
        SceneWave.Read(resource, first, tally: tally).ShouldBeSameAs(first, "the control");

        tally.Clear();

        SceneWave.Read(resource, first, tally: tally).ShouldNotBeNull().Level.ShouldBe(first.Level + 1);
    }

    /// <summary>The lost wave's message, of no body, reaches the HUD.</summary>
    [Test]
    public void HudMessageOf_ALostWave_IsKeptByItsName() =>
        ClientReads.HudMessageOf(Of(SceneUserMessage.MvmWaveFailed), 7).ShouldNotBeNull().Name.ShouldBe("MVMWaveFailed");

    /// <summary>What the server tells the recorder in the middle of his screen is kept by its name (tf_usermessages.cpp:50-51, B1309).</summary>
    [TestCase("HudNotify")]
    [TestCase("HudNotifyCustom")]
    [TestCase("RDTeamPointsChanged")]
    [TestCase("PlayerBonusPoints")]
    public void HudMessageOf_ANotice_IsKeptByItsName(string name) => ClientReads.HudMessageOf(Of(name), 7).ShouldNotBeNull().Name.ShouldBe(name);

    /// <summary>Before the server's stats are there, no message counts (`if ( !g_pMVMStats ) return`).</summary>
    [Test]
    public void Hear_WithNoStats_IsNothing()
    {
        MannVsMachineTally tally = new();

        Tell(tally, Resource(damage: 1), Spent(Mine, 0, Upgrade, 400));

        tally.Spending(Mine, 0).Current.ShouldBe(default);
    }

    /// <summary>A checkpoint keeps it as it stood, whatever is heard after (D270).</summary>
    [Test]
    public void Copy_OfATally_KeepsWhatItHad()
    {
        MannVsMachineTally tally = new();
        Tell(tally, Stats(wave: 0), Spent(Mine, 0, Upgrade, 400));
        tally.Hear("mvm_wave_complete", 0, Resource(damage: 100).Table);

        MannVsMachineTally copy = StateCopy.Of(tally, new HashSet<object>(), null, out _);
        Tell(tally, Stats(wave: 0), Of("MVMStatsReset"));
        tally.Hear("mvm_reset_stats", 0, Resource(damage: 0).Table);

        (copy.Spending(Mine, 0).Current.Upgrades, copy.Before(3).Damage, tally.Spending(Mine, 0).Current.Upgrades, tally.Before(3).Damage).ShouldBe((400, 100, 0, 0));
    }

    private static EntityWorld Resource(int damage)
    {
        EntityWorld world = new();
        world.Add(
            "CTFPlayerResource", 1, 1,
            Int("m_bConnected.003", 1), Int("m_iDamage.003", damage), Int("m_iDamageAssist.003", 1), Int("m_iDamageBoss.003", 2), Int("m_iHealing.003", 3),
            Int("m_iHealingAssist.003", 4), Int("m_iDamageBlocked.003", 5), Int("m_iCurrencyCollected.003", 6), Int("m_iBonusPoints.003", 7),
            Int("m_iDamage.004", 55), Int("m_bValid.005", 1), Int("m_iDamage.005", 7));
        return world;
    }

    private static EntityWorld Stats(int wave)
    {
        EntityWorld world = new();
        world.Add("CMannVsMachineStats", 2, 1, Int("DT_MannVsMachineStats.m_iCurrentWaveIdx", wave));
        return world;
    }

    private static void Tell(MannVsMachineTally tally, EntityWorld world, params UserMessage[] messages)
    {
        foreach (UserMessage message in messages)
        {
            tally.Hear(message, world.Table, static entity => entity == 2 ? Mine : 0);
        }
    }

    private static UserMessage Of(string name, params byte[] body) => new(1, name, body.Length * 8, Body: body);

    /// <summary>A SteamID, then the wave, the kind and the cost in two bytes.</summary>
    private static UserMessage Spent(uint account, byte wave, byte kind, short cost) => Of(
        "MVMLocalPlayerWaveSpendingValue",
        [.. BitConverter.GetBytes(0x0110000100000000UL | account), wave, kind, .. BitConverter.GetBytes(cost)]);
}
