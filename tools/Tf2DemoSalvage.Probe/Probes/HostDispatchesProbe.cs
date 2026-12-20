using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The effect dispatches a host fired (<see cref="DemoHost.Dispatches"/>) against the timeline's (D283 group G): how many
/// each holds, how many of the same place differ in anything but the tick, and how far the host's fire tick sits from the
/// timeline's. It asserts nothing (D38).
/// </summary>
/// <remarks>
/// Paired by list position, the index the tracer lines key their seed on, so a dispatch one side lacks shows as every later
/// pair differing. The control is the count compared: zero pairs is no reading.
/// </remarks>
public sealed class HostDispatchesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "host-dispatches";

    /// <inheritdoc/>
    public string Summary => "the host's fired effect dispatches against the timeline's: host-dispatches <demo> [shown, default 5]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("host-dispatches <demo> [shown]");
            return;
        }

        int shown = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 5;
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), game);
        EffectDispatchFeed? hosted = null;
        int frames = 0;

        foreach ((DemoHost host, TimelineFrame _) in HostTicks.Frames(path, game))
        {
            hosted = host.Dispatches;
            frames++;
        }

        if (hosted is null)
        {
            output.WriteLine("The host drew no frame.");
            return;
        }

        IReadOnlyList<SceneEffectDispatch> ours = hosted.All;
        IReadOnlyList<SceneEffectDispatch> theirs = timeline.Dispatches.All;
        int pairs = Math.Min(ours.Count, theirs.Count);
        int differ = 0;
        int named = 0;
        int printed = 0;
        SortedDictionary<int, int> lags = [];

        for (int index = 0; index < pairs; index++)
        {
            SceneEffectDispatch host = ours[index];
            SceneEffectDispatch them = theirs[index];
            int lag = host.Tick - them.Tick;
            lags[lag] = lags.GetValueOrDefault(lag) + 1;

            if (!string.Equals(hosted.Names.Name(host.Name), timeline.Dispatches.Names.Name(them.Name), StringComparison.Ordinal))
            {
                named++;
            }

            if (host with { Tick = 0, Name = 0 } != them with { Tick = 0, Name = 0 })
            {
                differ++;

                if (printed++ < shown)
                {
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  [{index}] host {host}"));
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  [{index}] tl   {them}"));
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {frames} host frames; {ours.Count} host dispatches, {theirs.Count} timeline; " +
            $"{pairs} pairs, {differ} differ beside the tick, {named} named differently"));
        output.WriteLine("host tick less timeline tick: " +
            string.Join(", ", lags.Select(pair => string.Create(CultureInfo.InvariantCulture, $"{pair.Key}: {pair.Value}"))));

        for (int index = pairs; index < Math.Max(ours.Count, theirs.Count) && index < pairs + shown; index++)
        {
            output.WriteLine(index < ours.Count
                ? string.Create(CultureInfo.InvariantCulture, $"  only host [{index}] {ours[index]}")
                : string.Create(CultureInfo.InvariantCulture, $"  only timeline [{index}] {theirs[index]}"));
        }
    }
}
