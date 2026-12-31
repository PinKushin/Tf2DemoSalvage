using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;
using Tf2DemoSalvage.SdkReference;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `ClientModeShared::FireGameEvent` (`clientmode_shared.cpp:1010-1456`) and `ClientModeTFNormal::FireGameEvent` (`tf/clientmode_tf.cpp:665-1442`):
/// the lines the client writes by itself (B1313) and what the announcer says to the watcher (B1314).
/// </summary>
/// <remarks>The local player is 1, RED; player 2 "Blue" is BLU (<see cref="TfHudChatConformanceTests"/>). The words are the game's own, English.</remarks>
public sealed class TfHudChatClientModeConformanceTests
{
    private const string BlueName = "10 20 30 255", Yellow = "40 50 60 255";

    private static readonly Dictionary<string, string> Words = new()
    {
        ["game_player_joined_game"] = "%s1 has joined the game",
        ["game_player_left_game"] = "%s1 left the game (%s2)",
        ["game_player_joined_team"] = "%s1 joined team %s2",
        ["game_player_joined_autoteam"] = "%s1 was automatically assigned to team %s2",
        ["game_player_joined_team_party_leader"] = "%s1 joined %s2",
        ["game_server_cvar_changed"] = "Server cvar '%s1' changed to %s2",
        ["TF_MM_Disconnect"] = "Removed from match by system",
        ["TF_RedTeam_Name"] = "RED",
        ["TF_BlueTeam_Name"] = "BLU",
        ["TF_Team_PartyLeader"] = "Team %s",
        ["Achievement_Earned"] = "\u0003%s1\u0001 has earned the achievement \u0005%s2",
        ["TF_SCOUT_FIRST_BLOOD_NAME"] = "First Blood",
        ["Item_Found"] = "\u0003%s1\u0001 has found:: %s2 %s3",
        ["Item_Traded"] = "\u0003%s1\u0001 has traded for:: %s2 %s3",
        ["TFUI_InvTooltip_ItemFound"] = "%s1%s2%s3%s4%s5",
        ["TFUI_InvTooltip_ItemFound_Itemname"] = "%s1 ",
        ["TFUI_InvTooltip_ItemFound_Rarity"] = "%s1 ",
        ["TFUI_InvTooltip_ItemFound_Wear"] = "(%s1) ",
        ["TFUI_InvTooltip_ItemFound_Strange"] = "%s1 ",
        ["TFUI_InvTooltip_ItemFound_Unusual"] = "%s1 ",
        ["TFUI_InvTooltip_WellWorn"] = "Well-Worn",
        ["Rarity_Rare"] = "Mercenary",
        ["strange"] = "Strange",
        ["rarity4"] = "Unusual",
        ["ItemNameNormalOrUniqueQualityFormat"] = "%s1%s2%s3%s4%s5",
        ["ItemNameFormat"] = "%s1%s2%s3%s4%s5%s6",
        ["TF_Natascha"] = "Natascha",
        ["TF_Pistol"] = "Pistol",
        ["TF_Hat"] = "Hat",
        ["TF_Arena_MaxStreak"] = "Team %s1 reached %s2 wins!",
        ["Tournament_TeamName_Change"] = "\u0003%s1\u0001 changed team name to \u0005%s2", ["Tournament_ReadyState_Change"] = "\u0003%s1\u0001 changed team state to \u0005%s2",
        ["Tournament_TeamReady"] = "Ready", ["Tournament_TeamNotReady"] = "Not Ready",
        ["TF_Halloween_Eyeball_Boss_Stun"] = "\u0003%player%\u0001 has stunned \u0006MONOCULUS!\u0001\n",
        ["TF_Halloween_Eyeball_Boss_LevelUp_Stun"] = "\u0003%player%\u0001 has stunned \u0006MONOCULUS! (LEVEL %level%)\u0001\n",
        ["TF_Halloween_Eyeball_Boss_Killers"] = "\u0003%player%\u0001 has defeated \u0006MONOCULUS!\u0001\n",
        ["TF_Halloween_Eyeball_Boss_Escaping_In_60"] = "\u0006MONOCULUS!\u0001 is leaving in 60 seconds...\n",
        ["TF_Halloween_Eyeball_Boss_Escaping_In_10"] = "\u0006MONOCULUS!\u0001 is leaving in 10 seconds!\n",
        ["TF_Halloween_Merasmus_LevelUp_Escaping_In_30"] = "\u0006\u0006MERASMUS!\u0001 (LEVEL %level%) is leaving in 30 seconds...\n",
        ["TF_PVE_Player_BuyBack"] = "\u0003%player%\u0001 has bought back for '%credits%' credits!",
        ["TF_PVE_Player_UsedUberBottle"] = "\u0003%player%\u0001 has used their \u0004UBERCHARGE\u0001 Power Up Canteen!",
    };

