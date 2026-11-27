using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Every prop track's slot, first tick and model at each identity change, one line a track, sorted — to diff two builds of
/// the decoder line by line (B873 review 5, items 5 and 9).
/// </summary>
/// <remarks>
/// **Built with no model facts by default**, as `timeline-fingerprint` is, so the two builds compared read the same inputs. A
/// `ValidateModelIndex` override applies without facts — `VISION_MODE_NONE`'s whatever the flags — so it shows here. With
/// `facts` the install's are read (B873 review 6, item 7); with `forced`, every vision hook answers Pyrovision and Halloween.
///
/// **Its control**: the count of tracks printed last; an empty dump would diff equal to another empty one.
///
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class PropModelsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "prop-models";

    /// <inheritdoc/>
    public string Summary =>
        "each prop track's slot, first tick and models over its life, sorted, to diff two decoder builds: prop-models <demo> [facts] [forced]";

    /// <inheritdoc/>
    /// <remarks>
    /// `facts` builds with the install's model facts — the weapons' own models, the vision flags, the overrides at each update
    /// (B873 review 6, item 7) — and `forced` additionally answers every `vision_opt_in_flags` hook with Pyrovision and the
    /// Halloween bit, so every override and translation a flag can reach is taken.
    /// </remarks>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("prop-models <demo> [facts] [forced]");
            return;
        }

        IModelFacts? facts = null;

        if (arguments.Contains("facts")
            && new MapLocator(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder).FindGameFolder() is { } folder)
        {
            facts = GameContent.Open(folder, NullLoggerFactory.Instance).ModelFacts;

            if (arguments.Contains("forced"))
            {
                facts = new ForcedVision(facts);
            }
        }

        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path), models: facts);
        List<string> lines = [];

        foreach (ScenePropTrack track in timeline.Props)
        {
            List<(int Tick, ScenePropFacts Facts)> history = [.. track.FactsHistory];
            string models = string.Join(
                " > ",
                history.Select(entry => entry.Facts.ModelPath).Where((model, at) => at == 0 || model != history[at - 1].Facts.ModelPath));

            lines.Add($"{track.EntityIndex,5} {track.SerialNumber,4} {track.FirstTick,7} {models}");
        }

        lines.Sort(StringComparer.Ordinal);

        foreach (string line in lines)
        {
            output.WriteLine(line);
        }

        output.WriteLine($"tracks {lines.Count} (model facts: {(facts is null ? "none" : facts.GetType().Name)})");
    }

    /// <summary>The install's facts with every `vision_opt_in_flags` hook answered Pyrovision and Halloween (1 | 2).</summary>
    private sealed class ForcedVision(IModelFacts inner) : IModelFacts
    {
        public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question) => inner.WeaponWorldModel(question);

        public string? CreatedViewModel(WeaponModelQuestion question) => inner.CreatedViewModel(question);

        public string? TauntProp(int tauntItem, int playerClass) => inner.TauntProp(tauntItem, playerClass);

        public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources) =>
            string.Equals(attributeClass, "vision_opt_in_flags", StringComparison.Ordinal)
                ? 3f
                : inner.AttributeHook(attributeClass, value, sources);

        public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) =>
            inner.HalloweenOrFullMoon(serverConVar, mapHolidayType);

        public ModelFacts? FactsOf(string modelPath) => inner.FactsOf(modelPath);
    }
}
