using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>Arena's own panels: `CTFArenaWinPanel`, `CHudArenaPlayerCount` and `CHudArenaNotification` (tf_hud_arena_*.cpp), B1309.</summary>
public sealed class TfArenaPanelsConformanceTests
{
    private const int Red = SceneTeams.Red, Blu = SceneTeams.Blu, Pregame = 1, Preround = 3, Stalemate = 7, TeamWin = 5;

    private readonly List<string> _said = [];

    [SetUp]
    public void Forget() => _said.Clear();

    /// <summary>Who won and how, on his color and with the title of his best; by the team's own name in a tournament (:178-283).</summary>
    [TestCase(Blu, 2, "0", "blue", "wins: BLU team", "arena BLU", "blue mvps")]
    [TestCase(Red, 1, "0", "red", "wins: RED team", "points RED", "red mvps")]
    [TestCase(Red, 2, "1", "red", "tournament wins: Cats", "arena Cats", "mvps of Cats")]
    [TestCase(0, 5, "0", "black", "stalemate", "stalemate reason", "top players")]
    [TestCase(0, 5, "1", "black", "stalemate", "stalemate reason", "top players")]
    public void HandleGameEvent_TheEndOfARound_SaysWhoWon(int winner, int reason, string tournament, string ground, string wins, string how, string best)
    {
        (TfArenaWinPanel panel, HudState state) = Won(("mp_tournament", tournament), ("mp_tournament_redteamname", "Cats"));
        panel.HandleGameEvent(Told(("winning_team", winner), ("winreason", reason)), state);
        panel.OnTick();

        (panel.Visible, ((VguiImagePanel)panel.FindChildByName("WinPanelBG")!).ImageName).ShouldBe((true, $"../hud/winpanel_{ground}_bg_main.vmt"));
        (panel.DialogVariable("WinningTeamLabel"), panel.DialogVariable("WinReasonLabel"), panel.DialogVariable("TopPlayersLabel"), panel.DialogVariable("LosingTeamLabel"))
            .ShouldBe((wins, how, best, string.Empty));
    }

    /// <summary>Half of the time to the next round later the others' best, on their color, with what is said of them (:561-620).</summary>
    [TestCase(Blu, "0", "red", "lost: RED team", "red mvps")]
    [TestCase(Red, "0", "blue", "lost: BLU team", "blue mvps")]
    [TestCase(Blu, "1", "red", "tournament lost: Cats", "red mvps")]
    [TestCase(0, "0", "black", "", "top players")]
    public void OnTick_HalfOfTheTimeOn_ShowsTheOthers(int winner, string tournament, string ground, string lost, string best)
    {
        (TfArenaWinPanel panel, HudState state) = Won(("mp_tournament", tournament), ("mp_tournament_redteamname", "Cats"), ("mp_bonusroundtime", "10"));
        panel.HandleGameEvent(Told(("winning_team", winner), ("winreason", 2)), state);
        VguiPanel winners = panel.FindChildByName("ArenaWinPanelWinnersPanel")!, losers = panel.FindChildByName("ArenaWinPanelLosersPanel")!;

        At(panel, state, 15f);
        (winners.Visible, losers.Visible).ShouldBe((true, false));
        At(panel, state, 15.1f);
        (winners.Visible, losers.Visible).ShouldBe((false, true));
        ((VguiImagePanel)panel.FindChildByName("WinPanelBG")!).ImageName.ShouldBe($"../hud/winpanel_{ground}_bg_main.vmt");
        (panel.DialogVariable("LosingTeamLabel"), panel.DialogVariable("TopPlayersLabel")).ShouldBe((lost, best));
        panel.DialogVariable("WinningTeamLabel").ShouldBe(winner == 0 ? "stalemate" : string.Empty);
    }

