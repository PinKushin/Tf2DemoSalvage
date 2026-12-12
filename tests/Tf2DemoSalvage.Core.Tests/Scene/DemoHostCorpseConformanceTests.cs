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

    private static DemoHost Host(byte[] demo, (int Vision, int WeaponVision) vision = default)
    {
        ReadOnlyMemory<byte> file = demo;
        return new DemoHost(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            TwoTicks,
            _ => new ClientEntityList(_ => false) { CorpseGearVision = _ => vision });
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
    /// <remarks>
    /// Each case's own field is the control that the specimen reached it: custom model, disguise, ghost and dispenser, as
    /// <c>CustomModel|DrawnAsDisguise|GibDisguiseClass|GibGhost|GibDispenser</c>.
    /// </remarks>
    [TestCase(Soldier, "", false, null, false, SceneTeams.Blu, false, "|False||False|False", TestName = "RunFrame_ACorpse_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "models/custom.mdl", false, null, false, SceneTeams.Blu, false, "models/custom.mdl|False||False|False", TestName = "RunFrame_ACorpseWithACustomModel_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "", true, Soldier, false, SceneTeams.Blu, false, "|True|3|False|False", TestName = "RunFrame_ADisguisedEnemysCorpse_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "", false, null, true, SceneTeams.Red, false, "|False||True|False", TestName = "RunFrame_AGhostTeammatesCorpse_IsDescribedAsTheTimelineDescribesIt")]
    [TestCase(Spy, "", false, null, false, SceneTeams.Blu, true, "|False||False|True", TestName = "RunFrame_ADispenserEnemysCorpse_IsDescribedAsTheTimelineDescribesIt")]
    public void RunFrame_ACorpse_IsDescribedAsTheTimelineDescribesIt(
        int playerClass, string customModel, bool disguised, int? disguiseClass, bool ghost, int deadTeam, bool dispenser, string controls)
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
        SceneRagdoll actual = host.Corpses.All.ShouldHaveSingleItem();
        actual.ShouldBe(expected with { LastTick = CorpseFeed.Open });
        $"{actual.CustomModel}|{actual.DrawnAsDisguise}|{actual.GibDisguiseClass}|{actual.GibGhost}|{actual.GibDispenser}".ShouldBe(controls);
    }

    /// <summary>
    /// **Built once, as the engine builds it**: every later update of the corpse only touches <c>m_nRenderFX</c>
    /// (<c>c_tf_player.cpp:1267-1274</c>), so the yaw it took from <c>GetRenderAngles()</c> at creation (<c>:761</c>) stays,
    /// in the host and in the timeline, which describes a corpse once too (D181's record reads the timeline's).
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWhosePlayerTurnsAfter_KeepsTheYawItWasCreatedWith()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, eyeYaw: 90f, laterEyeYaw: 180f);
        DemoTimeline timeline = DemoTimeline.Build(demo);
        using DemoHost host = Host(demo);

        Play(host);

        timeline.Corpses.ShouldHaveSingleItem().Yaw.ShouldBe(90f, 0.05f);
        host.Corpses.All.ShouldHaveSingleItem().Yaw.ShouldBe(90f, 0.05f);
    }

    /// <summary>Plays one tick a frame until the first corpse is deleted at 104, so the next frame reads from 105.</summary>
    private static void PlayThroughTheFirstDelete(DemoHost host)
    {
        while (!host.Stopped && host.Corpses.All is not [{ LastTick: 104 }, ..])
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Stopped.ShouldBeFalse("the delete at 104 was read");
    }

    /// <summary>A demo whose first corpse is deleted at 104, a second made in its slot at 105, then <paramref name="at106"/>.</summary>
    private static byte[] SecondCorpse(
        EntityUpdateType? at106, IReadOnlyList<(int Tick, float EyeYaw)>? turnsLater = null) =>
        SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, eyeYaw: 90f,
            corpseLater: at106 is { } update
                ? [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter), (106, update)]
                : [(104, EntityUpdateType.Delete), (105, EntityUpdateType.Enter)],
            turnsLater: turnsLater);

    /// <summary>
    /// **Described at the frame's data-change event, from the player after every packet of the frame**
    /// (`ProcessOnDataChangedEvents`, <c>cdll_client_int.cpp:2194</c>, from <c>FRAME_RENDER_START</c>; queued by
    /// <c>DATA_UPDATE_CREATED</c>, <c>c_baseentity.cpp:4978</c>): a corpse made at 105 by a frame that reads 105 and 106,
    /// where the player turns at 106, faces the turn. The control: a frame a tick faces the yaw of 105; the timeline,
    /// describing at the creating packet, does too (finding 118).
    /// </summary>
    [Test]
    public void RunFrame_AFrameOfTwoPacketsWithATurn_DescribesTheCorpseFromTheSecond()
    {
        byte[] demo = SecondCorpse(at106: null, turnsLater: [(106, 180f)]);
        using DemoHost twoAtOnce = Host(demo);
        using DemoHost oneAtATime = Host(demo);

        PlayThroughTheFirstDelete(twoAtOnce);
        twoAtOnce.RunFrame(2 * twoAtOnce.IntervalPerTick);
        PlayThroughTheFirstDelete(oneAtATime);
        oneAtATime.RunFrame(oneAtATime.IntervalPerTick);

        twoAtOnce.Corpses.All[1].Yaw.ShouldBe(180f, 0.05f);
        oneAtATime.Corpses.All[1].Yaw.ShouldBe(90f, 0.05f, "the control: built before the turn");
        DemoTimeline.Build(demo).Corpses[1].Yaw.ShouldBe(90f, 0.05f, "the timeline describes at its creating packet");
    }

    /// <summary>
    /// **A corpse released before its frame's events run is never built** (`~C_BaseEntity` clears its queued event,
    /// <c>c_baseentity.cpp:986</c>, <c>cdll_client_int.cpp:2044-2048</c>): made at 105 and deleted at 106 in one frame, it
    /// is a placeholder that ends before it begins, keeping its place in the list. The control: a frame a tick builds it.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseMadeAndDeletedInOneFrame_IsNeverBuilt()
    {
        byte[] demo = SecondCorpse(EntityUpdateType.Delete);
        using DemoHost twoAtOnce = Host(demo);
        using DemoHost oneAtATime = Host(demo);

        PlayThroughTheFirstDelete(twoAtOnce);
        twoAtOnce.RunFrame(2 * twoAtOnce.IntervalPerTick);
        Play(oneAtATime);

        SceneRagdoll unbuilt = twoAtOnce.Corpses.All[1];
        (unbuilt.FirstTick, unbuilt.LastTick, unbuilt.PlayerClass).ShouldBe((105, 104, null));
        SceneRagdoll built = oneAtATime.Corpses.All[1];
        (built.FirstTick, built.LastTick, built.PlayerClass).ShouldBe((105, 106, Soldier), "the control");
    }

    /// <summary>
    /// A corpse made at 105 and dormant at 106 in one frame still exists when the frame's events run, so it is built and
    /// closed at its <c>Leave</c>.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseMadeAndLeavingInOneFrame_IsBuiltAndClosedAtTheLeave()
    {
        using DemoHost host = Host(SecondCorpse(EntityUpdateType.Leave));

        PlayThroughTheFirstDelete(host);
        host.RunFrame(2 * host.IntervalPerTick);

        SceneRagdoll left = host.Corpses.All[1];
        (left.FirstTick, left.LastTick, left.PlayerClass).ShouldBe((105, 106, Soldier));
    }

    /// <summary>
    /// **Another class taking the slot with a new serial ends the corpse at the tick before** (`CL_CopyNewEntity` releases
    /// the old object for the new), in the host and the timeline alike.
    /// </summary>
    [Test]
    public void RunFrame_ANonRagdollTakingTheSlot_EndsTheCorpseAtTheTickBefore()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, replacedAt: 104);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(103);
        DemoTimeline.Build(demo).Corpses.ShouldHaveSingleItem().LastTick.ShouldBe(103);
    }

    /// <summary>
    /// **A dormant corpse deleted later keeps the tick it left on**: it was last drawn there. The host and the timeline alike;
    /// the control is <see cref="RunFrame_ACorpseLeavingReturningAndDeleted_ClosesReopensAndCloses"/>, closed at its delete
    /// when it came back first.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseDeletedAfterALeave_KeepsTheLeaveTick()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(
            Soldier, string.Empty, corpseLater: [(102, EntityUpdateType.Leave), (104, EntityUpdateType.Delete)]);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(102);
        DemoTimeline.Build(demo).Corpses.ShouldHaveSingleItem().LastTick.ShouldBe(102);
    }

    /// <summary>
    /// **A full packet that omits the corpse releases it** (`CL_DeleteDLLEntity` for every entity the full update does not
    /// name): closed at that packet's tick, in the host and the timeline.
    /// </summary>
    [Test]
    public void RunFrame_AFullPacketWithoutTheCorpse_EndsItAtThatTick()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, fullPacketAt: 104);
        using DemoHost host = Host(demo);

        Play(host);

        host.Corpses.All.ShouldHaveSingleItem().LastTick.ShouldBe(104);
        DemoTimeline.Build(demo).Corpses.ShouldHaveSingleItem().LastTick.ShouldBe(104);
    }

    /// <summary>
    /// **The gear is the wearable's validated model and the carried items, by the timeline's own route**
    /// (`CreateBoneAttachmentsFromWearables`, <c>c_tf_player.cpp:10169-10251</c>, the wearable's <c>GetModel()</c>;
    /// <c>TfWeaponModels.WornModel</c>): the host's corpse wears and carries what the timeline's does, faces and stands
    /// where it does. **In the engine's order, which is not entity order**: the attachments walk <c>m_hMyWearables</c> down
    /// (<c>c_tf_player.cpp:10176</c>), the body's passes walk <c>m_hMyWeapons</c> up (<c>tf_weaponbase.cpp:6202</c>), then
    /// <c>m_hMyWearables</c> up (<c>econ_wearable.cpp:300</c>). The specimen's lists are 12, 11 and 10, 13, so entity order
    /// would give 199 before 200 and the first hat before the second.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWithGear_WearsAndCarriesInTheEnginesOrderOnBothPaths()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, eyeYaw: 90f, gear: true);
        using DemoHost host = Host(demo);

        Play(host);

        SceneRagdoll expected = DemoTimeline.Build(demo).Corpses.ShouldHaveSingleItem();
        SceneRagdoll actual = host.Corpses.All.ShouldHaveSingleItem();
        SceneWornItem[] worn = [new(SyntheticPlayer.CorpseSecondHat, 31), new(SyntheticPlayer.CorpseHat, 30)];
        int[] carried = [200, 199, 30, 31];
        expected.Worn.ShouldNotBeNull().ShouldBe(worn);
        expected.Carried.ShouldNotBeNull().Select(item => item.ItemDefinitionIndex).ShouldBe(carried);
        actual.Worn.ShouldNotBeNull().ShouldBe(worn);
        actual.Carried.ShouldNotBeNull().Select(item => item.ItemDefinitionIndex).ShouldBe(carried);
        actual.Carried.ShouldBe(expected.Carried);
        (actual.Yaw, actual.X, actual.Y, actual.Z).ShouldBe((expected.Yaw, expected.X, expected.Y, expected.Z));
    }

    /// <summary>
    /// **The host validates the gear with the playback side's vision flags** (B873): a hat whose
    /// <c>m_nModelIndexOverrides[VISION_MODE_PYRO]</c> is set is worn as its override under <c>TF_VISION_FILTER_PYRO</c>
    /// (<c>c_baseentity.cpp:2494-2532</c>, by <c>TfWeaponModels.WornModel</c>, the timeline's route). The control: no flags
    /// wear the wire's model.
    /// </summary>
    [Test]
    public void RunFrame_ACorpseWithAPyroOverrideUnderPyrovision_WearsTheOverride()
    {
        byte[] demo = SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, gear: true, pyroHat: true);
        using DemoHost pyro = Host(demo, (1, 1));
        using DemoHost none = Host(demo);

        Play(pyro);
        Play(none);

        SceneWornItem[] overridden = [new(SyntheticPlayer.CorpseSecondHat, 31), new(SyntheticPlayer.CorpsePyroHat, 30)];
        SceneWornItem[] wire = [new(SyntheticPlayer.CorpseSecondHat, 31), new(SyntheticPlayer.CorpseHat, 30)];
        pyro.Corpses.All.ShouldHaveSingleItem().Worn.ShouldNotBeNull().ShouldBe(overridden);
        none.Corpses.All.ShouldHaveSingleItem().Worn.ShouldNotBeNull().ShouldBe(wire, "the control");
    }

    /// <summary>
    /// **A new schema is a new entity list** (`ReadDataTables`): a second <c>dem_datatables</c> leaves no corpse of the
    /// list before it. The control: without it, the corpse stays.
    /// </summary>
    [Test]
    public void RunFrame_ASecondDataTables_ResetsTheCorpses()
    {
        using DemoHost again = Host(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty, dataTablesAgain: true));
        using DemoHost once = Host(SyntheticPlayer.DemoOfACorpse(Soldier, string.Empty));

        Play(again);
        Play(once);

        again.Corpses.All.ShouldBeEmpty();
        once.Corpses.All.ShouldHaveSingleItem("the control");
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

    /// <summary>
    /// A checkpoint of a resumed host resumes alike (D283 group G): the corpse list, the frame's queue and each player's
    /// held weapon and serial travel through two copies, so a corpse made after the second plays as a straight play does.
    /// </summary>
    [Test]
    public void FromCheckpoint_OfAResumedHost_PlaysOnAlike()
    {
        byte[] demo = SecondCorpse(EntityUpdateType.Delete);
        using DemoHost host = Host(demo);
        host.RunFrame(host.IntervalPerTick);

        using DemoHost once = DemoHost.FromCheckpoint(host.Checkpoint());
        using DemoHost twice = DemoHost.FromCheckpoint(once.Checkpoint());

        Play(host);
        Play(twice);
        host.Corpses.All.Select(corpse => (corpse.FirstTick, corpse.LastTick)).ShouldBe([(100, 104), (105, 106)], "the control");
        twice.Corpses.All.ShouldBe(host.Corpses.All);
    }
}
