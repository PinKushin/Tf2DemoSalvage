using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The panels under `CTFHudMannVsMachineStatus` and `CCurrencyStatusPanel` (tf_hud_mann_vs_machine_status.cpp), B1235.</summary>
/// <remarks>At 640 by 480, so that one of the `.res` is one pixel: a boss' bar is 18 high and 153 long at most.</remarks>
public sealed class TfMvmStatusPanelsConformanceTests
{
    private const int Running = 4, GameOver = 8, BetweenRounds = 10;

    private readonly List<string> _said = [];

    /// <summary>Each boss a bar from the middle of a box as high as they are and ten more, as long as its health; what is left over is hidden (:283-366).</summary>
    [Test]
    public void OnTick_TwoBosses_HaveABarEach()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        TfMvmBossStatusPanel bosses = Bosses(status, state with { Wave = state.Wave! with { Bosses = [new SceneBoss(9, "heavy_giant", 0.5f), new SceneBoss(40, "tank", 0.2f)] } });

        VguiPanel box = bosses.FindChildByName("Background")!;
        (box.Visible, box.Wide, box.Tall).ShouldBe((true, 200, 46));
        bosses.Bars.Where(static bar => bar.Visible).Select(static bar => (bar.X, bar.Y)).ShouldBe([(5, 5), (5, 23)]);
        bosses.Bars.Take(2).Select(static bar => ((TfImagePanel)bar.FindChildByName("TankImage")!).ImageName)
            .ShouldBe(["../HUD/leaderboard_class_heavy_giant", "../HUD/leaderboard_class_tank"]);
        bosses.Bars.Take(2).Select(static bar => (bar.FindChildByName("ProgressBar")!.Wide, bar.FindChildByName("ProgressBarBG")!.Wide)).ShouldBe([(78, 157), (32, 157)]);

