using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Each player track's drawn origin at two ticks, and the clock lag the track used at each (B880 review 12b, item 3): across
/// a server pause the engine's client tick holds (`CL_ReadPackets`, engine.dll <c>0x18008e4f0</c>), so the two match.
/// </summary>
/// <remarks>
/// The poses are production's (<see cref="ScenePropTrack.At(double)"/> on the timeline's tracks) and the lag is the track's
/// own <see cref="ClientClock"/>, the value its targets subtracted. **Control**: the same two ticks outside a pause differ
/// for a moving player.
/// <code>
///   pause-hold &lt;demo&gt; &lt;tick&gt; &lt;tick&gt;
/// </code>
/// </remarks>
public sealed class PauseHoldProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "pause-hold";

    /// <inheritdoc/>
    public string Summary => "players' drawn origins and clock lag at two ticks, held across a server pause (B880 r12b): pause-hold <demo> <tick> <tick>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("Usage: pause-hold <demo> <tick> <tick>");
            return;
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        double first = double.Parse(arguments[1], CultureInfo.InvariantCulture);
        double second = double.Parse(arguments[2], CultureInfo.InvariantCulture);
        int same = 0;
        int moved = 0;

        foreach (ScenePropTrack track in timeline.PlayerTracks)
        {
            if (track.At(first) is not { } a || track.At(second) is not { } b)
            {
                continue;
            }

            bool held = (a.X, a.Y, a.Z) == (b.X, b.Y, b.Z);
            same += held ? 1 : 0;
            moved += held ? 0 : 1;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  entity {track.EntityIndex}: lag {track.Clock.LagAt(first)} -> {track.Clock.LagAt(second)}  ({a.X:0.##} {a.Y:0.##} {a.Z:0.##}) -> ({b.X:0.##} {b.Y:0.##} {b.Z:0.##}){(held ? "" : "  MOVED")}"));
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{arguments[0]} {first} -> {second}: {same} held, {moved} moved"));
    }
}
