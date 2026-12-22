using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>An appearance that names a player model for every class.</summary>
/// <remarks>
/// **Shared rather than copied, the second time it was needed.** It began private to
/// <c>PlayerCycleAdvanceWiringTests</c>; a second wiring test needing the same six members is the
/// point at which a copy becomes the drift this project has been bitten by
/// (`docs/memory/output-level-assertion-or-it-is-not-done.md#extraction-without-adoption-is-not-dry`), because two stubs answer differently
/// the moment one is adjusted for a test the other never runs.
///
/// **Every member answers something usable, deliberately.** `PlayerProps.Add` drops a player whose
/// model does not resolve, so an appearance returning null for `ModelOf` silently produces an empty
/// draw list — which reads as "the wiring is broken" and is the fixture.
/// </remarks>
internal sealed class StubAppearance : IPlayerAppearance
{
    /// <summary>The model of each class that is not the scout's, or null for one model for all.</summary>
    public IReadOnlyDictionary<int, string>? Models { get; init; }

    /// <inheritdoc/>
    public string? ModelOf(int playerClass) => Models?.GetValueOrDefault(playerClass) ?? "models/player/scout.mdl";

    /// <inheritdoc/>
    public string? WeaponSuffix(string? weaponClass, int? playerClass, int? weaponItem) => "PRIMARY";


    /// <inheritdoc/>
    public string? Hands(int playerClass) => null;

    /// <summary>What every scene resolves to, or null for an appearance that resolves none.</summary>
    /// <remarks>
    /// **Settable, because a taunt test must name a sequence without an install.** The compiled scene
    /// archive is 3.6 MB of game data and no test should need it to assert that a resolved scene
    /// becomes a pose layer (B351). Null by default, which is what a machine with no TF2 answers.
    /// </remarks>
    public SceneTaunt? Taunt { get; init; }

    /// <inheritdoc/>
    public SceneTaunt? TauntForScene(string scene) => Taunt;

    /// <inheritdoc/>
    /// <remarks>
    /// **Nothing, so a test that does not set out to measure equipment measures none.** The tests
    /// that DO are in <c>PlayerBodygroupWiringTests</c>, which supplies its own wardrobe — a shared
    /// stub answering with a hat would change what every other pose test observes.
    /// </remarks>
    public ItemBodygroups BodygroupsOf(int itemDefinitionIndex, int team) => ItemBodygroups.None;

    /// <summary>The replacement rows answered for item 18 on the red team, or null for none (B437).</summary>
    public IReadOnlyDictionary<string, string>? Replacements { get; init; }

    /// <inheritdoc/>
    public IReadOnlyDictionary<string, string>? ItemActivities(int? weaponItem, int team) =>
        weaponItem == 18 && team == SceneTeams.Red ? Replacements : null;
}
