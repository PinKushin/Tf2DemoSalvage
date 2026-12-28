using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What a demo's TF weapons ask `GetWorldModel()`, as the build asked it (B873 review 4, item 3): how many questions carry
/// a valid item view (`m_bInitialized`) with no definition index, and how many name definition 0.
/// </summary>
/// <remarks>
/// **The production path**: `PlayedDemo.Build` with the install's `GameContent.ModelFacts`, every question recorded as the
/// build handed it — the value the code USED, not one recomputed. **The control** is the count of questions with both a
/// valid view and a definition, which must be above zero on any demo with a TF weapon, or the instrument saw no question.
/// <code>
///   weapon-questions z1800
/// </code>
/// </remarks>
public sealed class WeaponQuestionsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "weapon-questions";

    /// <inheritdoc/>
    public string Summary =>
        "TF weapons' GetWorldModel questions: valid views with no definition, definition 0, and the control (B873): weapon-questions <demo> [<demo> ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        MapLocator locator = new(MapProvider.SteamLibraryFile, MapProvider.OwnMapsFolder);

        if (arguments.Count == 0 || locator.FindGameFolder() is not { } folder)
        {
            output.WriteLine(arguments.Count == 0 ? Summary : "The game could not be found.");
            return;
        }

        GameContent game = GameContent.Open(folder, NullLoggerFactory.Instance);

        foreach (string argument in arguments)
        {
            if (DemoCorpus.Find(argument, output) is not { } path)
            {
                continue;
            }

            Recording facts = new(game.ModelFacts);
            _ = PlayedDemo.Build(File.ReadAllBytes(path), models: facts);

            int validNoDefinition = facts.Questions.Count(question => question.ItemInitialized == true && question.Item is null);
            int definitionZero = facts.Questions.Count(question => question.Item == 0);
            int control = facts.Questions.Count(question => question.ItemInitialized == true && question.Item is not null);
            string zeroClasses = string.Join(
                ", ", facts.Questions.Where(question => question.Item == 0).Select(question => question.WeaponClass).Distinct());

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{Path.GetFileName(path)}: {facts.Questions.Count} questions; valid with no definition {validNoDefinition}; " +
                $"definition 0 {definitionZero} ({zeroClasses}); CONTROL valid with a definition {control}"));
        }
    }

    /// <summary>The install's facts, every weapon question recorded.</summary>
    private sealed class Recording(IModelFacts inner) : IModelFacts
    {
        public List<WeaponModelQuestion> Questions { get; } = [];

        public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question)
        {
            Questions.Add(question);
            return inner.WeaponWorldModel(question);
        }

        public string? CreatedViewModel(WeaponModelQuestion question) => inner.CreatedViewModel(question);

        public string? TauntProp(int tauntItem, int playerClass) => inner.TauntProp(tauntItem, playerClass);

        public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources) =>
            inner.AttributeHook(attributeClass, value, sources);

        public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) =>
            inner.HalloweenOrFullMoon(serverConVar, mapHolidayType);

        public int LoadoutSlot(int item, int playerClass) => inner.LoadoutSlot(item, playerClass);

        public string? EyeGlow(int effect, int count, int team) => inner.EyeGlow(effect, count, team);

        public ModelFacts? FactsOf(string modelPath) => inner.FactsOf(modelPath);
    }
}
