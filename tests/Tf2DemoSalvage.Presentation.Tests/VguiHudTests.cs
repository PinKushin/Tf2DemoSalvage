using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The HUD with no install behind it: the condition the CI runner is in (docs/memory/ci-is-the-machine-without-tf2.md).</summary>
public sealed class VguiHudTests
{
    [Test]
    public void Frame_WithNoClientScheme_PaintsNothing()
    {
        // An install with no files opens as an empty `GameContent`, not a null one, so the window's `_game is null` guard
        // let the HUD run. With no `ClientScheme.res`, `Panel.BgColor` falls back to opaque white and the viewport panel
        // filled the screen with it — CI's capture was one colour, every pixel lit.
        VguiSurfaceHost host = new(_ => null, _ => null, new FpsPanelTests.SolidGdi(), _ => (0, 0));
        VguiHud hud = new(host, new EntityModelSet());

        host.BeginFrame(640, 480);
        hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: []));

        host.List.Quads.ShouldBeEmpty();
        host.List.Models.ShouldBeEmpty();
    }

    /// <summary>
    /// B941: `CHud::Init` loads the HUD's icons and lays its elements out at the client DLL's load (hud.cpp:395-475), long
    /// before a level's first frame, so the scheme loaded at the level's load is the one the first frame draws with; it is
    /// read once, and the first frame reads it no more.
    /// </summary>
    [Test]
    public void LoadScheme_BeforeTheFirstFrame_IsTheSchemeTheFrameUses()
    {
        int schemeReads = 0;
        VguiSurfaceHost host = new(
            path =>
            {
                if (path == "resource/ClientScheme.res")
                {
                    schemeReads++;
                    return [];
                }

                return null;
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));
        host.BeginFrame(640, 480);
        VguiHud hud = new(host, new EntityModelSet());

        hud.LoadScheme(Local.ConVars).ShouldBeTrue();
        int loaded = schemeReads;
        loaded.ShouldBeGreaterThan(0, "the control: the scheme was read at the load");
        host.BeginFrame(640, 480);
        hud.Frame(Local);

        schemeReads.ShouldBe(loaded);
    }

    /// <summary>
    /// B941: a second level's load on the same screen loads nothing again, as `CHud::Init` runs once; a new screen size
    /// does (`ClientModeShared::Layout`), the control.
    /// </summary>
    [Test]
    public void LoadScheme_ASecondLoadOnTheSameScreen_ReadsTheSchemeOnlyForANewSize()
    {
        int schemeReads = 0;
        VguiSurfaceHost host = new(
            path =>
            {
                if (path == "resource/ClientScheme.res")
                {
                    schemeReads++;
                    return [];
                }

                return null;
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));
        host.BeginFrame(640, 480);
        VguiHud hud = new(host, new EntityModelSet());
        hud.LoadScheme(Local.ConVars);
        int first = schemeReads;

        host.BeginFrame(640, 480);
        hud.LoadScheme(Local.ConVars);
        int same = schemeReads - first;
        host.BeginFrame(800, 600);
        hud.LoadScheme(Local.ConVars);

        // A reload reads it once; the first load read it twice, once for its presence (`first`, the control).
        first.ShouldBe(2);
        (same, schemeReads - first - same).ShouldBe((0, 1));
    }

    /// <summary>
    /// B941 review 1: a load on the same screen with `cl_hud_minmode` changed loads the scheme again, as the ConVar's change
    /// runs `hud_reloadscheme` (clientmode_tf.cpp:284-287). The control: the same load with it unchanged reads nothing.
    /// </summary>
    [Test]
    public void LoadScheme_OnTheSameScreenWithMinModeChanged_ReadsTheSchemeAgain()
    {
        int schemeReads = 0;
        VguiSurfaceHost host = new(
            path =>
            {
                if (path == "resource/ClientScheme.res")
                {
                    schemeReads++;
                    return [];
                }

                return null;
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));
        host.BeginFrame(640, 480);
        VguiHud hud = new(host, new EntityModelSet());
        hud.LoadScheme(Local.ConVars);
        int first = schemeReads;
        host.BeginFrame(640, 480);
        hud.LoadScheme(Local.ConVars);
        int unchanged = schemeReads - first;

        host.BeginFrame(640, 480);
        hud.LoadScheme(new HudConVars(null, name => name == "cl_hud_minmode" ? "1" : null));

        (unchanged, schemeReads - first - unchanged).ShouldBe((0, 1));
    }

    /// <summary>B941: with no `ClientScheme.res` there is no HUD to load, as <see cref="Frame_WithNoClientScheme_PaintsNothing"/>.</summary>
    [Test]
    public void LoadScheme_WithNoClientScheme_LoadsNothing()
    {
        VguiSurfaceHost host = new(_ => null, _ => null, new FpsPanelTests.SolidGdi(), _ => (0, 0));
        host.BeginFrame(640, 480);
        VguiHud hud = new(host, new EntityModelSet());

        hud.LoadScheme(Local.ConVars).ShouldBeFalse();
    }

    /// <summary>`restart_timer_time` reaches the crosshair, which `ListenForGameEvent`s it (tf_hud_crosshair.cpp:46).</summary>
    [Test]
    public void Frame_ACasualRestartTimerTime_ReachesTheCrosshair()
    {
        VguiHud hud = Hud();

        hud.Frame(Local, events: [RestartTimer(5)]);

        hud.Crosshair.TimeToHideUntil.ShouldBe(6f, "fired at 1.0, five seconds");
    }

    /// <summary>A seek restarts playback, which `LevelShutdown` (tf_hud_crosshair.cpp:103) clears the hide for.</summary>
    [Test]
    public void Frame_AReset_ClearsTheCrosshairsHide()
    {
        VguiHud hud = Hud();

        hud.Frame(Local, events: [RestartTimer(5)]);
        hud.Crosshair.TimeToHideUntil.ShouldBe(6f, "the control");
        hud.Frame(Local, reset: true);

        hud.Crosshair.TimeToHideUntil.ShouldBe(-1f);
    }

    /// <summary>B709: a panel shown on the first frame keeps the bar colour `CSpectatorGUI::ApplySchemeSettings` gave it, as the bar's own pass runs first (0x1800109e0).</summary>
    [Test]
    public void Frame_TheSpectatorGuiShownOnTheFirstFrame_KeepsItsTopBarColour()
    {
        VguiHud hud = Hud();
        HudState spectating = Local with { IsHltv = true };

        hud.Frame(spectating);
        hud.Frame(spectating);

        hud.SpectatorGui.Visible.ShouldBeTrue("the control");
        hud.SpectatorGui.TopBar.BgColor.ShouldBe(((byte)52, (byte)48, (byte)45, (byte)255));
    }

    /// <summary>
    /// B748: the recorder's observer mode entering the freeze cam is `show_freezepanel`, and leaving it `hide_freezepanel`
    /// (c_baseplayer.cpp:885-926). No demo carries either; the HUD derives them and the freeze panel hears them.
    /// </summary>
    [Test]
    public void Frame_TheRecorderEnteringAndLeavingTheFreezeCam_ShowsThenHidesTheFreezePanel()
    {
        VguiHud hud = Hud();
        Core.Scene.ScenePlayer killer = new(2, 0f, 0f, 0f, 3, 75, 3) { EntityHealth = 75, MaxHealth = 200 };
        HudState dead = Local with { Alive = false, ObserverMode = Core.Scene.ObserverModes.DeathCam, ObserverTarget = 2, Players = [killer] };

        hud.Frame(dead);
        hud.FreezePanel.Visible.ShouldBeFalse("the control: in the death cam");

        hud.Frame(dead with { ObserverMode = Core.Scene.ObserverModes.FreezeCam, CurTime = 2f });
        hud.FreezePanel.Visible.ShouldBeTrue();
        hud.FreezePanel.KillerIndex.ShouldBe(2);

        hud.Frame(Local with { CurTime = 7f });
        hud.FreezePanel.Visible.ShouldBeFalse();
    }

    /// <summary>
    /// The helper list runs from the greatest depth down (hud_element_helper.cpp:23-49), which at one z-position is the paint
    /// order: the scope and its charge at 100, a plain `DECLARE_HUDELEMENT` at 50 (hud_element_helper.h:51), the freeze panel
    /// and the one after a round (tf_hud_winpanel.cpp:34) at 1 (B998).
    /// </summary>
    [Test]
    public void VguiHud_ElementsOfUnequalDepth_AreMadeFromTheGreatestDown()
    {
        VguiHud hud = Hud();
        VguiPanel[] level = [.. System.Linq.Enumerable.Where(hud.Viewport.Children, static child => child.ZPos == 0 && child is not VguiAnimationController)];

        (level[0], level[1]).ShouldBe((hud.Scope, hud.ScopeCharge));
        System.Linq.Enumerable.TakeLast(System.Linq.Enumerable.Where(level, static panel => panel is IHudElement), 3).ShouldBe([hud.FreezePanel, hud.WinPanel, hud.WaitingForPlayers]);
        level.Length.ShouldBeGreaterThan(10, "the control: the rest are there");
    }

    private static VguiHud Hud()
    {
        VguiSurfaceHost host = EmptySchemeHost();

        host.BeginFrame(640, 480);
        return new VguiHud(host, new EntityModelSet());
    }

    private static HudState Local => new(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1, Players: []);

    private static HudGameEvent RestartTimer(int time) => new(
        new Core.Scene.SceneGameEvent(0, "restart_timer_time", new System.Collections.Generic.Dictionary<string, object?> { ["time"] = time }, new System.Collections.Generic.Dictionary<int, Core.Net.PlayerInfo>()) { Read = 0 },
        1f,
        [],
        1,
        new Core.Scene.SceneGameRules(false, 0, false) { MatchGroup = 7 },
        "cp_test",
        0);

    /// <summary>
    /// B709. Under `if_match`, TF2's `HudObjectiveTimePanel.res` gives the waiting label `wide "p1"`. `if_match` is asked for only `if ( TFGameRules() )`,
    /// so it arrives with the reload `CTFHudMatchStatus::OnThink` makes on the first match group, when the parent has its size. Read
    /// on the first pass, children first, `p1` took the default of 64 and clipped "WAITING FOR PLAYERS".
    /// </summary>
    [Test]
    public void Frame_TheMatchLabelsParentRelativeWidth_ReadsTheParentsResWidth()
    {
        static byte[] Res(string text) => System.Text.Encoding.UTF8.GetBytes(text);

        VguiSurfaceHost host = new(
            path => path switch
            {
                "resource/ClientScheme.res" => [],
                "resource/UI/HudMatchStatus.res" => Res("""
                    "x" { "ObjectiveStatusTimePanel" { "fieldName" "ObjectiveStatusTimePanel" "wide" "130" "tall" "150" } }
                    """),
                "resource/UI/HudObjectiveTimePanel.res" => Res("""
                    "x" { "WaitingForPlayersLabel" { "ControlName" "CExLabel" "fieldName" "WaitingForPlayersLabel" "wide" "78" "tall" "19" "if_match" { "proportionalToParent" "1" "wide" "p1" } } }
                    """),
                _ => null,
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));

        host.BeginFrame(640, 480);

        VguiHud hud = new(host, new EntityModelSet());

        HudState matchHud = Local with { ConVars = new HudConVars(name => name == "tf_use_match_hud" ? "1" : null) };

        hud.Frame(matchHud, reset: false);

        // `.res` hides these until a timer is live, and only a visible panel thinks or takes its scheme; the demo's first timer does this.
        VguiPanel panel = hud.MatchStatus.TimePanel;

        hud.MatchStatus.Visible = true;
        hud.Frame(matchHud, reset: false);
        panel.PerformApplySchemeSettings(hud.Viewport.Context.ShouldNotBeNull());

        panel.Wide.ShouldBe(130, "the control: the parent took its file's width");
        panel.FindChildByName("WaitingForPlayersLabel").ShouldNotBeNull().Wide.ShouldBe(129, "`p1` is the parent less one (Panel.cpp `ComputeWide`), and one pass read 63");
    }

    /// <summary>`CRoundCounterPanel::ApplySchemeSettings` loads its own file (tf_hud_match_status.cpp:92), which makes the indicators.</summary>
    [Test]
    public void Frame_TheRoundCountersOwnFile_MakesItsIndicators()
    {
        VguiSurfaceHost host = new(
            path => path switch
            {
                "resource/ClientScheme.res" => [],
                "resource/UI/HudRoundCounter.res" => System.Text.Encoding.UTF8.GetBytes("""
                    "x" { "RoundCounter" { "fieldName" "RoundCounter" "wide" "300" "RoundIndicatorPanel_kv" { "wide" "8" } } }
                    """),
                _ => null,
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));

        host.BeginFrame(640, 480);

        VguiHud hud = new(host, new EntityModelSet());
        HudState matchHud = Local with { ConVars = new HudConVars(name => name == "tf_use_match_hud" ? "1" : null) };

        hud.Frame(matchHud, reset: false);
        hud.MatchStatus.RoundCounter.PerformApplySchemeSettings(hud.Viewport.Context.ShouldNotBeNull());

        hud.MatchStatus.RoundCounter.BlueRoundIndicators.Count.ShouldBe(5);
        hud.MatchStatus.RoundCounter.Wide.ShouldBe(300, "the control: the file's own block reached the panel");
    }

    /// <summary>A host whose `ClientScheme.res` exists and is empty, and which holds no other file: the HUD runs on defaults.</summary>
    /// <param name="winPanel">What `WinPanel.res` says, and arena's; null for no such file.</param>
    /// <returns>The host.</returns>
    internal static VguiSurfaceHost EmptySchemeHost(string? winPanel = null) => new(
        path => path switch
        {
            "resource/ClientScheme.res" => [],
            "resource/UI/WinPanel.res" or "resource/UI/HudArenaWinPanel.res" when winPanel is not null => System.Text.Encoding.UTF8.GetBytes(winPanel),
            _ => null,
        },
        _ => null, new FpsPanelTests.SolidGdi(), _ => (0, 0));
}
