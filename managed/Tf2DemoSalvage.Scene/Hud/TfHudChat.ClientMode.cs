using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Hud;

/// <summary>
/// `ClientModeShared::FireGameEvent` and `ClientModeTFNormal::FireGameEvent` (`clientmode_shared.cpp:1010-1456`, `tf/clientmode_tf.cpp:665-1442`):
/// the lines the client writes into the chat by itself (B1313), and the sounds it plays to the watcher alone, the announcer's first (B1314).
/// </summary>
/// <remarks>
/// <code>
/// player_connect_client      "%s1 has joined the game"          JOINLEAVE;  no robot of Mann vs. Machine's
/// player_disconnect          "%s1 left the game (%s2)"          JOINLEAVE;  the same
/// player_team                "%s1 joined team %s2"              TEAMCHANGE; not when leaving or silent; autoteam has its own
/// server_cvar                "Server cvar '%s1' changed to %s2" SERVERMSG
/// achievement_earned         "… has earned the achievement …"   SERVERMSG
/// item_found                 "%s1 has found:: %s2"              SERVERMSG;  the item in its rarity's or its quality's color
/// player_buyback, player_used_powerup_bottle                    unfiltered, each with a sound
/// teamplay_broadcast_audio   the sound, to its team, to who watches one of it, or to everyone (255)
/// player_death               the last of a team, in Mann vs. Machine and in matchmaking: the announcer
/// pumpkin_lord_*, eyeball_boss_*, merasmus_*                    each its sound; who stunned or killed Monoculus, and when he or Merasmus goes, in its color
/// arena_match_maxstreak      "Team %s1 reached %s2 wins! …"     unfiltered; `CHudArenaNotification`'s (tf_hud_arena_notification.cpp:118)
/// </code>
/// `player_changename` is TF's to refuse: "server sends a colorized text string for this" (`:673`).
/// An older client said who left only while his entity was there still, "most of the time" not (`clientmode_shared.cpp:1039-1044`); this always does.
/// *Not built*: a broadcast's `additional_flags`, which no server of the SDK sets; the notices of a boss (`NotificationQueue_Add`, which TF2 shows in no demo), a duel's, `localplayer_changeclass`' own `.cfg`, the filter of training, and what a
/// broadcast's `player` does to its pitch (`ClientAdjustVOPitch`: Pyroland's glasses, a voice spell).
/// </remarks>
public sealed partial class TfHudChat
{
    private const int ChatFilterJoinLeave = 0x01;
    private const int ChatFilterServerMessage = 0x08;

    private const string SourceTvChat = "hltv_chat";

    private const string Joined = "player_connect_client", Left = "player_disconnect", ChangedTeam = "player_team", CvarChanged = "server_cvar",
        Achieved = "achievement_earned", Found = "item_found", BoughtBack = "player_buyback", UsedBottle = "player_used_powerup_bottle",
        MaxStreak = "arena_match_maxstreak", ReadyState = "tournament_stateupdate";

    /// <summary>What an older client listened for in its place; today's server sends it to nobody.</summary>
    private const string JoinedThen = "player_connect";

    private const string Broadcast = "teamplay_broadcast_audio", Died = "player_death";

    private const string HorsemannCame = "pumpkin_lord_summoned", HorsemannDied = "pumpkin_lord_killed", EyeStunned = "eyeball_boss_stunned",
        EyeKiller = "eyeball_boss_killer", EyeLeaves = "eyeball_boss_escape_imminent", MerasmusLeaves = "merasmus_escape_warning";

    /// <summary>`HALLOWEEN_SCENARIO_DOOMSDAY`, whose Horsemann is no boss of the map's (`tf/clientmode_tf.cpp:935`, `:952`).</summary>
    private const int ScenarioDoomsday = 5;

    /// <summary>`colorEyeballBossText` and `colorMerasmusText` (`tf/clientmode_tf.cpp:110-111`).</summary>
    private static readonly (byte, byte, byte, byte) MonoculusColor = (134, 80, 172, 255), MerasmusColor = (112, 176, 74, 255);

