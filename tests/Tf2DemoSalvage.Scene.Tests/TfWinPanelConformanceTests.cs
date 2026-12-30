using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFWinPanel` (tf_hud_winpanel.cpp), B1309.</summary>
public sealed class TfWinPanelConformanceTests
{
    private const int Red = SceneTeams.Red, Blu = SceneTeams.Blu;

    /// <summary>Who won, on his color, and the title of his three best; a stalemate has neither's (:226-296).</summary>
    [TestCase(Blu, 1, true, "TFFatLineBorderBlueBG", "wins: BLU team", "", "blue mvps")]
    [TestCase(Red, 1, true, "TFFatLineBorderRedBG", "wins: RED team", "", "red mvps")]
    [TestCase(Blu, 1, false, "TFFatLineBorderBlueBG", "", "advances: BLU team", "blue mvps")]
    [TestCase(Red, 4, false, "TFFatLineBorderRedBG", "", "defends: RED team", "red mvps")]
    [TestCase(Red, 4, true, "TFFatLineBorderRedBG", "wins: RED team", "", "red mvps")]
    [TestCase(0, 5, true, "TFFatLineBorder", "stalemate", "", "top players")]
    public void HandleGameEvent_TheEndOfARound_SaysWhoWon(int winner, int reason, bool complete, string border, string wins, string advances, string best)
    {
        (TfWinPanel panel, HudState state) = Built();
        panel.HandleGameEvent(Told(("winning_team", winner), ("winreason", reason), ("round_complete", complete ? 1 : 0)), state);
        VguiPanel ground = panel.FindChildByName("WinPanelBGBorder")!;
        ground.Border.ShouldBeSameAs(HudViewport.Of(panel)!.Context!.Borders.Get(border).ShouldNotBeNull());
        (panel.DialogVariable("WinningTeamLabel"), panel.DialogVariable("AdvancingTeamLabel"), panel.DialogVariable("TopPlayersLabel")).ShouldBe((wins, advances, best));
        panel.ShouldDraw(state).ShouldBeTrue();
    }

    /// <summary>The last round of a competitive match, and that alone, stands on a more opaque ground (:139-146).</summary>
    [TestCase(1, 2, "TFFatLineBorderRedBGMoreOpaque")]
    [TestCase(0, 2, "TFFatLineBorderRedBG")]
    [TestCase(1, 7, "TFFatLineBorderRedBG")]
    public void HandleGameEvent_ACompetitiveMatchsEnd_IsMoreOpaque(int over, int matchGroup, string border)
    {
        (TfWinPanel panel, HudState state) = Built();
        panel.HandleGameEvent(Told(("winning_team", Red), ("game_over", over)), state with { Rules = state.Rules with { MatchGroup = matchGroup } });
        panel.FindChildByName("WinPanelBGBorder")!.Border.ShouldBeSameAs(HudViewport.Of(panel)!.Context!.Borders.Get(border).ShouldNotBeNull());
    }

    /// <summary>In a tournament by the team's own name, but under a stopwatch as ever (:220-289).</summary>
    [TestCase(false, "tournament wins: Cats", "mvps of Cats")]
    [TestCase(true, "tournament wins: Cats", "red mvps")]
    public void HandleGameEvent_InATournament_NamesTheTeam(bool stopWatch, string wins, string best)
    {
        (TfWinPanel panel, HudState state) = Built(("mp_tournament", "1"), ("mp_tournament_redteamname", "Cats"));
        panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", 1), ("round_complete", 1)), state with { Rules = state.Rules with { StopWatch = stopWatch } });
        (panel.DialogVariable("WinningTeamLabel"), panel.DialogVariable("TopPlayersLabel")).ShouldBe((wins, best));
    }

    /// <summary>A tournament's stalemate has no team to name (:281).</summary>
    [Test]
    public void HandleGameEvent_ATournamentsStalemate_NamesNoTeam()
    {
        (TfWinPanel panel, HudState state) = Built(("mp_tournament", "1"), ("mp_tournament_redteamname", "Cats"));
        panel.HandleGameEvent(Told(("winning_team", 0), ("winreason", 5), ("round_complete", 1)), state);
        (panel.DialogVariable("WinningTeamLabel"), panel.DialogVariable("TopPlayersLabel")).ShouldBe(("stalemate", "top players"));
    }

    /// <summary>A HUD file without a ground (:182-190) or a label of the three best (:556) keeps the panel down; one without the kill streak's does not (:600).</summary>
    [TestCase("WinPanelBGBorder", false)]
    [TestCase("BlueScoreBG", false)]
    [TestCase("RedScoreBG", false)]
    [TestCase("Player3Class", false)]
    [TestCase("KillStreakPlayer1Class", true)]
    public void HandleGameEvent_AFileWithoutAPart_KeepsItDown(string without, bool shows)
    {
        (TfWinPanel panel, HudState state) = Built(Viewport(without));
        panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", 1), ("round_complete", 1)), state);
        panel.ShouldDraw(state).ShouldBe(shows);
    }

    /// <summary>How, by the reason (:298-422).</summary>
    [TestCase(1, 0, "points RED")]
    [TestCase(2, 0, "dead RED")]
    [TestCase(3, 1, "one flag RED")]
    [TestCase(3, 3, "flags RED 3")]
    [TestCase(4, 0, "defended RED")]
    [TestCase(6, 0, "time RED")]
    [TestCase(7, 0, "winlimit RED")]
    [TestCase(8, 0, "windiff RED")]
    [TestCase(9, 0, "reactor RED")]
    [TestCase(10, 0, "cores RED")]
    [TestCase(11, 0, "returned RED")]
    [TestCase(12, 0, "destruction RED")]
    [TestCase(13, 1, "scores RED 1")]
    [TestCase(0, 0, "")]
    public void HandleGameEvent_ByItsReason_SaysHow(int reason, int limit, string how)
    {
        (TfWinPanel panel, HudState state) = Built();
        panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", reason), ("round_complete", 1), ("flagcaplimit", limit)), state);
        panel.DialogVariable("WinReasonLabel").ShouldBe(how);
    }

    /// <summary>A payload race's last is a race won (:303), a competitive stalemate says nothing (:339), and two Halloween maps say no reason at all (:195-203).</summary>
    [Test]
    public void HandleGameEvent_TheModesOwn_AreSaid()
    {
        (TfWinPanel panel, HudState state) = Built();
        SceneGameRules rules = state.Rules;
        Reason(1, rules with { GameType = 3, MultipleTrains = true }, remaining: 0).ShouldBe("race RED");
        Reason(1, rules with { GameType = 3, MultipleTrains = true }, remaining: 1).ShouldBe("points RED");
        Reason(1, rules with { GameType = 3 }, remaining: 0).ShouldBe("points RED", "one train is no race");
        Reason(5, rules, 0).ShouldBe("stalemate reason");
        Reason(5, rules with { MatchGroup = 7 }, 0).ShouldBe(string.Empty);
        Reason(1, new SceneGameRules(false, 4, false), 0).ShouldBe(string.Empty);
        Reason(1, new SceneGameRules(false, 5, false), 0).ShouldBe("points RED");
        Reason(1, new SceneGameRules(false, 5, false) { ActiveMinigame = true }, 0).ShouldBe(string.Empty);

        string? Reason(int reason, SceneGameRules rules, int remaining)
        {
            panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", reason), ("round_complete", 1), ("rounds_remaining", remaining)), state with { Rules = rules });
            return panel.DialogVariable("WinReasonLabel");
        }
    }

    /// <summary>Under a stopwatch nobody has won until the last round: it says whose time is to be beaten (:148-170, :245-266, :384-416).</summary>
    [TestCase(true, false, false, "", "complete Attack", "watching Attack Defend")]
    [TestCase(true, true, false, "final", "", "switch Defend Attack")]
    [TestCase(false, false, false, "", "complete Attack", "playing Attack Defend")]
    [TestCase(false, false, true, "", "tournament advances: Attack", "points Attack")]
    [TestCase(false, true, false, "tournament wins: Attack", "", "points Attack")]
    public void HandleGameEvent_UnderAStopwatch_SaysWhoseTurnItIs(bool watching, bool complete, bool won, string wins, string advances, string how)
    {
        (TfWinPanel panel, HudState state) = Built(("mp_tournament", "1"), ("mp_tournament_redteamname", "Defend"), ("mp_tournament_blueteamname", "Attack"));
        panel.HandleGameEvent(
            Told(("winning_team", Blu), ("winreason", 1), ("round_complete", complete ? 1 : 0), ("rounds_remaining", 2)),
            state with
            {
                Rules = state.Rules with { StopWatch = true, StopWatchTimer = 70, StopWatchWinner = won }, RoundTimers = [new SceneRoundTimer(70) { CaptureWatch = watching }],
                Teams = [new SceneTeam(Red) { Role = 1 }, new SceneTeam(Blu) { Role = 2 }],
            });
        (panel.DialogVariable("WinningTeamLabel"), panel.DialogVariable("AdvancingTeamLabel"), panel.DialogVariable("WinReasonLabel")).ShouldBe((wins, advances, how));
    }

    /// <summary>What is left after a part of a round, or who took the last of it (:424-457).</summary>
    [TestCase(1, false, 1, "", "one left")]
    [TestCase(1, false, 3, "", "3 left")]
    [TestCase(1, true, 0, "12", "taken by Ann, Bob")]
    [TestCase(3, true, 0, "2", "taken by Bob")]
    [TestCase(6, true, 0, "2", "")]
    [TestCase(1, true, 0, "", "")]
    public void HandleGameEvent_TheDetails_AreWhatIsLeftOrWhoTookIt(int reason, bool complete, int remaining, string cappers, string details)
    {
        System.ArgumentNullException.ThrowIfNull(cappers);
        (TfWinPanel panel, HudState state) = Built();

        // Each capper is a character of his entity's number. The case has digits: the runner leaves out one whose name has a control character.
        string indices = string.Concat(cappers.Select(static capper => (char)(capper - '0')));
        panel.HandleGameEvent(
            Told(("winning_team", Red), ("winreason", reason), ("round_complete", complete ? 1 : 0), ("rounds_remaining", remaining), ("cappers", indices)), state);
        panel.DialogVariable("DetailsLabel").ShouldBe(details);
    }

    /// <summary>The score is the one before the round for two seconds, then the new one with a sound, and only a whole round has any (:459-485, :714-736).</summary>
    [Test]
    public void OnThink_TwoSecondsOn_CountsTheScoreUp()
    {
        (TfWinPanel panel, HudState state) = Built();
        HudViewport viewport = HudViewport.Of(panel)!;
        VguiEditablePanel scores = (VguiEditablePanel)panel.FindChildByName("TeamScoresPanel")!;
        List<string> said = [];
        viewport.SoundEmitter = said.Add;
        panel.HandleGameEvent(Told(("winning_team", Red), ("round_complete", 1), ("red_score_prev", 1), ("red_score", 2), ("blue_score_prev", 4), ("blue_score", 4)), state);
        Think(12f).ShouldBe("4 1");
        said.ShouldBeEmpty();
        Think(12.1f).ShouldBe("4 2");
        Think(12.2f);
        said.ShouldBe(["Hud.EndRoundScored"]);
        scores.Visible.ShouldBeTrue();

        // The same score as before, as after a stalemate, has nothing to count up.
        panel.HandleGameEvent(Told(("winning_team", 0), ("round_complete", 1), ("red_score_prev", 2), ("red_score", 2)), state);
        Think(20f).ShouldBe("0 2");
        said.Count.ShouldBe(1);

        panel.HandleGameEvent(Told(("winning_team", Red), ("round_complete", 0), ("red_score_prev", 1), ("red_score", 2)), state);
        scores.Visible.ShouldBeFalse();

        string Think(float now)
        {
            viewport.SetState(state with { CurTime = now });
            panel.Think();
            return $"{scores.DialogVariable("blueteamscore")} {scores.DialogVariable("redteamscore")}";
        }
    }

    /// <summary>A seek away inside the two seconds, to no panel or to an earlier one, leaves no score due: the next panel with nothing to count up is silent (D270).</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Restore_AwayFromAScoreThatIsDue_ForgetsIt(bool toAnEarlierPanel)
    {
        (TfWinPanel panel, HudState state) = Built();
        HudViewport viewport = HudViewport.Of(panel)!;
        viewport.SoundEmitter = static name => throw new System.InvalidOperationException(name);
        HudGameEvent same = Told(("winning_team", 0), ("round_complete", 1), ("red_score_prev", 2), ("red_score", 2));

        panel.Restore(Told(("winning_team", Red), ("round_complete", 1), ("red_score", 3)), state);
        panel.ShouldDraw(state).ShouldBeTrue();
        panel.Restore(toAnEarlierPanel ? same : null, state);
        panel.ShouldDraw(state).ShouldBe(toAnEarlierPanel);
        panel.HandleGameEvent(same, state);

        viewport.SetState(state with { CurTime = 20f });
        panel.Think();
        ((VguiEditablePanel)panel.FindChildByName("TeamScoresPanel")!).DialogVariable("redteamscore").ShouldBe("2");
    }

    /// <summary>The best of the round by name, class and points in their team's color, no row for no points; and the longest kill streak (:490-658).</summary>
    [Test]
    public void HandleGameEvent_TheBest_AreNamed()
    {
        (TfWinPanel panel, HudState state) = Built();
        panel.HandleGameEvent(
            Told(
                ("winning_team", Red), ("round_complete", 1), ("player_1", 1), ("player_1_points", 9), ("player_2", 2), ("player_2_points", 4), ("player_3", 1), ("player_3_points", 0),
                ("killstreak_player_1", 2), ("killstreak_player_1_count", 7)),
            state);

        Row("Player1").ShouldBe("Ann scout 9 (255, 64, 64, 255)");
        Row("Player2").ShouldBe("Bob medic 4 (153, 204, 255, 255)");
        Row("Player3").ShouldBeNull();
        Row("KillStreakPlayer1").ShouldBe("Bob medic 7 (153, 204, 255, 255)");

        // One who has left is "unconnected", of no team and no class, in the spectators' color (c_tf_playerresource.cpp:59).
        panel.HandleGameEvent(Told(("winning_team", Red), ("round_complete", 1), ("player_1", 9), ("player_1_points", 3)), state);
        Row("Player1").ShouldBe("unconnected  3 (245, 229, 196, 255)");

        string? Row(string row)
        {
            VguiLabel[] labels = [.. ((string[])["Name", "Class", "Score"]).Select(part => (VguiLabel)panel.FindChildByName(row + part)!)];
            return labels.All(static label => label.Visible) ? $"{string.Join(' ', labels.Select(static label => label.Text))} {labels[0].FgColor}" : null;
        }
    }

    /// <summary>The next round, the game's end and the match's summary take it down, and so does `Reset` (:119-126, :72); while it is up "mid" is its own (:95).</summary>
    [TestCase("teamplay_round_start")]
    [TestCase("teamplay_game_over")]
    [TestCase("tf_game_over")]
    [TestCase("training_complete")]
    [TestCase("show_match_summary")]
    [TestCase("")]
    public void HandleGameEvent_WhatEndsIt_TakesItDown(string ends)
    {
        (TfWinPanel panel, HudState state) = Built();
        HudViewport viewport = HudViewport.Of(panel)!;
        panel.ShouldDraw(state).ShouldBeFalse("nothing was won yet");
        panel.HandleGameEvent(Told(("winning_team", Red), ("round_complete", 1)), state);
        (panel.ShouldDraw(state), viewport.IsRenderGroupLocked("mid")).ShouldBe((true, true));

        if (!string.IsNullOrEmpty(ends))
        {
            TfWinPanel.ListensFor.ShouldContain(ends);
            panel.HandleGameEvent(Told() with { Event = new SceneGameEvent(0, ends, new Dictionary<string, object?>(), Roster) { Read = 0 } }, state);
        }
        else
        {
            panel.Reset();
        }

        (panel.ShouldDraw(state), viewport.IsRenderGroupLocked("mid")).ShouldBe((false, false));
    }

    /// <summary>With premade parties their leaders stand in the names' places (:671-690); without the player resource there is no panel (:129).</summary>
    [Test]
    public void HandleGameEvent_WithPartiesOrNoResource_IsAsTheResourceSays()
    {
        (TfWinPanel panel, HudState state) = Built();
        panel.HandleGameEvent(Told(("winning_team", Red)), state with { ScoreboardPlayers = null });
        panel.ShouldDraw(state).ShouldBeFalse();

        panel.HandleGameEvent(Told(("winning_team", Red)), state);
        Shown().ShouldBe((true, false));
        panel.HandleGameEvent(Told(("winning_team", Red)), state with { Rules = state.Rules with { PartyLeaderRed = 1, PartyLeaderBlue = 2 } });
        Shown().ShouldBe((false, true));

        (bool, bool) Shown() => (panel.FindChildByName("RedTeamLabel", recurseDown: true)!.Visible, panel.FindChildByName("BlueLeaderAvatarBG", recurseDown: true)!.Visible);
    }

    private static readonly Dictionary<int, PlayerInfo> Roster = new()
    {
        [1] = new PlayerInfo("Ann", 11, "A", 1, false, false), [2] = new PlayerInfo("Bob", 12, "B", 2, false, false),
    };

    private static HudGameEvent Told(params (string Name, object Value)[] fields) => new(
        new SceneGameEvent(0, TfWinPanel.Opens, fields.ToDictionary(static field => field.Name, static object? (field) => field.Value), Roster) { Read = 0 },
        10f, [new ScenePlayer(1, 0f, 0f, 0f, Red, 125, 1), new ScenePlayer(2, 0f, 0f, 0f, Blu, 150, 5)], 1, default, string.Empty, 0);

    private static (TfWinPanel Panel, HudState State) Built(params (string Name, string Value)[] conVars) => Built(Viewport(), conVars);

    private static (TfWinPanel Panel, HudState State) Built(HudViewport viewport, params (string Name, string Value)[] conVars)
    {
        TfWinPanel panel = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        HudState state = new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(conVars), Rules = SceneGameRules.Unsent, ScoreboardPlayers = [],
        };
        viewport.SetState(state);
        return (panel, state);
    }

    private static HudViewport Viewport(string without = "")
    {
        string scores = Block("BlueScoreBG", "EditablePanel") + Block("RedScoreBG", "EditablePanel");
        string rows = string.Concat(
            ((string[])["Player1", "Player2", "Player3", "KillStreakPlayer1"]).Select(row => Block(row + "Name", "CExLabel") + Block(row + "Class", "CExLabel") + Block(row + "Score", "CExLabel")));
        byte[] file = Encoding.UTF8.GetBytes($"R {{ {Block("TeamScoresPanel", "EditablePanel", scores)} {Block("WinPanelBGBorder", "EditablePanel")} {rows} }}");
        string borders = string.Concat(
            ((string[])["TFFatLineBorder", "TFFatLineBorderBlueBG", "TFFatLineBorderRedBG", "TFFatLineBorderRedBGMoreOpaque"]).Select(static name => $"\"{name}\" {{ \"bordertype\" \"scalable_image\" \"image\" \"{name}\" }} "));
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes($"Scheme {{ Colors {{ }} Borders {{ {borders} }} Fonts {{ }} }}"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = path => path == "resource/UI/WinPanel.res" ? file : null, Localize = Words.GetValueOrDefault,
            },
        };

        string Block(string name, string control, string inside = "") =>
            name == without ? string.Empty : $"\"{name}\" {{ \"ControlName\" \"{control}\" \"fieldName\" \"{name}\" \"wide\" \"100\" \"tall\" \"20\" \"visible\" \"1\" {inside} }} ";
    }

    private static readonly Dictionary<string, string> Words = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["TF_BlueTeam_Name"] = "BLU", ["TF_RedTeam_Name"] = "RED", ["Winpanel_Team1"] = "team", ["TF_Class_Name_Scout"] = "scout", ["TF_Class_Name_Medic"] = "medic",
        ["Winpanel_TeamWins"] = "wins: %s1 %s2", ["Winpanel_TeamAdvances"] = "advances: %s1 %s2", ["Winpanel_TeamDefends"] = "defends: %s1 %s2",
        ["Winpanel_TournamentTeamWins"] = "tournament wins: %s1", ["Winpanel_TournamentTeamAdvances"] = "tournament advances: %s1",
        ["Winpanel_TournamentMVPs"] = "mvps of %s1", ["Winpanel_BlueMVPs"] = "blue mvps", ["Winpanel_RedMVPs"] = "red mvps", ["Winpanel_TopPlayers"] = "top players",
        ["Winpanel_Stalemate"] = "stalemate", ["WinPanel_StopWatch_Watching_RoundFinal"] = "final", ["WinPanel_StopWatch_Round_Complete"] = "complete %s1",
        ["Winreason_PayloadRace"] = "race %s1", ["Winreason_AllPointsCaptured"] = "points %s1", ["Winreason_FlagCaptureLimit_One"] = "one flag %s1",
        ["Winreason_FlagCaptureLimit"] = "flags %s1 %s2", ["Winreason_OpponentsDead"] = "dead %s1", ["Winreason_DefendedUntilTimeLimit"] = "defended %s1",
        ["Winreason_Stalemate"] = "stalemate reason", ["Winreason_TimeLimit"] = "time %s1", ["Winreason_WinLimit"] = "winlimit %s1", ["Winreason_WinDiffLimit"] = "windiff %s1",
        ["Winreason_ReactorCaptured"] = "reactor %s1", ["Winreason_CoresCollected"] = "cores %s1", ["Winreason_ReactorReturned"] = "returned %s1",
        ["Winreason_PlayerDestructionPoints"] = "destruction %s1", ["Winreason_ScoreLimit"] = "scores %s1 %s2",
        ["Winreason_Stopwatch_Watching_Rounds"] = "watching %s1 %s2", ["Winreason_Stopwatch_SwitchSides"] = "switch %s1 %s2",
        ["Winreason_Stopwatch_Playing_Rounds"] = "playing %s1 %s2", ["Winpanel_CapturePointRemaining"] = "one left", ["Winpanel_CapturePointsRemaining"] = "%s1 left",
        ["Winpanel_WinningCapture"] = "taken by %s1",
    };
}
