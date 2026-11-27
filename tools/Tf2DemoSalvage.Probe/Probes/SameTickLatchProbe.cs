using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How often one entity's history takes two appends on one tick, and how often the second is stamped at or below the
/// first (B891 review 11).
/// </summary>
/// <remarks>
/// **Why it matters**: each latch prunes the list as it stands after its own flush (`NoteChanged`,
/// `interpolatedvar.h:649`, `:667`), so two latches on one tick prune twice, and a second stamped at or below the first
/// flushes what the first's prune kept. The pruned floor models that per append; this counts how often real recordings
/// exercise it.
///
/// **Read off the histories the sampler uses** (B243): <see cref="InterpolatedHistory.ArrivalAt"/> and
/// <see cref="InterpolatedHistory.ChangeTimeAt(int)"/> are the numbers the replay walks. A `Reset()` appends three entries
/// at one tick sharing one changetime, so equal changetimes are reported apart from the rest: they are resets or a latch
/// that flushed its own tick's earlier latch, and the probe does not tell them apart. **The control**: the reset triples
/// must show up as equal-changetime pairs wherever a track restarted its sequence; a run that reports none of those on a
/// demo with sequence restarts is not reading the histories.
///
/// Reports and asserts nothing (D126).
/// </remarks>
public sealed class SameTickLatchProbe : IProbe
{
    private const string Usage = "same-tick-latch <demo> [demo...]";

    /// <inheritdoc/>
    public string Name => "same-tick-latch";

    /// <inheritdoc/>
    public string Summary => "how often an entity's history takes two appends on one tick, and how often late: " + Usage;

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

            DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
            Tally simulation = new();
            Tally animation = new();
            int tracks = 0;

            foreach (IReadOnlyList<ScenePropTrack> list in new[] { timeline.Props, timeline.PlayerTracks })
            {
                foreach (ScenePropTrack track in list)
                {
                    tracks++;
                    simulation.Count(track.Simulation);
                    animation.Count(track.Animation);
                }
            }

            // The interpolation amount's steps, which is where the pruned floor's replay runs at all (B891 review 11, the
            // cost question): read off a track's own schedule, the one its samples use.
            string steps = "no track";

            if (timeline.Props.Count > 0 || timeline.PlayerTracks.Count > 0)
            {
                InterpolationSchedule schedule =
                    (timeline.Props.Count > 0 ? timeline.Props[0] : timeline.PlayerTracks[0]).Interpolation;
                List<string> at = [];

                foreach (int start in schedule.StepStarts)
                {
                    at.Add(string.Create(
                        CultureInfo.InvariantCulture,
                        $"{start}: {schedule.TicksAt(start - 1)}->{schedule.TicksAt(start)} ticks"));
                }

                steps = at.Count == 0
                    ? string.Create(CultureInfo.InvariantCulture, $"constant {schedule.TicksAt(0)} ticks")
                    : string.Join(", ", at);
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(path)}: {tracks} tracks; simulation {simulation}; animation {animation}; delay {steps}"));
        }
    }

    /// <summary>Pairs of consecutive appends sharing an arrival tick.</summary>
    private sealed class Tally
    {
        private long _entries;
        private long _rising;
        private long _equal;
        private long _late;

        public void Count(InterpolatedHistory history)
        {
            _entries += history.Count;

            for (int index = 1; index < history.Count; index++)
            {
                if (history.ArrivalAt(index).Received != history.ArrivalAt(index - 1).Received)
                {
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
                }
            }
        }

        public override string ToString() => string.Create(
            CultureInfo.InvariantCulture,
            $"{_entries} entries, same-tick pairs: {_rising} rising, {_equal} equal changetime, {_late} late");
    }
}
