using System;
using System.Collections.Generic;
using System.Globalization;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// An install that has the class models and nothing else: a player gets the pose parameters TF2's class models declare and a
/// sequence for every activity asked of him, one per activity, so what his anim state picked can be read back by name.
/// </summary>
internal sealed class SyntheticInstall : IModelFacts
{
    private readonly List<string> _activities = [string.Empty];

    private readonly ModelFacts _player;

    /// <summary>An install no activity has been asked of.</summary>
    public SyntheticInstall() =>
        _player = new ModelFacts([false, false, false, false], StaticProp: false, SequenceLoops: null)
        {
            PoseParameters = [new("move_x", -1f, 1f, 0f), new("move_y", -1f, 1f, 0f), new("body_pitch", -90f, 90f, 0f), new("body_yaw", -90f, 90f, 0f)],
            SelectWeightedSequence = (activity, _, _) => SequenceOf(activity),
            SequenceActivity = ActivityOf,
            DeclaresActivity = static _ => true,
        };

    /// <summary>A class's model.</summary>
    /// <param name="playerClass">The class.</param>
    /// <returns>Its path.</returns>
    public static string ClassModel(int playerClass) => string.Create(CultureInfo.InvariantCulture, $"models/player/class{playerClass}.mdl");

    /// <summary>The activity a sequence stands for.</summary>
    /// <param name="sequence">The sequence.</param>
    /// <returns>The activity's name; empty for sequence 0.</returns>
    public string ActivityOf(int sequence) => sequence > 0 && sequence < _activities.Count ? _activities[sequence] : string.Empty;

    /// <inheritdoc/>
    public ModelFacts? FactsOf(string modelPath) =>
        modelPath.StartsWith("models/player/", StringComparison.Ordinal) || modelPath.StartsWith("models/bots/", StringComparison.Ordinal)
            ? _player
            : null;

    /// <inheritdoc/>
    public WeaponModelAnswer? WeaponWorldModel(WeaponModelQuestion question) => null;

    /// <inheritdoc/>
    public string? CreatedViewModel(WeaponModelQuestion question) => null;

    /// <inheritdoc/>
    public string? TauntProp(int tauntItem, int playerClass) => null;

    /// <inheritdoc/>
    public float AttributeHook(string attributeClass, float value, IReadOnlyList<AttributeSource> sources) => attributeClass == Hooked ? 1f : value;

    /// <summary>The attribute class everybody has at 1; null for none.</summary>
    public string? Hooked { get; init; }

    /// <inheritdoc/>
    public bool HalloweenOrFullMoon(Func<string, string?> serverConVar, int mapHolidayType) => false;

    /// <inheritdoc/>
    public int LoadoutSlot(int item, int playerClass) => 0;

    /// <inheritdoc/>
    public string? EyeGlow(int effect, int count, int team) => null;

    private int SequenceOf(string activity)
    {
        int known = _activities.IndexOf(activity);
        if (known >= 0)
        {
            return known;
        }

        _activities.Add(activity);
        return _activities.Count - 1;
    }
}
