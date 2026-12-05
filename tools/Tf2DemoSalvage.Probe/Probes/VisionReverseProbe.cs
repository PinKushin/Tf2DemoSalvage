using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;


using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What reverse play (D246) costs the vision renders, a frame at a time, by checkpoint spacing (B873 review 13b, item 1).
/// </summary>
/// <remarks>
/// Every reverse frame is a backward jump, which reloads: `VisionRenders` replays from the file's start, or from its last
/// checkpoint at or before the frame. This plays <c>seconds</c> of reverse at <c>fps</c> frames a second from
/// <c>tick</c> through `LocalVisionHistory.FrameAt`, the production call, once per spacing, after one opening jump to
/// <c>tick</c> as the viewer makes. It prints the mean ms and allocated bytes a frame, and the loops replayed a frame
/// (carried from `VisionRenders.ReplayedRenders`, B243). <b>The control</b> is spacing 0, the replay from the file's start:
/// every other spacing must draw exactly its flags, frame for frame.
///
/// <code>
///   vision-reverse z1800 40000                       5 s at 300 fps, spacings 0 64 128 256 512 1024 (renders, B876)
///   vision-reverse z1800 40000 5 300 0 8             the same, spacings named
///   vision-reverse z1800 last                        from the recording's last command
/// </code>
/// </remarks>
public sealed class VisionReverseProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "vision-reverse";

    /// <inheritdoc/>
    public string Summary =>
        "ms a reverse-play frame's vision reload costs, by checkpoint spacing (B873): " +
        "vision-reverse <demo> <tick> [seconds 5] [fps 300] [spacing ...]";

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

        double seconds = arguments.Count > 2 ? double.Parse(arguments[2], CultureInfo.InvariantCulture) : 5d;
        int fps = arguments.Count > 3 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : 300;
        int[] spacings = arguments.Count > 4 ? [.. arguments.Skip(4).Select(a => int.Parse(a, CultureInfo.InvariantCulture))] : [0, 64, 128, 256, 512, 1024];

        // Built as the viewer builds it (the level's facts, the class scripts, the watcher's interp): `ProbeInstall`.
        DemoTimeline timeline = ProbeInstall.Timeline(File.ReadAllBytes(path), output);
        LocalVisionHistory history = timeline.LocalVision;
        // `last` starts at the recording's last read: a tick past it reads nothing new as it goes back.
        double start = arguments[1] == "last" ? history.TickOfRead(history.Reads) : double.Parse(arguments[1], CultureInfo.InvariantCulture);
        int frames = (int)(seconds * fps);

        // A frame's ticks on the recording's own interval, not an assumed 66.67 a second (B873 review 14, item 8).
        double step = 1d / fps / (timeline.IntervalPerTick > 0f ? timeline.IntervalPerTick : ScenePropTrack.Tf2TickInterval);
        output.WriteLine($"{Path.GetFileName(path)}: {history.Reads} reads, computed {history.Computed}; {frames} frames from {start}, {step:0.###} ticks back each");

        List<LocalVisionFlags>? control = null;

        foreach (int spacing in spacings)
        {
            ConVarPlayback playback = new();
            playback.Renders.CheckpointRenders = spacing;
            history.FrameAt(double.NegativeInfinity, start, false, playback);
            int loopsBefore = playback.Renders.ReplayedRenders;
            int reloadsBefore = playback.Renders.Reloads;
            List<LocalVisionFlags> drawn = new(frames);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch clock = Stopwatch.StartNew();

            // Each reverse frame its own host frame, as the viewer's loop opens one a frame (B873 review 14, item 1): two
            // frames landing on one target are two reloads, not one render.
            for (int frame = 1; frame <= frames; frame++)
            {
                drawn.Add(playback.Renders.Frame(history, double.NegativeInfinity, start - frame * step, hostFrame: frame));
            }

            clock.Stop();
            allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
            int reloads = playback.Renders.Reloads - reloadsBefore;
            control ??= drawn;
            bool same = drawn.SequenceEqual(control);

            // Per reload, not a frame mean (Fable 6): the reloads are the cost; the frames that did not reload cost ~nothing.
            output.WriteLine(
                $"  spacing {spacing,3}: {clock.Elapsed.TotalMilliseconds / frames:0.0000} ms a frame, " +
                $"{reloads} reloads of {frames} frames ({(double)reloads / frames:P0}), " +
                $"{(reloads > 0 ? clock.Elapsed.TotalMilliseconds / reloads : 0d):0.0000} ms a reload, " +
                $"{(double)(playback.Renders.ReplayedRenders - loopsBefore) / Math.Max(reloads, 1):0.0} renders a reload (B876: one a tick), {allocated / frames} bytes a frame; " +
                $"flags {(same ? "equal" : "DIFFER from")} spacing {spacings[0]}");
        }
    }
}
