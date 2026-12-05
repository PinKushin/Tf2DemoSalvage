using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 4, session 5b: the client-side cycle's clock where a flip, a carried time or a rate change moves it.
/// </summary>
/// <remarks>
/// Engine read: `FrameAdvance` measures <c>flInterval = curtime − m_flAnimTime</c> (<c>c_baseanimating.cpp:5480</c>),
/// advances by <c>flInterval × cyclerate × m_flPlaybackRate</c> (<c>:5492-5493</c>) and stamps
/// <c>m_flAnimTime = curtime</c> (<c>:5525</c>), each frame for every entity on the client-side animation list
/// (<c>:5134-5146</c>, <c>:6368-6380</c>).
/// </remarks>
public sealed class AnimationReview5ConformanceTests
{
    private const double Interval = ScenePropTrack.Tf2TickInterval;

    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

    /// <summary>
    /// **The first advance after a flip spans back to the last time the server sent** (item 5(a), Fable/Sonnet/cavecrew):
    /// while server-animated nothing on the client stamps `m_flAnimTime`, and the flip's update carries none
    /// (`SendProxy_ClientSideAnimation`, <c>baseentity.cpp:148-157</c>), so the flip frame's interval is
    /// <c>curtime − m_flAnimTime</c> from the last carried update. Carried at 100, flipped at 120, read at 125: 25 ticks
    /// played, where a clock from the flip gave 5. The second case, carried at 119, plays 6 — the lead follows the time.
    /// </summary>
    [TestCase(100, 25)]
    [TestCase(119, 6)]
    public void PropsAt_AFlipAfterTheLastCarriedTime_AdvancesFromThatTime(int carriedAt, int playedTicks)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.ServerFaithfulDemo(
            Models, [false, true], [null, null], (carriedAt, 1, [], 0.3f, 0), (120, 1, [], 0.3f, 0)));

        ScenePose drawn = Drawn(timeline, 125);

        AnimationReview4ConformanceTests.PlayedBy(drawn, 125 * Interval).ShouldBe(playedTicks * Interval, 1e-6);
    }

    private static ScenePose Drawn(DemoTimeline timeline, int tick)
    {
        List<SceneProp> drawn = [];

        timeline.PropsAt(tick, drawn);

        return drawn.ShouldHaveSingleItem().Pose;
    }
}
