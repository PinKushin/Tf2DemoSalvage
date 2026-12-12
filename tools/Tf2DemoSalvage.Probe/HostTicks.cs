using System;
using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe;

/// <summary>A demo played on the demo player's host one tick a frame, for the probes moved off the timeline (D283 group H).</summary>
public static class HostTicks
{
    /// <summary>Plays the demo at <paramref name="path"/> with the install's level facts and the watcher's interp.</summary>
    /// <param name="path">The demo, read once.</param>
    /// <param name="game">The install, for the level's model facts.</param>
    /// <returns>As <see cref="Frames(byte[], IModelFacts?, ClientInterp)"/>.</returns>
    public static IEnumerable<(DemoHost Host, TimelineFrame Frame, bool Landed)> Frames(string path, GameContent game)
    {
        byte[] file = File.ReadAllBytes(path);
        return Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp());
    }

    /// <summary>
    /// Plays <paramref name="file"/> on a host as the snapshot walk plays it (<c>DemoPlayback.WalkFrame</c>): one tick a
    /// frame, every frame drawn. It is not the live viewer's route (<c>DemoPlayback.AdvanceTo</c>), whose frames are the
    /// viewer's own and can jump. Hands back every frame from the host's first frame state on, the last one included, with
    /// whether its playback tick differs from the frame before. Frames before the first frame state are not handed back:
    /// <see cref="DemoHost.Frame"/> is set by the first packet read and never cleared, so after it every frame is handed back.
    /// </summary>
    /// <param name="file">The demo's bytes.</param>
    /// <param name="facts">The model facts the client entity list reads, or null for none.</param>
    /// <param name="client">The watcher's interp.</param>
    /// <returns>The host, its frame state and whether the frame landed on a new tick. The host is disposed when the walk ends.</returns>
    /// <exception cref="InvalidOperationException">
    /// A landed tick is neither the one after the last nor the 0 a <c>dem_synctick</c> restarts at, so the walk skipped.
    /// </exception>
    /// <remarks>
    /// No stall guard: the playback tick is the host tick less the reader's offset (<c>DemoPacketReader.PlaybackTick</c>),
    /// and each frame runs one host tick, so it rises every frame the offset holds; the offset moves only on a
    /// <c>dem_synctick</c>, which is read once. Every frame either reads a command or waits for the rising tick, so the walk
    /// ends.
    /// </remarks>
    public static IEnumerable<(DemoHost Host, TimelineFrame Frame, bool Landed)> Frames(byte[] file, IModelFacts? facts, ClientInterp client)
    {
        DemoHeader header = DemoHeader.Parse(file);

        using DemoHost host = new(
            DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)), (ushort)header.NetworkProtocol, client,
            _ => new ClientEntityList(_ => false, facts is null ? null : facts.FactsOf));

        int last = int.MinValue;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            int at = host.PlaybackTick;
            bool landed = at != last;

            // `dem_synctick` restarts the tick at 0 (`DemoPacketReader`, TickOffset = hostTick), which is no skip.
            if (landed && last != int.MinValue && at != 0 && at != last + 1)
            {
                throw new InvalidOperationException($"the walk skipped from tick {last} to {at}, one frame");
            }

            last = at;
            if (host.Frame is not { } frame)
            {
                continue;
            }

            yield return (host, frame, landed);
        }
    }
}
