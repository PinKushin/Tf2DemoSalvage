using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`CHudNotificationPanel` (tf_hud_notification_panel.cpp): what the server tells the recorder in the middle of his screen, B1309.</summary>
public sealed class TfHudNotificationPanelConformanceTests
{
    private readonly List<string> _read = [];

    [SetUp]
    public void Forget() => _read.Clear();

    /// <summary>Which file by the number and his team, and how long it stands (:335-560, tf_shareddefs.h:1731-1772): three seconds, or as long as its own.</summary>
    [TestCase(0, SceneTeams.Blu, "your_flag_taken_blue", 3f)]
    [TestCase(1, SceneTeams.Red, "your_flag_dropped_red", 3f)]
    [TestCase(2, SceneTeams.Red, "your_flag_returned_red", 3f)]
    [TestCase(3, SceneTeams.Red, "your_flag_captured_red", 3f)]
    [TestCase(4, SceneTeams.Red, "enemy_flag_taken_red", 3f)]
    [TestCase(5, SceneTeams.Blu, "enemy_flag_dropped_blue", 3f)]
    [TestCase(6, SceneTeams.Red, "enemy_flag_returned_red", 3f)]
    [TestCase(7, 0, "enemy_flag_captured_red", 3f)]
    [TestCase(8, SceneTeams.Red, "touching_enemy_ctf_cap_red", 3f)]
    [TestCase(9, SceneTeams.Red, "no_invuln_with_flag_red", 3f)]
    [TestCase(10, SceneTeams.Blu, "no_tele_with_flag_blue", 3f)]
    [TestCase(11, SceneTeams.Blu, "special", 3f)]
    [TestCase(12, SceneTeams.Blu, "golden_wrench", 3f)]
    [TestCase(13, SceneTeams.Red, "rd_robot_attacked_red", 3f)]
    [TestCase(14, SceneTeams.Red, "how_to_control_ghost", 10f)]
    [TestCase(15, SceneTeams.Red, "how_to_control_kart", 10f)]
    [TestCase(16, SceneTeams.Red, "passtime_howto", 10f)]
    [TestCase(17, SceneTeams.Red, "passtime_no_tele", 3f)]
    [TestCase(18, SceneTeams.Red, "passtime_no_carry", 3f)]
    [TestCase(19, SceneTeams.Red, "passtime_no_invuln", 3f)]
    [TestCase(20, SceneTeams.Red, "passtime_no_disguise", 3f)]
    [TestCase(21, SceneTeams.Red, "passtime_no_cloak", 3f)]
    [TestCase(22, SceneTeams.Red, "passtime_no_oob", 3f)]
    [TestCase(23, SceneTeams.Red, "passtime_no_holster", 3f)]
    [TestCase(24, SceneTeams.Red, "passtime_no_taunt", 3f)]
    [TestCase(25, SceneTeams.Red, "competitive_gc_down", 20f)]
    [TestCase(26, SceneTeams.Red, "truce_start", 10f)]
    [TestCase(27, SceneTeams.Red, "truce_end", 10f)]
    [TestCase(28, SceneTeams.Red, "how_to_control_ghost_no_respawn", 10f)]
    [TestCase(29, SceneTeams.Red, null, 3f)]
    public void HandleUserMessage_ANotice_ReadsItsFileAndStandsForItsTime(int type, int team, string? file, float seconds)
    {
        (TfHudNotificationPanel panel, HudState state) = Built();
        state = state with { Team = team };
        panel.ShouldDraw(state).ShouldBeFalse("nothing was told yet");
        _read.Clear();

        panel.HandleUserMessage(Notice((byte)type, 0), state);

        _read.RemoveAll(static path => path.EndsWith("base_notification.res", System.StringComparison.Ordinal)).ShouldBePositive("the base is read anew under it");
        _read.ShouldBe(file is null ? [] : [$"resource/UI/notifications/notify_{file}.res"]);
        panel.ShouldDraw(state with { CurTime = 10f + seconds }).ShouldBeTrue();
        panel.ShouldDraw(state with { CurTime = 10.1f + seconds }).ShouldBeFalse();
    }

    /// <summary>How a ghost or a kart is steered is told each time, where TF2 tells one watcher three times (:64-67, :112-127; docs/ABOVE-VALVE.md).</summary>
    [TestCase(14)]
    [TestCase(15)]
    [TestCase(28)]
    public void HandleUserMessage_HowToSteerAFourthTime_IsToldAgain(int type)
    {
        (TfHudNotificationPanel panel, HudState state) = Built();

        for (int time = 0; time < 4; time++)
        {
            panel.Reset();
            panel.HandleUserMessage(Notice((byte)type, 0), state);
        }

        panel.ShouldDraw(state).ShouldBeTrue();
    }

    /// <summary>A body cut short reads as `bf_read` does, 0 past its end, and a text stops at 255 letters (:149).</summary>
    [Test]
    public void HandleUserMessage_ABodyCutShortOrTooLong_IsReadAsFarAsItGoes()
    {
        (TfHudNotificationPanel panel, HudState state) = Built();
        VguiLabel label = (VguiLabel)panel.FindChildByName("Notification_Label")!;

        panel.HandleUserMessage(Notice(), state);
        _read.ShouldContain("resource/UI/notifications/notify_your_flag_taken_red.res");
        panel.HandleUserMessage(new SceneUserMessage(1, 21, Encoding.UTF8.GetBytes("ab")) { Name = SceneUserMessage.HudNotifyCustom }, state);
        (label.Text, ((VguiImagePanel)panel.FindChildByName("Notification_Background")!).ImageName).ShouldBe(("ab", "../hud/notification_black"));
        panel.HandleUserMessage(Words(new string('x', 300), string.Empty, SceneTeams.Red), state);
        label.Text.ShouldBe(new string('x', 255));
    }

