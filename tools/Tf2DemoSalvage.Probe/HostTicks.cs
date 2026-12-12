using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe;

/// <summary>A demo played on the demo player's host one tick a frame, for the probes moved off the timeline (D283 group H).</summary>
public static class HostTicks
{
    /// <summary>
    /// Plays <paramref name="path"/> on a host, one tick a frame and drawn, as `host-frame-state` plays it, and hands back the
    /// host once per tick it lands on with that tick's frame state (<see cref="DemoHost.Frame"/>).
    /// </summary>
    /// <param name="path">The demo.</param>
    /// <param name="file">Its bytes.</param>
    /// <param name="game">The install, for the level's model facts.</param>
    /// <returns>The host and its frame, once per landed tick, until the demo stops. The host is disposed when the walk ends.</returns>
    public static IEnumerable<(DemoHost Host, TimelineFrame Frame)> Landed(string path, byte[] file, GameContent game)
    {
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoHost host = new(
            DemoCommandReader.ReadFile(path), (ushort)header.NetworkProtocol, ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf));

        int last = int.MinValue;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            if (host.Frame is { } frame && host.PlaybackTick != last)
            {
                last = host.PlaybackTick;
                yield return (host, frame);
            }
        }
    }
}
