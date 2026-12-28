using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>An install that knows the models it is given and answers every other question as no install does.</summary>
/// <param name="facts">The models' facts by path.</param>
internal sealed class FixedFacts(IReadOnlyDictionary<string, ModelFacts> facts) : IModelFacts
{
    public ModelFacts? FactsOf(string modelPath) => facts.GetValueOrDefault(modelPath);

    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question) => null;

    public string? CreatedViewModel(WeaponModelQuestion question) => null;

    public string? TauntProp(int tauntItem, int playerClass) => null;

    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources) =>
        attributeClass == Hooked
            ? Answer
            : (Hooks?.GetValueOrDefault(attributeClass, value) ?? value) +
                sources.Sum(source => source.Item is { } item && Items is { } items ? items.GetValueOrDefault((item, attributeClass)) : 0f);

    /// <summary>What one item adds to an attribute class, for a test of whose items a hook walks.</summary>
    public IReadOnlyDictionary<(int Item, string Class), float>? Items { get; init; }

    /// <summary>What every source answers for each attribute class, for a test of more than one.</summary>
    public IReadOnlyDictionary<string, float>? Hooks { get; init; }

    public int LoadoutSlot(int item, int playerClass) => item == SecondaryItem ? 1 : 0;

    /// <summary>The one item that is a secondary; every other is a primary.</summary>
    public const int SecondaryItem = 9;

    /// <summary>The effect, and whether the streak is ten or more.</summary>
    public string? EyeGlow(int effect, int count, int team) => $"glow {effect}{(count >= 10 ? " high" : string.Empty)}";

    /// <summary>The attribute class every source answers <see cref="Answer"/> for, or null for none.</summary>
    public string? Hooked { get; init; }

    /// <summary>What <see cref="Hooked"/> answers.</summary>
    public float Answer { get; init; } = 1f;

    /// <summary>Whether it is Halloween.</summary>
    public bool Halloween { get; init; }

    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) => Halloween;
}
