using System;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Core.Tests;

/// <summary>
/// **A recorded server pause on a real demo** (B880 review 13c, item 3): the 2008 granary POV reads `svc_SetPause` true at
/// demo 15,513 and false at 15,547 (`tick-offset`). `CL_ReadPackets` (engine.dll x64 PE stamp <c>0x6AC41507</c>,
/// <c>0x18008e4f0</c>) does not advance the client tick while `cl.IsPaused()`, so frames 15,514 to 15,547 hold it, one
/// paused tick each; and `InterpolateServerEntities` draws the last received value while paused
/// (<c>c_baseentity.cpp:3226</c>).
/// </summary>
public sealed class ServerPauseCorpusTests
{
    private const string Demo = "tf2-2008-build3420-spec-pov-cp_granary";

    /// <remarks>
    /// **No held-place assertion here, deliberately** (B880 review 13c): one was written (the recorder at 15,513 and
    /// 15,546.5, control 15,400.5 → 15,432.5) and stayed green with the clock hold and the no-interpolation path both
    /// sabotaged — the recorder draws the same place there either way, so it could not fail. The held place is the
    /// synthetic `PlayersAt_EveryFrameOfAServerPause_DrawsTheLastReceivedValue`'s.
    /// </remarks>
    /// <summary>The client tick a cycle is advanced on: one paused tick per frame from 15,514 through 15,547, then 34 for
    /// good; 0 before.</summary>
    [TestCase(15513d, 0)]
    [TestCase(15514d, 1)]
    [TestCase(15546.5, 33)]
    [TestCase(15547d, 34)]
    [TestCase(16000d, 34)]
    public void PausedTicksAt_TheGranaryPause_CountsEachPausedFrame(double tick, int paused) =>
        Timeline().AtTheEnd().Table.ShouldNotBeNull().Clock.PausedTicksAt(tick).ShouldBe(paused);

    private static DemoTimeline Timeline()
    {
        if (Corpus.Demo(Demo) is { } path)
        {
            return CorpusPlay.Of(path);
        }

        Assert.Ignore($"{Demo}.dem is not available");
        throw new InvalidOperationException("unreachable: Assert.Ignore throws");
    }
}
