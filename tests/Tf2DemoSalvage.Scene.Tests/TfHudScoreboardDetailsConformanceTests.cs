using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What `CTFClientScoreBoardDialog` shows besides its lists (tf_clientscoreboard.cpp), B1235.</summary>
/// <remarks>At 640 by 480, so that one of the `.res` is one pixel.</remarks>
public sealed class TfHudScoreboardDetailsConformanceTests
{
    private static readonly (byte, byte, byte, byte) Green = (0, 255, 0, 255), White = (255, 255, 255, 255);

    /// <summary>While it is up every element in "global" is hidden, whatever its priority (:437-441, hud.cpp:1121); not over the match summary (:404).</summary>
    [Test]
    public void ShowPanel_HidesTheRestOfTheHud_AndGivesItBack()
    {
        (HudViewport viewport, TfClientScoreBoardDialog board, HudState state) = Built();
        Element element = new(viewport);
        bool Drawn() => ((IHudElement)element).ShouldDraw(state);

        Drawn().ShouldBeTrue();
        board.ShowPanel(true, state);
        (board.Visible, Drawn()).ShouldBe((true, false));
        board.ShowPanel(false, state);
        (board.Visible, Drawn()).ShouldBe((false, true));

        board.ShowPanel(true, state with { Rules = state.Rules with { ShowMatchSummary = true } });
        (board.Visible, Drawn()).ShouldBe((false, true));
    }

    /// <summary>A layout hides it, though its file shows it (:363); `ShowPanel` opens it.</summary>
    [Test]
    public void ApplySchemeSettings_WhatTheFileShows_IsHidden()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Visible.ShouldBeFalse();