    /// <summary>What a Halloween boss is heard with as he comes, dies or goes (`tf/clientmode_tf.cpp:933-1303`, B1338); `merasmus_killed` has none.</summary>
    private static readonly Dictionary<string, string> BossSounds = new(StringComparer.Ordinal)
    {
        [HorsemannCame] = "Halloween.HeadlessBossSpawn",
        [HorsemannDied] = "Halloween.HeadlessBossDeath",
        ["eyeball_boss_summoned"] = "Halloween.MonoculusBossSpawn",
        ["eyeball_boss_killed"] = "Halloween.MonoculusBossDeath",
        ["eyeball_boss_escaped"] = "Halloween.EyeballBossEscaped",
        ["merasmus_summoned"] = "Halloween.MerasmusBossSpawn",
        ["merasmus_escaped"] = "Halloween.EyeballBossEscaped",
    };

    /// <summary>`TF_DEATH_FEIGN_DEATH` (`tf_shareddefs.h`): a dead ringer's.</summary>
    private const int FeignDeath = 0x20;

    /// <summary>The events that write a line.</summary>
    private static readonly HashSet<string> Printing =
        new(
            [
                SourceTvChat, Joined, JoinedThen, Left, ChangedTeam, CvarChanged, Achieved, Found, BoughtBack, UsedBottle, MaxStreak, ReadyState,
                EyeStunned, EyeKiller, EyeLeaves, MerasmusLeaves,
            ],
            StringComparer.Ordinal);

    /// <summary>The event `Init` listens for (`hltv_chat`), and those of the client's mode that are written or heard here.</summary>
    public static IReadOnlySet<string> ListensFor { get; } = new HashSet<string>([.. Printing, Broadcast, Died, .. BossSounds.Keys], StringComparer.Ordinal);

    /// <summary>`g_pszItemFoundMethodStrings` (`econ_item_constants.cpp:425-459`); null has no line.</summary>
    private static readonly string?[] FoundMethods =
    [
        "#Item_Found", "#Item_Crafted", "#Item_Traded", null, "#Item_FoundInCrate", "#Item_Gifted", null, null, "#Item_Earned", "#Item_Refunded",
        "#Item_GiftWrapped", "#Item_Foreign", "#Item_CollectionReward", "#Item_PreviewItem", "#Item_PreviewItemPurchased",
        "#Item_PeriodicScoreReward", "#Item_MvMBadgeCompletionReward", "#Item_MvMSquadSurplusReward", "#Item_HolidayGift", null,
        "#Item_RecipeOutput", null, "#Item_QuestOutput", null, "#Item_TradeUp", "#Item_QuestMerasmissionOutput",
        "#Item_ViralCompetitiveBetaPassSpread", "#Item_CYOABloodMoneyPurchase", "#Item_Painkit",
    ];

    /// <summary>By `PowerupBottleType_t` (`tf_shareddefs.h:114-126`).</summary>
    private static readonly string?[] Bottles =
    [
        null, "#TF_PVE_Player_UsedCritsBottle", "#TF_PVE_Player_UsedUberBottle", "#TF_PVE_Player_UsedRecallBottle",
        "#TF_PVE_Player_UsedRefillAmmoBottle", "#TF_PVE_Player_UsedBuildingUpgrade", "#TF_PVE_Player_UsedRadiusStealth",
    ];

    /// <summary>`m_ColorCustom`.</summary>
    private (byte, byte, byte, byte) _custom;

    /// <summary>Whether an event is one of those that write a line, its filter and its words aside.</summary>
    /// <param name="fired">The event.</param>
    /// <returns>Whether it is.</returns>
    public static bool Prints(SceneGameEvent fired)
    {
        ArgumentNullException.ThrowIfNull(fired);

        // One who leaves changes team too, unsaid.
        return Printing.Contains(fired.Name) && !(fired.Name == ChangedTeam && (fired.GetInt("disconnect") != 0 || fired.GetInt("silent") != 0));
    }

