using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How often one entity's history takes two appends on one tick, how often the second is stamped below the first, and
/// whether any track's interpolation delay ever changes (B891 reviews 11, 12).
/// </summary>
/// <remarks>
/// **Why it matters**: each latch prunes the list as it stands after its own flush (`NoteChanged`,
/// `interpolatedvar.h:649`, `:667`), so two latches on one tick prune twice, and a second stamped below the first flushes
/// what the first's prune kept — which changes the floor only when the first's prune removed something, i.e. held more
/// than three live entries below its cut (`Truncate( i + 3 )`, `:791`).
///
/// **Every figure counts PAIRS of consecutive appends sharing an arrival tick**, not ticks; the late pairs' distinct ticks
/// are printed beside them. Classes, read off the histories the sampler uses (B243: <see cref="InterpolatedHistory.ArrivalAt"/>,
/// <see cref="InterpolatedHistory.ChangeTimeAt(int)"/>, <c>GenerationStartAt</c>):
/// - **reset**: both entries are one `Reset()`'s three (a generation's first three entries, received and stamped at one
///   tick), never a latch; two resets on one tick leave one's third beside the next one's first, counted apart;
/// - **after reset** (Fable): the first entry is a reset's third and the second a latch — not counted as late, though a
///   latch stamped below the reset flushes all three, since every live entry then sits above the cut;
/// - **rising / equal / late**: two latches, the second stamped above, at, or below the first;
/// - **late, pruning**: a late pair whose first append's prune held more than three live entries below its cut — the case
///   the per-append replay exists for. The cut is the frame's target less 0.05 s under the track's own schedule as the
///   frame start knew it, recomputed here from that schedule (the replay never ran on these demos to carry one).
///
/// **The control**: every reset the history stored must show as exactly two reset pairs; the line printed per demo says
/// how many resets were found and how many reset pairs, and a mismatch means the instrument is wrong. **The delay**: every
/// track's own schedule is read, not one track's, and a demo whose schedules hold any step is named.
///
/// Reports and asserts nothing (D126).
/// </remarks>
public sealed class SameTickLatchProbe : IProbe
{
    private const string Usage = "same-tick-latch <demo> [demo...]";

    /// <inheritdoc/>
    public string Name => "same-tick-latch";

