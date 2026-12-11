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
}
