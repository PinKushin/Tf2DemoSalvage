using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The corpses the host's entity list creates (D283 group F, finding 118): a <c>C_TFRagdoll</c> is built once, by
/// <c>OnDataChanged( DATA_UPDATE_CREATED )</c> (<c>c_tf_player.cpp:1157-1266</c>), from the player as the client holds him
/// then, and is drawn while its entity is held and not dormant.
/// </summary>
public sealed class DemoHostCorpseConformanceTests
{
    private const int Spy = 8;
    private const int Soldier = 3;

    private static readonly ClientInterp TwoTicks = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    private static DemoHost Host(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        return new DemoHost(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false));
    }

    /// <summary>Plays the whole demo; each frame's corpses' last ticks, each change once.</summary>
    private static List<string> Play(DemoHost host)
    {
        List<string> seen = [];
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            string now = string.Join(",", host.Corpses.All.Select(corpse => corpse.LastTick == CorpseFeed.Open ? "open" : $"{corpse.LastTick}"));
            if (seen.Count == 0 || seen[^1] != now)
            {
                seen.Add(now);
            }
        }

        return seen;
    }

    /// <summary>
    /// The timeline is the control: the host describes each corpse by the same rule (<c>DemoTimeline.DescribeCorpse</c>),
    /// so the two agree on every field but the last tick, which the timeline knows from the rest of the demo and the host
    /// holds open while the entity is held.
    /// </summary>
    [TestCase(Soldier, "", false, null, false, SceneTeams.Blu, false, TestName = "RunFrame_ACorpse_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "models/custom.mdl", false, null, false, SceneTeams.Blu, false, TestName = "RunFrame_ACorpseWithACustomModel_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "", true, Soldier, false, SceneTeams.Blu, false, TestName = "RunFrame_ADisguisedEnemysCorpse_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "", false, null, true, SceneTeams.Red, false, TestName = "RunFrame_AGhostTeammatesCorpse_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "", false, null, false, SceneTeams.Blu, true, TestName = "RunFrame_ADispenserEnemysCorpse_IsDescribedAsTheTimelineDescribesIt")]
    public void RunFrame_ACorpse_IsDescribedAsTheTimelineDescribes(
        int playerClass, string customModel, bool disguised, int? disguiseClass, bool ghost, int deadTeam, bool dispenser)
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            playerClass, customModel, disguised, disguiseClass: disguiseClass, ghost: ghost, deadTeam: deadTeam,
            dispenser: dispenser, crouched: dispenser, eyeYaw: 90f);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoHost host = Host(demo);

        // The first frame reads every command through the first full packet (`CDemoPlayer::ReadPacket`), so the corpse is
        // there from it.
        Play(host).ShouldBe(["open"]);

        SceneRagdoll expected = timeline.Corpses.ShouldHaveSingleItem();
        (expected.FirstTick, expected.PlayerIndex).ShouldBe((100, 2), "the control: born at 100, of player 2");
        expected.Yaw.ShouldBe(90f, 0.05f, "the control: facing his yaw, as the wire quantised it");
        host.Corpses.All.ShouldHaveSingleItem().ShouldBe(expected with { LastTick = CorpseFeed.Open });
    }

    /// <summary>
    /// **Built once, as the engine builds it**: every later update of the corpse only touches <c>m_nRenderFX</c>
    /// (<c>c_tf_player.cpp:1267-1274</c>), so the yaw it took from <c>GetRenderAngles()</c> at creation (<c>:761</c>) stays.
    /// The control: the timeline describes the corpse again on its second update and turns it.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWhosePlayerTurnsAfter_KeepsTheYawItWasCreatedWith()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, eyeYaw: 90f, laterEyeYaw: 180f);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoHost host = Host(demo);

        Play(host);

        timeline.Corpses.ShouldHaveSingleItem().Yaw.ShouldBe(180f, 0.05f, "the control: the second update carried the turn");
        host.Corpses.All.ShouldHaveSingleItem().Yaw.ShouldBe(90f, 0.05f);
    }

    /// <summary>
    /// A dormant entity is not drawn, and one that comes back is the same <c>C_TFRagdoll</c>, not a new one; a deleted one
    /// is gone. The host closes the corpse at the <c>Leave</c>, opens it again at the <c>Enter</c> and closes it for good at
    /// the <c>Delete</c>, keeping it in the list (its place is its drawn index). The control: the timeline's one corpse,
    /// born at 100 and ended at the delete.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseLeavingReturningAndDeleted_ClosesReopensAndCloses()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty,
            corpseLater: [(102, EntityUpdateType.Leave), (103, EntityUpdateType.Enter), (104, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoHost host = Host(demo);

        List<string> seen = Play(host);

        (timeline.Corpses.ShouldHaveSingleItem().FirstTick, timeline.Corpses[0].LastTick).ShouldBe((100, 104), "the control");
        seen.ShouldBe(["open", "102", "open", "104"]);
        host.Corpses.All[0].FirstTick.ShouldBe(100, "the return is the same corpse, not a new one");
    }

    /// <summary>
    /// A deleted corpse is gone, and a ragdoll made in its slot after, even with the same serial, is a new
    /// <c>C_TFRagdoll</c> built by its own <c>DATA_UPDATE_CREATED</c>: the first ends at its delete, whatever later happens
    /// at the index, and the second is born where it is made. The timeline and the host alike; before, the timeline took
    /// the second for the first come back and ended the pair at the last delete (measured on <c>z1800</c>: a corpse the
    /// server removed at 3610 ran to 12670).
    /// </summary>
    [Test]
    public void RunFrame_ACorpseDeletedThenAnotherInItsSlot_EndsTheFirstAtItsDelete()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty,
            corpseLater: [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, EntityUpdateType.Delete)]);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoHost host = Host(demo);

        Play(host);

        timeline.Corpses.Select(corpse => (corpse.FirstTick, corpse.LastTick)).ShouldBe([(100, 104), (105, 106)]);
        host.Corpses.All.Select(corpse => (corpse.FirstTick, corpse.LastTick)).ShouldBe([(100, 104), (105, 106)]);
    }

    /// <summary>
    /// A snapshot carries the corpses (D283 group G's restore): a host resumed from a checkpoint taken after the corpse was
    /// made holds it, and playing on from there ends where a straight play ends.
    /// </summary>
    [Test]
    public void FromCheckpoint_AfterACorpse_HoldsItAndPlaysOnAlike()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, corpseLater: [(104, EntityUpdateType.Delete)]);
        using DemoHost host = Host(demo);
        while (host.Corpses.All.Count == 0)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        DemoHost checkpoint = host.Checkpoint();
        using DemoHost resumed = DemoHost.FromCheckpoint(checkpoint);

        resumed.Corpses.All.ShouldBe(host.Corpses.All);
        Play(host);
        resumed.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(CorpseFeed.Open, "a copy: the original playing on leaves it");
        Play(resumed);
        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(104, "the control: the delete closed it");
        resumed.Corpses.All.ShouldBe(host.Corpses.All);
    }
}
