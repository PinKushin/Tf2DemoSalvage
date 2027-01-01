using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What TF2's client makes by itself, no server naming it: a call for a medic (B1307), a spy's smoke, a dive, a dispenser's beams, the words over
/// one who is hit (B1308); through the packets, the events and the data-change queue.
/// </summary>
/// <remarks>
/// <code>
/// c_tf_player.cpp:4550, :8138   m_bSaveMeParity turned over → speech_mediccall at the head, point 1 his health's share; his own team alone, unless he is
///                               dressed as the other and not cloaked; none in a match's summary
/// :6000, tf_player_shared.cpp:7253   dead, a disguised enemy cloaked, or undressed → gone at once
/// c_tf_player.cpp:5826          cig_smoke: a spy alive, uncloaked, dry, not the recorder, not one dressed as another class to his enemies, no robot
/// :4612-4638                    eyes under within 0.5 s of touching water → water_playerdive;  up again → water_playeremerge, not by a respawn
/// c_obj_dispenser.cpp:120-245   a beam for each target, dispenser_heal_red or _blue at heal_origin; Building_Dispenser.Heal begun again with each
/// c_tf_player.cpp:10854-10973   player_hurt: g_BonusEffects by bonuseffect, or minicrit, or crit
/// tf_hud_account.cpp:320-396    player_healonhit: healthgained_*, healthlost_* over anyone but the local player
/// </code>
/// </remarks>
public sealed class ClientOwnEffectsConformanceTests
{
    private const int Watcher = 1, Mate = 2, Other = 3, Machine = 40, Gun = 41;
    private const int Red = 2, Blue = 3;
    private const int Soldier = 3, Medic = 5, Spy = 8;
    private const int AbsOriginFollow = 1, Point = 3, PointFollow = 4;
    private const int Head = 7, Lips = 8, HealOrigin = 9;

    [Test]
    public void Call_ATeammates_IsOverHisHeadWithHisHealthsShare()
    {
        Client client = new();
        client.Player(100, Mate, Blue, health: 50);
        client.Made.ShouldBeEmpty("the control: he has not called");

        client.Player(110, Mate, Blue, health: 50, called: true);

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        (made.System, made.Entity, made.DamageType, made.Attachment, made.Tick, made.ControlPoint1, made.WhoeverWatches)
            .ShouldBe(("speech_mediccall", Mate, PointFollow, Head, 110, (0.25f, 0.25f, 0.25f), true));
        client.Stops.ShouldBe([null]);
    }

    /// <summary>Each call turns the parity over, and stops the bubble before.</summary>
    [Test]
    public void Call_Again_ReplacesTheBubble()
    {
        Client client = new();
        client.Player(100, Mate, Blue);
        client.Player(110, Mate, Blue, called: true);
        client.Player(120, Mate, Blue);

        client.Made.Select(static made => made.Tick).ShouldBe([110, 120]);
        client.Stops.ShouldBe([120, null]);
    }

    /// <summary>Whom a call is shown to.</summary>
    [TestCase(Red, 0, false, 0, TestName = "Call_AnEnemys_IsNotShown")]
    [TestCase(Red, Blue, false, 1, TestName = "Call_AnEnemySpyDressedAsOurs_IsShown")]
    [TestCase(Red, Blue, true, 0, TestName = "Call_AnEnemySpyDressedAsOursAndCloaked_IsNotShown")]
    [TestCase(Blue, Red, false, 1, TestName = "Call_OurSpyDressedAsTheirs_IsShown")]
    public void Call_ByWhomHeIsDressedAs_IsShownOrNot(int team, int dressedAs, bool cloaked, int shown)
    {
        Client client = new();
        List<int> conditions = [];

        if (dressedAs != 0)
        {
            conditions.Add(PlayerConditions.Disguised);
        }

        if (cloaked)
        {
            conditions.Add(PlayerConditions.Stealthed);
        }

        client.Player(100, Other, team, Spy, conditions, disguiseTeam: dressedAs, disguiseClass: Soldier);
        client.Player(110, Other, team, Spy, conditions, disguiseTeam: dressedAs, disguiseClass: Soldier, called: true);

        client.Made.Count(static made => made.System == "speech_mediccall").ShouldBe(shown);
    }

    /// <summary>The recorder's own is made, and is not for a view from his eyes.</summary>
    [Test]
    public void Call_TheRecordersOwn_IsNotForHisEyes()
    {
        Client client = new();
        client.Player(110, Watcher, Blue, called: true);

        client.Made.ShouldHaveSingleItem().WhoeverWatches.ShouldBeFalse();
    }

