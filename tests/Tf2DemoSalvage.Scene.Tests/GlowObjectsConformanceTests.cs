using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>Whom the client outlines, and in what color: `CGlowObjectManager`'s makers (B1228).</summary>
public sealed class GlowObjectsConformanceTests
{
    private const int Red = 2, Blue = 3, Serial = 1;

    private static readonly Vector3 RedGlow = new(0.74f, 0.23f, 0.23f), BlueGlow = new(0.49f, 0.66f, 0.77f), Gray = new(0.76f);

    /// <summary>`clientmode_shared.cpp:804-814`, `glow_outline_effect.cpp:69`, `clientmode_tf.cpp:1625`: off in a demo until asked for.</summary>
    [TestCase(null, null, ObserverModes.InEye, false)]
    [TestCase("1", null, ObserverModes.InEye, true)]
    [TestCase("1", "0", ObserverModes.InEye, false)]
    [TestCase("1", null, ObserverModes.FreezeCam, false)]
    public void Shown_InADemo_IsTheWatchersToAskFor(string? demo, string? enable, int mode, bool shown)
    {
        List<(string, string)> set = [];

        if (demo is not null)
        {
            set.Add((GlowObjects.DemoConVar, demo));
        }

        if (enable is not null)
        {
            set.Add((GlowObjects.EnableConVar, enable));
        }

        GlowObjects.Shown(Watching() with { ConVars = TestConVars.Of([.. set]), ObserverMode = mode }).ShouldBe(shown);
    }

    /// <summary>`c_tf_player.cpp:11440-11475`: a carrier's by his health in CTF while the watcher lives, a foe's disguise to a recorder, else his team's.</summary>
    [TestCase(130, 200, true, 1, 0.33f, 0.75f, 0.23f)]
    [TestCase(100, 200, true, 1, 0.75f, 0.72f, 0.23f)]
    [TestCase(60, 200, true, 1, 0.75f, 0.23f, 0.23f)]
    [TestCase(130, 200, false, 1, 0.49f, 0.66f, 0.77f)]
    [TestCase(130, 200, true, 2, 0.49f, 0.66f, 0.77f)]
    public void OfPlayer_ACarrier_IsByHisHealthInCtfAlone(int health, int most, bool alive, int gameType, float red, float green, float blue)
    {
        ScenePlayer carrier = new(3, 0f, 0f, 0f, Blue, health, 3) { EntityHealth = health, MaxHealth = most, HasTheFlag = true };

        GlowObjects.OfPlayer(Watching() with { Alive = alive, Rules = new SceneGameRules { GameType = gameType } }, carrier).ShouldBe(new Vector3(red, green, blue));
    }

    [TestCase(false, Red, true)]
    [TestCase(false, Blue, false)]
    [TestCase(true, 1, false)]
    public void OfPlayer_ASpyInDisguise_IsWhomARecorderOfTheOtherTeamTakesHimFor(bool sourceTv, int team, bool fooled)
    {
        ScenePlayer spy = new(3, 0f, 0f, 0f, Blue, 125, 8) { DisguiseTeam = Red, Conditions = default(PlayerConditions).With(PlayerConditions.Disguised, true) };

        GlowObjects.OfPlayer(Watching() with { IsHltv = sourceTv, Team = team }, spy).ShouldBe(fooled ? RedGlow : BlueGlow);
    }

