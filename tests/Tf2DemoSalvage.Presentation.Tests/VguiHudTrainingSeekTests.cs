using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Hud;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>The training panel across a seek's reset frame (D270, above Valve; B876 fix 15, item 2 (d)).</summary>
public sealed class VguiHudTrainingSeekTests
{
    /// <summary>
    /// **A seek lands on the playthrough's training prompt** (D270, above Valve; B876 fix 15): the reset frame's `Reset` hides
    /// "press space" and empties the goal (tf_hud_training.cpp:157); the prompt follows `m_bIsWaitingForTrainingContinue` on
    /// its 10 ms tick, which the window's unpainted frames now step, so a prompt the playthrough showed from tick 500 is
    /// shown at the landing too, and the goal stays empty, as a demo always leaves it (tf_hud_trainingmessage.cpp:83, :101).
    /// Shown equal for what is visible: no change was needed. Red with the window's training tick removed from the frames a
    /// seek runs (the prompt's `OnTick` skipped while unpainted and at the landing): the prompt stays as `Reset` hid it.
    /// The prompt's blink restarts at the reset frame rather than at the playthrough's edge — the loops' part, B876 RISKS.
    /// </summary>
    [Test]
    public void Frame_ASeeksLanding_ShowsThePlaythroughsTrainingPrompt()
    {
        const int target = 1000;
        const int first = target - 133;

        (VguiSurfaceHost played, VguiHud playthrough) = Rig();

        for (int tick = 0; tick <= target; tick++)
        {
            Frame(played, playthrough, tick, reset: tick == 0, paint: true);
        }

        (VguiSurfaceHost host, VguiHud sought) = Rig();

        Frame(host, sought, 9000, reset: false, paint: true);
        Frame(host, sought, first, reset: true, paint: false);

        for (int tick = first + 1; tick < target; tick++)
        {
            Frame(host, sought, tick, reset: false, paint: false);
        }

        Frame(host, sought, target, reset: false, paint: true);

        Prompt(playthrough).ShouldBeTrue("the control: the playthrough shows the prompt");
        (Prompt(sought), sought.ObjectiveStatus.Training.DialogVariable("goal")).ShouldBe(
            (Prompt(playthrough), playthrough.ObjectiveStatus.Training.DialogVariable("goal")));
    }

    /// <summary>The ticks' length: TF2's.</summary>
    private const float Interval = 0.015f;

    /// <summary>Whether "press space" shows.</summary>
    private static bool Prompt(VguiHud hud) =>
        hud.ObjectiveStatus.Training.FindChildByName("PressSpacebarToContinue").ShouldNotBeNull().Visible;

    /// <summary>One HUD frame at a tick: a training round, waiting to continue from tick 500.</summary>
    private static void Frame(VguiSurfaceHost host, VguiHud hud, int tick, bool reset, bool paint)
    {
        host.BeginFrame(640, 480);
        hud.Frame(
            new HudState(true, true, 0, 125, true, Team: 2, LocalIndex: 1)
            {
                CurTime = tick * Interval,
                RealTime = tick * Interval,
                Rules = new SceneGameRules(false, 0, false) { Present = true, WaitingForTrainingContinue = tick >= 500 },
            },
            reset: reset,
            paint: paint);
    }

    /// <summary>A HUD whose training panel has its prompt.</summary>
    private static (VguiSurfaceHost Host, VguiHud Hud) Rig()
    {
        VguiSurfaceHost host = new(
            path => path switch
            {
                "resource/ClientScheme.res" => [],
                "resource/UI/HudTraining.res" => """
                    "resource/UI/HudTraining.res"
                    {
                        "PressSpacebarToContinue" { "ControlName" "Label" "fieldName" "PressSpacebarToContinue" "visible" "0" }
                    }
                    """u8.ToArray(),
                _ => null,
            },
            _ => null,
            new FpsPanelTests.SolidGdi(),
            _ => (0, 0));

        return (host, new VguiHud(host, new EntityModelSet()));
    }
}
