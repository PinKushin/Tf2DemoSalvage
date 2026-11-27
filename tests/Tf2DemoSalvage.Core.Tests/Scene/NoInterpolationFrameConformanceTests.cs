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
    /// packet carrying a player): true at 100 and 200, false at 300. The stamp at 200 is the control that the toggle was
    /// read at all.
    /// </summary>
    [Test]
    public void PlayersAt_APlayerBetweenItsTogglingUpdateAndItsNext_IsANoInterpolationFrame()
    {
        const float interval = 0.015f;

        DemoTimeline timeline = DemoTimeline.Build(SyntheticPlayer.DemoOfInterpolationFrames(
            interval, (0, 0), (100, 1), (200, null), (300, 1)));

        Subject(timeline, 0).NoInterpolationFrame.ShouldBeFalse("the entering update carries no change");
        Subject(timeline, 100).NoInterpolationFrame.ShouldBeTrue("100's update toggled the parity");
        Subject(timeline, 200).NoInterpolationFrame.ShouldBeTrue("the packet at 200 did not update this player");
        Subject(timeline, 200).DiscontinuitySeconds.ShouldBe(100 * interval, 1e-9, "the control: the toggle was read");
        Subject(timeline, 300).NoInterpolationFrame.ShouldBeFalse("300's update restated the parity");
    }

    /// <summary>Player 1 in the frame at a tick.</summary>
    private static ScenePlayer Subject(DemoTimeline timeline, int tick) =>
        timeline.PlayersAt(tick).Single(player => player.EntityIndex == 1);
}
