using System;
using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The glow on a crit-boosted player's weapon — <c>CTFPlayerShared::UpdateCritBoostEffect</c> (B903).</summary>
/// <remarks>
/// <code>
/// // tf_player_shared.cpp:7503-7520
/// bool bShouldDisplayCritBoostEffect = IsCritBoosted() || InCond( TF_COND_ENERGY_BUFF ) || InCond( TF_COND_SNIPERCHARGE_RAGE_BUFF );
/// if ( m_pOuter-&gt;GetActiveTFWeapon() ) bShouldDisplayCritBoostEffect &amp;= m_pOuter-&gt;GetActiveTFWeapon()-&gt;CanBeCritBoosted();
/// bShouldDisplayCritBoostEffect &amp;= !IsStealthed();
/// if ( !m_pOuter-&gt;IsLocalPlayer() ) bShouldDisplayCritBoostEffect &amp;= !InCond( TF_COND_DISGUISED );
/// // :7524-7539 — not displayed: StopEmissionAndDestroyImmediately
/// // :7555-7584 — local: view model 0; enemy stealthed, blinking or disguised: return; else GetActiveWeapon(),
/// //              "critgun_weaponmodel_red" for TF_TEAM_RED, "critgun_weaponmodel_blu" otherwise, PATTACH_ABSORIGIN_FOLLOW
/// // :7574-7598 — an effect that exists is only StartEmission()'d, never moved
///
/// // tf_player_shared.cpp:8058-8069, IsCritBoosted's all-weapon conditions (client): 11, 33, 34, 35, 37, 38, 39, 40, 56, 105
/// // tf_weaponbase.cpp:6640-6645 — CanBeCritBoosted: CALL_ATTRIB_HOOK_FLOAT( iNoCritBoost, no_crit_boost ) == 0
/// // tf_condition.cpp:370-393 — CTFCondition_CritBoost::OnThink "transfers" on a weapon switch by calling
/// //   UpdateCritBoostEffect() with its default kCritBoost_Ignore (tf_player_shared.h:352), so the effect stays put
/// </code>
/// Shipped data: `critgun_weaponmodel_red` lives 0.1-0.2 s and its `_glow` child 0.6-1 s, so a seek replays one second.
/// </remarks>
public sealed class CritBoostEffectsConformanceTests
{
    private const int Red = 2;
    private const int Blue = 3;

    private static readonly PlayerConditions Kritzed = With(11);

    private static PlayerConditions With(params int[] conditions)
    {
        int[] words = new int[5];

        foreach (int condition in conditions)
        {
            words[condition / 32] |= unchecked((int)(1u << (condition % 32)));
        }

        return new PlayerConditions(words[0], words[1], words[2], words[3], words[4]);
    }

    private static ScenePlayer Player(int entity, PlayerConditions conditions, int team = Blue, int? weapon = 40) =>
        new(entity, 0f, 0f, 0f, team, 300, 5, Conditions: conditions, ActiveWeapon: weapon);

    private static bool Boostable(ScenePlayer player) => true;

    [TestCase(Blue, "critgun_weaponmodel_blu")]
    [TestCase(Red, "critgun_weaponmodel_red")]
    [TestCase(1, "critgun_weaponmodel_blu")]
    public void EffectName_ATeam_IsRedOnlyForRed(int team, string expected) =>
        CritBoostEffects.EffectName(team).ShouldBe(expected);

    [TestCase(11)]
    [TestCase(19)]
    [TestCase(33)]
    [TestCase(34)]
    [TestCase(35)]
    [TestCase(37)]
    [TestCase(38)]
    [TestCase(39)]
    [TestCase(40)]
    [TestCase(46)]
    [TestCase(56)]
    [TestCase(105)]
    public void ShownTeam_EachConditionTheEngineNames_ShowsHisTeam(int condition) =>
        CritBoostEffects.ShownTeam(Player(3, With(condition)), localEntity: 9, Boostable).ShouldBe(Blue);

    [TestCase(12)]
    [TestCase(36)]
    [TestCase(44)]
    [TestCase(78)]
    public void ShownTeam_ANeighbouringCondition_ShowsNone(int condition) =>
        CritBoostEffects.ShownTeam(Player(3, With(condition)), localEntity: 9, Boostable).ShouldBeNull();