    /// <inheritdoc/>
    public string Summary =>
        "same-tick append pairs per history (resets apart, late and pruning-late counted), and any delay step on any track: " +
        Usage;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 1)
        {
            output.WriteLine(Usage);
            return;
        }

        foreach (string name in arguments)
        {
            if (DemoCorpus.Find(name, output) is not { } path)
            {
                output.WriteLine($"No demo named '{name}'.");
                continue;
            }

            DemoTimeline timeline;

            try
            {
                timeline = DemoTimeline.Build(File.ReadAllBytes(path));
            }
            catch (InvalidDataException exception)
            {
                output.WriteLine($"{Path.GetFileName(path)}: not built ({exception.Message})");
                continue;
            }

            Tally simulation = new();
            Tally animation = new();
            int tracks = 0;
            HashSet<InterpolationSchedule> schedules = new(ReferenceEqualityComparer.Instance);

            foreach (IReadOnlyList<ScenePropTrack> list in new[] { timeline.Props, timeline.PlayerTracks })
            {
                foreach (ScenePropTrack track in list)
                {
                    tracks++;
                    schedules.Add(track.Interpolation);
                    simulation.Count(track.Simulation, track.Interpolation);
                    animation.Count(track.Animation, track.Interpolation);
                }
            }

            List<string> delays = [];
            int stepping = 0;

            foreach (InterpolationSchedule schedule in schedules)
            {
                List<string> at = [];

                foreach (int start in schedule.StepStarts)
                {
                    at.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{start}: {schedule.TicksAt(start - 1)}->{schedule.TicksAt(start)}"));
                }

                stepping += at.Count > 0 ? 1 : 0;
                delays.Add(at.Count == 0
                    ? string.Create(CultureInfo.InvariantCulture, $"constant {schedule.TicksAt(0)}")
                    : string.Join(", ", at));
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(path)}: {tracks} tracks, {schedules.Count} schedules ({stepping} with a step: " +
                $"{string.Join("; ", delays)} ticks); simulation {simulation}; animation {animation}"));
        }
    }

    /// <summary>Pairs of consecutive appends sharing an arrival tick, by class.</summary>
    private sealed class Tally
    {
        private long _entries;
        private long _resets;
        private long _resetPairs;
        private long _afterReset;
        private long _resetAfterReset;
        private long _rising;
        private long _equal;
        private long _late;
        private long _latePruning;
        private readonly HashSet<(InterpolatedHistory, int)> _lateTicks = [];

        public void Count(InterpolatedHistory history, InterpolationSchedule schedule)
        {
            _entries += history.Count;

            for (int index = 0; index < history.Count; index++)
            {
                if (IsReset(history, index) && index == history.GenerationStartAt(index))
                {
                    _resets++;
                }

                if (index == 0 || history.ArrivalAt(index).Received != history.ArrivalAt(index - 1).Received)
                {
                    continue;
                }

                bool firstReset = IsReset(history, index - 1);

                // One reset's own pair: both of the same generation. Two resets on one tick (a `SetMaxCount` and a
                // `Reset`, say) put one's third beside the next one's first, which is neither a reset pair nor a latch.
                if (firstReset && IsReset(history, index))
                {
                    if (history.GenerationStartAt(index) == history.GenerationStartAt(index - 1))
                    {
                        _resetPairs++;
                    }
                    else
                    {
                        _resetAfterReset++;
                    }

                    continue;
                }

                if (firstReset)
                {
                    _afterReset++;
                    continue;
                }

                int before = history.ChangeTimeAt(index - 1);
                int after = history.ChangeTimeAt(index);

                if (after > before)
                {
                    _rising++;
                }
                else if (after == before)
                {
                    _equal++;
                }
                else
                {
                    _late++;
                    _lateTicks.Add((history, history.ArrivalAt(index).Received));

                    if (LiveBelowCut(history, index - 1, schedule) > 3)
                    {
                        _latePruning++;
                    }
                }
            }
        }

        /// <summary>Whether an entry is one of a `Reset()`'s three: its generation's first three, at one tick, stamped then.</summary>
        private static bool IsReset(InterpolatedHistory history, int index)
        {
            int start = history.GenerationStartAt(index);

            if (index - start >= 3 || start + 2 >= history.Count || history.GenerationStartAt(start + 2) != start)
            {
                return false;
            }

            int received = history.ArrivalAt(start).Received;

            for (int entry = start; entry < start + 3; entry++)
            {
                if (history.ArrivalAt(entry).Received != received || history.ChangeTimeAt(entry) != received)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>How many live entries of the generation lay below the frame's cut right after the append at index.</summary>
        private static int LiveBelowCut(InterpolatedHistory history, int index, InterpolationSchedule schedule)
        {
            int frame = history.ArrivalAt(index).Received;
            double interval = schedule.IntervalPerTick > 0d ? schedule.IntervalPerTick : ScenePropTrack.Tf2TickInterval;
            double cut = frame - schedule.AsOf(frame - 1).TicksAt(frame) - (0.05d / interval);
            int start = history.GenerationStartAt(index);
            int below = 0;

            for (int entry = start; entry <= index; entry++)
            {
                if (history.ChangeTimeAt(entry) < cut && LiveAfter(history, entry, index, frame))
                {
                    below++;
                }
            }

            return below;
        }

        /// <summary>Whether an entry is still in the list after the append at <paramref name="through"/> on its frame.</summary>
        private static bool LiveAfter(InterpolatedHistory history, int entry, int through, int frame)
        {
            int flushed = history.ArrivalAt(entry).FlushedAt;

            if (flushed != frame)
            {
                return flushed > frame;
            }

            for (int other = entry + 1; other <= through; other++)
            {
                if (history.ArrivalAt(other).Received == frame && history.ChangeTimeAt(other) <= history.ChangeTimeAt(entry))
                {
                    return false;
                }
            }

            return true;
        }

        public override string ToString() => string.Create(
            CultureInfo.InvariantCulture,
            $"{_entries} entries; control: {_resets} resets, {_resetPairs} reset pairs (expect {2 * _resets}), " +
            $"{_resetAfterReset} a reset beside the next; same-tick latch pairs: {_afterReset} after a reset, {_rising} rising, {_equal} equal, {_late} late on {_lateTicks.Count} " +
            $"ticks, {_latePruning} of them pruning");
    }
}
