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
/// and pauses as the transport tests already do there, and it leaves the viewer paused at 1x whatever happens; the
/// footstep lines it counts are written at the suite's `+volume 0` too. It moves the shared demo's tick, which nothing
/// can put back (<see cref="ViewerSession.OpeningTick"/>). **At 8x**, so the last frame before the pause crosses several
/// footsteps rather than perhaps none — it is that frame's events the original defect replays.
/// </remarks>
public sealed class PausedSoundUiTests
{
    /// <summary>The line every footstep that sounds writes.</summary>
    private const string Footstep = "player/footsteps/";

    /// <summary>The once-a-second frame-rate report, which the viewer writes paused or not.</summary>
    private const string RateReport = "frames a second";

    /// <summary>What that report says of a second that ended paused.</summary>
    private const string PausedReport = ", paused;";

    private const double Speed = 8d;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [Test]
    public void Footsteps_HeardWhilePlaying_StopWhenTheDemoIsPaused()
    {
        ViewerSession.RequireTheGame();

        ViewerApplication viewer = ViewerSession.App;

        try
        {
            SetPlaying(viewer, playing: false);
            TransportUiTests.StepTo(Speed);

            int before = viewer.Count(Footstep);

            SetPlaying(viewer, playing: true);
            Retry.WhileFalse(() => viewer.Count(Footstep) > before, Timeout, ViewerSession.PollInterval)
                .Success.ShouldBeTrue("no footstep sounded while the demo played, so an unchanged count below would prove nothing");

            // **A report written after the pause, and saying so** (review): the last report before the press can already say
            // paused, from before the demo played, and would end the wait at once.
            int reports = viewer.Count(RateReport);

            SetPlaying(viewer, playing: false);
            Retry.WhileFalse(
                () => viewer.Count(RateReport) > reports && viewer.LastLine(RateReport)?.Contains(PausedReport, StringComparison.Ordinal) == true,
                Timeout,
                ViewerSession.PollInterval,
                throwOnTimeout: true);

            // Two whole reports after the one that saw the pause, so the last playing frame's batch has finished arriving.
            AfterTwoReports(viewer);
            int heard = viewer.Count(Footstep);

            // Two more seconds of paused frames.
            AfterTwoReports(viewer);

            viewer.Count(Footstep).ShouldBe(heard, "a paused demo walks no animation event, so no footstep starts");
        }
        finally
        {
            // The shared viewer is left as the next fixture expects to find it, whatever failed above.
            SetPlaying(viewer, playing: false);
            TransportUiTests.StepTo(1d);
        }
    }

    /// <summary>Puts playback in a state, read off the play button's own name ("Pause" while playing), and waits for it.</summary>
    internal static void SetPlaying(ViewerApplication viewer, bool playing)
    {
        string wanted = playing ? "Pause" : "Play";

        if (viewer.Find(TransportBar.PlayButtonId).Name != wanted)
        {
            // Posted to the button, so it needs neither the foreground nor the mouse (D215).
            viewer.Activate(TransportBar.PlayButtonId);
        }

        Retry.WhileFalse(() => viewer.Find(TransportBar.PlayButtonId).Name == wanted, Timeout, ViewerSession.PollInterval, throwOnTimeout: true);
    }

    /// <summary>Waits until the viewer has written two more frame-rate reports.</summary>
    internal static void AfterTwoReports(ViewerApplication viewer)
    {
        int reports = viewer.Count(RateReport);

        Retry.WhileFalse(() => viewer.Count(RateReport) >= reports + 2, Timeout, ViewerSession.PollInterval, throwOnTimeout: true);
    }
}