    /// <summary>The score counts up three and a half seconds later, with its sound; one that is as it was has none (:339-344, :547-559).</summary>
    [Test]
    public void OnTick_ThreeAndAHalfSecondsOn_CountsTheScoreUp()
    {
        (TfArenaWinPanel panel, HudState state) = Won();
        VguiEditablePanel scores = (VguiEditablePanel)panel.FindChildByName("ArenaWinPanelScores")!;
        panel.HandleGameEvent(Told(("winning_team", Red), ("red_score_prev", 1), ("red_score", 2), ("blue_score_prev", 0), ("blue_score", 0)), state);

        Score(13.5f).ShouldBe("BLU 0 RED 1");
        _said.ShouldBeEmpty();
        Score(13.6f).ShouldBe("BLU 0 RED 2");
        Score(13.7f);
        _said.ShouldBe(["Hud.EndRoundScored"]);

        string Score(float now)
        {
            At(panel, state, now);
            return string.Join(' ', ((string[])["blueteamname", "blueteamscore", "redteamname", "redteamscore"]).Select(scores.DialogVariable));
        }
    }

    /// <summary>What each did, the winners' three on the one side and the others' on the other, in their team's color; with no winner the first half and the rest.</summary>
    [Test]
    public void HandleGameEvent_TheBest_StandOnTheirSide()
    {
        (TfArenaWinPanel panel, HudState state) = Won();
        (string, object)[] best =
        [
            ("player_1", 2), ("player_1_damage", 300), ("player_1_healing", 20), ("player_1_lifetime", 75), ("player_1_kills", 2),
            ("player_4", 1), ("player_4_damage", 90), ("player_4_healing", 0), ("player_4_lifetime", 3671), ("player_4_kills", 1),
            ("player_5", 3), ("player_5_damage", 1),
        ];
        panel.HandleGameEvent(Told([("winning_team", Blu), ("winreason", 2), .. best]), state);
        Row("Winners", 1).ShouldBe("Bob|medic|300|20|01:15|2 (153, 204, 255, 255)");
        Row("Winners", 2).ShouldBe("|||||");
        Row("Losers", 1).ShouldBe("Ann|scout|90|0| 1:01:11|1 (255, 64, 64, 255)", "and 3 has left");
        Row("Losers", 2).ShouldBe("|||||");

        panel.HandleGameEvent(Told([("winning_team", 0), ("winreason", 5), .. best]), state);
        Row("Winners", 1).ShouldStartWith("Bob");
        Row("Losers", 1).ShouldStartWith("Ann");

        string Row(string side, int row)
        {
            VguiPanel panels = panel.FindChildByName($"ArenaWinPanel{side}Panel")!;
            VguiLabel[] labels = [.. ((string[])["Name", "Class", "Damage", "Healing", "Lifetime", "Kills"]).Select(part => (VguiLabel)panels.FindChildByName($"Player{row}{part}")!)];
            string said = string.Join('|', labels.Select(static label => label.Text));

            return said == "|||||" ? said : $"{said} {labels[5].FgColor}";
        }
    }

    /// <summary>Nobody of the winners died, more than one as they were (:406): it says so, and as the sides change the announcer does, by whose it was.</summary>
    [TestCase(Blu, 2, 2, Blu, "flawless", "Announcer.AM_FlawlessVictoryRandom")]
    [TestCase(Blu, 2, 2, Red, "flawless", "Announcer.AM_FlawlessDefeatRandom")]
    [TestCase(Blu, 2, 2, 1, "flawless", "Announcer.AM_FlawlessVictory01")]
    [TestCase(Blu, 2, 1, Blu, "", "")]
    [TestCase(Blu, 1, 1, Blu, "", "")]
    [TestCase(0, 2, 2, Blu, "", "")]
    public void HandleGameEvent_NobodyOfTheWinnersDied_IsFlawless(int winner, int players, int alive, int own, string details, string announced)
    {
        (TfArenaWinPanel panel, HudState state) = Won();
        state = state with { Team = own };
        panel.HandleGameEvent(Of(Told(("winning_team", winner), ("winreason", winner == 0 ? 5 : 2)), players, alive), state);
        panel.DialogVariable("DetailsLabel").ShouldBe(details);
        At(panel, state, 17.6f);
        string.Join(' ', _said).ShouldBe(announced);
    }

