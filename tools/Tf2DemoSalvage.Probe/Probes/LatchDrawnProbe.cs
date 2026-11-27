using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What a change to the latch clocks did to the picture: every prop keyframe's stamps with whether it moved or turned,
/// each track's simulation-history entry count, and every drawn prop's place at a stepped tick — one line each, for a
/// before/after diff between two builds (B880 review 9).
/// </summary>
/// <remarks>
/// **Production's values, carried** (B243): the stamps are `ScenePropTrack.AppliedAt`/`AnimationAppliedAt`, the latch
/// count is `ScenePropTrack.Simulation.Count` (one entry per latch the track took), and the drawn places come from
/// `DemoTimeline.PropsAt` playing forward — what the viewer draws. Lines:
///
/// <code>
///   K entity firstTick index tick appliedAt animationAppliedAt movedOrTurned
///   L entity firstTick simulationEntries keyframes
///   D tick entity x y z pitch yaw roll
/// </code>
///
/// The last line totals them. Its control is the moved count: a recording whose props move must show nonzero, or the
/// comparison reads nothing.
/// </remarks>
public sealed class LatchDrawnProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "latch-drawn";

    /// <inheritdoc/>
    public string Summary => "prop stamps, latch counts and drawn places for a before/after diff: latch-drawn <demo> [step]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("latch-drawn <demo> [step]");
            return;
        }

        int step = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 11;
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        int keyframes = 0;
        int moved = 0;
        long latches = 0;

        foreach (ScenePropTrack track in timeline.Props.OrderBy(track => track.EntityIndex).ThenBy(track => track.FirstTick))
        {
            ScenePose? previous = null;

            for (int index = 0; index < track.Keyframes.Count; index++)
            {
                ScenePose pose = track.Keyframes[index].Pose;
                bool movedOrTurned = previous is not { } before ||
                    Differs(before.X, pose.X) || Differs(before.Y, pose.Y) || Differs(before.Z, pose.Z) ||
                    Differs(before.Pitch, pose.Pitch) || Differs(before.Yaw, pose.Yaw) || Differs(before.Roll, pose.Roll);

                keyframes++;
                moved += movedOrTurned && previous is not null ? 1 : 0;
                previous = pose;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"K {track.EntityIndex} {track.FirstTick} {index} {track.Keyframes[index].Tick} {track.AppliedAt(index)} {track.AnimationAppliedAt(index)} {(movedOrTurned ? 1 : 0)}"));
            }

            latches += track.Simulation.Count;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"L {track.EntityIndex} {track.FirstTick} {track.Simulation.Count} {track.Keyframes.Count}"));
        }

        List<SceneProp> drawn = [];
        long places = 0;

        for (int tick = timeline.FirstTick; tick <= timeline.LastTick; tick += step)
        {
            drawn.Clear();
            timeline.PropsAt(tick, drawn);

            foreach (SceneProp prop in drawn.OrderBy(prop => prop.EntityIndex))
            {
                ScenePose pose = prop.Pose;

                places++;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"D {tick} {prop.EntityIndex} {pose.X:R} {pose.Y:R} {pose.Z:R} {pose.Pitch:R} {pose.Yaw:R} {pose.Roll:R}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"TOTAL keyframes {keyframes}, moved or turned {moved}, simulation latches {latches}, drawn places {places}"));
    }

    /// <summary>The engine's exact float <c>!=</c> (<c>Vector::operator!=</c>), spelled so S1244 accepts it.</summary>
    private static bool Differs(float a, float b) => a.CompareTo(b) != 0;
}
