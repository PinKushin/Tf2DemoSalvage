using System;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What the install answers for a crit boost: its particle systems and the active weapon's branches (B903).</summary>
/// <remarks>
/// <code>
/// // tf_player_shared.cpp:7576-7584 — "critgun_weaponmodel_red" for TF_TEAM_RED, "critgun_weaponmodel_blu" otherwise
/// // tf_player_shared.cpp:8075-8091 — IsCritBoosted's active-weapon branches
/// // tf_weaponbase.cpp:6640-6645 — CanBeCritBoosted: CALL_ATTRIB_HOOK_FLOAT( iNoCritBoost, no_crit_boost ) == 0
/// </code>
/// Which players glow, since when and on which weapon: `CritBoostGlowConformanceTests`.
/// </remarks>
public sealed class CritBoostEffectsConformanceTests
{
    [TestCase(3, "critgun_weaponmodel_blu")]
    [TestCase(2, "critgun_weaponmodel_red")]
    [TestCase(1, "critgun_weaponmodel_blu")]
    [TestCase(0, "critgun_weaponmodel_blu")]
    public void EffectName_ATeam_IsRedOnlyForRed(int team, string expected) =>
        CritBoostEffects.EffectName(team).ShouldBe(expected);

    /// <summary>Item 300 carries `no_crit_boost` 1 (as the Ambassador-style weapons do); item 100 carries nothing.</summary>
    private const string ItemsGame = """
        "items_game"
        {
            "attributes"
            {
                "1" { "name" "no crit boost" "attribute_class" "no_crit_boost" "description_format" "value_is_additive" }
            }
            "items"
            {
                "100" { "name" "plain" }
                "300" { "name" "unboostable" "static_attrs" { "no crit boost" "1" } }
            }
        }
        """;

    private static readonly AttributeHooks Hooks = new(ItemSchema.Read(Encoding.UTF8.GetBytes(ItemsGame)));

    private static ScenePlayer Holding(int definition) => Player(health: 300, conditionEx: 0) with
    {
        Items = [new SceneItem(40, "CTFScatterGun", definition, new EconAttributeWire([], [], false), IsWeapon: true)],
    };

    [Test]
    public void CanBeCritBoosted_AWeaponWithNoCritBoost_CannotAndOneWithoutCan()
    {
        CritBoostEffects.CanBeCritBoosted(Hooks, Holding(300)).ShouldBeFalse();
        CritBoostEffects.CanBeCritBoosted(Hooks, Holding(100)).ShouldBeTrue();
        CritBoostEffects.CanBeCritBoosted(null, Holding(300)).ShouldBeTrue("no schema read yet");
    }

    /// <remarks>
    /// `tf_player_shared.cpp:8075-8079`: TF_COND_CRITBOOSTED_RAGE_BUFF crits only a weapon whose script says
    /// `"WeaponType" "primary"`. A missing script is no `CTFWeaponBase`, so neither branch runs.
    /// </remarks>
    [TestCase("primary", true)]
    [TestCase("secondary", false)]
    [TestCase(null, false)]
    public void WeaponCrits_RageBuffAndAWeaponType_CritsOnlyAPrimary(string? weaponType, bool expected) =>
        CritBoostEffects.WeaponCrits(Scripts(weaponType), hooks: null)(
                Player(health: 300, conditionEx: 1 << (PlayerConditions.CritBoostedRageBuff - 32)) with { WeaponClass = "CTFRocketLauncher" })
            .ShouldBe(expected);

    /// <remarks>
    /// `tf_player_shared.cpp:8084-8091`: `mult_crit_when_health_is_below_percent` hooked from one on the active weapon,
    /// against `HealthFraction`. The item halves it, so under half health crits and above does not.
    /// </remarks>
    [TestCase(149, true)]
    [TestCase(151, false)]
    [TestCase(300, false)]
    public void WeaponCrits_ALowHealthCritWeapon_CritsBelowItsPercent(int health, bool expected)
    {
        AttributeHooks hooks = new(ItemSchema.Read(Encoding.UTF8.GetBytes("""
            "items_game"
            {
                "attributes" { "1" { "name" "crit below" "attribute_class" "mult_crit_when_health_is_below_percent" } }
                "items" { "100" { "name" "gun" "static_attrs" { "crit below" "0.5" } } }
            }
            """)));
        SceneItem gun = new(40, "CTFRocketLauncher", 100, new EconAttributeWire([], [], false), IsWeapon: true);
        ScenePlayer soldier = Player(health, conditionEx: 0) with { WeaponClass = "CTFRocketLauncher", MaxHealth = 300, Items = [gun] };

        CritBoostEffects.WeaponCrits(Scripts("secondary"), hooks)(soldier).ShouldBe(expected);
    }

    /// <summary>A BLU soldier holding weapon 40, his second condition word given.</summary>
    private static ScenePlayer Player(int health, int conditionEx) =>
        new(3, 0f, 0f, 0f, 3, health, 3, Conditions: new PlayerConditions(0, conditionEx, 0, 0, 0), ActiveWeapon: 40);

    private static WeaponModels Scripts(string? weaponType) => new(
        path => weaponType is not null && path == "scripts/tf_weapon_rocketlauncher.txt"
            ? Encoding.UTF8.GetBytes($"WeaponData {{ \"WeaponType\" \"{weaponType}\" }}")
            : null,
        NullLogger.Instance);
}