    /// <summary>On SourceTV the announcer speaks as to a spectator, and a competitive match says nothing of a stalemate's reason (:273).</summary>
    [Test]
    public void OnTick_OnSourceTvAndInCompetitive_SaysWhatASpectatorHears()
    {
        (TfArenaWinPanel panel, HudState state) = Won();
        state = state with { IsHltv = true, HasLocalPlayer = false, Team = Blu, Rules = state.Rules with { MatchGroup = 7 } };
        panel.HandleGameEvent(Of(Told(("winning_team", Blu), ("winreason", 2)), 2, 2), state);
        At(panel, state, 17.6f);
        _said.ShouldBe(["Announcer.AM_FlawlessVictory01"]);

        panel.HandleGameEvent(Told(("winning_team", 0), ("winreason", 5)), state);
        panel.DialogVariable("WinReasonLabel").ShouldBe(string.Empty);
    }

    /// <summary>The event with so many of BLU and of them so many alive as it came: what the panel asks is of that moment, not of the frame's end (B1321).</summary>
    private static HudGameEvent Of(HudGameEvent told, int players, int alive) => told with
    {
        Teams = [new SceneTeam(Red), new SceneTeam(Blu) { Players = [.. Enumerable.Range(5, players)] }],
        Resource = [.. Enumerable.Range(5, players).Select(slot => new SceneScoreboardPlayer(slot) { Connected = true, Team = Blu, Alive = slot < 5 + alive })],
    };

    /// <summary>A point taken says by whom instead (:287-309); the "Playing to" is there with a queue and a streak that ends (:142-160).</summary>
    [TestCase("1", "3", "to 3")]
    [TestCase("0", "3", null)]
    [TestCase("1", "0", null)]
    public void HandleGameEvent_APointTaken_SaysByWhomAndHowFarItGoes(string queue, string streak, string? playsTo)
    {
        (TfArenaWinPanel panel, HudState state) = Won(("tf_arena_use_queue", queue), ("tf_arena_max_streak", streak));
        panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", 1), ("cappers", "\u0001\u0002")), state);
        panel.DialogVariable("DetailsLabel").ShouldBe("taken by Ann, Bob");

        VguiEditablePanel scores = (VguiEditablePanel)panel.FindChildByName("ArenaWinPanelScores")!;
        (scores.FindChildByName("ArenaStreaksBG")!.Visible, scores.FindChildByName("ArenaStreakLabel")!.Visible).ShouldBe((playsTo is not null, playsTo is not null));
        scores.DialogVariable("arenastreaktext").ShouldBe(playsTo);
    }

    /// <summary>
    /// The scoreboard and the freeze cam hide it for as long as they are there, and all of "mid" is gone while it is up; the next round takes it down, by its
    /// event or by the state (:622-658).
    /// </summary>
    [Test]
    public void OnTick_WhatIsOverIt_HidesItForAsLong()
    {
        (TfArenaWinPanel panel, HudState state) = Won();
        HudViewport viewport = HudViewport.Of(panel)!;
        panel.OnTick();
        Up().ShouldBe((false, false), "nothing was won yet");
        panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", 2)), state);
        panel.OnTick();
        Up().ShouldBe((true, true));

        panel.ScoreboardVisible = true;
        panel.OnTick();
        Up().ShouldBe((false, false));
        panel.ScoreboardVisible = false;
        At(panel, state with { ObserverMode = ObserverModes.FreezeCam }, 11f);
        Up().ShouldBe((false, false));
        At(panel, state, 11f);
        Up().ShouldBe((true, true));

        At(panel, state with { RoundState = Preround }, 12f);
        Up().ShouldBe((false, false));
        At(panel, state, 12f);
        Up().ShouldBe((false, false), "for good");

        foreach (string ends in (string[])["teamplay_round_start", "teamplay_game_over", "tf_game_over"])
        {
            TfArenaWinPanel.ListensFor.ShouldContain(ends);
            panel.HandleGameEvent(Told(("winning_team", Red), ("winreason", 2)), state);
            panel.OnTick();
            panel.Visible.ShouldBeTrue();
            panel.HandleGameEvent(Told() with { Event = new SceneGameEvent(0, ends, new Dictionary<string, object?>(), Roster) { Read = 0 } }, state);
            panel.OnTick();
            panel.Visible.ShouldBeFalse(ends);
        }

        (bool, bool) Up() => (panel.Visible, viewport.IsRenderGroupLocked("mid"));
    }

