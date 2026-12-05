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
/// - **late, pruning**: a late pair whose first append's prune removed an entry from the engine's list, for the origin, the
///   angles or the cycle — the case the per-append replay exists for. Exact since review 13: the list is replayed frame by
///   frame with the replay's own prune step and the production `Listed` (see `Pruned`); review 12's count ignored earlier
///   prunes and was an upper bound.
///
/// **The controls**: the resets read off the entries must equal the `Reset()` calls each history counted
/// (<c>InterpolatedHistory.ResetCount</c>, a second instrument, not a restatement — review 12's control derived both of its
/// sides from the same reading), and every reset must show as exactly two reset pairs. **The delay**: every track's own
/// schedule is read, not one track's, and a demo whose schedules hold any step is named.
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
                    simulation.Count(
                        track, track.Simulation, track.Interpolation,
                        [ScenePropTrack.OriginVariable, ScenePropTrack.AnglesVariable]);
                    animation.Count(track, track.Animation, track.Interpolation, [ScenePropTrack.CycleVariable]);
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
        private long _storedResets;
        private long _resetPairs;
        private long _afterReset;
        private long _resetAfterReset;
        private long _rising;
        private long _equal;
        private long _late;
        private long _latePruning;
        private long _walked;
        private long _toWalk;
        private long _regressing;
        private readonly HashSet<(InterpolatedHistory, int)> _lateTicks = [];

        /// <summary>Two changetimes this close are one tick's: the histories store them as floats (B880's stamps).</summary>
        private const double SameTime = 0.0001d;

        public void Count(
            ScenePropTrack track, InterpolatedHistory history, InterpolationSchedule schedule,
            ScenePropTrack.HistoryVariable[] variables)
        {
            _entries += history.Count;
            _storedResets += history.ResetCount;
            bool[] pruned = Pruned(track, history, schedule, variables, out long walked);
            _walked += walked;
            _toWalk += (long)history.Count * variables.Length;
            int newest = int.MinValue;

            for (int index = 0; index < history.Count; index++)
            {
                int received = history.ArrivalAt(index).Received;
                _regressing += received < newest ? 1 : 0;
                newest = Math.Max(newest, received);
            }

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

                double before = history.ChangeTimeAt(index - 1);
                double after = history.ChangeTimeAt(index);

                if (after > before + SameTime)
                {
                    _rising++;
                }
                else if (after >= before - SameTime)
                {
                    _equal++;
                }
                else
                {
                    _late++;
                    _lateTicks.Add((history, history.ArrivalAt(index).Received));

                    if (pruned[index - 1])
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
                if (history.ArrivalAt(entry).Received != received || Math.Abs(history.ChangeTimeAt(entry) - received) > SameTime)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>
        /// For each append, whether its latch's own prune removed anything from the engine's list for any of the history's
        /// variables — the list every earlier prune left, replayed exactly (B891 review 13).
        /// </summary>
        /// <remarks>
        /// **The replay's own step, carried** (B243): every frame from the first arrival to the last, in order, each latch
        /// pruning after its own flush and a frame with no latch pruning once if the variable is listed — `PruneOnce` is
        /// the replay's <c>Truncated</c> and `Listed` the production predicate — so an entry an earlier prune removed is
        /// gone here too. Review 12's count recomputed the cut over the generation's live entries and ignored every earlier
        /// prune, so its figures were upper bounds. A reset's three entries do not prune (`Reset()` calls no `NoteChanged`,
        /// `interpolatedvar.h:740-752`) and start a new list.
        /// </remarks>
        private static bool[] Pruned(
            ScenePropTrack track, InterpolatedHistory history, InterpolationSchedule schedule,
            ScenePropTrack.HistoryVariable[] variables, out long walked)
        {
            bool[] pruned = new bool[history.Count];
            walked = 0;

            if (history.Count == 0)
            {
                return pruned;
            }

            double interval = schedule.IntervalPerTick > 0d ? schedule.IntervalPerTick : ScenePropTrack.Tf2TickInterval;
            double extra = 0.05d / interval;

            foreach (ScenePropTrack.HistoryVariable variable in variables)
            {
                int start = 0;
                int index = 0;
                int frame = history.ArrivalAt(0).Received;

                while (index < history.Count)
                {
                    // **An entry received below the newest arrives with it** (B891 review 14): the player delivers a packet
                    // at the running maximum of the ticks (B878), so a regressing tick joins the batch before it. Review 13's
                    // walk waited for the frame equal to its tick, which had passed, and stopped walking for good.
                    int arrival = Math.Max(history.ArrivalAt(index).Received, frame);

                    for (; frame < arrival; frame++)
                    {
                        if (index > 0 && history.PruneOnce(start, index - 1, frame, CutAt(frame)) is { } kept &&
                            track.Listed(history, frame, schedule, variable))
                        {
                            start = kept;
                        }
                    }

                    double cut = CutAt(arrival);

                    for (; index < history.Count && history.ArrivalAt(index).Received <= arrival; index++)
                    {
                        start = Math.Max(start, history.GenerationStartAt(index));

                        if (!IsReset(history, index) && history.PruneOnce(start, index, arrival, cut) is { } kept)
                        {
                            start = kept;
                            pruned[index] = true;
                        }
                    }

                    frame = arrival + 1;
                }

                // The control (B243): the walk reached every entry, counted where it stopped.
                walked += index;
            }

            return pruned;

            // The production frame target, carried (B243), as `TargetFor`'s `cutOf` takes it.
            double CutAt(int frame) => track.FrameTarget(frame, schedule) - extra;
        }

        public override string ToString() => string.Create(
            CultureInfo.InvariantCulture,
            $"{_entries} entries; control: {_resets} resets read off the entries against {_storedResets} Reset() calls the " +
            $"histories counted, {_resetPairs} reset pairs (expect {2 * _resets}), " +
            $"{_resetAfterReset} a reset beside the next; the prune walk reached {_walked} of {_toWalk} entry-variables " +
            $"({_regressing} entries received below an earlier one); " +
            $"same-tick latch pairs: {_afterReset} after a reset, {_rising} rising, {_equal} equal, {_late} late on {_lateTicks.Count} " +
            $"ticks, {_latePruning} of them pruning");
    }
}
