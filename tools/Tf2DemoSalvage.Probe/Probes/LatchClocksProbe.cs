using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Every prop keyframe's two latch clocks as the production timeline stamped them, one line each, for a before/after
/// diff of a change to how tick-encoded times are decoded (B880 review 8).
/// </summary>
/// <remarks>
/// **The number the code USED, carried** (B243): `ScenePropTrack.AppliedAt` and `AnimationAppliedAt` are what
/// `DemoTimeline.RecordProp` handed `Add`, so two runs of this on two builds disagree exactly where the stamps do. The
/// last line counts keyframes and how many have each clock off the packet tick — its control: a recording whose
/// entities send their times must show nonzero there, or the instrument reads nothing.
///
/// <code>
///   latch-clocks z1800 > before.txt
/// </code>
/// </remarks>
public sealed class LatchClocksProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "latch-clocks";

    /// <inheritdoc/>
    public string Summary => "each prop keyframe's appliedAt and animationAppliedAt, for a before/after diff: latch-clocks <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("latch-clocks <demo>");
            return;
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        int keyframes = 0;
        int simulationOff = 0;
        int animationOff = 0;

        foreach (ScenePropTrack track in timeline.Props.OrderBy(track => track.EntityIndex).ThenBy(track => track.FirstTick))
        {
            for (int index = 0; index < track.Keyframes.Count; index++)
            {
                int tick = track.Keyframes[index].Tick;
                int applied = track.AppliedAt(index);
                int animated = track.AnimationAppliedAt(index);

                keyframes++;
                simulationOff += applied != tick ? 1 : 0;
                animationOff += animated != tick ? 1 : 0;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"{track.EntityIndex} {tick} {applied} {animated}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"TOTAL keyframes {keyframes}, appliedAt off the tick {simulationOff}, animationAppliedAt off the tick {animationOff}"));
    }
}