    /// <summary>`c_team_train_watcher.cpp:77-92`, `c_tf_glow.cpp:54-82`, `c_basecombatcharacter.cpp:135-153`.</summary>
    [Test]
    public void Into_WhatTheServerSaysGlows_IsTheThingItPointsAt()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 10, 1, "CTeamTrainWatcher", Team(Blue), Int("DT_TeamTrainWatcher", "m_hGlowEnt", Handle(11)));
        Put(table, 11, 2, "CDynamicProp");
        Put(table, 12, 3, "CTFGlow", Int("DT_TFGlow", "m_hTarget", Handle(13)), Int("DT_TFGlow", "m_glowColor", unchecked((int)0xFF8000CC)));
        Put(table, 13, 2, "CDynamicProp");
        Put(table, 14, 3, "CTFGlow", Int("DT_TFGlow", "m_hTarget", Handle(13)), Int("DT_TFGlow", "m_bDisabled", 1));
        Put(table, 15, 4, "CObjectSentrygun", Team(Red), Int("DT_BaseCombatCharacter", "m_bGlowEnabled", 1));
        Put(table, 16, 5, "CHeadlessHatman", Team(Red), Int("DT_BaseCombatCharacter", "m_bGlowEnabled", 1));
        Put(table, 17, 5, "CHeadlessHatman", Team(Red));
        Put(table, 18, 6, "CTFTankBoss", Team(Blue), Int("DT_BaseCombatCharacter", "m_bGlowEnabled", 1));
        Put(table, 19, 3, "CTFGlow", Int("DT_TFGlow", "m_hTarget", Handle(17)), Int("DT_TFGlow", "m_iMode", 3));
        Put(table, 20, 7, "CObjectSapper", Team(Blue), Int("DT_BaseCombatCharacter", "m_bGlowEnabled", 1));

        Of(Watching(), table).ShouldBe(
        [
            new GlowObject(11, BlueGlow), new GlowObject(13, new Vector3(1f, 128f / 255f, 0f), 204f / 255f), new GlowObject(15, RedGlow), new GlowObject(16, Gray),
            new GlowObject(18, BlueGlow), new GlowObject(20, BlueGlow),
        ]);
    }

    /// <summary>`tf_weapon_grenade_pipebomb.cpp:260-270`: to its thrower alone, past what a color holds.</summary>
    [TestCase(1, Blue, 1, true)]
    [TestCase(1, Red, 1, true)]
    [TestCase(2, Blue, 1, false)]
    [TestCase(1, Blue, 0, false)]
    public void Into_ADefensiveSticky_GlowsForItsThrower(int thrower, int team, int defensive, bool glows)
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, thrower, 1, "CTFPlayer");
        Put(table, 20, 2, "CTFGrenadePipebombProjectile", Team(team), Int("DT_TFProjectile_Pipebomb", "m_bDefensiveBomb", defensive), Int("DT_BaseGrenade", "m_hThrower", Handle(thrower)));

        Vector3 color = team == Red ? new Vector3(150f, 0f, 0f) : new Vector3(0f, 0f, 150f);
        Of(Watching() with { IsHltv = false }, table).ShouldBe(glows ? [new GlowObject(20, color)] : []);
    }

    /// <summary>`CCaptureFlag::ShouldHideGlowEffect` (entity_capture_flag.cpp:537-590); types: 0 capture the flag, 3 invade, 5 robot destruction.</summary>
    [TestCase(0, 0, 1, false, true, TestName = "Into_AFlagAtHome_Glows")]
    [TestCase(0, 1, 1, false, true, TestName = "Into_AStolenFlag_GlowsForASpectator")]
    [TestCase(0, 1, Blue, false, false, TestName = "Into_OurOwnFlagStolen_IsHidden")]
    [TestCase(0, 1, Red, false, true, TestName = "Into_TheirFlagInOurHands_Glows")]
    [TestCase(3, 1, Red, false, false, TestName = "Into_ANeutralFlagInTheirHands_IsHidden")]
    [TestCase(3, 1, 1, false, true, TestName = "Into_ANeutralFlagCarried_GlowsForASpectator")]
    [TestCase(5, 2, 1, false, false, TestName = "Into_ARobotDestructionFlag_IsHidden")]
    [TestCase(0, 0, Red, true, false, TestName = "Into_TheBombAtHome_IsHidden")]
    [TestCase(0, 2, Red, true, true, TestName = "Into_TheBombDropped_Glows")]
    public void Into_AFlag_AsksWhoWatches(int type, int status, int team, bool mannVsMachine, bool glows)
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 30, 1, "CCaptureFlag", Team(Blue), Int("DT_CaptureFlag", "m_nType", type), Int("DT_CaptureFlag", "m_nFlagStatus", status));

        Of(Watching() with { Team = team, Rules = new SceneGameRules { MannVsMachine = mannVsMachine } }, table).ShouldBe(glows ? [new GlowObject(30, BlueGlow)] : []);
    }

    [Test]
    public void Into_AFlagSwitchedOffDisabledOrUndrawn_IsHidden()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 30, 1, "CCaptureFlag", Team(Blue), Int("DT_CaptureFlag", "m_bGlowEnabled", 0));
        Put(table, 31, 1, "CCaptureFlag", Team(Blue), Int("DT_CaptureFlag", "m_bDisabled", 1));
        Put(table, 32, 1, "CCaptureFlag", Team(Blue), Int("DT_BaseEntity", "m_fEffects", 0x20));
        Put(table, 33, 1, "CCaptureFlag", Team(Blue));

        Of(Watching(), table).ShouldBe([new GlowObject(33, BlueGlow)], "the last is the control");
    }

    /// <summary>`OnDataChanged` (entity_capture_flag.cpp:452-476) makes one only at a change, and a flag of no team that nobody took has had none.</summary>
    [Test]
    public void Into_ANeutralFlag_GlowsOnceSomebodyHadIt()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 3, 2, "CTFPlayer");
        Put(table, 30, 1, "CCaptureFlag", Int("DT_CaptureFlag", "m_nType", 3));
        Put(table, 31, 1, "CCaptureFlag", Int("DT_CaptureFlag", "m_nType", 3), Int("DT_CaptureFlag", "m_hPrevOwner", Handle(3)));
        Put(table, 32, 1, "CCaptureFlag", Int("DT_CaptureFlag", "m_nType", 3), Int("DT_CaptureFlag", "m_nFlagStatus", 2));

        Of(Watching(), table).ShouldBe([new GlowObject(31, Gray), new GlowObject(32, Gray)]);
    }

    /// <summary>`:544-562`: Mannpower's always; player destruction's while its last carrier leads his team.</summary>
    [TestCase(true, 0, 9, true)]
    [TestCase(false, 6, 3, true)]
    [TestCase(false, 6, 9, false)]
    public void Into_AFlagOfItsOwnRules_FollowsThem(bool mannpower, int type, int leader, bool glows)
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 3, 2, "CTFPlayer");
        Put(table, 30, 1, "CCaptureFlag", Team(Blue), Int("DT_CaptureFlag", "m_nType", type), Int("DT_CaptureFlag", "m_bDisabled", 1), Int("DT_CaptureFlag", "m_hPrevOwner", Handle(3)));

        Of(Watching() with
        {
            Rules = new SceneGameRules { PowerupMode = mannpower },
            RobotDestruction = new SceneRobotDestruction(false, 300, 0, 0, 0, 0, 0f, 0f, 45f, string.Empty, 0f, []) { TeamLeaders = (0, leader) },
        }, table).ShouldBe(glows ? [new GlowObject(30, BlueGlow)] : []);
    }

    /// <summary>`ShouldDraw` (glow_outline_effect.h:127): nothing dormant; and one entity once, the spectator's HUD's word first.</summary>
    [Test]
    public void Into_TheDormantAndTheTwiceNamed_AreLeftOut()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 3, 1, "CTFPlayer", Int("DT_BaseCombatCharacter", "m_bGlowEnabled", 1));
        List<GlowObject> into = [];

        GlowObjects.Into(Watching(), table, static index => index == 4, [new GlowObject(3, Gray), new GlowObject(4, Gray)], into);

        into.ShouldBe([new GlowObject(3, Gray)]);
        Of(Watching(), table).ShouldBe([new GlowObject(3, BlueGlow)], "with no spectator's HUD, by its own switch");
    }

    private static List<GlowObject> Of(HudState state, EntityStateTable table)
    {
        List<GlowObject> into = [];
        GlowObjects.Into(state, table, static _ => false, [], into);
        return [.. into.OrderBy(static glow => glow.Entity)];
    }

    private static HudState Watching() =>
        new(true, true, 0, 0, false, Team: 1, ObserverMode: ObserverModes.Roaming, LocalIndex: 1, IsHltv: true,
            Players: [new(3, 0f, 0f, 0f, Blue, 100, 3) { EntityHealth = 100, MaxHealth = 200 }]);

    private static int Handle(int index) => index | (Serial << EntityState.EdictBitCount);

    private static DecodedProperty Team(int team) => Int("DT_BaseEntity", "m_iTeamNum", team);

    private static DecodedProperty Int(string table, string name, int value) =>
        new(0, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));

    private static void Put(EntityStateTable table, int index, int classId, string className, params DecodedProperty[] properties)
    {
        table.SetClassName(classId, className);
        table.Apply(new DecodedEntity(index, classId, Serial, EntityUpdateType.Enter, properties));
    }
}
