using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The HUD's two clocks across a seek's reset frame (D270, above Valve; B876 review 10).</summary>
public sealed class VguiHudSeekClockTests
{
    /// <summary>
    /// **A seek's landing ticks the flag panel as the playthrough does** (D270, above Valve; B876 review 10): the flag panel
    /// hands each flag to its team's panel on its 250 ms tick (`OnTick`, tf_hud_flagstatus.cpp:537). The moment drawn before the
    /// seek showed another demo's flag (77) at the landing's own clock; the seek's reset frame is heard two seconds earlier on
    /// both clocks, as production's is (`FramePresenter.HudClockAt`), its window unpainted, then the landing painted. The
    /// playthrough's blue panel holds flag 51; so does the seek's — red with the reset frame's clock step not carried over the
    /// tick schedules (the next tick waited for a `realtime` the landing never reached: the panel still held 77).
    /// </summary>
    [Test]
    public void Frame_ASeeksLanding_TicksTheFlagPanelAsThePlaythroughDoes()
    {
        const int target = 1000;
        const int first = target - 133;

        VguiSurfaceHost played = VguiHudTests.EmptySchemeHost();
        VguiHud playthrough = new(played, new EntityModelSet());

        for (int tick = 0; tick <= target; tick++)
        {
            Frame(played, playthrough, At(tick, flag: 51), reset: tick == 0, paint: true);
        }

        playthrough.ObjectiveStatus.FlagPanel.BlueFlag.Entity.ShouldBe(51, "the control: the playthrough's panel");

        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud sought = new(host, new EntityModelSet());

        // The moment drawn before: another demo's flag, ticked at the landing's clocks.
        for (int tick = target - 40; tick <= target; tick++)
        {
            Frame(host, sought, At(tick, flag: 77), reset: false, paint: true);
        }

        sought.ObjectiveStatus.FlagPanel.BlueFlag.Entity.ShouldBe(77, "the control: the moment before shows its own flag");

        Frame(host, sought, At(first, flag: 51), reset: true, paint: false);

        for (int tick = first + 1; tick < target; tick++)
        {
            Frame(host, sought, At(tick, flag: 51), reset: false, paint: false);
        }

        Frame(host, sought, At(target, flag: 51), reset: false, paint: true);

        sought.ObjectiveStatus.FlagPanel.BlueFlag.Entity.ShouldBe(playthrough.ObjectiveStatus.FlagPanel.BlueFlag.Entity);
    }

    /// <summary>
    /// **A seek back carries a running animation over its `curtime` step** (D270, above Valve; B876 review 10): the moment drawn
    /// before (`curtime` 15 s) starts a one-second fade of the flag panel; a seek back to 1000 hears its reset frame at 13 s of
    /// `curtime`, unpainted to the landing, so the fade, which runs on `curtime` (`HudViewport.OnThink`), ends inside the
    /// window as any under two seconds does: alpha 0 at the landing. Red with the step not carried (the fade waited for a
    /// `curtime` of 15 s the landing at 15 s reached only at its start: 255).
    /// </summary>
    [Test]
    public void Frame_ASeekBack_EndsTheMomentBeforesAnimationInsideTheWindow()
    {
        const int target = 1000;
        const int first = target - 133;
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        TfHudFlagObjectives panel = hud.ObjectiveStatus.FlagPanel;

        Frame(host, hud, At(target, flag: 51), reset: false, paint: true);
        hud.Viewport.Animations.RunAnimationCommand(panel, "Alpha", (0f, 0f, 0f, 0f), 0f, 1f, VguiAnimationController.Interpolator.Linear);
        Frame(host, hud, At(target, flag: 51), reset: false, paint: true);

        panel.GetFloat("alpha").ShouldBe(255f, "the control: the fade has not run at its own start");

        Frame(host, hud, At(first, flag: 51), reset: true, paint: false);

        for (int tick = first + 1; tick < target; tick++)
        {
            Frame(host, hud, At(tick, flag: 51), reset: false, paint: false);
        }

        Frame(host, hud, At(target, flag: 51), reset: false, paint: true);

        panel.GetFloat("alpha").ShouldBe(0f);
    }

