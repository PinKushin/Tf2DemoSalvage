using System.Drawing;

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
/// **Explicit because the rule does not hold yet, measured on its first run** (2026-12-05, z1800 at 20000 on the shared
/// viewer): 101,668 of 542,184 pixels changed across two paused captures 2 s apart, against 2,066 across two playing
/// ones. Two moving effects, both filed: a chat line fading on the HUD's real-time clock (delta 93 in its cell, B913),
/// and every world pixel by one level as the bloom amount walked per frame (`bloom 0.3085` then `0.3000` in the capture
/// log lines, B915), still settling from the viewer's landing on its opening tick. The jiggle bones would show too right
/// after a pause (B912). It runs in the gate once those are fixed; until then a red here is the rule, not the instrument.
/// </remarks>
public sealed class PausedFrameUiTests
{
    [Test]
    [Explicit("D279 does not hold yet: the HUD's real-time clock (B913) and the bloom walk (B915) move a paused frame")]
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