    /// <summary>A match's summary has none (`:8144`), and with no player of the client's own a call is everybody's (`pLocalPlayer &amp;&amp;`, `:8157`).</summary>
    [TestCase(true, Mate, Blue, 0)]
    [TestCase(false, Mate, Blue, 1)]
    [TestCase(false, Other, Red, 1)]
    public void Call_InASummaryOrWithNobodyWatching_IsAsTheEngineAsks(bool summary, int player, int team, int shown)
    {
        Client client = new();
        client.List.GameRules = client.List.GameRules with { ShowMatchSummary = summary };
        client.List.LocalPlayer = summary ? Watcher : 0;

        // The parity is over already in his first packet, against a client's that starts at 0.
        client.Player(110, player, team, called: true);

        client.Made.Count.ShouldBe(shown);
    }

    /// <summary>
    /// A call while the recorder is a living Medic is a sign for five seconds (`:8184-8193`, B1342): for the bubbles he is shown alone, and not his own.
    /// </summary>
    [TestCase(Medic, false, Mate, Blue, 1)]
    [TestCase(Soldier, false, Mate, Blue, 0, Description = "no Medic")]
    [TestCase(Medic, true, Mate, Blue, 0, Description = "a dead one")]
    [TestCase(Medic, false, Other, Red, 0, Description = "an enemy's call")]
    [TestCase(Medic, false, Watcher, Blue, 0, Description = "his own")]
    public void Call_BeforeALivingMedic_IsASign(int recorder, bool dead, int caller, int team, int signs)
    {
        Client client = new();
        client.Player(100, Watcher, Blue, recorder, dead: dead);
        client.Player(110, caller, team, caller == Watcher ? recorder : Soldier, called: true, dead: dead && caller == Watcher);

        client.List.MedicCallers.ShouldBe(signs == 0 ? [] : [new MedicCaller(caller, (110 * 0.015f) + 5f)]);
    }

    /// <summary>
    /// `UpdateMedicAutoCallers` (tf_weapon_medigun.cpp:2487-2563, B1372): who is at 75 percent or under calls by himself to the Medic who has his
    /// medigun, heard and with a sign of its own, once until he is well again; an enemy, a dead one, whom he heals and one 1000 units off do not,
    /// nor anyone where the watcher turned it off or the recorder is no Medic.
    /// </summary>
    [TestCase("hurt", 150, 1)]
    [TestCase("hurt", 152, 0)]
    [TestCase("hurt, at 90", 152, 1)]
    [TestCase("an enemy", 100, 0)]
    [TestCase("a spy of theirs dressed as ours", 100, 1)]
    [TestCase("dead", 100, 0)]
    [TestCase("healed", 100, 0)]
    [TestCase("far", 100, 0)]
    [TestCase("turned off", 100, 0)]
    [TestCase("a Soldier's", 100, 0)]
    public void UpdateAutoCallers_ByWhoIsHurt_CallsForHim(string what, int health, int signs)
    {
        System.ArgumentNullException.ThrowIfNull(what);
        Client client = new(name => (name, what) switch
        {
            ("hud_medicautocallers", "turned off") => "0",
            ("hud_medicautocallersthreshold", "hurt, at 90") => "90",
            _ => null,
        });
        client.Player(90, Watcher, Blue, what == "a Soldier's" ? Soldier : Medic);
        bool spy = what.StartsWith("a spy", System.StringComparison.Ordinal);
        Hurt(100, health);
        client.Medigun(100, what == "healed" ? Mate : null);

        client.List.MedicCallers.ShouldBe(signs == 0 ? [] : [new MedicCaller(Mate, (100 * 0.015f) + 5f, Auto: true)]);
        client.Made.Count(static made => made.System == "speech_mediccall_auto").ShouldBe(signs);
        client.List.OwnSounds.Count(static own => own is { Weapon: Mate, Script: "Medic.AutoCallerAnnounce", FromWeapon: true }).ShouldBe(signs);

        // Once, till he has been well; and the check is every quarter of a second.
        client.Medigun(120, null);
        Hurt(140, 200);
        client.Medigun(141, null);
        Hurt(150, health);
        client.Medigun(151, null);
        client.Made.Count(static made => made.System == "speech_mediccall_auto").ShouldBe(what == "healed" ? 1 : signs, "within the quarter second");
        client.Medigun(170, null);
        client.Made.Count(static made => made.System == "speech_mediccall_auto").ShouldBe(what == "healed" ? 2 : 2 * signs);

        void Hurt(int tick, int left) => client.Player(
            tick, Mate, what == "an enemy" || spy ? Red : Blue, spy ? Spy : Soldier, spy ? [PlayerConditions.Disguised] : null, left,
            disguiseTeam: spy ? Blue : 0, disguiseClass: spy ? Soldier : 0, dead: what == "dead", x: what == "far" ? 1006f : 5f);
    }