    /// <summary>
    /// **A HUD's chat fades on that HUD's own clock** (B1000): the clock was one for the process, so a second HUD thinking on
    /// another thread, as a test run's does, moved the first one's fades. `system()->GetCurrentTime()` is the process's in the
    /// engine, which has one HUD.
    /// </summary>
    [Test]
    public void Frame_AnotherHudThinkingAtAnotherTime_LeavesThisChatsClock()
    {
        VguiSurfaceHost host = VguiHudTests.EmptySchemeHost();
        VguiHud hud = new(host, new EntityModelSet());
        VguiSurfaceHost otherHost = VguiHudTests.EmptySchemeHost();
        VguiHud other = new(otherHost, new EntityModelSet());
        HudState state = At(1000, flag: 51);
        HudState earlier = At(100, flag: 51);

        Frame(host, hud, state, reset: false, paint: true);
        Frame(otherHost, other, earlier, reset: false, paint: true);

        earlier.RealTime.ShouldNotBe(state.RealTime, "the control: the two HUDs are at two times");
        ((float)hud.Chat.History.Clock()).ShouldBe(state.RealTime);
        ((float)other.Chat.History.Clock()).ShouldBe(earlier.RealTime);
    }

    /// <summary>
    /// **A seek's unpainted window frames step the animations as the playthrough's frames do** (D270, above Valve; B876 fix
    /// 15, item 2 (c)): VGUI runs its tick signals and think traversal every host frame, painted or not (`CVGui::RunFrame`'s
    /// `SolveTraverse`, separate from the paint), so a looping chain of `RunEvent`s — each link posted from the frame that ran
    /// the last, as `HudLowAmmoPulse` is — advances a link a frame per half second through the window. Started 40 ticks into
    /// the window on both sides, the playthrough's flag panel is at the phase its frames walked; the seek's matches. Red with
    /// the window's frames left unstepped: the landing ran one link of the chain, not the playthrough's three.
    /// </summary>
    [Test]
    public void Frame_ASeeksUnpaintedWindow_StepsALoopingChainAsThePlaythroughDoes()
    {
        const int target = 1000;
        const int first = target - 133;
        const int started = first + 40;

        (VguiSurfaceHost played, VguiHud playthrough) = Blinking();

        for (int tick = 0; tick <= target; tick++)
        {
            Frame(played, playthrough, At(tick, flag: 51), reset: tick == 0, paint: true);
            StartAt(playthrough, tick, started);
        }

        (VguiSurfaceHost host, VguiHud sought) = Blinking();

        Frame(host, sought, At(target, flag: 51), reset: false, paint: true);
        Frame(host, sought, At(first, flag: 51), reset: true, paint: false);
        StartAt(sought, first, started);

        for (int tick = first + 1; tick < target; tick++)
        {
            Frame(host, sought, At(tick, flag: 51), reset: false, paint: false);
            StartAt(sought, tick, started);
        }

        Frame(host, sought, At(target, flag: 51), reset: false, paint: true);

        // 93 ticks of 15 ms from the start: links at 0, 0.5, 1.0 s — off, on, off.
        playthrough.ObjectiveStatus.FlagPanel.GetFloat("alpha").ShouldBe(0f, "the control: the playthrough walked three links");
        sought.ObjectiveStatus.FlagPanel.GetFloat("alpha").ShouldBe(playthrough.ObjectiveStatus.FlagPanel.GetFloat("alpha"));
    }

