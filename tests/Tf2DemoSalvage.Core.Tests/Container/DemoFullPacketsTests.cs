using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests.Container;

/// <summary>A recording whose packet behind a pause ran full of chat and lost its end (<see cref="DemoFullPackets"/>, B1404).</summary>
public sealed class DemoFullPacketsTests
{
    private const int Before = 53037, Lost = Before + 1, After = Before + 2;

    /// <summary>The packet keeps what is whole in it, and has the end of the pause, its tick and a snapshot of no change behind; every other command is as it was.</summary>
    /// <param name="tickFits">Whether there was room for the tick, and its snapshot alone is lost with the end of the pause.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Find_APauseFullOfChat_PutsItsEndBack(bool tickFits)
    {
        byte[] damaged = Paused(endsWhole: false, tickFits);
        IReadOnlyList<INetMessage> broken = SyntheticDemo.MessagesIn(damaged);
        broken.OfType<SetPauseMessage>().Select(static pause => pause.Paused).ShouldBe([true], "the control: nothing ends the pause");

        DemoMend mend = DemoMend.Find(new MemoryStream(damaged)).ShouldNotBeNull();
        byte[] mended = Read(mend, damaged);

        mend.Full.ShouldBe(1);
        IReadOnlyList<INetMessage> whole = SyntheticDemo.MessagesIn(mended);
        whole.OfType<SetPauseMessage>().Select(static pause => pause.Paused).ShouldBe([true, false]);
        whole.OfType<NetTickMessage>().Select(static clock => clock.Tick).ShouldBe([Before, Lost, After]);
        whole.OfType<PacketEntitiesMessage>().Select(static snapshot => snapshot.DeltaFromTick).ShouldBe([null, Before, Lost]);
        whole.OfType<PrintMessage>().ShouldBe(broken.OfType<PrintMessage>());

        List<DemoCommandType> types = [.. Commands(damaged).Select(static command => command.Type)];
        types.Insert(types.IndexOf(DemoCommandType.Packet) + 2, DemoCommandType.StringTables);
        Commands(mended).Select(static command => command.Type).ShouldBe(types, "a block of no tables says that something is not known from here on");
        DemoMend.Find(new MemoryStream(mended)).ShouldBeNull("a mended copy needs no mending");
    }

    /// <summary>A packet of that size that reads to its end is whole, and a player's own recording is not SourceTV's.</summary>
    [TestCase(true, true)]
    [TestCase(false, false)]
    public void Find_AFullPacketThatEndsWholeOrAPlayersOwn_IsNull(bool endsWhole, bool television) =>
        DemoMend.Find(new MemoryStream(Paused(endsWhole, television: television))).ShouldBeNull();

    private static byte[] Paused(bool endsWhole, bool tickFits = false, bool television = true)
    {
        ServerInfoMessage server = SyntheticDemo.ServerInfo([.. Enumerable.Repeat((byte)1, 16)]) with { IsSourceTv = television };
        DemoCommand chat = Packet(
            50,
            [
                .. tickFits ? [new NetTickMessage(Lost, 1499, 0)] : Array.Empty<INetMessage>(),
                .. Enumerable.Range(0, 3000).Select(static said => new PrintMessage($"{said:0000}".PadRight(120, '.'))),
            ]);
        byte[] full = chat.Payload.ToArray()[..DemoFullPackets.Room];

        if (endsWhole)
        {
            // Nothing but `net_NOP` from the last whole message on.
            full = [.. Packet(50, [.. Enumerable.Range(0, 2000).Select(static said => new PrintMessage($"{said:0000}".PadRight(120, '.')))]).Payload.ToArray()];
            Array.Resize(ref full, DemoFullPackets.Room);
        }

        return SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            Packet(0, [server]) with { Type = DemoCommandType.Signon },
            SyntheticDemo.SignonFull() with { Type = DemoCommandType.Signon },
            SyntheticDemo.StringTables(0, ("downloadables", [("a", null)])),
            Packet(0, [new PrintMessage("the last of the load data")]) with { Type = DemoCommandType.Signon },
            new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty),
            Packet(20, [new SetPauseMessage(true), new NetTickMessage(Before, 1500, 0)]),
            chat with { Payload = full },
            Packet(51, [new NetTickMessage(After, 1499, 0), new PacketEntitiesMessage(1, true, Lost, false, 0, 1, false, new byte[1])]),
            Packet(52, [new PrintMessage("later")]));
    }

    private static DemoCommand Packet(int tick, INetMessage[] messages) => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, messages);

    private static List<DemoCommand> Commands(byte[] file) => [.. DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes))];

    private static byte[] Read(DemoMend mend, byte[] damaged)
    {
        using Stream read = mend.Over(new MemoryStream(damaged));
        byte[] bytes = new byte[read.Length];
        read.ReadExactly(bytes);
        return bytes;
    }
}
