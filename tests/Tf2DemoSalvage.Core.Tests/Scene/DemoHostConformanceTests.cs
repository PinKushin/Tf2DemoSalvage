using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The host frame (finding 118): each whole tick advances the client tick and reads the packets the playback tick has
/// reached (`_Host_RunFrame`, `0x1801a5eb0`; `CL_ReadPackets`, `0x18008e4f0`); a frame with no whole tick reads nothing
/// outside a timedemo or a skip (`0x180073d40`, `0x180073d90`); `net_Tick` slams the client tick only past the drift
/// limit (`0x180165fa0`); and the render interpolates once at the client tick plus the remainder (`0x1800a4320`).
/// </summary>
public sealed class DemoHostConformanceTests
{
    private const int Prop = SyntheticProp.PropEntityIndex;

    private static DemoHost Host(byte[] demo, float interpolationTicks)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];
        float interval = 1f / 66.67f;
        return new DemoHost(commands, SyntheticDemo.DefaultProtocol, interpolationTicks * interval, _ => new ClientEntityList(_ => true));
    }

    /// <summary>A prop stepping ten units a tick, each packet on its own server tick and simulation time.</summary>
    private static byte[] Stepping(int count, int serverStart = 1001)
    {
        (int Tick, int ServerTick, int? Simulated, float? X, bool Listed)[] frames = new (int, int, int?, float?, bool)[count];
        for (int index = 0; index < count; index++)
        {
            frames[index] = (index + 1, serverStart + index, serverStart + index, index * 10f, true);
        }

        return SyntheticProp.DemoWithMotion(frames);
    }

    [Test]
    public void RunFrame_OneTickAFrame_DrawsEachPacketOneInterpolationTickLate()
    {
        using DemoHost host = Host(Stepping(5), interpolationTicks: 1f);
        List<float> drawn = [];

        for (int frame = 0; frame < 5; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
            drawn.Add(host.Entities!.Get(Prop)!.Origin[0]);
        }

        drawn.ShouldBe([0f, 0f, 10f, 20f, 30f], tolerance: 0.01f);
    }

    [Test]
    public void RunFrame_TheFirstNetTick_SlamsTheClientTickToIt()
    {
        using DemoHost host = Host(Stepping(2), interpolationTicks: 1f);

        host.RunFrame(host.IntervalPerTick);

        host.ClientTick.ShouldBe(1001);
        host.ServerTick.ShouldBe(1001);
    }

    [TestCase(10, 1003)]
    [TestCase(11, 1014)]
    public void RunFrame_AServerTickAhead_SlamsOnlyPastTheDriftLimit(int jump, int clientTick)
    {
        // The third packet's net_Tick runs `jump` ticks ahead of the client's 1003; the limit is
        // (int)(0.15 / interval + 0.5), 10 at 66.67 a second.
        (int, int, int?, float?, bool)[] frames =
        [
            (1, 1001, 1001, 0f, true),
            (2, 1002, 1002, 10f, true),
            (3, 1003 + jump, 1003, 20f, true),
        ];
        using DemoHost host = Host(SyntheticProp.DemoWithMotion(frames), interpolationTicks: 1f);

        for (int frame = 0; frame < 3; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.ClientTick.ShouldBe(clientTick);
    }

    [Test]
    public void RunFrame_ShorterThanATick_ReadsNothingAndDrawsBetweenTwoPackets()
    {
        // Five packets, so playback is still running (no `dem_stop` read) when the short frame comes.
        using DemoHost host = Host(Stepping(5), interpolationTicks: 1f);
        host.RunFrame(host.IntervalPerTick);
        host.RunFrame(host.IntervalPerTick);
        host.RunFrame(host.IntervalPerTick);
        host.Stopped.ShouldBeFalse();
        int clientTick = host.ClientTick;

        host.RunFrame(host.IntervalPerTick / 2);

        host.ClientTick.ShouldBe(clientTick);
        host.Entities!.Get(Prop)!.Origin[0].ShouldBeInRange(10.01f, 19.99f);
    }
}
