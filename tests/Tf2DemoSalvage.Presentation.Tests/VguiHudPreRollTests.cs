using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A seek's HUD pre-roll (D275, above Valve; B876): the reset frame at the HUD's reach before the target, then a frame a tick
/// to the landing, as `FramePresenter` runs it (<c>FramePresenterHudTests.ShowMoment_OnceTheHudExists_AsksTheWindowAtEachTickOfTheHudsReach</c>),
/// against the playthrough a frame a tick from the demo's start. Each control is the shape before D275: the reset at the
/// scene's 133-tick window, hearing what came before it at once.
/// </summary>
public sealed class VguiHudPreRollTests
{
    private const int Target = 1000;

    /// <summary>The ticks' length: TF2's.</summary>
    private const float Interval = 0.015f;

    /// <summary>The scene's window's first tick, where the reset frame was until D275.</summary>
    private const int WindowFirst = Target - 133;

    /// <summary>The HUD pre-roll's first tick at the defaults.</summary>
    private static int PreRollFirst => Target - WindowReach.HudTicks(new WindowSettings(), Interval);

    /// <summary>
    /// **A freeze cam entered before the window fires `freezecam_started` at the playthrough's time** (B876 fix 15, open (b)):
    /// the recorder dies into the freeze cam 150 ticks before the target, so `freezecam_started` fires the first frame a
    /// travel time (0.4 s) after the entry, and the snapshot prompt is due 1.25 s after that (`ShowSnapshotPanelIn`,
    /// tf_hud_freezepanel.cpp:256). The pre-roll hears the entry and lands on the playthrough's time; the control — a reset
    /// inside the freeze cam, `FreezeEvents.Advance` forgetting the mode — enters it at the reset frame.
    /// </summary>
    [Test]
    public void Frame_ASeekIntoAFreezeCamEnteredBeforeTheWindow_FiresFreezecamStartedAtThePlaythroughsTime()
    {
        const int entered = Target - 150;

        HudState At(int tick) => Recorder(tick) with
        {
            ObserverMode = tick >= entered ? ObserverModes.FreezeCam : 0,
            ObserverTarget = tick >= entered ? 2 : 0,
        };

        static float Due(VguiHud hud) => hud.FreezePanel.ShowSnapshotAt;

        float due = Play(0, At, NoEvents, Due);

        due.ShouldBe(((entered + 27) * Interval) + 1.25f, 1e-4f, "the control: started 27 ticks (0.405 s) after the entry");
        Play(WindowFirst, At, NoEvents, Due).ShouldBe(((WindowFirst + 27) * Interval) + 1.25f, 1e-4f, "the control: the window's reset enters the freeze cam itself");
        Play(PreRollFirst, At, NoEvents, Due).ShouldBe(due);
    }

    /// <summary>
    /// **Robot destruction's score blink from before the window is the playthrough's** (B876 fix 15, open (c)): a
    /// `rd_team_points_changed` for BLU 200 ticks before the target blinks the blue bar from its own `ServerTime`
    /// (`OnTeamPointsChanged`, tf_hud_robot_destruction_status.cpp). The pre-roll hears it at its own tick; the control —
    /// the window's reset hearing it with the window's replay — blinks from the reset frame's.
    /// </summary>
    [Test]
    public void Frame_ASeekPastARobotDestructionScoreBeforeTheWindow_BlinksFromThePlaythroughsTime()
    {
        const int scored = Target - 200;
        SceneRobotDestruction logic = new(false, 300, 7, 4, 0, 0, 0f, 0f, 45f, string.Empty, 0f, []);

        HudState At(int tick) => Recorder(tick) with { RobotDestruction = logic };

        IReadOnlyList<HudGameEvent> EventsAt(int from, int tick) => from < scored && scored <= tick ? [Score(scored)] : [];

        static float Blinked(VguiHud hud) => hud.ObjectiveStatus.RobotDestruction?.BlueProgressBar.LastScoreTime ?? 0f;

        float blinked = Play(0, At, EventsAt, Blinked);

        blinked.ShouldBe(scored * Interval, 1e-4f, "the control: the playthrough blinked at the score");
        Play(WindowFirst, At, EventsAt, Blinked).ShouldBe(WindowFirst * Interval, 1e-4f, "the control: the window's reset blinks at itself");
        Play(PreRollFirst, At, EventsAt, Blinked).ShouldBe(blinked);
    }

    /// <summary>No events at any tick.</summary>
    private static IReadOnlyList<HudGameEvent> NoEvents(int from, int tick) => [];

    /// <summary>
    /// A HUD that drew another moment first, then heard a reset frame at <paramref name="from"/> — every event at or before it
    /// — then a frame a tick, each with its tick's events, to the painted target; the latest of what <paramref name="seen"/>
    /// read after each frame from the reset on (a value an element sets once and a later frame may clear).
    /// </summary>
    private static float Play(int from, Func<int, HudState> at, Func<int, int, IReadOnlyList<HudGameEvent>> eventsAt, Func<VguiHud, float> seen)
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        float latest = 0f;

        host.BeginFrame(640, 480);
        hud.Frame(Recorder(Target + 5000), reset: false, paint: true);

        for (int tick = from; tick <= Target; tick++)
        {
            host.BeginFrame(640, 480);
            hud.Frame(at(tick), eventsAt(tick == from ? int.MinValue : tick - 1, tick), reset: tick == from, paint: tick == Target);
            latest = Math.Max(latest, seen(hud));
        }

        return latest;
    }

    /// <summary>The recorder on BLU, alive, both clocks and the server's at the tick's demo time.</summary>
    private static HudState Recorder(int tick) =>
        new(true, true, 0, 125, true, Team: 3, LocalIndex: 1)
        {
            CurTime = tick * Interval,
            RealTime = tick * Interval,
            ServerTime = tick * Interval,
            Players = Players,
        };

    /// <summary>The recorder and his killer, BLU and RED.</summary>
    private static readonly IReadOnlyList<ScenePlayer> Players =
    [
        new ScenePlayer(1, 0f, 0f, 0f, 3, 125, 1),
        new ScenePlayer(2, 0f, 0f, 0f, 2, 125, 1),
    ];

    /// <summary>BLU scores 10 points at a tick.</summary>
    private static HudGameEvent Score(int tick) => new(
        new SceneGameEvent(
            tick,
            "rd_team_points_changed",
            new Dictionary<string, object?> { ["team"] = (byte)3, ["points"] = (short)10, ["method"] = (byte)0 },
            new Dictionary<int, PlayerInfo>())
        {
            Read = tick,
        },
        tick * Interval,
        Players,
        1,
        default,
        "maps/rd_test.bsp",
        0);
}