    private static readonly ItemSchema Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
        "items_game"
        {
            "rarities" { "rare" { "value" "3" "loc_key" "Rarity_Rare" "color" "desc_rare" } }
            "colors" { "desc_rare" { "color_name" "ItemRarityRare" } }
            "items"
            {
                "41" { "name" "natascha" "item_name" "#TF_Natascha" "item_slot" "primary" }
                "42" { "name" "secret" "item_name" "#TF_Natascha" "hidden" "1" }
                "43" { "name" "pistol" "item_name" "#TF_Pistol" "item_slot" "secondary" "item_rarity" "rare" }
                "44" { "name" "hat" "item_name" "#TF_Hat" "item_slot" "head" "item_rarity" "rare" }
            }
        }
        """));

    [TestCase("player_connect_client", "Blue has joined the game")]
    [TestCase("player_connect", "Blue has joined the game")]
    [TestCase("player_disconnect", "Blue left the game (Removed from match by system)", "reason", "#TF_MM_Disconnect")]
    [TestCase("player_disconnect", "Blue left the game (#nothing)", "reason", "#nothing")]
    [TestCase("player_disconnect", "Blue left the game (Client Disconnect)", "reason", "Client Disconnect")]
    [TestCase("player_team", "Blue joined team BLU", "team", 3)]
    [TestCase("player_team", "Blue was automatically assigned to team RED", "team", 2, "autoteam", true)]
    [TestCase("player_team", "", "team", 3, "silent", true)]
    [TestCase("player_team", "", "team", 0, "disconnect", true)]
    [TestCase("player_changename", "", "newname", "Green")]
    public void HandleGameEvent_APlayerComesGoesOrChangesTeam_IsWrittenAsTheConsoles(string name, string line, params object[] fields)
    {
        System.ArgumentNullException.ThrowIfNull(line);
        TfHudChat chat = Built();

        chat.HandleGameEvent(Event(name, ["name", "Blue", .. fields]), TfHudChatConformanceTests.State());

        Said(chat).ShouldBe(line);

        if (line.Length > 0)
        {
            // In more than one run where it wraps.
            TfHudChatConformanceTests.Painted(chat).ShouldAllBe(static run => run.Colour == Yellow);
        }
    }

    [TestCase("")]
    [TestCase("NULLNAME")]
    [TestCase("unconnected")]
    [TestCase("unconnected player")]
    public void HandleGameEvent_APlayerWithNoNameYet_IsNotWritten(string name)
    {
        TfHudChat chat = Built();

        chat.HandleGameEvent(Event("player_connect_client", ["name", name]), TfHudChatConformanceTests.State());

        Said(chat).ShouldBe(string.Empty);
    }

    /// <summary>An older server sends no name with a change of team: the client asked its player resource (`hl2sdk`, `clientmode_shared.cpp:743-790`).</summary>
    [Test]
    public void HandleGameEvent_AChangeOfTeamWithNoName_AsksTheRoster()
    {
        TfHudChat chat = Built();

        chat.HandleGameEvent(Event("player_team", ["userid", 102, "team", 3]), TfHudChatConformanceTests.State());

        Said(chat).ShouldBe("Blue joined team BLU");
    }

    /// <summary>What is said fits the engine's buffers: 63 characters of a value (`clientmode_shared.cpp:1239-1243`), and a line in as many BYTES as characters.</summary>
    [Test]
    public void HandleGameEvent_ALongValueOrName_IsCutAsTheBuffersAre()
    {
        TfHudChat value = Built();
        TfHudChat reason = Built();
        TfHudChat name = Built();

        value.HandleGameEvent(Event("server_cvar", ["cvarname", "sv_tags", "cvarvalue", new string('x', 90)]), TfHudChatConformanceTests.State());
        reason.HandleGameEvent(Event("player_disconnect", ["name", "Me", "reason", new string('x', 90)]), TfHudChatConformanceTests.State());
        name.HandleGameEvent(Event("player_connect_client", ["name", new string('\u00e9', 60)]), TfHudChatConformanceTests.State());

        Said(value).ShouldBe($"Server cvar 'sv_tags' changed to {new string('x', 63)}");
        Said(reason).ShouldBe($"Me left the game ({new string('x', 63)})");
        Said(name).ShouldBe(new string('\u00e9', 49), "two bytes each, of 99");
    }

    /// <summary>Whoever leaves changes team too, and a silent change is unsaid: neither takes a place among the lines a seek puts back.</summary>
    [TestCase("player_team", "team", true)]
    [TestCase("player_team", "silent", false)]
    [TestCase("player_team", "disconnect", false)]
    [TestCase("teamplay_broadcast_audio", "team", false)]
    [TestCase("item_found", "team", true)]
    public void Prints_AnEvent_IsWhetherItWritesALine(string name, string field, bool prints) =>
        TfHudChat.Prints(Event(name, [field, 1])).ShouldBe(prints);

    /// <summary>What was said before a seek is put back, and nothing of it is heard (D270).</summary>
    [Test]
    public void Restore_TheClientsOwnLines_AreBackInSilence()
    {
        List<string> heard = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = heard.Add;

        chat.Restore([], [Event("player_connect_client", ["name", "Blue"]), Event("player_buyback", ["player", 2, "cost", 5])], TfHudChatConformanceTests.State());

        chat.History.Text.ShouldBe("\nBlue has joined the game\nBlue has bought back for '5' credits!");
        heard.ShouldBeEmpty();
    }

    /// <summary>In matchmaking with a party on each side a team has its leader's name, and the line other words (`c_tf_team.cpp:111-160`).</summary>
    [TestCase(true, "1", "Me joined Team Blue")]
    [TestCase(false, "1", "Me joined team BLU")]
    [TestCase(true, "0", "Me joined team BLU")]
    public void HandleGameEvent_ATeamLedByAPlayer_IsNamedAfterHim(bool leaderIsThere, string tournament, string line)
    {
        HudState state = TfHudChatConformanceTests.State();
        TfHudChat chat = Built();

        chat.HandleGameEvent(Event("player_team", ["name", "Me", "team", 3]), state with
        {
            Rules = new SceneGameRules(true, 0, false) { MatchGroup = 7, PartyLeaderRed = 1, PartyLeaderBlue = 2 },
            ConVars = new HudConVars(conVar => conVar == "mp_tournament" ? tournament : null),
            ScoreboardPlayers = [new SceneScoreboardPlayer(2) { Connected = leaderIsThere }],
        });

        Said(chat).ShouldBe(line);
    }

    /// <summary>`cl_chatfilters`, a bit a kind (`hud_basechat.h:52-63`).</summary>
    [TestCase("player_connect_client", 0x3e)]
    [TestCase("player_team", 0x2f)]
    [TestCase("server_cvar", 0x37)]
    public void HandleGameEvent_OfAKindTheWatcherFiltersOut_IsNotWritten(string name, int filters)
    {
        HudState state = TfHudChatConformanceTests.State();
        SceneGameEvent fired = Event(name, ["name", "Blue", "team", 3, "cvarname", "sv_gravity", "cvarvalue", "200"]);
        TfHudChat all = Built();
        TfHudChat chat = Built();

        all.HandleGameEvent(fired, state);
        chat.HandleGameEvent(fired, state with
        {
            ConVars = state.ConVars with { Client = conVar => conVar == "cl_chatfilters" ? $"{filters}" : null },
        });

        Said(all).ShouldNotBeEmpty("the control");
        Said(chat).ShouldBe(string.Empty);
    }

    /// <summary>Mann vs. Machine's robots come and go unsaid, and so does the server's count of them (`tf/clientmode_tf.cpp:709-729`).</summary>
    [TestCase("player_connect_client", "bot", true, true)]
    [TestCase("player_connect_client", "bot", false, false)]
    [TestCase("player_connect", "bot", true, true)]
    [TestCase("player_disconnect", "bot", true, true)]
    [TestCase("server_cvar", "cvarname", "tf_bot_count", true)]
    [TestCase("server_cvar", "cvarname", "sv_gravity", false)]
    public void HandleGameEvent_OfARobot_IsNotWrittenInMannVsMachine(string name, string field, object value, bool unsaid)
    {
        HudState state = TfHudChatConformanceTests.State() with { Rules = new SceneGameRules(true, 0, false) { MannVsMachine = true } };
        TfHudChat chat = Built();

        chat.HandleGameEvent(Event(name, ["name", "Blue", "cvarvalue", "1", field, value]), state);

        (Said(chat).Length == 0).ShouldBe(unsaid);
    }

    [TestCase(1001, 2, "Blue has earned the achievement First Blood")]
    [TestCase(1001, 9, "")]
    [TestCase(1, 2, "")]
    public void HandleGameEvent_AnAchievement_IsWrittenWithItsName(int achievement, int player, string line)
    {
        TfHudChat chat = Built();
        chat.AchievementColor = (157, 194, 80, 255);

        chat.HandleGameEvent(Event("achievement_earned", ["player", player, "achievement", achievement]), TfHudChatConformanceTests.State());

        Said(chat).ShouldBe(line);

        // `SteamLightGreen` (tf_hud_chat.cpp:409-421); *seen* in TF2 as (158, 195, 79).
        (string.IsNullOrEmpty(line) || TfHudChatConformanceTests.Painted(chat)[^1] == ("First Blood", "157 194 80 255")).ShouldBeTrue();
    }

    /// <summary>The item is in its quality's color, or in its rarity's with its grade and, a weapon, its wear (`clientmode_shared.cpp:1338-1408`).</summary>
    [TestCase(41, 0, "Blue has found: Natascha  ", "1 2 3 255")]
    [TestCase(41, 2, "Blue has traded for: Natascha  ", "1 2 3 255")]
    [TestCase(43, 0, "Blue has found: Pistol Mercenary (Well-Worn)  ", "4 5 6 255")]
    [TestCase(44, 0, "Blue has found: Hat Mercenary  ", "4 5 6 255")]
    [TestCase(41, 77, "Blue has found: Natascha  ", "1 2 3 255")]
    [TestCase(42, 0, "", null)]
    [TestCase(99, 0, "", null)]
    [TestCase(41, 3, "", null)]
    public void HandleGameEvent_AnItemFound_IsWrittenInItsColor(int item, int method, string line, string? color)
    {
        TfHudChat chat = Built();

        chat.HandleGameEvent(
            Event("item_found", ["player", 2, "quality", 6, "method", method, "itemdef", item, "wear", 0.7f]), TfHudChatConformanceTests.State());

        // The mark of the color stands in the text, as the engine writes it over the second colon.
        Said(chat).Replace("\u0006", string.Empty, System.StringComparison.Ordinal).ShouldBe(line);

        if (color is not null)
        {
            List<(string Text, string Colour)> painted = TfHudChatConformanceTests.Painted(chat);

            painted[0].ShouldBe(("Blue", BlueName));
            painted[^1].Colour.ShouldBe(color);
        }
    }

    [Test]
    public void HandleGameEvent_AStrangeUnusual_SaysSo()
    {
        TfHudChat chat = Built();

        chat.HandleGameEvent(
            Event("item_found", ["player", 2, "quality", 6, "itemdef", 41, "isstrange", true, "isunusual", true]), TfHudChatConformanceTests.State());

        Said(chat).ShouldContain("Strange Unusual Natascha");
    }

    /// <summary>A bottle of a kind nobody knows is heard and unsaid; nobody hears either with no player of his own (`tf/clientmode_tf.cpp:820-847`).</summary>
    [TestCase(true, 1)]
    [TestCase(false, 0)]
    public void HandleGameEvent_AnUnknownBottle_IsHeardByTheRecorderAlone(bool recorded, int heard)
    {
        List<string> sounds = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = sounds.Add;

        chat.HandleGameEvent(
            Event("player_used_powerup_bottle", ["player", 2, "type", 0]), TfHudChatConformanceTests.State() with { HasLocalPlayer = recorded });

        sounds.Count.ShouldBe(heard);
        Said(chat).ShouldBe(string.Empty);
    }

    [Test]
    public void HandleGameEvent_ABuybackAndABottle_AreWrittenAndHeard()
    {
        List<string> heard = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = heard.Add;

        chat.HandleGameEvent(Event("player_buyback", ["player", 2, "cost", 150]), TfHudChatConformanceTests.State());
        chat.HandleGameEvent(Event("player_used_powerup_bottle", ["player", 2, "type", 2]), TfHudChatConformanceTests.State());

        chat.History.Text.ShouldBe("\nBlue has bought back for '150' credits!\nBlue has used their UBERCHARGE Power Up Canteen!");
        heard.ShouldBe(["MVM.PlayerBoughtIn", "MVM.PlayerUsedPowerup"]);
    }

    /// <summary>What a Halloween boss is heard with (`tf/clientmode_tf.cpp:933-1303`, B1338): nothing written, his notice being one TF2 shows in no demo.</summary>
    [TestCase("pumpkin_lord_summoned", 3, "Halloween.HeadlessBossSpawn")]
    [TestCase("pumpkin_lord_killed", 3, "Halloween.HeadlessBossDeath")]
    [TestCase("pumpkin_lord_summoned", 5, null)]
    [TestCase("pumpkin_lord_killed", 5, null)]
    [TestCase("eyeball_boss_summoned", 5, "Halloween.MonoculusBossSpawn")]
    [TestCase("eyeball_boss_killed", 0, "Halloween.MonoculusBossDeath")]
    [TestCase("eyeball_boss_escaped", 0, "Halloween.EyeballBossEscaped")]
    [TestCase("merasmus_summoned", 0, "Halloween.MerasmusBossSpawn")]
    [TestCase("merasmus_escaped", 0, "Halloween.EyeballBossEscaped")]
    public void HandleGameEvent_AHalloweenBoss_IsHeard(string name, int scenario, string? sound)
    {
        List<string> heard = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = heard.Add;
        HudState state = TfHudChatConformanceTests.State();

        TfHudChat.ListensFor.ShouldContain(name);
        chat.HandleGameEvent(Event(name, ["level", 2]), state with { Rules = state.Rules with { HalloweenScenario = scenario } });

        heard.ShouldBe(sound is null ? [] : [sound]);
        Said(chat).ShouldBe(string.Empty);
    }

    /// <summary>Who stunned or killed Monoculus, and how long he and Merasmus stay: by the boss's level, his name in his own color, the last two heard (:1009-1138, :1260-1296).</summary>
    [TestCase("eyeball_boss_stunned", 1, 0, "\nBlue has stunned MONOCULUS!", "134 80 172 255", null)]
    [TestCase("eyeball_boss_stunned", 3, 0, "\nBlue has stunned MONOCULUS! (LEVEL 3)", "134 80 172 255", null)]
    [TestCase("eyeball_boss_killer", 1, 0, "\nBlue has defeated MONOCULUS!", "134 80 172 255", null)]
    [TestCase("eyeball_boss_escape_imminent", 1, 60, "\nMONOCULUS! is leaving in 60 seconds...", "134 80 172 255", "Halloween.EyeballBossEscapeSoon")]
    [TestCase("eyeball_boss_escape_imminent", 1, 10, "\nMONOCULUS! is leaving in 10 seconds!", "134 80 172 255", "Halloween.EyeballBossEscapeImminent")]
    [TestCase("merasmus_escape_warning", 2, 30, "\nMERASMUS! (LEVEL 2) is leaving in 30 seconds...", "112 176 74 255", "Halloween.EyeballBossEscapeSoon")]
    public void HandleGameEvent_AHalloweenBossesHours_AreWrittenInItsColor(string name, int level, int seconds, string line, string color, string? sound)
    {
        List<string> heard = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = heard.Add;

        chat.HandleGameEvent(
            Event(name, ["player_entindex", 2, "level", level, "time_remaining", seconds]), TfHudChatConformanceTests.State());

        chat.History.Text.ShouldBe(line);
        TfHudChatConformanceTests.Painted(chat).ShouldContain(run => run.Colour == color);
        heard.ShouldBe(sound is null ? [] : [sound]);
    }

    /// <summary>Arena's teams are scrambled after so many wins in a row (tf_hud_arena_notification.cpp:118-141); a team that is not there has no line.</summary>
    [TestCase(2, "\nTeam RED reached 3 wins!")]
    [TestCase(7, "")]
    public void HandleGameEvent_AStreakAtItsEnd_IsWritten(int team, string written)
    {
        TfHudChat chat = Built();
        chat.HandleGameEvent(Event("arena_match_maxstreak", ["team", team, "streak", 3]), TfHudChatConformanceTests.State() with { Teams = [new SceneTeam(2), new SceneTeam(3)] });

        chat.History.Text.ShouldBe(written);
    }

    /// <summary>A team that says it is ready, or takes a name, is written with a space after it (tf_hud_tournament.cpp:493-523); its `userid` is an entity's number.</summary>
    [TestCase(2, 0, 1, "Blue", " changed team state to ", "Ready ")]
    [TestCase(2, 0, 0, "Blue", " changed team state to ", "Not Ready ")]
    [TestCase(2, 1, 0, "Blue", " changed team name to ", "Froyotech ")]
    [TestCase(9, 0, 1, "unconnected", " changed team state to ", "Ready ")]
    [TestCase(0, 0, 1, "ERRORNAME", " changed team state to ", "Ready ")]
    public void HandleGameEvent_ATeamsStateBeforeAMatch_IsWritten(int player, int renamed, int ready, string name, string says, string what)
    {
        TfHudChat chat = Built();
        chat.AchievementColor = (157, 194, 80, 255);

        chat.HandleGameEvent(
            Event("tournament_stateupdate", ["userid", player, "namechange", renamed, "readystate", ready, "newname", "Froyotech"]), TfHudChatConformanceTests.State());

        List<(string Text, string Colour)> painted = TfHudChatConformanceTests.Painted(chat);
        string.Concat(painted.Select(static run => run.Text)).ShouldBe(name + says + what);
        painted[0].Text.ShouldBe(name);
        painted[^1].ShouldBe((what, "157 194 80 255"));
    }

    /// <summary>A broadcast is for its team, for who watches one of it, or with 255 for all; one of team 0 reaches nobody (`clientmode_shared.cpp:1178-1217`).</summary>
    [TestCase(2, 2, 0, 0, true)]
    [TestCase(3, 2, 0, 0, false)]
    [TestCase(0, 2, 0, 0, false)]
    [TestCase(255, 1, 0, 0, true)]
    [TestCase(3, 1, 4, 2, true)]
    [TestCase(3, 1, 5, 2, true)]
    [TestCase(2, 1, 5, 2, false)]
    [TestCase(3, 1, 7, 2, false)]
    public void HandleGameEvent_ABroadcast_IsHeardByWhomItIsFor(int team, int own, int mode, int target, bool isHeard)
    {
        List<string> heard = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = heard.Add;

        chat.HandleGameEvent(
            Event("teamplay_broadcast_audio", ["team", team, "sound", "Announcer.Success"]),
            TfHudChatConformanceTests.State() with { Team = own, ObserverMode = mode, ObserverTarget = target });

        heard.ShouldBe(isHeard ? ["Announcer.Success"] : []);
        chat.History.Text.ShouldBe(string.Empty);
    }

    /// <summary>Whoever dies last of a side (`tf/clientmode_tf.cpp:749-818`); a dead ringer's death is none, and outside those modes nothing is said.</summary>
    [TestCase(true, false, 2, 0, false, "Announcer.MVM_All_Dead")]
    [TestCase(true, false, 3, 0, false, null)]
    [TestCase(true, false, 2, 0x20, false, null)]
    [TestCase(true, false, 2, 0, true, null)]
    [TestCase(false, true, 2, 0, false, "Announcer.YourTeamWiped|Announcer.TeamWipeRed")]
    [TestCase(false, true, 3, 0, false, "Announcer.TheirTeamWiped|Announcer.TeamWipeBlu")]
    [TestCase(false, false, 2, 0, false, null)]
    [TestCase(false, true, 2, 0, false, "Announcer.TeamWipeRed", 1)]
    [TestCase(true, false, 2, 0, false, null, 2, 5)]
    public void HandleGameEvent_TheLastOfASideDies_IsTheAnnouncers(
        bool machines, bool matched, int side, int flags, bool another, string? says, int own = 2, int round = 4)
    {
        HashSet<string> heard = [];
        TfHudChat chat = Built();
        chat.SoundEmitter = script => heard.Add(script);
        HudState state = TfHudChatConformanceTests.State() with
        {
            Rules = new SceneGameRules(true, 0, false) { MannVsMachine = machines, MatchGroup = matched ? 7 : -1 },
            Team = own,
            RoundState = round,
            ScoreboardPlayers =
            [
                new SceneScoreboardPlayer(5) { Connected = true, Team = side, Alive = true },
                new SceneScoreboardPlayer(6) { Connected = true, Team = side, Alive = another },
                new SceneScoreboardPlayer(7) { Connected = false, Team = side, Alive = true },
                new SceneScoreboardPlayer(8) { Connected = true, Team = 5 - side, Alive = true },
            ],
        };

        // One in five names the side; the draw goes by the tick.
        for (int tick = 1; tick <= 40; tick++)
        {
            chat.HandleGameEvent(Event("player_death", ["victim_entindex", 5, "death_flags", flags]) with { Tick = tick }, state);
        }

        heard.ShouldBe(says?.Split('|') ?? [], ignoreOrder: true);
    }

    /// <summary>Every `DECLARE_ACHIEVEMENT` of TF2's own files, by its number (`tf_shareddefs.h`).</summary>
    [Test]
    public void NameOf_EveryAchievementTheSdkNumbersOutright_IsItsName()
    {
        if (SourceSdk.Text("src/game/shared/tf/tf_shareddefs.h") is not { } numbers ||
            SourceSdk.Text("src/game/shared/tf/achievements_tf_scout.cpp") is not { } scout)
        {
            Assert.Ignore("the Source SDK is not available");
            return;
        }

        Dictionary<string, int> ids = [];

        foreach (Match define in Regex.Matches(numbers, @"#define\s+(ACHIEVEMENT_TF_\w+)\s+(\d+)"))
        {
            ids[define.Groups[1].Value] = int.Parse(define.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture);
        }

        MatchCollection declared = Regex.Matches(scout, "(?m)^DECLARE_ACHIEVEMENT\\(\\s*\\w+\\s*,\\s*(\\w+)\\s*,\\s*\"(\\w+)\"");
        declared.Count.ShouldBeGreaterThan(30, "the control: the parse must find them");

        foreach (Match one in declared)
        {
            TfAchievements.NameOf(ids[one.Groups[1].Value]).ShouldBe(one.Groups[2].Value);
        }

        TfAchievements.Count.ShouldBe(520);
        TfAchievements.NameOf(141).ShouldBe("TF_GET_HEALPOINTS", "one of 2007's, numbered in hl2orange.spa.h");
    }

    private static TfHudChat Built() => TfHudChatConformanceTests.Built(Words, Items);

    private static string Said(TfHudChat chat) => chat.History.Text.TrimStart('\n');

    private static SceneGameEvent Event(string name, object[] fields)
    {
        Dictionary<string, object?> values = [];

        for (int at = 0; at < fields.Length; at += 2)
        {
            values[(string)fields[at]] = fields[at + 1];
        }

        return new SceneGameEvent(
            1, name, values, new Dictionary<int, PlayerInfo> { [2] = new("Blue", UserId: 102, SteamId: "a", EntityIndex: 2, IsBot: false, IsSourceTv: false) })
        {
            Read = 0,
        };
    }
}
