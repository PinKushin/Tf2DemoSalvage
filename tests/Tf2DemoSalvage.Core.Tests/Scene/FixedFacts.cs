using System;
using System.Collections.Generic;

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
        attributeClass == Hooked ? Answer : value;

    /// <summary>The attribute class every source answers <see cref="Answer"/> for, or null for none.</summary>
    public string? Hooked { get; init; }

    /// <summary>What <see cref="Hooked"/> answers.</summary>
    public float Answer { get; init; } = 1f;

    /// <summary>Whether it is Halloween.</summary>
    public bool Halloween { get; init; }

    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) => Halloween;
}