    /// <summary>`CTFMedicCallerPanel::OnTick` (tf_hud_mediccallers.cpp:260-292): what takes a sign off, and what leaves it.</summary>
    [TestCase("nothing", 1)]
    [TestCase("he dies", 0)]
    [TestCase("the Medic dies", 0)]
    [TestCase("the Medic heals him", 0)]
    [TestCase("the Medic heals another", 1)]
    [TestCase("four seconds", 1)]
    [TestCase("six seconds", 0)]
    public void Think_ASign_StandsUntilItIsAnswered(string what, int signs)
    {
        System.ArgumentNullException.ThrowIfNull(what);
        Client client = new();
        client.Player(90, Watcher, Blue, Medic);
        client.Player(95, Other, Blue);
        client.Player(100, Mate, Blue, called: true);
        IReadOnlyList<MedicCaller> before = client.List.MedicCallers;
        before.Count.ShouldBe(1, "the control");

        if (what.StartsWith("the Medic heals", System.StringComparison.Ordinal))
        {
            // The third player stands for the medigun: any entity the handle names.
            ClientEntity gun = client.List.Get(Other)!;
            gun.Weapon = gun.Weapon with { HealingTarget = what.EndsWith("him", System.StringComparison.Ordinal) ? Mate : Other };
            client.List.Get(Watcher)!.ActiveWeapon = Other;
        }

        if (what == "the Medic dies")
        {
            client.Player(110, Watcher, Blue, Medic, dead: true);
        }

        client.Player(what switch { "four seconds" => 366, "six seconds" => 500, _ => 120 }, Mate, Blue, called: true, dead: what == "he dies");

        client.List.MedicCallers.Count.ShouldBe(signs);
        before.Count.ShouldBe(1, "a checkpoint's list is its own");
    }

    /// <summary>`!m_hEntity`: with the caller's entity gone the sign goes, and the next player of his number has none. With no local player it stands (`:271`).</summary>
    [Test]
    public void Think_ASignWhoseCallerIsGone_IsNotTheNextPlayers()
    {
        Client client = new();
        client.Player(90, Watcher, Blue, Medic);
        client.Player(100, Mate, Blue, called: true);
        client.List.LocalPlayer = 0;
        client.Player(110, Mate, Blue, called: true);
        client.List.MedicCallers.Count.ShouldBe(1, "the control");

        client.List.Remove(Mate);

        client.List.MedicCallers.ShouldBeEmpty();
    }

    /// <summary>An enemy Spy dressed as the Medic's team has a sign, until he is undressed.</summary>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Think_ASpysSign_GoesWithHisDisguise(bool dressed, int signs)
    {
        Client client = new();
        client.Player(90, Watcher, Blue, Medic);
        client.Player(100, Other, Red, Spy, [PlayerConditions.Disguised], disguiseTeam: Blue, disguiseClass: Soldier);
        client.Player(110, Other, Red, Spy, [PlayerConditions.Disguised], disguiseTeam: Blue, disguiseClass: Soldier, called: true);
        client.List.MedicCallers.Count.ShouldBe(1, "the control");

        client.Player(120, Other, Red, Spy, dressed ? [PlayerConditions.Disguised] : [], disguiseTeam: dressed ? Blue : 0, disguiseClass: Soldier, called: true);

        client.List.MedicCallers.Count.ShouldBe(signs);
    }

    /// <summary>With no health to divide by, the share is a number still.</summary>
    [Test]
    public void Call_WithNoMostHealthAndNone_IsNotNotANumber()
    {
        Client client = new() { MaxHealth = null };
        client.Player(110, Mate, Blue, health: 0, called: true);

        client.Made.ShouldHaveSingleItem().ControlPoint1.ShouldBe((0f, 0f, 0f));
    }

    /// <summary>A robot spy never smokes (`:5842`); the same spy in any other mode does.</summary>
    [TestCase(true, 0)]
    [TestCase(false, 1)]
    public void Think_ARobotSpy_NeverSmokes(bool robots, int smokes)
    {
        Client client = new();
        client.List.GameRules = client.List.GameRules with { MannVsMachine = robots };

        client.Player(110, Mate, Blue, Spy);

        client.Made.Count.ShouldBe(smokes);
    }

    /// <summary>His death, his cloak as an enemy and his undressing each take the bubble at once.</summary>
    [TestCase("dies")]
    [TestCase("cloaks")]
    [TestCase("undresses")]
    public void Think_ACallerWhoIsGone_LosesHisBubbleAtOnce(string how)
    {
        Client client = new();
        int[] dressed = [PlayerConditions.Disguised];
        client.Player(100, Other, Red, Spy, dressed, disguiseTeam: Blue, disguiseClass: Soldier);
        client.Player(110, Other, Red, Spy, dressed, disguiseTeam: Blue, disguiseClass: Soldier, called: true);
        client.Made.ShouldHaveSingleItem().Removed.ShouldBeFalse("the control");

        client.Player(
            120, Other, Red, Spy,
            how switch { "undresses" => [], "cloaks" => [PlayerConditions.Disguised, PlayerConditions.Stealthed], _ => dressed },
            disguiseTeam: how == "undresses" ? 0 : Blue, disguiseClass: Soldier, called: true, dead: how == "dies");

        client.Made[0].Removed.ShouldBeTrue();
        client.Stops[0].ShouldBe(120);
    }

