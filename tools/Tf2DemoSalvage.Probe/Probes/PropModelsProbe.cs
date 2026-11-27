using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Every prop track's slot, first tick and model at each identity change, one line a track, sorted — to diff two builds of
/// the decoder line by line (B873 review 5, items 5 and 9).
/// </summary>
/// <remarks>
/// **Built with no model facts**, as `timeline-fingerprint` is, so the two builds compared read the same inputs. A
/// `ValidateModelIndex` override applies without facts — `VISION_MODE_NONE`'s whatever the flags — so it shows here.
///
/// **Its control**: the count of tracks printed last; an empty dump would diff equal to another empty one.
///
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class PropModelsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "prop-models";

    /// <inheritdoc/>
    public string Summary => "each prop track's slot, first tick and models over its life, sorted, to diff two decoder builds: prop-models <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("prop-models <demo>");
            return;
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        List<string> lines = [];

        foreach (ScenePropTrack track in timeline.Props)
        {
            List<(int Tick, ScenePropFacts Facts)> history = [.. track.FactsHistory];
            string models = string.Join(
                " > ",
                history.Select(entry => entry.Facts.ModelPath).Where((model, at) => at == 0 || model != history[at - 1].Facts.ModelPath));

            lines.Add($"{track.EntityIndex,5} {track.SerialNumber,4} {track.FirstTick,7} {models}");
        }

        lines.Sort(StringComparer.Ordinal);

        foreach (string line in lines)
        {
            output.WriteLine(line);
        }

        output.WriteLine($"tracks {lines.Count}");
    }
}