    private void ClientModeEvent(SceneGameEvent fired, HudState state)
    {
        switch (fired.Name)
        {
            case Joined or JoinedThen or Left when state.Rules.MannVsMachine && fired.GetInt("bot") != 0:
                break;

            case Joined or JoinedThen:
                Line(ChatFilterJoinLeave, "#game_player_joined_game", 100, fired.GetString("name"), null, state);
                break;

            case Left:
                string reason = fired.GetString("reason");
                Line(
                    ChatFilterJoinLeave, "#game_player_left_game", 100, fired.GetString("name"),
                    Cut((reason.StartsWith('#') ? Find(reason) : null) ?? reason, 63), state);
                break;

            case ChangedTeam when fired.GetInt("disconnect") == 0 && fired.GetInt("silent") == 0:
                string format = fired.GetInt("autoteam") != 0 ? "#game_player_joined_autoteam" : "#game_player_joined_team";

                // An older server leaves the name to the client, which asked its player resource.
                string name = fired.Values.ContainsKey("name") ? fired.GetString("name") : NameOf(fired.PlayerForUserId(fired.GetInt("userid")), state);
                Line(
                    ChatFilterTeamChange, TfTeamNames.IsCustom(fired.GetInt("team"), state) ? format + "_party_leader" : format, 100, name,
                    TfTeamNames.Localized(fired.GetInt("team"), state, Find), state);
                break;

            case CvarChanged when !(state.Rules.MannVsMachine && fired.GetString("cvarname") == "tf_bot_count"):
                Write(
                    0, ChatFilterServerMessage, "#game_server_cvar_changed", 256, state, Cut(fired.GetString("cvarname"), 63),
                    Cut(fired.GetString("cvarvalue"), 63));
                break;

            case Achieved when TfAchievements.NameOf(fired.GetInt("achievement")) is { } achievement && Find($"#{achievement}_NAME") is { } title &&
                state.HeldPlayer(fired.GetInt("player")) is not null:
                Write(fired.GetInt("player"), ChatFilterServerMessage, "#Achievement_Earned", 128, state, NameOf(fired.GetInt("player"), state), title);
                break;

            case Found:
                ItemFound(fired, state);
                break;

            case BoughtBack:
                Said(
                    fired.GetInt("player"), state.ConVars.GetBool("tf_mvm_buybacks_method") ? "#TF_PVE_Player_BuyBack_Fixed" : "#TF_PVE_Player_BuyBack",
                    fired.GetInt("cost"), state);
                PlayToRecorder("MVM.PlayerBoughtIn", state);
                break;

            case UsedBottle:
                if (Bottles.ElementAtOrDefault(fired.GetInt("type")) is { } used)
                {
                    Said(fired.GetInt("player"), used, null, state);
                }

                PlayToRecorder("MVM.PlayerUsedPowerup", state);
                break;

            case MaxStreak when (state.Teams ?? []).Any(team => team.TeamNumber == fired.GetInt("team")):
                Write(
                    0, ChatFilterNone, "#TF_Arena_MaxStreak", 100, state, TfTeamNames.Localized(fired.GetInt("team"), state, Find),
                    Cut(fired.GetInt("streak").ToString(CultureInfo.InvariantCulture), 5));
                break;

            // `CHudTournament::FireGameEvent` (tf_hud_tournament.cpp:493-523), which writes it to the chat with a space after it.
            case ReadyState:
                bool renamed = fired.GetInt("namechange") != 0;
                int player = fired.GetInt("userid");
                string? readiness = Find(fired.GetInt("readystate") == 1 ? "#Tournament_TeamReady" : "#Tournament_TeamNotReady");
                string said = VguiLocalize.ConstructString(
                    Find(renamed ? "#Tournament_TeamName_Change" : "#Tournament_ReadyState_Change"), 100, NameOf(player, state),
                    renamed ? Cut(fired.GetString("newname"), 15) : readiness);
                ChatPrintf(player, ChatFilterNone, Bytes(said, 100) + " ", state);
                break;

            case Broadcast when Reaches(fired.GetInt("team"), state):
                SoundEmitter?.Invoke(fired.GetString("sound"));
                break;

            case Died when LastOfHisTeam(fired, state) is { } wiped:
                PlayToRecorder(wiped, state);
                break;

            case HorsemannCame or HorsemannDied when state.Rules.HalloweenScenario == ScenarioDoomsday:
                break;

            case { } boss when BossSounds.TryGetValue(boss, out string? announced):
                PlayToRecorder(announced, state);
                break;

            case EyeStunned:
                BossLine(MonoculusColor, "Eyeball_Boss", "Stun", fired.GetInt("player_entindex"), fired, state);
                break;

            case EyeKiller:
                BossLine(MonoculusColor, "Eyeball_Boss", "Killers", fired.GetInt("player_entindex"), fired, state);
                break;

            // Merasmus has Monoculus's own two sounds (`tf/clientmode_tf.cpp:1268-1270`).
            case EyeLeaves or MerasmusLeaves:
                int seconds = fired.GetInt("time_remaining");
                PlayToRecorder(seconds <= 10 ? "Halloween.EyeballBossEscapeImminent" : "Halloween.EyeballBossEscapeSoon", state);
                bool eye = fired.Name == EyeLeaves;
                BossLine(
                    eye ? MonoculusColor : MerasmusColor, eye ? "Eyeball_Boss" : "Merasmus",
                    string.Create(CultureInfo.InvariantCulture, $"Escaping_In_{seconds}"), 0, fired, state);
                break;

            default:
                break;
        }
    }