    /// <summary>`CanLightCigarette`.</summary>
    [TestCase(Blue, Spy, null, 0, true)]
    [TestCase(Blue, Soldier, null, 0, false)]
    [TestCase(Blue, Spy, PlayerConditions.Stealthed, 0, false)]
    [TestCase(Blue, Spy, PlayerConditions.Urine, 0, false)]
    [TestCase(Blue, Spy, PlayerConditions.Disguised, Soldier, true)]
    [TestCase(Red, Spy, PlayerConditions.Disguised, Soldier, false)]
    [TestCase(Red, Spy, PlayerConditions.Disguised, Spy, true)]
    public void Think_ASpy_SmokesUnlessItGivesHimAway(int team, int playerClass, int? condition, int dressedAs, bool smokes)
    {
        Client client = new();

        client.Player(100, Other, team, playerClass, condition is { } has ? [has] : [], disguiseTeam: Blue, disguiseClass: dressedAs);
        client.Player(110, Other, team, playerClass, condition is { } still ? [still] : [], disguiseTeam: Blue, disguiseClass: dressedAs);

        client.Made.Where(static made => made.System != "peejar_drips").Select(static made => (made.System, made.DamageType, made.Attachment, made.Tick))
            .ShouldBe(smokes ? [("cig_smoke", PointFollow, Lips, 100)] : []);
    }

    [Test]
    public void Think_ASmokingSpyWhoCloaksAndIsBack_LightsAnother()
    {
        Client client = new();
        client.Player(100, Mate, Blue, Spy);
        client.Player(110, Mate, Blue, Spy, [PlayerConditions.Stealthed]);
        client.Player(120, Mate, Blue, Spy);

        client.Made.Select(static made => made.Tick).ShouldBe([100, 120]);
        client.Stops.ShouldBe([110, null]);
    }

    /// <summary>Under at once is a dive, whose point 1 is where his middle was; wading in is none.</summary>
    [TestCase(10, 0, 48f)]
    [TestCase(10, 2, 38f)]
    [TestCase(40, 0, null)]
    public void DataChanged_EyesUnderWater_IsADiveWithinHalfASecond(int ticks, int flags, float? middle)
    {
        Client client = new();
        client.Player(100, Mate, Blue);
        client.Player(110, Mate, Blue, water: 1);
        client.Player(110 + ticks, Mate, Blue, water: 3, flags: flags);
        bool dives = middle is not null;

        if (!dives)
        {
            client.Made.ShouldBeEmpty();
            return;
        }

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        (made.System, made.DamageType, made.ControlPoint1).ShouldBe(("water_playerdive", AbsOriginFollow, (5f, 6f, middle!.Value)));
    }

    /// <summary>Up from under water he drips until he is dead; a respawn does not count as coming up.</summary>
    [TestCase(0, 1)]
    [TestCase(1, 0)]
    public void DataChanged_ComingUp_DripsUnlessHeRespawned(int spawns, int drips)
    {
        Client client = new();
        client.Player(100, Mate, Blue, water: 1);
        client.Player(200, Mate, Blue, water: 3);
        client.Made.ShouldBeEmpty("the control: he waded in");

        client.Player(210, Mate, Blue, water: 1, spawn: spawns);

        client.Made.Count.ShouldBe(drips);

        if (drips == 0)
        {
            return;
        }

        (client.Made[0].System, client.Made[0].Points).ShouldSatisfyAllConditions(
            static made => made.System.ShouldBe("water_playeremerge"),
            static made => made.Points.ShouldBe([(1, Mate)]));
        client.Player(220, Mate, Blue, water: 1, dead: true);
        client.Stops.ShouldBe([220]);
    }

