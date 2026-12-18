using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Prediction's inputs as the demo player reads them (D283 group E, finding 118): each `dem_usercmd` into
/// `m_pCommands[ sequence % MULTIPLAYER_BACKUP ]` (`in_main.cpp:1313-1319`, `c_baseentity.h:109`), which `GetUserCmd`
/// answers only while the slot still holds that sequence (`:1399-1410`), and each packet's acknowledgement as it is read
/// (`CDemoPlayer::ReadPacket`, engine.dll `0x180072ee0`).
/// </summary>
public sealed class CommandBufferConformanceTests
{
    private static RecordedUserCommand Command(int tick, int sequence) =>
        new(tick, sequence, new UserCommand(sequence, tick, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));

    /// <summary>
    /// `cmd->hasbeenpredicted` is on the command in its slot (`prediction.cpp:1632`, `:1675`), and a command decoded into
    /// the slot starts from `nullcmd` (`in_main.cpp:1313-1319`). So after 5000 is predicted, 5000 is predicted and a lower
    /// sequence is not, even one in the same slot; and 5000 read again is not, as a sequence restart after a new level
    /// would read it. A high-water mark would answer every one but the first the other way.
    /// </summary>
    [Test]
    public void HasBeenPredicted_AfterOneIsPredicted_HoldsOnlyForThatCommandUntilItIsReadAgain()
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, 5000));
        buffer.MarkPredicted(5000, paused: false);
        (bool, bool, bool) before = (
            buffer.HasBeenPredicted(5000), buffer.HasBeenPredicted(100), buffer.HasBeenPredicted(5000 - CommandBuffer.MultiplayerBackup));

        buffer.ReadUserCmd(Command(2, 5000));

        (before, buffer.HasBeenPredicted(5000)).ShouldBe(((true, false, false), false));
    }

    /// <summary>
    /// A slot keeps the pause its command last ran at (B949), so a later frame that restores it runs it as it ran: until
    /// the command is read again, which starts the slot from `nullcmd` (`in_main.cpp:1313-1319`), unpredicted.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void RanPaused_AfterOneIsPredicted_HoldsItsPauseUntilItIsReadAgain(bool paused)
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, 5000));
        buffer.MarkPredicted(5000, paused);
        bool before = buffer.RanPaused(5000);

        buffer.ReadUserCmd(Command(2, 5000));

        (before, buffer.RanPaused(5000)).ShouldBe((paused, false));
    }

    /// <summary>
    /// `PerformPrediction` runs each command at this frame's `m_bEnginePaused` (`prediction.cpp:1714`, B949): the host's
    /// ring takes the pause each predicted command ran at.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void RunFrame_APredictedCommand_MarksTheRingWithItsPause(bool paused)
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        ReadOnlyMemory<byte> file = demo;
        List<int> predicted = [];
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) =>
                {
                    RecordedUserCommand[] outstanding =
                        [.. input.Commands.Where(command => input.Packets.Count == 0 || command.Sequence > input.Packets[^1].Acknowledged)];
                    predicted.AddRange(outstanding.Select(command => command.Sequence));
                    return new PredictedFrame([.. outstanding.Select(command => new PredictedCommand(
                        command.Sequence - 4900, (4f * (command.Sequence - 4900), 100f, 0f), command.Sequence,
                        (0f, 300f, 0f), Paused: paused))]);
                },
            });

        while (host.PlaybackTick < 105)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        predicted.ShouldNotBeEmpty();
        int last = predicted[^1];
        (host.Input.HasBeenPredicted(last), host.Input.RanPaused(last)).ShouldBe((true, paused));
    }

    [Test]
    public void Get_ASequenceANewerCommandOverwrote_IsNull()
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, 10));
        buffer.ReadUserCmd(Command(2, 10 + CommandBuffer.MultiplayerBackup));

        (buffer.Get(10), buffer.Get(10 + CommandBuffer.MultiplayerBackup)?.Sequence, buffer.LastOutgoing)
            .ShouldBe((null, 100, 100));
    }

    /// <summary>
    /// `GetUserCmd` compares the DECODED `command_number` (`in_main.cpp:1405`), and `DecodeUserCmdFromBuffer` decodes from
    /// `nullcmd` (`:1315-1318`), so a command the writer left unnumbered is number 1 (`usercmd.cpp:211`) and answers no
    /// other sequence. The control: the same command numbered as its sequence is answered.
    /// </summary>
    /// <param name="number">The decoded command number; null for one the writer omitted.</param>
    /// <param name="answered">Whether `GetUserCmd( 10 )` answers it.</param>
    [TestCase(10, true)]
    [TestCase(null, false)]
    [TestCase(11, false)]
    public void Get_ACommandNumberedOtherThanItsSequence_IsNull(int? number, bool answered)
    {
        CommandBuffer buffer = new();
        RecordedUserCommand read = Command(1, 10);
        buffer.ReadUserCmd(read with { Command = read.Command with { RawCommandNumber = number } });

        (buffer.Get(10) is not null).ShouldBe(answered);
    }

    /// <summary>
    /// `GetUserCmd` looks at the slot and the decoded number only (`in_main.cpp:1401-1405`): a command read as sequence 100
    /// sits in slot 10, and numbered 10 it answers for 10. The control: numbered 100, it does not.
    /// </summary>
    /// <param name="number">Its decoded number.</param>
    /// <param name="answered">Whether `GetUserCmd( 10 )` answers it.</param>
    [TestCase(10, true)]
    [TestCase(100, false)]
    public void Get_ACommandReadAsAnotherSequence_IsAnsweredByItsNumberAlone(int number, bool answered)
    {
        CommandBuffer buffer = new();
        RecordedUserCommand read = Command(1, 10 + CommandBuffer.MultiplayerBackup);
        buffer.ReadUserCmd(read with { Command = read.Command with { RawCommandNumber = number } });

        (buffer.Get(10) is not null).ShouldBe(answered);
    }

    /// <summary>A negative sequence, which no engine writes and a damaged demo can carry, lands in a slot rather than throwing.</summary>
    [Test]
    public void Get_ANegativeSequence_IsHeldInItsSlot()
    {
        CommandBuffer buffer = new();
        buffer.ReadUserCmd(Command(1, -5));

        buffer.Get(-5).ShouldNotBeNull().Sequence.ShouldBe(-5);
    }

    /// <summary>
    /// A slot never written is the zeroed `CUserCmd` the buffer was allocated with (`in_main.cpp:1652`; `Reset`,
    /// `usercmd.h:41-43`): it answers sequence 0, whose number it holds. The control: 90 shares the slot and is refused.
    /// </summary>
    /// <param name="sequence">The sequence asked for.</param>
    /// <param name="answered">Whether a command is answered.</param>
    [TestCase(0, true)]
    [TestCase(90, false)]
    public void Get_AnUnwrittenSlot_AnswersSequenceZeroAlone(int sequence, bool answered) =>
        (new CommandBuffer().Get(sequence)?.Command == new UserCommand(0, 0, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0))
            .ShouldBe(answered);

    /// <summary>
    /// A cache is not state: two buffers that read the same, one of whose lists was asked for, digest alike, and a copy
    /// carries no list (`StateCopy.Digest`, the check that a window left its checkpoint unchanged).
    /// </summary>
    [Test]
    public void Digest_ABufferWhoseListsWereRead_IsTheUnreadOnes()
    {
        CommandBuffer read = new();
        CommandBuffer unread = new();
        foreach (CommandBuffer buffer in new[] { read, unread })
        {
            buffer.ReadPacket(1, 5);
            buffer.ReadUserCmd(Command(1, 6));
        }

        _ = (read.Commands, read.Packets);

        HashSet<object> share = [];
        StateCopy.Digest(read, share).ShouldBe(StateCopy.Digest(unread, share));
    }

    /// <summary>`CL_RunPrediction` reads the client's own `cl` (engine.dll `0x180092710`): the host hands prediction its own buffer.</summary>
    [Test]
    public void RunFrame_ThePrediction_IsHandedTheHostsOwnInput()
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        ReadOnlyMemory<byte> file = demo;
        CommandBuffer? handed = null;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) =>
                {
                    handed = input;
                    return null;
                },
            });

        // He is predictable from the first frame's `OnRenderStart`, after its prediction (`cdll_client_int.cpp:2194`), so
        // the second frame is the first to predict.
        host.RunFrame(host.IntervalPerTick);
        host.RunFrame(host.IntervalPerTick);

        handed.ShouldBeSameAs(host.Input);
    }

    /// <summary>
    /// A frame reading one delta predicts twice (B862). First, `CL_PreprocessEntities` runs `CL_RunPrediction` before the
    /// delta's entities: `NET_IsMultiplayer()` holds while a client plays a demo (engine.dll `0x1800881c0`; the flag read
    /// 1 live during `playdemo` on 2026-12-15). That pass reads `last_command_ack`, which only `PacketEnd` moves to the
    /// packet's `command_ack` (`0x1801f9010`), so it holds the previous packet's acknowledgement. The frame's own pass
    /// comes after, at the new one. Each packet here acknowledges one command more than the last.
    /// </summary>
    [Test]
    public void RunFrame_AFrameReadingADelta_PredictsBeforeItsEntitiesAtThePreviousAcknowledgement()
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        ReadOnlyMemory<byte> file = demo;
        List<int> acknowledged = [];
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) =>
                {
                    acknowledged.Add(input.Packets.Count > 0 ? input.Packets[^1].Acknowledged : -1);
                    return null;
                },
            });

        while (host.PlaybackTick < 105)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        acknowledged.Clear();
        host.RunFrame(host.IntervalPerTick);

        acknowledged.Count.ShouldBe(2);
        acknowledged[0].ShouldBe(acknowledged[1] - 1);
    }

    /// <summary>
    /// `CClientState::PacketEnd` hands the packet's `command_ack` to `CPrediction::PostNetworkDataReceived` (engine.dll
    /// `0x1801f9010`, B862). Prediction here predicts every buffered usercmd past the last acknowledgement, as
    /// `PerformPrediction` runs them from `incoming_acknowledged + 1` (`prediction.cpp:1611-1628`), at the state the packet acknowledging it will
    /// network — the recorder at (4·tick, 100, 0), velocity (0, 300, 0), the packet at tick t acknowledging the command written
    /// at t − 1, his tick base after it t + 1001 (`c_baseplayer.cpp:403`, B949; clock 1000 ticks ahead of the packets so the
    /// reset's stamp is no packet's) — or one unit off along X. Off, the next frame resets his history at the networked tick
    /// base times the interval less one interval (`prediction.cpp:1495-1553`, `interpolatedvar.h:740-752`); exact, it never
    /// does.
    /// </summary>
    [TestCase(1f, true)]
    [TestCase(0f, false)]
    public void RunFrame_APacketAcknowledgingAMispredictedCommand_ResetsTheRecordersHistory(float offX, bool reset)
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120, recorderTickBaseLead: 1001));
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false)
            {
                LocalPrediction = (_, input, _) => new PredictedFrame(
                    [.. input.Commands.Where(command => input.Packets.Count == 0 || command.Sequence > input.Packets[^1].Acknowledged).Select(command => new PredictedCommand(
                        command.Sequence - 3900,
                        ((4f * (command.Sequence - 4900)) + offX, 100f, 0f),
                        command.Sequence,
                        (0f, 300f, 0f)))]),
            });

        bool resetSeen = false;
        for (int frame = 0; frame < 115 && !host.Stopped; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            ClientEntity recorder = host.Entities!.Get(1)!;
            // `Interp_Reset` leaves three entries at its one time (`interpolatedvar.h:740-752`); a latch leaves one.
            for (int entry = 2; entry < recorder.OriginWatcher.Count; entry++)
            {
                int at = BitConverter.SingleToInt32Bits(recorder.OriginWatcher.ChangeTimeAt(entry));
                resetSeen |= recorder.OriginWatcher.ChangeTimeAt(entry) > 1000 * host.IntervalPerTick &&
                    BitConverter.SingleToInt32Bits(recorder.OriginWatcher.ChangeTimeAt(entry - 1)) == at &&
                    BitConverter.SingleToInt32Bits(recorder.OriginWatcher.ChangeTimeAt(entry - 2)) == at;
            }
        }

        resetSeen.ShouldBe(reset);
    }

    /// <summary>
    /// `sv_client_predict 0` read at tick 105 turns `cl_predict` off (`cdll_bounded_cvars.cpp:36-48`), and the next delta's
    /// `CL_PreprocessEntities` (engine.dll `0x1800881c0`) shuts the predictables down (`prediction.cpp:304-310`, B862): by
    /// tick 112 the recorder is no longer predicted. The control: without it he still is.
    /// </summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void RunFrame_AServerTurningPredictionOff_ShutsTheRecorderDown(bool turnedOff, bool predictable)
    {
        ReadOnlyMemory<byte> input = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 120));
        List<DemoCommand> commands = [.. DemoCommandReader.Read(input[DemoHeader.SizeBytes..])];
        if (turnedOff)
        {
            int at = commands.FindIndex(command => command.Type == DemoCommandType.Packet && command.Tick == 105);
            commands.Insert(at, SyntheticDemo.Packet(
                SyntheticDemo.DefaultProtocol, 105, new SetConVarMessage([new KeyValuePair<string, string>("sv_client_predict", "0")])));
        }

        using DemoHost host = new(
            commands, SyntheticDemo.DefaultProtocol, new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f), _ => new ClientEntityList(_ => false));
        while (host.PlaybackTick < 112)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.Entities!.Get(1)!.Predictable.ShouldBe(predictable);
    }

    [Test]
    public void Commands_MoreThanTheRingHolds_AreTheLast90InSequenceOrder()
    {
        CommandBuffer buffer = new();
        for (int sequence = 1; sequence <= 200; sequence++)
        {
            buffer.ReadUserCmd(Command(sequence, sequence));
        }

        buffer.Commands.Select(command => command.Sequence).ShouldBe(Enumerable.Range(111, 90));
    }

    [Test]
    public void Packets_MoreThanItKeeps_AreTheLast90InReadOrder()
    {
        CommandBuffer buffer = new();
        for (int tick = 1; tick <= 200; tick++)
        {
            buffer.ReadPacket(tick, tick + 1000);
        }

        buffer.Packets.ShouldBe(Enumerable.Range(111, 90).Select(tick => (tick, tick + 1000)));
    }

    /// <summary>
    /// The host's buffer against the timeline's lists, the control: a POV demo of 151 packets, each acknowledging the
    /// usercmd before the one read just ahead of it, played to its end. The host holds the last 90 of each the timeline
    /// recorded, at the same ticks.
    /// </summary>
    [Test]
    public void Input_APlayedPovDemo_IsTheLast90OfTheTimelinesLists()
    {
        byte[] demo = WithInput(SyntheticPlayer.DemoOfARecorderAndABystander(viewed: true, lastTick: 250));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ReadOnlyMemory<byte> file = demo;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(Interp: 0f, Ratio: 1f, UpdateRate: 66f),
            _ => new ClientEntityList(_ => false));

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        // The two packets at tick 0 (the empty full snapshot and svc_ServerInfo) carry a zeroed acknowledgement too.
        (timeline.UserCommands.Count, timeline.PacketAcknowledgements.Count).ShouldBe((151, 153));
        host.Input.Commands.ShouldBe(timeline.UserCommands.TakeLast(CommandBuffer.MultiplayerBackup));
        host.Input.Packets.ShouldBe(timeline.PacketAcknowledgements.TakeLast(CommandBuffer.MultiplayerBackup));
    }

    /// <summary>Before each packet past the first full one, a usercmd; the packet acknowledges the one before it.</summary>
    private static byte[] WithInput(byte[] demo)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [];
        int sequence = 5000;

        foreach (DemoCommand command in DemoCommandReader.Read(file[DemoHeader.SizeBytes..]))
        {
            if (command.Type != DemoCommandType.Packet || command.Tick < 100)
            {
                commands.Add(command);
                continue;
            }

            sequence++;
            byte[] outgoing = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(outgoing, sequence);
            commands.Add(new DemoCommand(DemoCommandType.UserCmd, command.Tick, Command(command.Tick, sequence).Command.Encode(), outgoing));

            byte[] prologue = new byte[RecordedView.SizeBytes + (2 * sizeof(int))];
            command.Prologue.Span[..Math.Min(command.Prologue.Length, RecordedView.SizeBytes)].CopyTo(prologue);
            BinaryPrimitives.WriteInt32LittleEndian(prologue.AsSpan(RecordedView.SizeBytes + sizeof(int)), sequence - 1);
            commands.Add(command with { Prologue = prologue });
        }

        return DemoWriter.Write(SyntheticDemo.Header(), commands);
    }
}
