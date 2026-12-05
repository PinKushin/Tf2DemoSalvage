using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What reverse play costs the HUD (B876 fix 16, item 3): the viewer's overlay — `FramePresenter.BuildOverlay`, the production
/// path, with the install's HUD and a GDI that makes no fonts — asked a tick a frame backwards from a tick, each frame timed,
/// against the same number of frames forwards (the control). Reverse play is a played frame, not a seek, so each step back is
/// a reset no seek led to, and runs the HUD's pre-roll before it (D275, `HudPreRollBefore`). Since D276 (fix 17) backwards runs
/// twice, under each `demo_reverse_hud_exact` policy, and each run times the first frame after it stops apart.
/// </summary>
public sealed class ReverseHudProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "reversehud";

    /// <inheritdoc/>
    public string Summary => "the HUD's cost a frame while playing backwards a tick a frame, against forwards: reversehud <demo> <tick> [frames]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2)
        {
            output.WriteLine(Summary);
            return;
        }

        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(arguments[0]), game);
        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int frames = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 20;
        string map = timeline.LevelName ?? string.Empty;

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileName(arguments[0])}, ticks {timeline.FirstTick}-{timeline.LastTick}"));

        foreach ((string way, int step, IReverseHudPolicy policy) in new (string, int, IReverseHudPolicy)[]
        {
            ("forwards", 1, ExactWhenStopped.Instance),
            ("backwards (demo_reverse_hud_exact 0)", -1, ExactWhenStopped.Instance),
            ("backwards (demo_reverse_hud_exact 1)", -1, AlwaysExact.Instance),
        })
        {
            List<string> lines = [];
            FramePresenter presenter = Presenter(game, timeline, map, lines);
            List<double> each = [];

            // The first overlay of a session is a reset no seek led to (its pre-roll from the reach before it): not counted.
            Overlay(presenter, timeline, map, from, reversing: false, policy);

            for (int frame = 1; frame <= frames; frame++)
            {
                long began = Stopwatch.GetTimestamp();

                Overlay(presenter, timeline, map, from + (step * frame), reversing: step < 0, policy);
                each.Add(Stopwatch.GetElapsedTime(began).TotalMilliseconds);
            }

            // The first frame after reverse ends (D276): paused on the last tick, the pre-roll runs once. Not in the median.
            // Only the cheap-reset run owes that pre-roll; the other two time a plain overlay at the same tick, the control.
            int counted = lines.Count;
            long stopped = Stopwatch.GetTimestamp();
            string after = step < 0 && policy is ExactWhenStopped ? "the frame after it stops" : "the same tick again (control, owes no pre-roll)";

            Overlay(presenter, timeline, map, from + (step * frames), reversing: false, policy);
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {way}: {after} {Stopwatch.GetElapsedTime(stopped).TotalMilliseconds:0.0} ms"));
            lines.RemoveRange(counted, lines.Count - counted);

            each.Sort();

            // The item walks' own milliseconds, carried from their lines (B243): the counted frames' only.
            List<string> walks = [.. lines.Where(line => line.StartsWith(FramePresenter.ItemWalkLine, StringComparison.Ordinal)).Skip(1)];
            double walked = walks.Sum(line => double.Parse(line.Split(" in ")[1].Split(' ')[0], CultureInfo.InvariantCulture));

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{way} from {from}, {frames} frames a tick apart: median {each[each.Count / 2]:0.0} ms, worst {each[^1]:0.0} ms, all {each.Sum():0} ms; item walks {walks.Count}, {walked:0} ms of it"));
        }
    }

    private static FramePresenter Presenter(GameContent game, DemoTimeline timeline, string map, List<string> lines)
    {
        EntityModelSet models = new();
        MomentScene moment = new(models, new ViewmodelScene(), NullLogger.Instance);
        MomentPresenter moments = new(moment, new FrameLedger(), NullLogger.Instance) { Source = new TimelineMoments(timeline) };
        FramePresenter presenter = new(
            models,
            moment,
            moments,
            new SoundPresenter(new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance),
            new LineLogger(lines),
            NullLogger.Instance,
            NullLogger.Instance);

        presenter.AttachHud(new HudWindow(
            new NoFonts(),
            () => game,
            () => map,
            tick => (new HudView(timeline, tick, null, null, null, null, 1f, 90f, CameraMode.Free, null), new float[16], default),
            static () => default,
            static () => 1d,
            static () => null,
            static _ => null));

        return presenter;
    }

    private static void Overlay(FramePresenter presenter, DemoTimeline timeline, string map, int tick, bool reversing, IReverseHudPolicy policy) =>
        presenter.BuildOverlay(new OverlayFrame(timeline, null, map, tick, 1920, 1080, new CrosshairSettings(), 0, false, 0.016d, reversing, policy), null);

    /// <summary>Keeps every line logged.</summary>
    private sealed class LineLogger(List<string> lines) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            ArgumentNullException.ThrowIfNull(formatter);
            lines.Add(formatter(state, exception));
        }
    }
}