    /// <summary>A beam each, on its target 50 up, and one hum begun again with the second.</summary>
    [TestCase(Red, "dispenser_heal_red")]
    [TestCase(Blue, "dispenser_heal_blue")]
    public void Dispenser_WhomItHeals_HasABeamEach(int team, string system)
    {
        Client client = new();
        client.Player(90, Mate, Blue);
        client.Player(90, Other, Blue);

        client.Dispenser(100, team, [Mate]);
        client.Dispenser(110, team, [Mate, Other]);

        client.Made.Select(static made => (made.System, made.Entity, made.DamageType, made.Attachment, made.Tick, made.PointsRaised, made.Points![0]))
            .ShouldBe([(system, Machine, PointFollow, HealOrigin, 100, 50f, (1, Mate)), (system, Machine, PointFollow, HealOrigin, 110, 50f, (1, Other))]);
        SoundPatch hum = client.List.WeaponSounds.Playing.ShouldHaveSingleItem();
        (hum.Weapon, hum.Script, hum.Tick).ShouldBe((Machine, "Building_Dispenser.Heal", 110));

        client.Dispenser(120, team, [Other]);
        client.Stops.ShouldBe([120, null]);
        client.List.WeaponSounds.Playing.Count.ShouldBe(1, "somebody is healed still");

        client.Dispenser(130, team, []);
        client.Stops.ShouldBe([120, 130]);
        client.List.WeaponSounds.Playing.ShouldBeEmpty();
    }

    /// <summary>A payload cart's has no model of its own; Player Destruction's is on its carrier, at his chest.</summary>
    [TestCase("CObjectCartDispenser", 0x04, 0f)]
    [TestCase("CRobotDispenser", 0x04, 0f)]
    [TestCase("CPlayerDestructionDispenser", 0x0c, 50f)]
    public void Dispenser_WithNoModel_BeamsFromItsOrigin(string className, int flags, float raised)
    {
        Client client = new();
        client.Player(90, Mate, Blue);

        client.Dispenser(100, Blue, [Mate], className, flags);

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        (made.DamageType, made.Attachment, made.Raised).ShouldBe((AbsOriginFollow, -1, raised));
    }

    /// <summary>"don't want to show this effect for stealthed spies"; one the client does not have has none either.</summary>
    [Test]
    public void Dispenser_ACloakedSpyOrOneUnseen_HasNoBeam()
    {
        Client client = new();
        client.Player(90, Mate, Blue, Spy, [PlayerConditions.Stealthed]);

        client.Dispenser(100, Blue, [Mate, Other]);

        client.Made.ShouldBeEmpty();
        client.List.WeaponSounds.Playing.ShouldBeEmpty();
    }

    /// <summary>
    /// The proxies ask for the beams whenever the array is carried, changed or not (`:32`, `:43`): one the client had not is found then, and a
    /// packet without it asks for nothing.
    /// </summary>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void Dispenser_TheSameTargetsSentAgain_AreAskedForAgain(bool carried, int beams)
    {
        Client client = new();
        client.Dispenser(100, Blue, [Mate]);
        client.Made.ShouldBeEmpty("the control: the client does not have him");
        client.Player(105, Mate, Blue);

        client.Dispenser(110, Blue, carried ? [Mate] : null);

        client.Made.Count.ShouldBe(beams);
    }

    [Test]
    public void Dispenser_Removed_IsSilent()
    {
        Client client = new();
        client.Player(90, Mate, Blue);
        client.Dispenser(100, Blue, [Mate]);
        client.List.WeaponSounds.Playing.Count.ShouldBe(1, "the control");

        client.List.Remove(Machine);

        client.List.WeaponSounds.Playing.ShouldBeEmpty();
    }

    /// <summary>`g_BonusEffects`, by number and by the fields of older demos: none, 4, leaves it to them, and crit is read last.</summary>
    [TestCase("bonuseffect", 0, "crit_text", "TFPlayer.CritHit")]
    [TestCase("bonuseffect", 1, "minicrit_text", "TFPlayer.CritHitMini")]
    [TestCase("bonuseffect", 2, "doubledonk_text", "TFPlayer.DoubleDonk")]
    [TestCase("bonuseffect", 3, "sploosh_text", null)]
    [TestCase("bonuseffect", 4, null, null)]
    [TestCase("bonuseffect", 5, "dragons_fury_effect", null)]
    [TestCase("bonuseffect", 6, "stomp_text", "TFPlayer.Stomp")]
    [TestCase("bonuseffect", 7, null, null)]
    [TestCase("crit", 1, "crit_text", "TFPlayer.CritHit")]
    [TestCase("minicrit", 1, "minicrit_text", "TFPlayer.CritHitMini")]
    public void Hurt_ByTheRecorder_HasItsWordsAndSoundOfItsKind(string field, int value, string? text, string? sound)
    {
        Client client = new();
        client.Player(90, Other, Red);

        client.Hurt(100, attacker: Watcher, victim: Other, (field, value));

        client.Made.Select(static made => made.System).ShouldBe(text is null ? [] : [text]);
        client.List.OwnSounds.Select(static own => (own.Weapon, own.Script, own.Phase))
            .ShouldBe(sound is null ? [] : [(Watcher, sound, ClientSoundPhase.Network)], "in the attacker's own ears");

        if (text is not null)
        {
            client.Made[0].Entity.ShouldBe(Other);
            client.Made[0].DamageType.ShouldBe(value == 5 ? 0 : PointFollow);
        }
    }

