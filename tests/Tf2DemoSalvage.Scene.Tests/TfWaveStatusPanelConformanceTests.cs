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
    [TestCase(9, 42)]
    [TestCase(39, 180)]
    public void OnTick_TheBar_IsWhatIsLeftOfTheWave(int left, int wide)
    {
        TfWaveStatusPanel panel = Ticked(Spectator, Running, Giant, Soldiers with { Count = left }, Snipers);

        (panel.ProgressBar.X, panel.ProgressBar.Wide, panel.ProgressBarFrame.Wide).ShouldBe((211, wide + (left == 9 ? 4 : 0), 182));
    }

    /// <summary>The game's end hides it, and in another mode it is not asked.</summary>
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

    private static (TfHudMannVsMachineStatus Status, HudState State) Built(int team, int round, params SceneWaveClass[] classes)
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

        TfHudMannVsMachineStatus status = new(viewport, new TfSpectatorGui(viewport));
        VguiLayout.SolveTraverse(viewport, context, forceApplySchemeSettings: true);
        return (status, state);
    }
}
