using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `C_BaseEntity`'s interpolation half (`c_baseentity.cpp`): a created entity resets its history (`:2616-2624`), a
/// changed origin, angle or simulation time latches at the simulation time, or curtime when it is zero (`:2570-2590`,
/// `:5979-5987`), a latch puts a should-interpolate entity on the interpolation list (`:2832-2835`), a frame removes one
/// whose history can no longer change (`:2914-2924`) or stops at the last received position when interpolation is off
/// (`:2843-2849`), a no-interpolation frame resets the history every frame until the next packet (`:3056-3082`,
/// `c_baseentity.h:2164-2167`), and a packet first restores the last networked value (`:2164-2167`).
/// </summary>
public sealed class ClientEntityListConformanceTests
{
    private static readonly ClientFrameClock Start = new(1f, 0.1f, 1f);

    private static (ClientEntityList List, ClientEntity Entity) Created(bool shouldInterpolate = true)
    {
        ClientEntityList list = new(_ => shouldInterpolate);
        ClientEntity entity = list.Create(5);
        ClientEntityList.PreDataUpdate(entity, created: true);
        entity.SimulationTime = 1f;
        list.PostDataUpdate(entity, created: true, Start);
        return (list, entity);
    }

    private static void Packet(ClientEntityList list, ClientEntity entity, float x, float simulationTime)
    {
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkOrigin[0] = x;
        entity.SimulationTime = simulationTime;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(simulationTime, 0.1f, simulationTime));
    }

    /// <summary>
    /// `OnPreDataChanged` (`c_baseentity.cpp:3303-3307`) runs only when `AddDataChangeEvent` queues an event
    /// (`:2153-2157`), once per entity until `ProcessOnDataChangedEvents` empties the queue in `OnRenderStart`
    /// (`cdll_client_int.cpp:2020-2041`, `:2194`): a second packet in a frame keeps the parent the frame started with.
    /// </summary>
    [TestCase(false, ClientEntity.NoParent, false)]
    [TestCase(true, 7, true)]
    public void PreDataUpdate_ASecondPacketInAFrame_KeepsTheFramesOldParent(bool frameBetween, int expected, bool teleported)
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        list.ProcessOnDataChangedEvents(Start.CurTime);
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkMoveParent = 7;
        list.PostDataUpdate(entity, created: false, Start);

        if (frameBetween)
        {
            list.ProcessOnDataChangedEvents(Start.CurTime);
        }

        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkMoveParent = ClientEntity.NoParent;

        (entity.OldMoveParent, entity.Teleported).ShouldBe((expected, teleported));
    }

    /// <summary>`IsFollowingEntity()` (`c_baseentity.cpp:3176-3179`) reads `GetMoveParent()` when asked, so it ends with the link.</summary>
    [Test]
    public void IsFollowingEntity_AfterItsParentIsRemoved_IsFalse()
    {
        ClientEntityList list = new(_ => true);
        ClientEntity parent = list.Create(3);
        ClientEntityList.PreDataUpdate(parent, created: true);
        list.PostDataUpdate(parent, created: true, Start);
        ClientEntity child = list.Create(5);
        ClientEntityList.PreDataUpdate(child, created: true);
        child.BoneMergedWithoutMoveType = true;
        child.NetworkMoveParent = 3;
        child.ResolvedMoveParent = 3;
        list.PostDataUpdate(child, created: true, Start);
        bool before = child.IsFollowingEntity;

        list.Remove(3);

        (before, child.IsFollowingEntity).ShouldBe((true, false));
    }

    /// <summary>
    /// `BaseInterpolatePart1` returns `INTERPOLATE_STOP` after `MoveToLastReceivedPosition()` for `IsFollowingEntity()`
    /// (`c_baseentity.cpp:2845-2850`), before `Interp_Interpolate`: a bone-merged child of a held parent draws its last
    /// received origin and leaves the list. The control, the same child with no move parent, blends and stays listed.
    /// </summary>
    [TestCase(true, 10f, false)]
    [TestCase(false, 6f, true)]
    public void InterpolateServerEntities_ABoneMergedFollower_DrawsItsLastReceivedOrigin(bool parented, float x, bool listed)
    {
        ClientEntityList list = new(_ => true);
        ClientEntity parent = list.Create(3);
        ClientEntityList.PreDataUpdate(parent, created: true);
        list.PostDataUpdate(parent, created: true, Start);
        ClientEntity child = list.Create(5);
        ClientEntityList.PreDataUpdate(child, created: true);
        child.BoneMergedWithoutMoveType = true;
        child.NetworkMoveParent = parented ? 3 : ClientEntity.NoParent;
        child.ResolvedMoveParent = parented ? 3 : ClientEntity.NoParent;
        child.SimulationTime = 1f;
        list.PostDataUpdate(child, created: true, Start);
        Packet(list, child, 10f, 2f);

        list.InterpolateServerEntities(new ClientFrameClock(1.7f, 0.1f, 2f), interpolate: true, extrapolate: false);

        (child.Origin[0], list.InterpolationList.Count).ShouldBe((x, listed ? 1 : 0));
    }

    [Test]
    public void PostDataUpdate_Created_ResetsToThreeEntriesAtCurtime()
    {
        (_, ClientEntity entity) = Created();

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        origin.Count.ShouldBe(3);
        origin.ChangeTimeAt(0).ShouldBe(Start.CurTime);
    }

    [Test]
    public void PostDataUpdate_AMovedOrigin_LatchesAtTheSimulationTimeAndJoinsTheList()
    {
        (ClientEntityList list, ClientEntity entity) = Created();

        Packet(list, entity, 10f, 2f);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        origin.Count.ShouldBe(4);
        origin.ChangeTimeAt(0).ShouldBe(2f);
        origin.ValuesAt(0)[0].ShouldBe(10f);
        list.InterpolationList.ShouldBe(new[] { entity });
    }

    [Test]
    public void PostDataUpdate_ASimulationTimeOfZero_LatchesAtCurtime()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkOrigin[0] = 10f;
        entity.SimulationTime = 0f;

        list.PostDataUpdate(entity, created: false, new ClientFrameClock(3f, 0.1f, 3f));

        entity.WatcherOf(entity.Origin)!.ChangeTimeAt(0).ShouldBe(3f);
    }

    [Test]
    public void PostDataUpdate_NothingChanged_LatchesNothing()
    {
        (ClientEntityList list, ClientEntity entity) = Created();

        Packet(list, entity, 0f, 1f);

        entity.WatcherOf(entity.Origin)!.Count.ShouldBe(3);
    }

    [Test]
    public void PostDataUpdate_AnEntityThatShouldNotInterpolate_StaysOffTheList()
    {
        (ClientEntityList list, ClientEntity entity) = Created(shouldInterpolate: false);

        Packet(list, entity, 10f, 2f);

        list.InterpolationList.ShouldBeEmpty();
    }

    [Test]
    public void InterpolateServerEntities_PastTheNewest_HoldsItAndLeavesTheList()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        Packet(list, entity, 10f, 2f);

        list.InterpolateServerEntities(new ClientFrameClock(2.5f, 0.1f, 2f), interpolate: true, extrapolate: false);

        entity.Origin[0].ShouldBe(10f);
        list.InterpolationList.ShouldBeEmpty();
    }

    /// <summary>
    /// A paused frame (B399, B944): `InterpolateServerEntities` with `s_bInterpolate` false (`c_baseentity.cpp:3226-3229`)
    /// moves each entity on the interpolation list to its last received origin and angles (`:2843-2849`), a ragdoll render
    /// effect excepted (`:3020-3027`), and leaves the rest. Held for the viewer's pause and given back before the next frame
    /// (D279): the list and the interpolated values are as they were. The control: an entity off the list keeps its own.
    /// </summary>
    /// <param name="listed">Whether the entity is on the interpolation list.</param>
    /// <param name="ragdoll">Whether it has the ragdoll render effect.</param>
    /// <param name="heldX">Its drawn x while paused.</param>
    /// <param name="heldYaw">Its drawn yaw while paused.</param>
    [TestCase(true, false, 10f, 90f)]
    [TestCase(true, true, 3f, 7f)]
    [TestCase(false, false, 3f, 7f)]
    public void HoldPaused_AnEntity_DrawsItsLastReceivedOnlyIfListedAndGivesItBack(bool listed, bool ragdoll, float heldX, float heldYaw)
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        Packet(list, entity, 10f, 2f);
        if (!listed)
        {
            list.InterpolateServerEntities(new ClientFrameClock(2.5f, 0.1f, 2f), interpolate: true, extrapolate: false);
        }

        entity.IsRagdollRenderFx = ragdoll;
        entity.Origin[0] = 3f;
        entity.Angles[1] = 7f;
        entity.NetworkAngles[1] = 90f;

        list.HoldPaused(2f);
        list.HoldPaused(2f);
        (float X, float Yaw) paused = (entity.Origin[0], entity.Angles[1]);
        list.ReleasePaused();

        (paused, entity.Origin[0], entity.Angles[1], list.InterpolationList.Count)
            .ShouldBe(((heldX, heldYaw), 3f, 7f, listed ? 1 : 0));
    }

    /// <summary>
    /// `cl_interp_all.GetInt() || (m_EntClientFlags &amp; ENTCLIENTFLAG_ALWAYS_INTERPOLATE)` forces `bNoMoreChanges` to 0
    /// (`c_baseentity.cpp:2869-2870`): the entity stays listed. The flag is a view model's (`baseviewmodel_shared.cpp:44`).
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void InterpolateServerEntities_PastTheNewestWithInterpAllOrTheFlag_StaysOnTheList(bool interpAll, bool flag)
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        list.InterpolateAll = interpAll;
        entity.AlwaysInterpolate = flag;
        Packet(list, entity, 10f, 2f);

        list.InterpolateServerEntities(new ClientFrameClock(2.5f, 0.1f, 2f), interpolate: true, extrapolate: false);

        entity.Origin[0].ShouldBe(10f);
        list.InterpolationList.ShouldBe([entity]);
    }

    [Test]
    public void InterpolateServerEntities_BetweenTwoEntries_StaysOnTheList()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        Packet(list, entity, 10f, 2f);

        list.InterpolateServerEntities(new ClientFrameClock(1.6f, 0.1f, 2f), interpolate: true, extrapolate: false);

        entity.Origin[0].ShouldBeInRange(0.001f, 9.999f);
        list.InterpolationList.ShouldBe(new[] { entity });
    }

    [Test]
    public void InterpolateServerEntities_InterpolationOff_MovesToTheLastReceivedAndLeavesTheList()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        Packet(list, entity, 10f, 2f);
        entity.Origin[0] = 3f;

        list.InterpolateServerEntities(new ClientFrameClock(1.6f, 0.1f, 2f), interpolate: false, extrapolate: false);

        entity.Origin[0].ShouldBe(10f);
        list.InterpolationList.ShouldBeEmpty();
    }

    [Test]
    public void PreDataUpdate_AfterAnInterpolatedFrame_RestoresTheLastNetworkedValue()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        Packet(list, entity, 10f, 2f);
        list.InterpolateServerEntities(new ClientFrameClock(1.1f, 0.1f, 2f), interpolate: true, extrapolate: false);
        entity.Origin[0].ShouldBe(0f);

        ClientEntityList.PreDataUpdate(entity, created: false);

        entity.Origin[0].ShouldBe(10f);
    }

    [Test]
    public void InterpolateServerEntities_ANoInterpolationFrame_ResetsEveryFrameUntilTheNextPacket()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkOrigin[0] = 50f;
        entity.SimulationTime = 2f;
        entity.InterpolationFrame++;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));
        list.TeleportList.ShouldBe(new[] { entity });

        list.InterpolateServerEntities(new ClientFrameClock(2.1f, 0.1f, 2f), interpolate: true, extrapolate: false);
        list.InterpolateServerEntities(new ClientFrameClock(2.2f, 0.1f, 2f), interpolate: true, extrapolate: false);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        origin.Count.ShouldBe(3);
        origin.ChangeTimeAt(2).ShouldBe(2.2f);
        origin.ValuesAt(2)[0].ShouldBe(50f);
        list.TeleportList.ShouldBe(new[] { entity });

        Packet(list, entity, 50f, 2.3f);
        list.InterpolateServerEntities(new ClientFrameClock(2.3f, 0.1f, 2.3f), interpolate: true, extrapolate: false);

        list.TeleportList.ShouldBeEmpty();
    }

    /// <summary>
    /// **A player's no-interpolation update resets at once** (B949): `C_BasePlayer::PostDataUpdate` ends `if (
    /// engine->IsPaused() || bForceEFNoInterp ) ResetLatched();` (`c_baseplayer.cpp:957-961`). A second packet in the same
    /// frame copies `m_ubInterpolationFrame` forward, so `ProcessTeleportList` drops him unreset (`c_baseentity.cpp:3067-3079`):
    /// only the player's own reset leaves three copies of 50 under the 60. The control, any other entity, keeps the 10.
    /// </summary>
    /// <param name="player">Whether the entity is a player.</param>
    /// <param name="third">The third newest X in the origin history.</param>
    [TestCase(true, 50f)]
    [TestCase(false, 10f)]
    public void InterpolateServerEntities_ANoInterpolationUpdateThenAnotherInOneFrame_ResetsOnlyAPlayer(bool player, float third)
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        entity.IsPlayer = player;
        Packet(list, entity, 10f, 2f);
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkOrigin[0] = 50f;
        entity.SimulationTime = 3f;
        entity.InterpolationFrame++;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(3f, 0.1f, 3f));
        Packet(list, entity, 60f, 4f);

        list.InterpolateServerEntities(new ClientFrameClock(4.1f, 0.1f, 4f), interpolate: true, extrapolate: false);

        InterpolatedVar origin = entity.WatcherOf(entity.Origin)!;
        new[] { origin.ValuesAt(0)[0], origin.ValuesAt(1)[0], origin.ValuesAt(2)[0] }.ShouldBe([60f, 50f, third]);
    }

    [Test]
    public void InterpolateServerEntities_ANewMoveParent_ResetsOnceThenLeavesTheTeleportList()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkMoveParent = 7;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));
        entity.Teleported.ShouldBeTrue();

        list.InterpolateServerEntities(new ClientFrameClock(2.1f, 0.1f, 2f), interpolate: true, extrapolate: false);
        entity.Teleported.ShouldBeFalse();
        list.TeleportList.ShouldBe(new[] { entity });

        list.InterpolateServerEntities(new ClientFrameClock(2.2f, 0.1f, 2f), interpolate: true, extrapolate: false);
        list.TeleportList.ShouldBeEmpty();
    }

    [Test]
    public void Remove_AnEntityOnBothLists_TakesItOffBoth()
    {
        (ClientEntityList list, ClientEntity entity) = Created();
        ClientEntityList.PreDataUpdate(entity, created: false);
        entity.NetworkOrigin[0] = 10f;
        entity.SimulationTime = 2f;
        entity.InterpolationFrame++;
        list.PostDataUpdate(entity, created: false, new ClientFrameClock(2f, 0.1f, 2f));

        list.Remove(entity.Index);

        list.Get(entity.Index).ShouldBeNull();
        list.InterpolationList.ShouldBeEmpty();
        list.TeleportList.ShouldBeEmpty();
    }
}
