using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What D271's light step and background pass cost on a real demo, and whether the light step keeps what a full step keeps.
/// </summary>
/// <remarks>
/// **Three measurements, each through the production code** — `LightStep`, `CheckpointPass`, `FramePresenter` — over pipelines
/// bound by the window's own methods (`LevelSystems.Bind`, `LevelSystems.BindGame`, `MomentPresenter.Hear`). The source is a
/// bare `TimelineMoments`, as `rewind-cost`'s: no recorder prediction or corpse delegates, which `DemoSystems.Bind` adds and
/// no light step reads for a SourceTV demo. No device: the pre-roll's window poses with the view that sees nothing.
///
/// 1. **ms a tick, full against light**: two pipelines over two timelines of the same file, one posing each tick in full
///    (entities only, the view that sees nothing — the pre-roll's step before D271) and one through `LightStep`, from the first
///    tick for <c>ticks</c>; each checkpoint's fingerprints compared (the control: the count compared, and that they move).
/// 2. **The pass**, over a second whole timeline as production runs it (B876): its own line (time, of it decoding), every
///    checkpoint it kept compared with the full step's from (1), and with <c>heap</c> the live heap before it and at its
///    sampled peak.
/// 3. **An approximate seek**: a seek to <c>tick</c> while a pass is held unstarted, timed by the presenter's own line.
/// 4. With <c>snap</c> alone: the approximate seek, then playback while the pass catches up, and each frame of the exact
///    rebuild it is owed (D271; B876 review 7 B), its worst frame reported.
/// <code>
///   checkpoint-pass z1800 30000 2000
///   checkpoint-pass z1800 30000 0 snap
/// </code>
/// </remarks>
public sealed class CheckpointPassProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "checkpoint-pass";

    /// <inheritdoc/>
    public string Summary =>
        "D271: ms a tick full vs light (and their checkpoints equal), the background pass's time and retained heap, an approximate seek's ms: " +
        "checkpoint-pass <demo> <seek tick> [compare ticks 2000] [steps: no pass | heap: sample the pass's live heap | snap: playback frames while an approximate seek's exact rebuild lands]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int seekTo = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int compare = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 2000;
        byte[] file = File.ReadAllBytes(path);
        DemoTimeline live = ProbeInstall.Timeline(file, output);
        string mapName = Core.Container.DemoHeader.Parse(file).MapName;

        if (mapName.Length == 0 || ProbeInstall.Map(mapName) is not { } mapPath || ProbeInstall.Game(output) is not { Archives.IsEmpty: false } game)
        {
            output.WriteLine("The demo's map or the game could not be found.");
            return;
        }

        LoadedMap map = LoadedMap.Read(File.ReadAllBytes(mapPath), game, live, 0, NullLoggerFactory.Instance, mapPath);

        Posing Pipe(DemoTimeline timeline)
        {
            EntityModelSet models = new();
            MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance)
            {
                SequenceEra = SequenceEras.Shipped.EraFor(timeline.NetworkProtocol),
                Viewmodels = new TimelineViewmodels(timeline),
            };
            MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };
            PlayerAppearances appearances = new(NullLogger.Instance) { Timeline = timeline };

            moments.Hear(models);
            LevelSystems.Bind(moment, models, map, LevelLighting.Unlit(NullLogger.Instance));
            LevelSystems.BindGame(moment, appearances, game);
            moments.Appearances = appearances;

            return new Posing(timeline, models, moment, moments);
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(path)}, ticks {live.FirstTick}-{live.LastTick}"));

        // `snap`: the approximate seek, then playback while the pass catches up, and the frames its exact rebuild takes.
        if (arguments.Count > 3 && arguments[3] == "snap")
        {
            SnapDuringPlayback(output, Pipe(live), _ => Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), seekTo);
            return;
        }

        (long each, SceneCheckpoints played) = CompareSteps(output, Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), compare);
        ApproximateSeek(output, Pipe(live), seekTo);

        // `steps`: the comparison and the seek only, for a profile of the steps.
        if (arguments.Count > 3 && arguments[3] == "steps")
        {
            return;
        }

        // The production pass over a second whole timeline (B876, the lead's call), every checkpoint compared with the full
        // step's above (a playthrough's, over the compare's ticks). `heap` samples the live heap, which pauses the pass, so its
        // time is not the pass's.
        bool heap = arguments.Skip(3).Contains("heap");
        using CheckpointPass pass = RunPass(output, "whole", live, _ => Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), each, heap);
        int compared = 0;
        int differ = 0;

        for (int tick = live.FirstTick; tick <= Math.Min(live.LastTick, pass.Reached); tick++)
        {
            if (played.FingerprintAt(tick) is not { } expected)
            {
                continue;
            }

            compared++;

            if (pass.Into.FingerprintAt(tick) != expected)
            {
                differ++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  DIFFER at {tick}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"pass against the full step: {compared} checkpoints compared, {differ} differing; the pass kept {pass.Into.Count}"));
    }

    /// <summary>
    /// Runs a pass to its end, sampling the heap each half second — before it, and at its largest while it runs: what its own
    /// timeline or walk and pipeline cost while they live (a peak between samples is missed) — and prints its own line.
    /// </summary>
    private static CheckpointPass RunPass(TextWriter output, string name, DemoTimeline live, Func<CancellationToken, Posing?> open, long each, bool heap)
    {
        long before = Live();
        long peak = before;
        LineLogger passLog = new();
        CheckpointPass pass = new(live, open, passLog);

        // The live heap, after a full compacting collection, every five seconds: what the pass holds, not what it has yet to
        // collect. The collections pause it, so a `heap` run's time is not the pass's; a run without it is.
        while (!pass.Join(TimeSpan.FromSeconds(5)))
        {
            peak = heap ? Math.Max(peak, Live()) : peak;
        }

        // Once it has ended: its timeline and pipeline released, its store kept.
        long after = heap ? Live() : before;

        output.WriteLine(string.Join(Environment.NewLine, passLog.Lines));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{name} pass: {pass.Into.Count} checkpoints, {each / 1024d:0.0} KiB each at the compare's last tick, {pass.Into.Count * each / 1048576d:0.00} MiB held for all at that size; " +
            $"live heap: {before / 1048576d:0} MiB before, {peak / 1048576d:0} MiB at its sampled peak, {after / 1048576d:0} MiB once it ended{(heap ? string.Empty : " (not sampled)")}; failed: {pass.Failed?.ToString() ?? "no"}"));

        return pass;
    }

    /// <summary>The heap after a full compacting collection, as `timeline-windows` measures it.</summary>
    private static long Live()
    {
#pragma warning disable S1215
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
#pragma warning restore S1215
        GC.WaitForPendingFinalizers();
        return GC.GetGCMemoryInfo(GCKind.Any).HeapSizeBytes;
    }

    /// <summary>Times a full and a light step over the same ticks and compares every checkpoint they keep.</summary>
    /// <returns>
    /// The bytes one checkpoint of the light pipeline's last tick allocates (the least of five copies, every byte kept), and
    /// the full step's checkpoints: a playthrough's, which the pass is compared with.
    /// </returns>
    private static (long Each, SceneCheckpoints Played) CompareSteps(TextWriter output, Posing full, Posing light, int ticks)
    {
        SceneCheckpoints fullKept = new();
        SceneCheckpoints lightKept = new();
        DemoTimeline timeline = full.Timeline;
        int last = Math.Min(timeline.LastTick, timeline.FirstTick + ticks);
        LightStep step = new(light.Moments, light.Moment, light.Models);
        long fullTicks = 0;
        long lightTicks = 0;

        full.Moment.EntitiesOnly = true;
        full.Models.SimulatesOnly = true;
        full.Moments.PreRolls = true;

        for (int tick = timeline.FirstTick; tick <= last; tick++)
        {
            long began = Stopwatch.GetTimestamp();

            full.Moments.Show(tick, LightStep.View(tick));
            full.Moments.PoseNow(ViewFrustum.Nothing);
            full.Models.TakeFiredEvents([]);

            long between = Stopwatch.GetTimestamp();

            step.Step(tick);

            long ended = Stopwatch.GetTimestamp();

            fullTicks += between - began;
            lightTicks += ended - between;
            fullKept.Keep(tick, full.Models, full.Moments.Source);
            lightKept.Keep(tick, light.Models, light.Moments.Source);
        }

        int compared = 0;
        int differ = 0;
        HashSet<string> seen = [];

        for (int tick = timeline.FirstTick; tick <= last; tick++)
        {
            if (fullKept.FingerprintAt(tick) is not { } expected)
            {
                continue;
            }

            compared++;
            seen.Add(expected.Models + expected.Feet);

            if (lightKept.FingerprintAt(tick) != expected)
            {
                differ++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  DIFFER at {tick}"));
            }
        }

        int count = last - timeline.FirstTick + 1;

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"steps over {count} ticks from {timeline.FirstTick}: full {fullTicks * 1000d / Stopwatch.Frequency / count:0.000} ms a tick, light {lightTicks * 1000d / Stopwatch.Frequency / count:0.000} ms a tick; " +
            $"checkpoints compared {compared} ({seen.Count} distinct), differing {differ}"));

        long each = long.MaxValue;

        for (int copy = 0; copy < 5; copy++)
        {
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            GC.KeepAlive(light.Models.Save());
            GC.KeepAlive(light.Moments.Source?.SaveFeet());
            each = Math.Min(each, GC.GetAllocatedBytesForCurrentThread() - allocated);
        }

        return (each, fullKept);
    }

    /// <summary>Seeks to a tick while a pass is held unstarted: the approximate rebuild, timed by the presenter's line.</summary>
    private static void ApproximateSeek(TextWriter output, Posing live, int tick)
    {
        using ManualResetEventSlim never = new();
        LineLogger render = new();
        FramePresenter frames = new(
            live.Models,
            live.Moment,
            live.Moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            render,
            NullLogger.Instance,
            NullLogger.Instance);

        using CheckpointPass held = new(
            live.Timeline,
            token =>
            {
                never.Wait(token);
                return null;
            },
            NullLogger.Instance);

        ViewFrame Frame(double shown) =>
            new(live.Timeline, null, null, (int)shown, shown, false, false, null, 1280, 720, 0.016f, 0d, true, true, true, 2048, 50);

        frames.Follow(held);

        long began = Stopwatch.GetTimestamp();

        frames.ShowMoment(
            Frame(tick),
            tick,
            null,
            shown =>
            {
                live.Moments.Show(shown, new MomentView((int)shown, false, null, null, 54f, Playing: false));
                return Frame(shown);
            },
            1);

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"approximate seek to {tick}: {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms in all, approximate {frames.Approximate}; {string.Join(" | ", render.Lines)}"));
        held.Cancel();
    }

    /// <summary>
    /// An approximate seek to <paramref name="tick"/> ahead of a pass, then playback a tick a frame — paced at one frame per
    /// 15 ms while the pass runs (the frame's wait is the pass's join) — as the viewer's frame runs it: <c>StepSkip</c> first,
    /// the transport's show when no skip took the frame. Each frame timed; the frames the owed exact rebuild takes (from the
    /// one that begins it, `Approximate` turning false, to the landing) reported apart, with their worst, and the
    /// presenter's own rebuild line carried.
    /// </summary>
    private static void SnapDuringPlayback(TextWriter output, Posing live, Func<CancellationToken, Posing?> open, int tick)
    {
        using ManualResetEventSlim gate = new();
        LineLogger render = new();
        FramePresenter frames = new(
            live.Models,
            live.Moment,
            live.Moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            render,
            NullLogger.Instance,
            NullLogger.Instance)
        {
            // As the window's session sets it (`ViewerSession.Window`): a seek spreads over drawn frames.
            SkipsAcrossFrames = true,
        };
        using CheckpointPass pass = new(
            live.Timeline,
            token =>
            {
                gate.Wait(token);
                return open(token);
            },
            NullLogger.Instance);

        ViewFrame Frame(double shown) =>
            new(live.Timeline, null, null, (int)shown, shown, false, false, null, 1280, 720, 0.016f, live.Timeline.IntervalPerTick, true, true, true, 2048, 50);

        ViewFrame Shows(double shown)
        {
            live.Moments.Show(shown, new MomentView((int)shown, false, null, null, 54f, Playing: true));
            return Frame(shown);
        }

        frames.Follow(pass);

        long began = Stopwatch.GetTimestamp();

        frames.ShowMoment(Frame(tick), tick, null, Shows, 1);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"approximate seek to {tick}: {Stopwatch.GetElapsedTime(began).TotalMilliseconds:0} ms, approximate {frames.Approximate}"));
        gate.Set();

        int shownTick = tick;
        List<double> playing = [];
        List<double> rebuilding = [];
        List<double> approximating = [];
        bool inRebuild = false;

        while (shownTick < live.Timeline.LastTick)
        {
            pass.Join(TimeSpan.FromMilliseconds(15));

            bool wasApproximate = frames.Approximate;
            long frameBegan = Stopwatch.GetTimestamp();

            frames.HostFrame(true);
            bool skipped = frames.StepSkip(Frame(shownTick));

            if (!skipped)
            {
                shownTick++;
                frames.ShowMoment(Frame(shownTick), shownTick, null, Shows, 1);
            }

            frames.HostFrame(false);

            double ms = Stopwatch.GetElapsedTime(frameBegan).TotalMilliseconds;

            inRebuild |= wasApproximate && !frames.Approximate;

            if (inRebuild && skipped)
            {
                rebuilding.Add(ms);
            }
            else if (inRebuild)
            {
                break;
            }
            else if (skipped && shownTick == tick)
            {
                approximating.Add(ms);
            }
            else
            {
                playing.Add(ms);
            }
        }

        playing.Sort();
        rebuilding.Sort();
        approximating.Sort();

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"the approximate seek's frames: {approximating.Count}, worst {(approximating.Count > 0 ? approximating[^1] : 0):0.00} ms; played {playing.Count} frames before the snap (to {shownTick}): median {(playing.Count > 0 ? playing[playing.Count / 2] : 0):0.00} ms, worst {(playing.Count > 0 ? playing[^1] : 0):0.00} ms; " +
            $"the exact rebuild: {rebuilding.Count} frames, median {(rebuilding.Count > 0 ? rebuilding[rebuilding.Count / 2] : 0):0.00} ms, worst {(rebuilding.Count > 0 ? rebuilding[^1] : 0):0.00} ms; pass reached {pass.Reached}; " +
            $"{string.Join(" | ", render.Lines)}"));
        pass.Cancel();
    }

    /// <summary>Keeps every line logged.</summary>
    private sealed class LineLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);

            lock (Lines)
            {
                Lines.Add(formatter(state, exception));
            }
        }
    }
}
