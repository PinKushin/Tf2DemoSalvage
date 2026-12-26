using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The taunt camera where the host's frame calls it (B1042): `CAM_Think` and `SetUpViews` in `OnRenderStart`
/// (`cdll_client_int.cpp:2179`, `:2184`), and each HUD flag arrow's own `CalcView` as it paints. The recorder taunts from tick 110 to 130.
/// </summary>
public sealed class DemoHostCameraConformanceTests
{
    private const float Interval = 0.015f;

    private const int Taunt = 1 << PlayerConditions.Taunting;

    /// <summary>300 units a second is 4.5 a tick of 0.015 s: at its eyes in the first frame, then one step more each frame.</summary>
    [Test]
    public void ThirdPersonView_TheRecorderTaunts_SlidesOutWithHisConditionAndBackInOneFrame()
    {
        using DemoHost host = Host(sourceTv: false, painted: 0);

        Distance(host, 109).ShouldBeNull("the control: he has not begun");
        Distance(host, 110).ShouldBe(0f);
        Distance(host, 111).ShouldNotBeNull().ShouldBe(9f, 0.001f);
        Distance(host, 120).ShouldNotBeNull().ShouldBe(49.5f, 0.001f);
        Distance(host, 130).ShouldBeNull("the way back is one frame");
    }

    /// <summary>Two arrows painted: three steps a frame, of which the next frame's view shows the ones painted after this one.</summary>
    [Test]
    public void ThirdPersonView_TwoFlagArrowsPainted_StepsThreeTimesAFrame()
    {
        using DemoHost host = Host(sourceTv: false, painted: 2);

        Distance(host, 111).ShouldNotBeNull().ShouldBe(4 * 4.5f, 0.001f);
        Distance(host, 112).ShouldNotBeNull().ShouldBe(7 * 4.5f, 0.001f);
    }

    /// <summary>The same player seen by SourceTV, whose own local player is the spectator: his taunt moves no camera.</summary>
    [Test]
    public void ThirdPersonView_ASourceTvRecording_IsNever()
    {
        using DemoHost host = Host(sourceTv: true, painted: 2);

        Distance(host, 120).ShouldBeNull();
    }

    /// <summary>A seek into the taunt stands where playing there stood (D270): the camera is part of the host a snapshot copies.</summary>
    [Test]
    public void Seek_IntoATaunt_DrawsTheCameraPlayingDrew()
    {
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Demo(sourceTv: false)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(0f, 0f, 66f),
            _ => List(painted: 2),
            snapshotSeconds: 0.05);
        Dictionary<int, TauntCameraView?> played = [];
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(Interval, ViewGates.Drawn);
            played[playback.Host.PlaybackTick] = playback.Host.ThirdPersonView;
        }

        foreach (int tick in (int[])[125, 111, 118, 105])
        {
            playback.Seek(tick, Interval, ViewGates.Drawn);
            playback.Host.ThirdPersonView.ShouldBe(played[playback.Host.PlaybackTick], $"tick {tick}");
        }

        played[118].ShouldNotBeNull().Offset.Length().ShouldBeGreaterThan(0f);
    }

    private static float? Distance(DemoHost host, int tick)
    {
        for (int frame = 0; frame < 1000 && host.PlaybackTick < tick; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.PlaybackTick.ShouldBe(tick, "the host reached the tick");
        return host.ThirdPersonView?.Offset.Length();
    }

    private static byte[] Demo(bool sourceTv)
    {
        List<(int, int, int)> states = [];
        for (int tick = 100; tick <= 140; tick++)
        {
            states.Add((tick, tick is >= 110 and < 130 ? Taunt : 0, 0));
        }

        return SyntheticPlayer.DemoOfConditionListOverTicks(Interval, playerSlot: 0, sourceTv, [.. states]);
    }

    private static ClientEntityList List(int painted) => new(_ => false) { PaintedCalcViews = _ => painted };

    private static DemoHost Host(bool sourceTv, int painted)
    {
        ReadOnlyMemory<byte> file = Demo(sourceTv);
        return new DemoHost(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(0f, 0f, 66f),
            _ => List(painted));
    }
}
