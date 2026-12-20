using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Probe;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>The HUD's state from a host played to a tick (D283), as the viewer's HUD reads the host that drew the frame.</summary>
internal static class HostStates
{
    /// <summary>Plays the demo at <paramref name="path"/> to <paramref name="tick"/> and reads the HUD's state there.</summary>
    /// <param name="path">The demo.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>The state.</returns>
    public static HudState At(string path, int tick)
    {
        using IEnumerator<(DemoHost Host, TimelineFrame Frame)> walk = HostTicks.Walk(path);
        return HudStates.For(HostTicks.WalkTo(walk, tick));
    }
}
