using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CTFHudMannVsMachineScoreboard` (tf_hud_mann_vs_machine_scoreboard.cpp), B1235.</summary>
/// <remarks>At 640 by 480, so that one of the `.res` is one pixel.</remarks>
public sealed class TfHudMannVsMachineScoreboardConformanceTests
{
    private const int Running = 4, BetweenRounds = 10;

    /// <summary>Until the server says a mission there is none to name, not a file of no name (:647).</summary>
    [Test]
    public void Update_BeforeAMissionIsSaid_NamesNone()
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with { Wave = state.Wave! with { PopFile = string.Empty } });

        VguiPanel difficulty = board.FindChildByName("DifficultyContainer")!;
        (board.DialogVariable("popfile"), difficulty.Visible).ShouldBe((null, true));
    }

    /// <summary>The defenders alone (:297-311), in the order of their slots; the host has whoever has no team yet among them.</summary>
    [Test]
    public void Update_TheList_IsTheDefendersBySlot()
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with
        {
            ScoreboardPlayers =
            [
                Player(2) with { TotalScore = 1 }, Player(3) with { Team = SceneTeams.Blu }, Player(4) with { TotalScore = 9 },
                Player(5) with { Connected = false, Valid = true }, Player(6) with { Team = SceneTeams.Spectator },
            ],
        });

        board.Players.ItemsInPaintOrder().Select(item => board.Players.GetItemData(item)!["playerIndex"]).ShouldBe(["2", "4"]);
    }

    /// <summary>What he did in all waves, with commas; support counts a bonus point as 25 (:412-431).</summary>
    [Test]
    public void Update_ARow_IsWhatHeDid()
    {
        SceneScoreStats stats = new(1234567, 1000, 2000, 3, 200, 30, 450, 2);

        Row(Player(2) with { TotalScore = 999, Ping = 31, Stats = stats }, ["name", "score", "damage", "tank", "healing", "support", "credits", "ping"])
            .ShouldBe(["Nemo", "999", "1,234,567", "2,000", "3", "1,280", "450", "31"]);
        Row(Player(2) with { Ping = 0 }, ["ping"]).ShouldBe([string.Empty]);
        Row(Player(7), ["ping"]).ShouldBe(["#TF_Scoreboard_Bot"], "a bot's is asked before its ping");
    }

    /// <summary>
    /// His class' picture, the dark one once he is dead, with a skull before his name; a dead recorder has the class he comes back as (:313-347, :371-381).
    /// </summary>
    [TestCase(2, 3, true, 0, "0", "vgui/../hud/leaderboard_class_soldier")]
    [TestCase(2, 9, false, 0, "1", "vgui/../hud/leaderboard_class_engineer_d")]
    [TestCase(1, 3, false, 5, "1", "vgui/../hud/leaderboard_class_medic_d")]
    [TestCase(1, 3, false, 12, "1", "vgui/../hud/leaderboard_class_soldier_d", Description = "a random class is not known yet")]
    [TestCase(1, 3, true, 5, "0", "vgui/../hud/leaderboard_class_soldier")]
    [TestCase(2, 0, true, 0, "0", null)]
    public void Update_ARowsPictures_AreHisClassAndHisDeath(int slot, int playerClass, bool alive, int desired, string avatar, string? picture)
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with { DesiredPlayerClass = desired, ScoreboardPlayers = [Player(slot) with { PlayerClass = playerClass, Alive = alive }] });
        int item = board.Players.ItemsInPaintOrder().Single();
        IReadOnlyDictionary<string, string> row = board.Players.GetItemData(item)!;
        int at = int.Parse(row["class"], System.Globalization.CultureInfo.InvariantCulture);

        row["avatar"].ShouldBe(avatar);
        (at == 0 ? null : board.Players.ImageList[at].Material).ShouldBe(picture);
        board.Players.ImageList[1].Material.ShouldBe("vgui/../hud/leaderboard_dead");
        board.Players.GetItemFgColor(item).ShouldBe(alive ? ((byte)255, (byte)64, (byte)64, (byte)255) : ((byte)117, (byte)107, (byte)94, (byte)255));
    }

    /// <summary>`tf_scoreboard_alt_class_icons` has the orange ones.</summary>
    [Test]
    public void Update_WithTheOtherIcons_HasThem()
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with { ConVars = TestConVars.Of(("tf_scoreboard_alt_class_icons", "1")), ScoreboardPlayers = [Player(2) with { PlayerClass = 1, Alive = false }] });

        string at = board.Players.GetItemData(board.Players.ItemsInPaintOrder().Single())!["class"];
        board.Players.ImageList[int.Parse(at, System.Globalization.CultureInfo.InvariantCulture)].Material.ShouldBe("vgui/class_icons/class_icon_orange_scout_d");
    }

    /// <summary>
    /// During a wave its own credits, between waves the last one's, beside the whole game's (:493-541). The spending of the whole game adds the wave named to
    /// all before it, between waves the coming one's (:553-577).
    /// </summary>
    [TestCase(false, "Wave 3", "10 20 3 F", "7 8 9", "107 108 109")]
    [TestCase(true, "Wave 2", "90 10 1 B", "4 5 6", "107 108 109")]
    public void Update_TheCredits_AreOfTheWaveAndTheGame(bool between, string header, string wave, string spent, string all)
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with
        {
            RoundState = between ? BetweenRounds : Running,
            Wave = state.Wave! with
            {
                Count = 3, BetweenWaves = between,
                Stats = new SceneWaveStats(2, new SceneWaveCredits(30, 10, 3), new SceneWaveCredits(100, 90, 1), new SceneWaveCredits(870, 900, 0), 0),
                Spending = new SceneWaveSpending(2, new SceneSpending(8, 9, 7), new SceneSpending(5, 6, 4), new SceneSpending(100, 100, 100)),
            },
        });

        Text(board, "PreviousWaveCreditInfoPanel", "header").ShouldBe(header);
        Text(board, "PreviousWaveCreditInfoPanel", "creditscollected", "creditsmissed", "creditbonus", "rating").ShouldBe(wave);
        Text(board, "TotalGameCreditInfoPanel", "creditscollected", "creditsmissed", "creditbonus", "rating").ShouldBe("1000 0 4 A+");
        Text(board, "PreviousWaveCreditSpendPanel", "upgrades", "buybacks", "bottles").ShouldBe(spent);
        Text(board, "TotalGameCreditSpendPanel", "upgrades", "buybacks", "bottles").ShouldBe(all);
    }

    /// <summary>No rating before the first wave, and none where nothing fell (:604-609).</summary>
    [TestCase(1, BetweenRounds, 100, "")]
    [TestCase(1, Running, 100, "A+")]
    [TestCase(2, BetweenRounds, 100, "A+")]
    [TestCase(2, Running, 0, "")]
    public void Update_TheRating_IsBlankWhereThereIsNothingToRate(int count, int round, int fell, string rating)
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with
        {
            RoundState = round,
            Wave = state.Wave! with { Count = count, Stats = new SceneWaveStats(count - 1, new SceneWaveCredits(fell, fell, 0), default, default, 0) },
        });

        Text(board, "TotalGameCreditInfoPanel", "rating").ShouldBe(rating);
        Text(board, "TotalGameCreditInfoPanel", "ratingshadow").ShouldBe(rating);
    }

    /// <summary>The progress toward a refund shows only where refunds are earned (:565-590).</summary>
    [TestCase("0", "1", false)]
    [TestCase("3", "0", false)]
    [TestCase("3", "1", true)]
    public void Update_TheRefundsProgress_ShowsWhereTheyAreEarned(string limit, string enabled, bool shown)
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with
        {
            ConVars = TestConVars.Of(("tf_mvm_respec_limit", limit), ("tf_mvm_respec_enabled", enabled), ("tf_mvm_respec_credit_goal", "1500")),
            Wave = state.Wave! with { Stats = default(SceneWaveStats) with { ForRespec = 750 } },
        });

        TfExLabel label = (TfExLabel)((VguiEditablePanel)board.FindChildByName("CreditStatsContainer")!).FindChildByName("RespecStatusLabel")!;
        label.Visible.ShouldBe(shown);

        if (shown)
        {
            label.Text.ShouldBe("750 of 1500");
        }
    }

    /// <summary>
    /// One of TF2's own missions has its name, its kind and how hard it is; any other the name of its file, in capitals as `GetMapDisplayName` has it, and
    /// nothing of how hard (:657-691).
    /// </summary>
    [TestCase("scripts/population/mvm_decoy_advanced.pop", "Disk Deletion (Invasion)", true)]
    [TestCase("scripts/population/mvm_nowhere.pop", "NOWHERE", false)]
    public void Update_TheMission_IsNamed(string popFile, string name, bool known)
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with { Wave = state.Wave! with { PopFile = popFile } });

        VguiEditablePanel difficulty = (VguiEditablePanel)board.FindChildByName("DifficultyContainer")!;
        (board.DialogVariable("popfile"), difficulty.Visible).ShouldBe((name, known));
        difficulty.DialogVariable("difficultyvalue").ShouldBe(known ? "Advanced" : string.Empty);
    }

    /// <summary>The scoreboard loads its `.res` for the mode (tf_clientscoreboard.cpp:310-316), and the wave's board is whole at once.</summary>
    [Test]
    public void ShowPanel_InMannVsMachine_LoadsItsBoard()
    {
        HudViewport viewport = Viewport();
        TfClientScoreBoardDialog dialog = new(viewport) { Visible = false };
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        (dialog.MannVsMachine.Visible, dialog.PlayerListRed.Visible).ShouldBe((false, true));
        (dialog.X, dialog.Wide, dialog.Tall, dialog.GetInt("class_width")).ShouldBe((20, 600, 448, 15), "the board's own block is `PANEL_SCOREBOARD`'s");

        dialog.ShowPanel(false, State());
        (dialog.MannVsMachine.Visible, dialog.PlayerListRed.Visible).ShouldBe((true, false));
        dialog.MannVsMachine.FindChildByName("WaveStatusPanel").ShouldBeOfType<TfWaveStatusPanel>().FindChildByName("WaveCountLabel").ShouldNotBeNull();

        dialog.ShowPanel(false, State() with { Rules = new SceneGameRules(false, 0, false) });
        (dialog.MannVsMachine.Visible, dialog.PlayerListRed.Visible).ShouldBe((false, true));
    }

    /// <summary>Outside the mode it is left alone (:186-191).</summary>
    [Test]
    public void Update_OutsideTheMode_IsNothing()
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();

        board.Update(state with { Rules = new SceneGameRules(false, 0, false), ScoreboardPlayers = [Player(2)] });
        board.Update(state with { Wave = null, ScoreboardPlayers = [Player(2)] });

        board.Players.ItemCount.ShouldBe(0);
    }

    private static SceneScoreboardPlayer Player(int slot) => new(slot) { Connected = true, Valid = true, Team = SceneTeams.Red, Alive = true, PlayerClass = 3 };

    private static string[] Row(SceneScoreboardPlayer player, string[] columns)
    {
        (TfHudMannVsMachineScoreboard board, HudState state) = Built();
        board.Update(state with { ScoreboardPlayers = [player] });
        IReadOnlyDictionary<string, string> row = board.Players.GetItemData(board.Players.ItemsInPaintOrder().Single())!;
        return [.. columns.Select(column => row[column])];
    }

    private static string Text(TfHudMannVsMachineScoreboard board, string panel, params string[] variables)
    {
        VguiEditablePanel credits = (VguiEditablePanel)board.FindChildByName("CreditStatsContainer")!;
        VguiEditablePanel found = (VguiEditablePanel)credits.FindChildByName(panel)!;
        return string.Join(' ', variables.Select(found.DialogVariable));
    }

    private static HudState State() => new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 1, Alive: true)
    {
        LocalIndex = 1,
        Team = SceneTeams.Red,
        RoundState = Running,
        Rules = new SceneGameRules(true, 0, false),
        Names = new Dictionary<int, string> { [2] = "Nemo" },
        Roster = new Dictionary<int, PlayerInfo> { [6] = new PlayerInfo("Bot", 9, "BOT", 7, true, false) },
        Wave = new SceneWave([], 5, 8, 40, BetweenWaves: false, 0),
    };

    private static (TfHudMannVsMachineScoreboard Board, HudState State) Built()
    {
        HudViewport viewport = Viewport();
        TfHudMannVsMachineScoreboard board = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        return (board, State());
    }

    private static HudViewport Viewport()
    {
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/Scoreboard.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "scores" { "ControlName" "CTFClientScoreBoardDialog" "fieldName" "scoreinfo" "xpos" "20" "wide" "600" "tall" "448" "class_width" "15" }
                    "RedPlayerList" { "ControlName" "SectionedListPanel" "wide" "310" "tall" "280" "visible" "1" "if_mvm" { "visible" "0" } }
                    "MvMScoreboard" { "ControlName" "CTFHudMannVsMachineScoreboard" "wide" "640" "tall" "480" "visible" "0" "if_mvm" { "visible" "1" } }
                }
                """),
            ["resource/UI/MvMScoreboard.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "WaveStatusPanel" { "ControlName" "CWaveStatusPanel" "fieldName" "WaveStatusPanel" "wide" "600" "tall" "67" "visible" "1" "verbose" "1" }
                    "DifficultyContainer" { "ControlName" "EditablePanel" "wide" "150" "tall" "20" "visible" "1" }
                    "MvMPlayerList" { "ControlName" "SectionedListPanel" "wide" "530" "tall" "150" "visible" "1" "linespacing" "22" }
                    "CreditStatsContainer"
                    {
                        "ControlName" "EditablePanel" "wide" "400" "tall" "205" "visible" "1"
                        "PreviousWaveCreditInfoPanel" { "ControlName" "CCreditDisplayPanel" "fieldName" "PreviousWaveCreditInfoPanel" "wide" "200" "tall" "60" }
                        "TotalGameCreditInfoPanel" { "ControlName" "CCreditDisplayPanel" "fieldName" "TotalGameCreditInfoPanel" "wide" "200" "tall" "60" }
                        "PreviousWaveCreditSpendPanel" { "ControlName" "CCreditSpendPanel" "fieldName" "PreviousWaveCreditSpendPanel" "wide" "200" "tall" "60" }
                        "TotalGameCreditSpendPanel" { "ControlName" "CCreditSpendPanel" "fieldName" "TotalGameCreditSpendPanel" "wide" "200" "tall" "60" }
                        "RespecStatusLabel" { "ControlName" "CExLabel" "fieldName" "RespecStatusLabel" "wide" "275" "tall" "20" }
                    }
                }
                """),
            ["resource/UI/WaveStatusPanel.res"] = Encoding.UTF8.GetBytes("R { \"WaveCountLabel\" { \"ControlName\" \"CExLabel\" \"fieldName\" \"WaveCountLabel\" \"wide\" \"100\" \"tall\" \"20\" } }"),
            ["resource/UI/MvMCreditSubPanel.res"] = Encoding.UTF8.GetBytes("R { }"),
            ["resource/UI/MvMCreditSpendPanel.res"] = Encoding.UTF8.GetBytes("R { }"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
            Localize = static token => token switch
            {
                "TF_PVE_WaveCount" => "Wave %s1",
                "TF_PVE_RespecsProgress" => "%s1 of %s2",
                "TF_MVM_Challenge" => "Disk Deletion",
                "TF_MVM_Kind" => "Invasion",
                "TF_MvM_Advanced" => "Advanced",
                _ => null,
            },
        };

        return new HudViewport
        {
            Wide = 640, Tall = 480, Context = context,
            Items = ItemSchema.Read(Encoding.UTF8.GetBytes("""
                "items_game"
                {
                    "mvm_maps"
                    {
                        "mvm_decoy"
                        {
                            "display_name" "#Map"
                            "missions" { "mvm_decoy_advanced" { "display_name" "#TF_MVM_Challenge" "mode" "#TF_MVM_Kind" "difficulty" "advanced" } }
                        }
                    }
                }
                """)),
        };
    }
}
