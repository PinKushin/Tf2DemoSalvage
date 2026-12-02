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
