using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Microsoft.Extensions.Logging.Abstractions;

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

    /// <summary>`TF_CLASS_SPY`, the one class the client leaves stealthed (`tf_player_shared.cpp:7979`).</summary>
    private const int SpyClass = 8;

    /// <summary>
    /// The team of the glow a player arriving with this state shows, through <see cref="CritBoostEffects.At"/>, to a local
    /// player on BLU at <paramref name="localEntity"/>.
    /// </summary>
    private static int? ShownTeam(
        ScenePlayer player, int? localEntity, Func<ScenePlayer, bool> canBeCritBoosted, Func<ScenePlayer, bool>? weaponCrits = null) =>
        new CritBoostEffects().At(
                1,
                tick => tick == 1 ? [player, Player(localEntity ?? 0, default)] : [],
                localEntity,
                canBeCritBoosted,
                weaponCrits) is [{ } run]
            ? run.Team
            : null;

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
    public void At_EachConditionTheEngineNames_ShowsHisTeam(int condition) =>
        ShownTeam(Player(3, With(condition)), localEntity: 9, Boostable).ShouldBe(Blue);

    [TestCase(12)]
    [TestCase(36)]
    [TestCase(44)]
    [TestCase(78)]
    public void At_ANeighbouringCondition_ShowsNone(int condition) =>
        ShownTeam(Player(3, With(condition)), localEntity: 9, Boostable).ShouldBeNull();

    [Test]
    public void At_AWeaponThatCannotBeCritBoosted_ShowsNone() =>
        ShownTeam(Player(3, Kritzed), localEntity: 9, _ => false).ShouldBeNull();

    [Test]
    public void At_NoActiveWeapon_ShowsNone() =>
        ShownTeam(Player(3, Kritzed, weapon: null), localEntity: 9, Boostable).ShouldBeNull();

    /// <remarks>
    /// A player whose team the recording never sent is on `m_iTeamNum`'s default, 0, which is not `TF_TEAM_RED`, so the
    /// engine makes the BLU glow (`tf_player_shared.cpp:7583`) — never none. A team sent is the control.
    /// </remarks>
    [TestCase(null, 0)]
    [TestCase(Red, Red)]
    public void At_APlayerWithNoTeamSent_ShowsTeamZerosGlow(int? team, int shown) =>
        ShownTeam(Player(3, Kritzed) with { Team = team }, localEntity: 9, Boostable).ShouldBe(shown);

    [Test]
    public void At_AStealthedOrDisguisedPlayer_ShowsNoneToFriendOrEnemy()
    {
        ShownTeam(Player(3, With(11, PlayerConditions.Stealthed)) with { PlayerClass = SpyClass }, 9, Boostable).ShouldBeNull();
        ShownTeam(Player(3, With(11, PlayerConditions.Disguised)), 9, Boostable).ShouldBeNull();
        ShownTeam(Player(3, With(11, PlayerConditions.Disguised), team: Red), 9, Boostable).ShouldBeNull();
    }

    [Test]
    public void At_ABlinkingEnemy_ShowsNoneAndABlinkingFriendShowsHisTeam()
    {
        // TF_COND_STEALTHED_BLINK, 9, is not IsStealthed: only the enemy test at :7565 asks for it.
        ShownTeam(Player(3, With(11, 9), team: Red), 9, Boostable).ShouldBeNull();
        ShownTeam(Player(3, With(11, 9)), 9, Boostable).ShouldBe(Blue);
    }

    /// <remarks>
    /// **The local player's glow is on view model 0** (`tf_player_shared.cpp:7555-7557`), made in his own team's colour: the
    /// disguise-team branch is for a player not the local one (:7576), and the enemy early return is skipped (:7559).
    /// </remarks>
    [Test]
    public void At_TheLocalPlayer_ShowsHisTeamOnTheViewModel()
    {
        CritBoostRun run = new CritBoostEffects().At(1, _ => [Player(3, Kritzed)], 3, Boostable).ShouldHaveSingleItem();

        // `GetViewModel(0)` is the view model itself — the arms — not the weapon attached to them.
        (run.Team, run.OnViewModel, run.Weapon).ShouldBe((Blue, true, ViewmodelScene.ArmsEntityIndex));
    }

    /// <remarks>
    /// **A disguise hides only another player's glow** (:7516-7520): the local player's shows, in his own team's colour
    /// (:7576-7584), so his crits show on his view model. A cloak hides his too (:7514).
    /// </remarks>
    [TestCase(PlayerConditions.Disguised, true)]
    [TestCase(PlayerConditions.Stealthed, false)]
    public void At_TheLocalPlayerDisguisedOrCloaked_ShowsOnlyWhenDisguised(int condition, bool shows)
    {
        ScenePlayer spy = Player(3, With(11, condition), team: Red) with { PlayerClass = SpyClass };

        IReadOnlyList<CritBoostRun> runs = new CritBoostEffects().At(1, _ => [spy], 3, Boostable);

        runs.Select(run => run.Team).ShouldBe(shows ? [Red] : []);
    }

    /// <remarks>
    /// **Neither think updates while kritzed**: `CTFCondition_CritBoost::OnThink` updates when the effect's owner is not
    /// `pWeapon`, which for the local player is `GetViewModel(0)` itself (`tf_condition.cpp:377-390`) — his effect's owner —
    /// and for another player the active weapon his effect is on. So a weapon that stops being boostable while he holds it,
    /// with no condition changing, keeps the glow until an event (`tf_player_shared.cpp:7508-7511`).
    /// </remarks>
    [TestCase(3, 1)]
    [TestCase(9, 1)]
    public void At_AKritzedPlayerWhoseWeaponStopsBeingBoostable_KeepsTheGlowUntilAnEvent(int localEntity, int runs)
    {
        // Kritzed on weapon 40 from 100; from 110 the weapon cannot be boosted (standing for an attribute the
        // schema changed), signalled here by his health, which no update event reads.
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? Kritzed : default) with { Health = tick < 110 ? 300 : 299 }, Player(9, default)];
        static bool FullHealth(ScenePlayer player) => player.Health == 300;

        new CritBoostEffects().At(105, players, localEntity, FullHealth).Count(run => run.Entity == 3).ShouldBe(1);
        new CritBoostEffects().At(120, players, localEntity, FullHealth).Count(run => run.Entity == 3).ShouldBe(runs);
    }

    /// <remarks>
    /// **The `Weapon_General.CritPower` loop lives with the effect** (`tf_player_shared.cpp:7541-7547`, `:7603-7611`): the
    /// branch that destroys one destroys the other, and the loop is made beside the effect while he holds a TF weapon.
    /// </remarks>
    [Test]
    public void Loops_AKritzedPlayer_LoopsFromThatTickUntilTheBoostEnds()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => [Player(3, tick is >= 100 and < 120 ? Kritzed : default)];

        effects.At(99, players, null, Boostable);
        effects.Loops(99).ShouldBeEmpty();
        effects.At(119, players, null, Boostable);
        effects.Loops(119).ShouldBe([new CritPowerLoop(3, 100)]);
        effects.At(120, players, null, Boostable);
        effects.Loops(120).ShouldBeEmpty("SoundDestroy beside StopEmissionAndDestroyImmediately");
    }

    /// <remarks>
    /// **A demo charge's crit is an add and a remove on the client** (B906): `OnConditionAdded` and `OnConditionRemoved` call
    /// `OnAddDemoCharge` and `OnRemoveDemoCharge` for TF_COND_CRITBOOSTED_DEMO_CHARGE, 35 (`tf_player_shared.cpp:1618`,
    /// `:1908`), on the packet whose data adds or removes it. The control is TF_COND_CRITBOOSTED, 11, which glows but is no
    /// charge.
    /// </remarks>
    [Test]
    public void ChargeCrits_ADemoChargeAddedThenRemoved_IsAnAddThenARemoveAtThoseTicks()
    {
        CritBoostEffects effects = new();
        PlayerConditions charging = With(PlayerConditions.CritBoostedDemoCharge);

        effects.At(130, tick => [Player(3, tick is >= 100 and < 120 ? charging : default), Player(4, tick >= 100 ? Kritzed : default)], null, Boostable);

        effects.ChargeCrits.ShouldBe([new ChargeCritEdge(100, 3, Added: true), new ChargeCritEdge(120, 3, Added: false)]);
    }

    /// <remarks>
    /// **A deletion removes every condition** (`C_TFPlayer::UpdateOnRemove` → `RemoveAllCond`, `c_tf_player.cpp:4212`,
    /// `tf_player_shared.cpp:1545-1564`), so a player deleted while charging removes the charge on that tick; one gone
    /// dormant keeps it, the control.
    /// </remarks>
    /// <param name="deletedAt">The tick his entity is deleted, or null for dormant.</param>
    /// <param name="expected">The edges by tick 170.</param>
    [TestCase(151, 2)]
    [TestCase(null, 1)]
    public void ChargeCrits_APlayerDeletedWhileCharging_RemovesTheChargeOnThatTick(int? deletedAt, int expected)
    {
        CritBoostEffects effects = new();
        PlayerConditions charging = With(PlayerConditions.CritBoostedDemoCharge);
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 3 && deletedAt > after ? deletedAt : null;

        effects.At(170, tick => tick is >= 100 and <= 150 ? [Player(3, charging, weapon: null) with { X = 5f, Y = 6f, Z = 7f }] : [], null, Boostable, deletedAfter: deletedAfter);

        effects.ChargeCrits.Count.ShouldBe(expected);
        effects.ChargeCrits[^1].ShouldBe(deletedAt is { } at
            ? new ChargeCritEdge(at, 3, Added: false, (5f, 6f, 7f))
            : new ChargeCritEdge(100, 3, Added: true, (5f, 6f, 7f)));
    }

    /// <remarks>
    /// **A new player in a charging player's slot, his deletion never reached, removes the old one's charge first** (review):
    /// the old entity's `UpdateOnRemove` ran before the new one arrived. Each edge is placed where its own player was.
    /// </remarks>
    [Test]
    public void ChargeCrits_ASlotRefilledWithNoDeletionKnown_RemovesTheOldChargeThenAddsTheNew()
    {
        CritBoostEffects effects = new();
        PlayerConditions charging = With(PlayerConditions.CritBoostedDemoCharge);

        effects.At(160, tick => tick switch
        {
            < 100 => [],
            <= 150 => [Player(3, charging) with { X = 1f }],
            _ => [Player(3, charging) with { SerialNumber = 6, X = 2f }],
        }, null, Boostable);

        effects.ChargeCrits.ShouldBe([
            new ChargeCritEdge(100, 3, Added: true, (1f, 0f, 0f)),
            new ChargeCritEdge(151, 3, Added: false, (1f, 0f, 0f)),
            new ChargeCritEdge(151, 3, Added: true, (2f, 0f, 0f))]);
    }

    /// <remarks>
    /// **The enemy early return comes before the loop** (`tf_player_shared.cpp:7562-7566`): a blinking enemy makes neither,
    /// a blinking friend both — the control.
    /// </remarks>
    [TestCase(Red, 0)]
    [TestCase(Blue, 1)]
    public void Loops_ABlinkingPlayer_LoopsOnlyOnTheLocalTeam(int team, int loops)
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = _ => [Player(3, With(11, 9), team), Player(9, default)];

        effects.At(1, players, 9, Boostable);

        effects.Loops(1).Count.ShouldBe(loops);
    }

    /// <remarks>
    /// **A weapon deleted under the effect does not stop the loop**: the deletion releases the particles
    /// (`particle_property.cpp:69-74`) but nothing calls `SoundDestroy`, which only a refresh or the display ending does.
    /// </remarks>
    [Test]
    public void Loops_TheWeaponDeletedUnderTheGlow_KeepsLooping()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 110 ? 40 : null)];
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 40 && after < 110 ? 110 : null;

        effects.At(200, players, null, Boostable, deletedAfter: deletedAfter).ShouldBeEmpty("the glow was released and has faded");

        effects.Loops(200).ShouldBe([new CritPowerLoop(3, 100)]);
    }

    /// <remarks>A refresh destroys the loop and makes it again (`:7524-7548`, `:7603-7611`): a new loop, a new start.</remarks>
    [Test]
    public void Loops_AnUncloak_MakesANewLoop()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => [Player(
            3, tick is >= 110 and < 120 ? With(11, PlayerConditions.Stealthed) : Kritzed) with { PlayerClass = SpyClass }];

        effects.At(115, players, null, Boostable);
        effects.Loops(115).ShouldBeEmpty();
        effects.At(120, players, null, Boostable);
        effects.Loops(120).ShouldBe([new CritPowerLoop(3, 120)]);
    }

    /// <remarks>
    /// **The local player's effect needs no weapon but his loop does** (`:7604`, `GetActiveTFWeapon()`): kritzed holding
    /// nothing, he has the glow and no loop. His think does not update (the effect's owner is the view model, `pWeapon` for
    /// him, `tf_condition.cpp:377-390`), so holding one makes no loop until the next event — the energy drink at 120. The
    /// glow is not remade by it.
    /// </remarks>
    [Test]
    public void Loops_TheLocalPlayerKritzedHoldingNothing_LoopsFromTheNextEventAfterHeHoldsAWeapon()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
            [Player(3, tick switch { < 100 => default, < 120 => Kritzed, _ => With(11, PlayerConditions.EnergyBuff) }, weapon: tick < 110 ? null : 40)];

        effects.At(105, players, 3, Boostable).ShouldHaveSingleItem();
        effects.Loops(105).ShouldBeEmpty();
        effects.At(119, players, 3, Boostable);
        effects.Loops(119).ShouldBeEmpty("no think updates his effect");

        effects.At(120, players, 3, Boostable).ShouldHaveSingleItem().From.ShouldBe(100);
        effects.Loops(120).ShouldBe([new CritPowerLoop(3, 120)]);
    }

    [Test]
    public void At_APlayerWhoBecomesBoosted_RunsFromThatTickOnTheWeaponHeldThenAndKeepsBoth()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 130 ? 40 : 41)];

        effects.At(99, players, null, Boostable).ShouldBeEmpty();
        effects.At(100, players, null, Boostable).ShouldHaveSingleItem().ShouldBe(new CritBoostRun(3, 40, Blue, 100, null, 100));
        effects.At(150, players, null, Boostable).ShouldHaveSingleItem()
            .ShouldBe(new CritBoostRun(3, 40, Blue, 100, null, 100), "a switch to 41 does not move it");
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
            weapon: tick < 115 ? 40 : 41) with { PlayerClass = SpyClass }];

        effects.At(100, players, null, Boostable);

        effects.At(120, players, null, Boostable).ShouldHaveSingleItem().ShouldBe(new CritBoostRun(3, 41, Blue, 120, null, 120));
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

        met.ShouldBe(new CritBoostRun(3, 40, Blue, 1000 - CritBoostEffects.WindowTicks, null, 100), "made at 100, stepped from the window");
    }

    /// <remarks>
    /// `tf_player_shared.cpp:8075-8079`: TF_COND_CRITBOOSTED_RAGE_BUFF crits only a weapon whose script says
    /// `"WeaponType" "primary"`. A missing script is no `CTFWeaponBase`, so neither branch runs.
    /// </remarks>
    [TestCase("primary", true)]
    [TestCase("secondary", false)]
    [TestCase(null, false)]
    public void WeaponCrits_RageBuffAndAWeaponType_CritsOnlyAPrimary(string? weaponType, bool expected)
    {
        Func<ScenePlayer, bool> crits = CritBoostEffects.WeaponCrits(Scripts(weaponType), hooks: null);
        ScenePlayer soldier = Player(3, With(PlayerConditions.CritBoostedRageBuff)) with { WeaponClass = "CTFRocketLauncher", PlayerClass = 3 };

        crits(soldier).ShouldBe(expected);
        ShownTeam(soldier, localEntity: 9, Boostable, crits).ShouldBe(expected ? Blue : null);
    }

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
        ScenePlayer soldier = Player(3, default) with
        {
            WeaponClass = "CTFRocketLauncher", PlayerClass = 3, Health = health, MaxHealth = 300, Items = [gun],
        };

        CritBoostEffects.WeaponCrits(Scripts("secondary"), hooks)(soldier).ShouldBe(expected);
    }

    /// <remarks>
    /// A rage-buffed pyro's flamethrower crits and his shotgun does not, but a switch by a player other than the local one
    /// calls no update unless it is a delayed one (`Weapon_Switch`'s, `tf_player_shared.cpp:11891`), so the glow stays on
    /// the flamethrower; a fresh evaluation every tick would drop it at the switch.
    /// </remarks>
    [Test]
    public void At_ARageBuffedPlayerSwitchingAwayFromHisPrimary_KeepsTheGlow()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? With(PlayerConditions.CritBoostedRageBuff) : default, weapon: tick < 130 ? 40 : 41)];

        for (int played = 90; played <= 150; played++)
        {
            effects.At(played, players, null, Boostable, PrimaryIs40);
        }

        effects.At(150, players, null, Boostable, PrimaryIs40).ShouldHaveSingleItem().Weapon.ShouldBe(40, "played through");
        new CritBoostEffects().At(150, players, null, Boostable, PrimaryIs40).ShouldHaveSingleItem().Weapon
            .ShouldBe(40, "a seek settles to what playing gave");
    }

    /// <remarks>
    /// Low-health crits come from a hook, not a condition, so nothing calls the update when health crosses the percent:
    /// the glow waits for the next event (a condition removed at 125) and outlives the crits until the one after (200).
    /// </remarks>
    [Test]
    public void At_ALowHealthCritCrossingWithNoEvent_ChangesNothingUntilOne()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(3, tick is >= 120 and < 125 ? With(34) : default) with { Health = tick is >= 100 and < 200 ? 100 : 300 },
        ];
        static bool LowHealth(ScenePlayer player) => player.Health < 150;

        CritBoostEffects effects = new();
        effects.At(110, players, null, Boostable, LowHealth).ShouldBeEmpty("health crossed with no update");
        effects.At(150, players, null, Boostable, LowHealth).ShouldHaveSingleItem().From.ShouldBe(120);
        effects.At(205, players, null, Boostable, LowHealth).ShouldHaveSingleItem("healed with no update");
        new CritBoostEffects().At(205, players, null, Boostable, LowHealth).ShouldHaveSingleItem("a seek settles the same");
        new CritBoostEffects().At(110, players, null, Boostable, LowHealth).ShouldBeEmpty("a seek settles the same");
    }

    /// <remarks>
    /// An effect remembered before the weapon scripts arrived was decided without the weapon branches; once they arrive the
    /// next tick must settle as a seek would, not carry the old answer forward for want of an event.
    /// </remarks>
    [Test]
    public void At_AfterTheScriptsArrive_SettlesAsASeekWould()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? With(PlayerConditions.CritBoostedRageBuff) : default)];

        effects.At(150, players, null, Boostable).ShouldBeEmpty("no scripts, no weapon branch");
        effects.At(151, players, null, Boostable, PrimaryIs40).ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <remarks>
    /// The runs are part of what a forget drops: rage on a primary from 50 and 11 from 100 glow from 100 without the
    /// scripts and from 50 with them, so once they arrive the run is met as a seek meets it, already going, and stepped
    /// from one window back (84), never from the start decided without them (100).
    /// </remarks>
    [Test]
    public void At_ARunDecidedBeforeTheScripts_StartsAsASeekWithThemWould()
    {
        CritBoostEffects effects = new();
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => [Player(3, tick switch
        {
            >= 100 => With(PlayerConditions.CritBoostedRageBuff, PlayerConditions.CritBoosted),
            >= 50 => With(PlayerConditions.CritBoostedRageBuff),
            _ => default,
        })];

        effects.At(150, players, null, Boostable).ShouldHaveSingleItem().From.ShouldBe(100, "control: no weapon branch");
        effects.At(150, players, null, Boostable, PrimaryIs40).ShouldHaveSingleItem().From
            .ShouldBe(new CritBoostEffects().At(150, players, null, Boostable, PrimaryIs40)[0].From);
        effects.At(151, players, null, Boostable, PrimaryIs40).ShouldHaveSingleItem().From.ShouldBe(150 - CritBoostEffects.WindowTicks);
    }

    /// <remarks>
    /// A deleted player's effect ends at his deletion (`UpdateOnRemove` removes his conditions, `c_tf_player.cpp:4212`),
    /// where a dormant one's carries on; nothing is shown for either while he is absent, so only the run says which.
    /// </remarks>
    /// <param name="deletedAt">The tick his entity is deleted, or null for dormant.</param>
    /// <param name="runs">The runs at tick 170.</param>
    [TestCase(151, 0)]
    [TestCase(null, 1)]
    public void At_APlayerDeletedRatherThanDormant_EndsHisEffect(int? deletedAt, int runs)
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => tick is >= 100 and <= 150 ? [Player(3, Kritzed)] : [];
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 3 && deletedAt > after ? deletedAt : null;

        new CritBoostEffects().At(170, players, null, Boostable, deletedAfter: deletedAfter).Count.ShouldBe(runs);
    }

    /// <remarks>
    /// The deletion is applied before the tick's players, so a new player filling the slot on the tick of the deletion
    /// keeps the effect he arrives with.
    /// </remarks>
    [Test]
    public void At_ASlotRefilledOnTheTickOfADeletion_KeepsTheNewPlayersEffect()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => tick switch
        {
            < 100 => [],
            <= 150 => [Player(3, Kritzed)],
            _ => [Player(3, Kritzed) with { SerialNumber = 6 }],
        };
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 3 && after < 151 ? 151 : null;

        new CritBoostEffects().At(170, players, null, Boostable, deletedAfter: deletedAfter).ShouldHaveSingleItem().From.ShouldBe(151);
    }

    /// <remarks>
    /// A different recording forgets on its own: what one instance answers after another's players is what a fresh one
    /// answers, with the runs' starts included.
    /// </remarks>
    [Test]
    public void At_AnotherRecordingsPlayers_AnswersAsAFreshInstance()
    {
        Func<int, IReadOnlyList<ScenePlayer>> first = tick => [Player(3, tick >= 100 ? With(PlayerConditions.CritBoosted) : default)];
        Func<int, IReadOnlyList<ScenePlayer>> second = tick => [Player(3, tick >= 120 ? With(PlayerConditions.CritBoosted) : default)];
        CritBoostEffects effects = new();

        effects.At(150, first, null, Boostable).ShouldHaveSingleItem().From.ShouldBe(100, "control");
        effects.At(150, second, null, Boostable).ShouldHaveSingleItem().From.ShouldBe(120);
    }

    /// <remarks>
    /// A player arriving is diffed against no conditions (`SyncConditions`, `tf_player_shared.cpp:1417-1421`): one with
    /// none that updates makes no `UpdateCritBoostEffect` call, so a weapon branch alone shows nothing until an event,
    /// where one arriving crit-boosted makes the effect at once.
    /// </remarks>
    [Test]
    public void At_APlayerArrivingWithOnlyAWeaponBranch_MakesNoEffectUntilAnEvent()
    {
        Func<ScenePlayer, bool> always = static _ => true;

        new CritBoostEffects().At(100, static _ => [Player(3, default)], null, Boostable, always).ShouldBeEmpty();
        new CritBoostEffects().At(100, static _ => [Player(3, With(PlayerConditions.CritBoosted))], null, Boostable)
            .ShouldHaveSingleItem("control: arriving boosted");
    }

    /// <remarks>
    /// `CTFCondition_CritBoost::OnThink` (`tf_condition.cpp:370-393`) updates while TF_COND_CRITBOOSTED holds and the
    /// effect sits on another weapon than the active one; a switch to one that cannot be crit-boosted finds nothing to
    /// display and destroys it (`tf_player_shared.cpp:7508-7511`, `:7524-7539`). For a player not the local one the
    /// think runs in `OnPreDataChanged` (`:1413-1430`), before a packet's data lands, so the switch on 130's packet is
    /// seen by the think on 131's.
    /// </remarks>
    [Test]
    public void At_AKritzedPlayerSwitchingToAWeaponThatCannotBeBoosted_LosesTheGlow()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 130 ? 40 : 41)];
        static bool NotWeapon41(ScenePlayer player) => player.ActiveWeapon != 41;

        new CritBoostEffects().At(130, players, null, NotWeapon41).ShouldHaveSingleItem();
        new CritBoostEffects().At(131, players, null, NotWeapon41).ShouldBeEmpty();
    }

    /// <remarks>
    /// A delayed switch (`holster_anim_time`) completes in `SharedThink` for every player (`tf_player_shared.cpp:3099-3101`)
    /// and reaches `Weapon_Switch`'s update (:11891): a rage-buffed pyro whose delayed switch to his primary completes gets
    /// the glow, where an instant switch, no update for anyone but the local player, would not. It completes when the
    /// client's curtime reaches the pending time (:11819-11825), not when the server's clear arrives; one the server
    /// clears first (a death, `ForceRespawn`) never completes on the client.
    /// </remarks>
    /// <param name="clearedAt">The tick the server's time clears.</param>
    /// <param name="glowsAt">The tick the glow is first shown, or null for never.</param>
    [TestCase(120, 120)]
    [TestCase(125, 120)]
    [TestCase(115, null)]
    public void At_ADelayedSwitchCompleting_UpdatesTheEffectWhenCurtimeReachesIt(int clearedAt, int? glowsAt)
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(3, With(PlayerConditions.CritBoostedRageBuff), weapon: tick < 120 ? 41 : 40) with
            {
                HolsterAnimTime = tick >= 110 && tick < clearedAt ? 1.2f : 0f,
                SwitchTo = 40,
            },
        ];
        CritBoostEffects effects = new();

        for (int tick = 100; tick <= 140; tick++)
        {
            effects.At(tick, players, null, Boostable, PrimaryIs40, curtimeAt: then => then / 100f)
                .Count.ShouldBe(tick >= glowsAt ? 1 : 0, $"tick {tick}");
        }
    }

    /// <remarks>
    /// One time completes once (`Weapon_Switch` clears the client's copy, `tf_player_shared.cpp:11819-11825`): the glow made
    /// at 120 on the primary survives his health falling below what can be boosted at 122, which no event reports, while
    /// the same time is still sent, where a second completion would update and destroy it.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchsTimeStillSentAfterItCompleted_CompletesNoMore()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(3, With(PlayerConditions.CritBoostedRageBuff), weapon: tick < 120 ? 41 : 40) with
            {
                HolsterAnimTime = tick is >= 110 and < 130 ? 1.2f : 0f,
                SwitchTo = 40,
                Health = tick < 122 ? 300 : 100,
            },
        ];
        CritBoostEffects effects = new();

        for (int tick = 100; tick <= 125; tick++)
        {
            effects.At(tick, players, null, static player => player.Health > 150, PrimaryIs40, curtimeAt: then => then / 100f)
                .Count.ShouldBe(tick >= 120 ? 1 : 0, $"tick {tick}");
        }
    }

    /// <remarks>
    /// The delayed switch completes to `m_hSwitchTo` as the client holds it (`tf_player_shared.cpp:3101`, `:11836`), with
    /// the update on the weapon it switched to (`:11891`), whatever weapon the packet then reports.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchCompleting_UpdatesOnTheWeaponSwitchedTo()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(3, With(PlayerConditions.CritBoostedRageBuff), weapon: tick < 120 ? 41 : 42) with
            {
                HolsterAnimTime = tick >= 110 ? 1.2f : 0f,
                SwitchTo = 40,
            },
        ];

        new CritBoostEffects().At(120, players, null, Boostable, PrimaryIs40, curtimeAt: then => then / 100f)
            .ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <remarks>
    /// `BaseClass::Weapon_Switch` sets `m_hActiveWeapon` before the update (`basecombatcharacter_shared.cpp:62`,
    /// `tf_player_shared.cpp:11891`), so `IsCritBoosted` reads the type of the weapon switched to (:8075-8079): a
    /// rage-buffed pyro whose delayed switch back to his flamethrower completes gets the glow, though the packet still
    /// reports the shotgun.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchCompleting_ReadsTheClassOfTheWeaponSwitchedTo()
    {
        EconAttributeWire none = new([], [], false);
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(3, With(PlayerConditions.CritBoostedRageBuff), weapon: 41) with
            {
                WeaponClass = "CTFShotgun_Pyro",
                Items = [new SceneItem(40, "CTFFlameThrower", 21, none, IsWeapon: true), new SceneItem(41, "CTFShotgun_Pyro", 12, none, IsWeapon: true)],
                HolsterAnimTime = tick >= 110 ? 1.2f : 0f,
                SwitchTo = 40,
            },
        ];
        static bool FlamethrowerCrits(ScenePlayer player) =>
            player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) && player.WeaponClass == "CTFFlameThrower";

        new CritBoostEffects().At(120, players, null, Boostable, FlamethrowerCrits, curtimeAt: then => then / 100f)
            .ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <remarks>
    /// The early return is for a player not on the local player's team (`GetTeamNumber() != GetLocalPlayerTeam()`,
    /// `tf_player_shared.cpp:7562`, `cdll_util.cpp:167-175`), not `IsEnemyPlayer`: on a SourceTV recording the local player
    /// is a spectator, so a kritzed player blinking out of cloak arrives with no effect; to a teammate recording he has one.
    /// </remarks>
    /// <param name="localEntity">The local player, a teammate on BLU, or null for SourceTV.</param>
    /// <param name="effects">The effects shown.</param>
    [TestCase(null, 0)]
    [TestCase(1, 1)]
    public void At_ABlinkingPlayer_ArrivesWithNoEffectUnlessOnTheLocalTeam(int? localEntity, int effects)
    {
        IReadOnlyList<ScenePlayer> frame =
            [Player(1, default), Player(3, With(PlayerConditions.CritBoosted, PlayerConditions.StealthedBlink))];

        new CritBoostEffects().At(100, _ => frame, localEntity, Boostable).Count.ShouldBe(effects);
    }

    /// <remarks>
    /// A local player whose team the recording never sent is on `m_iTeamNum`'s default, 0 (`GetLocalPlayerTeam`,
    /// `cdll_util.cpp:167-175`), so a blinking player with no team sent either is on his team and keeps his effect. A
    /// blinking BLU player is the control: not on team 0, he arrives with none.
    /// </remarks>
    [TestCase(null, 1)]
    [TestCase(Blue, 0)]
    public void At_ABlinkingPlayerBesideALocalPlayerWithNoTeamSent_IsOnTeamZero(int? blinkerTeam, int effects)
    {
        IReadOnlyList<ScenePlayer> frame =
        [
            Player(1, default) with { Team = null },
            Player(3, With(PlayerConditions.CritBoosted, PlayerConditions.StealthedBlink)) with { Team = blinkerTeam },
        ];

        new CritBoostEffects().At(100, _ => frame, 1, Boostable).Count.ShouldBe(effects);
    }

    /// <remarks>
    /// A recorder missing from a frame is still the client's local player, on the team he last had — or `m_iTeamNum`'s
    /// default, 0, before any (`GetLocalPlayerTeam`, `cdll_util.cpp:167-175`) — never the SourceTV spectator. A blinking
    /// player with no team sent is on team 0, so with no recorder seen he keeps his effect; beside a BLU recorder seen
    /// before, he is not on the local team and arrives with none.
    /// </remarks>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void At_ABlinkingPlayerWhileTheRecorderIsMissing_IsJudgedByHisLastTeam(bool recorderSeenBlu, int effects)
    {
        ScenePlayer blinker = Player(3, With(PlayerConditions.CritBoosted, PlayerConditions.StealthedBlink)) with { Team = null };

        new CritBoostEffects().At(
                100,
                tick => tick < 100 && recorderSeenBlu ? [Player(1, default)] : [blinker],
                1,
                Boostable)
            .Count.ShouldBe(effects);
    }

    /// <remarks>
    /// The recorder's team is the recording's: a second recording whose recorder is not yet in a frame is on team 0, not on
    /// the first one's BLU, so his team-0 blinker keeps his effect (`cdll_util.cpp:167-175`, `tf_player_shared.cpp:7562`).
    /// The control replays the first recording again, which keeps his BLU.
    /// </remarks>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void At_ANewRecordingWhoseRecorderIsMissing_ForgetsTheLastOnesTeam(bool newRecording, int effects)
    {
        ScenePlayer blinker = Player(3, With(PlayerConditions.CritBoosted, PlayerConditions.StealthedBlink)) with { Team = null };
        Func<int, IReadOnlyList<ScenePlayer>> first = tick => tick < 100 ? [Player(1, default)] : [blinker];
        Func<int, IReadOnlyList<ScenePlayer>> second = _ => [blinker];
        CritBoostEffects effects0 = new();
        effects0.At(100, first, 1, Boostable);

        effects0.At(100, newRecording ? second : first, 1, Boostable).Count.ShouldBe(effects);
    }

    /// <remarks>
    /// `InvisibilityThink`'s safety net (`tf_player_shared.cpp:7979-7988`): the client removes TF_COND_STEALTHED from a player
    /// not a spy, after the data as well as in the think (:1497), and `OnRemoveStealthed` forces a refresh (:7073) that
    /// makes the effect the stealth hid. A spy keeps his cloak and shows none, and so does one whose class is not yet known.
    /// </remarks>
    /// <param name="playerClass">The player's class, or null when not yet known.</param>
    /// <param name="effects">The effects shown.</param>
    [TestCase(5, 1)]
    [TestCase(8, 0)]
    [TestCase(null, 0)]
    public void At_AStealthedPlayerNotASpy_IsUncloakedByTheClient(int? playerClass, int effects)
    {
        IReadOnlyList<ScenePlayer> frame =
            [Player(3, With(PlayerConditions.CritBoosted, PlayerConditions.Stealthed)) with { PlayerClass = playerClass }];

        new CritBoostEffects().At(100, _ => frame, null, Boostable).Count.ShouldBe(effects);
    }

    /// <remarks>
    /// The client's `m_nPlayerCond` takes the server's only when the server changes it, so the bit the safety net cleared
    /// stays cleared while the server keeps sending the same word: no packet after the first diffs a cloak back on, and
    /// the effect made at 100 is the one still drawn at 110.
    /// </remarks>
    [Test]
    public void At_AStealthedPlayerNotASpyOverUnchangedPackets_KeepsTheEffectFromTheFirst()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => tick < 100 ? [] : [Player(3, With(PlayerConditions.CritBoosted, PlayerConditions.Stealthed))];

        new CritBoostEffects().At(110, players, null, Boostable).ShouldHaveSingleItem().From.ShouldBe(100);
    }

    /// <remarks>
    /// A weapon deleted while its player lives releases its particles (`particle_property.cpp:69-74`, :259-279): emission
    /// stops at the deletion, but `m_pCritBoostEffect` still names the effect, so it is the same run, released. He still
    /// holds the deleted index, whose handle reads null as the owner does, so `OnThink` does not update it
    /// (`tf_condition.cpp:387`) and nothing restarts it. Stopped, it finishes and is deleted, which nulls the reference
    /// (`particlemgr.cpp:1582-1585`, `particles_new.h:334`). *Interpolated:* it finishes one second after the stop, the
    /// `_glow` child's longest life. The loop is not the effect's and plays on.
    /// </remarks>
    [Test]
    public void At_AWeaponDeletedUnderItsGlow_KeepsTheEffectStoppedUntilItFinishes()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => tick < 100 ? [] : [Player(3, Kritzed)];
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 40 && after < 130 ? 130 : null;
        CritBoostEffects effects = new();

        effects.At(129, players, null, Boostable, deletedAfter: deletedAfter).ShouldHaveSingleItem("control").Released.ShouldBeNull();
        CritBoostRun released = effects.At(195, players, null, Boostable, deletedAfter: deletedAfter).ShouldHaveSingleItem();
        (released.From, released.Stop, released.Released, released.Rearmed).ShouldBe((100, (int?)null, (int?)130, (int?)null));
        effects.At(196, players, null, Boostable, deletedAfter: deletedAfter).ShouldBeEmpty();
        effects.Loops(196).ShouldBe([new CritPowerLoop(3, 100)]);
    }

    /// <remarks>
    /// **(a) An update that displays restarts it** (`tf_player_shared.cpp:7595-7598`): holding a new weapon, `OnThink` finds
    /// the owner (null) is not the active weapon and updates on the first packet that thinks with it held, 131 — the think
    /// runs before the data of 130 lands — and `StartEmission` emits again on the deleted weapon's last points. Under
    /// TF_COND_CRITBOOSTED the think does so every packet, so the effect never finishes.
    /// </remarks>
    [Test]
    public void At_AKritzedPlayerHoldingANewWeapon_RestartsTheReleasedEffectOnTheNextThink()
    {
        CritBoostRun run = new CritBoostEffects().At(400, tick => Replaced(tick, Kritzed), null, Boostable, deletedAfter: ReplacedAt130)
            .ShouldHaveSingleItem();

        (run.Weapon, run.From, run.Stop, run.Released, run.Rearmed).ShouldBe((40, 334, (int?)null, (int?)130, (int?)131));
        run.Made.ShouldBe(100);
    }

    /// <remarks>
    /// **(c) Left alone, it finishes, and the next update makes a new effect on the weapon held** (`:7572-7584`): crit
    /// condition 33 has no think, so only an event updates. The energy drink added at 180, before the interpolated finish at
    /// 196, restarts the released effect on 40's points; added at 250, after it, makes one on 41. The loop is the first one
    /// in both: it exists, so none is made (`:7603`).
    /// </remarks>
    [TestCase(180, 40, 100)]
    [TestCase(250, 41, 250)]
    public void At_AReleasedEffectLeftAlone_IsRestartedBeforeItFinishesAndMadeAgainAfter(int drink, int weapon, int made)
    {
        Func<int, IReadOnlyList<ScenePlayer>> players =
            tick => Replaced(tick, tick < drink ? With(33) : With(33, PlayerConditions.EnergyBuff));
        CritBoostEffects effects = new();

        CritBoostRun run = effects.At(260, players, null, Boostable, deletedAfter: ReplacedAt130).ShouldHaveSingleItem();

        (run.Weapon, run.Made).ShouldBe((weapon, made));
        effects.Loops(260).ShouldBe([new CritPowerLoop(3, 100)]);
    }

    /// <remarks>
    /// **(b) A display ending on a restarted effect only stops it** (`tf_player_shared.cpp:7533-7536`): its owner is null, so
    /// it fades from the boost's end on its points rather than vanishing, and the reference and the loop are cleared.
    /// </remarks>
    [Test]
    public void At_ARestartedEffectWhoseBoostEnds_FadesFromThatTick()
    {
        CritBoostEffects effects = new();

        CritBoostRun run = effects.At(160, tick => Replaced(tick, tick < 150 ? Kritzed : default), null, Boostable, deletedAfter: ReplacedAt130)
            .ShouldHaveSingleItem();

        (run.Stop, run.Released, run.Rearmed).ShouldBe(((int?)150, (int?)130, (int?)131));
        effects.Loops(160).ShouldBeEmpty();
    }

    /// <summary>Player 3 from tick 100, on weapon 40 until it is deleted at 130 and on 41 from then.</summary>
    private static IReadOnlyList<ScenePlayer> Replaced(int tick, PlayerConditions conditions) =>
        tick < 100 ? [] : [Player(3, conditions, weapon: WeaponHeld(tick))];

    private static int WeaponHeld(int tick) => tick < 130 ? 40 : 41;

    /// <summary>Weapon 40 deleted at 130.</summary>
    private static int? ReplacedAt130(int entity, int after) => entity == 40 && after < 130 ? 130 : null;

    /// <remarks>
    /// A deletion and a destroy on the same tick — the weapon replaced and the boost gone in one packet — still release the
    /// effect to fade: the update finds its owner null and only stops its emission (`tf_player_shared.cpp:7533-7536`).
    /// </remarks>
    [Test]
    public void At_AWeaponDeletedOnTheTickTheBoostEnds_StillReleasesItToFade()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        {
            if (tick < 100)
            {
                return [];
            }

            return [Player(3, tick < 130 ? Kritzed : default)];
        };
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 40 && after < 130 ? 130 : null;

        new CritBoostEffects().At(135, players, null, Boostable, deletedAfter: deletedAfter).ShouldHaveSingleItem().Stop.ShouldBe(130);
    }

    /// <remarks>
    /// The first condition word as decoded carries the condition list's TF_COND_CRITBOOSTED (B902), which `AddCond` never
    /// writes into `m_nPlayerCond` (`tf_player_shared.cpp:1135-1139`): the list gaining it at 110 is not a new `m_nPlayerCond`,
    /// so the cloak the client cleared at 100 stays cleared and the effect made then is kept, not destroyed and remade.
    /// </remarks>
    [Test]
    public void At_TheConditionListChangingUnderAClearedCloak_KeepsTheEffectFromTheFirst()
    {
        PlayerConditions cloaked = With(33, PlayerConditions.Stealthed);
        PlayerConditions listed = With(33, 11, PlayerConditions.Stealthed);
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        {
            if (tick < 100)
            {
                return [];
            }

            return [Player(3, tick < 110 ? cloaked : listed)];
        };

        new CritBoostEffects().At(120, players, null, Boostable).ShouldHaveSingleItem().From.ShouldBe(100);
    }

    /// <remarks>
    /// The cloak at 140 ends the gone effect, an update with nothing to display (`tf_player_shared.cpp:7524-7539`), and the
    /// client's uncloak of a player not a spy (:7979-7988, :7073) makes a new one on the weapon held, 41 (:7572-7584), where
    /// the effect left on deleted weapon 40 only faded.
    /// </remarks>
    [Test]
    public void At_AGoneEffectEndedByACloak_IsMadeAgainByTheUncloakOnTheWeaponHeld()
    {
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 40 && after < 130 ? 130 : null;
        PlayerConditions cloaked = With(11, PlayerConditions.Stealthed);
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        {
            if (tick < 100)
            {
                return [];
            }

            return [Player(3, tick == 140 ? cloaked : Kritzed, weapon: tick < 130 ? 40 : 41)];
        };
        CritBoostEffects effects = new();

        effects.At(135, players, null, Boostable, deletedAfter: deletedAfter).ShouldHaveSingleItem("control: released").Released.ShouldBe(130);
        CritBoostRun run = effects.At(140, players, null, Boostable, deletedAfter: deletedAfter).Where(each => each.Stop is null).ShouldHaveSingleItem();
        run.Weapon.ShouldBe(41);
        run.From.ShouldBe(140);
    }

    /// <remarks>
    /// `OnThink` updates a gone effect once a weapon is held, its owner reading null (`tf_condition.cpp:384-389`), and an
    /// update with nothing to display destroys it (`tf_player_shared.cpp:7524-7539`): weapon 41 cannot be boosted, so the
    /// effect is gone for good at 131, and the rage buff added at 145 makes a new one on weapon 42, where a gone effect
    /// kept would only restart emission (:7595-7598).
    /// </remarks>
    [Test]
    public void At_AGoneEffectUpdatedOnAWeaponThatCannotBeBoosted_IsDestroyedAndMadeAgainByTheNextEvent()
    {
        Func<int, int, int?> deletedAfter = (entity, after) => entity == 40 && after < 130 ? 130 : null;
        PlayerConditions buffed = With(11, PlayerConditions.CritBoostedRageBuff);
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        {
            if (tick < 100)
            {
                return [];
            }

            return [Player(3, tick < 145 ? Kritzed : buffed, weapon: tick switch { < 130 => 40, < 140 => 41, _ => 42 })];
        };
        static bool NotWeapon41(ScenePlayer player) => player.ActiveWeapon != 41;

        new CritBoostEffects().At(150, players, null, NotWeapon41, deletedAfter: deletedAfter)
            .Where(run => run.Stop is null).ShouldHaveSingleItem().Weapon.ShouldBe(42);
    }

    /// <remarks>
    /// A delayed switch to a weapon not among those he carries reads no class for it, rather than the class the packet
    /// names for the weapon he holds (`basecombatcharacter_shared.cpp:62`): the packet's flamethrower at 115 is not the
    /// weapon switched to at 120, so the rage buff crits nothing.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchToAWeaponNotAmongHisItems_ReadsNoClass()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(3, tick < 105 ? default : With(PlayerConditions.CritBoostedRageBuff), weapon: 41) with
            {
                WeaponClass = tick < 115 ? "CTFShotgun_Pyro" : "CTFFlameThrower",
                HolsterAnimTime = tick >= 110 ? 1.2f : 0f,
                SwitchTo = 40,
            },
        ];
        static bool FlamethrowerCrits(ScenePlayer player) =>
            player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) && player.WeaponClass == "CTFFlameThrower";

        new CritBoostEffects().At(120, players, null, Boostable, FlamethrowerCrits, curtimeAt: then => then / 100f).ShouldBeEmpty();
    }

    /// <remarks>
    /// A ghost cannot switch: `Weapon_Switch` returns before clearing the time or updating (`tf_player_shared.cpp:11792-11796`),
    /// so the think retries and the switch completes on the first packet after the ghost mode ends at 125.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchDueWhileAGhost_CompletesWhenHeIsNoLonger()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        [
            Player(
                3,
                tick < 125
                    ? With(PlayerConditions.CritBoostedRageBuff, PlayerConditions.HalloweenGhostMode)
                    : With(PlayerConditions.CritBoostedRageBuff),
                weapon: 41) with
            {
                HolsterAnimTime = tick >= 110 ? 1.2f : 0f,
                SwitchTo = 40,
            },
        ];
        CritBoostEffects effects = new();

        for (int tick = 100; tick <= 130; tick++)
        {
            effects.At(tick, players, null, Boostable, PrimaryIs40, curtimeAt: then => then / 100f)
                .Count.ShouldBe(tick >= 126 ? 1 : 0, $"tick {tick}");
        }
    }

    /// <remarks>
    /// The think runs on a packet (`OnPreDataChanged`, `tf_player_shared.cpp:1425-1430`), not on a tick: with packets every
    /// third tick, a switch on 103's packet to a weapon that cannot be boosted is seen by the think on 106's.
    /// </remarks>
    [Test]
    public void At_ASwitchBetweenSparsePackets_IsSeenByTheNextPacketsThink()
    {
        Dictionary<int, IReadOnlyList<ScenePlayer>> frames = [];

        for (int packet = 100; packet <= 112; packet += 3)
        {
            frames[packet] = [Player(3, Kritzed, weapon: packet < 103 ? 40 : 41)];
        }

        Func<int, int?> packetAt = tick => tick < 100 ? null : tick - ((tick - 100) % 3);

        // A new list on every read of the same packet, as `PlayersAt` answers a frame it fills: the packet is its tick.
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => tick < 100 ? [] : [.. frames[packetAt(tick)!.Value]];
        static bool NotWeapon41(ScenePlayer player) => player.ActiveWeapon != 41;
        CritBoostEffects effects = new();

        effects.At(105, players, null, NotWeapon41, packetAt: packetAt).ShouldHaveSingleItem();
        effects.At(106, players, null, NotWeapon41, packetAt: packetAt).ShouldBeEmpty();
    }

    /// <remarks>
    /// A dormant player receives no data and does not think (`SharedThink` from `OnPreDataChanged`,
    /// `tf_player_shared.cpp:1425-1430`), so a switch that came due while he was away completes on his return — on the
    /// client's own copy of the time, since the server completed it meanwhile and sends zero on that first packet back.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchDueWhileDormant_CompletesOnHisReturn()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        {
            if (tick is >= 115 and <= 125)
            {
                return [];
            }

            return
            [
                Player(3, With(PlayerConditions.CritBoostedRageBuff), weapon: tick < 115 ? 41 : 40) with
                {
                    HolsterAnimTime = tick is >= 110 and < 115 ? 1.2f : 0f,
                    SwitchTo = 40,
                },
            ];
        };

        new CritBoostEffects().At(126, players, null, Boostable, PrimaryIs40, curtimeAt: then => then / 100f)
            .ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <remarks>
    /// D270: an effect lives until an event ends it, however long ago it was made, so a seek must land on the weapon the
    /// playthrough's effect was made on even past any window: here a minute and a half after a switch away from it.
    /// </remarks>
    [Test]
    public void At_ASeekLongAfterTheEffectWasMade_IsThePlaythroughsWeapon()
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick =>
        {
            if (tick < 10)
            {
                return [];
            }

            return [Player(3, tick >= 100 ? With(34) : default, weapon: tick < 130 ? 40 : 41)];
        };

        new CritBoostEffects().At(6130, players, null, Boostable).ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <remarks>
    /// A kritzed player who leaves the recording and returns with the same conditions is the same `C_TFPlayer`, dormant
    /// between: his effect survives and `SyncConditions` finds nothing changed (`tf_player_shared.cpp:1417-1421`), so it
    /// stays on the first weapon, and its particles keep their age, dormant rather than destroyed
    /// (`particle_property.cpp:465-475`). A new player in the slot (another serial number) starts with none, and his
    /// effect is a new one even on a weapon entity of the same number.
    /// </remarks>
    [TestCase(0, 41, 40, 100)]
    [TestCase(1, 41, 41, 161)]
    [TestCase(1, 40, 40, 161)]
    public void At_APlayerReturningFromDormancy_KeepsHisEffectUnlessHeIsANewOne(int serialAfter, int weaponAfter, int weapon, int from)
    {
        Func<int, IReadOnlyList<ScenePlayer>> players = tick => tick switch
        {
            < 100 => [],
            <= 150 => [Player(3, Kritzed, weapon: 40)],
            <= 160 => [],
            _ => [Player(3, Kritzed, weapon: weaponAfter) with { SerialNumber = serialAfter }],
        };

        new CritBoostEffects().At(170, players, null, Boostable).ShouldHaveSingleItem().Weapon.ShouldBe(weapon);

        CritBoostEffects played = new();

        for (int tick = 100; tick < 170; tick++)
        {
            played.At(tick, players, null, Boostable);
        }

        played.At(170, players, null, Boostable).ShouldHaveSingleItem().From.ShouldBe(from);
    }

    /// <summary>The rage buff's primary-only crits, with weapon 40 the primary.</summary>
    private static bool PrimaryIs40(ScenePlayer player) =>
        player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) && player.ActiveWeapon == 40;

    private static WeaponModels Scripts(string? weaponType) => new(
        path => weaponType is not null && path == "scripts/tf_weapon_rocketlauncher.txt"
            ? Encoding.UTF8.GetBytes($"WeaponData {{ \"WeaponType\" \"{weaponType}\" }}")
            : null,
        NullLogger.Instance);
}
