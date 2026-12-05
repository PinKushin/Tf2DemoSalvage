using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// The playback's renders over a 400-command recording, the holiday on at the 150th command and off at the 260th.
/// </summary>
/// <remarks>
/// **Superseded with TF2's skip** (D270, above Valve; B876): this class held the skip's three readers — `DemoSkip.Frames`,
/// `LocalVisionHistory.HeardInSkip` and the jump's 99-command loops — and their agreement, the loop end inside a tick, a jump's
/// host frame going on along the grid, the plaque, and an event in a host frame's second loop (six cases, B873 reviews
/// 12-13). A seek now draws and hears the playthrough one frame a tick (`VisionRenders`, `VisionFrameTests`). Kept: the two
/// cases about the renders' log and checkpoints, which hold on any grid.
/// </remarks>
[TestFixture]
public sealed class LocalVisionHistoryFrameAtTests
{
    private const int Local = 1;

    private const int Commands = 400;

    /// <summary>The command whose packet turns the holiday on.</summary>
    private const int HolidayOn = 150;

    /// <summary>The command whose packet turns it off.</summary>
    private const int HolidayOff = 260;

    /// <summary>
    /// **A frame that reads nothing new adds no render to the log** (B873 review 13, item 5, Sonnet, Fable): twenty paused
    /// frames at tick 10 after a jump there add nothing to the jump's; every question asks for the first render at a count.
    /// </summary>
    [Test]
    public void FrameAt_PausedFramesReadingNothingNew_LogNothing()
    {
        LocalVisionHistory history = Recording();
        ConVarPlayback playback = new();
        history.FrameAt(double.NegativeInfinity, 10d, false, playback);
        int logged = playback.Renders.Logged;

        for (int frame = 0; frame < 20; frame++)
        {
            history.FrameAt(10d, 10d, false, playback);
        }

        (logged, playback.Renders.Logged).ShouldBe((10, 10), "a render a tick to 10, then nothing");
    }

    /// <summary>
    /// **A new checkpoint spacing drops the old one's checkpoints** (B873 review 14, item 8): a playback kept a checkpoint
    /// every render jumping to 396, then took a spacing of 100. Its jump to 250 restores the one checkpoint a spacing of 100
    /// names (200); the stale every-render list would have handed the step after render 100 as 200's, missing the holiday
    /// turned on at 150. The control: a playback that only ever had a spacing of 100.
    /// </summary>
    [Test]
    public void FrameAt_ACheckpointSpacingSetAfterAReplay_RestoresOnlyItsOwnCheckpoints()
    {
        LocalVisionHistory history = Recording();
        ConVarPlayback changed = new();
        ConVarPlayback control = new();
        changed.Renders.CheckpointRenders = 1;
        control.Renders.CheckpointRenders = 100;
        history.FrameAt(double.NegativeInfinity, 396d, false, changed, 1);
        changed.Renders.CheckpointRenders = 100;

        int vision = history.FrameAt(double.NegativeInfinity, 250d, false, changed, 2).Vision;

        vision.ShouldBe(history.FrameAt(double.NegativeInfinity, 250d, false, control, 1).Vision);
        vision.ShouldBe(VisionModels.HalloweenFlag, "the holiday on at 150");
    }

    /// <summary>One command a tick from tick 1.</summary>
    private static LocalVisionHistory Recording()
    {
        // No install: the holiday is a packet effect, and nothing here asks a model or an item.
        LocalVisionHistory history = new() { Facts = new StudioModelFacts(_ => null) };
        history.Record(new VisionInput(VisionInputKind.LocalSlot, Local));

        for (int read = 1; read <= Commands; read++)
        {
            history.NoteRead(read);

            if (read == 1)
            {
                history.Record(LocalPlayer());
            }
            else if (read is HolidayOn or HolidayOff)
            {
                history.Record(new VisionInput(VisionInputKind.Holiday, On: read == HolidayOn));
            }
        }

        return history;
    }

    private static VisionInput LocalPlayer() =>
        new(
            VisionInputKind.Entity,
            Local,
            new VisionEntity(
                Local, 1, Player: true, 0, TfWeapon: false, Disguise: false, ProvidesOnActive: false, null, null, null,
                new AttributeSource(null, null, []), null, OnTarget: false, [], 2, FreezeCam: false, null));
}
