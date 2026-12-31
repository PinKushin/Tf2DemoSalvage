using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudTeamGoalTournament` (tf_hud_teamgoal_tournament.cpp), B1309.</summary>
/// <remarks>RED defends and got two of three points in 83 seconds, BLU attacks and has none; the recorder is of BLU; the timer is entity 42; the round began at 9.</remarks>
public sealed class TfHudTeamGoalTournamentConformanceTests
{
    private const int Red = SceneTeams.Red, Blu = SceneTeams.Blu;

    private static readonly Dictionary<string, string> Words = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["TF_RedTeam_Name"] = "RED", ["TF_BlueTeam_Name"] = "BLU", ["Tournament_StopWatch_Point"] = "point", ["Tournament_StopWatch_Points"] = "points",
        ["Tournament_WinConditionsMinute"] = "minute", ["Tournament_WinConditionsMinutes"] = "minutes", ["Tournament_WinConditionsSecond"] = "second",
        ["Tournament_WinConditionsSeconds"] = "seconds", ["Tournament_StopWatch_LabelDefender"] = "stop %s1", ["Tournament_StopWatch_TimeVictory"] = "beat %s1's time",
        ["Tournament_StopWatch_AttackerScore"] = "beat %s1's score", ["Tournament_StopWatch_GoalTextPoints"] = "%s1 got none, %s2 wins by \u00031 point\u0001!",
        ["Tournament_StopWatch_GoalTextPointsAndTime"] = "%s1 got \u0003%s2\u0001 in \u0003%s3\u0001. %s4: \u0003%s5\u0001",
        ["Tournament_StopWatch_GoalTextPointsAndTimeAndClose"] = "%s1 got all, %s2 in %s3. %s4: %s5",
        ["Tournament_StopWatch_GoalTextPointsAndTime2"] = "if %s1 beats not %s2, %s3 needs \u0003%s4\u0001",
    };

    /// <summary>It begins a second after a round of a stopwatch match, until both have scored (:104-122).</summary>
    [TestCase("1", true, 0, 2, 10f)]
    [TestCase("1", true, 2, 0, 10f)]
    [TestCase("1", true, 1, 2, null)]
    [TestCase("0", true, 0, 2, null)]
    [TestCase("1", false, 0, 2, null)]
    public void Hear_ARoundsStart_BeginsItWhileOneHasNoScore(string tournament, bool stopWatch, int attacks, int defends, float? expected)
    {
        HudState state = Playing(attacks, defends);
        state = state with { ConVars = TestConVars.Of(("mp_tournament", tournament)), Rules = state.Rules with { StopWatch = stopWatch } };

        default(StopWatchGoalClock).Hear("teamplay_round_start", 9f, state).ShowAt.ShouldBe(expected);
    }

    [Test]
    public void Hear_ATeamThatSaysItIsReady_EndsIt() =>
        new StopWatchGoalClock(10f).Hear("tournament_stateupdate", 11f, Playing(0, 2)).ShouldBe(default);

    [Test]
    public void Hear_ARoundsStartWithNobodyToDefend_ChangesNothing() =>
        new StopWatchGoalClock(3f).Hear("teamplay_round_start", 9f, Playing(0, 2) with { Teams = [new SceneTeam(Blu) { Role = 2 }] }).ShouldBe(new StopWatchGoalClock(3f));

    /// <summary>It stands for fifteen seconds of the time before the doors open, and not where the timer counts captures (:545-575).</summary>
    [TestCase(9.9f, HudState.RoundStatePreround, false, false, true, false)]
    [TestCase(10f, HudState.RoundStatePreround, false, false, true, true)]
    [TestCase(25f, HudState.RoundStateRunning, true, false, true, true)]
    [TestCase(25.1f, HudState.RoundStateRunning, true, false, false, false)]
    [TestCase(11f, HudState.RoundStateRunning, false, false, false, false)]
    [TestCase(11f, HudState.RoundStatePreround, false, true, false, false)]
    public void Step_AFrame_KeepsItForFifteenSecondsOfSetup(float curTime, int round, bool setup, bool counts, bool kept, bool up)
    {
        HudState state = Playing(0, 2) with { CurTime = curTime, RoundState = round, RoundTimers = [Timer with { CaptureWatch = counts }] };
        StopWatchGoalClock clock = new StopWatchGoalClock(10f).Step(state with { Rules = state.Rules with { Setup = setup } });

        (clock.ShowAt is not null, clock.IsUp(curTime)).ShouldBe((kept, up));
    }

    /// <summary>`SetupStopWatchLabel` (:298-538): the words by what the defenders got, and for which side.</summary>
    [TestCase(2, Blu, "beat RED's time", "RED got 2 points in 1 minute 23 seconds. BLU: 2 points", "if BLU beats not RED, BLU needs 3 points")]
    [TestCase(1, Red, "stop BLU", "RED got 1 point in 1 minute 23 seconds. BLU: 1 point", "if BLU beats not RED, BLU needs 2 points")]
    [TestCase(3, Blu, "beat RED's time", "RED got all, 3 points in 1 minute 23 seconds. BLU: 3 points", null)]
    [TestCase(0, Blu, "beat RED's score", "RED got none, BLU wins by 1 point!", null)]
    [TestCase(0, Red, "stop BLU", "RED got none, BLU wins by 1 point!", null)]
    public void ShouldDraw_ComingUp_SaysWhatIsToBeat(int got, int team, string label, string first, string? second)
    {
        TfHudTeamGoalTournament panel = Shown(Playing(0, got) with { Team = team }).Panel;
        VguiEditablePanel goal = (VguiEditablePanel)panel.FindChildByName("HudStopWatchObjective")!;

        (goal.Visible, panel.FindChildByName("HudStopWatchObjectiveArrow")!.Visible, goal.DialogVariable("objectivelabel")).ShouldBe((true, true, label));
        Text(goal, 1).ShouldBe(first);
        (Text(goal, 2), goal.FindChildByName("HudStopWatchObjectiveText2")!.Visible).ShouldBe((second ?? string.Empty, second is not null));
        (goal.FindChildByName("HudStopWatchObjectiveBG")!.Visible, goal.FindChildByName("HudStopWatchObjectiveBGSmall")!.Visible,
            goal.FindChildByName("HudStopWatchObjectiveShadedBar")!.Visible).ShouldBe((second is not null, second is null, second is not null));
    }

    /// <summary>`iMinutes` and `iSeconds` (:381-395).</summary>
    [TestCase(59.9f, "RED got 2 points in 59 seconds. BLU: 2 points")]
    [TestCase(1f, "RED got 2 points in 1 second. BLU: 2 points")]
    [TestCase(120f, "RED got 2 points in 2 minutes 0 seconds. BLU: 2 points")]
    public void ShouldDraw_AnotherTime_IsWrittenInMinutesAndSeconds(float remaining, string says) =>
        Text((VguiEditablePanel)Shown(Playing(0, 2) with { RoundTimers = [Timer with { TimeRemaining = remaining }] }).Panel.FindChildByName("HudStopWatchObjective")!, 1).ShouldBe(says);

    /// <summary>`PrepareStopWatchString` (:214): the first run is the chat's old color, then "TanLight" and "GoalOrange" by its marks.</summary>
    [Test]
    public void ShouldDraw_ComingUp_ColorsWhatCounts()
    {
        TfExRichText text = (TfExRichText)((VguiEditablePanel)Shown(Playing(0, 0)).Panel.FindChildByName("HudStopWatchObjective")!).FindChildByName("HudStopWatchObjectiveText1")!;
        TextRecorder surface = new();

        text.Think();
        text.Paint(surface, null!);

        surface.Runs.ShouldBe([("RED got none, BLU wins by ", "235 226 202 255"), ("1 point", "9 8 7 255"), ("!", "4 5 6 255")]);
    }

    /// <summary>Not for the dead or a spectator (:577-590).</summary>
    [TestCase(true, Blu, true)]
    [TestCase(false, Blu, false)]
    [TestCase(true, SceneTeams.Spectator, false)]
    public void ShouldDraw_TheRecorder_LivesAndPlays(bool alive, int team, bool draws) =>
        Shown(Playing(0, 2) with { Alive = alive, Team = team }).Draws.ShouldBe(draws);

    /// <summary>Where `HUDHIDE_MISCSTATUS` hides it, or the rules are of no stopwatch any more, it is gone (:545, :581).</summary>
    [Test]
    public void ShouldDraw_AHiddenHudOrNoStopwatch_HasNoCard()
    {
        HudState state = Playing(0, 2);

        Shown(state with { HideHud = HudVisibility.HideMiscStatus }).Draws.ShouldBeFalse();
        Shown(state with { Rules = state.Rules with { StopWatch = false } }).Draws.ShouldBeFalse();
        Shown(state with { HasLocalPlayer = false }).Draws.ShouldBeFalse();
        Shown(state).Draws.ShouldBeTrue("the control");
    }

    /// <summary>`if_comp` where the match HUD is on (:135-140).</summary>
    [TestCase("1", 120)]
    [TestCase("0", 105)]
    public void ApplySchemeSettings_UnderTheMatchHud_StandsLower(string matchHud, int y)
    {
        HudState state = Playing(0, 2) with { ConVars = TestConVars.Of(("mp_tournament", "1"), ("tf_use_match_hud", matchHud)) };
        VguiPanel goal = Shown(state).Panel.FindChildByName("HudStopWatchObjective")!;

        (goal.Y, goal.Visible).ShouldBe((y, true));
    }

    private static readonly SceneRoundTimer Timer = new(42) { StopWatch = true, Paused = true, TimeRemaining = 83.4f };

    private static HudState Playing(int attacks, int defends) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 12f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(("mp_tournament", "1"), ("tf_use_match_hud", "0")), Team = Blu, RoundState = HudState.RoundStatePreround, RoundTimers = [Timer],
            Rules = SceneGameRules.Unsent with { Present = true, StopWatch = true, StopWatchTimer = 42 },
            Teams = [new SceneTeam(Red) { Role = 1, Score = defends }, new SceneTeam(Blu) { Role = 2, Score = attacks }],
            Objectives = new SceneObjectives([default, default, default], string.Empty, new Dictionary<int, string>(), false, 0, 0),
        };

    private static string Text(VguiEditablePanel goal, int which) =>
        new([.. ((TfExRichText)goal.FindChildByName($"HudStopWatchObjectiveText{which}")!).Text.Where(static character => character != '\0')]);

    private static (TfHudTeamGoalTournament Panel, bool Draws) Shown(HudState state)
    {
        const string Layout = "R { \"HudStopWatchObjective\" { \"ControlName\" \"EditablePanel\" \"fieldName\" \"HudStopWatchObjective\" \"ypos\" \"105\" \"wide\" \"275\" \"tall\" \"190\" \"visible\" \"0\" if_comp { \"ypos\" \"120\" } " +
            "\"HudStopWatchObjectiveBG\" { \"ControlName\" \"ScalableImagePanel\" \"fieldName\" \"HudStopWatchObjectiveBG\" \"visible\" \"1\" } " +
            "\"HudStopWatchObjectiveBGSmall\" { \"ControlName\" \"ScalableImagePanel\" \"fieldName\" \"HudStopWatchObjectiveBGSmall\" \"visible\" \"0\" } " +
            "\"HudStopWatchObjectiveShadedBar\" { \"ControlName\" \"ImagePanel\" \"fieldName\" \"HudStopWatchObjectiveShadedBar\" \"visible\" \"1\" } " +
            "\"HudStopWatchObjectiveText1\" { \"ControlName\" \"CExRichText\" \"fieldName\" \"HudStopWatchObjectiveText1\" \"wide\" \"225\" \"tall\" \"150\" \"visible\" \"1\" } " +
            "\"HudStopWatchObjectiveText2\" { \"ControlName\" \"CExRichText\" \"fieldName\" \"HudStopWatchObjectiveText2\" \"wide\" \"225\" \"tall\" \"165\" \"visible\" \"1\" } } " +
            "\"HudStopWatchObjectiveArrow\" { \"ControlName\" \"ScalableImagePanel\" \"fieldName\" \"HudStopWatchObjectiveArrow\" \"visible\" \"0\" } }";
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes("Scheme { Colors { TanLight \"4 5 6 7\" GoalOrange \"9 8 7 6\" } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        HudViewport viewport = new()
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = static path => path == "resource/UI/HudTeamGoalTournament.res" ? Encoding.UTF8.GetBytes(Layout) : null,
                Localize = Words.GetValueOrDefault,
            },
        };
        TfHudTeamGoalTournament panel = new(viewport, new TfHudTeamSwitch(viewport));
        VguiLayout.SolveTraverse(viewport, viewport.Context, forceApplySchemeSettings: true);
        viewport.SetState(state);
        panel.Restore(new StopWatchGoalClock(10f));
        panel.ShouldDraw(state);
        VguiLayout.SolveTraverse(viewport, viewport.Context);
        return (panel, panel.ShouldDraw(state));
    }
}
