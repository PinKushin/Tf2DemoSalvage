using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Container;

namespace Tf2DemoSalvage.Core.Tests.Container;

/// <summary>
/// `CDemoPlayer::ReadPacket` (engine.dll x64 `0x1800741e0`) and `CNetChan::ProcessPlayback` (`0x1801d2870`), as finding 118
/// records them: a call hands back at most one network packet, handles every other command inline, and stops at the first
/// packet, console command or user command whose tick is later than the playback tick (host tick minus the tick offset,
/// `0x180073230`), once the client is fully connected. A skip reads without waiting, 99 packets a frame.
/// </summary>
public sealed class DemoPacketReaderConformanceTests
{
    private const int HostTickAtSync = 1000;

    private static DemoCommand Command(DemoCommandType type, int tick) => new(type, tick, ReadOnlyMemory<byte>.Empty);

    private static DemoPacketReader Reader(params DemoCommand[] commands) => new(commands);

    [Test]
    public void ReadPacket_PacketLaterThanThePlaybackTick_WaitsForThatTick()
    {
        using DemoPacketReader reader = Reader(
            Command(DemoCommandType.SyncTick, 0), Command(DemoCommandType.Packet, 0), Command(DemoCommandType.Packet, 2));

        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { })!.Value.Tick.ShouldBe(0);
        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { }).ShouldBeNull();
        reader.ReadPacket(HostTickAtSync + 1, fullyConnected: true, static _ => { }).ShouldBeNull();
        reader.ReadPacket(HostTickAtSync + 2, fullyConnected: true, static _ => { })!.Value.Tick.ShouldBe(2);
    }

    [Test]
    public void ReadPacket_SyncTick_PutsThePlaybackTickAtZero()
    {
        using DemoPacketReader reader = Reader(Command(DemoCommandType.SyncTick, 7), Command(DemoCommandType.Packet, 0));

        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { });

        reader.PlaybackTick(HostTickAtSync).ShouldBe(0);
        reader.PlaybackTick(HostTickAtSync + 5).ShouldBe(5);
    }

    [Test]
    public void ReadPacket_BeforeFullConnection_ReadsALaterPacketWithoutWaiting()
    {
        using DemoPacketReader reader = Reader(Command(DemoCommandType.SyncTick, 0), Command(DemoCommandType.Packet, 5));

        reader.ReadPacket(HostTickAtSync, fullyConnected: false, static _ => { })!.Value.Tick.ShouldBe(5);
    }

    [Test]
    public void ReadPacket_OtherCommands_GoToTheHandlerInOrderAndAreNotReturned()
    {
        List<DemoCommandType> handled = [];
        using DemoPacketReader reader = Reader(
            Command(DemoCommandType.SyncTick, 0),
            Command(DemoCommandType.ConsoleCmd, 0),
            Command(DemoCommandType.StringTables, 0),
            Command(DemoCommandType.UserCmd, 0),
            Command(DemoCommandType.Signon, 0));

        DemoCommand? packet = reader.ReadPacket(HostTickAtSync, fullyConnected: true, command => handled.Add(command.Type));

        packet!.Value.Type.ShouldBe(DemoCommandType.Signon);
        handled.ShouldBe([DemoCommandType.SyncTick, DemoCommandType.ConsoleCmd, DemoCommandType.StringTables, DemoCommandType.UserCmd]);
    }

    [TestCase(DemoCommandType.ConsoleCmd)]
    [TestCase(DemoCommandType.UserCmd)]
    public void ReadPacket_ACommandThatWaitsLaterThanThePlaybackTick_IsNotHandledYet(DemoCommandType type)
    {
        List<DemoCommandType> handled = [];
        using DemoPacketReader reader = Reader(Command(DemoCommandType.SyncTick, 0), Command(type, 3));

        reader.ReadPacket(HostTickAtSync, fullyConnected: true, command => handled.Add(command.Type)).ShouldBeNull();

        handled.ShouldBe([DemoCommandType.SyncTick]);
    }

    /// <summary>A `dem_signon` is returned as a packet; the tables go to the handler. Neither waits for its tick.</summary>
    [TestCase(DemoCommandType.DataTables, false)]
    [TestCase(DemoCommandType.StringTables, false)]
    [TestCase(DemoCommandType.Signon, true)]
    public void ReadPacket_ACommandThatNeverWaits_IsReadAheadOfThePlaybackTick(DemoCommandType type, bool returned)
    {
        List<DemoCommandType> handled = [];
        using DemoPacketReader reader = Reader(Command(DemoCommandType.SyncTick, 0), Command(type, 3), Command(DemoCommandType.Packet, 9));

        DemoCommand? packet = reader.ReadPacket(HostTickAtSync, fullyConnected: true, command => handled.Add(command.Type));

        (packet?.Type, handled.Contains(type)).ShouldBe((returned ? type : null, !returned));
    }

    /// <summary>
    /// `CDemoFile::ReadCmdHeader` (`0x1800bf520`) reads a failed header as `dem_stop` (7), saying "Missing end tag in demo
    /// file.", so a file cut short stops playback as its own `dem_stop` would.
    /// </summary>
    [Test]
    public void ReadPacket_AtTheEndOfAFileWithoutDemStop_Stops()
    {
        using DemoPacketReader reader = Reader(Command(DemoCommandType.SyncTick, 0), Command(DemoCommandType.Packet, 0));

        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { })!.Value.Tick.ShouldBe(0);
        reader.Stopped.ShouldBeFalse();

        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { }).ShouldBeNull();
        reader.Stopped.ShouldBeTrue();
    }

    [Test]
    public void ReadPacket_Stop_StopsPlaybackAndReturnsNothingAfter()
    {
        using DemoPacketReader reader = Reader(
            Command(DemoCommandType.SyncTick, 0), Command(DemoCommandType.Stop, 0), Command(DemoCommandType.Packet, 0));

        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { }).ShouldBeNull();

        reader.Stopped.ShouldBeTrue();
        reader.ReadPacket(HostTickAtSync + 50, fullyConnected: true, static _ => { }).ShouldBeNull();
    }

    /// <summary>
    /// A packet past the last entity frame, a console command and a user command later still all wait; a packet after them
    /// with a lower tick is read at once; the `dem_stop` and what follows it do not count (B937 review 2, 3).
    /// </summary>
    private static readonly DemoCommand[] EndsPastItsLastPacket =
    [
        Command(DemoCommandType.SyncTick, 0),
        Command(DemoCommandType.Packet, 0),
        Command(DemoCommandType.Packet, 125),
        Command(DemoCommandType.ConsoleCmd, 128),
        Command(DemoCommandType.UserCmd, 131),
        Command(DemoCommandType.Packet, 100),
        Command(DemoCommandType.StringTables, 140),
        Command(DemoCommandType.Stop, 150),
        Command(DemoCommandType.Packet, 200),
    ];

    [Test]
    public void LastWaitedTick_CommandsThatWaitBeforeDemStop_IsTheLatestOfTheirTicks() =>
        DemoPacketReader.LastWaitedTick(EndsPastItsLastPacket).ShouldBe(131);

    /// <summary>A file cut short of `dem_stop` stops at its end, the same tick (`ReadPacket`'s missing end tag).</summary>
    [Test]
    public void LastWaitedTick_AFileWithoutDemStop_IsTheLatestWaitedTick() =>
        DemoPacketReader.LastWaitedTick(EndsPastItsLastPacket[..6]).ShouldBe(131);

    /// <summary>Nothing waits, or only below zero (a corrupt file): zero, which a clock and a transport accept.</summary>
    [TestCase(DemoCommandType.StringTables, 50)]
    [TestCase(DemoCommandType.Packet, -5)]
    public void LastWaitedTick_NothingWaitsAboveZero_IsZero(DemoCommandType type, int tick) =>
        DemoPacketReader.LastWaitedTick([Command(DemoCommandType.SyncTick, 0), Command(type, tick)]).ShouldBe(0);

    /// <summary>The oracle is the reader itself: played one host tick at a time, it stops at that tick and not before.</summary>
    [Test]
    public void ReadPacket_PlayedTickByTick_StopsAtTheLastWaitedTick()
    {
        using DemoPacketReader reader = Reader(EndsPastItsLastPacket);
        int last = DemoPacketReader.LastWaitedTick(EndsPastItsLastPacket);

        for (int tick = 0; tick < last; tick++)
        {
            ProcessPlayback(reader, HostTickAtSync + tick);
            reader.Stopped.ShouldBeFalse($"stopped at tick {tick}, before {last}");
        }

        ProcessPlayback(reader, HostTickAtSync + last);
        reader.Stopped.ShouldBeTrue();
    }

    /// <summary>One host tick's `CNetChan::ProcessPlayback`: reads until `ReadPacket` hands back nothing.</summary>
    private static void ProcessPlayback(DemoPacketReader reader, int hostTick)
    {
        while (reader.ReadPacket(hostTick, fullyConnected: true, static _ => { }) is not null)
        {
            // Each packet read is dropped: only where the reader stops matters here.
        }
    }

    [Test]
    public void ReadPacket_WhileSkipping_Reads99PacketsAFrameWithoutWaiting()
    {
        List<DemoCommand> commands = [Command(DemoCommandType.SyncTick, 0)];
        for (int tick = 1; tick <= 300; tick++)
        {
            commands.Add(Command(DemoCommandType.Packet, tick));
        }

        using DemoPacketReader reader = new(commands);
        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { }).ShouldBeNull();
        reader.SkipToTick(250);

        int read = 0;
        while (reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { }) is not null)
        {
            read++;
        }

        read.ShouldBe(99);
        reader.PlaybackTick(HostTickAtSync).ShouldBe(99);
    }

    [Test]
    public void ReadPacket_WhenASkipReachesItsTarget_WaitsAgain()
    {
        List<DemoCommand> commands = [Command(DemoCommandType.SyncTick, 0)];
        for (int tick = 1; tick <= 20; tick++)
        {
            commands.Add(Command(DemoCommandType.Packet, tick));
        }

        using DemoPacketReader reader = new(commands);
        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { });
        reader.SkipToTick(10);

        int last = 0;
        while (reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { }) is { } packet)
        {
            last = packet.Tick;
        }

        reader.IsSkipping.ShouldBeFalse();
        last.ShouldBe(10);
    }

    [Test]
    public void SkipToTick_ArmedBeforeTheSyncTick_StartsOnlyAtIt()
    {
        using DemoPacketReader reader = Reader(
            Command(DemoCommandType.Packet, 0), Command(DemoCommandType.SyncTick, 0), Command(DemoCommandType.Packet, 5));
        reader.SkipToTick(5, awaitSyncTick: true);

        reader.ReadPacket(HostTickAtSync, fullyConnected: false, static _ => { })!.Value.Tick.ShouldBe(0);
        reader.IsSkipping.ShouldBeTrue();
        reader.ReadPacket(HostTickAtSync, fullyConnected: true, static _ => { })!.Value.Tick.ShouldBe(5);
    }

    [Test]
    public void ReadAhead_EveryCommandType_YieldsEachOnceInFileOrder()
    {
        DemoCommand[] commands =
        [
            Command(DemoCommandType.Signon, 70718),
            Command(DemoCommandType.DataTables, 0),
            Command(DemoCommandType.SyncTick, 0),
            Command(DemoCommandType.Packet, 0),
            Command(DemoCommandType.ConsoleCmd, 40),
            Command(DemoCommandType.UserCmd, 40),
            Command(DemoCommandType.Packet, 40),
            Command(DemoCommandType.Packet, 39),
            Command(DemoCommandType.StringTables, 41),
            Command(DemoCommandType.Stop, 41),
        ];

        DemoPacketReader.ReadAhead(commands).ShouldBe(commands);
    }

    [Test]
    public void ReadAhead_AtAPacket_PullsNoCommandAfterIt()
    {
        int pulled = 0;
        IEnumerable<DemoCommand> Counted()
        {
            foreach (DemoCommand command in new[]
            {
                Command(DemoCommandType.SyncTick, 0), Command(DemoCommandType.Packet, 0), Command(DemoCommandType.Packet, 1),
            })
            {
                pulled++;
                yield return command;
            }
        }

        using IEnumerator<DemoCommand> read = DemoPacketReader.ReadAhead(Counted()).GetEnumerator();
        read.MoveNext();
        read.MoveNext();

        read.Current.Type.ShouldBe(DemoCommandType.Packet);
        pulled.ShouldBe(2);
    }
}
