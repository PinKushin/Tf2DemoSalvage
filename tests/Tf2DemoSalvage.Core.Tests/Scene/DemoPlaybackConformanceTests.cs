using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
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
    private static DemoPlayback Playback(byte[] demo, double snapshotSeconds) =>
        new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            snapshotSeconds);

    private static byte[] Demo(int seed) =>
        SweptTrack.Generate(new Random(seed), extended: false, out _, out _);

    private static string Digest(DemoPlayback playback) => playback.Host.Digest();

    /// <summary>Every frame drawn whole; the fog's gates are <see cref="PlayerFogConformanceTests"/>'.</summary>
    private static readonly ViewGates Drawn = ViewGates.Drawn;

    /// <summary>A frame of between a third of a tick and two ticks, so frames run no tick, one, or two.</summary>
    private static double FrameTime(Random random) => (0.3 + (1.9 * random.NextDouble())) * SceneMath.Tf2TickInterval;

    /// <summary>Plays to `dem_stop`, recording each frame's playback tick, whether it was synced, and the host's digest.</summary>
    private static List<(int Tick, bool Synced, string Digest)> PlayToTheEnd(DemoPlayback playback, Random frames)
    {
        List<(int, bool, string)> played = [];
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(FrameTime(frames), Drawn);
            played.Add((playback.Host.PlaybackTick, playback.Host.Synced, Digest(playback)));
        }

        return played;
    }

    /// <summary>Where a skip ends: the first frame after `dem_synctick` at or past the target, else the last.</summary>
    private static (int Tick, bool Synced, string Digest) Landing(List<(int Tick, bool Synced, string Digest)> played, int target) =>
        played.FirstOrDefault(frame => frame.Synced && frame.Tick >= target, played[^1]);

    /// <summary>
    /// `dem_stop` ends playback (`CDemoPlayer::StopPlayback`): the host runs no further frame, so a viewer still asking for
    /// later ticks, by frame or by clock, holds the last frame drawn.
    /// </summary>
    [Test]
    public void RunFrame_AfterDemStop_HoldsTheLastFrame()
    {
        using DemoPlayback playback = Playback(Demo(0), 0.25);
        PlayToTheEnd(playback, new Random(0));
        (int Tick, double Drawn, string Digest) last = (playback.Host.PlaybackTick, playback.Host.DrawnTick, Digest(playback));

        playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        playback.AdvanceTo(playback.Host.DrawnTick + 3.5, jumped: false, Drawn);

        (playback.Host.PlaybackTick, playback.Host.DrawnTick, Digest(playback)).ShouldBe(last);
    }

    /// <summary>
    /// A frame time of zero, or of a millionth of a second, runs no tick: a seek past the frames played must still get
    /// there rather than spin the viewer's thread.
    /// </summary>
    [TestCase(0d)]
    [TestCase(0.000001)]
    public void Seek_PastTheFramesPlayedWithANoTickFrameTime_ReachesTheTick(double viewerFrameTime)
    {
        using DemoPlayback playback = Playback(Demo(0), 0.25);

        playback.Seek(40, viewerFrameTime, Drawn);

        playback.Host.PlaybackTick.ShouldBeGreaterThanOrEqualTo(40);
    }

    /// <summary>
    /// A frame time that is not a number, or infinite, would hang the replay (a NaN floor, or a tick count saturated to
    /// `int.MaxValue`); a negative one is no frame time. All refused at the call, by name, before the replay hands the
    /// host a frame (whose own refusal names its `frameTime`).
    /// </summary>
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-1d)]
    [TestCase(1e8)]
    public void Seek_ANonFiniteNegativeOrSaturatingFrameTime_Throws(double viewerFrameTime)
    {
        using DemoPlayback playback = Playback(Demo(0), 0.25);

        Should.Throw<ArgumentOutOfRangeException>(() => playback.Seek(40, viewerFrameTime, Drawn)).ParamName.ShouldBe("viewerFrameTime");
    }

    /// <summary>
    /// The same frame times, given to a frame run directly: refused before the frame is recorded, so a later seek replays
    /// only good frames and reaches its tick.
    /// </summary>
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(-1d)]
    [TestCase(1e8)]
    public void RunFrame_ANonFiniteNegativeOrSaturatingFrameTime_ThrowsAndRecordsNothing(double frameTime)
    {
        using DemoPlayback playback = Playback(Demo(0), 0.25);

        Should.Throw<ArgumentOutOfRangeException>(() => playback.RunFrame(frameTime, Drawn));
        playback.Seek(40, SceneMath.Tf2TickInterval, Drawn);

        playback.Host.PlaybackTick.ShouldBeGreaterThanOrEqualTo(40);
    }

    /// <summary>
    /// The host adds a frame time as a float (`Host_FilterTime`'s `host_frametime`), so a frame time that differs from the
    /// recorded one only past a float's precision runs the host to the same state: the frames recorded after it are kept.
    /// One that differs as a float, by its last bit, discards them: the seek lands on the first synced frame, and the
    /// record keeps the frames through the first synced frame, plus the new one. Other gates discard them too: the render
    /// writes the fog back, so the frame renders the host to another state.
    /// </summary>
    [TestCase(false, false)]
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void RunFrame_AfterASeekBack_KeepsTheRecordedFramesOnlyWhenTheFloatTimeAndGatesMatch(bool differsAsFloat, bool otherGates)
    {
        double recordedTime = SceneMath.Tf2TickInterval;
        double again = differsAsFloat ? MathF.BitIncrement((float)recordedTime) : (float)recordedTime;
        (BitConverter.DoubleToInt64Bits(again) == BitConverter.DoubleToInt64Bits(recordedTime)).ShouldBeFalse();
        int toSync = 0;
        using (DemoPlayback fresh = Playback(Demo(0), double.PositiveInfinity))
        {
            while (!fresh.Host.Synced && !fresh.Host.Stopped)
            {
                fresh.RunFrame(recordedTime, Drawn);
                toSync++;
            }

            fresh.Host.Synced.ShouldBeTrue();
        }

        toSync.ShouldBeLessThan(59);

        using DemoPlayback playback = Playback(Demo(0), double.PositiveInfinity);
        for (int frame = 0; frame < 60; frame++)
        {
            playback.RunFrame(recordedTime, Drawn);
        }

        playback.Seek(int.MinValue, recordedTime, Drawn);
        playback.RunFrame(again, otherGates ? Drawn with { DrawMonitors = false } : Drawn);

        playback.RecordedFrames.ShouldBe(differsAsFloat || otherGates ? toSync + 1 : 60);
    }

    /// <summary>A NaN or negative snapshot spacing is not a spacing (a NaN would silently act as infinity): refused at construction.</summary>
    [TestCase(double.NaN)]
    [TestCase(-1d)]
    public void Construct_ANaNOrNegativeSnapshotSpacing_Throws(double snapshotSeconds) =>
        Should.Throw<ArgumentOutOfRangeException>(() => Playback(Demo(0), snapshotSeconds));

    /// <summary>A non-finite tick reaches no frame, so its replay would play to `dem_stop`: refused at the call.</summary>
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void AdvanceTo_ANonFiniteTick_Throws(double tick)
    {
        using DemoPlayback playback = Playback(Demo(0), 0.25);

        Should.Throw<ArgumentOutOfRangeException>(() => playback.AdvanceTo(tick, jumped: false, Drawn));
    }

    /// <summary>
    /// A tick behind the one drawn but past the frame before it is drawn by the frame now drawn (the first frame drawing
    /// it), so it is not a replay: the host is the same object, untouched.
    /// </summary>
    [Test]
    public void AdvanceTo_BackWithinTheFrameDrawn_KeepsTheHost()
    {
        using DemoPlayback playback = Playback(Demo(0), 0.25);
        while (!playback.Host.Synced || playback.Host.PlaybackTick < 20)
        {
            playback.RunFrame(2 * SceneMath.Tf2TickInterval, Drawn);
        }

        DemoHost host = playback.Host;
        (double Drawn, string Digest) drawn = (host.DrawnTick, Digest(playback));

        playback.AdvanceTo(drawn.Drawn - 1.5, jumped: false, Drawn);

        playback.Host.ShouldBeSameAs(host);
        (playback.Host.DrawnTick, Digest(playback)).ShouldBe(drawn);
    }

    /// <summary>
    /// `host_framerate 30` makes every frame's time the one float 1/30 (`Host_FilterTime`, `0x1801a1920`; B1042), though the viewer asks for ticks,
    /// whose differences round to it or its neighbor. The control has no fixed step and shows both.
    /// </summary>
    [TestCase(true, 1)]
    [TestCase(false, 2)]
    public void AdvanceTo_UnderAFixedStep_RunsEveryFrameForThatStepExactly(bool stepped, int lengths)
    {
        const double Step = 1d / 30d;
        using DemoPlayback playback = Playback(Demo(2), 0.25);
        Opening(playback, new Random(2));
        playback.FixedStep = stepped ? () => Step : null;
        double from = playback.Host.DrawnTick;
        HashSet<float> seen = [];

        for (int frame = 1; from + (frame * Step / 0.015) < LastTick(Demo(2)) - 2; frame++)
        {
            playback.AdvanceTo(from + (frame * Step / playback.Host.IntervalPerTick), jumped: false, Drawn).ShouldBeTrue();
            seen.Add(playback.Host.FrameTime);
        }

        seen.Count.ShouldBeGreaterThanOrEqualTo(lengths);
        (seen.Contains((float)Step), stepped && seen.Count > 1).ShouldBe((true, false));
    }

    /// <summary>
    /// A frame that lands on a whole tick has read that tick's packet (B954), as `demo_gototick` lands: its `host_tickcount` is a
    /// whole number. The way there is rounded to the float `host_frametime`, which could leave the host's remainder a hair short
    /// of the tick, and its packet unread. Twenty rates near each frame rate play to tick 10, jump to 20 and then draw each
    /// whole tick to 40, as a seek's window does; before the fix 0, 10, 12 and 11 of the twenty fell short (*arithmetic*). So
    /// 60 is the control that the test does not ask for more than a landing gives.
    /// </summary>
    /// <param name="framesPerSecond">The frame rate played at.</param>
    [TestCase(60)]
    [TestCase(144)]
    [TestCase(300)]
    [TestCase(1000)]
    public void AdvanceTo_AWholeTickAfterFractionalFrames_HasReadThatTick(int framesPerSecond)
    {
        List<string> late = [];
        for (int rate = 0; rate < 20; rate++)
        {
            using DemoPlayback playback = Playback(Demo(2), 0.25);
            double step = 1d / (framesPerSecond * (1d + (rate / 1000d))) / SceneMath.Tf2TickInterval;
            playback.AdvanceTo(1d, jumped: false, Drawn).ShouldBeTrue();
            for (double tick = 1d + step; tick < 10d; tick += step)
            {
                playback.AdvanceTo(tick, jumped: false, Drawn).ShouldBeTrue();
            }

            for (int tick = 20; tick <= 40; tick++)
            {
                playback.AdvanceTo(tick, jumped: tick == 20, Drawn).ShouldBeTrue();
                if (playback.Host.PlaybackTick < tick)
                {
                    late.Add($"rate {rate} at {tick}: {playback.Host.PlaybackTick}, drawn {playback.Host.DrawnTick:R}");
                }

                // The jump's own frame may land past 20, and past 21 at 60 a second, whose frames are longer than a tick.
                (playback.Host.DrawnTick - tick).ShouldBeInRange(-0.0001, tick < 22 ? 1.2 : 0.0001, "the frame lands where it was asked");
            }
        }

        late.ShouldBeEmpty();
    }

    /// <summary>
    /// <see cref="DemoHost.TimeOntoWholeTick"/> moves only a frame that ends within the distance given short of a whole tick, and
    /// then by less than that distance: a frame that ends farther short, on the tick or past it keeps its own time.
    /// </summary>
    /// <param name="offTick">How far past a whole tick the frame ends, in seconds; negative for short of it.</param>
    /// <param name="moved">Whether its time changes.</param>
    [TestCase(-0.0000005, true)]
    [TestCase(-0.00001, false)]
    [TestCase(0d, false)]
    [TestCase(0.0000005, false)]
    public void TimeOntoWholeTick_AFrameNearATick_MovesOnlyOneAHairShort(double offTick, bool moved)
    {
        using DemoHost host = Host(Demo(2));
        double frame = (2 * (double)host.IntervalPerTick) + offTick;

        double time = host.TimeOntoWholeTick(frame, 0.000001);
        host.RunFrame(time);

        (BitConverter.DoubleToInt64Bits(time) != BitConverter.DoubleToInt64Bits(frame)).ShouldBe(moved);
        Math.Abs(time - frame).ShouldBeLessThan(0.000001);
        host.HostTickCount.ShouldBe(offTick < -0.000001 ? 1 : 2);
    }

    /// <summary>
    /// B931: a played frame is one frame however long it runs. `Host_FilterTime` (engine.dll `0x1801a1920`) caps a playback
    /// frame at a tenth of a second times the timescale, so up to eight tenths at the transport's fastest speed, 8, and the
    /// engine skips only on `demo_gototick`. A jump the same distance ahead replays instead, one tick a frame from the host
    /// drawn (no frame played on the spot yet to time it): the 53⅓ ticks take 54.
    /// </summary>
    [TestCase(false, 1)]
    [TestCase(true, 54)]
    public void AdvanceTo_EightTenthsOfASecondAhead_RunsOneFrameUnlessAJump(bool jumped, int frames)
    {
        byte[] demo = Demo(2);
        using DemoPlayback playback = Playback(demo, 0.25);
        Opening(playback, new Random(2));
        playback.Host.Synced.ShouldBeTrue();
        int before = playback.RecordedFrames;
        double target = playback.Host.DrawnTick + (0.8 / playback.Host.IntervalPerTick);
        target.ShouldBeLessThan(LastTick(demo), "the target lies inside the demo");

        playback.AdvanceTo(target, jumped, Drawn).ShouldBeTrue();

        playback.RecordedFrames.ShouldBe(before + frames);
        if (!jumped)
        {
            ((playback.Host.DrawnTick - target) * playback.Host.IntervalPerTick).ShouldBe(0d, 0.000001);
        }
    }

    /// <summary>
    /// Snapshots every synced frame, every quarter second, and never past the first synced frame (so mostly the start,
    /// `demo_gototick`'s reload): whichever snapshot a seek starts from, it lands on what playing drew.
    /// </summary>
    /// <remarks>
    /// With the recorder behind (B940), the snapshots are its own host's, replayed from the frames recorded on its thread;
    /// the first seek runs while it may still be recording, the rest once it has caught up.
    /// </remarks>
    [TestCase(0.0, false)]
    [TestCase(0.25, false)]
    [TestCase(double.PositiveInfinity, false)]
    [TestCase(0.0, true)]
    [TestCase(0.25, true)]
    public void Seek_ToAPlayedTick_LandsOnWhatPlayingThereReached(double snapshotSeconds, bool recorderBehind)
    {
        int compared = 0;
        for (int seed = 0; seed < 4; seed++)
        {
            using DemoPlayback playback = Playback(Demo(seed), snapshotSeconds);
            if (recorderBehind)
            {
                _ = playback.RecordBehind();
            }

            List<(int Tick, bool Synced, string Digest)> played = PlayToTheEnd(playback, new Random(seed));
            int last = played.Where(frame => frame.Synced).Max(frame => frame.Tick);
            playback.Seek(last / 2, SceneMath.Tf2TickInterval, Drawn);
            playback.WaitForRecorder();

            // Backward, forward past the current frame, the start, and the same tick twice.
            foreach (int target in (int[])[last / 2, last / 4, (3 * last) / 4, 0, last, last / 3, last / 3])
            {
                playback.Seek(target, SceneMath.Tf2TickInterval, Drawn);

                (playback.Host.PlaybackTick, Digest(playback)).ShouldBe(
                    (Landing(played, target).Tick, Landing(played, target).Digest), $"seed {seed}, target {target}");
                compared++;
            }
        }

        compared.ShouldBe(28);
    }

    /// <summary>
    /// A map's smoke stack and steam jet are the client's to move (`ParticleMgr()->Simulate`, `cdll_client_int.cpp:2234`; B990): the host's own frame makes and
    /// moves their puffs, and a seek lands on the very puffs playing there had, their turns and the C library's `rand()` with them (D270).
    /// </summary>
    [TestCase(0.25)]
    [TestCase(double.PositiveInfinity)]
    public void Seek_ToATickOfAMapsSmoke_LandsOnThePuffsPlayingHad(double snapshotSeconds)
    {
        Dictionary<string, PropertyValue> stack = new(StringComparer.Ordinal)
        {
            [$"{ClientSmokeStackEntity.Table}.m_vecOrigin"] = PropertyValue.FromVector(100f, 0f, 0f),
            [$"{ClientSmokeStackEntity.Table}.m_SpreadSpeed"] = PropertyValue.FromFloat(10f),
            [$"{ClientSmokeStackEntity.Table}.m_Speed"] = PropertyValue.FromFloat(45f),
            [$"{ClientSmokeStackEntity.Table}.m_Rate"] = PropertyValue.FromFloat(15f),
            [$"{ClientSmokeStackEntity.Table}.m_JetLength"] = PropertyValue.FromFloat(32f),
            [$"{ClientSmokeStackEntity.Table}.m_bEmit"] = PropertyValue.FromInt(1),
            [$"{ClientSmokeStackEntity.Table}.m_flTwist"] = PropertyValue.FromFloat(10f),
            [$"{ClientSmokeStackEntity.Table}.m_flRollSpeed"] = PropertyValue.FromFloat(6f),
        };
        Dictionary<string, PropertyValue> jet = new(StringComparer.Ordinal)
        {
            [$"{ClientSteamJet.Table}.m_vecOrigin"] = PropertyValue.FromVector(0f, 100f, 0f),
            [$"{ClientSteamJet.Table}.m_SpreadSpeed"] = PropertyValue.FromFloat(10f),
            [$"{ClientSteamJet.Table}.m_Speed"] = PropertyValue.FromFloat(120f),
            [$"{ClientSteamJet.Table}.m_Rate"] = PropertyValue.FromFloat(26f),
            [$"{ClientSteamJet.Table}.m_JetLength"] = PropertyValue.FromFloat(80f),
            [$"{ClientSteamJet.Table}.m_bEmit"] = PropertyValue.FromInt(1),
            [$"{ClientSteamJet.Table}.m_flRollSpeed"] = PropertyValue.FromFloat(8f),
        };
        byte[] demo = SyntheticEffects.WithAPacketEveryTick(SyntheticEffects.Demo(
            [new(40, ClientSmokeStackEntity.ClassName, stack), new(45, ClientSteamJet.ClassName, jet)],
            [],
            [],
            [new(200, 40, new Dictionary<string, PropertyValue>(StringComparer.Ordinal) { [$"{ClientSmokeStackEntity.Table}.m_Speed"] = PropertyValue.FromFloat(50f) })]));
        using DemoPlayback playback = Playback(demo, snapshotSeconds);
        List<(int Tick, bool Synced, string Digest)> played = PlayToTheEnd(playback, new Random(7));

        Puffs(playback).Count.ShouldBeGreaterThan(3, "the control: the host's frame made them");
        Jet(playback).Count.ShouldBeGreaterThan(3, "the control: and the jet's");
        int last = played.Where(static frame => frame.Synced).Max(static frame => frame.Tick);

        foreach (int target in (int[])[last / 2, last / 4, (3 * last) / 4, last])
        {
            playback.Seek(target, SceneMath.Tf2TickInterval, Drawn);
            Puffs(playback).ShouldNotBeEmpty();
            Jet(playback).ShouldNotBeEmpty();
            Digest(playback).ShouldBe(Landing(played, target).Digest, $"target {target}");
        }

        static IReadOnlyList<SmokePuff> Puffs(DemoPlayback playback) =>
            playback.Host.Entities.ShouldNotBeNull().Get(40).ShouldNotBeNull().SmokeStack.ShouldNotBeNull().Puffs;

        static IReadOnlyList<SteamPuff> Jet(DemoPlayback playback) =>
            playback.Host.Entities.ShouldNotBeNull().Get(45).ShouldNotBeNull().SteamJet.ShouldNotBeNull().Puffs;
    }

    /// <summary>
    /// D282: a seek replays the latest playthrough. Played at one rate, sought back, played on at another: a seek after
    /// the turn lands on the second playthrough, one before it on the first.
    /// </summary>
    /// <remarks>With the recorder behind (B940), the turn drops the snapshots it took past it, and it records the second.</remarks>
    [TestCase(false)]
    [TestCase(true)]
    public void Seek_AfterPlayingOnAtANewRate_LandsOnTheLatestPlaythrough(bool recorderBehind)
    {
        using DemoPlayback playback = Playback(Demo(1), snapshotSeconds: 0.25);
        if (recorderBehind)
        {
            _ = playback.RecordBehind();
        }

        List<(int Tick, bool Synced, string Digest)> first = PlayToTheEnd(playback, new Random(1));
        int last = first.Where(frame => frame.Synced).Max(frame => frame.Tick);

        playback.Seek(last / 3, SceneMath.Tf2TickInterval, Drawn);
        int turn = playback.Host.PlaybackTick;
        List<(int Tick, bool Synced, string Digest)> second = PlayToTheEnd(playback, new Random(99));
        playback.WaitForRecorder();

        playback.Seek((2 * last) / 3, SceneMath.Tf2TickInterval, Drawn);
        Digest(playback).ShouldBe(Landing(second, (2 * last) / 3).Digest);

        playback.Seek(turn - 5, SceneMath.Tf2TickInterval, Drawn);
        Digest(playback).ShouldBe(Landing(first, turn - 5).Digest);
    }

    /// <summary>
    /// B940: a turn drops the record past it, and the recorder starts again from the last snapshot left. The first
    /// playthrough stops halfway; played on from a sixth at a third of a tick a frame, the second runs past the first's
    /// frames, where a recorder still on the first would snapshot a state no frame drew.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void Seek_AfterATurnPlayedPastTheFirstPlaythroughsFrames_LandsOnTheSecond(bool recorderBehind)
    {
        byte[] demo = Demo(1);
        using DemoPlayback playback = Playback(demo, snapshotSeconds: 0.25);
        if (recorderBehind)
        {
            _ = playback.RecordBehind();
        }

        int last = LastTick(demo);
        Random rate = new(1);
        int firstFrames = 0;
        while (!(playback.Host.Synced && playback.Host.PlaybackTick >= last / 2))
        {
            playback.RunFrame(FrameTime(rate), Drawn);
            firstFrames++;
        }

        playback.WaitForRecorder();
        playback.Seek(last / 6, SceneMath.Tf2TickInterval, Drawn);
        List<(int Tick, bool Synced, string Digest)> second = [];
        while (!playback.Host.Stopped)
        {
            playback.RunFrame(0.3 * SceneMath.Tf2TickInterval, Drawn);
            second.Add((playback.Host.PlaybackTick, playback.Host.Synced, Digest(playback)));
        }

        second.Count.ShouldBeGreaterThan(firstFrames, "the control: the second playthrough runs past the first's frames");
        playback.WaitForRecorder();

        foreach (int target in (int[])[(3 * last) / 4, (9 * last) / 10])
        {
            playback.Seek(target, SceneMath.Tf2TickInterval, Drawn);

            Digest(playback).ShouldBe(Landing(second, target).Digest, $"target {target}");
        }
    }

    /// <summary>D282: past the frames played, a seek runs frames of the viewer's frame time.</summary>
    [Test]
    public void Seek_PastTheFramesPlayed_RunsTheViewersFrames()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        Random rate = new(2);
        double[] opening = [.. Enumerable.Range(0, 40).Select(_ => FrameTime(rate))];

        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0.25);
        using DemoPlayback straight = Playback(demo, snapshotSeconds: double.PositiveInfinity);
        foreach (double frame in opening)
        {
            sought.RunFrame(frame, Drawn);
            straight.RunFrame(frame, Drawn);
        }

        int target = straight.Host.PlaybackTick + 30;
        sought.Seek(target, viewer, Drawn);
        while (!(straight.Host.Synced && straight.Host.PlaybackTick >= target) && !straight.Host.Stopped)
        {
            straight.RunFrame(viewer, Drawn);
        }

        Digest(sought).ShouldBe(Digest(straight));
    }

    /// <summary>
    /// D284: past the frames played, a seek restores the walk's latest snapshot before the target and plays on from it at
    /// the viewer's frame time. The walk plays one tick a frame from the start and, at a spacing of 0, snapshots every
    /// synced frame. So the landing is a one-tick playthrough's last frame before the target, then the viewer's frames;
    /// the frames played before the jump stay recorded, with the jump's own after them.
    /// </summary>
    [Test]
    public async Task Seek_PastTheFramesPlayedWithTheWalkDone_LandsFromTheWalksSnapshot()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        Opening(sought, new Random(2));
        int target = (sought.Host.PlaybackTick + LastTick(demo)) / 2;

        sought.Seek(target, viewer, Drawn).ShouldBeTrue();

        (string landed, int jumped) = WalkLanding(demo, target, viewer);
        Digest(sought).ShouldBe(landed);
        sought.RecordedFrames.ShouldBe(OpeningFrames + jumped);
    }

    /// <summary>
    /// The server's `sv_cheats` is known by the read that set it, and the host a jump lands on names the same one (B1071): the walk's, which
    /// read the demo for itself, and a snapshot's on the way back. So neither looks like another set.
    /// </summary>
    [Test]
    public async Task CheatsSetAt_ForwardOverTheWalksSnapshotAndBack_IsTheSameRead()
    {
        List<DemoCommand> commands = SyntheticDemo.Synced(Demo(2));
        commands.Insert(
            commands.FindIndex(static command => command.Type == DemoCommandType.SyncTick),
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0, new SetConVarMessage([new KeyValuePair<string, string>("sv_cheats", "1")])));
        using DemoPlayback sought = new(
            commands, SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf), snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        Opening(sought, new Random(2));
        (int setAt, DemoHost before) = (sought.Host.CheatsSetAt, sought.Host);
        setAt.ShouldBeGreaterThan(0);
        int near = sought.Host.PlaybackTick, target = (near + LastTick(Demo(2))) / 2;

        sought.Seek(target, 0.01, Drawn).ShouldBeTrue();
        sought.Host.ShouldNotBeSameAs(before, "the control: it landed on another host");
        sought.Host.CheatsSetAt.ShouldBe(setAt);

        sought.Seek(near, 0.01, Drawn).ShouldBeTrue();
        sought.Host.CheatsSetAt.ShouldBe(setAt);
    }

    /// <summary>
    /// D284: while the walk has yet to reach a jump's target, the jump waits with the host untouched (the viewer draws
    /// the demo meanwhile), and once the walk comes within a spacing of the target it lands from the walk's latest
    /// snapshot, short of the one a finished walk would give.
    /// </summary>
    [Test]
    public void Seek_PastTheWalksReach_WaitsThenLandsFromTheWalk()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        Opening(sought, new Random(2));
        int target = (sought.Host.PlaybackTick + LastTick(demo)) / 2;
        sought.WalkFrame().ShouldBeTrue();
        int walked = 1;
        DemoHost waiting = sought.Host;
        string drawn = Digest(sought);

        sought.Seek(target, viewer, Drawn).ShouldBeFalse();
        sought.AdvanceTo(target, jumped: true, Drawn).ShouldBeFalse();

        sought.Host.ShouldBeSameAs(waiting);
        Digest(sought).ShouldBe(drawn);
        while (!sought.Seek(target, viewer, Drawn))
        {
            sought.WalkFrame().ShouldBeTrue("the walk reaches the target before dem_stop");
            walked++;
        }

        using (DemoHost walk = Host(demo))
        {
            for (int frame = 0; frame < walked; frame++)
            {
                walk.RunFrame(walk.IntervalPerTick);
            }

            ((target - walk.DrawnTick) * walk.IntervalPerTick).ShouldBeLessThanOrEqualTo(0.25d, "it waited until the walk came within a quarter second");
        }

        WalkLanding(demo, target, viewer, walked).Digest.ShouldNotBe(WalkLanding(demo, target, viewer).Digest, "the control: it landed short of a finished walk");
        Digest(sought).ShouldBe(WalkLanding(demo, target, viewer, walked).Digest);
    }

    /// <summary>
    /// D292: the seek path asks whether a jump would wait before it shows the jump, and freezes the frame drawn while it
    /// would. So the answer is the jump's own, walk frame by walk frame, and asking moves nothing. The control: it waited
    /// over several walk frames, and a tick just past the one drawn, which plays on from it, does not wait.
    /// </summary>
    [Test]
    public void WaitsFor_AJumpPastTheWalksReach_IsWhatTheJumpAnswersAndMovesNothing()
    {
        byte[] demo = Demo(2);
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        Opening(sought, new Random(2));
        int target = (sought.Host.PlaybackTick + LastTick(demo)) / 2;
        sought.WalkFrame().ShouldBeTrue();
        int waited = 0;

        while (sought.WaitsFor(target))
        {
            DemoHost host = sought.Host;
            string drawn = Digest(sought);

            sought.WaitsFor(sought.Host.DrawnTick + 1).ShouldBeFalse("the control: a tick past the one drawn plays on from it");
            sought.Host.ShouldBeSameAs(host);
            Digest(sought).ShouldBe(drawn);
            sought.AdvanceTo(target, jumped: true, Drawn).ShouldBeFalse();
            sought.WalkFrame().ShouldBeTrue("the walk reaches the target before dem_stop");
            waited++;
        }

        waited.ShouldBeGreaterThan(1, "the control: the jump waited over several walk frames");
        sought.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();
    }

    /// <summary>
    /// B1069: the walk and the recorder run at normal priority. Below it, with other programs on every processor, either held each of the
    /// collector's stops up for as long as it got none, and the frame and the sound with it. A jump waited likewise (B1000). Read as each reads the demo's
    /// commands. Windows only, where the viewer runs.
    /// </summary>
    [Test]
    [Platform("Win")]
    public async Task WalkAhead_BesideTheRecorder_BothRunAtNormalPriority()
    {
        byte[] demo = Demo(2);
        int playing = Environment.CurrentManagedThreadId;
        ConcurrentDictionary<int, ThreadPriority> lowest = [];

        IEnumerable<DemoCommand> Watched()
        {
            foreach (DemoCommand command in SyntheticDemo.Synced(demo))
            {
                if (Environment.CurrentManagedThreadId != playing)
                {
                    ThreadPriority now = Thread.CurrentThread.Priority;
                    lowest.AddOrUpdate(Environment.CurrentManagedThreadId, now, (_, was) => now < was ? now : was);
                }

                yield return command;
            }
        }

        using DemoPlayback sought = new(
            Watched(),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            snapshotSeconds: 0);
        _ = sought.RecordBehind();
        Opening(sought, new Random(2));
        sought.WaitForRecorder();

        await sought.WalkAhead().ConfigureAwait(false);

        lowest.Values.ShouldBe([ThreadPriority.Normal, ThreadPriority.Normal], "the recorder's thread and the walk's");
    }

    /// <summary>
    /// D284: a jump before any frame is played lands from the walk too, after one frame of the playback's own: the
    /// opening frame, which a landing at frame 0 would share with the start snapshot.
    /// </summary>
    [Test]
    public async Task Seek_PastTheWalksSnapshotsBeforeAnyFrame_LandsFromTheWalk()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        int target = LastTick(demo) / 2;

        sought.Seek(target, viewer, Drawn).ShouldBeTrue();

        (string landed, int jumped) = WalkLanding(demo, target, viewer);
        Digest(sought).ShouldBe(landed);
        sought.RecordedFrames.ShouldBe(1 + jumped);
    }

    /// <summary>
    /// D284: with nothing played yet, a jump past the walk's reach waits too, recording nothing.
    /// </summary>
    [Test]
    public void Seek_PastTheWalksReachBeforeAnyFrame_Waits()
    {
        byte[] demo = Demo(2);
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        sought.WalkFrame().ShouldBeTrue();
        DemoHost waiting = sought.Host;

        sought.Seek(LastTick(demo) / 2, SceneMath.Tf2TickInterval, Drawn).ShouldBeFalse();

        sought.Host.ShouldBeSameAs(waiting);
        sought.RecordedFrames.ShouldBe(0);
    }

    /// <summary>
    /// D284: a seek to a landing's own tick lands on the landing and keeps the record after it: a later seek between the
    /// landing and the jump's target replays the jump's own frames. The landing is the walk's last frame before the target.
    /// </summary>
    [Test]
    public async Task Seek_ToALandingsOwnTick_LandsOnItAndKeepsTheRecord()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        Opening(sought, new Random(2));
        int jump = (sought.Host.PlaybackTick + LastTick(demo)) / 2;
        int landed;
        string drawn;
        using (DemoHost walk = Host(demo))
        {
            (landed, drawn) = (walk.PlaybackTick, walk.Digest());
            while (!(walk.Synced && walk.PlaybackTick >= jump))
            {
                (landed, drawn) = (walk.PlaybackTick, walk.Digest());
                walk.RunFrame(walk.IntervalPerTick);
                walk.RenderView(Drawn);
            }
        }

        sought.Seek(jump, viewer, Drawn).ShouldBeTrue();
        string atJump = Digest(sought);
        int frames = sought.RecordedFrames;
        sought.Seek(landed, viewer, Drawn).ShouldBeTrue();

        Digest(sought).ShouldBe(drawn);
        sought.RecordedFrames.ShouldBe(frames, "the record after the landing is kept");
        sought.Seek(jump, viewer, Drawn).ShouldBeTrue();
        Digest(sought).ShouldBe(atJump);
    }

    /// <summary>
    /// D284: a drawn tick the landing is the first to draw restores the landing too, within a millionth of a second, as
    /// the host's own same-frame check takes it; and so does a seek to its tick from the ground before the jump, with the
    /// host at the landing's frame index (round 16). The offset is in ticks: a hundred-thousandth is under a millionth of
    /// a second.
    /// </summary>
    [TestCase(false, 0d)]
    [TestCase(false, -0.00001)]
    [TestCase(true, 0d)]
    public async Task Landing_AtItsTick_IsRestored(bool fromTheGroundBefore, double offset)
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        Opening(sought, new Random(2));
        double openingEnd = sought.Host.DrawnTick;
        int jump = (sought.Host.PlaybackTick + LastTick(demo)) / 2;
        int landed;
        string drawn;
        using (DemoHost walk = Host(demo))
        {
            (landed, drawn) = (walk.PlaybackTick, walk.Digest());
            while (!(walk.Synced && walk.PlaybackTick >= jump))
            {
                (landed, drawn) = (walk.PlaybackTick, walk.Digest());
                walk.RunFrame(walk.IntervalPerTick);
                walk.RenderView(Drawn);
            }
        }

        sought.Seek(jump, viewer, Drawn).ShouldBeTrue();
        int frames = sought.RecordedFrames;
        if (fromTheGroundBefore)
        {
            sought.AdvanceTo(openingEnd, jumped: true, Drawn).ShouldBeTrue();
            sought.RecordedFrames.ShouldBe(frames, "back on the ground before the jump, nothing forgotten");
            sought.Seek(landed, viewer, Drawn).ShouldBeTrue();
        }
        else
        {
            sought.AdvanceTo(WalkDrawn(demo, landed) + offset, jumped: true, Drawn).ShouldBeTrue();
        }

        Digest(sought).ShouldBe(drawn);
        sought.RecordedFrames.ShouldBe(frames, "the record after the landing is kept");
    }

    /// <summary>
    /// B940 review 11 (Fable): a jump that lands where an earlier landing ran no frame replaces it, and a recorder that had
    /// reached the earlier one starts from the later; so when a frame played on from the ground before drops the later
    /// landing, the recorder starts again, and the snapshots it takes on carry the ticks playing reached at their frames.
    /// Compared by frame and tick: digests after seeks there did not tell this apart, for a reason not established.
    /// </summary>
    [Test]
    public async Task Land_ReplacingALandingTheRecorderReached_StartsTheRecorderFromTheNewOne()
    {
        byte[] demo = Demo(2);
        using DemoPlayback behind = Playback(demo, snapshotSeconds: 0.25);
        using DemoPlayback kept = Playback(demo, snapshotSeconds: 0.25);
        foreach (DemoPlayback playback in (DemoPlayback[])[behind, kept])
        {
            await playback.WalkAhead().ConfigureAwait(false);
            playback.RecorderHeld = ReferenceEquals(playback, behind);
            Opening(playback, new Random(2));
            double openingEnd = playback.Host.DrawnTick;
            int frames = playback.RecordedFrames;

            // A hundred-thousandth of a tick past a walk snapshot: under a millionth of a second, so it runs no frame.
            double first = playback.WalkSnapshotFrom(WalkDrawn(demo, (playback.Host.PlaybackTick + LastTick(demo)) / 2))!.Value;
            playback.AdvanceTo(first + 0.00001, jumped: true, Drawn).ShouldBeTrue();
            playback.RecordedFrames.ShouldBe(frames, "the first landing ran no frame");
            while (ReferenceEquals(playback, behind) && playback.RecordFrame())
            {
                // The held recorder replays the opening and reaches the first landing; the other never ran past it.
            }

            playback.AdvanceTo(playback.WalkSnapshotFrom(first + 40)!.Value + 0.00001, jumped: true, Drawn).ShouldBeTrue();
            playback.RecordedFrames.ShouldBe(frames, "the second landing replaced the first, at the same frame");
            playback.AdvanceTo(openingEnd, jumped: true, Drawn).ShouldBeTrue();
            playback.RecorderHeld = false;
            PlayToTheEnd(playback, new Random(3));
        }

        // A snapshot copied on from the first landing carries its ticks at the frames played from before the jumps.
        behind.SnapshotsHeld.ShouldBe(kept.SnapshotsHeld);
    }

    /// <summary>
    /// D284: the ground a jump skipped was never drawn, so a seek into it lands from the walk as a seek past the frames
    /// recorded does, even after frames were played on from the jump; what was drawn after the jump is dropped. The
    /// control: replaying it here at the viewer's frame time lands elsewhere.
    /// </summary>
    [Test]
    public async Task Seek_IntoTheGroundAJumpSkipped_LandsFromTheWalk()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        using DemoPlayback alone = Playback(demo, snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        Opening(sought, new Random(2));
        Opening(alone, new Random(2));
        int played = sought.Host.PlaybackTick;
        int jump = (played + LastTick(demo)) / 2;
        sought.Seek(jump, viewer, Drawn).ShouldBeTrue();
        for (int frame = 0; frame < 20; frame++)
        {
            sought.RunFrame(viewer, Drawn);
        }

        int gap = (played + jump) / 2;
        sought.Seek(gap, viewer, Drawn).ShouldBeTrue();
        alone.Seek(gap, viewer, Drawn);

        (string landed, int jumped) = WalkLanding(demo, gap, viewer);
        Digest(alone).ShouldNotBe(landed, "the control: a replay here lands elsewhere");
        Digest(sought).ShouldBe(landed);
        sought.RecordedFrames.ShouldBe(OpeningFrames + jumped);

        // The ground behind the new landing ends where playing stopped, not where the dropped jump's record did.
        int nearer = (played + gap) / 2;
        sought.Seek(nearer, viewer, Drawn).ShouldBeTrue();
        Digest(sought).ShouldBe(WalkLanding(demo, nearer, viewer).Digest);

        // The dropped jump left nothing behind: past it is ground never drawn.
        sought.Seek(jump + 10, viewer, Drawn).ShouldBeTrue();
        Digest(sought).ShouldBe(WalkLanding(demo, jump + 10, viewer).Digest);
    }

    /// <summary>
    /// D284: a jump that lands on its target runs no frame, so a second jump replaces its landing, and the ground before
    /// it still ends where playing stopped: a seek between that end and the first jump's target lands from the walk.
    /// Each jump asks for a walk frame's own drawn tick, a hair on, which the walk's snapshot there already draws.
    /// </summary>
    [Test]
    public async Task Seek_BehindTwoJumpsWithNoFrameBetween_LandsFromTheWalk()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0);
        await sought.WalkAhead().ConfigureAwait(false);
        Opening(sought, new Random(2));
        int played = sought.Host.PlaybackTick;
        int last = LastTick(demo);
        int first = played + ((last - played) / 2);
        double firstDrawn = WalkDrawn(demo, first);
        sought.AdvanceTo(firstDrawn + 0.00001, jumped: true, Drawn).ShouldBeTrue();
        int frames = sought.RecordedFrames;
        sought.AdvanceTo(WalkDrawn(demo, played + ((last - played) * 3 / 4)) + 0.00001, jumped: true, Drawn).ShouldBeTrue();
        sought.RecordedFrames.ShouldBe(frames, "neither jump ran a frame past its landing");

        int gap = (played + first) / 2;
        sought.Seek(gap, viewer, Drawn).ShouldBeTrue();

        (string landed, int jumped) = WalkLanding(demo, gap, viewer);
        Digest(sought).ShouldBe(landed);
        sought.RecordedFrames.ShouldBe(OpeningFrames + jumped);
    }

    /// <summary>
    /// D284: a jump to a target within a spacing of the host drawn is played to here, even with the walk trailing it;
    /// only one farther away waits. A second apart, half a second ahead (past the quarter second a jump always plays on
    /// the spot) plays, a second and a half waits.
    /// </summary>
    [TestCase(0.5d, true)]
    [TestCase(1.5d, false)]
    public void AdvanceTo_AheadOfTheWalk_PlaysHereOnlyWithinASpacing(double seconds, bool plays)
    {
        byte[] demo = Demo(2);
        using DemoPlayback walked = Playback(demo, snapshotSeconds: 1);
        using DemoPlayback alone = Playback(demo, snapshotSeconds: 1);
        Opening(walked, new Random(2));
        Opening(alone, new Random(2));
        walked.WalkFrame().ShouldBeTrue();
        double target = walked.Host.DrawnTick + (seconds / walked.Host.IntervalPerTick);
        target.ShouldBeLessThan(LastTick(demo), "the target lies inside the demo");
        string before = Digest(walked);

        walked.AdvanceTo(target, jumped: true, Drawn).ShouldBe(plays);
        alone.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();

        Digest(walked).ShouldBe(plays ? Digest(alone) : before);
    }

    /// <summary>
    /// B940: with the spacing widened past the jump by a large copy, a walk snapshot between the host and the target still
    /// lands it, rather than the host replaying the whole second and a half here. The control plays it here.
    /// </summary>
    [Test]
    public async Task AdvanceTo_WithAWalkSnapshotNearerThanTheHost_LandsFromTheWalk()
    {
        byte[] demo = Demo(2);
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: long.MaxValue);
        using DemoPlayback walked = new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            spacing);
        using DemoPlayback alone = Playback(demo, snapshotSeconds: 1000);
        await walked.WalkAhead().ConfigureAwait(false);
        Opening(walked, new Random(2));
        Opening(alone, new Random(2));
        spacing.Copied(long.MaxValue / 100);
        walked.SnapshotSeconds.ShouldBeGreaterThan(10d, "the spacing now spans the jump");
        double target = walked.Host.DrawnTick + (1.5 / walked.Host.IntervalPerTick);
        target.ShouldBeLessThan(LastTick(demo), "the target lies inside the demo");

        walked.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();
        alone.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();

        // Landed from the walk's ground, which is drawn by tick-long frames, so not the control's state (D284).
        Digest(walked).ShouldNotBe(Digest(alone));
        walked.RecordedFrames.ShouldBeLessThan(alone.RecordedFrames);
    }

    /// <summary>
    /// B940: the ground a jump skipped is not a gap a seek replays (D284 lands it from the walk), so the snapshot a landing
    /// leaves does not widen the gap read; the control: the jump spans more than the widest gap before it.
    /// </summary>
    [Test]
    public async Task WidestGap_AfterALandingFromTheWalk_IsTheGapBefore()
    {
        byte[] demo = Demo(2);
        using DemoPlayback playback = Playback(demo, snapshotSeconds: 0.25);
        await playback.WalkAhead().ConfigureAwait(false);
        Opening(playback, new Random(2));
        while (playback.RecordFrame())
        {
            // The recorder copies the opening, so a synced snapshot sits behind the landing.
        }

        playback.SnapshotCost.Taken.ShouldBeGreaterThan(1, "the control: the recorder took snapshots");
        double before = playback.WidestGap();
        double from = playback.Host.DrawnTick;
        double target = playback.WalkSnapshotFrom(WalkDrawn(demo, (playback.Host.PlaybackTick + LastTick(demo)) / 2))!.Value
            + 0.00001;
        ((target - from) * playback.Host.IntervalPerTick).ShouldBeGreaterThan(before, "the control: the jump is wider");
        int frames = playback.RecordedFrames;

        playback.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();
        playback.RecordedFrames.ShouldBe(frames, "the control: the jump landed from the walk, running no frame");
        playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);

        playback.WidestGap().ShouldBe(before);
    }

    /// <summary>
    /// B940 review 25 (Sonnet): the ground drawn between the last snapshot and a jump is replayed by a seek into it, so the
    /// gap behind a landing counts up to that ground's end. The spacing is held wide while the opening and a second more
    /// are played with no snapshot after the first synced one, then a jump lands from the walk; the control: the widest gap before the jump is narrower.
    /// </summary>
    [Test]
    public async Task WidestGap_AfterALandingPastGroundWithNoSnapshot_CountsTheGroundDrawn()
    {
        byte[] demo = Demo(2);
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: long.MaxValue);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            spacing);
        await playback.WalkAhead().ConfigureAwait(false);
        Opening(playback, new Random(2));
        spacing.Replayed(demoSeconds: 1_000_000d, wallSeconds: 1d);
        for (int frame = 0; frame < 60; frame++)
        {
            playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        }

        int drawnTo = playback.Host.PlaybackTick;
        double expected = (drawnTo - playback.SnapshotsHeld[^1].Tick) * playback.Host.IntervalPerTick;
        playback.WidestGap().ShouldBeLessThan(expected, "the control: the ground drawn is wider than any gap before");
        double? ahead = playback.WalkSnapshotFrom(drawnTo + 1);
        ahead.ShouldNotBeNull($"a walk snapshot past {drawnTo}, demo ends {LastTick(demo)}, held {string.Join(",", playback.SnapshotsHeld)}");
        double target = ahead.Value + 0.00001;
        target.ShouldBeLessThan(LastTick(demo), "the target lies inside the demo");

        playback.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();

        playback.WidestGap().ShouldBe(expected, 0.000001d);
    }

    /// <summary>
    /// B940: the widest gap is read from the snapshots held. At a second's spacing a snapshot is due at 66.7 ticks on, so
    /// the first synced tick past it, 67 ticks, leaves 1.005 s: wider than the spacing.
    /// </summary>
    [Test]
    public void WidestGap_TwoRecordedSnapshots_IsTheirGap()
    {
        SnapshotSpacing spacing = SnapshotSpacing.Fixed(1d);
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Demo(2)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            spacing);

        for (int frame = 0; frame < 400 && playback.SnapshotCost.Taken < 2; frame++)
        {
            playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        }

        playback.SnapshotCost.Taken.ShouldBe(2);
        playback.WidestGap().ShouldBe(67 * SceneMath.Tf2TickInterval, 0.000001d);
    }

    /// <summary>
    /// B940: a gap wider than the spacing now, left while the spacing was wide, lets a jump it spans play here, as a seek
    /// across it would replay that far; with the walk trailing it would otherwise wait. The spacing is held wide by a fast
    /// replay through the opening and on, then brought back to the second; the next frame closes the gap.
    /// </summary>
    [Test]
    public void AdvanceTo_AfterAWiderGapWasLeft_PlaysHereWithinIt()
    {
        byte[] demo = Demo(2);
        SnapshotSpacing spacing = new(demoSeconds: 1000d, freeBytes: long.MaxValue);
        using DemoPlayback walked = new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            spacing);
        spacing.Replayed(demoSeconds: 1_000_000d, wallSeconds: 1d);
        Opening(walked, new Random(2));
        for (int frame = 0; frame < 50; frame++)
        {
            walked.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        }

        spacing.Replayed(demoSeconds: 0d, wallSeconds: 1_000_000_000d);
        spacing.Seconds.ShouldBe(SnapshotSpacing.ShortestSeconds, "the control: the spacing now is a second");
        walked.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        double gap = walked.WidestGap();
        gap.ShouldBeGreaterThan(1.1d, "the control: the gap closed is wider than the spacing now");
        walked.WalkFrame().ShouldBeTrue();
        double target = walked.Host.DrawnTick + ((1d + gap) / 2d / walked.Host.IntervalPerTick);
        target.ShouldBeLessThan(LastTick(demo), "the target lies inside the demo");

        walked.AdvanceTo(target, jumped: true, Drawn).ShouldBeTrue();
    }

    /// <summary>
    /// D284: at a spacing shorter than a quarter second, a seek that far ahead still plays here rather than waiting: a
    /// tenth of a second apart, a fifth ahead plays.
    /// </summary>
    [Test]
    public void Seek_AheadOfTheWalkWithinAQuarterSecond_PlaysHere()
    {
        byte[] demo = Demo(2);
        double viewer = SceneMath.Tf2TickInterval;
        using DemoPlayback walked = Playback(demo, snapshotSeconds: 0.1);
        using DemoPlayback alone = Playback(demo, snapshotSeconds: 0.1);
        Opening(walked, new Random(2));
        Opening(alone, new Random(2));
        walked.WalkFrame().ShouldBeTrue();
        int target = walked.Host.PlaybackTick + (int)Math.Ceiling(0.2 / walked.Host.IntervalPerTick);

        walked.Seek(target, viewer, Drawn).ShouldBeTrue();
        alone.Seek(target, viewer, Drawn);

        Digest(walked).ShouldBe(Digest(alone));
    }

    /// <summary>
    /// D284: the walk lands a jump only from a snapshot past the frames recorded. One before their end is not taken,
    /// even with the host far from the target: the playback replays its own frames, then the viewer's.
    /// </summary>
    [Test]
    public async Task Seek_JustPastTheFramesPlayedWithNoWalkSnapshotBetween_ReplaysItsOwn()
    {
        byte[] demo = Demo(2);
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback walked = Playback(demo, snapshotSeconds: 0.25);
        using DemoPlayback alone = Playback(demo, snapshotSeconds: 0.25);
        await walked.WalkAhead().ConfigureAwait(false);
        Opening(walked, new Random(2));
        Opening(alone, new Random(2));
        int target = walked.Host.PlaybackTick + 1;
        walked.Seek(int.MinValue, viewer, Drawn);
        alone.Seek(int.MinValue, viewer, Drawn);

        walked.Seek(target, viewer, Drawn).ShouldBeTrue();
        alone.Seek(target, viewer, Drawn);

        Digest(walked).ShouldBe(Digest(alone));
    }

    /// <summary>
    /// B940: the recorder behind playback starts again from a jump's landing, so its snapshots of the ground played on from
    /// the landing are that playthrough's: a seek back into it lands on what playing there reached.
    /// </summary>
    [Test]
    public async Task Seek_IntoTheGroundPlayedOnFromAWalkLanding_LandsOnWhatPlayingThereReached()
    {
        byte[] demo = Demo(2);
        using DemoPlayback sought = Playback(demo, snapshotSeconds: 0.25);
        await sought.WalkAhead().ConfigureAwait(false);
        _ = sought.RecordBehind();
        Opening(sought, new Random(2));
        sought.Seek((sought.Host.PlaybackTick + LastTick(demo)) / 2, 0.7 * SceneMath.Tf2TickInterval, Drawn).ShouldBeTrue();
        int landed = sought.Host.PlaybackTick;
        List<(int Tick, bool Synced, string Digest)> played = PlayToTheEnd(sought, new Random(7));
        sought.WaitForRecorder();
        int last = played.Where(frame => frame.Synced).Max(frame => frame.Tick);

        foreach (int target in (int[])[(landed + last) / 2, last, landed + 1])
        {
            sought.Seek(target, SceneMath.Tf2TickInterval, Drawn);

            Digest(sought).ShouldBe(Landing(played, target).Digest, $"target {target}");
        }
    }

    /// <summary>
    /// B940: a recorder still behind playback when a jump lands goes on to the landing's frame before starting again from
    /// it, so it takes the snapshots of the ground before the landing that a recorder keeping up took, and a seek back
    /// there lands on what playing there reached. So too when the ground played on from the landing is then dropped by a
    /// seek back into it at another rate, before the recorder ever ran (B940 review 10, Sonnet).
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public async Task RecordFrame_BehindPlaybackWhenAJumpLands_SnapshotsTheGroundBeforeTheLanding(bool droppedAfter)
    {
        byte[] demo = Demo(2);
        using DemoPlayback behind = Playback(demo, snapshotSeconds: 0.25);
        using DemoPlayback kept = Playback(demo, snapshotSeconds: 0.25);
        await behind.WalkAhead().ConfigureAwait(false);
        await kept.WalkAhead().ConfigureAwait(false);
        behind.RecorderHeld = true;
        List<(int Tick, bool Synced, string Digest)> opening = Opening(behind, new Random(2));
        Opening(kept, new Random(2));
        int target = (behind.Host.PlaybackTick + LastTick(demo)) / 2;
        behind.Seek(target, 0.7 * SceneMath.Tf2TickInterval, Drawn).ShouldBeTrue();
        kept.Seek(target, 0.7 * SceneMath.Tf2TickInterval, Drawn).ShouldBeTrue();
        if (droppedAfter)
        {
            foreach (DemoPlayback playback in (DemoPlayback[])[behind, kept])
            {
                int landed = playback.Host.PlaybackTick;
                for (int frame = 0; frame < 8; frame++)
                {
                    playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);
                }

                playback.Seek(landed + 2, SceneMath.Tf2TickInterval, Drawn);
                playback.RunFrame(0.5 * SceneMath.Tf2TickInterval, Drawn);
            }
        }

        behind.SnapshotCost.Taken.ShouldBe(0, "the held recorder took nothing before the landing");
        behind.RecorderHeld = false;

        behind.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        kept.RunFrame(SceneMath.Tf2TickInterval, Drawn);

        behind.SnapshotCost.Taken.ShouldBe(kept.SnapshotCost.Taken);
        behind.SnapshotCost.Taken.ShouldBeGreaterThan(0, "the opening is longer than a spacing");
        int before = opening.Where(frame => frame.Synced).Max(frame => frame.Tick);
        behind.Seek(before, SceneMath.Tf2TickInterval, Drawn);
        Digest(behind).ShouldBe(Landing(opening, before).Digest);
    }

    /// <summary>
    /// B940 review 10 (Fable): a recorder yet to start again after a seek back dropped what it had replayed has replayed
    /// nothing since, so a later drop, past a jump's landing, starts it no later than before: it snapshots the ground up to
    /// the landing as a recorder that kept up did.
    /// </summary>
    [Test]
    public async Task Forget_WhileTheRecorderIsYetToStartAgain_StartsItNoLaterThanBefore()
    {
        byte[] demo = Demo(2);
        using DemoPlayback behind = Playback(demo, snapshotSeconds: 0.25);
        using DemoPlayback kept = Playback(demo, snapshotSeconds: 0.25);
        await behind.WalkAhead().ConfigureAwait(false);
        await kept.WalkAhead().ConfigureAwait(false);
        foreach (DemoPlayback playback in (DemoPlayback[])[behind, kept])
        {
            int start = playback.Host.PlaybackTick;
            Frames(playback, 60);
            playback.RecorderHeld = ReferenceEquals(playback, behind);
            playback.Seek(start + 15, SceneMath.Tf2TickInterval, Drawn);
            playback.RunFrame(0.5 * SceneMath.Tf2TickInterval, Drawn);
            Frames(playback, 30);
            playback.Seek((playback.Host.PlaybackTick + LastTick(demo)) / 2, 0.7 * SceneMath.Tf2TickInterval, Drawn).ShouldBeTrue();
            int landed = playback.Host.PlaybackTick;
            Frames(playback, 30);
            playback.Seek(landed + 10, SceneMath.Tf2TickInterval, Drawn);
            playback.RunFrame(0.5 * SceneMath.Tf2TickInterval, Drawn);
        }

        behind.RecorderHeld = false;
        behind.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        kept.RunFrame(SceneMath.Tf2TickInterval, Drawn);

        behind.SnapshotsHeld.Count.ShouldBe(kept.SnapshotsHeld.Count);
        kept.SnapshotsHeld.Count.ShouldBeGreaterThan(4, "the control: the ground before the landing is several spacings long");

        static void Frames(DemoPlayback playback, int count)
        {
            for (int frame = 0; frame < count; frame++)
            {
                playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);
            }
        }
    }

    /// <summary>
    /// A disposed playback's walk runs no further frame, whether or not it had started, and reads the demo no more.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void WalkFrame_AfterDispose_RunsNone(bool started)
    {
        int reads = 0;
        IEnumerable<DemoCommand> Counted()
        {
            reads++;
            foreach (DemoCommand command in SyntheticDemo.Synced(Demo(2)))
            {
                yield return command;
            }
        }

        DemoPlayback playback = new(
            Counted(),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            snapshotSeconds: 0.25);
        if (started)
        {
            playback.WalkFrame().ShouldBeTrue();
        }

        playback.Dispose();
        int before = reads;

        playback.WalkFrame().ShouldBeFalse();
        reads.ShouldBe(before);
    }

    /// <summary>
    /// B940: the walk's first synced snapshot is measured into the spacing. With one free byte, a 1,000 s demo and any copy
    /// of at least one byte, memory alone asks for 2 × 1,000 × bytes / 0.25: at least 8,000 s.
    /// </summary>
    [Test]
    public void WalkFrame_ASnapshotWithNoMemoryToSpare_WidensTheSpacing()
    {
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Demo(2)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            new SnapshotSpacing(demoSeconds: 1000d, freeBytes: 1L));
        playback.SnapshotSeconds.ShouldBe(SnapshotSpacing.ShortestSeconds);

        playback.WalkFrame().ShouldBeTrue();

        playback.SnapshotSeconds.ShouldBeGreaterThanOrEqualTo(8000d);
    }

    /// <summary>
    /// B940: the recorder's snapshot is measured into the spacing, and its cost carries the spacing the copy left. With one
    /// free byte, a 1,000 s demo and a copy of at least a byte, at least 8,000 s.
    /// </summary>
    [Test]
    public void RunFrame_ARecordedSnapshotWithNoMemoryToSpare_WidensTheSpacing()
    {
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Demo(2)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            new SnapshotSpacing(demoSeconds: 1000d, freeBytes: 1L));

        for (int frame = 0; frame < 200 && playback.SnapshotCost.Taken == 0; frame++)
        {
            playback.RunFrame(SceneMath.Tf2TickInterval, Drawn);
        }

        playback.SnapshotCost.Taken.ShouldBe(1);
        playback.SnapshotCost.Spacing.Seconds.ShouldBeGreaterThanOrEqualTo(8000d);
        playback.SnapshotSeconds.ShouldBe(playback.SnapshotCost.Spacing.Seconds);
    }

    /// <summary>
    /// B940: the recorder's replay of the frames played is timed into the spacing, memory left out (all of it free): the
    /// spacing is a tenth of a second of that rate, or the second.
    /// </summary>
    [Test]
    public void RunFrame_TheRecordersReplay_SetsTheSpeedTerm()
    {
        using DemoPlayback playback = new(
            SyntheticDemo.Synced(Demo(2)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            new SnapshotSpacing(demoSeconds: 1000d, freeBytes: long.MaxValue));

        for (int frame = 0; frame < 200 && !playback.Host.Stopped; frame++)
        {
            playback.RunFrame(0.25, Drawn);
        }

        // The spacing follows the rate read with it, the memory term negligible. How fast this machine replays is not the
        // question, so no floor on the rate: untimed, the rate is 0.
        (double seconds, _, _, double rate) = playback.SpacingInputs;
        rate.ShouldBeGreaterThan(0d);
        seconds.ShouldBe(Math.Max(SnapshotSpacing.ShortestSeconds, SnapshotSpacing.SeekSeconds * rate), 0.000001d);
    }

    /// <summary>D284: a walk that failed has ended, so it never makes a jump wait: the jump replays here, as with no walk.</summary>
    [Test]
    public void Seek_AfterTheWalkFailed_ReplaysHere()
    {
        byte[] demo = Demo(2);
        int owner = Environment.CurrentManagedThreadId;
        using DemoPlayback playback = new(
            OnlyOn(owner, SyntheticDemo.Synced(demo)),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf),
            snapshotSeconds: 0.25);
        Should.Throw<InvalidOperationException>(() => playback.WalkAhead().GetAwaiter().GetResult());
        Opening(playback, new Random(2));

        playback.Seek((playback.Host.PlaybackTick + LastTick(demo)) / 2, SceneMath.Tf2TickInterval, Drawn).ShouldBeTrue();
    }

    /// <summary>Commands that fail when read on any thread but one: the walk's own thread fails at its first read.</summary>
    private static IEnumerable<DemoCommand> OnlyOn(int thread, IEnumerable<DemoCommand> commands)
    {
        foreach (DemoCommand command in commands)
        {
            if (Environment.CurrentManagedThreadId != thread)
            {
                throw new InvalidOperationException("read on another thread");
            }

            yield return command;
        }
    }

    /// <summary>
    /// Where a jump lands from the walk at a spacing of 0: a one-tick playthrough's last frame before the target, then the
    /// viewer's frames, with how many of those it took. A walk stopped after <paramref name="walkFrames"/> lands from its
    /// last frame.
    /// </summary>
    private static (string Digest, int Jumped) WalkLanding(byte[] demo, int target, double viewer, int walkFrames = int.MaxValue)
    {
        using DemoHost walk = Host(demo);
        DemoHost before = walk.Checkpoint();
        for (int frames = 0; frames < walkFrames; frames++)
        {
            walk.Stopped.ShouldBeFalse("the target lies inside the demo");
            walk.RunFrame(walk.IntervalPerTick);
            walk.RenderView(Drawn);
            if (walk.Synced && walk.PlaybackTick >= target)
            {
                break;
            }

            before = walk.Checkpoint();
        }

        using DemoHost landed = DemoHost.FromCheckpoint(before);
        int jumped = 0;
        while (!(landed.Synced && landed.PlaybackTick >= target))
        {
            landed.RunFrame(viewer);
            landed.RenderView(Drawn);
            jumped++;
        }

        return (landed.Digest(), jumped);
    }

    /// <summary>D284: after a jump past the frames played, a seek back into them still lands on what playing drew (D282).</summary>
    [Test]
    public async Task Seek_BackIntoTheFramesPlayedAfterAJumpPastThem_LandsOnWhatPlayingDrew()
    {
        using DemoPlayback playback = Playback(Demo(2), snapshotSeconds: 0.25);
        await playback.WalkAhead().ConfigureAwait(false);
        List<(int Tick, bool Synced, string Digest)> opening = Opening(playback, new Random(2));
        int played = opening[^1].Tick;

        playback.Seek((played + LastTick(Demo(2))) / 2, SceneMath.Tf2TickInterval, Drawn);
        playback.Seek(played - 5, SceneMath.Tf2TickInterval, Drawn);

        Digest(playback).ShouldBe(Landing(opening, played - 5).Digest);
    }

    /// <summary>
    /// D284: a replay that reaches the jump's landing frame by playing, rather than by restoring it, is the latest
    /// playthrough from there (D282), so a later seek past the landing lands on what it drew, not on the jump's. Every
    /// frame here is one length, so no frame differs from the one recorded: only the landing rule can drop the jump's. Not
    /// a whole tick, or the walk's one-tick frames would reach the same state and the two could not be told apart.
    /// </summary>
    [Test]
    public async Task Seek_PastAJumpsLandingAfterPlayingThroughIt_LandsOnTheLatestPlaythrough()
    {
        double viewer = 0.7 * SceneMath.Tf2TickInterval;
        using DemoPlayback playback = Playback(Demo(2), snapshotSeconds: 0.25);
        await playback.WalkAhead().ConfigureAwait(false);
        for (int frame = 0; frame < OpeningFrames; frame++)
        {
            playback.RunFrame(viewer, Drawn);
        }

        int played = playback.Host.PlaybackTick;
        int jump = (played + LastTick(Demo(2))) / 2;
        playback.Seek(jump + 10, viewer, Drawn);
        string jumped = Digest(playback);
        playback.Seek((played + jump) / 2, viewer, Drawn);

        List<(int Tick, bool Synced, string Digest)> again = [];
        while (!playback.Host.Stopped && playback.Host.PlaybackTick < jump + 20)
        {
            playback.RunFrame(viewer, Drawn);
            again.Add((playback.Host.PlaybackTick, playback.Host.Synced, Digest(playback)));
        }

        playback.Seek(jump + 10, viewer, Drawn);

        Landing(again, jump + 10).Digest.ShouldNotBe(jumped, "the control: the jump's landing and the playthrough differ");
        Digest(playback).ShouldBe(Landing(again, jump + 10).Digest);
    }

    /// <summary>The frames <see cref="Opening"/> plays.</summary>
    private const int OpeningFrames = 40;

    /// <summary>Plays the opening frames, recording each as <see cref="PlayToTheEnd"/> does.</summary>
    private static List<(int Tick, bool Synced, string Digest)> Opening(DemoPlayback playback, Random rate)
    {
        List<(int, bool, string)> played = [];
        for (int frame = 0; frame < OpeningFrames; frame++)
        {
            playback.RunFrame(FrameTime(rate), Drawn);
            played.Add((playback.Host.PlaybackTick, playback.Host.Synced, Digest(playback)));
        }

        return played;
    }

    /// <summary>The drawn tick of the walk's first synced frame at or past a playback tick, one tick a frame.</summary>
    private static double WalkDrawn(byte[] demo, int tick)
    {
        using DemoHost walk = Host(demo);
        while (!(walk.Synced && walk.PlaybackTick >= tick))
        {
            walk.Stopped.ShouldBeFalse("the tick lies inside the demo");
            walk.RunFrame(walk.IntervalPerTick);
        }

        return walk.DrawnTick;
    }

    /// <summary>The last synced playback tick of a demo, played one tick a frame.</summary>
    private static int LastTick(byte[] demo)
    {
        using DemoHost host = Host(demo);
        int last = 0;
        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
            last = host.Synced ? host.PlaybackTick : last;
        }

        return last;
    }

    /// <summary>A host over a demo, as <see cref="Playback"/> makes one.</summary>
    private static DemoHost Host(byte[] demo) =>
        new(
            SyntheticDemo.Synced(demo),
            SyntheticDemo.DefaultProtocol,
            new ClientInterp(),
            _ => new ClientEntityList(_ => false, SweptTrack.Facts.FactsOf));

    /// <summary>The viewer's clock, a fractional tick each frame: steps of a third of a tick to two ticks from tick 1.</summary>
    private static List<double> ViewerTicks(Random random, double last)
    {
        List<double> ticks = [];
        for (double tick = 1d; tick < last; tick += 0.3 + (1.9 * random.NextDouble()))
        {
            ticks.Add(tick);
        }

        return ticks;
    }

    /// <summary>
    /// The viewer drives the host by the tick it draws (D283 step 5): each frame draws that tick, fraction and all, and a
    /// tick drawn before is drawn again by replaying the playthrough (D270), to the very state playing there reached.
    /// </summary>
    [Test]
    public void AdvanceTo_TheViewersTicksThenBackToEach_DrawsEachAsPlayingDrewIt()
    {
        int compared = 0;
        for (int seed = 0; seed < 4; seed++)
        {
            using DemoPlayback playback = Playback(Demo(seed), snapshotSeconds: 0.25);
            List<(double Tick, double Drawn, string Digest)> drawn = [];
            foreach (double tick in ViewerTicks(new Random(seed), 150d))
            {
                playback.AdvanceTo(tick, jumped: false, Drawn);
                if (playback.Host.Stopped)
                {
                    break;
                }

                playback.Host.DrawnTick.ShouldBe(tick, 0.000001, $"seed {seed}");
                drawn.Add((tick, playback.Host.DrawnTick, Digest(playback)));
            }

            Random pick = new(seed + 100);
            foreach (int index in Enumerable.Range(0, 8).Select(_ => pick.Next(drawn.Count)).OrderDescending())
            {
                (double tick, double at, string digest) = drawn[index];
                playback.AdvanceTo(tick, jumped: true, Drawn);

                (playback.Host.DrawnTick, Digest(playback)).ShouldBe((at, digest), $"seed {seed}, tick {tick}");
                compared++;
            }
        }

        compared.ShouldBe(32);
    }
}