        board.ShowPanel(true, state);
        board.Visible.ShouldBeTrue();
    }

    /// <summary>The teams' emblems, or with premade parties their leaders' frames; neither in Mann vs. Machine (:1046-1061).</summary>
    [TestCase(0, 0, false, true, false)]
    [TestCase(3, 4, false, false, true)]
    [TestCase(3, 0, false, true, false)]
    [TestCase(0, 0, true, false, false)]
    public void Update_TheTeams_HaveTheirEmblemOrTheirLeader(int red, int blue, bool mannVsMachine, bool emblems, bool leaders)
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state with { Rules = new SceneGameRules(mannVsMachine, 0, false) { PartyLeaderRed = red, PartyLeaderBlue = blue } });

        foreach (string team in (string[])["Red", "Blue"])
        {
            (board.FindChildByName(team + "TeamImage")!.Visible, board.FindChildByName(team + "LeaderAvatarBG")!.Visible).ShouldBe((emblems, leaders));
        }
    }

    /// <summary>`MoveToCenterOfScreen` (clientscoreboarddialog.cpp:580), over the `.res`' own place.</summary>
    [Test]
    public void Update_ItsPlace_IsTheMiddleOfTheScreen()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state);

        (board.X, board.Y).ShouldBe((20, 16));
    }

    /// <summary>The recorder's numbers, green where there is one and white at 0; his name and the line in his team's color (:1880-1971).</summary>
    [Test]
    public void Update_TheRecorder_HasHisNumbersInTheirColors()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state);

        board.LocalPlayerStats.Visible.ShouldBeTrue();
        board.LocalPlayerDuelStats.Visible.ShouldBeFalse();
        string[] names = ["Kills", "Deaths", "Assists", "Destruction", "Captures", "Defenses", "Domination", "Revenge", "Healing", "Invuln", "Teleports", "Headshots", "Backstabs", "Bonus", "Support", "Damage"];
        names.Select(name => Label(board.LocalPlayerStats, name).Text).ShouldBe(
            ["21", "0", "11", "5", "1", "2", "3", "4", "8", "9", "10", "6", "7", "12", "56", "400"]);
        (Label(board.LocalPlayerStats, "Kills").FgColor, Label(board.LocalPlayerStats, "Deaths").FgColor).ShouldBe((Green, White));
        (Label(board, "PlayerNameLabel").Text, Label(board, "PlayerNameLabel").FgColor).ShouldBe(("Nemo", ((byte)153, (byte)204, (byte)255, (byte)255)));
        ((VguiImagePanel)board.FindChildByName("HorizontalLine")!).FillColor.ShouldBe(((byte)153, (byte)204, (byte)255, (byte)255));
    }

    /// <summary>SourceTV has no numbers of its own, only its name (:1855-1862); one not connected has nothing (:1848).</summary>
    [TestCase(true, true, "Nemo")]
    [TestCase(false, false, "")]
    public void Update_WithNoRecorder_HasNoNumbers(bool sourceTv, bool connected, string name)
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state with { IsHltv = sourceTv, ScoreboardPlayers = [Player(2) with { Connected = connected, Valid = true }] });

        board.LocalPlayerStats.Visible.ShouldBeFalse();
        Label(board, "PlayerNameLabel").Text.ShouldBe(name);
    }

    /// <summary>The picture of the class he asked for, where he has a team and has asked (:1974-2028), kept until the board is opened anew.</summary>
    [Test]
    public void Update_HisClass_IsShownAsTheBoardOpened()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state);
        (board.ClassImage.Visible, board.ClassImage.ImageName).ShouldBe((true, "../hud/class_soldierblue"));

        HudState medic = state with { DesiredPlayerClass = 5 };
        board.Update(medic);
        board.ClassImage.ImageName.ShouldBe("../hud/class_soldierblue");

        board.ShowPanel(true, medic);
        board.Update(medic);
        board.ClassImage.ImageName.ShouldBe("../hud/class_medicblue");

        board.ShowPanel(false, medic);
        board.ShowPanel(true, medic);
        board.Update(medic with { DesiredPlayerClass = 0 });
        board.ClassImage.Visible.ShouldBeFalse();
    }

    /// <summary>The server by name and the map (:2270-2286).</summary>
    [Test]
    public void Update_TheServer_IsNamed()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state);
        Texts(board, "ServerLabelNew", "MapName").ShouldBe(["Server: The Box", "DECOY"]);

        board.Update(state with { ServerName = null });
        Texts(board, "ServerLabelNew").ShouldBe([string.Empty]);
    }

    /// <summary>What is left of `mp_timelimit` (:2031-2114).</summary>
    [TestCase(0, 0f, "none long", "none")]
    [TestCase(30, 1000f, "end long", "end")]
    [TestCase(30, 995.5f, "00:04 long", "00:04")]
    [TestCase(30, 125f, "14:35 long", "14:35")]
    [TestCase(90, 0f, "1:16:40 long", "1:16:40")]
    public void Update_TheTimeLeft_IsWhatTheMapHas(int limit, float now, string longText, string shortText)
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state with
        {
            CurTime = now, ConVars = TestConVars.Of(("mp_timelimit", limit.ToString(System.Globalization.CultureInfo.InvariantCulture))),
            Rules = state.Rules with { MapResetTime = -800f },
        });

        Texts(board, "ServerTimeLeft", "ServerTimeLeftValue").ShouldBe([longText, shortText]);
    }

    /// <summary>Who has no team, and a coach apart; in Mann vs. Machine no bot (:1646-1705, :2234-2265).</summary>
    [Test]
    public void Update_WhoWatches_IsNamed()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        SceneScoreboardPlayer[] players = [Player(2), Player(3) with { Team = 1 }, Player(6) with { Team = null }, Player(7) with { Team = 1, Connected = false, Valid = true }];

        string With(HudState shown)
        {
            board.Update(shown);
            return Texts(board, "Spectators").Single();
        }

        With(state with { ScoreboardPlayers = [Player(2)] }).ShouldBe(string.Empty);
        With(state with { ScoreboardPlayers = players }).ShouldBe("2 spectators: Dory, Bot");
        With(state with { ScoreboardPlayers = players, Rules = new SceneGameRules(true, 0, false) }).ShouldBe("1 spectator: Dory");
        With(state with { ScoreboardPlayers = [Player(2) with { Team = 1 }, Player(3) with { Team = 1 }], Coaching = true, Student = 3 })
            .ShouldBe("1 coach: Nemo. 1 spectator: Dory");
    }

    /// <summary>In an arena who waits for a place is apart from who only watches (:1714-1775, :2247-2253).</summary>
    [Test]
    public void Update_InAnArena_WhoWaitsIsApart()
    {
        (_, TfClientScoreBoardDialog board, HudState state) = Built();
        board.Update(state with
        {
            Rules = state.Rules with { GameType = SceneGameRules.GameTypeArena },
            ScoreboardPlayers = [Player(2) with { Team = 1 }, Player(3) with { ArenaSpectator = true }, Player(6) with { Team = 1, PlayerClass = 0 }],
        });

        Texts(board, "Spectators", "SpectatorsInQueue").ShouldBe(["1 spectator: Dory", "1 waits: Nemo"]);
    }

    private static TfExLabel Label(VguiPanel panel, string name) => panel.FindChildByName(name).ShouldBeOfType<TfExLabel>();

    private static string[] Texts(TfClientScoreBoardDialog board, params string[] names) => [.. names.Select(name => Label(board, name).Text)];

    private static SceneScoreboardPlayer Player(int slot) => new(slot)
    {
        Connected = true, Valid = true, Alive = true, Team = SceneTeams.Blu, PlayerClass = 3, Score = 21,
        Stats = new SceneScoreStats(400, 1, 0, 0, 2, 3, 0, 2),
    };

    private static (HudViewport Viewport, TfClientScoreBoardDialog Board, HudState State) Built()
    {
        string labels = string.Concat(
            new[]
            {
                ("PlayerNameLabel", "%playername%"), ("ServerLabelNew", "%server%"), ("MapName", "%mapname%"), ("Spectators", "%spectators%"),
                ("SpectatorsInQueue", "%waitingtoplay%"), ("ServerTimeLeft", "%servertimeleft%"), ("ServerTimeLeftValue", "%servertime%"),
            }.Select(static label => Block(label.Item1, label.Item2)));
        string numbers = string.Concat(
            new[]
            {
                ("Kills", "%kills%"), ("Deaths", "%deaths%"), ("Assists", "%assists%"), ("Destruction", "%destruction%"), ("Captures", "%captures%"),
                ("Defenses", "%defenses%"), ("Domination", "%dominations%"), ("Revenge", "%Revenge%"), ("Healing", "%healing%"), ("Invuln", "%invulns%"),
                ("Teleports", "%teleports%"), ("Headshots", "%headshots%"), ("Backstabs", "%backstabs%"), ("Bonus", "%bonus%"), ("Support", "%support%"),
                ("Damage", "%damage%"),
            }.Select(static label => Block(label.Item1, label.Item2)));
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/Scoreboard.res"] = Encoding.UTF8.GetBytes(
                "R { \"scores\" { \"ControlName\" \"CTFClientScoreBoardDialog\" \"xpos\" \"3\" \"ypos\" \"31\" \"wide\" \"600\" \"tall\" \"448\" \"visible\" \"1\" }"
                + string.Concat(((string[])["RedTeamImage", "BlueTeamImage"]).Select(static name => $" \"{name}\" {{ \"ControlName\" \"ImagePanel\" \"fieldName\" \"{name}\" \"visible\" \"1\" }}"))
                + string.Concat(((string[])["RedLeaderAvatarBG", "BlueLeaderAvatarBG"]).Select(static name => $" \"{name}\" {{ \"ControlName\" \"EditablePanel\" \"fieldName\" \"{name}\" \"visible\" \"0\" }}"))
                + " \"LocalPlayerStatsPanel\" { \"ControlName\" \"EditablePanel\" \"wide\" \"600\" \"tall\" \"100\" \"visible\" \"1\" " + numbers + " }" + labels + " }"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
            Localize = static token => token switch
            {
                "Scoreboard_Server" => "Server: %s1",
                "Scoreboard_NoTimeLimit" => "none long",
                "Scoreboard_NoTimeLimitNew" => "none",
                "Scoreboard_ChangeOnRoundEnd" => "end long",
                "Scoreboard_ChangeOnRoundEndNew" => "end",
                "Scoreboard_TimeLeftNoHours" => "%s1:%s2 long",
                "Scoreboard_TimeLeftNoHoursNew" => "%s1:%s2",
                "Scoreboard_TimeLeft" => "%s1:%s2:%s3 long",
                "Scoreboard_TimeLeftNew" => "%s1:%s2:%s3",
                "ScoreBoard_Spectator" => "%s1 spectator: %s2",
                "ScoreBoard_Spectators" => "%s1 spectators: %s2",
                "ScoreBoard_Coach" => "%s1 coach: %s2",
                "TF_Arena_ScoreBoard_Spectator" => "%s1 waits: %s2",
                _ => null,
            },
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };
        TfClientScoreBoardDialog board = new(viewport) { Visible = false };
        VguiLayout.SolveTraverse(viewport, context, forceApplySchemeSettings: true);
        VguiLayout.SolveTraverse(viewport, context, forceApplySchemeSettings: true);

        HudState state = new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, LocalIndex: 2, DesiredPlayerClass: 3)
        {
            Names = new Dictionary<int, string> { [2] = "Nemo", [3] = "Dory", [6] = "Bot", [7] = "Gone" },
            Roster = new Dictionary<int, PlayerInfo> { [5] = new PlayerInfo("Bot", 9, "BOT", 6, true, false) },
            Players = [new ScenePlayer(2, 0f, 0f, 0f, SceneTeams.Blu, 200, 3)],
            ScoreboardPlayers = [Player(2)],
            Score = new SceneLocalScore(1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12),
            ServerName = "The Box",
            LevelName = "mvm_decoy",
        };
        return (viewport, board, state);

        static string Block(string name, string text) =>
            $" \"{name}\" {{ \"ControlName\" \"CExLabel\" \"fieldName\" \"{name}\" \"labelText\" \"{text}\" \"wide\" \"200\" \"tall\" \"20\" \"visible\" \"1\" }}";
    }

    private sealed class Element(HudViewport viewport) : VguiPanel(viewport, "Element"), IHudElement
    {
        public int HiddenBits => 0;

        public int RenderGroupPriority => int.MaxValue;
    }
}
