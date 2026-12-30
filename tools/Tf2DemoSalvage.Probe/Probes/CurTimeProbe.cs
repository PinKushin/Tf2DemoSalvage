using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The client's `curtime` over a demo, to set beside TF2's own (`developer 2; demo_debug 1; r_sequence_debug &lt;entity&gt;`; B1266).</summary>
public sealed class CurTimeProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "curtime";

    /// <inheritdoc/>
    public string Summary => "the client's curtime at every nth demo tick, its ticks ahead of the demo's, and the drawing's recomputed: curtime <demo> [n]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (ProbeInstall.Game(output) is not { } game)
        {
            return;
        }

        int every = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 100;

        int frames = 0;

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(arguments[0], game))
        {
            frames++;

            if (host.PlaybackTick % every == 0 && host.Table?.Clock is { } clock)
            {
                // As `MomentInfo.Seconds` has it, which no host holds: worked out again here, not carried from a draw.
                double tick = host.DrawnTick;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{tick,8:F2}  curtime {host.CurTime:F4} ({(host.CurTime / host.IntervalPerTick) - tick:F2} ahead)  the drawing's, recomputed {clock.CurTickAt(tick) * host.IntervalPerTick:F4} ({clock.CurTickAt(tick) - tick:F2})  first offset {clock.FirstOffset}"));
            }
        }

        // The control: none is a demo that was not played.
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{frames} frames played"));
    }
}
