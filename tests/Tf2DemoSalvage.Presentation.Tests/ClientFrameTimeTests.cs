using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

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

    /// <summary>The viewer's own pause (B399): no frame time, the moment as the transport holds it.</summary>
    [Test]
    public void Of_TheViewersOwnPause_StopsTheFrameTimeAndKeepsTheMoment() =>
        ClientFrameTime.Of(Paused, playing: false, 8.5, 0.015).ShouldBe(new ClientFrameTime(false, 8.5, 0d));
}
