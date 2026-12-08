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