    [Test]
    public void ShownTeam_AWeaponThatCannotBeCritBoosted_ShowsNone() =>
        CritBoostEffects.ShownTeam(Player(3, Kritzed), localEntity: 9, _ => false).ShouldBeNull();

    [Test]
    public void ShownTeam_NoActiveWeapon_ShowsNone() =>
        CritBoostEffects.ShownTeam(Player(3, Kritzed, weapon: null), localEntity: 9, Boostable).ShouldBeNull();

    [Test]
    public void ShownTeam_AStealthedOrDisguisedPlayer_ShowsNoneToFriendOrEnemy()
    {
        CritBoostEffects.ShownTeam(Player(3, With(11, PlayerConditions.Stealthed)), 9, Boostable).ShouldBeNull();
        CritBoostEffects.ShownTeam(Player(3, With(11, PlayerConditions.Disguised)), 9, Boostable).ShouldBeNull();
        CritBoostEffects.ShownTeam(Player(3, With(11, PlayerConditions.Disguised)) with { IsEnemy = true }, 9, Boostable)
            .ShouldBeNull();
    }

    [Test]
    public void ShownTeam_ABlinkingEnemy_ShowsNoneAndABlinkingFriendShowsHisTeam()
    {
        // TF_COND_STEALTHED_BLINK, 9, is not IsStealthed: only the enemy test at :7565 asks for it.
        CritBoostEffects.ShownTeam(Player(3, With(11, 9)) with { IsEnemy = true }, 9, Boostable).ShouldBeNull();
        CritBoostEffects.ShownTeam(Player(3, With(11, 9)), 9, Boostable).ShouldBe(Blue);
    }

    [Test]
    public void ShownTeam_TheLocalPlayer_ShowsNoneOnHisWorldWeapon() =>
        CritBoostEffects.ShownTeam(Player(3, Kritzed), localEntity: 3, Boostable).ShouldBeNull("his is on the view model");

    [Test]
    public void At_APlayerWhoBecomesBoosted_RunsFromThatTickOnTheWeaponHeldThenAndKeepsBoth()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 130 ? 40 : 41)];

        effects.At(99, players, null, Boostable).ShouldBeEmpty();
        effects.At(100, players, null, Boostable).ShouldHaveSingleItem().ShouldBe(new CritBoostRun(3, 40, Blue, 100, null));
        effects.At(150, players, null, Boostable).ShouldHaveSingleItem()
            .ShouldBe(new CritBoostRun(3, 40, Blue, 100, null), "a switch to 41 does not move it");
    }

    [Test]
    public void At_TheBoostEnding_DropsTheEffectThatTick()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => [Player(3, tick is >= 100 and < 120 ? Kritzed : default)];

        effects.At(119, players, null, Boostable).ShouldHaveSingleItem();
        effects.At(120, players, null, Boostable).ShouldBeEmpty("destroyed immediately, nothing fades");
    }

    [Test]
    public void At_AnUncloak_StartsAgainOnTheWeaponHeldThen()
    {
        // Stealth ends the display; its removal recreates the effect (`ForceRefresh`, :7073) on the active weapon.
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => [Player(
            3,
            tick is >= 110 and < 120 ? With(11, PlayerConditions.Stealthed) : Kritzed,
            weapon: tick < 115 ? 40 : 41)];

        effects.At(100, players, null, Boostable);

        effects.At(120, players, null, Boostable).ShouldHaveSingleItem().ShouldBe(new CritBoostRun(3, 41, Blue, 120, null));
    }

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

    private static ScenePlayer Holding(int definition) =>
        Player(3, Kritzed, weapon: 40) with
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

    [Test]
    public void At_ASeekIntoALongRun_ReplaysOneSecondOnTheWeaponTheRunBeganWith()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 130 ? 40 : 41)];

        CritBoostRun met = effects.At(1000, players, null, Boostable).ShouldHaveSingleItem();

        met.ShouldBe(new CritBoostRun(3, 40, Blue, 1000 - CritBoostEffects.WindowTicks, null));
    }
}
