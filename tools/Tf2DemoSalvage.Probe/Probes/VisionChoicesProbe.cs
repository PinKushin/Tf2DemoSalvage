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
/// How many prop tracks a vision flag can redraw, read off what the build itself kept for the draw (B873 review 6, item 7):
/// each track's <see cref="ScenePropFacts.Vision"/> over its life, counted by kind.
/// </summary>
/// <remarks>
/// **The production path**: `DemoTimeline.Build` with the install's model facts, and the choices the scene resolves at
/// every draw (`VisionModels`) — the values the code USES, not a second reading of the wire. A track counts under a mode
/// when some stamp of it holds that mode's override and it differs from what the track draws without it (its none-mode
/// override, else its own model). **The control** is the count of tracks with any choice at all, and the total.
/// <code>
///   vision-choices z1800
/// </code>
/// It asserts nothing — a measurement is not a test (D38).
/// </remarks>
public sealed class VisionChoicesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "vision-choices";

    /// <inheritdoc/>
    public string Summary =>
        "prop tracks a vision flag can redraw, from the build's own per-draw choices (B873): vision-choices <demo> [<demo> ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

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
            int any = 0, pyro = 0, halloween = 0, rome = 0, translated = 0, weapons = 0, parachutes = 0;

            foreach (ScenePropTrack track in timeline.Props)
            {
                List<(string Model, VisionModels Vision)> choices =
                    [.. track.FactsHistory.Where(entry => entry.Facts.Vision is not null).Select(entry => (entry.Facts.ModelPath, entry.Facts.Vision!))];

                if (choices.Count == 0)
                {
                    continue;
                }

                any++;
                pyro += Differs(choices, choice => choice.Vision.Pyro) ? 1 : 0;
                halloween += Differs(choices, choice => choice.Vision.Halloween) ? 1 : 0;
                rome += Differs(choices, choice => choice.Vision.Rome) ? 1 : 0;
                translated += choices.Any(choice => choice.Vision.UpdatedAt is null && choice.Vision.World != choice.Vision.WorldPyro) ? 1 : 0;
                weapons += choices.Any(choice => choice.Vision.UpdatedAt is not null && choice.Vision.World != choice.Vision.WorldPyro) ? 1 : 0;
                parachutes += choices.Any(choice => choice.Vision.ParachuteOwner is not null) ? 1 : 0;
            }

            output.WriteLine(
                $"{Path.GetFileName(path)}: tracks {timeline.Props.Count}, CONTROL with any choice {any}; a different model under " +
                $"Pyro {pyro}, Halloween {halloween}, Rome {rome}; a wearable or pack translated per draw {translated}; " +
                $"a TF weapon translated at an update {weapons}; parachutes {parachutes}; provisions registered {timeline.ProvisionsRegistered}");
        }
    }

    /// <summary>Whether some stamp's override for a mode is set and differs from what the track draws without any flag.</summary>
    private static bool Differs(List<(string Model, VisionModels Vision)> choices, Func<(string Model, VisionModels Vision), string?> mode) =>
        choices.Any(choice => mode(choice) is { } model && model != (choice.Vision.None ?? choice.Vision.World ?? choice.Model));
}
