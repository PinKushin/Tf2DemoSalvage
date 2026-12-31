using System.Collections.Generic;
using System.Text;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>`teamplay_update_timer`, which the client makes itself as the rules change (teamplayroundbased_gamerules.cpp:3735-3747, B1333).</summary>
public sealed class VguiHudTimerTests
{
    private const string TimePanel =
        """
        "Resource/UI/HudObjectiveTimePanel.res"
        {
            "OvertimeLabel" { "ControlName" "CExLabel" "fieldName" "OvertimeLabel" "visible" "0" }
            "OvertimeBG" { "ControlName" "Panel" "fieldName" "OvertimeBG" "visible" "0" }
            "WaitingForPlayersLabel" { "ControlName" "CExLabel" "fieldName" "WaitingForPlayersLabel" "visible" "0" }
            "WaitingForPlayersBG" { "ControlName" "Panel" "fieldName" "WaitingForPlayersBG" "visible" "0" }
            "SetupLabel" { "ControlName" "CExLabel" "fieldName" "SetupLabel" "visible" "0" }
            "SetupBG" { "ControlName" "Panel" "fieldName" "SetupBG" "visible" "0" }
        }
        """;

    /// <summary>A Medic's sign of who calls for him is the client's to make and to take off (B1342).</summary>
    [Test]
    public void Frame_OneCallsForTheMedic_HasASignOnTheScreen()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());

        Seen(new MedicCaller(2, 5f));
        hud.MedicCallers.Panels.ShouldHaveSingleItem().Sign.Caller.ShouldBe(2);
        Seen();
        hud.MedicCallers.Panels.ShouldBeEmpty();

        void Seen(params MedicCaller[] signs)
        {
            host.BeginFrame(640, 480);
            hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1) { MedicCallers = signs });
        }
    }

    /// <summary>The announcer's warning of a capture is heard once as it is given, and not again where a jump lands (B1337).</summary>
    [Test]
    public void Frame_ACaptureWarningIsGiven_IsHeardOnce()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;

        Seen(["a"]);
        said.ShouldBeEmpty("given before the first frame");
        Seen(["a", "b", "c"]);
        said.ShouldBe(["b", "c"], "two in one frame are both heard");
        Seen(["a", "b", "c"]);
        Seen(["a", "b", "c", "d", "e"], reset: true);
        said.Count.ShouldBe(2);
        Seen(["a", "b", "c", "d", "e", "f"]);
        said.ShouldBe(["b", "c", "f"]);

        void Seen(string[] warnings, bool reset = false)
        {
            host.BeginFrame(640, 480);
            hud.Frame(
                new HudState(true, true, 0, 100, true, 100, 150, 1f, 2, LocalIndex: 1)
                {
                    Objectives = new SceneObjectives([], string.Empty, new Dictionary<int, string>()) { Warnings = warnings },
                },
                reset: reset);
        }
    }

    /// <summary>One timer all along, so nothing but the rules' own change tells the panel, and no demo carries the event.</summary>
    [Test]
    public void Frame_TheRulesChangeUnderOneTimer_ChangesTheTimersLabels()
    {
        VguiSurfaceHost host = new(
            static path => path switch
            {
                "resource/ClientScheme.res" => [],
                "resource/UI/HudObjectiveTimePanel.res" => Encoding.UTF8.GetBytes(TimePanel),
                _ => null,
            },
            static _ => null, new FpsPanelTests.SolidGdi(), static _ => (0, 0));
        VguiHud hud = new(host, new EntityModelSet());
        float time = 10f;
        List<string> said = [];
        hud.Viewport.SoundEmitter = said.Add;

        Shown(new SceneGameRules(false, 0, false) { WaitingForPlayers = true }).ShouldBe((true, false, false));
        Shown(new SceneGameRules(false, 0, false) { Setup = true }).ShouldBe((false, true, false));
        Shown(new SceneGameRules(false, 0, false)).ShouldBe((false, false, false));
        said.ShouldBeEmpty();
        Shown(new SceneGameRules(false, 0, false) { Overtime = true }).ShouldBe((false, false, true));

        // `HandleOvertimeBegin` (tf_gamerules.cpp:18541), once, and again as the server's event reminds (:18326, B1334).
        said.ShouldBe(["Game.Overtime"]);
        SceneGameEvent nag = new(20, "overtime_nag", new Dictionary<string, object?>(), new Dictionary<int, Core.Net.PlayerInfo>()) { Read = 1 };
        Shown(new SceneGameRules(false, 0, false) { Overtime = true }, new HudGameEvent(nag, time, [], 1, default, string.Empty, 0));
        said.ShouldBe(["Game.Overtime", "Game.Overtime"]);
        VguiHud.ListensFor.ShouldContain("overtime_nag");

        // A jump out of it and one back into it: the label is there, and nobody says that it begins.
        Shown(new SceneGameRules(false, 0, false), reset: true).Overtime.ShouldBeFalse();
        Shown(new SceneGameRules(false, 0, false) { Overtime = true }, reset: true).Overtime.ShouldBeTrue();
        said.Count.ShouldBe(2);

        (bool Waiting, bool Setup, bool Overtime) Shown(SceneGameRules rules, HudGameEvent? fired = null, bool reset = false)
        {
            for (int frame = 0; frame < 3; frame++)
            {
                time += 0.2f;
                host.BeginFrame(640, 480);
                hud.Frame(new HudState(true, true, 0, 100, true, 100, 150, time, 2, LocalIndex: 1)
                {
                    ServerTime = time,
                    Rules = rules with { Present = true, TimerToShowInHud = 42 },
                    RoundTimers = [new SceneRoundTimer(42) { EndTime = 300f, MaxLength = 600, Length = 600, State = SceneRoundTimer.StateNormal, ShowInHud = true, ShowTimeRemaining = true }],
                }, frame == 0 && fired is { } told ? [told] : [], reset: reset && frame == 0);
            }

            TfHudTimeStatus panel = hud.MatchStatus.TimePanel;
            return (Visible("WaitingForPlayersLabel"), Visible("SetupLabel"), Visible("OvertimeLabel"));

            bool Visible(string label) => panel.FindChildByName(label).ShouldNotBeNull().Visible;
        }
    }
}
