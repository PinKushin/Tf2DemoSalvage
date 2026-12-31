using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudStalemate` and `CHudBossHealthMeter` (tf_hud_stalemate.cpp, tf_hud_boss_health.cpp), B1309.</summary>
public sealed class TfHudRoundPanelsConformanceTests
{
    /// <summary>That sudden death began and why, by the reason and by whether it is arena's (tf_hud_stalemate.cpp:141-184); arena has one reason of its own and no other.</summary>
    [TestCase(1, 0, "mode", "join")]
    [TestCase(1, 1, "sudden death", "timer")]
    [TestCase(1, 2, "sudden death", "limit")]
    [TestCase(1, 3, "sudden death", "")]
    [TestCase(4, 0, "arena", "arena's reason")]
    [TestCase(4, 1, "arena", "")]
    public void Show_ASuddenDeath_SaysWhy(int gameType, int reason, string says, string why)
    {
        HudViewport viewport = Viewport();
        TfHudStalemate panel = Built(viewport, new TfHudStalemate(viewport));
        HudState state = State() with { Rules = SceneGameRules.Unsent with { GameType = gameType } };
        panel.ShouldDraw(state).ShouldBeFalse();

        panel.Show((reason, 10f), state);

        (((VguiLabel)panel.FindChildByName("StalemateLabel")!).Text, ((VguiLabel)panel.FindChildByName("ReasonLabel")!).Text).ShouldBe((says, why));
    }

    /// <summary>It is up for fifteen seconds (:84, :101), with the rest of the HUD hidden too, and a seek to where none was leaves none.</summary>
    [Test]
    public void ShouldDraw_ASuddenDeath_IsUpForFifteenSeconds()
    {
        HudViewport viewport = Viewport();
        TfHudStalemate panel = Built(viewport, new TfHudStalemate(viewport));
        HudState hidden = State() with { HideHud = HudVisibility.HideMiscStatus };
        panel.Show((0, 10f), hidden);

        (panel.ShouldDraw(hidden with { CurTime = 25f }), panel.ShouldDraw(hidden with { CurTime = 25.1f })).ShouldBe((true, false));
        panel.Show(null, hidden);
        panel.ShouldDraw(hidden).ShouldBeFalse();
    }

    /// <summary>Which of the two lines is up, until the wait is over (tf_hud_waitingforplayers_panel.cpp:97-122).</summary>
    [Test]
    public void HandleGameEvent_TheWaitForPlayers_HasItsTwoLines()
    {
        HudViewport viewport = Viewport();
        TfWaitingForPlayersPanel panel = Built(viewport, new TfWaitingForPlayersPanel(viewport));
        List<string> seen = [];

        foreach (string? name in (string?[])[null, "teamplay_waiting_begins", "teamplay_waiting_abouttoend", "teamplay_waiting_ends", "teamplay_waiting_begins", null])
        {
            panel.HandleGameEvent(name);
            seen.Add(!panel.ShouldDraw(State()) ? "none" : $"{panel.FindChildByName("WaitingForPlayersLabel")!.Visible} {panel.FindChildByName("WaitingForPlayersEndingLabel")!.Visible}");
        }

        seen.ShouldBe(["none", "True False", "False True", "none", "True False", "none"]);
        TfWaitingForPlayersPanel.ListensFor.Count.ShouldBe(3);
    }

    /// <summary>
    /// One leader against the other, by name, or by his team's where it has none or he was not sent (tf_hud_arena_vs_panel.cpp:114-175); for ten seconds, in arena alone, and gone as the
    /// event says so.
    /// </summary>
    [Test]
    public void HandleGameEvent_TheTwoLeaders_StandAgainstEachOther()
    {
        HudViewport viewport = Viewport();
        TfHudArenaVsPanel panel = Built(viewport, new TfHudArenaVsPanel(viewport));
        HudState state = State() with
        {
            Rules = SceneGameRules.Unsent with { GameType = SceneGameRules.GameTypeArena }, Names = new Dictionary<int, string> { [3] = "Ann", [4] = "Bob" },
            Players = [new ScenePlayer(3, 0f, 0f, 0f, SceneTeams.Blu, 125, 1)],
            Teams = [new SceneTeam(1), new SceneTeam(SceneTeams.Red) { Leader = 4 }, new SceneTeam(SceneTeams.Blu) { Leader = 3 }],
        };
        panel.ShouldDraw(state).ShouldBeFalse();

        panel.HandleGameEvent(Vs(true), state);
        (((VguiEditablePanel)panel.FindChildByName("bluepanel")!).DialogVariable("blueleader"), ((VguiEditablePanel)panel.FindChildByName("redpanel")!).DialogVariable("redleader"))
            .ShouldBe(("Team Ann", "Team RED"));
        (panel.ShouldDraw(state with { CurTime = 20f }), panel.ShouldDraw(state with { CurTime = 20.1f }), panel.ShouldDraw(state with { Rules = SceneGameRules.Unsent }))
            .ShouldBe((true, false, false));

        panel.HandleGameEvent(Vs(false), state);
        panel.ShouldDraw(state).ShouldBeFalse();

        static SceneGameEvent Vs(bool show) =>
            new(0, TfHudArenaVsPanel.Shows, new Dictionary<string, object?> { ["show"] = show }, new Dictionary<int, PlayerInfo>()) { Read = 0 };
    }

    /// <summary>The bar is as long as his health, green with its frame while he cannot be hurt, and stands lower while the recorder is dead (tf_hud_boss_health.cpp:100-157).</summary>
    [TestCase(1f, 0, 0, 168, 42, 255)]
    [TestCase(0.5f, 1, 0, 84, 42, 0)]
    [TestCase(0.5f, 0, 5, 84, 90, 255)]
    public void OnThink_ABoss_HasHisHealth(float health, int boss, int observes, int wide, int y, int red)
    {
        HudViewport viewport = Viewport();
        TfHudBossHealthMeter panel = Built(viewport, new TfHudBossHealthMeter(viewport));
        HudState state = State() with { ObserverMode = observes, Rules = SceneGameRules.Unsent with { BossHealth = health, BossState = boss } };
        viewport.SetState(state);
        VguiLayout.SolveTraverse(viewport, viewport.Context!);

        panel.ShouldDraw(state).ShouldBeTrue();
        (panel.FindChildByName("HealthBarPanel")!.Wide, panel.Y, panel.FindChildByName("StunMeter")!.Visible).ShouldBe((wide, y, false));
        ((int)((VguiImagePanel)panel.FindChildByName("BorderImage")!).DrawColor.Red,
            (int)((VguiImagePanel)((VguiEditablePanel)panel.FindChildByName("HealthBarPanel")!).FindChildByName("BarImage")!).DrawColor.Red).ShouldBe((red, red));
    }

    /// <summary>None without a boss, nor in the freeze cam (:79-97).</summary>
    [TestCase(0f, 0)]
    [TestCase(1f, ObserverModes.FreezeCam)]
    public void ShouldDraw_NoBossOrAFrozenPicture_IsFalse(float health, int observes)
    {
        HudViewport viewport = Viewport();
        new TfHudBossHealthMeter(viewport).ShouldDraw(State() with { ObserverMode = observes, Rules = SceneGameRules.Unsent with { BossHealth = health } }).ShouldBeFalse();
    }

    private static HudState State() => new(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1);

    private static T Built<T>(HudViewport viewport, T panel)
        where T : VguiPanel
    {
        VguiLayout.SolveTraverse(viewport, viewport.Context!, forceApplySchemeSettings: true);
        return panel;
    }

    private static HudViewport Viewport()
    {
        Dictionary<string, string> files = new()
        {
            ["resource/UI/HudStalemate.res"] = Block("StalemateLabel", "Label") + Block("ReasonLabel", "Label"),
            ["resource/UI/WaitingForPlayersPanel.res"] = Block("WaitingForPlayersLabel", "Label") + Block("WaitingForPlayersEndingLabel", "Label"),
            ["resource/UI/HudArenaVsPanel.res"] = Block("bluepanel", "EditablePanel") + Block("redpanel", "EditablePanel"),
            ["resource/UI/HudBossHealth.res"] = Block("BorderImage", "ImagePanel") + Block("StunMeter", "EditablePanel") + Block("HealthBarPanel", "EditablePanel", Block("BarImage", "ImagePanel")),
        };
        Dictionary<string, string> words = new()
        {
            ["TF_suddendeath_mode"] = "mode", ["TF_suddendeath"] = "sudden death", ["TF_suddendeath_join"] = "join", ["TF_suddendeath_timer"] = "timer",
            ["TF_suddendeath_limit"] = "limit", ["TF_Arena_SuddenDeathPanel"] = "arena", ["TF_Arena_SuddenDeathPanelReason"] = "arena's reason",
        };
        KeyValuesTree scheme = KeyValuesTree.Load(Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);

        return new HudViewport
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english")
            {
                Surface = new TextRecorder(), Read = path => files.TryGetValue(path, out string? file) ? Encoding.UTF8.GetBytes($"R {{ {file} }}") : null,
                Localize = words.GetValueOrDefault,
            },
        };

        static string Block(string name, string control, string inside = "") =>
            $"\"{name}\" {{ \"ControlName\" \"{control}\" \"fieldName\" \"{name}\" \"visible\" \"1\" \"wide\" \"100\" \"tall\" \"20\" {inside} }} ";
    }
}
