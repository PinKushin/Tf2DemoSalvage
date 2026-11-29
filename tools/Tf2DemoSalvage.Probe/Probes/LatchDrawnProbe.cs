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
/// count is `ScenePropTrack.Simulation.Count` (one entry per latch the track took), the moved and held counts are the
/// track's own (`UpdatesMovedOrTurned`, `UpdatesHeld`: counted inside `ScenePropTrack.Add` where the latch is decided,
/// B880 review 10 — review 9 recomputed "moved" here from stored keyframes, a second route), and the drawn places come
/// from `DemoTimeline.PropsAt` playing forward — what the viewer draws. Lines:
///
/// <code>
///   K entity firstTick index tick appliedAt animationAppliedAt
///   L entity firstTick simulationEntries keyframes movedOrTurned held
///   D tick entity x y z pitch yaw roll
/// </code>
///
/// The last line totals them. Its controls: the moved count, which a recording whose props move must show nonzero, and
/// for a diff of D lines between two builds, a recording whose clocks never part (`z1800`) against one whose do — the
/// first must read 0 and the second not, or the diff reads nothing. `ScenePropTrack.Animation` is public for this probe.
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
        long moved = 0;
        long held = 0;
        long latches = 0;

        foreach (ScenePropTrack track in timeline.Props.OrderBy(track => track.EntityIndex).ThenBy(track => track.FirstTick))
        {
            for (int index = 0; index < track.Keyframes.Count; index++)
            {
                keyframes++;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"K {track.EntityIndex} {track.FirstTick} {index} {track.Keyframes[index].Tick} {track.AppliedAt(index)} {track.AnimationAppliedAt(index)}"));
            }

            latches += track.Simulation.Count;
            moved += track.UpdatesMovedOrTurned;
            held += track.UpdatesHeld;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"L {track.EntityIndex} {track.FirstTick} {track.Simulation.Count} {track.Keyframes.Count} {track.UpdatesMovedOrTurned} {track.UpdatesHeld}"));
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
            $"TOTAL keyframes {keyframes}, updates moved or turned {moved}, updates held (no latch) {held}, simulation latches {latches}, drawn places {places}"));
    }
}
