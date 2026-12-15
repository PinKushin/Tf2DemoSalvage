using System;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The local player as a predictable (B862, D205), on the host: `PostDataUpdate` latches a predictable's network values into
/// nothing (`c_baseentity.cpp:2578-2598`); `CPrediction::RunSimulation` latches each command's result at the command's
/// `curtime` (`prediction.cpp:1226`, `:1276`, `:1635`); and `BaseInterpolatePart1` samples him at
/// `GetFinalPredictedTime() − TICK_INTERVAL + interpolation_amount · TICK_INTERVAL` (`c_baseentity.cpp:2853-2862`) with
/// `GetInterpolationAmount`'s one tick (`:5916-5938`). He is eligible from his first `OnDataChanged`
/// (`c_baseplayer.cpp:1014-1020`), so predictable from the `CheckInitPredictable` there (`c_baseentity.cpp:3312`).
/// </summary>
public sealed class ClientEntityPredictionConformanceTests
{
    internal const int Local = 2;
    internal const int Other = 3;
    private const int Serial = 5;
    private const float Tick = 0.015f;

    private static DecodedProperty Origin(float x) =>
        new(1, new FlatProperty(new SendProperty(SendPropType.Vector, "m_vecOrigin", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null),
            PropertyValue.FromVector(x, 0f, 0f));

    /// <summary>A player entered at x = 0 and through his first `OnDataChanged`, with prediction on.</summary>
    internal static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Entered(int index, bool predicts = true)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClientPredicts = predicts, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(packets, table, new ClientFrameClock(0.1f, 0.1f, 0.1f), new DecodedEntity(index, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        list.ProcessOnDataChangedEvents(0.1f);
        return (list, packets, table);
    }

    private static void Send(ClientEntityPackets packets, EntityStateTable table, ClientFrameClock clock, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, clock);
    }

    /// <summary>
    /// After his first `OnDataChanged` the local player is predictable, so a move the wire carries latches nothing; anyone
    /// else's, and his with prediction off, latches.
    /// </summary>
    [TestCase(Local, true, 0)]
    [TestCase(Other, true, 1)]
    [TestCase(Local, false, 1)]
    public void PostDataUpdate_AMoveAfterTheFirstDataChanged_LatchesOnlyANonPredictable(int index, bool predicts, int added)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Entered(index, predicts);
        ClientEntity entity = list.Get(index)!;
        int before = entity.OriginWatcher.Count;

        Send(packets, table, new ClientFrameClock(0.2f, 0.1f, 0.2f), new DecodedEntity(index, 1, 0, EntityUpdateType.Delta, [Origin(50f)]));

        (entity.OriginWatcher.Count - before).ShouldBe(added);
    }