    /// <summary>Another's crit is his alone; one everyone may see is his team's; a double donk both teams', from the victim.</summary>
    [TestCase(0, false, Red, 0)]
    [TestCase(0, true, Red, 0)]
    [TestCase(0, true, Blue, 1)]
    [TestCase(2, false, Red, 1)]
    public void Hurt_ByAnother_ShowsAsItsFilterSays(int effect, bool allSee, int attackersTeam, int shown)
    {
        Client client = new();
        client.Player(90, Mate, attackersTeam);
        client.Player(90, Other, attackersTeam == Red ? Blue : Red);

        client.Hurt(100, attacker: Mate, victim: Other, ("bonuseffect", effect), ("allseecrit", allSee ? 1 : 0));

        client.Made.Count.ShouldBe(shown);
        client.List.OwnSounds.Select(static own => own.Weapon).ShouldBe(shown == 0 ? [] : [Other]);
    }

    /// <summary>`m_flNextMiniCritEffectTime`: half a second between two a whole team sees; none between one's own.</summary>
    [TestCase(Mate, 1)]
    [TestCase(Watcher, 2)]
    public void Hurt_TwiceAtOnce_ShowsOnceUnlessItIsHisOwn(int attacker, int shown)
    {
        Client client = new();
        client.Player(90, Mate, Blue);
        client.Player(90, Other, Red);

        client.Hurt(100, attacker, Other, ("bonuseffect", 0), ("allseecrit", 1));
        client.Hurt(110, attacker, Other, ("bonuseffect", 0), ("allseecrit", 1));
        client.Made.Count.ShouldBe(shown);

        client.Hurt(160, attacker, Other, ("bonuseffect", 0), ("allseecrit", 1));
        client.Made.Count.ShouldBe(shown + 1, "past the half second");
    }

    [TestCase(PlayerConditions.Disguised, 0, 0)]
    [TestCase(PlayerConditions.Disguised, 1, 1)]
    [TestCase(93, 0, 0)]
    public void Hurt_ADisguisedOrResistingVictim_ShowsWhereItMay(int condition, int showDisguised, int shown)
    {
        Client client = new();
        client.Player(90, Other, Red, Spy, [condition], disguiseTeam: Red, disguiseClass: Soldier);
        int before = client.Made.Count;

        client.Hurt(100, Watcher, Other, ("bonuseffect", 0), ("showdisguisedcrit", showDisguised));

        (client.Made.Count - before).ShouldBe(shown);
    }

    /// <summary>The words give way to the damage numbers only for one who says so; the sound does not.</summary>
    [TestCase(null, null, 1)]
    [TestCase("1", "0", 0)]
    [TestCase("0", "0", 1)]
    public void Hurt_WithDamageNumbersInTheWay_KeepsItsSound(string? numbers, string? above, int shown)
    {
        Client client = new(name => name switch { "hud_combattext" => numbers, "hud_combattext_doesnt_block_overhead_text" => above, _ => null });
        client.Player(90, Other, Red);

        client.Hurt(100, Watcher, Other, ("bonuseffect", 0));

        client.Made.Count.ShouldBe(shown);
        client.List.OwnSounds.Count.ShouldBe(1);
    }

    /// <summary>The number's kind by how much, in his own team's color.</summary>
    [TestCase(Other, Red, 99, "healthgained_red")]
    [TestCase(Other, Red, 100, "healthgained_red_large")]
    [TestCase(Other, Red, -1, "healthlost_red")]
    [TestCase(Mate, Blue, 20, "healthgained_blu")]
    [TestCase(Watcher, Blue, 20, null)]
    public void Healed_ByAHit_HasItsNumberUnlessItIsTheRecorder(int player, int team, int amount, string? system)
    {
        Client client = new();

        if (player != Watcher)
        {
            client.Player(90, player, team);
        }

        client.Hear(100, "player_healonhit", ("entindex", player), ("amount", amount));

        client.Made.Select(static made => (made.System, made.DamageType, made.Attachment)).ShouldBe(system is null ? [] : [(system, Point, Head)]);
    }

    /// <summary>A giant's hundred is bigger still and one out of sight has none (`tf_hud_account.cpp:320-374`).</summary>
    [TestCase(false, "healthgained_red_giant")]
    [TestCase(true, null)]
    public void Healed_AGiantInSightOrOut_HasTheGiantsNumberOrNone(bool gone, string? system)
    {
        Client client = new();
        client.Player(90, Other, Red, giant: true);

        if (gone)
        {
            client.Leave(95, Other);
        }

        client.Hear(100, "player_healonhit", ("entindex", Other), ("amount", 100));

        client.Made.Select(static made => made.System).ShouldBe(system is null ? [] : [system]);
    }

