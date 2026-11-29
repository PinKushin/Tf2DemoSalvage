using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The skip's three readers agree off a packet-every-tick recording** (B873 review 12, item 15; Sonnet, Fable): the frames a
/// skip draws (<see cref="DemoSkip.Frames"/>), the loop an event is heard in (<see cref="LocalVisionHistory.HeardInSkip"/>,
/// the grid from the file's start) and the playback's replay of a jump (`VisionRenders`, 99-command loops) all count
/// COMMANDS, never ticks (`CDemoPlayer::ReadPacket`, engine.dll `0x1800741e0`, returns null at its 100th call while
/// skipping). Every earlier fixture read one packet a tick, where a command count and a tick count coincide.
/// </summary>
[TestFixture]
public sealed class DemoSkipTests
{
    private const int Local = 1;

    private const int Commands = 400;

    /// <summary>The command whose packet turns the holiday on, inside the second loop (100-198).</summary>
    private const int HolidayOn = 150;

    /// <summary>The command whose packet turns it off, inside the third loop (199-297).</summary>
    private const int HolidayOff = 260;

    /// <summary>
    /// 400 commands, the holiday on at the 150th and off at the 260th. Each loop of a skip from the file's start ends at the
    /// tick of its 99th command; a frame drawn there is that loop's render, and an event read in the loop after hears it.
    /// So the frames are the ticks of commands 99, 198, 297 and 396; events in loops one to five hear 0 (the first open's
    /// plaque), 0, Halloween (the render after the loop that read 150), 0 (after the one that read 260), 0; and the replay
    /// of a jump renders the same four loops with the same flags. Sparse: SourceTV density, a packet every fourth tick.
    /// Dense: two commands a tick, so the boundary between the 99th and 100th splits tick 50 and the loop before ends AT it.
    /// </summary>
    /// <param name="ticksApart">Ticks between one tick's commands and the next's.</param>
    /// <param name="perTick">Commands at each tick.</param>
    [TestCase(4, 1)]
    [TestCase(1, 2)]
    public void Frames_OffAPacketEveryTick_AgreeWithHeardInSkipAndTheReplay(int ticksApart, int perTick)
    {
        LocalVisionHistory history = Recording(ticksApart, perTick);
        int[] loopEnds = [99, 198, 297, 396];
        int[] ends = [.. loopEnds.Select(read => (int)history.TickOfRead(read))];
        ConVarPlayback replay = new();
        history.FrameAt(double.NegativeInfinity, history.TickOfRead(Commands), false, replay);

        // The skip's events are heard from the replay's own renders (B873 review 13, item 6), as production asks after them.
        ConVarPlayback heard = replay;

        int[] heardPerLoop =
        [
            .. Enumerable.Range(0, 5).Select(loop =>
            {
                int[] flags = [.. Enumerable.Range(1 + (loop * 99), loop < 4 ? 99 : Commands - 396).Select(read => history.HeardInSkip(read, null, null, heard)!.Value.Vision).Distinct()];

                return flags.Length == 1 ? flags[0] : -1;
            }),
        ];

        history.ShouldSatisfyAllConditions(
            () => DemoSkip.Frames(history, null, (int)history.TickOfRead(Commands) + 1).ShouldBe(ends),
            () => loopEnds.Select(read => history.SkipReadBefore(history.TickOfRead(read + 1))).ShouldBe(ends.Select(end => (double)end)),
            () => heardPerLoop.ShouldBe([0, 0, VisionModels.HalloweenFlag, 0, 0]),
            () => loopEnds.Select(read => replay.Renders.RenderedAt(read)?.Vision).ShouldBe([0, VisionModels.HalloweenFlag, 0, 0]));
    }

