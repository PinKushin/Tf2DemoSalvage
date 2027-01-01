using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudTeamGoal` and `CHudTeamSwitch` (tf_hud_teamgoal.cpp, tf_hud_teamswitch.cpp), B1309.</summary>
public sealed class TfHudTeamGoalConformanceTests
{
    private const string Res =
        "R { SwitchLabel { ControlName Label ypos 25 visible 1 } GoalLabel { ControlName Label ypos 40 } GoalImage { ControlName CTFImagePanel } BalanceLabel { ControlName Label } }";

    /// <summary>Fifteen seconds from the start of a round, once, and again in the next (:102-158).</summary>
    [Test]
    public void ShouldDraw_AsARoundBegins_IsTrueForFifteenSeconds()
    {
        (TfHudTeamGoal goal, _) = Built();
        goal.ShouldDraw(State(10f, round: HudState.RoundStatePregame)).ShouldBeFalse();
        goal.ShouldDraw(State(11f, round: HudState.RoundStatePreround)).ShouldBeTrue();
        goal.ShouldDraw(State(26f)).ShouldBeTrue();
        goal.ShouldDraw(State(26.1f)).ShouldBeFalse();
        goal.ShouldDraw(State(60f)).ShouldBeFalse();
        goal.ShouldDraw(State(61f, round: HudState.RoundStateTeamWin)).ShouldBeFalse();
        goal.ShouldDraw(State(70f)).ShouldBeTrue();

        // One who dies and is back within them has them anew, since it is seen anew (:127-144).
        goal.ShouldDraw(State(80f) with { Alive = false }).ShouldBeFalse();
        goal.ShouldDraw(State(84f)).ShouldBeTrue();
        goal.ShouldDraw(State(98f)).ShouldBeTrue();
        goal.ShouldDraw(State(99.1f)).ShouldBeFalse();
    }

    /// <summary>Who has none: one of no team, in a tournament that is no casual match, without a goal, or on the map more than fifteen times (:107, :122, :135).</summary>
    [TestCase("", true)]
    [TestCase("spectator", false)]
    [TestCase("tournament", false)]
    [TestCase("casual", true)]
    [TestCase("none", false)]
    [TestCase("viewed 15", true)]
    [TestCase("viewed 16", false)]
    [TestCase("setup", true)]
    [TestCase("setup in training", false)]
    [TestCase("hidden", false)]
    public void ShouldDraw_WhoHasOne_IsAsItsRulesSay(string what, bool shows)
    {
        ArgumentNullException.ThrowIfNull(what);
        (TfHudTeamGoal goal, _) = Built(what.StartsWith("viewed", StringComparison.Ordinal) ? what[7..] : null);
        HudState state = State(10f);
        goal.ShouldDraw(what switch
        {
            "spectator" => state with { Team = SceneTeams.Spectator },
            "tournament" => state with { ConVars = new HudConVars(static name => name == "mp_tournament" ? "1" : null) },
            "casual" => state with { ConVars = new HudConVars(static name => name == "mp_tournament" ? "1" : null), Rules = state.Rules with { MatchGroup = 7 } },
            "none" => state with { Rules = state.Rules with { TeamGoals = (string.Empty, "x") } },
            "setup" => state with { RoundState = HudState.RoundStatePregame, Rules = state.Rules with { Setup = true } },
            "setup in training" => state with { RoundState = HudState.RoundStatePregame, Rules = state.Rules with { Setup = true, InTraining = true } },
            "hidden" => state with { HideHud = HudVisibility.HideMiscStatus },
            _ => state,
        }).ShouldBe(shows);
    }

    /// <summary>His team's goal in the game's words, the icon of what it does, and where the teams have changed sides that too, else the goal in its place (:177-247).</summary>
    [TestCase(0, false, "../hud/hud_icon_capture", 25)]
    [TestCase(1, false, "../hud/hud_icon_defend", 25)]
    [TestCase(2, true, "../hud/hud_icon_attack", 40)]
    public void SetupGoalPanel_HisTeams_SaysWhatItHasToDo(int role, bool switched, string icon, int y)
    {
        (TfHudTeamGoal goal, _) = Built();
        HudState state = State(10f, role: role);
        goal.ShouldDraw(state with { Rules = state.Rules with { SwitchedTeams = switched } }).ShouldBeTrue();
        VguiLabel says = Label(goal, "GoalLabel"), turn = Label(goal, "SwitchLabel");
        (says.Text, says.Y, turn.Visible).ShouldBe(("Take it", y, switched));
        ((TfImagePanel)goal.FindChildByName("GoalImage")!).ImageName.ShouldBe(icon);
        turn.Text.ShouldBe(switched ? "Now attack" : turn.Text);
    }

    /// <summary>The map's goal is looked up with its `#` or without, and is its own words where the game does not know it (:181-189): that of `cp_granary` has no `#` (B1365).</summary>
    [TestCase("#Goal", "Take it")]
    [TestCase("Goal", "Take it")]
    [TestCase("Hold the hill", "Hold the hill")]
    public void SetupGoalPanel_AGoalByAnyName_IsLookedUp(string goal, string says)
    {
        (TfHudTeamGoal panel, _) = Built();
        HudState state = State(10f);

        panel.ShouldDraw(state with { Rules = state.Rules with { TeamGoals = (goal, "x") } }).ShouldBeTrue();

        Label(panel, "GoalLabel").Text.ShouldBe(says);
    }

    /// <summary>Put on the other team he is told so for ten seconds, and what to do only after (:84-100, tf_hud_teamgoal.cpp:148); another's move is not his.</summary>
    [Test]
    public void TeamSwitch_ToEvenTheTeams_ComesBeforeTheGoal()
    {
        (TfHudTeamGoal goal, TfHudTeamSwitch turn) = Built();
        turn.HandleGameEvent(Balanced(2, SceneTeams.Red), State(10f));
        turn.ShouldDraw(State(10f)).ShouldBeFalse();
        turn.HandleGameEvent(Balanced(1, SceneTeams.Red), State(10f));
        turn.ShouldDraw(State(20f)).ShouldBeTrue();
        Label(turn, "BalanceLabel").Text.ShouldBe("You are RED");
        goal.ShouldDraw(State(10f)).ShouldBeFalse();
        goal.ShouldDraw(State(20f)).ShouldBeFalse();
        turn.ShouldDraw(State(20.1f)).ShouldBeFalse();
        goal.ShouldDraw(State(20.1f)).ShouldBeTrue();
        goal.ShouldDraw(State(35f)).ShouldBeTrue();
        goal.ShouldDraw(State(35.2f)).ShouldBeFalse();

        turn.HandleGameEvent(Balanced(1, SceneTeams.Red), State(40f, role: 2));
        Label(turn, "BalanceLabel").Text.ShouldBe("Now attack");
        turn.Reset();
        turn.ShouldDraw(State(40f)).ShouldBeFalse();
    }

    private static SceneGameEvent Balanced(int player, int team) =>
        new(1, TfHudTeamSwitch.Tells, new Dictionary<string, object?> { ["player"] = player, ["team"] = team }, new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 0 };

    private static VguiLabel Label(VguiEditablePanel panel, string name) => (VguiLabel)panel.FindChildByName(name)!;

    private static HudState State(float now, int round = HudState.RoundStateRunning, int role = 0) =>
        new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: now, Team: SceneTeams.Red, LocalIndex: 1, LevelBaseName: "cp_test")
        {
            RoundState = round, Teams = [new SceneTeam(SceneTeams.Red) { Role = role }],
            Rules = SceneGameRules.Unsent with { Present = true, TeamGoals = ("#Goal", "x") },
        };

    private static (TfHudTeamGoal Goal, TfHudTeamSwitch Switch) Built(string? views = null)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        HudViewport viewport = new()
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(),
                Localize = static token => token switch
                {
                    "Goal" => "Take it", "TF_teamswitch_attackers" => "Now attack", "TF_teamswitch_red" => "You are RED", _ => null,
                },
                Read = name => name switch
                {
                    "media/viewed.res" => views is null ? null : Encoding.UTF8.GetBytes($"viewed.res {{ CP_Test {{ viewed {views} }} }}"),
                    _ => Encoding.UTF8.GetBytes(Res),
                },
            },
        };
        TfHudTeamSwitch turn = new(viewport);
        TfHudTeamGoal goal = new(viewport, turn);
        VguiLayout.SolveTraverse(viewport, viewport.Context, forceApplySchemeSettings: true);
        return (goal, turn);
    }
}