        Bosses(status, state);
        (box.Visible, bosses.Bars.Any(static bar => bar.Visible)).ShouldBe((false, false));
    }

    /// <summary>A bar is cut only as its health changes (:241-260): one never less than whole keeps the `.res`' own width, and one past either end stops there.</summary>
    [TestCase(1f, 153)]
    [TestCase(-1f, 2)]
    [TestCase(0f, 2)]
    public void OnTick_ABossAtAnEnd_StopsThere(float health, int wide)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();

        Bosses(status, state with { Wave = state.Wave! with { Bosses = [new SceneBoss(40, "tank", health)] } })
            .Bars[0].FindChildByName("ProgressBar")!.Wide.ShouldBe(wide);
    }

    /// <summary>`UpdateHUD` (:1040-1086): by 100 while more is left than that, by 10, by 1, up or down, each with its sound.</summary>
    [TestCase(0, 111, "$100 $110 $111 $111", 3)]
    [TestCase(300, 189, "$200 $190 $189 $189", 3)]
    public void OnTick_CreditsThatChange_AreCountedTo(int from, int to, string expected, int sounds)
    {
        (TfCurrencyStatusPanel panel, HudViewport viewport, HudState state) = Purse(from);
        viewport.SetState(state with { Currency = to });
        List<string> shown = [];

        for (int tick = 0; tick < 4; tick++)
        {
            panel.OnTick();
            shown.Add(panel.DialogVariable("currency")!);
        }

        string.Join(' ', shown).ShouldBe(expected);
        _said.ShouldBe(Enumerable.Repeat("Credits.Updated", sounds));
    }

    /// <summary>The steps themselves.</summary>
    [TestCase(101, 100)]
    [TestCase(100, 10)]
    [TestCase(11, 10)]
    [TestCase(10, 1)]
    [TestCase(-100, -10)]
    [TestCase(-101, -100)]
    public void OnTick_CreditsLeftToCount_SetTheStep(int left, int step)
    {
        (TfCurrencyStatusPanel panel, HudViewport viewport, HudState state) = Purse(500);
        viewport.SetState(state with { Currency = 500 + left });
        panel.OnTick();

        panel.DialogVariable("currency").ShouldBe($"${500 + step}");
    }

    /// <summary>`ShouldDraw` (:1002-1033).</summary>
    [TestCase(SceneTeams.Red, 3, false, 4, true, true, Description = "a dead defender")]
    [TestCase(SceneTeams.Blu, 3, true, 0, true, false)]
    [TestCase(SceneTeams.Red, 0, true, 0, true, false, Description = "no class")]
    [TestCase(SceneTeams.Red, 3, true, 2, true, false, Description = "the freeze cam")]
    [TestCase(SceneTeams.Red, 3, true, 0, false, false, Description = "a mode without upgrades")]
    public void ShouldDraw_ByTheRecorder_IsADefenders(int team, int playerClass, bool alive, int observerMode, bool mannVsMachine, bool draws)
    {
        (TfCurrencyStatusPanel panel, HudViewport _, HudState state) = Purse(0);

        panel.ShouldDraw(state with
        {
            Team = team, PlayerClass = playerClass, Alive = alive, ObserverMode = observerMode, Rules = new SceneGameRules(mannVsMachine, 0, false),
        }).ShouldBe(draws);
    }

    /// <summary>With upgrades forced on elsewhere the living alone of both teams see it.</summary>
    [TestCase(SceneTeams.Blu, true, true)]
    [TestCase(SceneTeams.Blu, false, false)]
    [TestCase(SceneTeams.Spectator, true, false)]
    public void ShouldDraw_WithUpgradesElsewhere_IsTheLivings(int team, bool alive, bool draws)
    {
        (TfCurrencyStatusPanel panel, HudViewport _, HudState state) = Purse(0);

        panel.ShouldDraw(state with { Team = team, Alive = alive, Rules = new SceneGameRules(false, 0, false) { ForceUpgrades = 2 } }).ShouldBe(draws);
    }

    /// <summary>The ground's credits are pale once more were missed than lie there, or between waves with none there (:1141-1156); of the wave before, between them.</summary>
    [TestCase(false, 300, 0, "$300", false)]
    [TestCase(false, 300, 301, "$300", true)]
    [TestCase(true, 0, 0, "$0", true)]
    [TestCase(false, 0, 0, "$0", false)]
    public void OnTick_TheGroundsCredits_ArePaleOnceLost(bool between, int lies, int missed, string text, bool pale)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        SceneWaveCredits credits = new(missed, 0, 0);
        SceneWaveStats stats = between ? new SceneWaveStats(4, default, credits, default, 0) : new SceneWaveStats(4, credits, default, default, 0);
        ((HudViewport)status.Parent!).SetState(state with { Wave = state.Wave! with { BetweenWaves = between, WorldMoney = lies, Stats = stats } });
        TfInWorldCurrencyStatus money = (TfInWorldCurrencyStatus)status.FindChildByName("InWorldCurrencyPanel")!;
        money.OnTick();

        (money.Visible, money.DialogVariable("currency")).ShouldBe((true, text));
        (money.FindChildByName("CurrencyGood")!.Visible, money.FindChildByName("CurrencyBad")!.Visible).ShouldBe((!pale, pale));

        ((HudViewport)status.Parent).SetState(state with { Team = SceneTeams.Spectator });
        money.OnTick();
        money.Visible.ShouldBeFalse();
    }

    /// <summary>The bomb's carrier (:1975-2040): a length for each level and as much of the next as is grown, and a lit picture for each level reached.</summary>
    [TestCase(0, 110f, 40, "ddd", false)]
    [TestCase(0, 105f, 30, "ddd", false)]
    [TestCase(1, 105f, 50, "ldd", false)]
    [TestCase(3, 105f, 100, "lll", false)]
    [TestCase(4, 105f, 120, "", true)]
    public void OnTick_TheBombsCarrier_GrowsByTime(int level, float now, int wide, string pictures, bool giant)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        ((HudViewport)status.Parent!).SetState(state with { CurTime = now, Wave = state.Wave! with { BombLevel = level, Times = new SceneWaveTimes(0f, 100f, 110f) } });
        status.OnTick();

        VguiPanel bomb = status.FindChildByName("UpgradeLevelContainer")!;
        bomb.Visible.ShouldBeTrue();
        bomb.FindChildByName("FillContainer", recurseDown: true)!.Wide.ShouldBe(wide);
        string.Concat(Enumerable.Range(1, 3).Select(at => (VguiImagePanel)bomb.FindChildByName($"UpgradeLevel{at}")!)
            .Where(static picture => picture.Visible).Select(static picture => picture.ImageName!.EndsWith("_disabled", System.StringComparison.Ordinal) ? "d" : "l")).ShouldBe(pictures);
        bomb.FindChildByName("UpgradeLevelBoss")!.Visible.ShouldBe(giant);

        ((HudViewport)status.Parent).SetState(state with { RoundState = BetweenRounds });
        status.OnTick();
        bomb.Visible.ShouldBeFalse();
    }

    /// <summary>The announcer before a wave (:1841-1889): ten seconds by which wave comes, then each of the last five, once.</summary>
    [TestCase(0, 10, "Announcer.MVM_First_Wave_Start")]
    [TestCase(3, 10, "Announcer.MVM_Wave_Start")]
    [TestCase(7, 10, "Announcer.MVM_Final_Wave_Start")]
    [TestCase(3, 5, "Announcer.RoundBegins5Seconds")]
    [TestCase(3, 1, "Announcer.RoundBegins1Seconds")]
    [TestCase(3, 9, null)]
    public void OnTick_BeforeAWave_CountsDown(int wave, int left, string? line)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudState waiting = state with { RoundState = BetweenRounds, CurTime = 100f, Wave = state.Wave! with { Count = wave, Times = new SceneWaveTimes(100.5f + left, 0f, 0f) } };
        ((HudViewport)status.Parent!).SetState(waiting);

        status.OnTick();
        status.OnTick();
        _said.ShouldBe(line is null ? [] : [line]);
    }

    /// <summary>A seek says none of the seconds it passed, and the next one after it (D270).</summary>
    [Test]
    public void SeekReset_IntoTheCountdown_SaysOnlyTheNextSecond()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudState waiting = state with { CurTime = 100f, Wave = state.Wave! with { Times = new SceneWaveTimes(104.5f, 0f, 0f) } };
        status.SeekReset(default);
        ((HudViewport)status.Parent!).SetState(waiting);
        status.OnTick();
        _said.ShouldBeEmpty();

        ((HudViewport)status.Parent).SetState(waiting with { CurTime = 101f });
        status.OnTick();
        _said.ShouldBe(["Announcer.RoundBegins3Seconds"]);
    }

    /// <summary>The first spies are said and swept in (:1700-1716); not while the panel does not draw.</summary>
    [TestCase(0, true)]
    [TestCase(2, false)]
    public void HandleGameEvent_TheFirstSpies_AreWarnedOf(int observerMode, bool warned)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        status.FindChildByName("WarningSwoop")!.Visible = false;
        SceneGameEvent spies = new(1, "mvm_mission_update", new Dictionary<string, object?> { ["class"] = 8, ["count"] = 2 }, new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 1 };

        status.HandleGameEvent(spies, state with { ObserverMode = observerMode });
        (_said.Count == 1, status.FindChildByName("WarningSwoop")!.Visible).ShouldBe((warned, warned));

        status.SeekReset(default);
        status.FindChildByName("WarningSwoop")!.Visible.ShouldBeFalse("nothing sweeps on into another moment");
    }

    /// <summary>After the mission: the splash for a second, then what the server does (:1892-1937).</summary>
    [Test]
    public void OnTick_AMissionWon_SplashesAndThenTellsOfTheServer()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudViewport viewport = (HudViewport)status.Parent!;
        HudState over = state with { RoundState = GameOver, CurTime = 100f };
        VguiEditablePanel message = (VguiEditablePanel)status.FindChildByName("ServerChangeMessage")!;
        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 0, 20 }) { Name = SceneUserMessage.MvmVictory }, over);

        viewport.SetState(over);
        status.OnTick();
        (status.FindChildByName("VictorySplash")!.Visible, message.Visible).ShouldBe((true, false));

        viewport.SetState(over with { CurTime = 105.5f });
        status.OnTick();
        (status.FindChildByName("VictorySplash")!.Visible, message.Visible, message.DialogVariable("servermessage")).ShouldBe((false, true, "Reset in 14"));

        viewport.SetState(over with { CurTime = 118.5f });
        status.OnTick();
        message.DialogVariable("servermessage").ShouldBe("Reset at 1");

        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 1, 20 }) { Name = SceneUserMessage.MvmVictory }, over);
        viewport.SetState(over with { CurTime = 105.5f });
        status.OnTick();
        message.DialogVariable("servermessage").ShouldBe("Kick in 14");
    }

    /// <summary>The summary's panel is what is heard of the wave (:1212-1575).</summary>
    [Test]
    public void OnTick_AWaveOver_ShowsItsSummary()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudState between = state with
        {
            RoundState = BetweenRounds, CurTime = 100f,
            Wave = state.Wave! with { Stats = new SceneWaveStats(5, default, new SceneWaveCredits(600, 200, 0), default, 0) },
        };
        status.FindChildByName("WaveCompleteSummaryPanel")!.Visible.ShouldBeFalse("until one is told of");
        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 0, 4 }) { Name = SceneUserMessage.MvmAnnouncement }, between);

        for (int tick = 0; tick < 60; tick++)
        {
            ((HudViewport)status.Parent!).SetState(between with { CurTime = 100f + (tick * 0.1f) });
            status.OnTick();
        }

        VguiEditablePanel panel = (VguiEditablePanel)status.FindChildByName("WaveCompleteSummaryPanel")!;
        panel.Visible.ShouldBeTrue();
        Text(panel, "WaveCompleteContainer", "titletext").ShouldBe("Over!");
        (Text(panel, "CreditContainer", "creditscollected"), Text(panel, "CreditContainer", "creditsmissed"), Text(panel, "RatingContainer", "ratingscore"))
            .ShouldBe(("200", "400", "F"));

        static string? Text(VguiPanel panel, string container, string name) => ((VguiEditablePanel)panel.FindChildByName(container)!).DialogVariable(name);
    }

    /// <summary>Above Valve: a layout loaded again, by a new window size, leaves the summary up and a tank's bar as long as its health.</summary>
    [Test]
    public void OnTick_TheLayoutLoadedAgain_ShowsOnWhatItShowed()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudViewport viewport = (HudViewport)status.Parent!;
        HudState shown = state with { RoundState = BetweenRounds, CurTime = 100f, Wave = state.Wave! with { Bosses = [new SceneBoss(40, "tank", 0.5f)] } };
        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 0, 4 }) { Name = SceneUserMessage.MvmAnnouncement }, shown);
        Bosses(status, shown).Bars[0].FindChildByName("ProgressBar")!.Wide.ShouldBe(78, "the control");

        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        status.OnTick();

        status.FindChildByName("WaveCompleteSummaryPanel")!.Visible.ShouldBeTrue();
        Bosses(status, shown).Bars[0].FindChildByName("ProgressBar")!.Wide.ShouldBe(78);

        // The panel of a mission won too, which TF2 hides for good (tf_hud_mann_vs_machine_victory.cpp:1826).
        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 0, 20 }) { Name = SceneUserMessage.MvmVictory }, shown);
        viewport.SetState(shown with { CurTime = 102f });
        status.OnTick();
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        status.OnTick();
        status.FindChildByName("VictoryPanelContainer")!.Visible.ShouldBeTrue();
    }

    private static TfMvmBossStatusPanel Bosses(TfHudMannVsMachineStatus status, HudState state)
    {
        HudViewport viewport = (HudViewport)status.Parent!;
        viewport.SetState(state);
        TfMvmBossStatusPanel bosses = (TfMvmBossStatusPanel)status.FindChildByName("BossStatusPanel")!;

        // Twice, with the layout between: a bar never shown before has no `.res` read, and reading it hides it again until the next tick.
        for (int tick = 0; tick < 2; tick++)
        {
            bosses.OnTick();

            foreach (TfMvmBossProgressBar bar in bosses.Bars)
            {
                bar.OnTick();
            }

            VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: false);
        }

        return bosses;
    }

    /// <summary>
    /// A lost wave's panel (tf_hud_mann_vs_machine_loss.cpp:84-253): which wave, the mission's name, what the waves came to, what he spent in those before
    /// this and the team in all, less what of the upgrades is still worn, and two hints with a picture each.
    /// </summary>
    [Test]
    public void OnTick_ALostWave_ShowsWhatItLeaves()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudState lost = state with
        {
            RoundState = BetweenRounds,
            Wave = state.Wave! with
            {
                BetweenWaves = true,
                PopFile = "scripts/population/mvm_nowhere_hard.pop",
                Stats = new SceneWaveStats(4, new SceneWaveCredits(100, 60, 5), new SceneWaveCredits(200, 200, 0), default, 0),
                Spending = new SceneWaveSpending(4, new SceneSpending(1, 2, 3), default, new SceneSpending(10, 20, 500))
                {
                    Active = 450, Team = new SceneSpending(70, 80, 900), TeamActive = 600,
                },
            },
        };
        ((HudViewport)status.Parent!).SetState(lost);
        VguiPanel panel = status.FindChildByName("WaveLossPanel")!;
        status.OnTick();
        panel.Visible.ShouldBeFalse("the control");

        status.HandleUserMessage(new SceneUserMessage(77, 60, default) { Name = SceneUserMessage.MvmWaveFailed }, lost);
        status.OnTick();
        panel.Visible.ShouldBeTrue();
        (Text(panel, "waveheader"), Text(panel, "summaryheader")).ShouldBe(("Wave 5 Failed", "Mission: " + TfMapDisplayName.Of("mvm_nowhere_hard")));
        VguiPanel collected = panel.FindChildByName("CollectionContainer")!, used = panel.FindChildByName("UsageContainer")!, hints = panel.FindChildByName("HintContainer")!;
        (Text(collected, "creditscollected"), Text(collected, "creditsmissed"), Text(collected, "creditbonus")).ShouldBe(("260", "40", "5"));
        (Text(used, "buybacksyou"), Text(used, "bottlesyou"), Text(used, "inactiveupgradesyou")).ShouldBe(("10", "20", "50"));
        (Text(used, "buybacksteam"), Text(used, "bottlesteam"), Text(used, "inactiveupgradesteam")).ShouldBe(("70", "80", "300"));

        string? first = Text(hints, "hint1"), second = Text(hints, "hint2");
        first.ShouldNotBeNullOrEmpty();
        second.ShouldNotBe(first);
        ((VguiImagePanel)hints.FindChildByName("HintImage1")!).ImageName.ShouldBe(Picture(first));
        ((VguiImagePanel)hints.FindChildByName("HintImage2")!).ImageName.ShouldBe(Picture(second.ShouldNotBeNull()));
        status.ZPos.ShouldBe(TfHudMannVsMachineStatus.InFront, "a popup is over all of the HUD");

        // Another HUD's file, read while it is up.
        status.ZPos = 7;
        status.OnTick();
        status.ZPos.ShouldBe(TfHudMannVsMachineStatus.InFront);

        ((HudViewport)status.Parent).SetState(lost with { Wave = lost.Wave with { BetweenWaves = false } });
        status.OnTick();
        (panel.Visible, status.ZPos).ShouldBe((false, 7));

        // In the class menu's order, as the hints are.
        static string Picture(string hint) => hint is "hint 0" or ""
            ? string.Empty
            : "class_sel_sm_" + new[] { "", "scout", "soldier", "pyro", "demo", "heavy", "engineer", "medic", "sniper", "spy", "random" }[int.Parse(hint[5..], System.Globalization.CultureInfo.InvariantCulture)] + "_inactive";
    }

    /// <summary>A mission won (tf_hud_mann_vs_machine_victory.cpp:166-420): after the splash the map and the mission, and the credits, with a sound at each tick that counts.</summary>
    [Test]
    public void OnTick_AMissionWon_CountsItsCreditsUp()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudViewport viewport = (HudViewport)status.Parent!;
        HudState over = state with
        {
            RoundState = GameOver,
            CurTime = 100f,
            Wave = state.Wave! with { PopFile = "mvm_nowhere_hard", Stats = new SceneWaveStats(4, new SceneWaveCredits(100, 100, 0), default, default, 0) },
        };
        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 0, 20 }) { Name = SceneUserMessage.MvmVictory }, over);
        VguiPanel panel = status.FindChildByName("VictoryPanelContainer")!;
        VguiPanel stats = panel.FindChildByName("StatsContainer", recurseDown: true)!;

        At(100.5f);
        panel.Visible.ShouldBeFalse();
        At(101.5f);
        (panel.Visible, _said.Count).ShouldBe((true, 0));
        At(102.5f);
        (Text(stats.FindChildByName("CreditContainer")!, "creditscollected"), string.Join(' ', _said)).ShouldBe(("50", "Credits.Updated"));
        At(104f);
        (Text(stats.FindChildByName("CreditContainer")!, "creditscollected"), _said.Count).ShouldBe(("100", 1));
        (Text(stats.FindChildByName("CreditContainer")!, "header"), Text(stats.FindChildByName("CreditContainer")!, "ratingshadow")).ShouldBe((string.Empty, string.Empty), "unset it reads [unknown]");
        Text(stats.FindChildByName("HeaderContainer")!, "header").ShouldEndWith(" : " + TfMapDisplayName.Of("mvm_nowhere_hard"));

        for (int tick = 1; tick < 12; tick++)
        {
            At(104f + tick);
        }

        (Text(stats.FindChildByName("RatingContainer")!, "ratinglabel"), Text(stats.FindChildByName("RatingContainer")!, "ratingscore")).ShouldBe(("Rating:", "A+"));

        // Ours: its player has closed it once he plays on.
        status.HandleGameEvent(new SceneGameEvent(1, "mvm_begin_wave", new Dictionary<string, object?>(), new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 1 }, over);
        At(120f);
        panel.Visible.ShouldBeFalse();

        // Another level closes it too (tf_hud_mann_vs_machine_victory.cpp:1844).
        status.HandleUserMessage(new SceneUserMessage(1, 60, new byte[] { 0, 20 }) { Name = SceneUserMessage.MvmVictory }, over with { CurTime = 120f });
        At(122f);
        panel.Visible.ShouldBeTrue();
        over = over with { Wave = over.Wave with { Level = 1 } };
        At(123f);
        panel.Visible.ShouldBeFalse();

        void At(float now)
        {
            viewport.SetState(over with { CurTime = now });
            status.OnTick();
        }
    }

    private static string? Text(VguiPanel panel, string variable) => ((VguiEditablePanel)panel).DialogVariable(variable);

    private (TfCurrencyStatusPanel Panel, HudViewport Viewport, HudState State) Purse(int holds)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built();
        HudViewport viewport = (HudViewport)status.Parent!;
        TfCurrencyStatusPanel panel = new(viewport);
        viewport.SetState(state with { Currency = holds });
        panel.SeekReset();
        panel.OnTick();
        _said.ShouldBeEmpty("a seek counts nothing");
        panel.DialogVariable("currency").ShouldBe($"${holds}");
        return (panel, viewport, state);
    }

    private (TfHudMannVsMachineStatus Status, HudState State) Built()
    {
        _said.Clear();
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/HudMannVsMachineStatus.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "BossStatusPanel" { "ControlName" "CMvMBossStatusPanel" "fieldName" "BossStatusPanel" "wide" "200" "tall" "100" "visible" "1" }
                    "WaveCompleteSummaryPanel" { "ControlName" "CWaveCompleteSummaryPanel" "wide" "400" "tall" "400" "visible" "1" }
                    "InWorldCurrencyPanel" { "ControlName" "CInWorldCurrencyStatus" "fieldName" "InWorldCurrencyPanel" "wide" "100" "tall" "100" "visible" "1" }
                    "UpgradeLevelContainer"
                    {
                        "ControlName" "EditablePanel" "wide" "640" "tall" "480" "visible" "0"
                        "UpgradeProgressTrack" { "ControlName" "CMvMBombCarrierProgress" "fieldName" "UpgradeProgressTrack" "wide" "640" "tall" "480" "visible" "1" }
                    }
                    "ServerChangeMessage" { "ControlName" "EditablePanel" "fieldName" "ServerChangeMessage" "wide" "640" "tall" "480" "visible" "0" }
                }
                """),
            ["resource/UI/TankStatusPanel.res"] = Encoding.UTF8.GetBytes("R { \"Background\" { \"ControlName\" \"ScalableImagePanel\" \"wide\" \"200\" \"tall\" \"24\" \"visible\" \"1\" } }"),
            ["resource/UI/TankProgressBar.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "TankProgressBar" { "wide" "190" "tall" "18" "visible" "0" }
                    "ProgressBar" { "xpos" "30" "ypos" "4" "wide" "153" "tall" "10" "visible" "1" }
                    "ProgressBarBG" { "xpos" "29" "ypos" "3" "wide" "155" "tall" "12" "visible" "1" }
                }
                """),
            ["resource/UI/MvMInWorldCurrency.res"] = Encoding.UTF8.GetBytes(
                "R { \"CurrencyGood\" { \"ControlName\" \"CExLabel\" \"visible\" \"1\" } \"CurrencyBad\" { \"ControlName\" \"CExLabel\" \"visible\" \"1\" } }"),
            ["resource/UI/MvMBombCarrierProgressPanel.res"] = Encoding.UTF8.GetBytes("R { \"FillContainer\" { \"ControlName\" \"EditablePanel\" \"wide\" \"20\" \"tall\" \"30\" } }"),
            ["resource/UI/MvMWaveLossPanel.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "CollectionContainer" { "ControlName" "EditablePanel" }
                    "UsageContainer" { "ControlName" "EditablePanel" }
                    "HintContainer"
                    {
                        "ControlName" "EditablePanel"
                        "HintImage1" { "ControlName" "ImagePanel" "fieldName" "HintImage1" }
                        "HintImage2" { "ControlName" "ImagePanel" "fieldName" "HintImage2" }
                    }
                }
                """),
            ["resource/UI/MvMVictoryPanel.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "StatsContainer"
                    {
                        "ControlName" "EditablePanel"
                        "HeaderContainer" { "ControlName" "EditablePanel" "fieldName" "HeaderContainer" }
                        "CreditContainer" { "ControlName" "EditablePanel" "fieldName" "CreditContainer" }
                        "RatingContainer" { "ControlName" "EditablePanel" "fieldName" "RatingContainer" }
                    }
                }
                """),
            ["resource/UI/WaveCompleteSummaryPanel.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "WaveCompleteContainer" { "ControlName" "EditablePanel" }
                    "CreditContainer" { "ControlName" "EditablePanel" }
                    "RatingContainer" { "ControlName" "EditablePanel" }
                }
                """),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
            Localize = static token => token switch
            {
                "TF_PVE_Server_Message_Reset" => "Reset in %s1",
                "TF_PVE_Server_Message_ResetNoS" => "Reset at %s1",
                "TF_PVE_Server_Message_Kick" => "Kick in %s1",
                "TF_PVE_WaveComplete" => "Over!",
                "TF_PVE_WaveCountFail" => "Wave %s1 Failed",
                "TF_PVE_MissionSummaryDefault" => "Mission: %s1",
                "TF_PVE_CreditRating" => "Rating:",
                _ when token.StartsWith("Tip_MvM_", System.StringComparison.Ordinal) && !token.EndsWith("_Count", System.StringComparison.Ordinal) => "hint " + token.Split('_')[2],
                _ => null,
            },
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context, SoundEmitter = _said.Add };
        HudState state = new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 1, Alive: true)
        {
            Team = SceneTeams.Red,
            PlayerClass = 3,
            RoundState = Running,
            Rules = new SceneGameRules(true, 0, false),
            Wave = new SceneWave([], 5, 8, 40, BetweenWaves: false, 0),
        };
        viewport.SetState(state);
        TfHudMannVsMachineStatus status = new(viewport);
        VguiLayout.SolveTraverse(viewport, context, forceApplySchemeSettings: true);
        VguiLayout.SolveTraverse(viewport, context, forceApplySchemeSettings: false);
        return (status, state);
    }
}