    /// <summary>A seek lands with the score counted and the sides changed where that is past, without a sound, and with none up where none is (D270).</summary>
    [Test]
    public void Restore_PastWhatWasDue_HasItDoneInSilence()
    {
        (TfArenaWinPanel panel, HudState state) = Won();
        HudViewport viewport = HudViewport.Of(panel)!;
        panel.OnTick();
        HudGameEvent told = Of(Told(("winning_team", Blu), ("winreason", 2), ("red_score", 1)), 2, 2);
        VguiEditablePanel scores = (VguiEditablePanel)panel.FindChildByName("ArenaWinPanelScores")!;
        VguiPanel winners = panel.FindChildByName("ArenaWinPanelWinnersPanel")!;

        panel.Restore(told, state with { CurTime = 12f });
        (scores.DialogVariable("redteamscore"), winners.Visible).ShouldBe(("0", true));
        (panel.Visible, viewport.IsRenderGroupLocked("mid")).ShouldBe((true, true), "before any tick");
        panel.Restore(told, state with { CurTime = 14f });
        (scores.DialogVariable("redteamscore"), winners.Visible).ShouldBe(("1", true));
        panel.Restore(told, state with { CurTime = 18f });
        (scores.DialogVariable("redteamscore"), winners.Visible, panel.DialogVariable("DetailsLabel")).ShouldBe(("1", false, "flawless"));

        panel.Restore(told, state);
        panel.Restore(null, state);
        (panel.Visible, viewport.IsRenderGroupLocked("mid")).ShouldBe((false, false), "before any tick");
        At(panel, state, 30f);
        panel.Visible.ShouldBeFalse();
        _said.ShouldBeEmpty();
    }

    /// <summary>How many of either team live (tf_hud_arena_player_count.cpp:72-140): not before the round, nor while it waits for players, nor in another mode.</summary>
    [TestCase(4, Stalemate, false, 0, true)]
    [TestCase(4, Preround, false, 0, false)]
    [TestCase(4, Stalemate, true, 0, false)]
    [TestCase(4, Stalemate, false, ObserverModes.FreezeCam, false)]
    [TestCase(1, Stalemate, false, 0, false)]
    public void ShouldDraw_TheCountOfTheLiving_IsForARoundOfArena(int gameType, int round, bool waits, int observes, bool draws)
    {
        HudViewport viewport = Viewport();
        TfHudArenaPlayerCount count = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        HudState state = Arena() with
        {
            RoundState = round, ObserverMode = observes, Rules = SceneGameRules.Unsent with { GameType = gameType, WaitingForPlayers = waits },
            ScoreboardPlayers =
            [
                new SceneScoreboardPlayer(1) { Connected = true, Team = Red, Alive = true }, new SceneScoreboardPlayer(2) { Connected = true, Team = Red },
                new SceneScoreboardPlayer(3) { Connected = true, Team = Blu, Alive = true }, new SceneScoreboardPlayer(4) { Connected = true, Team = Blu, Alive = true },
                new SceneScoreboardPlayer(5) { Team = Blu, Alive = true },
            ],
        };
        viewport.SetState(state);
        count.OnTick();

        count.ShouldDraw(state).ShouldBe(draws);
        (((VguiEditablePanel)count.FindChildByName("redteam")!).DialogVariable("red_alive"), ((VguiEditablePanel)count.FindChildByName("blueteam")!).DialogVariable("blue_alive"))
            .ShouldBe(draws ? ("1", "2") : ("0", "0"));
    }