    /// <summary>
    /// **A loop begun before the scene's window keeps the playthrough's phase** (D275, above Valve; B876 fix 15, open (a)):
    /// an element starts the looping blink 300 ticks before the target — its edge — and the playthrough's chain runs from
    /// there, each link posted from the frame that ran the last (nine links by the target: off). The HUD pre-roll starts the
    /// HUD's reach before the target (`WindowReach.HudTicks`, 800 ticks), so it hears the edge and lands on the same phase. The
    /// control: a reset at the window's first tick, after the edge, never starts it (255).
    /// </summary>
    /// <param name="fromThePreRoll">Whether the seek starts at the HUD's reach, else at the window's first tick.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void Frame_ASeekPastALoopsEdgeBeforeTheWindow_LandsOnThePlaythroughsPhase(bool fromThePreRoll)
    {
        const int target = 1000;
        const int started = target - 300;
        int first = fromThePreRoll ? target - WindowReach.HudTicks(new WindowSettings(), Interval) : target - 133;

        (VguiSurfaceHost played, VguiHud playthrough) = Blinking();

        for (int tick = 0; tick <= target; tick++)
        {
            Frame(played, playthrough, At(tick, flag: 51), reset: tick == 0, paint: true);
            StartAt(playthrough, tick, started);
        }

        (VguiSurfaceHost host, VguiHud sought) = Blinking();

        Frame(host, sought, At(target + 5000, flag: 51), reset: false, paint: true);

        for (int tick = first; tick < target; tick++)
        {
            Frame(host, sought, At(tick, flag: 51), reset: tick == first, paint: false);
            StartAt(sought, tick, started);
        }

        Frame(host, sought, At(target, flag: 51), reset: false, paint: true);

        float phase = playthrough.ObjectiveStatus.FlagPanel.GetFloat("alpha");

        phase.ShouldBe(0f, "the control: the playthrough's chain is off at the target");
        (Math.Abs(sought.ObjectiveStatus.FlagPanel.GetFloat("alpha") - phase) < 0.5f).ShouldBe(fromThePreRoll);
    }

    /// <summary>A HUD whose animation scripts are one looping blink of the flag panel: off, then on half a second later.</summary>
    private static (VguiSurfaceHost Host, VguiHud Hud) Blinking()
    {
        VguiSurfaceHost host = new(
            path => path switch
            {
                "resource/ClientScheme.res" => [],
                "scripts/hudanimations_manifest.txt" => "hudanimations_manifest { file scripts/blink.txt }"u8.ToArray(),
                "scripts/blink.txt" => """
                    event Blink { Animate ObjectiveStatusFlagPanel Alpha "0" Linear 0.0 0.0  RunEvent BlinkOn 0.5 }
                    event BlinkOn { Animate ObjectiveStatusFlagPanel Alpha "255" Linear 0.0 0.0  RunEvent Blink 0.5 }
                    """u8.ToArray(),
                _ => null,
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));

        return (host, new VguiHud(host, new EntityModelSet()));
    }

    /// <summary>Starts the blink after the frame of <paramref name="started"/>, as an element's think would.</summary>
    private static void StartAt(VguiHud hud, int tick, int started)
    {
        if (tick == started)
        {
            hud.Viewport.Animations.StartAnimationSequence("Blink").ShouldBeTrue("the control: the script loaded");
        }
    }

    /// <summary>The ticks' length: TF2's.</summary>
    private const float Interval = 0.015f;

    /// <summary>One HUD frame.</summary>
    private static void Frame(VguiSurfaceHost host, VguiHud hud, HudState state, bool reset, bool paint)
    {
        host.BeginFrame(640, 480);
        hud.Frame(state, reset: reset, paint: paint);
    }

    /// <summary>The recorder on BLU in game at a tick, both clocks at the tick's demo time, one blue flag.</summary>
    private static HudState At(int tick, int flag) =>
        new(true, true, 0, 125, true, Team: 3, LocalIndex: 1)
        {
            CurTime = tick * Interval,
            RealTime = tick * Interval,
            CaptureFlags = new SceneFlags([new SceneFlag(flag, 3, 0, false, false, 0, string.Empty, default, 1, 0f)], []),
        };
}
