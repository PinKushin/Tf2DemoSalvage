using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What D287's look-ahead (<see cref="ItemLookAhead.Collect"/>, the production pass) costs over a whole demo, and whether
/// it finds every item the timeline finds (finding 118 "Group D, the plan").
/// </summary>
/// <remarks>
/// Control: the timeline's own item set (each prop track's class and item). The pass is believed only when it holds
/// every pair the timeline holds; a pass that missed packets would miss items. Its first run caught exactly that: 0 pairs
/// against 311, because the pass's table had no class names.
/// </remarks>
public sealed class ItemPassProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "item-pass";

    /// <inheritdoc/>
    public string Summary => "cost of the item look-ahead (class, item) pass, against the timeline's: item-pass <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        byte[] file = File.ReadAllBytes(path);

        // Twice, so the second is not the first-call JIT.
        _ = Pass(file);
        Stopwatch watch = Stopwatch.StartNew();
        IReadOnlySet<(string ClassName, int Item)> passed = Pass(file);
        double passMs = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        DemoTimeline timeline = ProbeInstall.Timeline(file, output);
        double timelineMs = watch.Elapsed.TotalMilliseconds;
        HashSet<(string ClassName, int Item)> tracked =
        [
            .. timeline.Props
                .Where(track => track.ItemDefinitionIndex is not null)
                .Select(track => (track.ClassName, track.ItemDefinitionIndex!.Value)),
        ];

        int missed = tracked.Count(pair => !passed.Contains(pair));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: pass {passMs:F0} ms, {passed.Count} pairs; timeline build {timelineMs:F0} ms, {tracked.Count} pairs; timeline pairs the pass missed {missed}"));

        if (tracked.Count == 0 || missed > 0)
        {
            output.WriteLine("  control FAILED: the timeline holds no item, or the pass missed some");
            foreach ((string name, int item) in tracked.Where(pair => !passed.Contains(pair)).Take(10))
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    missed {name} {item}"));
            }

            Environment.ExitCode = 1;
        }
    }

    private static IReadOnlySet<(string ClassName, int Item)> Pass(byte[] file) =>
        ItemLookAhead.Collect(
            DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)), (ushort)DemoHeader.Parse(file).NetworkProtocol);
}
