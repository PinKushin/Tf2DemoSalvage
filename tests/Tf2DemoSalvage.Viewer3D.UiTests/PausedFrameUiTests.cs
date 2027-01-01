using System.Drawing;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.Core.Patterns;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>
/// A paused frame holds still: two captures some seconds apart are the same picture (D279, above Valve).
/// </summary>
/// <remarks>
/// **The owner's rule** (D279, 2026-12-03): while playback is paused nothing drawn moves — particles, animations,
/// materials, anything — even where TF2 keeps an effect running through a demo pause, because a pause that holds still
/// makes video making easier. Listed in `docs/ABOVE-VALVE.md`.
///
/// **A capture from the swap chain, compared pixel for pixel at full resolution**, because the rule is about what is
/// drawn and a capture is the frame as presented (<see cref="ViewportPictureUiTests"/>): any clock that still runs while
/// paused shows up as a changed pixel, whichever layer owns it.
///
/// **The control is the same two captures, the same interval apart, while the demo PLAYS**: they must differ, or the
/// instrument cannot see motion at all (a capture that returned a stale picture would pass the paused half). It plays
/// at 1x and pauses again, so it moves the shared demo's tick (<see cref="ViewerSession.OpeningTick"/>), as
/// <see cref="PausedSoundUiTests"/> does, and leaves the viewer paused at 1x whatever happens.
///
/// **What it caught on its first run** (2026-12-05, z1800 at 20000 on the shared viewer): 101,668 of 542,184 pixels
/// changed across two paused captures 2 s apart, against 2,066 across two playing ones — a chat line fading on the HUD's
/// real-time clock (B913) and every world pixel by one level as the bloom amount walked per frame (B915); the jiggle
/// bones would have shown right after a pause (B912). All three now hold on the viewer's own pause, so it runs in the gate.
/// </remarks>
public sealed class PausedFrameUiTests
{
    [Test]
    public void Screenshot_TwiceWhilePausedSecondsApart_IsTheSamePicture()
    {
        ViewerSession.RequireTheGame();

        ViewerApplication viewer = ViewerSession.App;

        try
        {
            PausedSoundUiTests.SetPlaying(viewer, playing: false);
            TransportUiTests.StepTo(1d);

            int paused = DifferingAcrossTwoReports(viewer);

            PausedSoundUiTests.SetPlaying(viewer, playing: true);

            int playing = DifferingAcrossTwoReports(viewer);

            TestContext.Out.WriteLine($"PAUSED {paused} pixels changed; PLAYING {playing}");

            playing.ShouldBeGreaterThan(0, "two captures while the demo plays must differ, or the paused half proves nothing");
            paused.ShouldBe(0, "a paused frame draws nothing that moves (D279)");
        }
        finally
        {
            // The shared viewer is left as the next fixture expects to find it, whatever failed above.
            PausedSoundUiTests.SetPlaying(viewer, playing: false);
            TransportUiTests.StepTo(1d);
        }
    }

    /// <summary>A minimized viewer goes on drawing at the size it had, as TF2 does, and comes back to the same picture (B999).</summary>
    /// <remarks>At 0x0 an item panel's layout grows without end: the viewer died of a stack overflow when it was minimized.</remarks>
    [Test]
    public void Minimize_WhilePausedOnAHud_KeepsTheViewersSizeAndPicture()
    {
        ViewerSession.RequireTheGame();

        ViewerApplication viewer = ViewerSession.App;
        IWindowPattern window = viewer.Window.Patterns.Window.Pattern;

        PausedSoundUiTests.SetPlaying(viewer, playing: false);
        TransportUiTests.StepTo(1d);

        using Bitmap before = new(ViewportPictureUiTests.TakeShot());

        MinimizeForTwoReports(viewer, window);
        PausedSoundUiTests.AfterTwoReports(viewer);

        using Bitmap after = new(ViewportPictureUiTests.TakeShot());

        viewer.Count("for a 0x0 viewport").ShouldBe(0, "a minimized window keeps its last size");
        after.Size.ShouldBe(before.Size);

        int differing = FrameStructure.Differing(before, after);

        if (differing != 0)
        {
            // It failed once with nothing kept to say what had changed (B1363).
            Keep(before, "minimize-before.png");
            Keep(after, "minimize-after.png");
        }

        differing.ShouldBe(0, "the two pictures are kept beside the test's assembly");
    }

    private static void Keep(Bitmap picture, string name)
    {
        string path = System.IO.Path.Combine(TestContext.CurrentContext.WorkDirectory, name);

        picture.Save(path);
        TestContext.AddTestAttachment(path);
    }

    /// <summary>The same while the demo plays, as a watcher would do it: the playback goes on and nothing ends (B999).</summary>
    [Test]
    public void Minimize_WhilePlaying_PlaysOn()
    {
        ViewerSession.RequireTheGame();

        ViewerApplication viewer = ViewerSession.App;

        try
        {
            PausedSoundUiTests.SetPlaying(viewer, playing: true);

            // The rate report counts drawn frames and arrives only while they are drawn, so a dead or stuck viewer times out here.
            string before = viewer.Find(TransportBar.TickLabelId).Name;
            string minimized = MinimizeForTwoReports(viewer, viewer.Window.Patterns.Window.Pattern);
            PausedSoundUiTests.AfterTwoReports(viewer);

            minimized.ShouldNotBe(before, "the demo played on while the window was minimized");
            viewer.Count("for a 0x0 viewport").ShouldBe(0, "a minimized window keeps its last size");
        }
        finally
        {
            PausedSoundUiTests.SetPlaying(viewer, playing: false);
            TransportUiTests.StepTo(1d);
        }
    }

    /// <summary>Minimizes the window, lets two seconds of frames draw, and puts it back as it was found.</summary>
    /// <returns>What the tick readout said while it was minimized.</returns>
    private static string MinimizeForTwoReports(ViewerApplication viewer, IWindowPattern window)
    {
        WindowVisualState found = window.WindowVisualState.Value;

        // Found before: a minimized window shows automation no controls, but one already held still answers.
        AutomationElement readout = viewer.Find(TransportBar.TickLabelId);
        string tick;
        WindowVisualState during;

        window.SetWindowVisualState(WindowVisualState.Minimized);

        try
        {
            PausedSoundUiTests.AfterTwoReports(viewer);
            tick = readout.Name;
            during = window.WindowVisualState.Value;
        }
        finally
        {
            // Later fixtures share this window. A dead viewer's is left alone: its restore would throw over the real failure.
            if (!viewer.HasExited)
            {
                window.SetWindowVisualState(found);
            }
        }

        during.ShouldBe(WindowVisualState.Minimized, "the control: the window was minimized");

        return tick;
    }

    /// <summary>Captures, waits two frame-rate reports (two seconds of frames), captures again, and counts the changed pixels.</summary>
    private static int DifferingAcrossTwoReports(ViewerApplication viewer)
    {
        string first = ViewportPictureUiTests.TakeShot();

        PausedSoundUiTests.AfterTwoReports(viewer);

        string second = ViewportPictureUiTests.TakeShot();

        using Bitmap before = new(first);
        using Bitmap after = new(second);

        after.Size.ShouldBe(before.Size, "the viewport changed size between the captures");

        return FrameStructure.Differing(before, after);
    }
}
