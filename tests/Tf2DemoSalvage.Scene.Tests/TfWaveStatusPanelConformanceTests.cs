using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CWaveStatusPanel` (tf_hud_mann_vs_machine_status.cpp:372-955), B1235.</summary>
/// <remarks>At 640 by 480, so that one of the `.res` is one pixel: the panel is 600 wide, a robot 20, the gap 5, and the box 200 at least.</remarks>
public sealed class TfWaveStatusPanelConformanceTests
{
    private const int Running = 4, GameOver = 8, Spectator = 1;

    private static readonly SceneWaveClass Giant = new("heavy_giant", 1, SceneWave.MiniBoss | SceneWave.AlwaysCrit, true);
    private static readonly SceneWaveClass Soldiers = new("soldier", 9, SceneWave.Normal, true);
    private static readonly SceneWaveClass Spies = new("spy", 4, SceneWave.Normal, true);
    private static readonly SceneWaveClass Scouts = new("scout", 0, SceneWave.Support, true);
    private static readonly SceneWaveClass Snipers = new("sniper", 2, SceneWave.Support | SceneWave.SupportLimited, true);
    private static readonly SceneWaveClass Buster = new("sentry_buster", 1, SceneWave.Mission, true);

    /// <summary>A spectator sees all of it, the giants first and the support behind the bar, with the numbers of those that must be destroyed.</summary>
    [Test]
    public void OnTick_ToASpectator_ShowsTheWholeWaveInARowFromTheMiddle()
    {
        TfWaveStatusPanel panel = Ticked(Spectator, Running, Soldiers, Scouts, Giant);

        // Three of 20 and two gaps, and a bar of 1 with its gap: 76, from 300 - 38.
        Shown(panel).ShouldBe([("heavy_giant", "1", 262), ("soldier", "9", 287), ("scout", "", 318)]);
        (panel.FindChildByName("SeparatorBar")!.Visible, panel.FindChildByName("SeparatorBar")!.X).ShouldBe((true, 312));
        panel.DialogVariable("wave_count").ShouldBe("Wave 5 / 8");
        panel.Tall.ShouldBe(67);
        VguiPanel box = panel.FindChildByName("Background")!;
        (box.X, box.Wide, box.Tall).ShouldBe((200, 200, 65));
        panel.Enemies.Take(2).Select(static enemy => enemy.FindChildByName("EnemyCountCritImageBG")!.Visible).ShouldBe([true, false]);
    }

    /// <summary>While a wave runs a defender sees the spies, limited support that is about and what is on a mission, and no numbers; else all of it.</summary>
    [TestCase(Running, "spy,sniper,sentry_buster")]
    [TestCase(10, "heavy_giant,soldier,spy,scout,sniper,sentry_buster")]
    public void OnTick_ToADefender_ShowsWhatToWatchForWhileAWaveRuns(int round, string expected)
    {
        TfWaveStatusPanel panel = Ticked(SceneTeams.Red, round, Giant, Soldiers, Spies, Scouts, Snipers, Buster);

        string.Join(',', Shown(panel).Select(static enemy => enemy.Icon)).ShouldBe(expected);
        Shown(panel).All(static enemy => enemy.Count.Length == 0).ShouldBe(round == Running);
        panel.FindChildByName("SupportLabel")!.Visible.ShouldBe(round != Running);
    }

    /// <summary>The bar is as much of its 178 as is left of 40 robots, and two more for its round ends; support counts for nothing.</summary>
    [TestCase(9, 46)]
    [TestCase(39, 180)]
    public void OnTick_TheBar_IsWhatIsLeftOfTheWave(int left, int wide)
    {
        TfWaveStatusPanel panel = Ticked(Spectator, Running, Giant, Soldiers with { Count = left }, Snipers);

        (panel.ProgressBar.X, panel.ProgressBar.Wide, panel.ProgressBarFrame.Wide).ShouldBe((211, wide, 182));
    }

    /// <summary>The bar is cut only when the number left changes (:609), so a seek, which passed no wave's start, has it cut again (D270).</summary>
    [Test]
    public void SeekReset_ToAWaveOfAnotherSizeWithAsManyLeft_CutsTheBarAnew()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built(Spectator, Running, Soldiers);
        HudViewport viewport = (HudViewport)status.Parent!;
        status.WaveStatus.OnTick();
        status.WaveStatus.ProgressBar.Wide.ShouldBe(42, "9 of 40");

        viewport.SetState(state with { Wave = state.Wave! with { EnemyCount = 18 } });
        status.WaveStatus.OnTick();
        status.WaveStatus.ProgressBar.Wide.ShouldBe(42, "the engine's: as many are left as before");

        status.WaveStatus.SeekReset();
        status.WaveStatus.OnTick();
        status.WaveStatus.ProgressBar.Wide.ShouldBe(91, "9 of 18");
    }

    /// <summary>A mission's frame of crits (:882-896): not while its color is set, so only once it flashes; a robot that does not flash never has it.</summary>
    [TestCase("sentry_buster", true)]
    [TestCase("sniper", false)]
    public void OnTick_AMissionThatAlwaysCrits_HasItsFrameFromItsSecondTickOfFlashing(string icon, bool framed)
    {
        TfHudMannVsMachineStatus status = Built(Spectator, Running, Buster with { Icon = icon, Flags = SceneWave.Mission | SceneWave.AlwaysCrit }).Status;
        VguiPanel frame = status.WaveStatus.Enemies[0].FindChildByName("EnemyCountCritImageBG")!;

        status.WaveStatus.OnTick();
        frame.Visible.ShouldBeFalse();
        status.WaveStatus.OnTick();
        frame.Visible.ShouldBe(framed);
    }

    /// <summary>
    /// A kind twice in the support is shown once (:793), though counted twice in the width; one of a mission leaves its place empty (:867); and what a
    /// smaller wave has no use for goes.
    /// </summary>
    [Test]
    public void OnTick_AnIconTwice_IsShownOnceAndWhatIsLeftOverIsHidden()
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built(Spectator, Running, Scouts, Scouts, Scouts with { Flags = SceneWave.Mission, Count = 1 }, Buster);
        status.WaveStatus.OnTick();
        Shown(status.WaveStatus).Select(static enemy => enemy.Icon).ShouldBe(["scout", "sentry_buster"]);
        status.WaveStatus.Enemies[1].Visible.ShouldBeFalse();

        ((HudViewport)status.Parent!).SetState(state with { Wave = state.Wave! with { Classes = [Soldiers] } });
        status.WaveStatus.OnTick();
        Shown(status.WaveStatus).Select(static enemy => enemy.Icon).ShouldBe(["soldier"]);
    }

    /// <summary>A mission with none left stays before the wave, but for sentry busters and teleporters (:564); support that is not about is not watched for.</summary>
    [TestCase(10, "sniper,spy")]
    [TestCase(Running, "")]
    public void OnTick_WhatIsNotAbout_IsShownOnlyBeforeTheWave(int round, string expected)
    {
        TfWaveStatusPanel panel = Ticked(
            SceneTeams.Red, round,
            Snipers with { Active = false }, Buster with { Count = 0 }, Buster with { Icon = "teleporter", Count = 0 }, Buster with { Icon = "spy", Count = 0 });

        string.Join(',', Shown(panel).Select(static enemy => enemy.Icon)).ShouldBe(expected);
    }

    /// <summary>`cl_mvm_wave_status_visible_during_wave` shows a defender all of it, and `cl_hud_minmode` moves the row up by 12 (:629-634, :645).</summary>
    [TestCase(null, 0, 35, 32)]
    [TestCase("cl_mvm_wave_status_visible_during_wave", 1, 65, 32)]
    [TestCase("cl_hud_minmode", 0, 23, 20)]
    public void OnTick_ByTheWatchersSettings_ShowsMoreOrSitsHigher(string? setting, int shown, int tall, int y)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built(SceneTeams.Red, Running, Soldiers);
        HudViewport viewport = (HudViewport)status.Parent!;
        HudState set = state with { ConVars = new HudConVars(static _ => null, name => name == setting ? "1" : null) };
        viewport.SetState(set);
        status.WaveStatus.OnTick();

        (Shown(status.WaveStatus).Count, status.WaveStatus.FindChildByName("Background")!.Tall).ShouldBe((shown, tall));

        // The row's height is seen where there is one: before the wave.
        viewport.SetState(set with { RoundState = 10 });
        status.WaveStatus.OnTick();
        status.WaveStatus.Enemies[0].Y.ShouldBe(y);
    }

    /// <summary>The words of the count (:447-462).</summary>
    [TestCase(8, 0, "Wave 5 / 8")]
    [TestCase(0, 0, "Wave 5")]
    [TestCase(8, 1, "Wave 666")]
    public void OnTick_TheCount_IsOfHowManyOrHalloweens(int of, int popfile, string expected)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built(Spectator, Running, Giant);
        ((HudViewport)status.Parent!).SetState(state with { Wave = state.Wave! with { MaxCount = of, EventPopfileType = popfile } });
        status.WaveStatus.OnTick();

        status.WaveStatus.DialogVariable("wave_count").ShouldBe(expected);
    }

    /// <summary>
    /// The parent's place for it (:1804-1826): where the `.res` says until the spectator's bar comes, under that while it is shown, and at the top after;
    /// a change of team has it placed again.
    /// </summary>
    [Test]
    public void OnTick_TheSpectatorsBar_HasTheWaveUnderIt()
    {
        TfSpectatorGui? made = null;
        (TfHudMannVsMachineStatus status, HudState state) = Built(Spectator, Running, gui => made = gui, Giant);
        TfSpectatorGui bar = made!;
        bar.TopBar.Tall = 33;
        bar.Visible = false;
        status.WaveStatus.Y = 9;

        status.OnTick();
        status.WaveStatus.Y.ShouldBe(9, "the .res");

        bar.Visible = true;
        status.OnTick();
        status.WaveStatus.Y.ShouldBe(33);

        bar.TopBar.Tall = 40;
        status.OnTick();
        status.WaveStatus.Y.ShouldBe(33, "placed once");
        ((HudViewport)status.Parent!).SetState(state with { Team = SceneTeams.Red });
        status.OnTick();
        status.WaveStatus.Y.ShouldBe(40, "a change of team");

        bar.Visible = false;
        status.OnTick();
        status.WaveStatus.Y.ShouldBe(0);
    }

    /// <summary>The game's end hides it.</summary>
    [Test]
    public void OnTick_AtTheGamesEnd_IsHidden() => Ticked(Spectator, GameOver, Giant).Visible.ShouldBeFalse();

    /// <summary>`ShouldDraw` (:1772-1782): Mann vs. Machine alone, and never the freeze cam.</summary>
    [TestCase(true, 4, true)]
    [TestCase(true, 2, false)]
    [TestCase(false, 4, false)]
    public void ShouldDraw_ByModeAndCamera_IsTheEngines(bool mannVsMachine, int observerMode, bool draws)
    {
        (TfHudMannVsMachineStatus status, HudState state) = Built(Spectator, Running, Giant);

        status.ShouldDraw(state with { ObserverMode = observerMode, Rules = new SceneGameRules(mannVsMachine, 0, false) }).ShouldBe(draws);
    }

    private static List<(string Icon, string Count, int X)> Shown(TfWaveStatusPanel panel) =>
        [.. panel.Enemies.Where(static enemy => enemy.Visible).Select(static enemy => (enemy.Icon!["../hud/leaderboard_class_".Length..], enemy.DialogVariable("enemy_count")!, enemy.X))];

    private static TfWaveStatusPanel Ticked(int team, int round, params SceneWaveClass[] classes)
    {
        TfHudMannVsMachineStatus status = Built(team, round, classes).Status;
        status.WaveStatus.OnTick();
        return status.WaveStatus;
    }

    private static (TfHudMannVsMachineStatus Status, HudState State) Built(int team, int round, params SceneWaveClass[] classes) => Built(team, round, null, classes);

    private static (TfHudMannVsMachineStatus Status, HudState State) Built(int team, int round, Action<TfSpectatorGui>? spectatorGui, params SceneWaveClass[] classes)
    {
        const string image = "\"ControlName\" \"CTFImagePanel\" \"wide\" \"14\" \"tall\" \"14\" \"visible\" \"1\"";
        Dictionary<string, byte[]> files = new()
        {
            ["resource/UI/HudMannVsMachineStatus.res"] = Encoding.UTF8.GetBytes(
                "R { \"WaveStatusPanel\" { \"ControlName\" \"CWaveStatusPanel\" \"fieldName\" \"WaveStatusPanel\" \"wide\" \"600\" \"tall\" \"67\" \"visible\" \"1\" } }"),
            ["resource/UI/WaveStatusPanel.res"] = Encoding.UTF8.GetBytes("""
                R
                {
                    "Background" { "ControlName" "ScalableImagePanel" "fieldName" "Background" "xpos" "150" "ypos" "2" "wide" "200" "tall" "35" "visible" "1" }
                    "SeparatorBar" { "ControlName" "Panel" "fieldName" "SeparatorBar" "wide" "1" "tall" "30" "visible" "0" }
                    "SupportLabel" { "ControlName" "CExLabel" "fieldName" "SupportLabel" "wide" "60" "tall" "15" "visible" "0" "labelText" "S" }
                    "ProgressBar" { "ControlName" "ScalableImagePanel" "fieldName" "ProgressBar" "xpos" "211" "ypos" "20" "wide" "178" "tall" "10" "visible" "1" }
                    "ProgressBarBG" { "ControlName" "ScalableImagePanel" "fieldName" "ProgressBarBG" "xpos" "210" "ypos" "19" "wide" "180" "tall" "12" "visible" "1" }
                }
                """),
            ["resource/UI/EnemyCountPanel.res"] = Encoding.UTF8.GetBytes(
                "R { \"EnemyCountPanel\" { \"fieldName\" \"EnemyCountPanel\" \"wide\" \"20\" \"tall\" \"34\" \"visible\" \"0\" }" +
                " \"EnemyCountImage\" { " + image + " \"fieldName\" \"EnemyCountImage\" }" +
                " \"EnemyCountImageBG\" { \"ControlName\" \"Panel\" \"fieldName\" \"EnemyCountImageBG\" \"wide\" \"16\" \"tall\" \"16\" }" +
                " \"EnemyCountCritImageBG\" { " + image + " \"fieldName\" \"EnemyCountCritImageBG\" } }"),
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiContext context = new(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
        {
            Surface = new TextRecorder(),
            Read = files.GetValueOrDefault,
            Localize = static token => token == "TF_PVE_WaveCount" ? "Wave %s1" : null,
        };
        HudViewport viewport = new() { Wide = 640, Tall = 480, Context = context };
        HudState state = new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 1, Alive: true)
        {
            Team = team,
            RoundState = round,
            Rules = new SceneGameRules(true, 0, false),
            Wave = new SceneWave(classes, 5, 8, 40, BetweenWaves: false, 0),
        };
        viewport.SetState(state);

        TfSpectatorGui gui = new(viewport);
        spectatorGui?.Invoke(gui);
        TfHudMannVsMachineStatus status = new(viewport) { SpectatorGui = gui };
        VguiLayout.SolveTraverse(viewport, context, forceApplySchemeSettings: true);
        return (status, state);
    }
}
