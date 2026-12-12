using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// Which source <see cref="TickFeeds.Of"/> reads (D283 group B): a landed host's own render when there is one, the
/// timeline's record when there is not.
/// </summary>
public sealed class TickFeedsTests
{
    private const int LastTick = 8;

    /// <summary>A host whose player names one fog controller, run and drawn until it holds a world fog.</summary>
    private static DemoHost FoggedHost()
    {
        DemoHost host = SyntheticFog.Host(SyntheticFog.Demo([SyntheticFog.A], SyntheticFog.ControllerA, null));
        while (!host.Stopped && host.PlaybackTick < LastTick && host.WorldFog is null)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
        }

        return host;
    }

    [Test]
    public void Of_ALandedHostWithAFog_ReadsTheHostsFogAndNotTheTimelines()
    {
        using DemoHost host = FoggedHost();

        TickFeeds feeds = TickFeeds.Of(host, timeline: null, host.PlaybackTick);

        host.WorldFog.ShouldNotBeNull();
        (feeds.WorldFog, feeds.SkyFog).ShouldBe((host.WorldFog, host.SkyFog));
    }

    [Test]
    public void Of_NoHostAndNoTimeline_HasNoFogAndNoMonitors()
    {
        TickFeeds feeds = TickFeeds.Of(host: null, timeline: null, tick: 3);

        (feeds.WorldFog, feeds.SkyFog, feeds.MonitorCameras.Count, feeds.ClearFogColor).ShouldBe((null, null, 0, null));
    }

    /// <summary>
    /// `SetClearColorToFogColor` reads the render context's last fog colour (`viewrender.cpp:754-768`), which the host keeps
    /// (<see cref="DemoHost.ClearFogColor"/>): one frame after the first world fog it is that fog's amber, 200 100 0.
    /// </summary>
    [Test]
    public void Of_ALandedHostAFrameAfterItsFirstFog_ReadsTheHostsClearFogColour()
    {
        using DemoHost host = FoggedHost();
        host.RunFrame(host.IntervalPerTick);
        host.RenderView(ViewGates.Drawn);

        TickFeeds feeds = TickFeeds.Of(host, timeline: null, host.PlaybackTick);

        // `byte * ( 1.0f / 255.0f )`, as the client scales the colour, at run time in single precision.
        float perByte = 1f / 255f;
        feeds.ClearFogColor.ShouldBe((200 * perByte, 100 * perByte, 0f));
    }

    /// <summary>
    /// `GetZFar` at the shipped convars (`view.cpp:598-622`): the landed host's fog `farz` as its render start read it, else
    /// `r_mapextents · 1.73205080757f`.
    /// </summary>
    [Test]
    public void MainViewFarZ_ALandedHostWhoseFogHasAFarZ_IsThatFarZ()
    {
        using DemoHost host = SyntheticFog.Host(SyntheticFog.Demo([SyntheticFog.A with { FarZ = 500f }], SyntheticFog.ControllerA, null));
        while (!host.Stopped && host.PlaybackTick < LastTick && host.FogFarZ is null)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
        }

        (TickFeeds.MainViewFarZ(host), TickFeeds.MainViewFarZ(null)).ShouldBe((500f, 16384f * 1.73205080757f));
    }
}