    /// <summary>
    /// `achievement_earned` (`clientmode_shared.cpp:1253-1306`): a flourish over his head and its sound, once in ten seconds; neither the
    /// recorder nor the dead have the flourish.
    /// </summary>
    [TestCase(Mate, false, 1, 1)]
    [TestCase(Mate, true, 0, 1)]
    [TestCase(Watcher, false, 0, 1)]
    public void AchievementEarned_ByAPlayer_IsSeenAndHeardOnceInTenSeconds(int player, bool dead, int seen, int heard)
    {
        Client client = new();
        client.Player(90, player, Blue, dead: dead);

        client.Hear(100, "achievement_earned", ("player", player), ("achievement", 1001));
        client.Hear(700, "achievement_earned", ("player", player), ("achievement", 1002));

        client.Made.Select(static made => made.System).ShouldBe(Enumerable.Repeat("achieved", seen));
        client.List.OwnSounds.Select(static own => (own.Weapon, own.Script)).ShouldBe(Enumerable.Repeat<(int, string?)>((player, "Achievement.Earned"), heard));

        client.Hear(800, "achievement_earned", ("player", player), ("achievement", 1003));
        client.List.OwnSounds.Count.ShouldBe(heard + 1, "ten and a half seconds on");
    }

    /// <summary>`building_healed` (`tf_hud_account.cpp:375-384`): the large number of its team, 32 over it, whatever the amount.</summary>
    [TestCase(Red, "healthgained_red_large")]
    [TestCase(Blue, "healthgained_blu_large")]
    public void BuildingHealed_ABuilding_HasTheLargeNumberOverIt(int team, string system)
    {
        Client client = new();
        client.Dispenser(90, team, []);

        client.Hear(100, "building_healed", ("building", Machine), ("amount", 1));

        SceneEffectDispatch made = client.Made.ShouldHaveSingleItem();
        (made.System, made.Attachment, made.Origin).ShouldBe((system, -1, (0f, 0f, 32f)));
    }

    /// <summary>An enemy spy dressed as one of ours heals in our color, not to give him away.</summary>
    [Test]
    public void Healed_AnEnemySpyDressedAsOurs_IsInOurColor()
    {
        Client client = new();
        client.Player(90, Other, Red, Spy, [PlayerConditions.Disguised], disguiseTeam: Blue, disguiseClass: Soldier);

        client.Hear(100, "player_healonhit", ("entindex", Other), ("amount", 20));

        client.Made.ShouldHaveSingleItem().System.ShouldBe("healthgained_blu");
    }

    private sealed class Client
    {
        private const int EdictBits = 11, Serial = 6;

        private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);
        private readonly ClientEntityPackets _packets;
        private readonly EntityStateTable _table = new(EntityBaselines.None);
        private readonly HashSet<int> _made = [];

        /// <summary>A client whose recorder is BLU, with models that have what the effects ask for.</summary>
        public Client(System.Func<string, string?>? conVars = null)
        {
            ModelFacts facts = new([false], StaticProp: false, SequenceLoops: null)
            {
                LookupAttachment = static name => name switch { "head" => Head, "cig_smoke" => Lips, "heal_origin" => HealOrigin, _ => 0 },
                AttachmentCount = HealOrigin,
            };
            List = new ClientEntityList(static _ => true, _ => facts)
            {
                ClassModel = static playerClass => $"class{playerClass}.mdl",
                Install = () => new FixedFacts(new Dictionary<string, ModelFacts>()),
                ClientConVars = conVars,
            };
            ModelPrecache models = new();
            models.Replace([new StringTableEntry(9, "models/buildables/dispenser.mdl", [])]);
            _packets = new ClientEntityPackets(
                List, static _ => false, animating: static _ => true, models: models, protocol: 24, player: static state => state.EntityIndex < Machine,
                tfWeapon: static state => state.EntityIndex == Gun);
            List.LocalPlayer = Watcher;
            Player(50, Watcher, Blue);
        }

        public ClientEntityList List { get; }

        /// <summary>What the player resource says is every player's most health.</summary>
        public int? MaxHealth { get; init; } = 200;

        public IReadOnlyList<SceneEffectDispatch> Made => List.Particles.Created;

        public IReadOnlyList<int?> Stops => List.Particles.CreatedStops;

