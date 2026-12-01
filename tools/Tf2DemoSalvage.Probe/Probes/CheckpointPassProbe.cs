using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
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
/// 2. **The pass**: its own line (time, of it decoding) and the managed heap it leaves held once it has ended (its store),
///    after a full collection, against before it started.
/// 3. **An approximate seek**: a seek to <c>tick</c> while a pass is held unstarted, timed by the presenter's own line.
/// <code>
///   checkpoint-pass z1800 30000 2000
/// </code>
/// </remarks>
public sealed class CheckpointPassProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "checkpoint-pass";

    /// <inheritdoc/>
    public string Summary =>
        "D271: ms a tick full vs light (and their checkpoints equal), the background pass's time and retained heap, an approximate seek's ms: " +
        "checkpoint-pass <demo> <seek tick> [compare ticks 2000]";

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

        long each = CompareSteps(output, Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), compare);
        ApproximateSeek(output, Pipe(live), seekTo);

        // `steps`: the comparison and the seek only, for a profile of the steps.
        if (arguments.Count > 3 && arguments[3] == "steps")
        {
            return;
        }

        // The heap the last collection left, before the pass and at its largest while it runs: what its own timeline and
        // pipeline cost while they live (sampled each half second, so a peak between samples is missed).
        long before = GC.GetGCMemoryInfo().HeapSizeBytes;
        long peak = before;
        LineLogger passLog = new();
        using CheckpointPass pass = new(live, _ => Pipe(ProbeInstall.Timeline(file, TextWriter.Null)), passLog);

        while (!pass.Join(TimeSpan.FromMilliseconds(500)))
        {
            peak = Math.Max(peak, GC.GetGCMemoryInfo().HeapSizeBytes);
        }

        output.WriteLine(string.Join(Environment.NewLine, passLog.Lines));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"pass: {pass.Into.Count} checkpoints, {each / 1024d:0.0} KiB each at the compare's last tick, {pass.Into.Count * each / 1048576d:0.00} MiB held for all at that size; " +
            $"heap while it ran: {before / 1048576d:0} MiB before, {peak / 1048576d:0} MiB at its sampled peak; failed: {pass.Failed?.Message ?? "no"}"));
    }

    /// <summary>Times a full and a light step over the same ticks and compares every checkpoint they keep.</summary>
    /// <returns>The bytes one checkpoint of the light pipeline's last tick allocates: the least of five copies, every byte kept.</returns>
    private static long CompareSteps(TextWriter output, Posing full, Posing light, int ticks)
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

        return each;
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
            NullLogger.Instance)
        {
            RewindsAtOnce = true,
        };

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
