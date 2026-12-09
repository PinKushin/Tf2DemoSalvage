using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.TestSupport;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The seek (D283 step 4, D270, D282): `demo_gototick` behind the playback tick reloads the demo and skips from its start
/// to the first tick at or past the target once `dem_synctick` is read (finding 118, `CDemoPlayer::SkipToTick`,
/// `0x180074e10`). Above Valve, the restart is a snapshot of the host, and the skip replays the frames playing drew, so a
/// seek to a tick lands on the very state playing there reached: the whole host, compared by <see cref="StateCopy.Digest"/>.
/// </summary>
public sealed class DemoPlaybackConformanceTests
{
    private static DemoPlayback Playback(byte[] demo, double snapshotSeconds)
    {
        ReadOnlyMemory<byte> file = demo;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])];

        // A real recording carries one `dem_synctick` after its sign-on, which the generator does not write.
        int signedOn = commands.FindLastIndex(command => command.Type == DemoCommandType.Signon) + 1;
        commands.Insert(signedOn, new DemoCommand(DemoCommandType.SyncTick, 0, ReadOnlyMemory<byte>.Empty, ReadOnlyMemory<byte>.Empty));
        return new DemoPlayback(
            commands,
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => true, CheckpointWindowSweepConformanceTests.Facts.FactsOf),
            snapshotSeconds);
    }

    private static byte[] Demo(int seed) =>
        CheckpointWindowSweepConformanceTests.Generate(new Random(seed), extended: false, out _, out _);

    private static string Digest(DemoPlayback playback) => playback.Host.Digest();

    /// <summary>A frame of between a third of a tick and two ticks, so frames run no tick, one, or two.</summary>
    private static double FrameTime(Random random) => (0.3 + (1.9 * random.NextDouble())) * ScenePropTrack.Tf2TickInterval;

    /// <summary>Plays to `dem_stop`, recording each frame's playback tick, whether it was synced, and the host's digest.</summary>
    private static List<(int Tick, bool Synced, string Digest)> PlayToTheEnd(DemoPlayback playback, Random frames)
    {
        List<(int, bool, string)> played = [];
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(FrameTime(frames));
            played.Add((playback.Host.PlaybackTick, playback.Host.Synced, Digest(playback)));
        }

        return played;
    }

    /// <summary>Where a skip ends: the first frame after `dem_synctick` at or past the target, else the last.</summary>
    private static (int Tick, bool Synced, string Digest) Landing(List<(int Tick, bool Synced, string Digest)> played, int target) =>
        played.FirstOrDefault(frame => frame.Synced && frame.Tick >= target, played[^1]);

    /// <summary>
    /// Snapshots every synced frame, every quarter second, and never past the first synced frame (so mostly the start,
    /// `demo_gototick`'s reload): whichever snapshot a seek starts from, it lands on what playing drew.
    /// </summary>
    [TestCase(0.0)]
    [TestCase(0.25)]
    [TestCase(double.PositiveInfinity)]
    public void Seek_ToAPlayedTick_LandsOnWhatPlayingThereReached(double snapshotSeconds)
    {
        int compared = 0;
        for (int seed = 0; seed < 4; seed++)
        {
            using DemoPlayback playback = Playback(Demo(seed), snapshotSeconds);
            List<(int Tick, bool Synced, string Digest)> played = PlayToTheEnd(playback, new Random(seed));
            int last = played.Where(frame => frame.Synced).Max(frame => frame.Tick);

            // Backward, forward past the current frame, the start, and the same tick twice.
            foreach (int target in (int[])[last / 2, last / 4, (3 * last) / 4, 0, last, last / 3, last / 3])
            {
                playback.Seek(target, ScenePropTrack.Tf2TickInterval);

                (playback.Host.PlaybackTick, Digest(playback)).ShouldBe(
                    (Landing(played, target).Tick, Landing(played, target).Digest), $"seed {seed}, target {target}");
                compared++;
            }
        }

        compared.ShouldBe(28);
    }

    /// <summary>
    /// D282: a seek replays the latest playthrough. Played at one rate, sought back, played on at another: a seek after
    /// the turn lands on the second playthrough, one before it on the first.
    /// </summary>
    [Test]
    public void Seek_AfterPlayingOnAtANewRate_LandsOnTheLatestPlaythrough()
    {
        using DemoPlayback playback = Playback(Demo(1), snapshotSeconds: 0.25);
        List<(int Tick, bool Synced, string Digest)> first = PlayToTheEnd(playback, new Random(1));
        int last = first.Where(frame => frame.Synced).Max(frame => frame.Tick);

        playback.Seek(last / 3, ScenePropTrack.Tf2TickInterval);
        int turn = playback.Host.PlaybackTick;
        List<(int Tick, bool Synced, string Digest)> second = PlayToTheEnd(playback, new Random(99));

        playback.Seek((2 * last) / 3, ScenePropTrack.Tf2TickInterval);
        Digest(playback).ShouldBe(Landing(second, (2 * last) / 3).Digest);

        playback.Seek(turn - 5, ScenePropTrack.Tf2TickInterval);
        Digest(playback).ShouldBe(Landing(first, turn - 5).Digest);
    }

    /// <summary>D282: past the frames played, a seek runs frames of the viewer's frame time.</summary>
    [Test]
    public void Seek_PastTheFramesPlayed_RunsTheViewersFrames()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * ScenePropTrack.Tf2TickInterval;
        Random rate = new(2);
        double[] opening = [.. Enumerable.Range(0, 40).Select(_ => FrameTime(rate))];

        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0.25);
        using DemoPlayback straight = Playback(demo, snapshotSeconds: double.PositiveInfinity);
        foreach (double frame in opening)
        {
            sought.RunFrame(frame);
            straight.RunFrame(frame);
        }

        int target = straight.Host.PlaybackTick + 30;
        sought.Seek(target, viewer);
        while (!(straight.Host.Synced && straight.Host.PlaybackTick >= target) && !straight.Host.Stopped)
        {
            straight.RunFrame(viewer);
        }

        Digest(sought).ShouldBe(Digest(straight));
    }
}
