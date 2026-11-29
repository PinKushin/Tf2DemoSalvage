using System.Globalization;
using System.Text.RegularExpressions;

using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Viewer3D.UiTests;

/// <summary>The opening seek on the session's demo reads in the engine's batches, drawing as it goes (B708).</summary>
public sealed class SkipFramesUiTests
{
    private static readonly Regex Landed = new(
        Regex.Escape(FramePresenter.SkipLandedLine) + @" (?<tick>\d+) after (?<batches>\d+) batches over (?<frames>\d+) frames, at most (?<most>\d+) in a frame",
        RegexOptions.CultureInvariant,
        System.TimeSpan.FromSeconds(1));

    /// <remarks>
    /// `ReadPacket` caps a read loop at 99 commands and `_Host_RunFrame` renders after its loops, one per tick accumulated and at
    /// most `Host_FilterTime`'s 0.1 s of them. So a walk from the start to the opening tick takes one batch per loop end the demo's
    /// own command grid lists before it (`DemoSkip.Frames`, B873 review 11 item 5: loops are counted in COMMANDS, which a SourceTV
    /// demo writes far fewer of than ticks — about 50 loops to tick 20000 on z1800, not 202), over more than one drawn frame,
    /// and never more batches in a frame than the cap allows. Counts carried from the walk's own line.
    /// </remarks>
    [Test]
    public void OpeningSeek_OnTheSessionsDemo_ReadsInBatchesOverDrawnFrames()
    {
        // The FIRST landing, which is the opening seek's: the session is shared, and a test that ran earlier and seeks lands later
        // (the last one read 19997 on 2026-11-12: a later skip in the session, not the opening one).
        string line = ViewerSession.App.FirstLine(FramePresenter.SkipLandedLine).ShouldNotBeNull("the opening seek never landed");
        Match landed = Landed.Match(line);

        landed.Success.ShouldBeTrue(line);
        int.Parse(landed.Groups["tick"].Value, CultureInfo.InvariantCulture).ShouldBe(ViewerSession.OpeningTick);

        int batches = int.Parse(landed.Groups["batches"].Value, CultureInfo.InvariantCulture);
        int frames = int.Parse(landed.Groups["frames"].Value, CultureInfo.InvariantCulture);

        if (batches <= 1)
        {
            Assert.Ignore($"This machine has no sound scripts, so the seek read no frames: {line}");
            return;
        }

        // One batch per loop end the demo's own grid lists before the opening tick, and the empty one that ends them.
        Tf2DemoSalvage.Core.Scene.DemoTimeline timeline = Tf2DemoSalvage.Core.Scene.DemoTimeline.Build(System.IO.File.ReadAllBytes(ViewerSession.DemoPath));
        (batches - 1).ShouldBe(DemoSkip.Frames(timeline.LocalVision, null, ViewerSession.OpeningTick).Count);
        frames.ShouldBeGreaterThan(1, "the frames are drawn, not run in one call");
        int.Parse(landed.Groups["most"].Value, CultureInfo.InvariantCulture)
            .ShouldBeLessThanOrEqualTo(DemoSkip.BatchesThisFrame(double.MaxValue, 0.015f), "no frame reads more than `Host_FilterTime`'s 0.1 s of batches");
    }
}
