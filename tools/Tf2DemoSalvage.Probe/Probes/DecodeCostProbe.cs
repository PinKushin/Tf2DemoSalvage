using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What one decode with the install's facts costs, by an instrument the machine's load does not move (B873 review 8,
/// item 1d): the bytes the building thread allocated, the minimum over the repetitions, and how many times the vision
/// work ran — each count the code's own.
/// </summary>
/// <remarks>
/// **Allocated bytes, not time**: review 7's wall clock spread ±25% between repetitions of one build on a shared machine,
/// and no difference was resolvable. `GC.GetAllocatedBytesForCurrentThread` around `DemoTimeline.Build`, which runs on the
/// calling thread, counts what the decode allocated whatever else runs. The minimum over repetitions drops the runtime's
/// own first-call allocations (`docs/memory/a-thread-allocation-counter-counts-the-runtime.md`).
///
/// **The counts are carried, never recomputed** (B243): `AttributeHook` calls are counted by a wrapper around the facts the
/// build is handed, by attribute class; the build's own counters (`DemoTimeline.VisionCalls`, read by reflection so this
/// file compiles at a base without them) give `UpdateVisionFlags`, `Sources` and `VisionOf`. **The control**: the
/// wrapper must count at least one `vision_opt_in_flags` hook, or it was never called and the decode read no facts.
/// <code>
///   decode-cost &lt;demo&gt; [reps]
/// </code>
/// It asserts nothing — a measurement is not a test (D38). Run under `run-exclusive.ps1`.
/// </remarks>
public sealed class DecodeCostProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "decode-cost";

    /// <inheritdoc/>
    public string Summary => "allocated bytes (min over reps), wall time and vision call counts of one decode with facts (B873): decode-cost <demo> [reps]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0
            || DemoCorpus.Find(arguments[0], output) is not { } path
            || new MapLocator(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder).FindGameFolder() is not { } folder)
        {
            output.WriteLine(Summary);
            return;
        }

        int reps = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 3;
        IModelFacts install = GameContent.Open(folder, NullLoggerFactory.Instance).ModelFacts;
        byte[] file = File.ReadAllBytes(path);
        long minimum = long.MaxValue;
        List<double> seconds = [];

        for (int rep = 0; rep < reps; rep++)
        {
            Counting facts = new(install);
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch clock = Stopwatch.StartNew();
            DemoTimeline timeline = DemoTimeline.Build(file, models: facts);
            clock.Stop();
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            minimum = Math.Min(minimum, allocated);
            seconds.Add(clock.Elapsed.TotalSeconds);

            string hooks = string.Join(", ", facts.Hooks.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => $"{pair.Key} {pair.Value}"));
            object? calls = typeof(DemoTimeline).GetProperty("VisionCalls", BindingFlags.Instance | BindingFlags.Public)?.GetValue(timeline);
            output.WriteLine(
                $"rep {rep + 1}: allocated {allocated:N0} B, {clock.Elapsed.TotalSeconds:F2} s; AttributeHook {facts.Hooks.Values.Sum():N0} ({hooks}); " +
                $"build counts {calls?.ToString() ?? "(none at this build)"}");

            if (!facts.Hooks.ContainsKey("vision_opt_in_flags"))
            {
                output.WriteLine("CONTROL FAILED: no vision_opt_in_flags hook was counted — the decode read no facts.");
            }
        }

        output.WriteLine($"{Path.GetFileName(path)}: min allocated {minimum:N0} B over {reps}; wall {string.Join(", ", seconds.Select(value => value.ToString("F2", CultureInfo.InvariantCulture)))} s");
    }

    /// <summary>The install's facts with every `AttributeHook` counted by its attribute class.</summary>
    private sealed class Counting(IModelFacts inner) : IModelFacts
    {
        public Dictionary<string, long> Hooks { get; } = new(StringComparer.Ordinal);

        public ModelFacts? FactsOf(string modelPath) => inner.FactsOf(modelPath);

        public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question) => inner.WeaponWorldModel(question);

        public string? CreatedViewModel(WeaponModelQuestion question) => inner.CreatedViewModel(question);

        public string? TauntProp(int tauntItem, int playerClass) => inner.TauntProp(tauntItem, playerClass);

        public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources)
        {
            Hooks[attributeClass] = Hooks.GetValueOrDefault(attributeClass) + 1;
            return inner.AttributeHook(attributeClass, value, sources);
        }

        public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) =>
            inner.HalloweenOrFullMoon(serverConVar, mapHolidayType);
    }
}