    /// <summary>The watcher's own time for them (`tf_hud_notification_duration`, :29), for a map's words too.</summary>
    [Test]
    public void HandleUserMessage_WithATimeOfHisOwn_StandsForThat()
    {
        (TfHudNotificationPanel panel, HudState state) = Built();
        state = state with { ConVars = TestConVars.Of(("tf_hud_notification_duration", "7")) };
        panel.HandleUserMessage(Words("hello", string.Empty, 0), state);
        (panel.ShouldDraw(state with { CurTime = 17f }), panel.ShouldDraw(state with { CurTime = 17.1f })).ShouldBe((true, false));
    }

    /// <summary>With the small HUD there is none but one the server insists on (:101-107, :143).</summary>
    [TestCase("0", 0, true)]
    [TestCase("1", 0, false)]
    [TestCase("1", 1, true)]
    public void HandleUserMessage_WithTheSmallHud_ShowsOnlyWhatIsForced(string small, int forced, bool shows)
    {
        (TfHudNotificationPanel panel, HudState state) = Built();
        state = state with { ConVars = TestConVars.Of(("cl_hud_minmode", small)) };
        panel.HandleUserMessage(Notice(0, (byte)forced), state);
        panel.ShouldDraw(state).ShouldBe(shows);

        panel.Reset();
        panel.HandleUserMessage(Words("hello", "icon", SceneTeams.Red), state);
        panel.ShouldDraw(state).ShouldBe(small == "0");
    }

    /// <summary>A map's own words, with its ground by the team it names (:140-196), as wide as they are and in the middle (:259-300), a key's name in place of its command.</summary>
    [TestCase("hello", SceneTeams.Red, "hello", "../hud/score_panel_red_bg")]
    [TestCase("#Told", SceneTeams.Blu, "press E", "../hud/score_panel_blue_bg")]
    [TestCase("hello", 0, "hello", "../hud/notification_black")]
    public void HandleUserMessage_AMapsWords_StandInTheMiddle(string text, int team, string shown, string ground)
    {
        (TfHudNotificationPanel panel, HudState state) = Built();
        panel.HandleUserMessage(Words(text, "ico", team), state);
        VguiLayout.SolveTraverse(HudViewport.Of(panel)!, HudViewport.Of(panel)!.Context!);
        VguiLabel label = (VguiLabel)panel.FindChildByName("Notification_Label")!;
        VguiImagePanel background = (VguiImagePanel)panel.FindChildByName("Notification_Background")!;

        (label.Text, background.ImageName).ShouldBe((shown, ground));

        if (shown == "hello")
        {
            // Five letters of 10: 8 + 3 * 50 / 184 at either end, the icon's 20 and 5 before the words.
            label.Wide.ShouldBe(50);
            (background.X, background.Wide, panel.FindChildByName("Notification_Icon")!.X, label.X).ShouldBe((273, 92, 282, 307));
        }
    }

    private static SceneUserMessage Notice(params byte[] body) => new(1, 20, body) { Name = SceneUserMessage.HudNotify };

    private static SceneUserMessage Words(string text, string icon, int team) =>
        new(1, 21, (byte[])[.. Encoding.UTF8.GetBytes(text), 0, .. Encoding.UTF8.GetBytes(icon), 0, (byte)team]) { Name = SceneUserMessage.HudNotifyCustom };

    private (TfHudNotificationPanel Panel, HudState State) Built()
    {
        const string Base = """
            R
            {
                "Notification_Background" { "ControlName" "CImagePanel" "fieldName" "Notification_Background" "wide" "140" "tall" "44" "visible" "1" }
                "Notification_Icon" { "ControlName" "CIconPanel" "fieldName" "Notification_Icon" "wide" "20" "tall" "20" "visible" "1" }
                "Notification_Label" { "ControlName" "CExLabel" "fieldName" "Notification_Label" "font" "Default" "wide" "200" "tall" "20" "visible" "1" "labelText" "" }
            }
            """;
        KeyValuesTree scheme = KeyValuesTree.Load(
            Encoding.UTF8.GetBytes("Scheme { Colors { } Borders { } Fonts { \"Default\" { \"1\" { \"name\" \"Arial\" \"tall\" \"12\" } } } }"), "scheme.res", static _ => null);
        VguiScheme colors = VguiScheme.Load(scheme);
        VguiSchemeFonts fonts = VguiSchemeFonts.Load(scheme, new VguiFontManager(new FakeGdi()), static _ => null, "english", 480);
        HudViewport viewport = new()
        {
            Wide = 640, Tall = 480,
            Context = new VguiContext(colors, VguiBorders.Load(scheme, colors, 480), scheme.Find("Fonts")!, 640, 480, "english", fonts)
            {
                Surface = new TextRecorder(),
                Read = path =>
                {
                    _read.Add(path);
                    return path.EndsWith("base_notification.res", System.StringComparison.Ordinal) ? Encoding.UTF8.GetBytes(Base) : null;
                },
                Localize = static token => token.TrimStart('#') == "Told" ? "press %+use%" : null,
            },
        };
        TfHudNotificationPanel panel = new(viewport) { Wide = 640, Tall = 100 };
        VguiLayout.SolveTraverse(viewport, viewport.Context, forceApplySchemeSettings: true);
        HudState state = new HudState(InGame: true, HasLocalPlayer: true, HideHud: 0, Health: 100, Alive: true, CurTime: 10f, LocalIndex: 1) with
        {
            ConVars = TestConVars.Of(), Rules = SceneGameRules.Unsent, KeyLookupBinding = static command => command == "use" ? "e" : null,
        };
        viewport.SetState(state);

        return (panel, state);
    }
}
