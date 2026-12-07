using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What the anchored copy costs on a real recording under an imposed delay rise: copies built, entries kept, time (B891
/// review 13, item 8).
/// </summary>
/// <remarks>
/// **No recording changes its delay** (the delay scan in `docs/verification/README.md`), so on any real demo as played the
/// copy is never built: it exists only inside a rise's reach (`CycleTargetFor`). To size it anyway, each prop track is
/// given a rise of its own at the middle of its life (`cl_interp_ratio` clamped to 10, 8 → 34 ticks) and sampled at the
/// 100 ticks after it, `Motion` then `At` per tick as the viewer runs them, under a view that last set the bones up 200
/// ticks before the rise with the parity it saw then — an entity the view did not draw for those ticks, the case B878 is
/// for. Every figure is carried from the code (B243): <c>CopiesBuilt</c> and <c>CopyEntries</c> are counted where the
/// copy is built; the bytes are those entries times the per-entry storage the history keeps (four ints, one byte, and the
/// width's floats: the cycle and the sequence, two). Reports and asserts nothing (D126).
/// </remarks>
public sealed class AnchoredCopyCostProbe : IProbe
{
    private const string Usage = "anchored-copy-cost <demo>";

    /// <inheritdoc/>
    public string Name => "anchored-copy-cost";

    /// <inheritdoc/>
    public string Summary => "anchored copies built, entries kept and sample time on a real demo under an imposed rise: " + Usage;

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);
        InterpolatedHistory.CountingCosts = true;

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Usage);
            return;
        }

        // **The control first** (B891 review 14): a synthetic track whose view missed one parity change must build exactly one
        // copy, so a 0 below is the demo's and not a broken instrument's. The same shape with a long generation after the
        // reset times the worst first sample: the copy is built whole, every entry of the seed's generation.
        // Warmed once first: the first call through these paths pays the JIT (a cold control's first sample read 50.9 ms).
        Synthetic(generation: 200);
        (long controlCopies, double controlFirst) = Synthetic(generation: 200);
        (long longCopies, double longFirst) = Synthetic(generation: 60_000);
        // And the outliers review 13 left unattributed: a rise long after a track's last arrival replays every frame since.
        Idle(1_000);
        (double idleFirst, long idleFrames) = Idle(100_000);
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"control: {controlCopies} copies (expect 1), first sample {controlFirst:0.0} us; a 60,000-entry generation: " +
            $"{longCopies} copies, first sample {longFirst:0.0} us; a rise 100,000 ticks after the last arrival: first sample " +
            $"{idleFirst:0.0} us, {idleFrames} frames replayed"));

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        int sampled = 0;
        int building = 0;
        int anchored = 0;
        long copies = InterpolatedHistory.CopiesBuilt;
        long entries = InterpolatedHistory.CopyEntries;
        List<long> samples = [];
        List<(long Ticks, int Track, int Tick, int Collections, long Copies, long Frames)> outliers = [];

        foreach (ScenePropTrack track in timeline.Props)
        {
            int first = track.FirstTick;
            // Within the recording (review 14): a track alive to the end carries an `EndTick` past it, which put the imposed
            // rise near tick 500,000 and timed a floor replay over every frame since the last arrival.
            int last = Math.Min(track.EndTick, timeline.LastTick) - 1;

            if (last - first < 400)
            {
                continue;
            }

            int rise = (first + last) / 2;
            int setUp = rise - 200;
            track.Interpolation = InterpolationSchedule.From(
                new ClientInterp(), new ServerConVars(), [(rise, Ratio(10))], timeline.IntervalPerTick);
            BoneSetup view = new(setUp, track.Held(setUp) is { } seen ? seen.NewSequenceParity : 0, null);
            long built = InterpolatedHistory.CopiesBuilt;
            bool found = false;
            sampled++;

            for (int tick = rise + 1; tick <= Math.Min(rise + 100, last); tick++)
            {
                InterpolationSchedule frame = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));
                int collections = GC.CollectionCount(0);
                long copiesBefore = InterpolatedHistory.CopiesBuilt;
                long framesBefore = InterpolatedHistory.FramesReplayed;
                long started = Stopwatch.GetTimestamp();
                track.Motion(tick, blend: true, frame, view);
                track.At(tick, frame, view);
                long took = Stopwatch.GetTimestamp() - started;
                samples.Add(took);
                outliers.Add((took, track.EntityIndex, tick,
                    GC.CollectionCount(0) - collections, InterpolatedHistory.CopiesBuilt - copiesBefore,
                    InterpolatedHistory.FramesReplayed - framesBefore));
                found |= track.CycleAnchor(tick, view) is not null;
            }

            building += InterpolatedHistory.CopiesBuilt != built ? 1 : 0;
            anchored += found ? 1 : 0;
            outliers.Sort((left, right) => right.Ticks.CompareTo(left.Ticks));
            outliers.RemoveRange(Math.Min(3, outliers.Count), outliers.Count - Math.Min(3, outliers.Count));
        }

        samples.Sort();
        double micros = 1e6d / Stopwatch.Frequency;
        long kept = InterpolatedHistory.CopyEntries - entries;
        const int bytesPerEntry = (4 * sizeof(int)) + sizeof(byte) + (2 * sizeof(float));
        string slowest = string.Join(", ", outliers.ConvertAll(slow => string.Create(
            CultureInfo.InvariantCulture,
            $"entity {slow.Track} tick {slow.Tick} {slow.Ticks * micros:0.0} us ({slow.Collections} GCs, {slow.Copies} copies built, {slow.Frames} frames replayed)")));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {timeline.Props.Count} props, {sampled} sampled (alive 400+ ticks), {anchored} with a " +
            $"view's unseen reset, {building} built a copy (the rest held by the stored reset); " +
            $"{InterpolatedHistory.CopiesBuilt - copies} copies, {kept} entries, ~{kept * bytesPerEntry / 1024d:0.0} KiB of entries " +
            $"({bytesPerEntry} B each, list slack not counted); {samples.Count} samples, median " +
            $"{(samples.Count > 0 ? samples[samples.Count / 2] * micros : 0d):0.0} us, p99 " +
            $"{(samples.Count > 0 ? samples[samples.Count * 99 / 100] * micros : 0d):0.0} us, max " +
            $"{(samples.Count > 0 ? samples[^1] * micros : 0d):0.0} us; slowest: {slowest}"));
    }

    /// <summary>A door that moved for 300 ticks and then received nothing, sampled just after a rise <paramref name="after"/> ticks later.</summary>
    /// <param name="after">The ticks from the last arrival to the rise.</param>
    /// <returns>The first sample's time in microseconds, and the frames the floor replayed.</returns>
    private static (double FirstMicros, long Frames) Idle(int after)
    {
        ScenePropTrack track = new(entityIndex: 1, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [(300 + after, Ratio(10))], 0.015d),
        };

        for (int tick = 0; tick <= 300; tick++)
        {
            track.Add(tick, new ScenePose { X = tick, Cycle = (tick % 100) / 100f }, appliedAt: tick, animationAppliedAt: tick);
        }

        int sample = 301 + after;
        InterpolationSchedule frame = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(sample));
        long frames = InterpolatedHistory.FramesReplayed;
        long started = Stopwatch.GetTimestamp();
        track.Motion(sample, blend: true, frame, null);
        track.At(sample, frame, null);
        long took = Stopwatch.GetTimestamp() - started;

        return (took * 1e6d / Stopwatch.Frequency, InterpolatedHistory.FramesReplayed - frames);
    }

    /// <summary>
    /// A synthetic door whose cycle latches every tick, with one parity change the view never saw and the stored history
    /// never reset (only `Add`), a rise just after it, and the time of the first sample after the rise.
    /// </summary>
    /// <param name="generation">How many updates follow the parity change, all of the copy's generation.</param>
    /// <returns>The copies built and the first sample's time in microseconds.</returns>
    private static (long Copies, double FirstMicros) Synthetic(int generation)
    {
        const int Change = 300;
        ScenePropTrack track = new(entityIndex: 1, "models/props_gameplay/door.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [(Change + 50, Ratio(10))], 0.015d),
        };

        for (int tick = 0; tick <= Change + generation; tick++)
        {
            ScenePose pose = new() { Cycle = (tick % 100) / 100f, NewSequenceParity = tick >= Change ? 1 : 0 };
            track.Add(tick, pose, appliedAt: tick, animationAppliedAt: tick);
        }

        BoneSetup view = new(Change - 100, 0, null);
        int sample = Change + 51;
        InterpolationSchedule frame = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(sample));
        long copies = InterpolatedHistory.CopiesBuilt;
        long started = Stopwatch.GetTimestamp();
        track.Motion(sample, blend: true, frame, view);
        track.At(sample, frame, view);
        long took = Stopwatch.GetTimestamp() - started;

        return (InterpolatedHistory.CopiesBuilt - copies, took * 1e6d / Stopwatch.Frequency);
    }

    private static ServerConVars Ratio(int value)
    {
        ServerConVars vars = new();
        string text = value.ToString(CultureInfo.InvariantCulture);
        vars.Apply(new SetConVarMessage(
        [
            new KeyValuePair<string, string>("sv_client_min_interp_ratio", text),
            new KeyValuePair<string, string>("sv_client_max_interp_ratio", text),
        ]));
        return vars;
    }
}
