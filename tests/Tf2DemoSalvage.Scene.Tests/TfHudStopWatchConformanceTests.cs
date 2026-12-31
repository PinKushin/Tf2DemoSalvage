using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudStopWatch` (tf_hud_tournament.cpp:1320-1580), B1309.</summary>
/// <remarks>RED defends and has five points, BLU attacks and has three; the timer is entity 42, with 83 seconds left at time 10.</remarks>
public sealed class TfHudStopWatchConformanceTests
{
    private const int Red = SceneTeams.Red, Blu = SceneTeams.Blu;

    private static readonly Dictionary<string, string> Words = new(System.StringComparer.OrdinalIgnoreCase)
    {
        ["TF_RedTeam_Name"] = "RED", ["Tournament_StopWatchNoCap"] = "none set", ["Tournament_StopWatch_Point"] = "point", ["Tournament_StopWatch_Points"] = "points",
        ["Tournament_StopWatch_TimeVictory"] = "before %s1", ["Tournament_StopWatch_TimeVictoryDefender"] = "until %s1",
        ["Tournament_StopWatchPointCaptureAttacker"] = "take %s1 %s2", ["Tournament_StopWatchPointCaptureDefender"] = "hold %s1 %s2",
        ["Tournament_StopWatchPointCaptureSpectator"] = "watch %s1 %s2",
    };

    /// <summary>It is there for a tournament or a competitive match with a stopwatch, once the match has begun and until it is over (:1414-1423).</summary>
    [TestCase("1", 0, true, false, 4, 0, true)]
    [TestCase("0", 2, true, false, 4, 0, true)]
    [TestCase("0", 2, true, true, 4, 0, true)]
    [TestCase("0", 0, true, false, 4, 0, false)]
    [TestCase("1", 0, false, false, 4, 0, false)]
    [TestCase("1", 0, true, true, 4, 0, false)]
    [TestCase("1", 0, true, false, HudState.RoundStateGameOver, 0, false)]
    [TestCase("1", 0, true, false, 4, ObserverModes.FreezeCam, false)]
    public void ShouldDraw_TheStopWatch_IsForAMatchThatHasOne(string tournament, int group, bool has, bool waits, int round, int observes, bool draws)
    {
        HudState state = Playing(1);
        state = state with
        {
            ConVars = TestConVars.Of(("mp_tournament", tournament)), RoundState = round, ObserverMode = observes,
            Rules = state.Rules with { MatchGroup = group, StopWatch = has, WaitingForPlayers = waits },
        };

        Ticked(state).ShouldDraw(state).ShouldBe(draws);
    }

    /// <summary>The three states: what is up, its picture and its words (:1453-1567).</summary>
    [TestCase(0, true, Blu, "StopWatchLabel", "none", "none set")]
    [TestCase(1, true, Blu, "ObjectiveStatusTimePanel StopWatchScoreToBeat StopWatchPointsLabel", "10", "3 points")]
    [TestCase(1, false, Blu, "ObjectiveStatusTimePanel StopWatchScoreToBeat StopWatchPointsLabel StopWatchDescriptionLabel HudStopWatchDescriptionBG", "10", "2 points before RED")]
    [TestCase(1, false, Red, "ObjectiveStatusTimePanel StopWatchScoreToBeat StopWatchPointsLabel StopWatchDescriptionLabel HudStopWatchDescriptionBG", "10", "2 points until RED")]
    [TestCase(2, false, Blu, "StopWatchLabel", "60", "take 3 points")]
    [TestCase(2, false, Red, "StopWatchLabel", "60", "hold 3 points")]
    [TestCase(2, false, 1, "StopWatchLabel", "60", "watch 3 points")]
    public void OnTick_EachStateOfTheWatch_ShowsWhatIsToBeat(int watch, bool watchesCaptures, int team, string up, string picture, string says)
    {
        HudState state = Playing(watch) with { Team = team };
        state = state with { RoundTimers = [Timer with { CaptureWatch = watchesCaptures }] };
        TfHudStopWatch panel = Ticked(state);

        string.Join(' ', Parts.Where(part => panel.FindChildByName(part)!.Visible)).ShouldBe(up);
        ((VguiImagePanel)panel.FindChildByName("StopWatchImageCaptureTime")!).ImageName.ShouldBe($"../hud/ico_time_{picture}");
        Shown(panel).ShouldBe(says);
        panel.TimePanel.TimerIndex.ShouldBe(42);
    }

    /// <summary>One is a point, and what is over nine is written in sixteens where the time is up alone (`L"%x"`, :1551).</summary>
    [TestCase(1, 4, "1 point until RED")]
    [TestCase(1, 14, "11 points until RED")]
    [TestCase(2, 3, "watch 1 point")]
    [TestCase(2, 14, "watch c points")]
    public void OnTick_AnotherScore_IsCountedAsTf2Counts(int watch, int defends, string says)
    {
        HudState state = Playing(watch) with { Team = 1 };
        Shown(Ticked(state with { Teams = [new SceneTeam(Red) { Role = 1, Score = defends }, new SceneTeam(Blu) { Role = 2, Score = 3 }] })).ShouldBe(says);
    }

    /// <summary>With no timer there is nothing to beat, and with nobody who defends it stays as it was (:1450, :1479).</summary>
    [Test]
    public void OnTick_WithoutATimerOrADefender_SaysNothingNew()
    {
        Shown(Ticked(Playing(1) with { RoundTimers = [] })).ShouldBe("0 points");
        TfHudStopWatch panel = Ticked(Playing(1) with { Teams = [new SceneTeam(Blu) { Role = 2 }, new SceneTeam(Red)] });
        (panel.DialogVariable("scoretobeat"), panel.TimePanel.TimerIndex).ShouldBe((null, 42));
    }

    /// <summary>`if_comp` where the match HUD is on, as the score at the top wants the room (:1376-1384).</summary>
    [TestCase("1", 20)]
    [TestCase("0", 5)]
    public void ApplySchemeSettings_UnderTheMatchHud_StandsLower(string matchHud, int y) =>
        Ticked(Playing(1) with { ConVars = TestConVars.Of(("mp_tournament", "1"), ("tf_use_match_hud", matchHud)) }).FindChildByName("HudStopWatchDescriptionBG")!.Y.ShouldBe(y);

    private static readonly string[] Parts =
    [
        "ObjectiveStatusTimePanel", "StopWatchLabel", "StopWatchScoreToBeat", "StopWatchPointsLabel", "StopWatchDescriptionLabel", "HudStopWatchDescriptionBG",
    ];

    private static readonly SceneRoundTimer Timer = new(42) { StopWatch = true, EndTime = 93f, ShowTimeRemaining = true };

    private static HudState Playing(int watch) =>
        new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(("mp_tournament", "1"), ("tf_use_match_hud", "0")), Team = Blu, RoundState = 4, RoundTimers = [Timer],
            Rules = SceneGameRules.Unsent with { Present = true, StopWatch = true, StopWatchState = watch, StopWatchTimer = 42 },
            Teams = [new SceneTeam(Red) { Role = 1, Score = 5 }, new SceneTeam(Blu) { Role = 2, Score = 3 }],
        };

    /// <summary>The words of every label that is up, in order.</summary>
    private static string Shown(TfHudStopWatch panel) => string.Join(' ', new[]
    {
        ("StopWatchLabel", "stopwatchlabel"), ("StopWatchScoreToBeat", "scoretobeat"), ("StopWatchPointsLabel", "pointslabel"), ("StopWatchDescriptionLabel", "descriptionlabel"),
    }.Where(label => panel.FindChildByName(label.Item1)!.Visible).Select(label => panel.DialogVariable(label.Item2)));

    private static TfHudStopWatch Ticked(HudState state)
    {
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        const string Ground = "R { \"HudStopWatchDescriptionBG\" { \"ControlName\" \"ScalableImagePanel\" \"fieldName\" \"HudStopWatchDescriptionBG\" \"ypos\" \"5\" \"wide\" \"20\" \"tall\" \"20\" if_comp { \"ypos\" \"20\" } } }";
        HudViewport viewport = new()
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = static path => path == "resource/UI/HudStopWatch.res" ? Encoding.UTF8.GetBytes(Ground) : null,
                Localize = Words.GetValueOrDefault,
            },
        };
        TfHudStopWatch panel = new(viewport);
        VguiLayout.SolveTraverse(viewport, viewport.Context, forceApplySchemeSettings: true);
        viewport.SetState(state);
        panel.OnTick();
        VguiLayout.SolveTraverse(viewport, viewport.Context);
        panel.OnTick();
        return panel;
    }
}