    /// <summary>
    /// What the server tells the recorder stands for as long as the time before a round and hides the names over players; another's is not his
    /// (tf_hud_arena_notification.cpp:97-117, :158-215).
    /// </summary>
    [TestCase(1, 0, "careful", true, 0f)]
    [TestCase(1, 1, "sit out", true, 0f)]
    [TestCase(2, 1, "", false, 0f)]
    [TestCase(1, 1, "sit out", true, 10000f, TestName = "HandleUserMessage_OnAServerUpForHours_StandsForThePreround")]
    public void HandleUserMessage_ToTheRecorder_StandsForThePreround(int player, int what, string says, bool up, float since)
    {
        (TfHudArenaNotification panel, HudViewport viewport) = Notified();
        HudState state = Arena(("tf_arena_use_queue", "1")) with { RoundState = Preround, Team = Red, CurTime = since + 10f };
        panel.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { (byte)player, (byte)what }) { Name = SceneUserMessage.HudArenaNotify }, state);

        (panel.ShouldDraw(state), viewport.IsRenderGroupLocked("arena_target_id"), ((VguiLabel)panel.FindChildByName("BalanceLabel")!).Text).ShouldBe((up, up, says));
        panel.DialogVariable("notificationtip").ShouldBe(up ? "tip" : null);

        At(20f, Preround);
        panel.ShouldDraw(state).ShouldBe(up);
        At(20.1f, Preround);
        (panel.ShouldDraw(state), viewport.IsRenderGroupLocked("arena_target_id")).ShouldBe((false, false));

        void At(float now, int round)
        {
            viewport.SetState(state with { CurTime = since + now, RoundState = round });
            panel.OnTick();
        }
    }

    /// <summary>Before there are players enough it says so; it goes once the recorder has a team, without a queue only as the wait ends, and as a round runs (:160-200).</summary>
    [TestCase(1, "1", Pregame, true)]
    [TestCase(Red, "1", Pregame, false)]
    [TestCase(Red, "0", Pregame, true)]
    [TestCase(Red, "0", Preround, false)]
    [TestCase(1, "1", Preround, true)]
    [TestCase(1, "1", Stalemate, false)]
    public void OnTick_WaitingForAnother_StandsUntilHeHasATeam(int team, string queue, int then, bool stays)
    {
        (TfHudArenaNotification panel, HudViewport viewport) = Notified();
        HudState state = Arena(("tf_arena_use_queue", queue)) with { RoundState = Pregame, Team = team };
        viewport.SetState(state);
        panel.OnTick();
        (panel.ShouldDraw(state), ((VguiLabel)panel.FindChildByName("BalanceLabel")!).Text, panel.DialogVariable("notificationtip")).ShouldBe((true, "welcome", "no players"));

        viewport.SetState(state with { RoundState = then });
        panel.OnTick();
        panel.ShouldDraw(state).ShouldBe(stays);
    }

    /// <summary>The siren as a round starts, from a player who is there (:142).</summary>
    [TestCase(true, false, true)]
    [TestCase(false, true, true)]
    [TestCase(false, false, false)]
    public void StartRound_WithSomebodyThere_SoundsTheSiren(bool recorder, bool hltv, bool heard)
    {
        (TfHudArenaNotification panel, _) = Notified();
        panel.StartRound(Arena() with { HasLocalPlayer = recorder, IsHltv = hltv });
        _said.ShouldBe(heard ? ["Ambient.Siren"] : []);
    }

    private static void At(TfArenaWinPanel panel, HudState state, float now)
    {
        HudViewport.Of(panel)!.SetState(state with { CurTime = now });
        panel.OnTick();
    }

    private static readonly Dictionary<int, PlayerInfo> Roster = new()
    {
        [1] = new PlayerInfo("Ann", 11, "A", 1, false, false), [2] = new PlayerInfo("Bob", 12, "B", 2, false, false),
    };

    private static HudGameEvent Told(params (string Name, object Value)[] fields) => new(
        new SceneGameEvent(0, TfArenaWinPanel.Opens, fields.ToDictionary(static field => field.Name, static object? (field) => field.Value), Roster) { Read = 0 },
        10f, [new ScenePlayer(1, 0f, 0f, 0f, Red, 125, 1), new ScenePlayer(2, 0f, 0f, 0f, Blu, 150, 5)], 1, default, string.Empty, 0)
    {
        Teams = [new SceneTeam(Red) { Players = [1, 9] }, new SceneTeam(Blu) { Players = [2, 8] }],
        Resource = [new SceneScoreboardPlayer(1) { Connected = true, Team = Red }, new SceneScoreboardPlayer(2) { Connected = true, Team = Blu }],
    };

    private static HudState Arena(params (string Name, string Value)[] conVars) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(conVars), Rules = SceneGameRules.Unsent with { GameType = SceneGameRules.GameTypeArena }, RoundState = TeamWin,
        };

    private (TfArenaWinPanel Panel, HudState State) Won(params (string Name, string Value)[] conVars)
    {
        HudViewport viewport = Viewport();
        TfArenaWinPanel panel = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        HudState state = Arena(conVars);
        viewport.SetState(state);
        return (panel, state);
    }

    private (TfHudArenaNotification Panel, HudViewport Viewport) Notified()
    {
        HudViewport viewport = Viewport();
        TfHudArenaNotification panel = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        return (panel, viewport);
    }

    private HudViewport Viewport()
    {
        string rows = string.Concat(
            from row in Enumerable.Range(1, 3) from part in (string[])["Name", "Class", "Damage", "Healing", "Lifetime", "Kills"] select Block($"Player{row}{part}", "CExLabel"));
        string scores = Block("ArenaStreaksBG", "ScalableImagePanel") + Block("ArenaStreakLabel", "CExLabel");
        Dictionary<string, string> files = new()
        {
            ["resource/UI/HudArenaWinPanel.res"] = Block("ArenaWinPanelScores", "EditablePanel", scores) + Block("WinPanelBG", "ImagePanel") +
                Block("ArenaWinPanelWinnersPanel", "EditablePanel", rows) + Block("ArenaWinPanelLosersPanel", "EditablePanel", rows),
            ["resource/UI/HudArenaPlayerCount.res"] = Block("blueteam", "EditablePanel") + Block("redteam", "EditablePanel"),
            ["resource/UI/HudArenaNotification.res"] = Block("BalanceLabel", "Label"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480, SoundEmitter = _said.Add,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = path => files.TryGetValue(path, out string? file) ? Encoding.UTF8.GetBytes($"R {{ {file} }}") : null,
                Localize = Words.GetValueOrDefault,
            },
        };

        static string Block(string name, string control, string inside = "") =>
            $"\"{name}\" {{ \"ControlName\" \"{control}\" \"fieldName\" \"{name}\" \"wide\" \"100\" \"tall\" \"20\" \"visible\" \"1\" {(control.EndsWith("Label", System.StringComparison.Ordinal) ? "\"labelText\" \"\"" : string.Empty)} {inside} }} ";
    }

    private static readonly Dictionary<string, string> Words = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["TF_BlueTeam_Name"] = "BLU", ["TF_RedTeam_Name"] = "RED", ["Winpanel_Team1"] = "team", ["TF_Class_Name_Scout"] = "scout", ["TF_Class_Name_Medic"] = "medic",
        ["Winpanel_TeamWins"] = "wins: %s1 %s2", ["Winpanel_TeamLost"] = "lost: %s1 %s2", ["Winpanel_TournamentTeamWins"] = "tournament wins: %s1",
        ["Winpanel_TournamentTeamLost"] = "tournament lost: %s1", ["Winpanel_TournamentMVPs"] = "mvps of %s1", ["Winpanel_BlueMVPs"] = "blue mvps",
        ["Winpanel_RedMVPs"] = "red mvps", ["Winpanel_TopPlayers"] = "top players", ["Winpanel_Stalemate"] = "stalemate", ["Winreason_AllPointsCaptured"] = "points %s1",
        ["Winreason_Arena"] = "arena %s1", ["Winreason_Stalemate"] = "stalemate reason", ["Winpanel_WinningCapture"] = "taken by %s1", ["TF_Arena_PlayingTo"] = "to %s1",
        ["TF_Arena_FlawlessVictory"] = "flawless", ["TF_Arena_ProTip"] = "tip", ["TF_Arena_Careful"] = "careful", ["TF_Arena_SitOut"] = "sit out",
        ["TF_Arena_Welcome"] = "welcome", ["TF_Arena_NoPlayers"] = "no players",
    };
}