    /// <summary>
    /// **A skip's frame renders at its loop's last COMMAND, not its tick** (B873 review 13, item 1, Sonnet, Fable): two
    /// commands a tick, so the 99th and 100th share tick 50. Each batch's show carries the commands its loop read
    /// (`SkipWalk.Read`) and reads on from the frame before; the renders end at 99, 198 and 297 commands with the holiday's
    /// flags per loop. Keyed by tick, the first show read the 100th too and no render ended at 99. A weapon update in the
    /// 99th and one in the 100th share a tick but not a render (`PlayedBy`, keyed by command).
    /// </summary>
    [Test]
    public void FrameAt_SkipShowsAtLoopEndsSplittingATick_RenderAtTheirCommands()
    {
        LocalVisionHistory history = Recording(1, 2);
        ConVarPlayback playback = new();
        double read = double.NegativeInfinity;
        int[] loopEnds = [99, 198, 297];

        foreach (int end in loopEnds)
        {
            double tick = history.TickOfRead(end);
            history.FrameAt(read, tick, false, playback, end);
            read = tick;
        }

        playback.ShouldSatisfyAllConditions(
            () => loopEnds.Select(end => playback.Renders.RenderedAt(end)?.Vision).ShouldBe([0, VisionModels.HalloweenFlag, 0]),
            () => new[] { 99, 100 }.Select(read => playback.PlayedBy(read)?.Vision).ShouldBe([0, VisionModels.HalloweenFlag], "an update in the 99th and one in the 100th, both at tick 50, were read by two renders"));
    }

    /// <summary>
    /// **A jump's host frame shown again is one skip, not a second reload** (B873 review 13, item 2, Gemini, Fable): played to
    /// 200 (the holiday on since 150), a rewind shows 120 and then 130 in one host frame, both from negative infinity. One
    /// reload, its plaque over the pre-rewind state (Halloween); before, the second show reloaded again and its plaque was
    /// the first show's state (0). A third show at 250 goes on along the file-start grid: the loop ending at 198 renders,
    /// 130's render, which no loop ended at, is dropped, and nothing reloads.
    /// </summary>
    [Test]
    public void FrameAt_TwoJumpShowsInOneHostFrame_ReloadOnceAndGoOnAlongTheGrid()
    {
        LocalVisionHistory history = Recording(1, 1);
        ConVarPlayback playback = new();
        history.FrameAt(double.NegativeInfinity, 200d, false, playback);

        history.FrameAt(double.NegativeInfinity, 120d, false, playback);
        history.FrameAt(double.NegativeInfinity, 130d, false, playback);
        LocalVisionFlags? plaque = playback.Renders.Plaque;
        history.FrameAt(double.NegativeInfinity, 250d, false, playback);

        playback.ShouldSatisfyAllConditions(
            () => (plaque?.Vision).ShouldBe(VisionModels.HalloweenFlag),
            () => (playback.Renders.Plaque?.Vision).ShouldBe(VisionModels.HalloweenFlag),
            () => playback.Renders.Reloads.ShouldBe(2, "the first open and the rewind"),
            () => (playback.Renders.RenderedAt(198)?.Vision).ShouldBe(VisionModels.HalloweenFlag),
            () => playback.Renders.RenderedAt(130).ShouldBeNull());
    }

    /// <summary>
    /// **The plaque exists when the first loop's events ask, before the batch's show reloads** (B873 review 13, item 3,
    /// Fable): production resolves a batch's HUD (`FramePresenter.Seek.cs`, `_skipHudFrame`) before its show. Played to
    /// 200 (Halloween), a back skip's first-loop event asks first and hears the pre-rewind state; the show that reloads keeps
    /// that plaque. Before, the event read the plaque the first open left (none, so 0).
    /// </summary>
    [Test]
    public void HeardInSkip_AFirstLoopEventAskedBeforeTheReloadingShow_HearsThePlaque()
    {
        LocalVisionHistory history = Recording(1, 1);
        ConVarPlayback playback = new();
        history.FrameAt(double.NegativeInfinity, 200d, false, playback);

        LocalVisionFlags? heard = history.HeardInSkip(50, null, 200, playback);
        history.FrameAt(double.NegativeInfinity, 99d, false, playback, 99);

        (heard?.Vision, playback.Renders.Plaque?.Vision).ShouldBe((VisionModels.HalloweenFlag, VisionModels.HalloweenFlag));
    }