    /// <summary>
    /// Three commands at ticks 100, 101 and 102 leave x = 100, 200 and 300, and his tick base at 103. Half a tick into the
    /// frame he is sampled at 103 − 1 + 0.5 ticks, one tick behind: 101.5, halfway from 200 to 300. Collinear, evenly spaced
    /// samples make the hermite exactly linear, so 250.
    /// </summary>
    [Test]
    public void InterpolateServerEntities_APredictedLocalPlayer_IsDrawnAtTheFinalPredictedTimeOneTickBehind()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.InterpolationFraction = 0.5f;

        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100 * Tick, (100f, 0f, 0f)), new PredictedCommand(101 * Tick, (200f, 0f, 0f)), new PredictedCommand(102 * Tick, (300f, 0f, 0f))],
            103 * Tick,
            (6000f, 0f, 0f)));
        list.InterpolateServerEntities(new ClientFrameClock(2f, 0.1f, 2f), interpolate: true, extrapolate: true);

        entity.Origin[0].ShouldBe(250f, 0.01f);
    }

    /// <summary>`EstimateAbsVelocity` gives the local player `GetAbsVelocity()`, which `FinishMove` wrote (`c_baseentity.cpp:5852-5864`).</summary>
    [Test]
    public void EstimateAbsVelocity_APredictedLocalPlayer_IsThePredictedVelocity()
    {
        (ClientEntityList list, _, _) = Entered(Local);

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100 * Tick, (100f, 0f, 0f))], 101 * Tick, (320f, -5f, 2f)));

        list.EstimateAbsVelocity(list.Get(Local)!, new ClientFrameClock(2f, 0.1f, 2f)).ShouldBe((320f, -5f, 2f));
    }

    /// <summary>A frame with no command runs no simulation, so it latches nothing and keeps the final tick (`prediction.cpp:1611-1653`).</summary>
    [Test]
    public void RunPrediction_NoCommand_LatchesNothing()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        int before = entity.OriginWatcher.Count;

        list.RunPrediction(new PredictedFrame([], 0f, (1f, 1f, 1f)));

        (entity.OriginWatcher.Count, entity.FinalPredictedTime).ShouldBe((before, (float?)null));
    }

    /// <summary>
    /// `CPrediction::PostNetworkDataReceived` and the next `_Update` (B862; `prediction.cpp:415-560`, `:1495-1553`). A frame
    /// predicts commands 10 and 11, leaving x = 100 and 200 at velocity 5. A packet then acknowledges command 10 with the
    /// networked state given here and a tick base of 101, and the next frame predicts 11 and 12. Where any component of the
    /// origin is more than `2 / 32` off command 10's (`c_baseentity.cpp:487`, `:519`), or of the velocity more than 0.5
    /// (`:498`; `predictioncopy.cpp:900-934`), the history is reset before the latch: three entries of the networked origin at
    /// `101 · TICK_INTERVAL − TICK_INTERVAL` (`interpolatedvar.h:740-752`), then 11 and 12, five in all, the oldest at tick 100
    /// holding the networked x. Within both tolerances nothing is reset, so the oldest entry is still the one he entered with.
    /// </summary>
    [TestCase(100.07f, 5f, true)]
    [TestCase(100.05f, 5f, false)]
    [TestCase(100f, 5.6f, true)]
    [TestCase(100f, 5.4f, false)]
    public void RunPrediction_AfterAPacketThatAcknowledgesACommand_ResetsTheHistoryOnlyWhereThePredictionWasOff(
        float networkX, float networkVelocityX, bool reset)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101 * Tick, (200f, 0f, 0f), 11, (5f, 0f, 0f))],
            102 * Tick,
            (5f, 0f, 0f)));

        Send(packets, table, new ClientFrameClock(2f, 0.1f, 2f), new DecodedEntity(Local, 1, 0, EntityUpdateType.Delta, [Origin(networkX)]));
        list.PostNetworkDataReceived(10, (networkX, 0f, 0f), (networkVelocityX, 0f, 0f), 101);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(101 * Tick, (200f, 0f, 0f), 11, (5f, 0f, 0f)), new PredictedCommand(102 * Tick, (300f, 0f, 0f), 12, (5f, 0f, 0f))],
            103 * Tick,
            (5f, 0f, 0f)));

        int oldest = entity.OriginWatcher.Count - 1;
        if (reset)
        {
            (entity.OriginWatcher.Count, entity.OriginWatcher.ChangeTimeAt(oldest)).ShouldBe((5, 100 * Tick));
            entity.OriginWatcher.ValuesAt(oldest)[0].ShouldBe(networkX);
        }
        else
        {
            entity.OriginWatcher.ChangeTimeAt(oldest).ShouldBe(entered);
        }
    }

    /// <summary>
    /// `commands_acknowledged` is `command_ack − last_command_ack` (`CClientState::PacketEnd`, engine.dll `0x1801f9010`): a
    /// second packet acknowledging the same command acknowledges none, so it checks nothing (`c_baseentity.cpp:4672`) and a
    /// networked origin far off resets nothing. The control: the same packet acknowledging command 11 instead resets.
    /// </summary>
    [TestCase(10, false)]
    [TestCase(11, true)]
    public void RunPrediction_AfterASecondPacket_ResetsOnlyWhereItAcknowledgesANewCommand(int acknowledged, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        PredictedFrame frame = new(
            [new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101 * Tick, (200f, 0f, 0f), 11, (5f, 0f, 0f))],
            102 * Tick,
            (5f, 0f, 0f));
        list.RunPrediction(frame);
        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        list.RunPrediction(frame);

        list.PostNetworkDataReceived(acknowledged, (900f, 0f, 0f), (5f, 0f, 0f), 102);
        list.RunPrediction(new PredictedFrame([new PredictedCommand(102 * Tick, (300f, 0f, 0f), 12, (5f, 0f, 0f))], 103 * Tick, (5f, 0f, 0f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 101 * Tick : entered);
    }

    /// <summary>
    /// `cl_pred_optimize 2` (`prediction.cpp:46`) restores a command an earlier frame predicted rather than running it again
    /// (`ComputeFirstCommandToExecute`, `:1445-1491`): command 11, first left at x = 200, keeps that latch when the next
    /// frame's prediction puts it at 201. After a full packet nothing counts as predicted (`OnReceivedUncompressedPacket`,
    /// `:276-283`), so it is run again and latched at 201.
    /// </summary>
    [TestCase(false, 200f)]
    [TestCase(true, 201f)]
    public void RunPrediction_ACommandAnEarlierFrameLatched_KeepsItsFirstLatchUntilAFullPacket(bool fullPacket, float latched)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101 * Tick, (200f, 0f, 0f), 11, (5f, 0f, 0f))],
            102 * Tick,
            (5f, 0f, 0f)));

        if (fullPacket)
        {
            list.OnReceivedUncompressedPacket();
        }

        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(101 * Tick, (201f, 0f, 0f), 11, (5f, 0f, 0f)), new PredictedCommand(102 * Tick, (300f, 0f, 0f), 12, (5f, 0f, 0f))],
            103 * Tick,
            (5f, 0f, 0f)));

        (entity.OriginWatcher.ChangeTimeAt(1), entity.OriginWatcher.ValuesAt(1)[0]).ShouldBe((101 * Tick, latched));
    }

    /// <summary>
    /// Each acknowledgement clears the last one's errors (`prediction.cpp:435-437`): a packet erring on command 10, then a
    /// second before the next `_Update` acknowledging command 11 where it was predicted, resets nothing. The control: the
    /// second off too resets at its tick base, 102 · TI − TI.
    /// </summary>
    [TestCase(200f, false)]
    [TestCase(900f, true)]
    public void RunPrediction_AfterASecondAcknowledgementBeforeIt_AnswersOnlyTheSecond(float secondX, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101 * Tick, (200f, 0f, 0f), 11, (5f, 0f, 0f))],
            102 * Tick,
            (5f, 0f, 0f)));

        list.PostNetworkDataReceived(10, (900f, 0f, 0f), (5f, 0f, 0f), 101);
        list.PostNetworkDataReceived(11, (secondX, 0f, 0f), (5f, 0f, 0f), 102);
        list.RunPrediction(new PredictedFrame([new PredictedCommand(102 * Tick, (300f, 0f, 0f), 12, (5f, 0f, 0f))], 103 * Tick, (5f, 0f, 0f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 101 * Tick : entered);
    }

    /// <summary>
    /// `CPrediction::PreEntityPacketReceived` with `cl_predict` off shuts the predictables down (`prediction.cpp:304-310`,
    /// `ShutdownPredictable`, `c_baseentity.cpp:4547-4556`), so the delta that follows latches his move as anyone's. On, he
    /// stays predicted and it latches nothing.
    /// </summary>
    [TestCase(true, true, 0)]
    [TestCase(false, false, 1)]
    public void PreEntityPacketReceived_WithPredictionOff_ShutsHimDownSoTheNetworkLatchesHim(bool predicts, bool predictable, int added)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        int before = entity.OriginWatcher.Count;

        list.ClientPredicts = predicts;
        list.PreEntityPacketReceived();
        Send(packets, table, new ClientFrameClock(0.2f, 0.1f, 0.2f), new DecodedEntity(Local, 1, 0, EntityUpdateType.Delta, [Origin(50f)]));

        (entity.Predictable, entity.OriginWatcher.Count - before).ShouldBe((predictable, added));
    }

    /// <summary>
    /// `cl_predict` back on: the next `PostNetworkDataReceived` sees it differ from `m_bOldCLPredictValue` and
    /// `ReinitPredictables` inits him with no data change of his (`prediction.cpp:578-590`, `:250-270`). The control: with no
    /// acknowledgement since, he is still shut down.
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void PostNetworkDataReceived_AfterPredictionTurnsBackOn_ReinitsHim(bool acknowledgedSince, bool predictable)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(1, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.ClientPredicts = false;
        list.PreEntityPacketReceived();
        list.PostNetworkDataReceived(2, (0f, 0f, 0f), (0f, 0f, 0f), 101);

        list.ClientPredicts = true;
        if (acknowledgedSince)
        {
            list.PostNetworkDataReceived(3, (0f, 0f, 0f), (0f, 0f, 0f), 102);
        }

        entity.Predictable.ShouldBe(predictable);
    }

    /// <summary>
    /// `RunSimulation` latches every predictable after each command, not the local player alone (`prediction.cpp:1223-1277`);
    /// only a player-simulated one is skipped, and only a beam is (`beam_shared.cpp:570`). So a predicted view model takes
    /// one latch per command at the command's time, 100 and 101 ticks. The control: the same entity not predicted takes none.
    /// </summary>
    [TestCase(true, 2, 101 * Tick)]
    [TestCase(false, 0, 0.1f)]
    public void RunPrediction_AnotherPredictable_IsLatchedAtEachCommand(bool predictable, int added, float newest)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity other = list.Create(10);
        ClientEntityList.PreDataUpdate(other, created: true);
        list.PostDataUpdate(other, created: true, new ClientFrameClock(0.1f, 0.1f, 0.1f));
        other.Predictable = predictable;
        int before = other.OriginWatcher.Count;

        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101 * Tick, (200f, 0f, 0f), 11, (5f, 0f, 0f))],
            102 * Tick,
            (5f, 0f, 0f)));

        (other.OriginWatcher.Count - before, other.OriginWatcher.ChangeTimeAt(0)).ShouldBe((added, newest));
    }

    /// <summary>
    /// Prediction starts from restored data, never from an interpolated value (`prediction.cpp:1454-1455`): the original
    /// data `PostNetworkDataReceived` saved (`c_baseentity.cpp:4675`), restored after a new world update (`prediction.cpp:1781-1784`),
    /// or a predicted frame that holds the same for a field nothing simulates (`:1476-1478`). A predictable at x = 50 when the
    /// packet ended, interpolated to 20 since, latches 50. The control: with no packet ended since, there is nothing saved to
    /// restore, so it latches the 20 it holds.
    /// </summary>
    [TestCase(true, 50f)]
    [TestCase(false, 20f)]
    public void RunPrediction_AnotherPredictableInterpolatedAway_LatchesWhatThePacketLeft(bool packetEnded, float latched)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity other = list.Create(10);
        ClientEntityList.PreDataUpdate(other, created: true);
        other.NetworkOrigin[0] = 50f;
        list.PostDataUpdate(other, created: true, new ClientFrameClock(0.1f, 0.1f, 0.1f));
        other.Predictable = true;
        if (packetEnded)
        {
            list.PostNetworkDataReceived(1, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        }

        other.Origin[0] = 20f;

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f))], 101 * Tick, (5f, 0f, 0f)));

        other.OriginWatcher.ValuesAt(0)[0].ShouldBe(latched);
    }

    /// <summary>
    /// `_Update` sets his `m_angRotation`, a plain field (`c_baseentity.cpp:524`), to `engine->GetViewAngles` first
    /// (`prediction.cpp:1750-1754`), but the restore then puts back what the packet left (`:1781-1784`), so each command's
    /// latch holds that; after predicting it sets the view angles again (`:1790-1791`). The engine's view angles are
    /// `cl.viewangles`, the angles `InterpolateViewpoint` last handed `SetViewAngles` (engine.dll `0x1800729ab-0x1800729c1`).
    /// Yaw 12 when the packet ended, 30 in the view, 5 interpolated: the latch holds 12 and he ends at 30.
    /// </summary>
    [Test]
    public void RunPrediction_HisRotation_LatchesThePacketsAndEndsAtTheEnginesViewAngles()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        entity.Angles[1] = 12f;
        list.PostNetworkDataReceived(1, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.SetView((0f, 0f, 0f), (0f, 30f, 0f), 0.1f);
        entity.Angles[1] = 5f;

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100 * Tick, (100f, 0f, 0f), 10, (5f, 0f, 0f))], 101 * Tick, (5f, 0f, 0f)));

        (entity.WatcherOf(entity.Angles)!.ValuesAt(0)[1], entity.Angles[1]).ShouldBe((12f, 30f));
    }

    /// <summary>
    /// With `cl_predict` off `_Update` returns after setting `pl.v_angle` to the engine's view angles too
    /// (`SetLocalViewAngles( viewangles )`, `prediction.cpp:1761-1768`). The control: on, `pl.v_angle` is left alone.
    /// </summary>
    [TestCase(false, 30f)]
    [TestCase(true, 0f)]
    public void RunPrediction_WithPredictionOff_SetsHisViewAnglesToTheEngines(bool predicts, float yaw)
    {
        (ClientEntityList list, _, _) = Entered(Local, predicts);
        list.SetView((0f, 0f, 0f), (0f, 30f, 0f), 0.1f);

        list.RunPrediction(null);

        list.LocalViewAngles.Yaw.ShouldBe(yaw);
    }

    /// <summary>
    /// A TF weapon is prediction-eligible from its constructor (`tf_weaponbase.cpp:289`), and `CTFWeaponBase::ShouldPredict`
    /// is true while `GetOwner()`, its `m_hOwner`, is the local player (`:3433-3441`), so its `OnDataChanged`'s
    /// `CheckInitPredictable` (`c_baseentity.cpp:2674-2712`, `:3312`) predicts it. Class 2 is a TF weapon, class 3 is not;
    /// players are class 1. The controls: owned by another player who is held, and a weapon of no TF class.
    /// </summary>
    [TestCase(2, Local, true)]
    [TestCase(2, Other, false)]
    [TestCase(3, Local, false)]
    public void OnDataChanged_ATfWeaponTheLocalPlayerOwns_IsPredictable(int weaponClass, int owner, bool predictable)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClientPredicts = true, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(
            list, _ => false, animating: _ => true, player: state => state.ClassId == 1, tfWeapon: state => state.ClassId == 2);
        EntityStateTable table = new(EntityBaselines.None);
        ClientFrameClock clock = new(0.1f, 0.1f, 0.1f);
        Send(packets, table, clock, new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        Send(packets, table, clock, new DecodedEntity(Other, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        DecodedProperty ownerHandle = new(
            2, new FlatProperty(new SendProperty(SendPropType.Int, "m_hOwner", 0, string.Empty, 0f, 0f, 21, 0), "DT_BaseCombatWeapon", null),
            PropertyValue.FromInt(owner | (Serial << EntityState.EdictBitCount)));

        Send(packets, table, clock, new DecodedEntity(10, weaponClass, Serial, EntityUpdateType.Enter, [Origin(0f), ownerHandle]));
        list.ProcessOnDataChangedEvents(0.1f);

        list.Get(10)!.Predictable.ShouldBe(predictable);
    }
}
