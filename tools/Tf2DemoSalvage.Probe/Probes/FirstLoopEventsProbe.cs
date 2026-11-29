using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Which game events a demo's first read loop carries — its first 99 `Packet` or `Signon` commands (`CDemoPlayer::ReadPacket`
/// `0x1800741e0` answers NULL at its 100th call) — so `hud-model-loads`, which takes tens of minutes on a match, runs only
/// where its first-loop half can be non-empty (B873 review 13c, item 4).
/// </summary>
/// <remarks>
/// Reads `DemoTimeline.GameEvents` and each event's `Read`, the command count the decode stamped (B243: the value the feed
/// uses). **The control**: the events after the first loop, which every match has — an empty first loop beside a nonzero
/// later count is an answer, not a broken instrument. The first open shows `FirstTick`, so only a first-loop event at or
/// before it reaches `hud-model-loads`' first-loop count; both are printed.
/// </remarks>
public sealed class FirstLoopEventsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "first-loop-events";

    /// <inheritdoc/>
    public string Summary => "the game events in a demo's first read loop (99 commands), with the later count as control: first-loop-events <demo>...";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            output.WriteLine("usage: first-loop-events <demo>...");
            return;
        }

        foreach (string demo in arguments)
        {
            DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(demo));
            List<SceneGameEvent> first = [.. timeline.GameEvents.Where(fired => fired.Read <= LocalVisionHistory.SkipBatchCommands)];
            int later = timeline.GameEvents.Count - first.Count;
            string next = timeline.GameEvents.FirstOrDefault(fired => fired.Read > LocalVisionHistory.SkipBatchCommands) is { } after
                ? string.Create(CultureInfo.InvariantCulture, $"{after.Name}@{after.Tick}/r{after.Read}")
                : "none";

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(demo)}: first tick {timeline.FirstTick}; first loop {first.Count} events " +
                $"({first.Count(fired => fired.Tick <= timeline.FirstTick)} at or before the first tick): " +
                $"{string.Join(", ", first.Select(fired => $"{fired.Name}@{fired.Tick}/r{fired.Read}"))}; after it {later} " +
                $"(first {next})"));
        }
    }
}
