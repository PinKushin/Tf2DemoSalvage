using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Probe;

namespace Tf2DemoSalvage.Corpus.Tests.Scene;

/// <summary>
/// The walk the host-moved probes play (<see cref="HostTicks"/>, D283 group H), on synthetic demos. Here and not in
/// `Core.Tests` because only this assembly references the probe tool (<c>ProbeInstallTests</c>' reason).
/// </summary>
public sealed class HostTicksTests
{
    /// <summary>`cl_interp 0`, `cl_interp_ratio 1`, `cl_updaterate 66`.</summary>
    private static readonly ClientInterp Interp = new(Interp: 0f, Ratio: 1f, UpdateRate: 66f);

    /// <summary>
    /// With no `dem_synctick` the offset stays 0, so the playback tick is the host tick: one a frame, each landed, from the
    /// first frame (whose read takes the tick-0 full snapshot and packet 1) to the fifth, where packet 5 is read and the
    /// `dem_stop` after it ends the walk.
    /// </summary>
    [Test]
    public void Frames_APlainWalk_YieldsEachTickOnceLanded()
    {
        HostTicks.Frames(Stepping(5), null, Interp).Select(walked => (walked.Host.PlaybackTick, walked.Landed)).ToList()
            .ShouldBe([(1, true), (2, true), (3, true), (4, true), (5, true)]);
    }

    /// <summary>
    /// A `dem_synctick` after packet 2 sets the offset to the host tick then, 2 (`DemoPacketReader`, `TickOffset =
    /// hostTick`), so frame 2 ends at playback tick 0. Packet 3 waits for playback tick 3, three frames on: the walk reads
    /// 1, then 0, then 1 to 5, and the restart to 0 is not taken for a skip.
    /// </summary>
    [Test]
    public void Frames_ASyncTickAfterTheSecondPacket_RestartsAtZeroWithoutThrowing()
    {
        List<DemoCommand> commands = [.. DemoCommandReader.Read(Stepping(5).AsMemory(DemoHeader.SizeBytes)).Where(command => command.Type != DemoCommandType.Stop)];
        int second = commands.FindIndex(command => command.Type == DemoCommandType.Packet && command.Tick == 2);
        commands.Insert(second + 1, new DemoCommand(DemoCommandType.SyncTick, 2, ReadOnlyMemory<byte>.Empty, ReadOnlyMemory<byte>.Empty));
        byte[] demo = SyntheticDemo.AsRecorded(SyntheticDemo.DefaultProtocol, [.. commands]);

        HostTicks.Frames(demo, null, Interp).Select(walked => walked.Host.PlaybackTick).ToList()
            .ShouldBe([1, 0, 1, 2, 3, 4, 5]);
    }

    /// <summary>A prop stepping ten units a tick, packets at ticks 1 to <paramref name="count"/>.</summary>
    private static byte[] Stepping(int count)
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[count];
        for (int index = 0; index < count; index++)
        {
            frames[index] = (index + 1, 1001 + index, 1001 + index, index * 10f, true);
        }

        return SyntheticProp.DemoWithMotion(frames);
    }
}
