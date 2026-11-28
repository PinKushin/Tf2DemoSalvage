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
/// How many prop tracks a vision flag can redraw, read off what the build itself kept for the draw (B873 reviews 6-7,
/// item 4): each track's <see cref="ScenePropFacts.Vision"/> over its life, RESOLVED by the scene's own rule.
/// </summary>
/// <remarks>
/// **The production path**: `DemoTimeline.Build` with the install's model facts, and every stamp's choices put through
/// <see cref="VisionModels.Resolve"/> — the call `MomentScene.ValidateModels` makes — under each flag and with none. A
/// column counts a track when some stamp draws differently under that column's condition than with no flag: Pyro,
/// Halloween, Rome (the frame's flags, the weapon flags beside them); a per-draw translation (a wearable's or pack's
/// creation model, Pyro in the weapon flags only); a TF weapon's update-time translation (the same, through the flags its
/// update used); a parachute (its owner's condition on, then off). Review 6's version recomputed the rule and compared
/// against the stamp's own model, which at an update is the already-validated pointer (review 7, item 9b).
/// **The positive control** is one synthetic choice set per column, put through the same counter: each must count 1, or
/// the instrument is broken, whatever the demos say.
/// <code>
///   vision-choices z1800
/// </code>
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class VisionChoicesProbe : IProbe
{
    private const string Model = "models/control/model.mdl";

    private const string Other = "models/control/other.mdl";

    /// <inheritdoc/>
    public string Name => "vision-choices";

    /// <inheritdoc/>
    public string Summary =>
        "prop tracks a vision flag can redraw, resolved by the scene's own rule (B873): vision-choices <demo> [<demo> ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        Columns control = new();
        control.Add([(Model, new VisionModels(null, Other, null, null, null, null))]);
        control.Add([(Model, new VisionModels(Other, null, null, null, null, null))]);
        control.Add([(Model, new VisionModels(null, null, Other, null, null, null))]);
        control.Add([(Model, new VisionModels(null, null, null, null, Model, Other))]);
        control.Add([(Model, new VisionModels(null, null, null, null, Model, Other, new VisionUpdate(0, default)))]);
        control.Add([(Model, new VisionModels(null, null, null, null, null, null, null, 1, Other, Model))]);
        output.WriteLine($"POSITIVE CONTROL (each column must be 1): {control}");

        if (arguments.Count == 0
            || new MapLocator(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder).FindGameFolder() is not { } folder)
        {
            output.WriteLine(arguments.Count == 0 ? Summary : "The game could not be found.");
            return;
        }

        IModelFacts facts = GameContent.Open(folder, NullLoggerFactory.Instance).ModelFacts;

        foreach (string argument in arguments)
        {
            if (DemoCorpus.Find(argument, output) is not { } path)
            {
                continue;
            }

            DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(path), models: facts);
            Columns columns = new();

            foreach (ScenePropTrack track in timeline.Props)
            {
                columns.Add(
                    [.. track.FactsHistory.Where(entry => entry.Facts.Vision is not null).Select(entry => (entry.Facts.ModelPath, entry.Facts.Vision!))]);
            }

            // A non-weapon whose wire names no precached model falls back to the NULL model (B873 review 8, item 3).
            int nullWires = timeline.Props.Count(track => track.FactsHistory.Any(entry => entry.Facts.Vision is { Wire.Length: 0 }));
            output.WriteLine(
                $"{Path.GetFileName(path)}: tracks {timeline.Props.Count}, {columns}; provisions registered {timeline.ProvisionsRegistered}; " +
                $"tracks with a NULL-model wire fallback {nullWires}");
        }
    }

    /// <summary>The counts, each a track at most once.</summary>
    private sealed class Columns
    {
        private int _any, _pyro, _halloween, _rome, _translated, _weapons, _parachutes;

        public void Add(List<(string Model, VisionModels Vision)> choices)
        {
            if (choices.Count == 0)
            {
                return;
            }

            _any++;
            // The overrides read the frame's flags; the translations, the weapon flags — counted in their own columns.
            _pyro += Redraws(choices, _ => true, VisionModels.PyroFlag, 0);
            _halloween += Redraws(choices, _ => true, VisionModels.HalloweenFlag, 0);
            _rome += Redraws(choices, _ => true, VisionModels.RomeFlag, 0);
            _translated += Redraws(choices, choice => choice.Vision.Updated is null, 0, VisionModels.PyroFlag);
            _weapons += Redraws(choices, choice => choice.Vision.Updated is not null, 0, VisionModels.PyroFlag);
            _parachutes += choices.Any(choice => choice.Vision.ParachuteOwner is not null
                && choice.Vision.Resolve(choice.Model, 0, 0, parachuteActive: true) != choice.Vision.Resolve(choice.Model, 0, 0, parachuteActive: false))
                    ? 1
                    : 0;
        }

        public override string ToString() =>
            $"with any choice {_any}; a different model under Pyro {_pyro}, Halloween {_halloween}, Rome {_rome}; " +
            $"a wearable or pack translated per draw {_translated}; a TF weapon translated at an update {_weapons}; parachutes {_parachutes}";

        /// <summary>Whether some stamp that <paramref name="applies"/> draws differently under the flags than with none.</summary>
        private static int Redraws(
            List<(string Model, VisionModels Vision)> choices,
            Func<(string Model, VisionModels Vision), bool> applies,
            int vision,
            int weaponVision) =>
            choices.Any(choice => applies(choice)
                && choice.Vision.Resolve(choice.Model, vision, weaponVision) != choice.Vision.Resolve(choice.Model, 0, 0))
                ? 1
                : 0;
    }
}
