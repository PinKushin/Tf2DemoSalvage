using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>The glow on a crit-boosted player's weapon — <c>CTFPlayerShared::UpdateCritBoostEffect</c> (B903), on the host's player.</summary>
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
/// // tf_condition.cpp:370-393 — CTFCondition_CritBoost::OnThink "transfers" on a weapon switch by calling
/// //   UpdateCritBoostEffect() with its default kCritBoost_Ignore (tf_player_shared.h:352), so the effect stays put
/// </code>
/// Every test here steps a real <see cref="ClientEntityList"/>, one packet a tick (<see cref="Client"/>).
/// </remarks>
public sealed class CritBoostGlowConformanceTests
{
    private const int Red = 2;
    private const int Blue = 3;

    /// <summary>`TF_CLASS_SPY`, the one class the client leaves stealthed (`tf_player_shared.cpp:7979`).</summary>
    private const int SpyClass = 8;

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

    /// <summary>A packet holding this player, or none.</summary>
    private static IReadOnlyList<ScenePlayer> When(bool sent, ScenePlayer player) => sent ? [player] : [];

    /// <summary>The rage buff's primary-only crits, with weapon 40 the primary.</summary>
    private static bool PrimaryIs40(ScenePlayer player) =>
        player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) && player.ActiveWeapon == 40;

    /// <summary>The team of the glow a player arriving with this state shows to a local player 9 on BLU.</summary>
    private static int? ShownTeam(ScenePlayer player, Func<ScenePlayer, bool>? canBeCritBoosted = null, Func<ScenePlayer, bool>? weaponCrits = null) =>
        new Client(tick => tick == 1 ? [player, Player(9, default)] : [], 9, canBeCritBoosted, weaponCrits).At(1) is [{ } run] ? run.Team : null;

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
        ShownTeam(Player(3, With(condition))).ShouldBe(Blue);

    [TestCase(12)]
    [TestCase(36)]
    [TestCase(44)]
    [TestCase(78)]
    public void At_ANeighbouringCondition_ShowsNone(int condition) =>
        ShownTeam(Player(3, With(condition))).ShouldBeNull();

    [Test]
    public void At_AWeaponThatCannotBeCritBoosted_ShowsNone() =>
        ShownTeam(Player(3, Kritzed), static _ => false).ShouldBeNull();

    [Test]
    public void At_NoActiveWeapon_ShowsNone() =>
        ShownTeam(Player(3, Kritzed, weapon: null)).ShouldBeNull();

    /// <remarks>
    /// A player whose team the recording never sent is on `m_iTeamNum`'s default, 0, which is not `TF_TEAM_RED`, so the
    /// engine makes the BLU glow (`tf_player_shared.cpp:7583`) — never none. A team sent is the control.
    /// </remarks>
    [TestCase(null, 0)]
    [TestCase(Red, Red)]
    public void At_APlayerWithNoTeamSent_ShowsTeamZerosGlow(int? team, int shown) =>
        ShownTeam(Player(3, Kritzed) with { Team = team }).ShouldBe(shown);

    [Test]
    public void At_AStealthedOrDisguisedPlayer_ShowsNoneToFriendOrEnemy()
    {
        ShownTeam(Player(3, With(11, PlayerConditions.Stealthed)) with { PlayerClass = SpyClass }).ShouldBeNull();
        ShownTeam(Player(3, With(11, PlayerConditions.Disguised))).ShouldBeNull();
        ShownTeam(Player(3, With(11, PlayerConditions.Disguised), team: Red)).ShouldBeNull();
    }

    [Test]
    public void At_ABlinkingEnemy_ShowsNoneAndABlinkingFriendShowsHisTeam()
    {
        // TF_COND_STEALTHED_BLINK, 9, is not IsStealthed: only the enemy test at :7565 asks for it.
        ShownTeam(Player(3, With(11, 9), team: Red)).ShouldBeNull();
        ShownTeam(Player(3, With(11, 9))).ShouldBe(Blue);
    }

    /// <remarks>
    /// **The local player's glow is on view model 0** (`tf_player_shared.cpp:7555-7557`), made in his own team's colour: the
    /// disguise-team branch is for a player not the local one (:7576), and the enemy early return is skipped (:7559).
    /// `GetViewModel(0)` is the view model itself — the arms — not the weapon attached to them.
    /// </remarks>
    [Test]
    public void At_TheLocalPlayer_ShowsHisTeamOnTheViewModel()
    {
        CritBoostRun run = new Client(_ => [Player(3, Kritzed)], 3).At(1).ShouldHaveSingleItem();

        (run.Team, run.OnViewModel, run.Weapon).ShouldBe((Blue, true, CritBoostGlow.ViewModelEntity));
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

        new Client(_ => [spy], 3).At(1).Select(run => run.Team).ShouldBe(shows ? [Red] : []);
    }

    /// <remarks>
    /// **Neither think updates while kritzed**: `CTFCondition_CritBoost::OnThink` updates when the effect's owner is not
    /// `pWeapon`, which for the local player is `GetViewModel(0)` itself (`tf_condition.cpp:377-390`) — his effect's owner —
    /// and for another player the active weapon his effect is on. So a weapon that stops being boostable while he holds it,
    /// with no condition changing, keeps the glow until an event (`tf_player_shared.cpp:7508-7511`).
    /// </remarks>
    [TestCase(3)]
    [TestCase(9)]
    public void At_AKritzedPlayerWhoseWeaponStopsBeingBoostable_KeepsTheGlowUntilAnEvent(int localEntity)
    {
        // Kritzed on weapon 40 from 100; from 110 the weapon cannot be boosted (standing for an attribute the schema
        // changed), signalled here by his health, which no update event reads. The energy drink at 130 is the event.
        Client client = new(
            tick => [Player(3, tick switch { < 100 => default, < 130 => Kritzed, _ => With(11, 19) }) with { Health = tick < 110 ? 300 : 299 }, Player(9, default)],
            localEntity,
            static player => player.Health == 300);

        client.At(105).ShouldHaveSingleItem();
        client.At(129).ShouldHaveSingleItem();
        client.At(130).ShouldBeEmpty();
    }

    /// <remarks>
    /// **The `Weapon_General.CritPower` loop lives with the effect** (`tf_player_shared.cpp:7541-7547`, `:7603-7611`): the
    /// branch that destroys one destroys the other, and the loop is made beside the effect while he holds a TF weapon.
    /// </remarks>
    [Test]
    public void Loops_AKritzedPlayer_LoopsFromThatTickUntilTheBoostEnds()
    {
        Client client = new(tick => [Player(3, tick is >= 100 and < 120 ? Kritzed : default)]);

        client.LoopsAt(99).ShouldBeEmpty();
        client.LoopsAt(119).ShouldBe([new CritPowerLoop(3, 100)]);
        client.LoopsAt(120).ShouldBeEmpty("SoundDestroy beside StopEmissionAndDestroyImmediately");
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
        PlayerConditions charging = With(PlayerConditions.CritBoostedDemoCharge);

        new Client(tick => [Player(3, tick is >= 100 and < 120 ? charging : default), Player(4, tick >= 100 ? Kritzed : default)])
            .ChargesAt(130).ShouldBe([new ChargeCritEdge(100, 3, Added: true), new ChargeCritEdge(120, 3, Added: false)]);
    }

    /// <remarks>
    /// **A deletion removes every condition** (`C_TFPlayer::UpdateOnRemove` → `RemoveAllCond`, `c_tf_player.cpp:4212`,
    /// `tf_player_shared.cpp:1545-1564`), so a player deleted while charging removes the charge on that tick, where he was;
    /// one gone dormant keeps it, the control.
    /// </remarks>
    /// <param name="deleted">Whether his entity is deleted at 151, or goes dormant.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void ChargeCrits_APlayerDeletedWhileCharging_RemovesTheChargeOnThatTick(bool deleted)
    {
        PlayerConditions charging = With(PlayerConditions.CritBoostedDemoCharge);
        ChargeCritEdge added = new(100, 3, Added: true, (5f, 6f, 7f));

        new Client(tick => tick is >= 100 and <= 150 ? [Player(3, charging, weapon: null) with { X = 5f, Y = 6f, Z = 7f }] : [])
        {
            Deleted = deleted ? new() { [151] = 3 } : [],
        }
            .ChargesAt(170).ShouldBe(deleted ? [added, new ChargeCritEdge(151, 3, Added: false, (5f, 6f, 7f))] : [added]);
    }

    /// <remarks>
    /// **A new player in a charging player's slot removes the old one's charge first** (review): the old entity's
    /// `UpdateOnRemove` ran before the new one arrived. Each edge is placed where its own player was.
    /// </remarks>
    [Test]
    public void ChargeCrits_ASlotRefilled_RemovesTheOldChargeThenAddsTheNew()
    {
        PlayerConditions charging = With(PlayerConditions.CritBoostedDemoCharge);

        new Client(tick => tick switch
        {
            < 100 => [],
            <= 150 => [Player(3, charging) with { X = 1f }],
            _ => [Player(3, charging) with { SerialNumber = 6, X = 2f }],
        }).ChargesAt(160).ShouldBe([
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
    public void Loops_ABlinkingPlayer_LoopsOnlyOnTheLocalTeam(int team, int loops) =>
        new Client(_ => [Player(9, default), Player(3, With(11, 9), team)], 9).LoopsAt(1).Count.ShouldBe(loops);

    /// <remarks>
    /// **A weapon deleted under the effect does not stop the loop**: the deletion releases the particles
    /// (`particle_property.cpp:69-74`) but nothing calls `SoundDestroy`, which only a refresh or the display ending does.
    /// </remarks>
    [Test]
    public void Loops_TheWeaponDeletedUnderTheGlow_KeepsLooping()
    {
        Client client = new(tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 110 ? 40 : null)])
        {
            Deleted = new() { [110] = 40 },
        };

        client.At(200).ShouldBeEmpty("the glow was released and has faded");
        client.LoopsAt(200).ShouldBe([new CritPowerLoop(3, 100)]);
    }

    /// <remarks>A refresh destroys the loop and makes it again (`:7524-7548`, `:7603-7611`): a new loop, a new start.</remarks>
    [Test]
    public void Loops_AnUncloak_MakesANewLoop()
    {
        Client client = new(tick => [Player(
            3, tick is >= 110 and < 120 ? With(11, PlayerConditions.Stealthed) : Kritzed) with { PlayerClass = SpyClass }]);

        client.LoopsAt(115).ShouldBeEmpty();
        client.LoopsAt(120).ShouldBe([new CritPowerLoop(3, 120)]);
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
        Client client = new(
            tick => [Player(3, tick switch { < 100 => default, < 120 => Kritzed, _ => With(11, PlayerConditions.EnergyBuff) }, weapon: tick < 110 ? null : 40)],
            3);

        client.At(105).ShouldHaveSingleItem();
        client.LoopsAt(105).ShouldBeEmpty();
        client.LoopsAt(119).ShouldBeEmpty("no think updates his effect");

        client.At(120).ShouldHaveSingleItem().Made.ShouldBe(100);
        client.LoopsAt(120).ShouldBe([new CritPowerLoop(3, 120)]);
    }

    [Test]
    public void At_APlayerWhoBecomesBoosted_RunsFromThatTickOnTheWeaponHeldThenAndKeepsBoth()
    {
        Client client = new(tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 130 ? 40 : 41)]);

        client.At(99).ShouldBeEmpty();
        client.At(100).ShouldBe([new CritBoostRun(3, 40, Blue, 100)]);
        client.At(6130).ShouldBe([new CritBoostRun(3, 40, Blue, 100)], "a switch to 41 does not move it");
    }

    [Test]
    public void At_TheBoostEnding_DropsTheEffectThatTick()
    {
        Client client = new(tick => [Player(3, tick is >= 100 and < 120 ? Kritzed : default)]);

        client.At(119).ShouldHaveSingleItem();
        client.At(120).ShouldBeEmpty("destroyed immediately, nothing fades");
    }

    [Test]
    public void At_AnUncloak_StartsAgainOnTheWeaponHeldThen()
    {
        // Stealth ends the display; its removal recreates the effect (`ForceRefresh`, :7073) on the active weapon.
        Client client = new(tick => [Player(
            3,
            tick is >= 110 and < 120 ? With(11, PlayerConditions.Stealthed) : Kritzed,
            weapon: tick < 115 ? 40 : 41) with { PlayerClass = SpyClass }]);

        client.At(100).ShouldHaveSingleItem();
        client.At(119).ShouldBeEmpty();
        client.At(120).ShouldBe([new CritBoostRun(3, 41, Blue, 120)]);
    }

    /// <remarks>
    /// A rage-buffed pyro's flamethrower crits and his shotgun does not, but a switch by a player other than the local one
    /// calls no update unless it is a delayed one (`Weapon_Switch`'s, `tf_player_shared.cpp:11891`), so the glow stays on
    /// the flamethrower; a fresh evaluation every tick would drop it at the switch.
    /// </remarks>
    [Test]
    public void At_ARageBuffedPlayerSwitchingAwayFromHisPrimary_KeepsTheGlow() =>
        new Client(
                tick => [Player(3, tick >= 100 ? With(PlayerConditions.CritBoostedRageBuff) : default, weapon: tick < 130 ? 40 : 41)],
                weaponCrits: PrimaryIs40)
            .At(150).ShouldHaveSingleItem().Weapon.ShouldBe(40);

    /// <remarks>
    /// Low-health crits come from a hook, not a condition, so nothing calls the update when health crosses the percent:
    /// the glow waits for the next event (a condition removed at 125) and outlives the crits until the one after (200).
    /// </remarks>
    [Test]
    public void At_ALowHealthCritCrossingWithNoEvent_ChangesNothingUntilOne()
    {
        Client client = new(
            tick => [Player(3, tick is >= 120 and < 125 ? With(34) : default) with { Health = tick is >= 100 and < 200 ? 100 : 300 }],
            weaponCrits: static player => player.Health < 150);

        client.At(110).ShouldBeEmpty("health crossed with no update");
        client.At(150).ShouldHaveSingleItem().Made.ShouldBe(120);
        client.At(205).ShouldHaveSingleItem("healed with no update");
    }

    /// <remarks>
    /// A deleted player's effect ends at his deletion (`UpdateOnRemove` removes his conditions, `c_tf_player.cpp:4212`),
    /// where a dormant one's carries on.
    /// </remarks>
    /// <param name="deleted">Whether his entity is deleted at 151, or goes dormant.</param>
    /// <param name="runs">The runs at tick 170.</param>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void At_APlayerDeletedRatherThanDormant_EndsHisEffect(bool deleted, int runs) =>
        new Client(tick => tick is >= 100 and <= 150 ? [Player(3, Kritzed)] : []) { Deleted = deleted ? new() { [151] = 3 } : [] }
            .At(170).Count.ShouldBe(runs);

    /// <remarks>
    /// A player arriving is diffed against no conditions (`SyncConditions`, `tf_player_shared.cpp:1417-1421`): one with
    /// none that updates makes no `UpdateCritBoostEffect` call, so a weapon branch alone shows nothing until an event,
    /// where one arriving crit-boosted makes the effect at once.
    /// </remarks>
    [Test]
    public void At_APlayerArrivingWithOnlyAWeaponBranch_MakesNoEffectUntilAnEvent()
    {
        new Client(static _ => [Player(3, default)], weaponCrits: static _ => true).At(100).ShouldBeEmpty();
        new Client(static _ => [Player(3, Kritzed)]).At(100).ShouldHaveSingleItem("control: arriving boosted");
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
        Client client = new(
            tick => [Player(3, tick >= 100 ? Kritzed : default, weapon: tick < 130 ? 40 : 41)],
            canBeCritBoosted: static player => player.ActiveWeapon != 41);

        client.At(130).ShouldHaveSingleItem();
        client.At(131).ShouldBeEmpty();
    }

    /// <remarks>
    /// The think runs on a packet (`OnPreDataChanged`, `tf_player_shared.cpp:1425-1430`), not on a tick: with packets every
    /// third tick, a switch on 103's packet to a weapon that cannot be boosted is seen by the think on 106's.
    /// </remarks>
    [Test]
    public void At_ASwitchBetweenSparsePackets_IsSeenByTheNextPacketsThink()
    {
        Client client = new(
            tick => When(tick >= 100 && (tick - 100) % 3 == 0, Player(3, Kritzed, weapon: tick < 103 ? 40 : 41)),
            canBeCritBoosted: static player => player.ActiveWeapon != 41);

        client.At(105).ShouldHaveSingleItem();
        client.At(106).ShouldBeEmpty();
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
        Client client = new(
            tick => [Switching(tick, tick < 120 ? 41 : 40) with { HolsterAnimTime = tick >= 110 && tick < clearedAt ? 1.2f : 0f }],
            weaponCrits: PrimaryIs40);

        for (int tick = 100; tick <= 140; tick++)
        {
            client.At(tick).Count.ShouldBe(tick >= glowsAt ? 1 : 0, $"tick {tick}");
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
        Client client = new(
            tick => [Switching(tick, tick < 120 ? 41 : 40) with { Health = tick < 122 ? 300 : 100 }],
            canBeCritBoosted: static player => player.Health > 150,
            weaponCrits: PrimaryIs40);

        for (int tick = 100; tick <= 125; tick++)
        {
            client.At(tick).Count.ShouldBe(tick >= 120 ? 1 : 0, $"tick {tick}");
        }
    }

    /// <remarks>
    /// The delayed switch completes to `m_hSwitchTo` as the client holds it (`tf_player_shared.cpp:3101`, `:11836`), with
    /// the update on the weapon it switched to (`:11891`), whatever weapon the packet then reports.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchCompleting_UpdatesOnTheWeaponSwitchedTo() =>
        new Client(tick => [Switching(tick, tick < 120 ? 41 : 42)], weaponCrits: PrimaryIs40)
            .At(120).ShouldHaveSingleItem().Weapon.ShouldBe(40);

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

        new Client(
                tick =>
                [
                    Switching(tick, 41) with
                    {
                        WeaponClass = "CTFShotgun_Pyro",
                        Items = [new SceneItem(40, "CTFFlameThrower", 21, none, IsWeapon: true), new SceneItem(41, "CTFShotgun_Pyro", 12, none, IsWeapon: true)],
                    },
                ],
                weaponCrits: FlamethrowerCrits)
            .At(120).ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <remarks>
    /// A delayed switch to a weapon not among those he carries reads no class for it, rather than the class the packet
    /// names for the weapon he holds (`basecombatcharacter_shared.cpp:62`): the packet's flamethrower at 115 is not the
    /// weapon switched to at 120, so the rage buff crits nothing.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchToAWeaponNotAmongHisItems_ReadsNoClass() =>
        new Client(
                tick =>
                [
                    Switching(tick, 41) with
                    {
                        Conditions = tick < 105 ? default : With(PlayerConditions.CritBoostedRageBuff),
                        WeaponClass = tick < 115 ? "CTFShotgun_Pyro" : "CTFFlameThrower",
                    },
                ],
                weaponCrits: FlamethrowerCrits)
            .At(120).ShouldBeEmpty();

    /// <remarks>
    /// A ghost cannot switch: `Weapon_Switch` returns before clearing the time or updating (`tf_player_shared.cpp:11792-11796`),
    /// so the think retries and the switch completes on the first packet after the ghost mode ends at 125.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchDueWhileAGhost_CompletesWhenHeIsNoLonger()
    {
        Client client = new(
            tick =>
            [
                Switching(tick, 41) with
                {
                    Conditions = tick < 125
                        ? With(PlayerConditions.CritBoostedRageBuff, PlayerConditions.HalloweenGhostMode)
                        : With(PlayerConditions.CritBoostedRageBuff),
                },
            ],
            weaponCrits: PrimaryIs40);

        for (int tick = 100; tick <= 130; tick++)
        {
            client.At(tick).Count.ShouldBe(tick >= 126 ? 1 : 0, $"tick {tick}");
        }
    }

    /// <remarks>
    /// A dormant player receives no data and does not think (`SharedThink` from `OnPreDataChanged`,
    /// `tf_player_shared.cpp:1425-1430`), so a switch that came due while he was away completes on his return — on the
    /// client's own copy of the time, since the server completed it meanwhile and sends zero on that first packet back.
    /// </remarks>
    [Test]
    public void At_ADelayedSwitchDueWhileDormant_CompletesOnHisReturn()
    {
        Client client = new(
            tick => When(
                tick is < 115 or > 125,
                Switching(tick, tick < 115 ? 41 : 40) with { HolsterAnimTime = tick is >= 110 and < 115 ? 1.2f : 0f }),
            weaponCrits: PrimaryIs40);

        client.At(125).ShouldBeEmpty();
        client.At(126).ShouldHaveSingleItem().Weapon.ShouldBe(40);
    }

    /// <summary>A rage-buffed player holding a weapon, with a switch to 40 due at curtime 1.2 — tick 120 — known from 110.</summary>
    private static ScenePlayer Switching(int tick, int weapon) =>
        Player(3, With(PlayerConditions.CritBoostedRageBuff), weapon: weapon) with { HolsterAnimTime = tick >= 110 ? 1.2f : 0f, SwitchTo = 40 };

    private static bool FlamethrowerCrits(ScenePlayer player) =>
        player.Conditions.Has(PlayerConditions.CritBoostedRageBuff) && player.WeaponClass == "CTFFlameThrower";

    /// <remarks>
    /// The early return is for a player not on the local player's team (`GetTeamNumber() != GetLocalPlayerTeam()`,
    /// `tf_player_shared.cpp:7562`, `cdll_util.cpp:167-175`), not `IsEnemyPlayer`: on a SourceTV recording the local player
    /// is a spectator, so a kritzed player blinking out of cloak arrives with no effect; to a teammate recording he has one.
    /// </remarks>
    /// <param name="localEntity">The local player, a teammate on BLU, or null for SourceTV.</param>
    /// <param name="effects">The effects shown.</param>
    [TestCase(null, 0)]
    [TestCase(1, 1)]
    public void At_ABlinkingPlayer_ArrivesWithNoEffectUnlessOnTheLocalTeam(int? localEntity, int effects) =>
        new Client(_ => [Player(1, default), Player(3, With(11, PlayerConditions.StealthedBlink))], localEntity).At(100).Count.ShouldBe(effects);

    /// <remarks>
    /// A local player whose team the recording never sent is on `m_iTeamNum`'s default, 0 (`GetLocalPlayerTeam`,
    /// `cdll_util.cpp:167-175`), so a blinking player with no team sent either is on his team and keeps his effect. A
    /// blinking BLU player is the control: not on team 0, he arrives with none.
    /// </remarks>
    [TestCase(null, 1)]
    [TestCase(Blue, 0)]
    public void At_ABlinkingPlayerBesideALocalPlayerWithNoTeamSent_IsOnTeamZero(int? blinkerTeam, int effects) =>
        new Client(
                _ => [Player(1, default) with { Team = null }, Player(3, With(11, PlayerConditions.StealthedBlink)) with { Team = blinkerTeam }],
                1)
            .At(100).Count.ShouldBe(effects);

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
        ScenePlayer blinker = Player(3, With(11, PlayerConditions.StealthedBlink)) with { Team = null };

        new Client(
                tick =>
                {
                    if (tick >= 100)
                    {
                        return [blinker];
                    }

                    return recorderSeenBlu ? [Player(1, default)] : [];
                },
                1)
            .At(100).Count.ShouldBe(effects);
    }

    /// <remarks>
    /// `InvisibilityThink`'s safety net (`tf_player_shared.cpp:7979-7988`): the client removes TF_COND_STEALTHED from a player
    /// not a spy, after the data as well as in the think (:1497), and `OnRemoveStealthed` forces a refresh (:7073) that
    /// makes the effect the stealth hid. The server keeps sending the same word, which the client then takes no more, so no
    /// later packet diffs a cloak back on and the effect made at 100 is the one still drawn at 110. A spy keeps his cloak and
    /// shows none, and so does one whose class is not yet known.
    /// </remarks>
    /// <param name="playerClass">The player's class, or null when not yet known.</param>
    /// <param name="made">The tick of the effect shown, or null for none.</param>
    [TestCase(5, 100)]
    [TestCase(8, null)]
    [TestCase(null, null)]
    public void At_AStealthedPlayerNotASpy_IsUncloakedByTheClientOnce(int? playerClass, int? made) =>
        new Client(tick => tick < 100 ? [] : [Player(3, With(11, PlayerConditions.Stealthed)) with { PlayerClass = playerClass }])
            .At(110).Select(static run => (int?)run.Made).ShouldBe(made is null ? [] : [made]);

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
        Client client = new(tick => tick < 100 ? [] : [Player(3, Kritzed)]) { Deleted = new() { [130] = 40 } };

        client.At(129).ShouldBe([new CritBoostRun(3, 40, Blue, 100)], "control");
        client.At(195).ShouldBe([new CritBoostRun(3, 40, Blue, 100, Released: 130)]);
        client.At(196).ShouldBeEmpty();
        client.LoopsAt(196).ShouldBe([new CritPowerLoop(3, 100)]);
    }

    /// <remarks>
    /// **(a) An update that displays restarts it** (`tf_player_shared.cpp:7595-7598`): holding a new weapon, `OnThink` finds
    /// the owner (null) is not the active weapon and updates on the first packet that thinks with it held, 131 — the think
    /// runs before the data of 130 lands — and `StartEmission` emits again on the deleted weapon's last points. Under
    /// TF_COND_CRITBOOSTED the think does so every packet, so the effect never finishes.
    /// </remarks>
    [Test]
    public void At_AKritzedPlayerHoldingANewWeapon_RestartsTheReleasedEffectOnTheNextThink() =>
        Replaced(static _ => Kritzed).At(400).ShouldBe([new CritBoostRun(3, 40, Blue, 100, Released: 130, Rearmed: 131)]);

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
        Client client = Replaced(tick => tick < drink ? With(33) : With(33, PlayerConditions.EnergyBuff));

        CritBoostRun run = client.At(260).ShouldHaveSingleItem();
        (run.Weapon, run.Made).ShouldBe((weapon, made));
        client.LoopsAt(260).ShouldBe([new CritPowerLoop(3, 100)]);
    }

    /// <remarks>
    /// **(b) A display ending on a restarted effect only stops it** (`tf_player_shared.cpp:7533-7536`): its owner is null, so
    /// it fades for a second from the boost's end on its points rather than vanishing, and the reference and the loop are
    /// cleared.
    /// </remarks>
    [Test]
    public void At_ARestartedEffectWhoseBoostEnds_FadesFromThatTick()
    {
        Client client = Replaced(static tick => tick < 150 ? Kritzed : default);

        client.At(215).ShouldBe([new CritBoostRun(3, 40, Blue, 100, Released: 130, Rearmed: 131, Stop: 150)]);
        client.LoopsAt(215).ShouldBeEmpty();
        client.At(216).ShouldBeEmpty();
    }

    /// <summary>Player 3 from tick 100, on weapon 40 until it is deleted at 130 and on 41 from then.</summary>
    private static Client Replaced(Func<int, PlayerConditions> conditions) =>
        new(tick => When(tick >= 100, Player(3, conditions(tick), weapon: tick < 130 ? 40 : 41))) { Deleted = new() { [130] = 40 } };

    /// <remarks>
    /// A deletion and a destroy on the same tick — the weapon replaced and the boost gone in one packet — still release the
    /// effect to fade: the update finds its owner null and only stops its emission (`tf_player_shared.cpp:7533-7536`).
    /// </remarks>
    [Test]
    public void At_AWeaponDeletedOnTheTickTheBoostEnds_StillReleasesItToFade() =>
        Replaced(static tick => tick < 130 ? Kritzed : default).At(135)
            .ShouldBe([new CritBoostRun(3, 40, Blue, 100, Released: 130, Stop: 130)]);

    /// <remarks>
    /// The first condition word as decoded carries the condition list's TF_COND_CRITBOOSTED (B902), which `AddCond` never
    /// writes into `m_nPlayerCond` (`tf_player_shared.cpp:1135-1139`): the list gaining it at 110 is not a new `m_nPlayerCond`,
    /// so the cloak the client cleared at 100 stays cleared and the effect made then is kept, not destroyed and remade.
    /// </remarks>
    [Test]
    public void At_TheConditionListChangingUnderAClearedCloak_KeepsTheEffectFromTheFirst() =>
        new Client(tick => When(
                tick >= 100, Player(3, tick < 110 ? With(33, PlayerConditions.Stealthed) : With(33, 11, PlayerConditions.Stealthed))))
            .At(120).ShouldHaveSingleItem().Made.ShouldBe(100);

    /// <remarks>
    /// The cloak at 140 ends the gone effect, an update with nothing to display (`tf_player_shared.cpp:7524-7539`), and the
    /// client's uncloak of a player not a spy (:7979-7988, :7073) makes a new one on the weapon held, 41 (:7572-7584), where
    /// the effect left on deleted weapon 40 only faded.
    /// </remarks>
    [Test]
    public void At_AGoneEffectEndedByACloak_IsMadeAgainByTheUncloakOnTheWeaponHeld()
    {
        Client client = Replaced(static tick => tick == 140 ? With(11, PlayerConditions.Stealthed) : Kritzed);

        client.At(135).ShouldHaveSingleItem("control: released").Released.ShouldBe(130);
        client.At(140).ShouldBe(
            [new CritBoostRun(3, 40, Blue, 100, Released: 130, Rearmed: 131, Stop: 140), new CritBoostRun(3, 41, Blue, 140)], ignoreOrder: true);
    }

    /// <remarks>
    /// `OnThink` updates a gone effect once a weapon is held, its owner reading null (`tf_condition.cpp:384-389`), and an
    /// update with nothing to display destroys it (`tf_player_shared.cpp:7524-7539`): weapon 41 cannot be boosted, so the
    /// effect is gone for good at 131, and the rage buff added at 145 makes a new one on weapon 42, where a gone effect
    /// kept would only restart emission (:7595-7598).
    /// </remarks>
    [Test]
    public void At_AGoneEffectUpdatedOnAWeaponThatCannotBeBoosted_IsDestroyedAndMadeAgainByTheNextEvent() =>
        new Client(
            tick => When(
                tick >= 100,
                Player(3, tick < 145 ? Kritzed : With(11, PlayerConditions.CritBoostedRageBuff), weapon: tick switch { < 130 => 40, < 140 => 41, _ => 42 })),
            canBeCritBoosted: static player => player.ActiveWeapon != 41)
        {
            Deleted = new() { [130] = 40 },
        }
            .At(150).Where(run => run.Stop is null).ShouldHaveSingleItem().Weapon.ShouldBe(42);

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
    public void At_APlayerReturningFromDormancy_KeepsHisEffectUnlessHeIsANewOne(int serialAfter, int weaponAfter, int weapon, int made)
    {
        Client client = new(tick => tick switch
        {
            < 100 => [],
            <= 150 => [Player(3, Kritzed, weapon: 40)],
            <= 160 => [],
            _ => [Player(3, Kritzed, weapon: weaponAfter) with { SerialNumber = serialAfter }],
        });

        client.At(155).ShouldBe([new CritBoostRun(3, 40, Blue, 100)], "kept through dormancy");
        client.At(170).ShouldBe([new CritBoostRun(3, weapon, Blue, made)]);
    }

    /// <summary>
    /// The host's own packets reach it, and a copy of the host carries it. The recorder's, whose glow needs no weapon
    /// (`tf_player_shared.cpp:7555-7557`), boosted by the condition list as `AddCond` sends it (B902).
    /// </summary>
    [Test]
    public void CritBoostsInto_ADemosPlayerBoostedAndNotAgain_IsTheHostsAndItsCheckpoints()
    {
        List<CritBoostRun> boosted =[new(1, CritBoostGlow.ViewModelEntity, Red, 110, OnViewModel: true)];
        ReadOnlyMemory<byte> file = SyntheticPlayer.DemoOfConditionListOverTicks(
            0.015f, playerSlot: 0, (100, 0, 0), (110, 0, 1 << PlayerConditions.CritBoosted), (120, 0, 0), (130, 0, 0));
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(0f, 0f, 66f),
            _ => new ClientEntityList(_ => false));

        Reach(host, 115);
        Glows(host).ShouldBe(boosted);

        using DemoHost copy = host.Checkpoint();
        Reach(host, 125);
        Glows(host).ShouldBeEmpty();
        Glows(copy).ShouldBe(boosted, "the copy stands where it was made");
        Reach(copy, 125);
        Glows(copy).ShouldBeEmpty();
    }

    private static void Reach(DemoHost host, int tick)
    {
        for (int frame = 0; frame < 1000 && host.PlaybackTick < tick; frame++)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        host.PlaybackTick.ShouldBe(tick);
    }

    private static List<CritBoostRun> Glows(DemoHost host)
    {
        List<CritBoostRun> glows = [];
        host.CritBoostsInto(glows, new List<CritPowerLoop>());
        return glows;
    }

    /// <summary>
    /// A client played a tick at a time: each tick's players are its packet, one missing from it receives none and is dormant,
    /// and curtime is the tick in hundredths of a second.
    /// </summary>
    private sealed class Client
    {
        /// <summary>SourceTV's own player, a spectator, where no local player is named.</summary>
        private const int SourceTv = 33;

        private readonly Func<int, IReadOnlyList<ScenePlayer>> _players;
        private readonly ClientEntityList _list;
        private readonly Dictionary<int, ScenePlayer> _received = [];
        private int _tick = -1;

        public Client(
            Func<int, IReadOnlyList<ScenePlayer>> players,
            int? local = null,
            Func<ScenePlayer, bool>? canBeCritBoosted = null,
            Func<ScenePlayer, bool>? weaponCrits = null)
        {
            _players = players;
            _list = new ClientEntityList(_ => true)
            {
                CritRules = new CritWeaponRules(weaponCrits, canBeCritBoosted),
                LocalPlayer = local ?? SourceTv,
            };

            if (local is null)
            {
                Make(SourceTv).Team = 1;
            }

            foreach (int weapon in (ReadOnlySpan<int>)[40, 41, 42])
            {
                _list.Create(weapon).IsTfWeapon = true;
            }
        }

        /// <summary>The entity deleted on a tick, before its players' data.</summary>
        public Dictionary<int, int> Deleted { get; init; } = [];

        public List<CritBoostRun> At(int tick)
        {
            Play(tick);
            List<CritBoostRun> glows = [];
            _list.CritBoosts.Into(tick, glows);

            foreach (ClientEntity entity in _list.All)
            {
                entity.CritGlow?.Into(tick, glows);
            }

            return glows;
        }

        public List<CritPowerLoop> LoopsAt(int tick)
        {
            Play(tick);
            List<CritPowerLoop> loops = [];

            foreach (ClientEntity entity in _list.All)
            {
                entity.CritGlow?.LoopInto(entity.Index, loops);
            }

            return loops;
        }

        public IReadOnlyList<ChargeCritEdge> ChargesAt(int tick)
        {
            Play(tick);
            return _list.CritBoosts.ChargeCrits;
        }

        private ClientEntity Make(int index)
        {
            ClientEntity entity = _list.Create(index);
            entity.IsPlayer = true;
            return entity;
        }

        private void Play(int tick)
        {
            while (_tick < tick)
            {
                Frame(++_tick);
            }
        }

        private void Frame(int tick)
        {
            float curtime = tick / 100f;
            _list.FrameTick = tick;

            if (Deleted.TryGetValue(tick, out int gone))
            {
                _list.Remove(gone);
            }

            foreach (ScenePlayer player in _players(tick))
            {
                bool created = _list.Get(player.EntityIndex) is null ||
                    (_received.TryGetValue(player.EntityIndex, out ScenePlayer old) && old.SerialNumber != player.SerialNumber);
                ClientEntity entity = created ? Make(player.EntityIndex) : _list.Get(player.EntityIndex)!;
                ClientEntityList.PreDataUpdate(entity, created, curtime);
                entity.Team = player.Team ?? 0;
                entity.PlayerClass = player.PlayerClass ?? 0;
                entity.Conditions = player.Conditions;
                entity.HolsterAnimTime = player.HolsterAnimTime ?? 0f;
                (entity.Origin[0], entity.Origin[1], entity.Origin[2]) = (player.X, player.Y, player.Z);
                _received[player.EntityIndex] = player;
            }

            _list.ProcessOnDataChangedEvents(curtime, entity => _received[entity.Index]);
        }
    }
}
