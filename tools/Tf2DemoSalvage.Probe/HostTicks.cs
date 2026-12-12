using System;
using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe;

/// <summary>A demo played on the demo player's host one tick a frame, for the probes moved off the timeline (D283 group H).</summary>
public static class HostTicks
{
    /// <summary>Frames the host may run without landing on a new tick before the walk is called stalled.</summary>
    private const int StallFrames = 10_000;

    /// <summary>
    /// Plays <paramref name="path"/> on a host as the snapshot walk plays it (<c>DemoPlayback.WalkFrame</c>): one tick a
    /// frame, every frame drawn. It is not the live viewer's route (<c>DemoPlayback.AdvanceTo</c>), whose frames are the
    /// viewer's own and can jump. Hands back every frame once the host holds its frame state, the last one included, with
    /// whether it landed on a new tick: a tick landed on a frame with no frame state is reported on the next frame that has
    /// one, so counting <c>Landed</c> counts every tick.
    /// </summary>
    /// <param name="path">The demo, read once.</param>
    /// <param name="game">The install, for the level's model facts.</param>
    /// <returns>The host, its frame state and whether the frame landed on a new tick. The host is disposed when the walk ends.</returns>
    /// <exception cref="InvalidOperationException">
    /// A landed tick is not the one after the last, so the walk skipped a tick; or <see cref="StallFrames"/> frames ran
    /// without landing on a new tick.
    /// </exception>
    public static IEnumerable<(DemoHost Host, TimelineFrame Frame, bool Landed)> Frames(string path, GameContent game)
    {
        byte[] file = File.ReadAllBytes(path);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoHost host = new(
            DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)), (ushort)header.NetworkProtocol, ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf));

        int last = int.MinValue;
        int sinceLanded = 0;
        bool pending = false;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            int at = host.PlaybackTick;
            bool landed = at != last;

            // Counted on every frame, frame state or not, so a walk stuck before its first frame state is caught.
            sinceLanded = landed ? 0 : sinceLanded + 1;
            if (sinceLanded > StallFrames)
            {
                throw new InvalidOperationException($"the walk stalled at tick {at}: {StallFrames} frames without a new tick");
            }

            // `dem_synctick` restarts the tick at 0 (`DemoPacketReader`, TickOffset = hostTick), which is no skip.
            if (landed && last != int.MinValue && at != 0 && at != last + 1)
            {
                throw new InvalidOperationException($"the walk skipped from tick {last} to {at}, one frame");
            }

            // Every landed tick moves `last`, frame state or not, so a tick landed without one cannot fake a skip later; its
            // landing is carried to the next frame that has frame state.
            last = at;
            pending |= landed;
            if (host.Frame is not { } frame)
            {
                continue;
            }

            yield return (host, frame, pending);
            pending = false;
        }
    }
}
