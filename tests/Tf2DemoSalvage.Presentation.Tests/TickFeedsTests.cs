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

        (feeds.WorldFog, feeds.SkyFog, feeds.MonitorCameras.Count).ShouldBe((null, null, 0));
    }
}