    /// <summary>
    /// **A frame that reads nothing new adds no render to the log** (B873 review 13, item 5, Sonnet, Fable): twenty paused
    /// frames at tick 10 after a jump there keep one entry; every question asks for the first render at a count.
    /// </summary>
    [Test]
    public void FrameAt_PausedFramesReadingNothingNew_LogNothing()
    {
        LocalVisionHistory history = Recording(1, 1);
        ConVarPlayback playback = new();
        history.FrameAt(double.NegativeInfinity, 10d, false, playback);

        for (int frame = 0; frame < 20; frame++)
        {
            history.FrameAt(10d, 10d, false, playback);
        }

        playback.Renders.Logged.ShouldBe(1);
    }

    /// <summary>
    /// **An event in a host frame's second loop hears the render before that frame** (B873 review 13, item 6, Fable): the
    /// frame reads loops 3 and 4 (198-396; the holiday on at 150, off at 260) and renders once after both (`_Host_RunFrame`,
    /// findings/31), so an event at command 350 finds the render at 198 — Halloween. The deleted grid rendered after every
    /// loop and answered the render at 297, 0. **Asked in production's order** (B873 review 14, item 6): the HUD resolves the
    /// frame's events before the frame shows (`FramePresenter.Seek.cs`), so the frame's own render is not yet logged.
    /// </summary>
    [Test]
    public void HeardInSkip_AnEventInAHostFramesSecondLoop_HearsTheRenderBeforeTheFrame()
    {
        LocalVisionHistory history = Recording(1, 1);
        ConVarPlayback playback = new();
        history.FrameAt(double.NegativeInfinity, 198d, false, playback, 198);

        (history.HeardInSkip(350, null, 0, playback)?.Vision).ShouldBe(VisionModels.HalloweenFlag);
    }

    /// <summary>
    /// **A new checkpoint spacing drops the old one's checkpoints** (B873 review 14, item 8): a playback kept a checkpoint
    /// every loop jumping to 396, then took a spacing of two. Its jump to 250 restores the one checkpoint a spacing of two
    /// names (198); the stale every-loop list would have handed loop 1's step (read 99) as 198's, missing the holiday turned
    /// on at 150. The control: a playback that only ever had a spacing of two.
    /// </summary>
    [Test]
    public void FrameAt_ACheckpointSpacingSetAfterAReplay_RestoresOnlyItsOwnCheckpoints()
    {
        LocalVisionHistory history = Recording(1, 1);
        ConVarPlayback changed = new();
        ConVarPlayback control = new();
        changed.Renders.CheckpointLoops = 1;
        control.Renders.CheckpointLoops = 2;
        history.FrameAt(double.NegativeInfinity, 396d, false, changed, 396, 1);
        changed.Renders.CheckpointLoops = 2;

        int vision = history.FrameAt(double.NegativeInfinity, 250d, false, changed, 250, 2).Vision;

        vision.ShouldBe(history.FrameAt(double.NegativeInfinity, 250d, false, control, 250, 1).Vision);
        vision.ShouldBe(VisionModels.HalloweenFlag, "the holiday on at 150");
    }

    private static LocalVisionHistory Recording(int ticksApart, int perTick)
    {
        // No install: the holiday is a packet effect, and nothing here asks a model or an item.
        LocalVisionHistory history = new() { Facts = new StudioModelFacts(_ => null) };
        history.Record(new VisionInput(VisionInputKind.LocalSlot, Local));

        for (int read = 1; read <= Commands; read++)
        {
            history.NoteRead(1 + ((read - 1) / perTick * ticksApart));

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
