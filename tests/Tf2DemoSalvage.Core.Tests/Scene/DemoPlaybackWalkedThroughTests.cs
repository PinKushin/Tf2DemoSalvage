using System;
using System.Threading;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **What the walk read through a tick** (D283, D284): the checkpoint pass runs no host of its own, so its decks hear the
/// walk's, through copies the walk never touches again — its first snapshot at or past the tick, or its host as `dem_stop`
/// left it for a tick past the last snapshot.
/// </summary>
public sealed class DemoPlaybackWalkedThroughTests
{
    private static DemoPlayback Playback() =>
        new(
            SyntheticDemo.Synced(CheckpointWindowSweepConformanceTests.Generate(new Random(5), extended: false, out _, out _)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, CheckpointWindowSweepConformanceTests.Facts.FactsOf),
            0.25d);

    /// <summary>
    /// A stepped walk to `dem_stop`: a tick gets the first snapshot at or past it — the same copy its own tick gets, and an
    /// earlier one than the tick after it — and a tick past every snapshot gets the host `dem_stop` left. The control: with
    /// no walk, nothing was read.
    /// </summary>
    [Test]
    public void WalkedThrough_ASteppedWalk_IsTheFirstSnapshotAtOrPastTheTickThenTheEnd()
    {
        using DemoPlayback playback = Playback();
        playback.WalkedThrough(0, CancellationToken.None).ShouldBeNull("the control: no walk, nothing read");

        while (playback.WalkFrame())
        {
            // One frame of the walk a call.
        }

        DemoHost first = playback.WalkedThrough(int.MinValue, CancellationToken.None).ShouldNotBeNull();
        DemoHost next = playback.WalkedThrough(first.PlaybackTick + 1, CancellationToken.None).ShouldNotBeNull();
        DemoHost at = playback.WalkedThrough(next.PlaybackTick, CancellationToken.None).ShouldNotBeNull();
        DemoHost end = playback.WalkedThrough(int.MaxValue, CancellationToken.None).ShouldNotBeNull();

        next.PlaybackTick.ShouldBeGreaterThan(first.PlaybackTick, "the tick past the first snapshot gets the next");
        next.Stopped.ShouldBeFalse("the next snapshot, not the end: the walk took more than two");
        at.ShouldBeSameAs(next, "a snapshot's own tick gets that snapshot");
        end.Stopped.ShouldBeTrue("past every snapshot, the host `dem_stop` left");
        end.PlaybackTick.ShouldBeGreaterThanOrEqualTo(next.PlaybackTick);
        playback.WalkedThrough(end.PlaybackTick + 1, CancellationToken.None).ShouldBeSameAs(end);
    }

    /// <summary>
    /// A walk on its thread is waited on: a tick past every snapshot returns once the walk reaches `dem_stop`, and a
    /// cancelled wait throws rather than returning what was not read.
    /// </summary>
    [Test]
    public void WalkedThrough_AWalkOnItsThread_WaitsForItsEndAndACancelThrows()
    {
        using DemoPlayback playback = Playback();
        Should.Throw<OperationCanceledException>(() => playback.WalkedThrough(int.MaxValue, new CancellationToken(canceled: true)));

        playback.WalkAhead();
        using CancellationTokenSource limit = new(TimeSpan.FromMinutes(2));

        playback.WalkedThrough(int.MaxValue, limit.Token).ShouldNotBeNull().Stopped.ShouldBeTrue("the end, waited for");
    }
}