    /// <summary>`SetCustomColor`, and `PrintTextToChatPlayer` or `PrintTextToChat` of the line for the boss's level (`tf/clientmode_tf.cpp:1009-1138`, `:1273-1295`).</summary>
    private void BossLine((byte, byte, byte, byte) color, string boss, string said, int player, SceneGameEvent fired, HudState state)
    {
        int level = fired.GetInt("level");
        _custom = color;

        if (Find($"#TF_Halloween_{boss}_{(level > 1 ? "LevelUp_" : string.Empty)}{said}") is { Length: > 0 } format)
        {
            Dictionary<string, string> values = new(StringComparer.Ordinal)
            {
                ["player"] = NameOf(player, state), ["level"] = level.ToString(CultureInfo.InvariantCulture),
            };
            ChatPrintf(player, ChatFilterNone, VguiLocalize.ConstructString(format, values), state);
        }
    }

    /// <summary>`pLocalPlayer->EmitSound`.</summary>
    private void PlayToRecorder(string script, HudState state)
    {
        if (state.HasLocalPlayer)
        {
            SoundEmitter?.Invoke(script);
        }
    }

    /// <summary>A line of the console's about a player, none before he has a name (`PlayerNameNotSetYet`, `:993-1008`).</summary>
    private void Line(int filter, string token, int room, string player, string? second, HudState state)
    {
        // `Q_strnicmp( …, 11 )`, which is all of the one and past the end of the other.
        if (player.Length == 0 || player.StartsWith("unconnected", StringComparison.OrdinalIgnoreCase) ||
            player.Equals("NULLNAME", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Write(0, filter, token, room, state, second is null ? [player] : [player, second]);
    }

    /// <summary>`ConstructString_safe` into <paramref name="room"/> characters, `ConvertUnicodeToANSI` into as many bytes, `ChatPrintf`.</summary>
    private void Write(int player, int filter, string token, int room, HudState state, params string?[] parameters)
    {
        string line = Bytes(VguiLocalize.ConstructString(Find(token), room, parameters), room);

        if (line.Length > 0)
        {
            ChatPrintf(player, filter, line, state);
        }
    }

    /// <summary>`PrintTextToChatPlayer` (`tf/clientmode_tf.cpp:2278`), of a player and what it cost him.</summary>
    private void Said(int player, string token, int? credits, HudState state)
    {
        Dictionary<string, string> values = new(StringComparer.Ordinal) { ["player"] = NameOf(player, state) };

        if (credits is { } cost)
        {
            values["credits"] = cost.ToString(CultureInfo.InvariantCulture);
        }

        if (Find(token) is { Length: > 0 } format)
        {
            ChatPrintf(player, ChatFilterNone, VguiLocalize.ConstructString(format, values), state);
        }
    }

    /// <summary>`item_found` (`clientmode_shared.cpp:1307-1424`).</summary>
    private void ItemFound(SceneGameEvent fired, HudState state)
    {
        int player = fired.GetInt("player");
        int definition = fired.GetInt("itemdef");
        int method = fired.GetInt("method");

        if (HudViewport.Of(this) is not { Items: { } items } viewport || state.HeldPlayer(player) is null || !items.HasDefinition(definition) ||
            items.IsItemHidden(definition) || FoundMethods[method >= 0 && method < FoundMethods.Length ? method : 0] is not { } token ||
            Find(token) is not { } format)
        {
            return;
        }

        (string LocKey, int AttribColor)? rarity = items.Rarity(definition);
        int marker = format.IndexOf("::", StringComparison.Ordinal);

        if (marker >= 0)
        {
            string? color = rarity is { } rare ? items.AttribColorName(rare.AttribColor) : TfItemDescription.QualityColor(fired.GetInt("quality"));

            if (color is not null && viewport.Context?.Scheme is { } client)
            {
                _custom = client.GetColor(color, (255, 255, 255, 255));
            }

            format = string.Concat(format.AsSpan(0, marker + 1), ColorCustom.ToString(), format.AsSpan(marker + 2));
        }

        string item = Part("TFUI_InvTooltip_ItemFound_Itemname", viewport.DefinitionName(definition, fired.GetInt("quality")));
        string wear = rarity is null || Content.Assets.ItemSchema.IsWearableSlot(items.DefaultLoadoutSlot(definition))
            ? string.Empty
            : Part("TFUI_InvTooltip_ItemFound_Wear", Find(TfItemDescription.WearToken(fired.GetFloat("wear"))));
        string grade = rarity is { } graded ? Part("TFUI_InvTooltip_ItemFound_Rarity", Find(graded.LocKey)) : string.Empty;
        string unusual = fired.GetInt("isunusual") != 0 ? Part("TFUI_InvTooltip_ItemFound_Unusual", Find("rarity4")) : string.Empty;
        string strange = fired.GetInt("isstrange") != 0 ? Part("TFUI_InvTooltip_ItemFound_Strange", Find("strange")) : string.Empty;

        // `tempName[ MAX_ITEM_NAME_LENGTH ]`, 128.
        string whole = VguiLocalize.ConstructString(Find("TFUI_InvTooltip_ItemFound"), 128, strange, unusual, item, grade, wear);

        ChatPrintf(
            player, ChatFilterServerMessage, Bytes(VguiLocalize.ConstructString(format, 256, NameOf(player, state), whole, string.Empty), 256), state);

        // Each in 64 characters of its own.
        string Part(string part, string? value) => VguiLocalize.ConstructString(Find(part), 64, value);
    }

    /// <summary>
    /// Whom a broadcast is for (`clientmode_shared.cpp:1178-1217`): the local player's team, the team of whom he watches, or with 255
    /// everybody; 0 is for one who is of no team at all.
    /// </summary>
    private static bool Reaches(int team, HudState state)
    {
        const int Everybody = 255;

        if (team == Everybody)
        {
            return true;
        }

        if (!state.HasLocalPlayer)
        {
            return false;
        }

        return team != 0 && (state.Team == team ||
            (state.ObserverMode is ObserverModes.InEye or ObserverModes.Chase or ObserverModes.PointOfInterest &&
                state.Player(state.ObserverTarget)?.Team == team));
    }

    /// <summary>The announcer's line for a death that leaves a side with nobody (`tf/clientmode_tf.cpp:749-818`), or null.</summary>
    private static string? LastOfHisTeam(SceneGameEvent fired, HudState state)
    {
        const int RoundRunning = 4;
        const int FirstGameTeam = 2;

        if ((fired.GetInt("death_flags") & FeignDeath) != 0 || state.RoundState != RoundRunning ||
            !(state.Rules.MannVsMachine || state.Rules.IsCompetitiveMode) || state.ScoreboardPlayers is not { } players)
        {
            return null;
        }

        int victim = fired.GetInt("victim_entindex");
        int team = players.FirstOrDefault(one => one.EntityIndex == victim).Team ?? 0;

        if (players.Any(one => one.Connected && one.EntityIndex != victim && one.Team == team && one.Alive))
        {
            return null;
        }

        if (state.Rules.MannVsMachine)
        {
            return team == TeamRed ? "Announcer.MVM_All_Dead" : null;
        }

        // `RandomInt( 1, 100 ) <= 20`, drawn from the tick so that a moment seen again sounds the same.
        UniformRandomStream random = new();
        random.SetSeed(fired.Tick);

        if (random.RandomInt(1, 100) <= 20 || state.Team < FirstGameTeam)
        {
            return team == TeamRed ? "Announcer.TeamWipeRed" : "Announcer.TeamWipeBlu";
        }

        return state.Team == team ? "Announcer.YourTeamWiped" : "Announcer.TheirTeamWiped";
    }

    /// <summary>`g_PR->GetPlayerName` (c_playerresource.cpp:145).</summary>
    private static string NameOf(int player, HudState state) =>
        player is < 1 or > HudGameEvent.MaxPlayers ? "ERRORNAME" : state.Names?.GetValueOrDefault(player) ?? "unconnected";

    /// <summary>`ConvertUnicodeToANSI` into a buffer of <paramref name="room"/> bytes.</summary>
    private static string Bytes(string text, int room)
    {
        while (Encoding.UTF8.GetByteCount(text) >= room)
        {
            text = text[..^1];
        }

        return text;
    }

    private static string Cut(string text, int most) => text.Length > most ? text[..most] : text;
}
