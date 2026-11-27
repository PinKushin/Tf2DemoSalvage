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

        if (arguments.Count < 1 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Usage);
            return;
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path));
        int sampled = 0;
        int building = 0;
        long copies = InterpolatedHistory.CopiesBuilt;
        long entries = InterpolatedHistory.CopyEntries;
        List<long> samples = [];

        foreach (ScenePropTrack track in timeline.Props)
        {
            int first = track.FirstTick;
            int last = Math.Min(track.EndTick, track.FirstTick + 1_000_000) - 1;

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
            sampled++;

            for (int tick = rise + 1; tick <= Math.Min(rise + 100, last); tick++)
            {
                InterpolationSchedule frame = track.Interpolation.AsOf(ScenePropTrack.UnannouncedRead(tick));
                long started = Stopwatch.GetTimestamp();
                track.Motion(tick, blend: true, frame, view);
                track.At(tick, frame, view);
                samples.Add(Stopwatch.GetTimestamp() - started);
            }

            building += InterpolatedHistory.CopiesBuilt != built ? 1 : 0;
        }

        samples.Sort();
        double micros = 1e6d / Stopwatch.Frequency;
        long kept = InterpolatedHistory.CopyEntries - entries;
        const int bytesPerEntry = (4 * sizeof(int)) + sizeof(byte) + (2 * sizeof(float));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {timeline.Props.Count} props, {sampled} sampled (alive 400+ ticks), {building} built a copy; " +
            $"{InterpolatedHistory.CopiesBuilt - copies} copies, {kept} entries, ~{kept * bytesPerEntry / 1024d:0.0} KiB of entries " +
            $"({bytesPerEntry} B each, list slack not counted); {samples.Count} samples, median " +
            $"{(samples.Count > 0 ? samples[samples.Count / 2] * micros : 0d):0.0} us, p99 " +
            $"{(samples.Count > 0 ? samples[samples.Count * 99 / 100] * micros : 0d):0.0} us, max " +
            $"{(samples.Count > 0 ? samples[^1] * micros : 0d):0.0} us"));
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
