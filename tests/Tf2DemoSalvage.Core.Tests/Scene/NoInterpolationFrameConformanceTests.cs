using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// `IsNoInterpolationFrame()` holds from the update that toggled the parity until the entity's NEXT update (B880 review 3).
/// </summary>
/// <remarks>
/// **The engine's test is update-scoped**: `IsNoInterpolationFrame()` is `m_ubOldInterpolationFrame !=
/// m_ubInterpolationFrame` (`c_baseentity.h:2164-2167`), and the old is copied only in `PreDataUpdate`
/// (`c_baseentity.cpp:2198`) — so it is true from the update that changed the networked parity until that entity's next
/// update arrives, however many frames lie between. `CheckForSequenceChange` reads it as `!bInterpolate`
/// (`c_baseanimating.cpp:1832`, `sequence_Transitioner.cpp:43-47`). Each case below states which update is the newest at
/// the tick read, and the expected value follows from that alone.
/// </remarks>
public sealed class NoInterpolationFrameConformanceTests
{
    /// <summary>Entity slot the synthetic prop occupies.</summary>
    private const int Prop = 9;

    /// <summary>Seconds per tick for the player demos.</summary>
    private const float Interval = 0.015f;

    /// <summary>
    /// A prop toggled at 660, updated again at 1320 with the same parity: at 1000 the newest update is 660's, which
    /// toggled (true); at 1320 the newest is 1320's, which did not (false); at 300 the newest is the entering one (false).
    /// </summary>
    [Test]
    public void At_APropBetweenItsTogglingUpdateAndItsNext_IsANoInterpolationFrame()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            clientSideAnimation: false,
            (Tick: 0, Sequence: 0, Parity: 0, FrameReset: 0, NoInterp: 0),
            (Tick: 660, Sequence: 0, Parity: 0, FrameReset: 0, NoInterp: 1),
            (Tick: 1320, Sequence: 0, Parity: 0, FrameReset: 0, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.At(300d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("the entering update carries no change");
        track.At(660d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("660's update toggled the parity");
        track.At(1000d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeTrue("no update since 660's");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("1320's update restated the parity");
    }

    /// <summary>
    /// A player toggled at 100, not in the packet at 200, updated with the same parity at 300 (a bystander keeps every
    /// packet carrying a player): true at 100 and 200, false at 300.
    /// </summary>
    [Test]
    public void PlayersAt_APlayerBetweenItsTogglingUpdateAndItsNext_IsANoInterpolationFrame()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            Interval, new(0, true, 0), new(100, true, 1), new(200, false, null), new(300, true, 1)));

        Subject(timeline, 0).NoInterpolationFrame.ShouldBeFalse("the entering update carries no change");
        Subject(timeline, 100).NoInterpolationFrame.ShouldBeTrue("100's update toggled the parity");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeTrue("the packet at 200 did not update this player");
        Subject(timeline, 300).NoInterpolationFrame.ShouldBeFalse("300's update restated the parity");
    }

    /// <summary>
    /// **A later update that OMITS the parity ends the frame too** (B880 review 4, Fable): toggled at 100, then at 200 a
    /// position-only delta. The update's `PreDataUpdate` copies the old value (`c_baseentity.cpp:2198`) whatever fields it
    /// carries, so `IsNoInterpolationFrame()` is false at 200. A copy made only when the parity is sent keeps 100's answer.
    /// </summary>
    [Test]
    public void PlayersAt_ALaterUpdateOmittingTheParity_IsNotANoInterpolationFrame()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            Interval, new(0, true, 0), new(100, true, 1), new(200, true, null)));

        Subject(timeline, 100).NoInterpolationFrame.ShouldBeTrue("the control: 100's update toggled the parity");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeFalse("200's update moved the player and kept the parity");
    }

    /// <summary>
    /// **A toggle on an update the player loop skips still advances the old value** (B880 review 4, Fable and the cavecrew
    /// reviewer): at 100 a full packet restates the player with parity 1 and no origin, so the loop's origin guard skips it
    /// that packet; at 200 a delta places it again without the parity. The engine ran `PreDataUpdate` at 100 and again at
    /// 200 (`c_baseentity.cpp:2198`), so 200's frame is not a no-interpolation one. A parity history advanced only where
    /// the loop reaches compared 200's 1 against 0's 0 and flagged it.
    /// </summary>
    [Test]
    public void PlayersAt_AToggleOnAnUpdateTheLoopSkips_DoesNotFlagTheNextUpdate()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            Interval, new(0, true, 0), new(100, true, 1, UnplacedFull: true), new(200, true, null)));

        timeline.PlayersAt(100).ShouldNotContain(
            player => player.EntityIndex == 1, "the control on the skip: no origin at 100, so no frame");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeFalse("200's update copied 100's parity as the old value");
    }

    /// <summary>
    /// **The same for a prop: a toggle on an update `RecordProp` returns early for** (B880 review 4): at 660 a full packet
    /// restates the prop with parity 1 and no origin or parent, so no pose is recorded; at 1320 a delta places it with
    /// parity 1. The engine's `PreDataUpdate` ran at 660, so 1320's pose is not flagged. A parity kept on the track, past
    /// those returns, compared 1320's 1 against 0's 0.
    /// </summary>
    [Test]
    public void At_APropToggledOnAnUpdateWithNoPose_IsNotFlaggedAtItsNextUpdate()
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticProp.Demo(
            new HashSet<int> { 660 }, (Tick: 0, NoInterp: 0), (Tick: 660, NoInterp: 1), (Tick: 1320, NoInterp: 1)));

        ScenePropTrack track = timeline.Props.Single(one => one.EntityIndex == Prop);

        track.Keyframes.ShouldNotContain(
            frame => frame.Tick == 660, "the control on the early return: 660 recorded no pose");
        track.At(1320d).ShouldNotBeNull().NoInterpolationFrame.ShouldBeFalse("1320's update copied 660's parity");
    }

    /// <summary>Player 1 in the frame at a tick.</summary>
    private static ScenePlayer Subject(DemoTimeline timeline, int tick) =>
        timeline.PlayersAt(tick).Single(player => player.EntityIndex == 1);
}
