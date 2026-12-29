using System;
using System.Collections.Generic;
using System.Linq;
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

    /// <summary>His `m_nTickBase`, which the acknowledgement's check compares (`c_baseplayer.cpp:403`; B949).</summary>
    private static DecodedProperty TickBase(int ticks) =>
        new(2, new FlatProperty(new SendProperty(SendPropType.Int, "m_nTickBase", 0, string.Empty, 0f, 0f, 32, 0), "DT_LocalPlayerExclusive", null),
            PropertyValue.FromInt(ticks));

    /// <summary>
    /// A player entered at x = 0 and through his first `OnDataChanged`, with prediction on, at the tick base of 100 the
    /// fixtures' first acknowledgement networks.
    /// </summary>
    internal static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Entered(int index, bool predicts = true)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClientPredicts = predicts, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        Send(packets, table, new ClientFrameClock(0.1f, 0.1f, 0.1f), new DecodedEntity(index, 1, Serial, EntityUpdateType.Enter, [Origin(0f), TickBase(100)]));
        list.ProcessOnDataChangedEvents(0.1f);
        return (list, packets, table);
    }

    private static void Send(ClientEntityPackets packets, EntityStateTable table, ClientFrameClock clock, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, clock);
    }

    /// <summary>
    /// `C_BasePlayer::PostDataUpdate` sets the LOCAL player's rotation to the engine's view angles after the base
    /// (`c_baseplayer.cpp:865-883`). A delta arrives after a view of 30: he takes 30; anyone else keeps his 0.
    /// </summary>
    [TestCase(Local, 30f)]
    [TestCase(Other, 0f)]
    public void PostDataUpdate_AfterAView_TakesTheViewOnlyForTheLocalPlayer(int index, float yaw)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Entered(index);
        list.SetView((0f, 0f, 0f), (0f, 30f, 0f), 0.1f);
        ClientEntity entity = list.Get(index)!;
        entity.Angles[1] = entity.NetworkAngles[1] = 0f;

        Send(packets, table, new ClientFrameClock(0.2f, 0.1f, 0.2f), new DecodedEntity(index, 1, Serial, EntityUpdateType.Delta, [Origin(5f)]));

        entity.Angles[1].ShouldBe(yaw);
    }

    /// <summary>
    /// A property the update does not carry is not received, so the field keeps the client's value: a TF2 player's rotation
    /// is never sent (`SendPropExclude( "DT_BaseEntity", "m_angRotation" )`, `tf_player.cpp:773`), and network angles of 30
    /// the client set survive a delta that carries only his origin (B862 round 10, Sonnet).
    /// </summary>
    [Test]
    public void Apply_ADeltaWithoutHisAngles_KeepsHisNetworkAngles()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Entered(Other);
        ClientEntity entity = list.Get(Other)!;
        entity.NetworkAngles[1] = 30f;

        Send(packets, table, new ClientFrameClock(0.2f, 0.1f, 0.2f), new DecodedEntity(Other, 1, Serial, EntityUpdateType.Delta, [Origin(5f)]));

        entity.NetworkAngles[1].ShouldBe(30f);
    }

    /// <summary>
    /// On his creation `C_BasePlayer::PostDataUpdate` also sets his `pl.v_angle` to the engine's view angles
    /// (`c_baseplayer.cpp:869-871`). He enters under a view of 30 and takes it; a delta after a view of 60 leaves it at 30.
    /// </summary>
    [TestCase(false, 30f)]
    [TestCase(true, 30f)]
    public void PostDataUpdate_HisCreation_TakesTheViewAngles(bool delta, float yaw)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(list, _ => false, animating: _ => true, player: _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        list.SetView((0f, 0f, 0f), (0f, 30f, 0f), 0.1f);
        Send(packets, table, new ClientFrameClock(0.1f, 0.1f, 0.1f), new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        list.ProcessOnDataChangedEvents(0.1f);
        if (delta)
        {
            list.SetEngineViewAngles((0f, 60f, 0f));
            Send(packets, table, new ClientFrameClock(0.2f, 0.1f, 0.2f), new DecodedEntity(Local, 1, Serial, EntityUpdateType.Delta, [Origin(5f)]));
        }

        list.LocalViewAngles.Yaw.ShouldBe(yaw);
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
    /// His eye height and his punch are blended between his commands as his origin is (`AddVar( &amp;m_vecViewOffset, … )`,
    /// `AddVar( &amp;m_Local.m_vecPunchAngle, … )`, `c_baseplayer.cpp:420-422`; B1106): ducking from 65 by 10 a command and kicked down 2 more each,
    /// halfway between the last two he is shown at 50 and -5. What he sent and what his next command starts from stays unblended.
    /// </summary>
    [Test]
    public void InterpolateServerEntities_HisEyeHeightAndHisPunch_AreShownBetweenHisCommands()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        entity.ViewOffsetZ = 65f;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.CommandSimulation = (_, _, _) => entity.PlayerNetworked.PunchAngle += new System.Numerics.Vector3(-2f, 0f, 0f);
        list.RunPrediction(new PredictedFrame(
        [
            new PredictedCommand(100, (0f, 0f, 0f), 10) { EyeHeight = 65f }, new PredictedCommand(101, (0f, 0f, 0f), 11) { EyeHeight = 55f },
            new PredictedCommand(102, (0f, 0f, 0f), 12) { EyeHeight = 45f },
        ]));
        list.InterpolationFraction = 0.5f;

        list.InterpolateServerEntities(new ClientFrameClock(2f, 0.1f, 2f), interpolate: true, extrapolate: true);

        entity.ShownViewOffset[0].ShouldBe(50f, 0.001f);
        entity.ShownPunch[0].ShouldBe(-5f, 0.001f);
        (entity.ViewOffsetZ, entity.PlayerNetworked.PunchAngle.X).ShouldBe(((float?)45f, -6f));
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
            [new PredictedCommand(100, (100f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f)), new PredictedCommand(102, (300f, 0f, 0f))]));
        list.InterpolateServerEntities(new ClientFrameClock(2f, 0.1f, 2f), interpolate: true, extrapolate: true);

        entity.Origin[0].ShouldBe(250f, 0.01f);
    }

    /// <summary>`EstimateAbsVelocity` gives the local player `GetAbsVelocity()`, which `FinishMove` wrote (`c_baseentity.cpp:5852-5864`).</summary>
    [Test]
    public void EstimateAbsVelocity_APredictedLocalPlayer_IsThePredictedVelocity()
    {
        (ClientEntityList list, _, _) = Entered(Local);

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (100f, 0f, 0f), Velocity: (320f, -5f, 2f))]));

        list.EstimateAbsVelocity(list.Get(Local)!, new ClientFrameClock(2f, 0.1f, 2f)).ShouldBe((320f, -5f, 2f));
    }

    /// <summary>A frame with no command runs no simulation, so it latches nothing and keeps the final tick (`prediction.cpp:1611-1653`).</summary>
    [Test]
    public void RunPrediction_NoCommand_LatchesNothing()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        int before = entity.OriginWatcher.Count;

        list.RunPrediction(new PredictedFrame([]));

        (entity.OriginWatcher.Count, entity.FinalPredictedTime).ShouldBe((before, (float?)null));
    }

    /// <summary>
    /// `CPrediction::_Update` restores the original data (`RestoreOriginalEntityState`, `prediction.cpp:1781-1784`) and
    /// only then runs the commands (`PerformPrediction`, `:1786`), so what the frame's prediction reads off him is what the
    /// packet left: origin and network origin 0, velocity 0, tick base 100 here, not the 100, 100, 320 and 101 the last
    /// frame's command wrote. The network origin is what <see cref="RecorderInputs"/> reads.
    /// </summary>
    [Test]
    public void RunPrediction_TheFramesPrediction_ReadsWhatThePacketLeft()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (100f, 0f, 0f), Velocity: (320f, 0f, 0f))]));
        (float Origin, float NetworkOrigin, float Velocity, int TickBase)? seen = null;

        list.RunPrediction(() =>
        {
            seen = (entity.Origin[0], entity.NetworkOrigin[0], entity.Velocity[0], entity.TickBase);
            return new PredictedFrame([]);
        });

        seen.ShouldBe((0f, 0f, 0f, 100));
    }

    /// <summary>
    /// `RunCommand` runs a command's move, then his weapons (`prediction.cpp:925-961`, B947), so each move is asked for once the weapons of
    /// the one before have run, and is told what they left: 11 leaves him at 100 with velocity 7. The next frame skips 11, which its slot
    /// answers for, and a pass that is over answers for nothing.
    /// </summary>
    [Test]
    public void RunPrediction_ACommandsMove_IsMadeAfterTheWeaponsOfTheOneBefore()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        List<string> order = [];
        PredictedFrame Moves() => new(
            new PredictedMoves(index =>
            {
                if (index >= 2)
                {
                    return null;
                }

                order.Add($"move {index} from {list.LocalAfter(index - 1)?.Origin.X} at {list.LocalAfter(index - 1)?.Velocity.X}");
                return new PredictedCommand(100 + index, (100f * (index + 1), 0f, 0f), 11 + index, (5f, 0f, 0f));
            }),
            Outstanding: 2);
        list.CommandSimulation = (_, command, _) =>
        {
            order.Add($"weapons {command.Sequence}");
            entity.Velocity[0] = 7f;
        };

        list.RunPrediction(Moves);
        order.ShouldBe(["move 0 from  at ", "weapons 11", "move 1 from 100 at 7", "weapons 12"]);
        list.LocalAfter(1).ShouldBeNull();

        order.Clear();
        list.RunPrediction(Moves);
        order.ShouldBe(["move 0 from  at ", "move 1 from 100 at 7", "weapons 12"]);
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
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f))]));

        Send(packets, table, new ClientFrameClock(2f, 0.1f, 2f), new DecodedEntity(Local, 1, 0, EntityUpdateType.Delta, [Origin(networkX)]));
        list.PostNetworkDataReceived(10, (networkX, 0f, 0f), (networkVelocityX, 0f, 0f), 101);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f)), new PredictedCommand(102, (300f, 0f, 0f), 12, (5f, 0f, 0f))]));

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
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f))]));
        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        list.RunPrediction(new PredictedFrame([new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f))]));

        list.PostNetworkDataReceived(acknowledged, (900f, 0f, 0f), (5f, 0f, 0f), 102);
        list.RunPrediction(new PredictedFrame([new PredictedCommand(102, (300f, 0f, 0f), 12, (5f, 0f, 0f))]));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 101 * Tick : entered);
    }

    /// <summary>What a command's move plays, a kart's (B1097), comes before what its weapons do (`prediction.cpp:925-961`).</summary>
    [Test]
    public void RunPrediction_AMoveThatSounds_SoundsBeforeItsWeapons()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.CommandSimulation = static (host, _, _) => host.AddOwnSound(new OwnSound(Local, string.Empty, "weapon"));

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (1f, 0f, 0f), 11) { KartSounds = ["move"] }]));

        list.OwnSounds.Select(static sound => sound.Script).ShouldBe(["move", "weapon"]);
    }

    /// <summary>A condition his move takes off him (`RemoveCond( TF_COND_LOST_FOOTING )` in `CategorizePosition`) is off him for his weapons and after.</summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void RunPrediction_AMoveThatTakesACondition_LeavesHimWithoutIt(bool takes, bool held)
    {
        const int LostFooting = 126; // TF_COND_LOST_FOOTING
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        entity.Conditions = default(PlayerConditions).With(LostFooting, set: true);
        list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        bool? seen = null;
        list.CommandSimulation = (_, _, _) => seen = entity.Conditions.Has(LostFooting);

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (1f, 0f, 0f), 11) { Conditions = takes ? default(PlayerConditions) : null }]));

        (seen, entity.Conditions.Has(LostFooting)).ShouldBe((held, held));
    }

    /// <summary>
    /// The boost stays the packet's through a skip (`tf_condition.cpp:48-55`, `:98-111`): 11's slot is older than the packet that adds or ends
    /// it, and the mover, which takes 11 up from there, hands its conditions to 12. What else the mover holds, 12 leaves on him.
    /// </summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void RunPrediction_ABoostThePacketMoves_StandsPastASkippedCommand(bool before, bool after)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        entity.Conditions = default(PlayerConditions).With(PlayerConditions.CritBoosted, before);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(() => Moves(10));

        entity.Conditions = default(PlayerConditions).With(PlayerConditions.CritBoosted, after).With(PlayerConditions.Aiming, set: true);
        list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 101);
        List<int?> ran = [];
        list.CommandSimulation = (_, command, _) => ran.Add(command.Sequence);
        list.RunPrediction(() => Moves(11));

        ran.ShouldBe([12], "the control: 11 is skipped");
        (entity.Conditions.Has(PlayerConditions.CritBoosted), entity.Conditions.Has(PlayerConditions.Aiming)).ShouldBe((after, true));

        // Two commands from the first, each move holding the conditions the one before left, as `RecorderPrediction` does.
        PredictedFrame Moves(int first)
        {
            PlayerConditions held = entity.Conditions.With(PlayerConditions.Aiming, set: true);
            return new PredictedFrame(
                new PredictedMoves(index =>
                {
                    held = list.LocalAfter(index - 1)?.Conditions ?? held;
                    return index < 2 ? new PredictedCommand(first + 90 + index, (0f, 0f, 0f), first + index) { Conditions = held } : null;
                }),
                Outstanding: 2);
        }
    }

    /// <summary>
    /// A jump is his move's own and predicted (`SetJumping`, `tf_gamemovement.cpp:1267`; `tf_player_shared.cpp:454`): a packet that agrees is no
    /// error, so 12 alone runs, and his weapons see it as the command runs. One that says he did not jump is an error, and both run.
    /// </summary>
    [TestCase(true, 1)]
    [TestCase(false, 2)]
    public void RunPrediction_AMoveThatJumps_AgreesWithThePacketThatSaysSo(bool jumped, int runs)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        List<bool> seen = [];
        list.CommandSimulation = (_, _, _) => seen.Add(entity.PlayerNetworked.Jumping);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (0f, 0f, 0f), 10) { Jumping = true }, new PredictedCommand(101, (0f, 0f, 0f), 11) { Jumping = true }]));
        seen.ShouldBe([true, true]);

        seen.Clear();
        entity.PlayerNetworked.Jumping = jumped;
        list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 101);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(101, (0f, 0f, 0f), 11) { Jumping = true }, new PredictedCommand(102, (0f, 0f, 0f), 12) { Jumping = false }]));

        (seen.Count, seen[^1], entity.PlayerNetworked.Jumping).ShouldBe((runs, false, false));
    }

    /// <summary>
    /// A move this port declines after others it made leaves those: 11 stands on him, at 100, and nothing after it runs. The loop stopped short
    /// of the outgoing command, so the final tick is not written (`prediction.cpp:1650-1653`), and the next frame skips the one that ran.
    /// </summary>
    [Test]
    public void RunPrediction_AMoveDeclinedMidway_KeepsTheCommandsBeforeIt()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(10, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        List<int?> ran = [];
        list.CommandSimulation = (_, command, _) => ran.Add(command.Sequence);
        PredictedFrame Moves() => new(
            new PredictedMoves(static index => index == 0 ? new PredictedCommand(100, (100f, 0f, 0f), 11) : null), Outstanding: 3);

        list.RunPrediction(Moves);

        ran.ShouldBe([11]);
        (entity.Origin[0], entity.PredictedFrame(0)?.Origin.X, entity.FinalPredictedTime).ShouldBe((100f, (float?)100f, (float?)null));
        list.PredictionSkip(3).ShouldBe(1);

        list.RunPrediction(Moves);
        ran.ShouldBe([11]);
        entity.Origin[0].ShouldBe(100f);
    }

    /// <summary>What a packet changes on the player beside the command it acknowledges.</summary>
    public enum Changed
    {
        Nothing,
        ConditionAdded,
        ConditionEnded,
        CritBoostAdded,
        CritBoostEnded,
        Ammo,
        NextAttack,
        Fov,
        Stun,
        Jumping,
        PunchPastTolerance,
        PunchWithin,
        PunchVelocityPastTolerance,
        PunchVelocityWithin,
        EyeHeightPastTolerance,
        EyeHeightWithin,
    }

    /// <summary>
    /// His other predicted and sent fields are compared at the acknowledgement as his origin is (`c_baseentity.cpp:4694-4709`): exact
    /// (`tf_player_shared.cpp:445-481`, `c_basecombatcharacter.cpp:192-193`, `c_baseplayer.cpp:365`), the punch within 0.125
    /// (`c_baseplayer.cpp:333-337`) and his eye height within 0.25 (`c_baseentity.cpp:505`). One that differs is an error,
    /// so 11 and 12 both run again and from the packet's value; with none the prediction's own value stands and 12 alone runs. The boost is the condition list's, in no prediction table: it is no error, and no
    /// slot's restore takes it away or gives it back.
    /// </summary>
    [TestCase(Changed.Nothing, 1, false)]
    [TestCase(Changed.ConditionAdded, 2, true)]
    [TestCase(Changed.ConditionEnded, 2, true)]
    [TestCase(Changed.CritBoostAdded, 1, true)]
    [TestCase(Changed.CritBoostEnded, 1, true)]
    [TestCase(Changed.Ammo, 2, true)]
    [TestCase(Changed.NextAttack, 2, true)]
    [TestCase(Changed.Fov, 2, true)]
    [TestCase(Changed.Stun, 2, true)]
    [TestCase(Changed.Jumping, 2, true)]
    [TestCase(Changed.PunchPastTolerance, 2, true)]
    [TestCase(Changed.PunchWithin, 1, false)]
    [TestCase(Changed.PunchVelocityPastTolerance, 2, true)]
    [TestCase(Changed.PunchVelocityWithin, 1, false)]
    [TestCase(Changed.EyeHeightPastTolerance, 2, true)]
    [TestCase(Changed.EyeHeightWithin, 1, false)]
    public void RunPrediction_APacketThatChangesAFieldOfHis_RunsAgainFromIt(Changed changed, int runs, bool taken)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        PlayerSent before = Before(changed);
        entity.PlayerNetworked = before;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f))]));

        PlayerSent packet = Apply(changed, before);
        entity.PlayerNetworked = packet;
        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        List<int?> ran = [];
        list.CommandSimulation = (_, command, _) => ran.Add(command.Sequence);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f)), new PredictedCommand(102, (300f, 0f, 0f), 12, (5f, 0f, 0f))]));

        ran.Count.ShouldBe(runs);
        entity.PlayerNetworked.ShouldBe(taken ? packet : before);
    }

    private static PlayerSent Before(Changed changed)
    {
        PlayerConditions held = default(PlayerConditions).With(PlayerConditions.Aiming, set: true);
        return new PlayerSent(
            1f, default, Conditions: changed is Changed.CritBoostEnded ? held.With(PlayerConditions.CritBoosted, set: true) : held, ViewOffsetZ: 65f);
    }

    private static PlayerSent Apply(Changed changed, PlayerSent player)
    {
        AmmoCounts ammo = default;
        ammo[1] = 20;
        return changed switch
        {
            Changed.ConditionAdded => player with { Conditions = player.Conditions.With(PlayerConditions.Urine, set: true) },
            Changed.ConditionEnded => player with { Conditions = default },
            Changed.CritBoostAdded => player with { Conditions = player.Conditions.With(PlayerConditions.CritBoosted, set: true) },
            Changed.CritBoostEnded => player with { Conditions = player.Conditions.With(PlayerConditions.CritBoosted, set: false) },
            Changed.Ammo => player with { Ammo = ammo },
            Changed.NextAttack => player with { NextAttack = 1.0001f },
            Changed.Fov => player with { Fov = 20 },
            Changed.Stun => player with { StunIndex = 0 },
            Changed.Jumping => player with { Jumping = true },
            Changed.PunchPastTolerance => player with { PunchAngle = new(0f, 0f, 0.13f) },
            Changed.PunchWithin => player with { PunchAngle = new(-0.12f, 0.12f, 0.12f) },
            Changed.PunchVelocityPastTolerance => player with { PunchVelocity = new(-0.13f, 0f, 0f) },
            Changed.PunchVelocityWithin => player with { PunchVelocity = new(0.12f, -0.12f, 0f) },
            Changed.EyeHeightPastTolerance => player with { ViewOffsetZ = 64.7f },
            Changed.EyeHeightWithin => player with { ViewOffsetZ = 65.25f },
            _ => player,
        };
    }

    private static PredictedFrame Commands(params (int Sequence, float X)[] commands)
    {
        PredictedCommand[] predicted = new PredictedCommand[commands.Length];
        for (int index = 0; index < commands.Length; index++)
        {
            predicted[index] = new PredictedCommand(commands[index].Sequence * 10, (commands[index].X, 0f, 0f), commands[index].Sequence, (5f, 0f, 0f));
        }

        return new PredictedFrame(predicted);
    }

    /// <summary>
    /// `ComputeFirstCommandToExecute` with no new world update (`prediction.cpp:1445-1462`): `skipahead` is
    /// `outgoing_command − ( incoming_acknowledged + 1 )`, at most `m_nCommandsPredicted`, so every command but the newest
    /// is restored and the newest runs again. Commands 10 and 11, first at x = 100 and 200, then 101 and 201: 10 keeps its
    /// latch and 11 takes 201. The control: after a full packet nothing counts as predicted (`OnReceivedUncompressedPacket`,
    /// `:276-283`), so both run again.
    /// </summary>
    [TestCase(false, 100f)]
    [TestCase(true, 101f)]
    public void RunPrediction_WithNoNewWorldUpdate_RunsOnlyTheNewestCommandAgain(bool fullPacket, float first)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.RunPrediction(Commands((10, 100f), (11, 200f)));

        if (fullPacket)
        {
            list.OnReceivedUncompressedPacket();
        }

        list.RunPrediction(Commands((10, 101f), (11, 201f)));

        (entity.OriginWatcher.ValuesAt(1)[0], entity.OriginWatcher.ValuesAt(0)[0]).ShouldBe((first, 201f));
    }

    /// <summary>
    /// `m_nCommandsPredicted` is zeroed by every `ComputeFirstCommandToExecute` and set only by a command that runs
    /// (`prediction.cpp:1560`, `:1648`). A packet acknowledging command 10 without error restores 11's slot and shifts
    /// (`:1471-1485`); with no command newer than 11 nothing runs, so the count is 0. The next frame, with no packet and
    /// command 12 new, skips `MIN( 1, 0 )` (`:1450-1452`) and runs 11 again from the original: it takes 202. The control:
    /// command 12 arriving with the packet runs, the count is 2, and the next frame skips 1 and runs only 12, so 11 keeps
    /// the 200 it was first latched at.
    /// </summary>
    [TestCase(false, 202f)]
    [TestCase(true, 200f)]
    public void RunPrediction_AfterAWorldUpdateThatRanNoCommand_RunsEveryCommandAgain(bool newCommand, float latched)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f), (11, 200f)));
        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);

        list.RunPrediction(newCommand ? Commands((11, 201f), (12, 300f)) : Commands((11, 201f)));
        list.RunPrediction(Commands((11, 202f), (12, 301f)));

        (entity.OriginWatcher.ChangeTimeAt(1), entity.OriginWatcher.ValuesAt(1)[0]).ShouldBe((110 * Tick, latched));
    }

    /// <summary>
    /// The slot checked is `m_nServerCommandsAcknowledged − 1` (`c_baseentity.cpp:4694`), counted from the last `_Update`,
    /// whatever filled it. Command 10 alone is predicted; a packet then acknowledges 11, two past 9, so slot 1 is checked,
    /// which no command filled and which holds what `InitPredictable` copied into every slot (`c_baseentity.cpp:4561-4585`):
    /// x = 0 at rest, tick base 100. A networked x of 500 is an error and resets the history at `100 · TI − TI`. The
    /// control: the networked state at x = 0, at rest and at tick base 100 matches the slot, so nothing resets.
    /// </summary>
    [TestCase(500f, true)]
    [TestCase(0f, false)]
    public void PostNetworkDataReceived_AnAcknowledgementPastTheCommandsPredicted_ChecksTheSlotAsAnEarlierFrameLeftIt(float networkX, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f)));

        list.PostNetworkDataReceived(11, (networkX, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((12, 300f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 99 * Tick : entered);
    }

    /// <summary>
    /// The check compares the slot's `m_vecNetworkOrigin` (`c_baseentity.cpp:519`), not its `m_vecOrigin` (`:523`, not
    /// error-checked). As above, but `InitPredictable` copies him at an origin of 500 and a network origin of 0, so slot 1
    /// holds both: a networked x of 0 matches and nothing resets, where 500 is an error (B862 round 7, Fable).
    /// </summary>
    [TestCase(0f, false)]
    [TestCase(500f, true)]
    public void PostNetworkDataReceived_ASlotWhoseOriginsDiffer_ChecksTheNetworkOrigin(float networkX, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        (entity.Origin[0], entity.NetworkOrigin[0]) = (500f, 0f);
        entity.InitPredicted();
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f)));

        list.PostNetworkDataReceived(11, (networkX, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((12, 300f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 99 * Tick : entered);
    }

    /// <summary>
    /// The error branch's `ResetLatched` is `Interp_Reset` alone (`prediction.cpp:1495-1553`, `c_baseentity.cpp:5879-5885`):
    /// it seeds his history from the origin the original's restore left (`:1783`) and moves nothing. Command 10 predicts
    /// him to 100; the packet acknowledging 10 networks 900, an error, with his origin still the predicted 100. The next
    /// frame's reset seeds 100, not the networked 900 (B862 round 8, Sonnet). The two origins are set apart by hand here; on
    /// the packet path they part for a predictable the packet omits after an acknowledgement, which `PreEntityPacketReceived`
    /// gives the slot's `m_vecOrigin` and the original's `m_vecNetworkOrigin` (`c_baseentity.cpp:4622-4631`).
    /// </summary>
    [Test]
    public void RunPrediction_AnError_SeedsTheHistoryWithoutMovingHim()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f)));
        entity.NetworkOrigin[0] = 900f;
        list.PostNetworkDataReceived(10, (900f, 0f, 0f), (0f, 0f, 0f), 101);

        list.RunPrediction(Commands((11, 200f)));

        entity.ShouldSatisfyAllConditions(
            () => entity.OriginWatcher.Count.ShouldBe(4),
            () => entity.OriginWatcher.ChangeTimeAt(3).ShouldBe(100 * Tick),
            () => entity.OriginWatcher.ValuesAt(3)[0].ShouldBe(100f));
    }

    /// <summary>
    /// `SLOT_ORIGINALDATA` holds `m_vecVelocity` (`c_baseentity.cpp:498`, saved at `:4675`), and a frame restores it
    /// (`RestoreOriginalEntityState`, `prediction.cpp:1783`): a velocity of 40 set after the packet is back at its 5 after a
    /// frame that runs nothing (B862 round 7, Fable). The slot is copied at 5, so the packet is no error and the history is
    /// not reset: the restore alone puts it back.
    /// </summary>
    [Test]
    public void RunPrediction_AFrameThatRunsNothing_RestoresTheOriginalsVelocity()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        entity.Velocity[0] = 5f;
        entity.InitPredicted();
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (5f, 0f, 0f), 100);
        entity.Velocity[0] = 40f;

        list.RunPrediction(null);

        entity.ShouldSatisfyAllConditions(
            () => entity.Velocity[0].ShouldBe(5f),
            () => entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(entered));
    }

    /// <summary>
    /// A frame that restores after an acknowledgement shifts the slots down by the commands acknowledged
    /// (`ShiftIntermediateDataForward`, `prediction.cpp:1481`; `c_baseentity.cpp:5227-5256`), so slot 0 is then command 11's.
    /// Commands 10 and 11 at x = 100 and 200; a packet acknowledges 10 exactly; the next frame runs nothing new; a packet
    /// acknowledging 11 at x = 200 is checked against slot 0 and matches. The control: at x = 900 it resets.
    /// </summary>
    [TestCase(200f, false)]
    [TestCase(900f, true)]
    public void PostNetworkDataReceived_AfterAFrameThatShiftedTheSlots_ChecksTheCommandItAcknowledges(float networkX, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f), (11, 200f)));
        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        list.RunPrediction(Commands((11, 200f)));

        list.PostNetworkDataReceived(11, (networkX, 0f, 0f), (5f, 0f, 0f), 111);
        list.RunPrediction(Commands((12, 300f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 110 * Tick : entered);
    }

    /// <summary>
    /// `m_nTickBase` is a `DEFINE_PRED_FIELD` in the send table (`c_baseplayer.cpp:403`), so the acknowledgement compares it
    /// exactly (`predictioncopy.cpp`, B949): command 10 runs at tick 100, unpaused, leaving 101 (`prediction.cpp:975-978`);
    /// a packet acknowledging it at the right origin and velocity but a tick base of 100, which a server that ran it paused
    /// networks, is an error and resets at `100 · TI − TI`. The controls: 101 matches; and a command the client ran paused
    /// leaves 100, which then matches.
    /// </summary>
    [TestCase(false, 100, true)]
    [TestCase(false, 101, false)]
    [TestCase(true, 100, false)]
    public void PostNetworkDataReceived_ATickBaseOtherThanThePredictedOne_IsAnError(bool ranPaused, int networkTickBase, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f), Paused: ranPaused)]));

        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), networkTickBase);
        list.RunPrediction(Commands((11, 200f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 99 * Tick : entered);
    }

    /// <summary>
    /// `CPrediction::PostNetworkDataReceived` adds each packet's count to `m_nServerCommandsAcknowledged` and checks while
    /// the sum is above 0 (`prediction.cpp:434`, `:473`; `c_baseentity.cpp:4672`), and only `_Update` zeroes it (`:1562`).
    /// Two packets before one: the first acknowledges 10 exactly, the second nothing new, but it is still checked against
    /// 10's slot, so x = 900 resets. The control: the second at 10's x resets nothing.
    /// </summary>
    [TestCase(900f, true)]
    [TestCase(100f, false)]
    public void PostNetworkDataReceived_ASecondPacketAcknowledgingNothingNew_IsStillChecked(float secondX, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f), (11, 200f)));

        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        list.PostNetworkDataReceived(10, (secondX, 0f, 0f), (5f, 0f, 0f), 101);
        list.RunPrediction(Commands((11, 200f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 100 * Tick : entered);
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
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f))]));

        list.PostNetworkDataReceived(10, (900f, 0f, 0f), (5f, 0f, 0f), 101);
        list.PostNetworkDataReceived(11, (secondX, 0f, 0f), (5f, 0f, 0f), 102);
        list.RunPrediction(new PredictedFrame([new PredictedCommand(102, (300f, 0f, 0f), 12, (5f, 0f, 0f))]));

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
        list.ProcessOnDataChangedEvents(0.1f);
        other.Predictable = predictable;
        int before = other.OriginWatcher.Count;

        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f), 11, (5f, 0f, 0f))]));

        (other.OriginWatcher.Count - before, other.OriginWatcher.ChangeTimeAt(0)).ShouldBe((added, newest));

        // And has its `OnDataChanged` with no packet of its own (`prediction.cpp:1255-1258`; B1095).
        other.DataChangeEventQueued.ShouldBe(predictable);

        // The recorder is queued too, so a packet read after this runs no `OnPreDataChanged`: he thinks at his command's time (`c_tf_player.cpp:6149-6152`).
        ClientEntity him = list.Get(Local)!;
        ClientEntityList.PreDataUpdate(him, created: false, 5f);
        him.SharedThinkTime.ShouldBe(101 * Tick);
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

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f))]));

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

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f))]));

        (entity.WatcherOf(entity.Angles)!.ValuesAt(0)[1], entity.Angles[1]).ShouldBe((12f, 30f));
    }

    /// <summary>
    /// With no command to run `PerformPrediction` still returns true (`prediction.cpp:1692-1695`), so `_Update` still sets
    /// the view angles after the restore (`:1790-1791`): yaw 12 when the packet ended, 30 in the view, he ends at 30.
    /// </summary>
    [Test]
    public void RunPrediction_NoCommandAfterTheRestore_StillEndsAtTheEnginesViewAngles()
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        entity.Angles[1] = 12f;
        list.PostNetworkDataReceived(1, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.SetView((0f, 0f, 0f), (0f, 30f, 0f), 0.1f);

        list.RunPrediction(new PredictedFrame([]));

        entity.Angles[1].ShouldBe(30f);
    }

    /// <summary>The newest latch of his origin at <paramref name="time"/>.</summary>
    private static float LatchedAt(ClientEntity entity, float time)
    {
        for (int index = 0; index < entity.OriginWatcher.Count; index++)
        {
            if (BitConverter.SingleToInt32Bits(entity.OriginWatcher.ChangeTimeAt(index)) == BitConverter.SingleToInt32Bits(time))
            {
                return entity.OriginWatcher.ValuesAt(index)[0];
            }
        }

        throw new InvalidOperationException($"no latch at {time}");
    }

    /// <summary>
    /// `skipahead` is `outgoing_command − ( incoming_acknowledged + 1 )` (`prediction.cpp:1448-1450`), not the commands the
    /// loop can reach, which stops at `i ≥ MULTIPLAYER_BACKUP` (`:1620`). 89 commands run, 0 to 88 at x = their index; with
    /// 91 outstanding and nothing new acknowledged the next frame skips `MIN( 90, 89 )`, so its `i` starts at 90 and nothing
    /// runs: he keeps the slot the restore put back (`RestoreEntityToPredictedFrame( skipahead - 1 )`, `:1455`), at 88 moving
    /// at 5, and the final tick stays 189 (`:1650-1653`). The control: 89 outstanding skips 88 and runs command 88 again, at
    /// 1088 moving at 6, and the final tick is its 190.
    /// </summary>
    [TestCase(91, 88f, 5f, 189)]
    [TestCase(89, 1088f, 6f, 190)]
    public void RunPrediction_MoreOutstandingThanTheBackupHolds_SkipsByTheOutgoingCommand(int outstanding, float x, float speed, int finalTick)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        PredictedCommand[] first = new PredictedCommand[89];
        PredictedCommand[] again = new PredictedCommand[89];
        for (int index = 0; index < 89; index++)
        {
            first[index] = new PredictedCommand(100 + index, (index, 0f, 0f), 10 + index, (5f, 0f, 0f));
            again[index] = new PredictedCommand(101 + index, (1000 + index, 0f, 0f), 10 + index, (6f, 0f, 0f));
        }

        list.RunPrediction(new PredictedFrame(first));
        entity.Velocity[0] = 40f;
        list.RunPrediction(new PredictedFrame(again, outstanding));

        entity.ShouldSatisfyAllConditions(
            () => entity.Origin[0].ShouldBe(x),
            () => entity.Velocity[0].ShouldBe(speed),
            () => entity.FinalPredictedTime.ShouldBe(finalTick * Tick));
    }

    /// <summary>
    /// A loop that runs a command and then finds the next missing (`if ( !cmd ) break;`, `prediction.cpp:1624-1628`) never
    /// reaches the outgoing command, so `m_nFinalPredictedTick` keeps what it was (`:1650-1653`): one command read of two
    /// outstanding leaves the final time unset, as it entered. The control: one of one is the outgoing, and the time is 101
    /// ticks.
    /// </summary>
    [TestCase(2, false)]
    [TestCase(1, true)]
    public void RunPrediction_ALoopEndedByAMissingCommand_KeepsTheFinalTick(int outstanding, bool reached)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);

        list.RunPrediction(new PredictedFrame([new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f))], outstanding));

        entity.FinalPredictedTime.ShouldBe(reached ? 101 * Tick : null);
    }

    /// <summary>
    /// The loop breaks past the outgoing command (`current_command > outgoing_command`, `prediction.cpp:1617-1618`), so a
    /// frame holding two commands with one outstanding runs the first alone: he ends at 100, moving at 5, his tick base after
    /// it 101 (`:1650-1653`), each what the command that ran left. The control: two outstanding run both, and he ends at
    /// 200, moving at 7, at 102.
    /// </summary>
    [TestCase(1, 100f, 5f, 101)]
    [TestCase(2, 200f, 7f, 102)]
    public void RunPrediction_ACommandPastTheOutgoing_DoesNotRun(int outstanding, float x, float speed, int finalTick)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);

        list.RunPrediction(new PredictedFrame(
            [new PredictedCommand(100, (100f, 0f, 0f), 10, (5f, 0f, 0f)), new PredictedCommand(101, (200f, 0f, 0f), 11, (7f, 0f, 0f))],
            outstanding));

        (entity.Origin[0], entity.Velocity[0], entity.FinalPredictedTime).ShouldBe((x, speed, finalTick * Tick));
    }

    /// <summary>
    /// The shift's `skipahead` is `m_nCommandsPredicted − m_nServerCommandsAcknowledged` (`prediction.cpp:1485`), which an
    /// acknowledgement that goes back takes past 89: 89 predicted and −1 acknowledged start `i` at 91, so `PerformPrediction`
    /// returns false (`:1692-1695`) and `_Update` returns before the view angles (`:1787-1791`). He keeps the rotation the
    /// shift's restore put back (`:1478`): slot 88's, which the first frame's commands stored from the original that frame
    /// restored (`:1783`), 0, as these commands write no `m_angRotation` (`:937` sets only the view angles; a moving taunt's
    /// `SetTauntYaw` would), under a view of 45. The control: a packet acknowledging nothing new skips at most 89, and he
    /// ends at 45. When the first packet carried his delta under a view of 20, `C_BasePlayer::PostDataUpdate` set his
    /// rotation to the view first (`c_baseplayer.cpp:883`), so the original, slot 88 and the shift's restore hold 20. Before
    /// that delta a frame ran its pass with the network angles restored to the original's 0, as no view had written them
    /// when it was saved; his delta's `MoveToLastReceivedPosition` copies that 0, and only the write puts the view back.
    /// </summary>
    [TestCase(8, false, 0f)]
    [TestCase(9, false, 45f)]
    [TestCase(8, true, 20f)]
    [TestCase(9, true, 45f)]
    public void RunPrediction_AShiftPastTheBackup_LeavesHisAngles(int acknowledged, bool delta, float yaw)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        PredictedCommand[] commands = new PredictedCommand[89];
        for (int index = 0; index < 89; index++)
        {
            commands[index] = new PredictedCommand(100 + index, (index, 0f, 0f), 10 + index, (5f, 0f, 0f));
        }

        if (delta)
        {
            list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
            list.SetView((0f, 0f, 0f), (0f, 20f, 0f), 0.1f);
            list.RunPrediction(null);
            list.PostDataUpdate(entity, created: false, new ClientFrameClock(0.1f, Tick, 0.1f));
        }

        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.SetView((0f, 0f, 0f), (0f, 30f, 0f), 0.1f);
        list.RunPrediction(new PredictedFrame(commands));
        list.PostNetworkDataReceived(acknowledged, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.SetView((0f, 0f, 0f), (0f, 45f, 0f), 0.1f);

        list.RunPrediction(new PredictedFrame(commands, 98 - acknowledged));

        entity.Angles[1].ShouldBe(yaw);
    }

    /// <summary>
    /// A `cl_predict` change zeroes both counts in `PostNetworkDataReceived` (`prediction.cpp:578-588`). Commands 10 to 12
    /// run; prediction goes off for a packet acknowledging 10 and back on for one acknowledging 11; the next frame finds no
    /// acknowledgement counted, skips `MIN( 1, 0 )` and runs command 11 again from the original: 11 takes 201. The control:
    /// with prediction on throughout, two acknowledged of three predicted restore the slots and run only 12, so 11 keeps 200.
    /// </summary>
    [TestCase(true, 201f)]
    [TestCase(false, 200f)]
    public void PostNetworkDataReceived_APredictionToggle_ZeroesTheCounts(bool toggles, float latched)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f), (11, 200f), (12, 300f)));

        if (toggles)
        {
            list.ClientPredicts = false;
            list.PreEntityPacketReceived(10);
        }

        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        list.ClientPredicts = true;
        list.PostNetworkDataReceived(11, (200f, 0f, 0f), (5f, 0f, 0f), 111);
        list.RunPrediction(Commands((11, 201f), (12, 301f)));

        LatchedAt(entity, 110 * Tick).ShouldBe(latched);
    }

    /// <summary>
    /// `ShiftIntermediateDataForward` moves the slots' POINTERS (`c_baseentity.cpp:5227-5256`). An acknowledgement that goes
    /// back one gives a count of −1, which passes `m_nServerCommandsAcknowledged &lt;= nPredictedLimit` (`prediction.cpp:1474`):
    /// the shift saves nothing, and its second loop copies slot 0's pointer up, `[ 1 ] = [ 0 ]` then `[ 2 ] = [ 1 ]`, so
    /// slots 0 to 2 are one buffer. Commands 10 and 11 run, then 11 and 12 after 10 is acknowledged; a packet acknowledging 9
    /// shifts by −1; command 10 then runs into slot 0 at 700, which slot 1 now shares. A packet acknowledging 11, two past
    /// 9, is checked against slot 1: at 700 it matches. The control: at 200, the value slot 1 held before the shift, resets.
    /// </summary>
    [TestCase(700f, false)]
    [TestCase(200f, true)]
    public void RunPrediction_AnAcknowledgementThatGoesBack_SharesTheSlotsItShifts(float networkX, bool reset)
    {
        (ClientEntityList list, _, _) = Entered(Local);
        ClientEntity entity = list.Get(Local)!;
        float entered = entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1);
        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 100);
        list.RunPrediction(Commands((10, 100f), (11, 200f)));
        list.PostNetworkDataReceived(10, (100f, 0f, 0f), (5f, 0f, 0f), 101);
        list.RunPrediction(Commands((11, 200f), (12, 300f)));

        list.PostNetworkDataReceived(9, (0f, 0f, 0f), (0f, 0f, 0f), 101);
        list.RunPrediction(Commands((10, 100f), (11, 200f)));
        list.RunPrediction(Commands((10, 700f)));
        list.PostNetworkDataReceived(11, (networkX, 0f, 0f), (5f, 0f, 0f), 101);
        list.RunPrediction(Commands((12, 800f)));

        entity.OriginWatcher.ChangeTimeAt(entity.OriginWatcher.Count - 1).ShouldBe(reset ? 100 * Tick : entered);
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

    /// <summary>
    /// `C_BaseEntity::PostDataUpdate` calls `CheckInitPredictable` too (`c_baseentity.cpp:2622`), so a TF weapon, eligible
    /// from its constructor (`tf_weaponbase.cpp:289`), is predictable at the end of the packet that creates it with its
    /// owner, before any `OnDataChanged` (B959). Its owner is not: he is eligible only from his own `OnDataChanged`
    /// (`c_baseplayer.cpp:1017-1020`), so his `PostDataUpdate` check returns at `:2686-2697`. The controls: a weapon of
    /// another player, and one whose owner has not arrived, so its owner handle names nobody.
    /// </summary>
    [TestCase(true, Local, true)]
    [TestCase(true, Other, false)]
    [TestCase(false, Local, false)]
    public void PostDataUpdate_ATfWeaponCreatedInAPacket_IsPredictableOnlyWhenHeArrivedAndOwnsIt(
        bool withHim, int owner, bool predictable)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClientPredicts = true, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(
            list, _ => false, animating: _ => true, player: state => state.ClassId == 1, tfWeapon: state => state.ClassId == 2);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedProperty ownerHandle = new(
            1, new FlatProperty(new SendProperty(SendPropType.Int, "m_hOwner", 0, string.Empty, 0f, 0f, 21, 0), "DT_BaseCombatWeapon", null),
            PropertyValue.FromInt(owner | (Serial << EntityState.EdictBitCount)));
        DecodedEntity weapon = new(10, 2, Serial, EntityUpdateType.Enter, [Origin(0f), ownerHandle]);
        DecodedEntity[] entities = withHim
            ? [new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]), new DecodedEntity(Other, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]), weapon]
            : [weapon];
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, new ClientFrameClock(0.1f, 0.1f, 0.1f));

        (list.Get(10)!.Predictable, list.Get(Local)?.Predictable ?? false).ShouldBe((predictable, false));
    }

    /// <summary>
    /// The frame before he is predictable (B958): his weapon already is (B959), and nothing in `_Update` or
    /// `PerformPrediction` asks about him (`prediction.cpp:1742-1788`, `:1570-1698`), so the pass runs. `RunSimulation`
    /// simulates only predictables (`:1223-1273`), but a weapon he carries has him as its move parent, and
    /// `CBaseEntity::PhysicsSimulate` simulates the parent first (`physics_main_shared.cpp:1794-1797`): his
    /// `C_BasePlayer::PhysicsSimulate` runs his command (`c_baseplayer.cpp:2381`) unless he was already simulated this
    /// tick (`:2351-2355`). `RunSimulation` resets that guard only on predictables (`:1213-1220`), so of the frame's two
    /// commands only the first moves him. The control: a weapon with no move parent simulates alone, and he does not move.
    /// Both walk the two commands, so `m_nCommandsPredicted` is 2 (`:1648`) and caps the next frame's `skipahead`
    /// (`:1450-1452`): with three outstanding and none acknowledged, it skips two.
    /// </summary>
    [TestCase(true, 100f, new[] { 1 })]
    [TestCase(false, 0f, new int[0])]
    public void RunPrediction_BeforeHeIsPredictable_RunsHisFirstCommandOnlyThroughACarriedWeapon(
        bool carried, float x, int[] simulated)
    {
        (ClientEntityList list, ClientEntity him, ClientEntity weapon) = HisWindow(carried, null);
        List<int> ran = [];
        list.CommandSimulation = (_, command, _) => ran.Add(command.Sequence ?? -1);

        list.RunPrediction(Commands((1, 100f), (2, 200f)));

        (him.Predictable, weapon.Predictable, him.Origin[0]).ShouldBe((false, true, x));
        ran.ShouldBe(simulated);
        list.PredictionSkip(3).ShouldBe(2);
    }

    /// <summary>
    /// His guard compares `gpGlobals->tickcount` (`c_baseplayer.cpp:2351-2355`), which prediction never sets, so it holds
    /// across passes (B958): a host frame calls `CL_RunPrediction` before each delta packet and again after its ticks, all
    /// before his `OnDataChanged`. A second pass at the same tick runs nothing of his; one at the next tick runs its first
    /// walked command, here the third, after the first pass's three set `skipahead` to two (`:1450-1452`). Nothing restores
    /// him, so each runs at the tick base the last left (`:1635`), one past it after (`:975-978`), from his networked 0, and
    /// not past it for a paused command. The engine's "never simulated" is -1 in band (`c_baseentity.cpp:943`), so at a
    /// tick count of -1 the guard holds before he has run at all.
    /// </summary>
    [TestCase(4, 4, false, new[] { 1 }, 1)]
    [TestCase(4, 5, false, new[] { 1, 3 }, 2)]
    [TestCase(4, 5, true, new[] { 1, 3 }, 0)]
    [TestCase(-1, -1, false, new int[0], 0)]
    public void RunPrediction_ASecondPassBeforeHeIsPredictable_RunsHimOnlyAtANewTick(
        int firstTickCount, int secondTickCount, bool paused, int[] simulated, int tickBase)
    {
        PredictedFrame frame = Commands((1, 100f), (2, 200f), (3, 300f));
        frame = frame with { Commands = frame.Commands.Select(command => command with { Paused = paused }).ToList() };
        (ClientEntityList list, ClientEntity him, _) = HisWindow(true, (_, _, _) => frame);
        List<int> ran = [];
        List<float> times = [];
        list.CommandSimulation = (_, command, _) =>
        {
            ran.Add(command.Sequence ?? -1);
            times.Add(command.ChangeTime(Tick));
        };

        list.RunPrediction(5, firstTickCount);
        list.RunPrediction(5, secondTickCount);

        ran.ShouldBe(simulated);
        times.ShouldBe(simulated.Select((_, index) => paused ? 0f : index * Tick));
        (him.TickBase, him.FinalPredictedTime ?? -1f).ShouldBe((tickBase, tickBase * Tick));
    }

    /// <summary>
    /// `CheckInitPredictable` returns without a local player (`c_baseentity.cpp:2681-2684`). A view model's `m_hOwner` is
    /// read as a slot, unresolved, so it names him before his entity has arrived. The control: with him there, it is
    /// predictable from its `OnDataChanged` (`c_baseviewmodel.cpp:484`).
    /// </summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void OnDataChanged_AViewModelOfHis_IsPredictableOnlyOnceHeExists(bool withHim, bool predictable)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClientPredicts = true, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(
            list, _ => false, animating: _ => true, player: state => state.ClassId == 1, viewModel: state => state.ClassId == 4);
        EntityStateTable table = new(EntityBaselines.None);
        ClientFrameClock clock = new(0.1f, 0.1f, 0.1f);
        if (withHim)
        {
            Send(packets, table, clock, new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        }

        DecodedProperty ownerHandle = new(
            1, new FlatProperty(new SendProperty(SendPropType.Int, "m_hOwner", 0, string.Empty, 0f, 0f, 21, 0), EntityState.ViewModelTable, null),
            PropertyValue.FromInt(Local | (Serial << EntityState.EdictBitCount)));
        Send(packets, table, clock, new DecodedEntity(10, 4, Serial, EntityUpdateType.Enter, [Origin(0f), ownerHandle]));
        list.ProcessOnDataChangedEvents(0.1f);

        list.Get(10)!.Predictable.ShouldBe(predictable);
    }

    /// <summary>
    /// `CTFWeaponBase::OnDataChanged` shuts a predictable weapon down once `ShouldPredict` fails (`tf_weaponbase.cpp:3509-3512`):
    /// an owner that is no longer the local player (`:3433-3441`). The control: the same update with him still the owner.
    /// </summary>
    [TestCase(Local, true)]
    [TestCase(Other, false)]
    public void OnDataChanged_AWeaponOfHisGivenAnotherOwner_StaysPredictableOnlyWhileHis(int newOwner, bool predictable)
    {
        ClientEntityList list = new(_ => true) { LocalPlayer = Local, ClientPredicts = true, IntervalPerTick = Tick };
        ClientEntityPackets packets = new(
            list, _ => false, animating: _ => true, player: state => state.ClassId == 1, tfWeapon: state => state.ClassId == 2);
        EntityStateTable table = new(EntityBaselines.None);
        ClientFrameClock clock = new(0.1f, 0.1f, 0.1f);
        Send(packets, table, clock, new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        Send(packets, table, clock, new DecodedEntity(Other, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]));
        Send(packets, table, clock, new DecodedEntity(10, 2, Serial, EntityUpdateType.Enter, [Origin(0f), OwnerHandle(Local)]));
        list.ProcessOnDataChangedEvents(0.1f);
        bool before = list.Get(10)!.Predictable;

        Send(packets, table, clock, new DecodedEntity(10, 2, Serial, EntityUpdateType.Delta, [Origin(1f), OwnerHandle(newOwner)]));
        list.ProcessOnDataChangedEvents(0.2f);

        (before, list.Get(10)!.Predictable, list.Get(10)!.PredictedFrame(0) is not null).ShouldBe((true, predictable, predictable));
    }

    private static DecodedProperty OwnerHandle(int owner) => new(
        1, new FlatProperty(new SendProperty(SendPropType.Int, "m_hOwner", 0, string.Empty, 0f, 0f, 21, 0), "DT_BaseCombatWeapon", null),
        PropertyValue.FromInt(owner | (Serial << EntityState.EdictBitCount)));

    /// <summary>
    /// The frame he and a TF weapon of his arrive in, before his `OnDataChanged`: the weapon predictable (B959), he not, and
    /// the weapon's move parent him when <paramref name="carried"/>.
    /// </summary>
    private static (ClientEntityList List, ClientEntity Him, ClientEntity Weapon) HisWindow(
        bool carried, Func<int, CommandBuffer, ClientEntityList, PredictedFrame?>? prediction)
    {
        ClientEntityList list = new(_ => true)
        {
            LocalPlayer = Local, ClientPredicts = true, IntervalPerTick = Tick, LocalPrediction = prediction,
        };
        ClientEntityPackets packets = new(
            list, _ => false, animating: _ => true, player: state => state.ClassId == 1, tfWeapon: state => state.ClassId == 2);
        EntityStateTable table = new(EntityBaselines.None);
        DecodedEntity[] entities =
        [
            new DecodedEntity(Local, 1, Serial, EntityUpdateType.Enter, [Origin(0f)]),
            new DecodedEntity(10, 2, Serial, EntityUpdateType.Enter, [Origin(0f), OwnerHandle(Local)]),
        ];
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, new ClientFrameClock(0.1f, 0.1f, 0.1f));
        ClientEntity him = list.Get(Local)!;
        ClientEntity weapon = list.Get(10)!;
        weapon.MoveParent = carried ? him : null;
        return (list, him, weapon);
    }
}
