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
        attributeClass == Hooked ? 1f : value;

    /// <summary>The attribute class every source has at 1, or null for none.</summary>
    public string? Hooked { get; init; }

    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) => false;
}
