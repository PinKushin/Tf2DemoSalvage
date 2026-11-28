using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The client's time through a server pause** (B880 review 13b, item 2): `GetFrameTime` (engine.dll x64 PE stamp
/// <c>0x6AC41507</c>, <c>0x1800a4040</c>) is 0 while `cl.IsPaused()`, and `GetTime` (<c>0x1800a4320</c>) carries no tick
/// remainder outside simulation. The demo: packets 1 to 10, the server paused by packet 3 and unpaused by packet 7, so
/// frames 3 to 6 are paused (<see cref="ClientClock.ServerPausedAt"/>).
/// </summary>
public sealed class ClientFrameTimeTests
{
    private static readonly DemoTimeline Paused = DemoTimeline.Build(SyntheticProp.DemoWithMotionAndPauses(
        [(3, true), (7, false)],
        [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + (tick is > 3 and < 7 ? 3 : tick), (int?)null, (float?)tick, true))]));

    /// <summary>A fractional moment inside the pause: curtime the whole tick, frametime 0, not running — every consumer the
    /// viewer's own pause holds (cycles, events, interpolation, client sounds) holds.</summary>
    [Test]
    public void Of_AFractionalTickInsideAServerPause_IsTheWholeTickWithNoFrameTime() =>
        ClientFrameTime.Of(Paused, playing: true, 4.5, 0.015).ShouldBe(new ClientFrameTime(false, 4d, 0d));

    /// <summary>The control: past the unpause the client runs on the transport's moment and frame time.</summary>
    [Test]
    public void Of_AFractionalTickAfterTheUnpause_RunsOnTheTransportsTime() =>
        ClientFrameTime.Of(Paused, playing: true, 8.5, 0.015).ShouldBe(new ClientFrameTime(true, 8.5, 0.015));

    /// <summary>
    /// A client-animated cycle stands through the pause (B880 review 13c, item 1): the moment each frame shows is built with
    /// the curtime `FrameAdvance` reads, the client tick, held at 3 on frames 3 to 6 and on 7 (the unpause frame, whose
    /// tick advance ran before it read the unpause). Controls: 2.5 before the pause; 8.5 runs again, four paused ticks behind.
    /// </summary>
    [TestCase(2.5, 2.5)]
    [TestCase(3.5, 3d)]
    [TestCase(4.5, 3d)]
    [TestCase(6.5, 3d)]
    [TestCase(7.5, 3.5)]
    [TestCase(8.5, 4.5)]
    public void Show_AFrameOfAServerPause_BuildsTheCycleOnTheHeldClientTick(double transport, double clientTick)
    {
        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(Paused),
        };

        presenter.Show(
            ClientFrameTime.Of(Paused, playing: true, transport, 0.015).Tick,
            new MomentView(CurrentTick: (int)transport, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f));

        presenter.BuiltFor.ShouldNotBeNull().Seconds.ShouldBe(clientTick * Paused.IntervalPerTick, 1e-9);
    }

    /// <summary>
    /// An animation restarted after a pause is stamped on the client's clock (B880 review 13d): `m_flAnimTime = curtime`
    /// (`c_baseanimating.cpp:5480`) at the restart, demo tick 9, is client tick 5 (four ticks paused), and frame 10 builds
    /// client tick 6, so the cycle's elapsed time (`seconds − AnimationStartSeconds`, `EntityModels.Simulation`) is exactly one
    /// tick. Stamped on the demo's tick it would be three ticks before the restart.
    /// </summary>
    [Test]
    public void Show_AFrameAfterARestartFollowingAServerPause_RunsTheCycleOneTickFromItsStamp()
    {
        DemoTimeline restarted = DemoTimeline.Build(SyntheticProp.DemoWithFrameResetsAndPauses(
            [(3, true), (7, false)],
            Enumerable.Range(1, 10).ToDictionary(tick => tick, tick => tick >= 9 ? 1 : 0),
            [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + (tick is > 3 and < 7 ? 3 : tick), (int?)null, (float?)tick, true))]));

        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(restarted),
        };

        presenter.Show(
            ClientFrameTime.Of(restarted, playing: true, 10, 0.015).Tick,
            new MomentView(CurrentTick: 10, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f));

        double stamp = restarted.Props.Single().Keyframes[^1].Pose.AnimationStartSeconds;
        stamp.ShouldBe(5 * restarted.IntervalPerTick, 1e-9, "stamped at the restart's client tick");
        (presenter.BuiltFor.ShouldNotBeNull().Seconds - stamp).ShouldBe(restarted.IntervalPerTick, 1e-9);
    }

    /// <summary>The viewer's own pause (B399): no frame time, the moment as the transport holds it.</summary>
    [Test]
    public void Of_TheViewersOwnPause_StopsTheFrameTimeAndKeepsTheMoment() =>
        ClientFrameTime.Of(Paused, playing: false, 8.5, 0.015).ShouldBe(new ClientFrameTime(false, 8.5, 0d));
}
