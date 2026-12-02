using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>Pass Time's event text across a seek's reset frame (D270, above Valve; B876 fix 15, item 2 (a)).</summary>
public sealed class VguiHudPasstimeSeekTests
{
    /// <summary>
    /// **A seek lands on the playthrough's Pass Time notice** (D270, above Valve; B876 fix 15): three passes, two before the
    /// window (heard by the reset frame's replay) and one inside it. The playthrough at 1x queued each at its own tick and
    /// played them in turn, so at the landing the second — "bravo" — shows, the third waiting. The seek's reset frame guesses
    /// the state before its replayed events (not at its next tick, which emptied the queue they had just filled), steps the
    /// event text to each event's own `curtime` and then to the frame's, and its window frames tick it a frame at a time.
    /// Red before: "alpha" showed, started at the reset frame, "bravo" lost to the next tick's `Clear`.
    /// </summary>
    [Test]
    public void Frame_ASeeksLanding_ShowsThePlaythroughsPasstimeNotice()
    {
        const int target = 960;
        const int first = target - 133;
        Dictionary<int, string> passes = new() { [700] = "alpha", [760] = "bravo", [890] = "charlie" };

        (VguiSurfaceHost played, VguiHud playthrough) = Rig();

        for (int tick = 600; tick <= target; tick++)
        {
            Frame(played, playthrough, tick, passes.Where(pass => pass.Key == tick), reset: tick == 600, paint: true);
        }

        TfHudPasstimeEventText shown = playthrough.ObjectiveStatus.Passtime.BallStatus.EventText;

        (shown.State, Title(playthrough), shown.Queued).ShouldBe(
            (TfHudPasstimeEventText.Stage.Show, "bravo", 1), "the control: the second notice shows, the third waits");

        (VguiSurfaceHost host, VguiHud sought) = Rig();

        // The moment drawn before, minutes on, then the seek: the reset frame hears what the feed replays before the window.
        Frame(host, sought, 9000, [], reset: true, paint: true);
        Frame(host, sought, first, passes.Where(pass => pass.Key <= first), reset: true, paint: false);

        for (int tick = first + 1; tick < target; tick++)
        {
            Frame(host, sought, tick, passes.Where(pass => pass.Key == tick), reset: false, paint: false);
        }

        Frame(host, sought, target, [], reset: false, paint: true);

        TfHudPasstimeEventText landed = sought.ObjectiveStatus.Passtime.BallStatus.EventText;

        (landed.State, Title(sought), landed.Queued).ShouldBe((shown.State, Title(playthrough), shown.Queued));
    }

    /// <summary>The ticks' length: TF2's.</summary>
    private const float Interval = 0.015f;

    /// <summary>The event text's title label's text.</summary>
    private static string Title(VguiHud hud) =>
        ((VguiLabel)hud.ObjectiveStatus.Passtime.BallStatus.FindChildByName("EventTitleLabel").ShouldNotBeNull()).Text;

    /// <summary>One HUD frame at a tick, hearing the passes given.</summary>
    private static void Frame(
        VguiSurfaceHost host, VguiHud hud, int tick, IEnumerable<KeyValuePair<int, string>> passes, bool reset, bool paint)
    {
        HudState state = At(tick);
        List<HudGameEvent> events = [.. passes.Select(pass => Pass(pass.Key, pass.Value))];

        host.BeginFrame(640, 480);
        hud.Frame(state, events, reset: reset, paint: paint);
    }

    /// <summary>Player 2 catches player 3's pass at a tick, named <paramref name="catcher"/>.</summary>
    private static HudGameEvent Pass(int tick, string catcher) => new(
        new SceneGameEvent(
            tick,
            "pass_pass_caught",
            new Dictionary<string, object?> { ["catcher"] = (short)2, ["passer"] = (short)3 },
            new Dictionary<int, PlayerInfo>
            {
                [2] = new PlayerInfo(catcher, 12, string.Empty, 2, false, false),
                [3] = new PlayerInfo("passer", 13, string.Empty, 3, false, false),
            })
        {
            Read = tick,
        },
        tick * Interval,
        Players,
        1,
        default,
        "maps/pass_test.bsp",
        0)
    {
        Client = (tick * Interval, Interval),
    };

    /// <summary>The recorder and the two passers, all on RED.</summary>
    private static readonly IReadOnlyList<ScenePlayer> Players =
    [
        new ScenePlayer(1, 0f, 0f, 0f, 2, 125, 1),
        new ScenePlayer(2, 0f, 0f, 0f, 2, 125, 1),
        new ScenePlayer(3, 0f, 0f, 0f, 2, 125, 1),
    ];

    /// <summary>The recorder in a Pass Time round at a tick, both clocks at its demo time, player 2 carrying the ball.</summary>
    private static HudState At(int tick) =>
        new(true, true, 0, 125, true, Team: 2, LocalIndex: 1)
        {
            CurTime = tick * Interval,
            RealTime = tick * Interval,
            Players = Players,
            Passtime = new ScenePasstime([.. new (float, float, float)[16]], 2, float.MaxValue, 0, 300, 2, default, 2, 0, 0, []),
        };

    /// <summary>A HUD whose Pass Time ball status has every control its scheme pass asks for, and one localised title.</summary>
    private static (VguiSurfaceHost Host, VguiHud Hud) Rig()
    {
        VguiSurfaceHost host = new(
            path => path switch
            {
                "resource/ClientScheme.res" => [],
                "resource/UI/HudPasstimeBallStatus.res" => """
                    "resource/UI/HudPasstimeBallStatus.res"
                    {
                        "ProgressBallIcon" { "ControlName" "ImagePanel" "fieldName" "ProgressBallIcon" }
                        "ProgressBallCarrierName" { "ControlName" "Label" "fieldName" "ProgressBallCarrierName" }
                        "ProgressLevelBar" { "ControlName" "EditablePanel" "fieldName" "ProgressLevelBar" }
                        "ProgressSelfPlayerIcon" { "ControlName" "ImagePanel" "fieldName" "ProgressSelfPlayerIcon" }
                        "BallPowerMeterFillContainer" { "ControlName" "EditablePanel" "fieldName" "BallPowerMeterFillContainer" "wide" "100" }
                        "BallPowerMeterFill" { "ControlName" "ImagePanel" "fieldName" "BallPowerMeterFill" }
                        "BallPowerMeterFrame" { "ControlName" "EditablePanel" "fieldName" "BallPowerMeterFrame" }
                        "BallPowerMeterFinalSectionContainer" { "ControlName" "EditablePanel" "fieldName" "BallPowerMeterFinalSectionContainer" }
                        "EventTitleLabel" { "ControlName" "Label" "fieldName" "EventTitleLabel" }
                        "EventDetailLabel" { "ControlName" "Label" "fieldName" "EventDetailLabel" }
                        "EventBonusLabel" { "ControlName" "Label" "fieldName" "EventBonusLabel" }
                    }
                    """u8.ToArray(),
                // A localisation file is UTF-16 with its byte order mark, or ignored (`AddFile`).
                "resource/tf_english.txt" =>
                [
                    0xFF, 0xFE,
                    .. System.Text.Encoding.Unicode.GetBytes(
                        "\"lang\" { \"Language\" \"English\" \"Tokens\" { \"Msg_PasstimeEventPassTitle\" \"%subject%\" } }"),
                ],
                _ => null,
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));

        return (host, new VguiHud(host, new EntityModelSet()));
    }
}
