using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How far a demo's packet clock leads its frame clock, and what sampling a tick range costs there (B920 port, item 4).
/// </summary>
/// <remarks>
/// **The lead** is each prop keyframe's packet <c>curtime</c> (<c>ScenePropTrack.PacketCurtime</c>, the value a latch
/// prunes on) less the frame clock at its arrival, <c>r − lag(r)</c> (the track's own <c>ClientClock</c>): both carried
/// from production. A lead above the extra 0.05 s (3.33 ticks at 66.67 a second) is what lets a latch cut above a
/// frame's target (<c>LatchCutAbove</c>).
///
/// **The cost**, with a range: <c>DemoTimeline.PropsAt</c> at every whole tick of it in playback order, as the viewer
/// asks once a frame, on a freshly built timeline per round; one warm round, then three, each reported, with the round's
/// first sample apart: it catches the fresh timeline up from the recording's start. **Control**:
/// <c>ScenePropTrack.LatchCutsAbove</c>, counted where <c>LatchCutAbove</c> answers yes, with the floors asked and
/// replayed beside it — a run that counts no cut never took the path it claims to measure. Reports and asserts nothing
/// (D126).
///
/// <code>
///   latch-lead &lt;demo&gt; [from to]
/// </code>
/// </remarks>
public sealed class LatchLeadProbe : IProbe
{
    private const string Usage = "latch-lead <demo> [from to]";

    /// <inheritdoc/>
    public string Name => "latch-lead";

    /// <inheritdoc/>
    public string Summary => "packet clock lead over the frame clock, and PropsAt's cost over a range with LatchCutAbove counted: " + Usage;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Usage);
            return;
        }

        byte[] bytes = File.ReadAllBytes(path);
        DemoTimeline timeline = DemoTimeline.Build(bytes);
        // The demo's own tick, as production's cut reads it (`FloorQueryAt`), not TF2's default.
        double extra = 0.05d / (timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : ScenePropTrack.Tf2TickInterval);
        int keyframes = 0;
        HashSet<int> leadingTicks = [];
        int mostLead = int.MinValue;
        int mostLeadAt = 0;

        foreach (ScenePropTrack track in timeline.Props)
        {
            foreach (int tick in track.Keyframes.Select(keyframe => keyframe.Tick))
            {
                int lead = track.PacketCurtime(tick) - (tick - track.Clock.LagAt(tick));
                keyframes++;

                if (lead > extra)
                {
                    leadingTicks.Add(tick);
                }

                if (lead > mostLead)
                {
                    mostLead = lead;
                    mostLeadAt = tick;
                }
            }
        }

        List<int> leading = [.. leadingTicks.Order()];
        string span = leading.Count > 0 ? string.Create(CultureInfo.InvariantCulture, $", first {leading[0]}, last {leading[^1]}") : string.Empty;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {keyframes} keyframes; most lead {mostLead} ticks at {mostLeadAt}; {leading.Count} ticks with a keyframe leading by more than {extra:0.00}{span}"));

        if (arguments.Count < 3)
        {
            return;
        }

        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        InterpolatedHistory.CountingCosts = true;

        for (int round = 0; round <= 3; round++)
        {
            long building = Stopwatch.GetTimestamp();
            DemoTimeline fresh = DemoTimeline.Build(bytes);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  built in {Stopwatch.GetElapsedTime(building).TotalSeconds:0.0} s"));
            output.Flush();
            List<SceneProp> props = [];
            List<double> samples = [];
            long cuts = ScenePropTrack.LatchCutsAbove;
            long asked = InterpolatedHistory.FloorsAsked;
            long replayed = InterpolatedHistory.FloorsReplayed;
            long frames = 0;

            for (int tick = from; tick <= to; tick++)
            {
                props.Clear();
                long started = Stopwatch.GetTimestamp();
                fresh.PropsAt(tick, props);
                samples.Add((Stopwatch.GetTimestamp() - started) * 1e6d / Stopwatch.Frequency);

                if (tick == from)
                {
                    frames = InterpolatedHistory.FramesReplayed;
                }
            }

            // The frames the floor replays walked after the catch-up (B920 port, part 6).
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  after catch-up: frames replayed {InterpolatedHistory.FramesReplayed - frames}"));

            // The first sample catches a fresh timeline up from the recording's start (a seek), so it is reported apart.
            double catchUp = samples[0];
            samples.RemoveAt(0);
            samples.Sort();
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{(round == 0 ? "warm " : "round")} {round}: catch-up {catchUp / 1e6d:0.0} s; then {samples.Count} samples, total {samples.Sum() / 1000d:0.0} ms, median {samples[samples.Count / 2]:0.0} us, p90 {samples[samples.Count * 9 / 10]:0.0} us, p99 {samples[samples.Count * 99 / 100]:0.0} us, max {samples[^1]:0.0} us; latch cuts above {ScenePropTrack.LatchCutsAbove - cuts}, floors asked {InterpolatedHistory.FloorsAsked - asked}, replayed {InterpolatedHistory.FloorsReplayed - replayed}"));
        }
    }
}
