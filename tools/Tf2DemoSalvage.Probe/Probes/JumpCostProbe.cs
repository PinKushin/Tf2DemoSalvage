using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What the old timeline's <c>PropsAt</c> costs on a jump, as the transport's End button asks it: each target in turn,
/// timed alone (B932). Nothing is sampled before the first target.
/// </summary>
/// <remarks>
/// **Its control**: the same target asked twice in a row, which samples nothing new, so a slow first ask and a fast
/// second one put the cost in the jump rather than in the tick. It asserts nothing (D38).
/// </remarks>
public sealed class JumpCostProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "jump-cost";

    /// <inheritdoc/>
    public string Summary =>
        "how long one PropsAt takes on a jump, each target after the last, then the last again as the control: jump-cost <demo> <tick> [tick ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("jump-cost <demo> <tick> [tick ...]; 'end' is the last tick");
            return;
        }

        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
        List<SceneProp> props = [];
        double last = double.NaN;
        for (int index = 1; index < arguments.Count; index++)
        {
            if (string.Equals(arguments[index], "end", StringComparison.Ordinal))
            {
                last = timeline.LastTick;
            }
            else if (!double.TryParse(arguments[index], NumberStyles.Float, CultureInfo.InvariantCulture, out last))
            {
                output.WriteLine($"'{arguments[index]}' is not a tick.");
                return;
            }

            Time(output, timeline, props, last, "jump");
        }

        Time(output, timeline, props, last, "again");
    }

    private static void Time(TextWriter output, DemoTimeline timeline, List<SceneProp> props, double tick, string what)
    {
        Stopwatch clock = Stopwatch.StartNew();
        timeline.PropsAt(tick, props);
        output.WriteLine(
            string.Create(CultureInfo.InvariantCulture, $"{what} to {tick:0.##}: {clock.Elapsed.TotalMilliseconds:0.0} ms, {props.Count} props"));
    }
}
