using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Tests.Container;

/// <summary>A SourceTV recording written several ticks at a time (<see cref="DemoStamps"/>, B1405).</summary>
public sealed class DemoStampsTests
{
    private const int Count = 200, FirstServer = 15611, PauseAt = 120, PauseFor = 5000;

    /// <summary>
    /// Eight ticks with one stamp each have their own again, two apart as they were sent, a packet with something before its `net_Tick` too. Over a pause the stamps
    /// go on as the recording's do. Nothing else in the file changes.
    /// </summary>
    [Test]
    public void Find_ARecordingWrittenEightTicksAtATime_StampsEachByItsOwn()
    {
        byte[] clumped = Recording(static at => at / 4 * 8, television: true);
        int[] before = Stamps(clumped);
        before.Zip(before.Skip(1), static (a, b) => b - a).Distinct().Order().ToArray().ShouldBe([0, 8, PauseFor + 8], "the control");

        DemoMend mend = DemoMend.Find(new MemoryStream(clumped)).ShouldNotBeNull();
        byte[] mended = Read(mend, clumped);

        mend.AtOnce.ShouldBe(8);
        // None later than it was written, which is six ticks behind the last of its eight; the first of a side have nothing before them.
        Stamps(mended).ShouldBe(Enumerable.Range(0, Count).Select(static at =>
            at < PauseAt ? Math.Max(0, (at * 2) - 6) : Math.Max(PauseAt * 2, (at * 2) - 6) + PauseFor));
        mended.Length.ShouldBe(clumped.Length);
        SyntheticDemo.MessagesIn(mended).OfType<NetTickMessage>().ShouldBe(SyntheticDemo.MessagesIn(clumped).OfType<NetTickMessage>());
        DemoMend.Find(new MemoryStream(mended)).ShouldBeNull("a mended copy needs no mending");
    }

    /// <summary>A recording whose stamps are its ticks needs nothing, and a player's own is when the packets reached them.</summary>
    [TestCase(false, true)]
    [TestCase(true, false)]
    public void Find_StampsThatAreRightOrAPlayersOwn_IsNull(bool clumped, bool television) =>
        DemoMend.Find(new MemoryStream(Recording(at => clumped ? at / 4 * 8 : at * 2, television))).ShouldBeNull();

    /// <summary>One whose stamps never go on, or that has no `net_Tick` to go by, is left as it is.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Find_WithNothingToStampBy_IsNull(bool clumped) =>
        DemoMend.Find(new MemoryStream(Recording(at => clumped ? at / 4 * 8 : 0, television: true, serverTicks: !clumped))).ShouldBeNull();

    /// <summary>Where the stamps begin anew behind another recording, the second is stamped by its own and not by the first's end.</summary>
    [Test]
    public void Find_StampsThatStepBack_BeginAnew()
    {
        byte[] clumped = Recording(static at => at < PauseAt ? at / 4 * 8 : ((at - PauseAt) / 4 * 8) - PauseFor, television: true);

        int[] mended = Stamps(Read(DemoMend.Find(new MemoryStream(clumped)).ShouldNotBeNull(), clumped));

        mended[PauseAt - 1].ShouldBe((PauseAt * 2) - 8);
        mended[(PauseAt + 4)..].ShouldBe(Enumerable.Range(4, Count - PauseAt - 4).Select(static at => (at * 2) - 6));
    }

    private static byte[] Recording(Func<int, int> stamp, bool television, bool serverTicks = true)
    {
        ServerInfoMessage server = SyntheticDemo.ServerInfo([.. Enumerable.Repeat((byte)1, 16)]) with { IsSourceTv = television };

        return SyntheticDemo.AsRecorded(
            SyntheticDemo.DefaultProtocol,
            [
                Packet(0, [server]) with { Type = DemoCommandType.Signon },
                SyntheticDemo.StringTables(0, ("downloadables", [("a", null)])),
                Packet(0, [new PrintMessage("the last of the load data")]) with { Type = DemoCommandType.Signon },
                new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty),
                .. Enumerable.Range(0, Count).Select(at => Packet(
                    stamp(at) + (at >= PauseAt ? PauseFor : 0),
                    [.. at % 10 == 3 ? [new PrintMessage("said first")] : Array.Empty<INetMessage>(), .. serverTicks ? [new NetTickMessage(FirstServer + (at * 2), 1500, 0)] : Array.Empty<INetMessage>()])),
            ]);
    }

    private static DemoCommand Packet(int tick, INetMessage[] messages) => SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, tick, messages);

    private static int[] Stamps(byte[] file) =>
        [.. DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)).Where(static command => command.Type == DemoCommandType.Packet).Select(static command => command.Tick)];

    private static byte[] Read(DemoMend mend, byte[] damaged)
    {
        using Stream read = mend.Over(new MemoryStream(damaged));
        byte[] bytes = new byte[read.Length];
        read.ReadExactly(bytes);
        return bytes;
    }
}
