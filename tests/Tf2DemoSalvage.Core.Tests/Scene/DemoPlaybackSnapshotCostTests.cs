using System;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// <see cref="DemoPlayback.SnapshotCost"/>, the instrument for what a playback snapshot costs (B933): it is carried from
/// the snapshot itself, so it names the frame that took one and the thread that copied it.
/// </summary>
public sealed class DemoPlaybackSnapshotCostTests
{
    private static DemoPlayback Playback() =>
        new(
            SyntheticDemo.Synced(CheckpointWindowSweepConformanceTests.Generate(new Random(0), extended: false, out _, out _)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, CheckpointWindowSweepConformanceTests.Facts.FactsOf),
            snapshotSeconds: 0.25);

    [Test]
    public void SnapshotCost_PlayingToTheEnd_NamesEachSnapshotOnTheFrameThatTookIt()
    {
        using DemoPlayback playback = Playback();
        int taken = playback.SnapshotCost.Taken;

        while (!playback.Host.Stopped)
        {
            playback.RunFrame(ScenePropTrack.Tf2TickInterval, ViewGates.Drawn);
            SnapshotTiming cost = playback.SnapshotCost;
            if (cost.Taken == taken)
            {
                continue;
            }

            cost.Taken.ShouldBe(taken + 1);
            cost.Tick.ShouldBe(playback.Host.PlaybackTick);
            cost.Milliseconds.ShouldBeGreaterThan(0d);
            taken = cost.Taken;
        }

        // The control: the demo is long enough for several snapshots a quarter second apart.
        taken.ShouldBeGreaterThan(2);
    }

    /// <summary>B940: with the recorder behind, the thread playing copies no snapshot: the recorder's own thread does.</summary>
    [Test]
    public void SnapshotCost_WithTheRecorderBehind_IsCopiedOffThePlayingThread()
    {
        using DemoPlayback playback = Playback();
        _ = playback.RecordBehind();

        while (!playback.Host.Stopped)
        {
            playback.RunFrame(ScenePropTrack.Tf2TickInterval, ViewGates.Drawn);
        }

        playback.WaitForRecorder();

        playback.SnapshotCost.Taken.ShouldBeGreaterThan(2);
        playback.SnapshotCost.CopiedOn.ShouldNotBe(Environment.CurrentManagedThreadId);
    }

    /// <summary>
    /// B940 review 9 (Sonnet): a played frame that drops the record past it, left unrendered, still wakes the idle recorder,
    /// so it starts again and a wait for it ends. A frame of a different length after a seek back drops the record.
    /// </summary>
    [Test]
    public void WaitForRecorder_AfterAnUnrenderedFrameDropsTheRecord_Returns()
    {
        using DemoPlayback playback = Playback();
        _ = playback.RecordBehind();
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(ScenePropTrack.Tf2TickInterval, ViewGates.Drawn);
        }

        playback.WaitForRecorder();
        playback.Seek(playback.Host.PlaybackTick / 2, ScenePropTrack.Tf2TickInterval, ViewGates.Drawn);
        playback.AdvanceTo(playback.Host.DrawnTick + 0.5, jumped: false).ShouldBeTrue();

        System.Threading.Tasks.Task.Run(playback.WaitForRecorder).Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
    }

    /// <summary>
    /// B940 review 9 (Fable): disposing the playback wakes an idle recorder, which ends without a fault; it never ends on
    /// its own while the playback lives.
    /// </summary>
    [Test]
    public void RecordBehind_DisposedAfterPlaying_Ends()
    {
        DemoPlayback playback = Playback();
        System.Threading.Tasks.Task recorder = playback.RecordBehind();
        for (int frame = 0; frame < 40; frame++)
        {
            playback.RunFrame(ScenePropTrack.Tf2TickInterval, ViewGates.Drawn);
        }

        playback.WaitForRecorder();
        recorder.IsCompleted.ShouldBeFalse("the control: a recorder caught up waits for frames");

        playback.Dispose();

        recorder.Wait(TimeSpan.FromSeconds(30)).ShouldBeTrue();
    }
}
