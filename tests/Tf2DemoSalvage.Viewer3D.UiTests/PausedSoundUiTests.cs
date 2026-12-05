using System;

using FlaUI.Core.Tools;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>
/// A paused demo makes no new animation-event sounds.
/// </summary>
/// <remarks>
/// **`C_BaseAnimating::Simulate` walks animation events only while time moves** — `if ( gpGlobals->frametime != 0.0f )
/// DoAnimationEvents(...)` (<c>c_baseanimating.cpp:5162</c>) — and `DoAnimationEvents` fires an event once, on the
/// frame the cycle crosses it (<c>:3550</c>). The viewer once handed the sound pass the same frame's events again on
/// every frame the time held still: 27,882 footstep starts at one paused tick in one UI session's log.
///
/// **The control is footsteps heard while the demo PLAYS, and it used to be footsteps at the paused opening tick.**
/// That control was itself the divergence (B541): the engine fires none on a paused frame, so the shared session,
/// which never plays, now hears none and "no new footsteps" there would hold for a viewer that plays none at all.
///
/// **On the shared viewer since D281**, where it had its own launch and paid a whole z1800 load (135 s) for it. It plays
/// and pauses as the transport tests already do there, and it leaves the speed at 1x as it found it; the footstep lines
/// it counts are written at the suite's `+volume 0` too. **At 8x**, set with the Faster button, so the last frame before
/// the pause crosses several footsteps rather than perhaps none — it is that frame's events the original defect replays.
/// </remarks>
public sealed class PausedSoundUiTests
{
    /// <summary>The line every footstep that sounds writes.</summary>
    private const string Footstep = "player/footsteps/";

    /// <summary>The once-a-second frame-rate report, which the viewer writes paused or not.</summary>
    private const string RateReport = "frames a second";

    /// <summary>What that report says of a second that ended paused.</summary>
    private const string PausedReport = ", paused;";

    /// <summary>Faster presses from 1x to 8x on the shuttle ladder (`TimeScale.ShuttleStops`: 1, 2, 4, 8).</summary>
    private const int ToEightTimes = 3;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Test]
    public void Footsteps_HeardWhilePlaying_StopWhenTheDemoIsPaused()
    {
        ViewerSession.RequireTheGame();

        ViewerApplication viewer = ViewerSession.App;

        if (!Paused(viewer))
        {
            viewer.Activate(TransportBar.PlayButtonId);
            Retry.WhileFalse(() => Paused(viewer), Timeout, ViewerSession.PollInterval, throwOnTimeout: true);
        }

        try
        {
            Press(viewer, TransportBar.FasterButtonId, ToEightTimes);
            Speed(viewer, "speed 8 times").ShouldBeTrue("the control: the run is at 8x");

            int before = viewer.Count(Footstep);

            // Posted to the button, so it needs neither the foreground nor the mouse (D215).
            viewer.Activate(TransportBar.PlayButtonId);
            Retry.WhileFalse(() => viewer.Count(Footstep) > before, Timeout, ViewerSession.PollInterval)
                .Success.ShouldBeTrue("no footstep sounded while the demo played, so an unchanged count below would prove nothing");

            viewer.Activate(TransportBar.PlayButtonId);
            Retry.WhileFalse(() => Paused(viewer), Timeout, ViewerSession.PollInterval, throwOnTimeout: true);

            // Two whole reports after the one that saw the pause, so the last playing frame's batch has finished arriving.
            AfterTwoReports(viewer);
            int heard = viewer.Count(Footstep);

            // Two more seconds of paused frames.
            AfterTwoReports(viewer);

            viewer.Count(Footstep).ShouldBe(heard, "a paused demo walks no animation event, so no footstep starts");
        }
        finally
        {
            Press(viewer, TransportBar.SlowerButtonId, ToEightTimes);
        }

        Speed(viewer, "speed 1 times").ShouldBeTrue("the shared viewer is left at the speed it had");
    }

    /// <summary>Whether the speed readout comes to say this, the presses being posted rather than sent.</summary>
    private static bool Speed(ViewerApplication viewer, string spoken) =>
        Retry.WhileFalse(() => viewer.Find(TransportBar.SpeedLabelId).Name == spoken, Timeout, ViewerSession.PollInterval).Success;

    /// <summary>Whether the last frame-rate report says the second ended paused.</summary>
    private static bool Paused(ViewerApplication viewer) =>
        viewer.LastLine(RateReport)?.Contains(PausedReport, StringComparison.Ordinal) == true;

    /// <summary>Presses a button a number of times.</summary>
    private static void Press(ViewerApplication viewer, string button, int times)
    {
        for (int press = 0; press < times; press++)
        {
            viewer.Activate(button);
        }
    }

    /// <summary>Waits until the viewer has written two more frame-rate reports.</summary>
    private static void AfterTwoReports(ViewerApplication viewer)
    {
        int reports = viewer.Count(RateReport);

        Retry.WhileFalse(() => viewer.Count(RateReport) >= reports + 2, Timeout, ViewerSession.PollInterval, throwOnTimeout: true);
    }
}