        public void Player(
            int tick, int player, int team, int playerClass = Soldier, IReadOnlyCollection<int>? conditions = null, int health = 200, bool called = false,
            int disguiseTeam = 0, int disguiseClass = 0, int water = 0, int spawn = 0, bool dead = false, int flags = 0, bool giant = false, float x = 5f)
        {
            int Word(int word) =>
                (conditions ?? []).Where(one => one / 32 == word).Aggregate(0, static (bits, one) => bits | (1 << (one % 32)));

            Send(tick, player, 5,
            [
                Int(0, "DT_BaseEntity", "m_iTeamNum", team),
                Int(1, "DT_TFPlayerClassShared", "m_iClass", playerClass),
                Int(2, "DT_TFPlayerShared", "m_nPlayerCond", Word(0)),
                Int(3, "DT_TFPlayerShared", "m_nPlayerCondEx", Word(1)),
                Int(4, "DT_TFPlayerShared", "m_nPlayerCondEx2", Word(2)),
                Int(5, "DT_TFPlayerShared", "m_nDisguiseTeam", disguiseTeam),
                Int(6, "DT_TFPlayerShared", "m_nDisguiseClass", disguiseClass),
                Int(7, "DT_TFPlayer", "m_nWaterLevel", water),
                Int(8, "DT_TFPlayer", "m_iSpawnCounter", spawn),
                Int(9, "DT_TFPlayer", "m_bSaveMeParity", called ? 1 : 0),
                Int(10, "DT_BasePlayer", "m_iHealth", health),
                Int(11, "DT_BasePlayer", "m_lifeState", dead ? 2 : 0),
                Of(12, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(x, 6f, 7f), SendPropType.Vector),
                Int(13, "DT_BasePlayer", "m_fFlags", flags),
                Int(14, "DT_TFPlayer", "m_bIsMiniBoss", giant ? 1 : 0),
            ]);
        }

        public void Dispenser(int tick, int team, IReadOnlyList<int>? healed, string className = "CObjectDispenser", int flags = 0)
        {
            _table.SetClassName(9, className);
            List<DecodedProperty> properties =
            [
                Int(0, "DT_BaseEntity", "m_iTeamNum", team),
                Int(1, "DT_BaseObject", "m_fObjectFlags", flags),
                Int(3, "DT_BaseEntity", "m_nModelIndex", 9),
            ];

            if (healed is not null)
            {
                properties.Add(Of(2, "DT_ObjectDispenser", "\"healing_array\"",
                    PropertyValue.FromArray([.. healed.Select(static one => PropertyValue.FromInt(one | (Serial << EdictBits)))]), SendPropType.Array));
            }

            Send(tick, Machine, 9, properties);
        }

        /// <summary>The recorder's medigun, and whom it heals.</summary>
        public void Medigun(int tick, int? heals)
        {
            _table.SetClassName(10, "CWeaponMedigun");
            Send(tick, Gun, 10,
            [
                Int(0, "DT_BaseCombatWeapon", "m_hOwner", Watcher | (Serial << EdictBits)),
                Int(1, "DT_WeaponMedigun", "m_hHealingTarget", heals is { } patient ? patient | (Serial << EdictBits) : (1 << (EdictBits + 10)) - 1),
            ]);
        }

        /// <summary>He leaves the recorder's sight.</summary>
        public void Leave(int tick, int player) => Send(tick, player, 5, [], EntityUpdateType.Leave);

        public void Hurt(int tick, int attacker, int victim, params (string Name, int Value)[] fields) =>
            Hear(tick, "player_hurt", [("attacker", 100 + attacker), ("userid", 100 + victim), .. fields]);

        public void Hear(int tick, string name, params (string Name, int Value)[] fields)
        {
            Dictionary<int, PlayerInfo> roster = new[] { Watcher, Mate, Other }.ToDictionary(
                static slot => slot, static slot => new PlayerInfo("p", UserId: 100 + slot, SteamId: "a", EntityIndex: slot, IsBot: false, IsSourceTv: false));

            List.FrameTick = tick;
            List.Hits.Hear(List, new SceneGameEvent(tick, name, fields.ToDictionary(static one => one.Name, static one => (object?)one.Value), roster)
            {
                Read = 0,
                World = new EventWorld(tick * 0.015f, [], SceneGameRules.Unsent, Watcher),
            });
        }

        /// <summary>A packet, its data's change, and the thinks of its frame.</summary>
        private void Send(int tick, int entity, int classId, IReadOnlyList<DecodedProperty> properties, EntityUpdateType? update = null)
        {
            DecodedEntity sent = new(entity, classId, Serial, update ?? (_made.Add(entity) ? EntityUpdateType.Enter : EntityUpdateType.Delta), [.. properties]);

            _table.Apply(sent);
            List.FrameTick = tick;
            _packets.Apply([sent], _table, Clock);
            List.ProcessOnDataChangedEvents(
                tick * 0.015f,
                player => new ScenePlayer(player.Index, 0f, 0f, 0f, player.Team, player.Health, player.PlayerClass) { MaxHealth = MaxHealth });
            List.PerformThinkFunctions(tick * 0.015f, tick: tick);
        }

        private static DecodedProperty Int(int index, string table, string name, int value) =>
            Of(index, table, name, PropertyValue.FromInt(value), SendPropType.Int);

        private static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
            new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
    }
}
