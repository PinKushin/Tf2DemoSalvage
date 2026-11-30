using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// A real match's client-side-animated props draw the same cycle and clock stepped tick by tick as a cold seek does (B876
/// review 4, item 6).
/// </summary>
/// <remarks>
/// **The output-level assertion for the client-side cycle** (CLAUDE.md, Fable): `FrameAdvance` runs every frame for every
/// entity on the client-side animation list (<c>c_baseanimating.cpp:5134-5146</c>), so what a frame draws depends on the
/// demo time only, never on which frames were sampled before it (B438). Review 4's item 1 broke exactly that — a settled
/// prop stepped forward kept its last wake's clock — with every synthetic test but the one written for it green.
/// `z1800`, a real match: sentries, dispensers and teleporters animate client-side.
/// </remarks>
public sealed class ClientSideCycleCorpusTests
{
    private const int Window = 3000;

    private const int Every = 250;

    /// <summary>
    /// One timeline sampled every tick of the window, a fresh one only at every 250th: each client-side-animated prop at
    /// those ticks hands the same seed, clock and moment, bit for bit. The control: such props are drawn at all, and some
    /// has played a nonzero clock, so the comparison reads the client's own cycle rather than two empty answers.
    /// </summary>
    [Test]
    public void PropsAt_ClientSideAnimatedPropsSteppedThroughARealMatch_DrawAsAColdSeekDoes()
    {
        byte[] bytes = File.ReadAllBytes(Corpus.Demo("z1800"));
        DemoTimeline stepped = DemoTimeline.Build(bytes);
        DemoTimeline cold = DemoTimeline.Build(bytes);
        List<SceneProp> steppedProps = [];
        List<SceneProp> coldProps = [];
        int compared = 0;
        int played = 0;

        for (int tick = stepped.FirstTick; tick < stepped.FirstTick + Window; tick++)
        {
            stepped.PropsAt(tick, steppedProps);

            if ((tick - stepped.FirstTick) % Every != Every - 1)
            {
                continue;
            }

            cold.PropsAt(tick, coldProps);
            Dictionary<int, ScenePose> coldByEntity = coldProps.ToDictionary(prop => prop.EntityIndex, prop => prop.Pose);

            foreach (SceneProp prop in steppedProps.Where(prop => prop.Pose.PlayedSeconds is not null))
            {
                coldByEntity.ShouldContainKey(prop.EntityIndex);
                ScenePose coldPose = coldByEntity[prop.EntityIndex];
                (prop.Pose.Cycle, prop.Pose.PlayedSeconds, prop.Pose.PlayedAtSeconds).ShouldBe(
                    (coldPose.Cycle, coldPose.PlayedSeconds, coldPose.PlayedAtSeconds),
                    $"entity {prop.EntityIndex} at {tick}");

                // The clock the frame plays, as the scene extends it: on the skip grid (B876) the track measures from the
                // grid frame its creation stamped at, so `PlayedSeconds` alone is 0 until a later change.
                // On curtime, as the scene extends it (item 5(e)).
                double now = stepped.Clock.HighestCurTickBetween(prop.Pose.AnimationJoinTick, tick) * (double)stepped.IntervalPerTick;
                double clock = prop.Pose.PlayedSeconds!.Value +
                    (System.Math.Max(0d, now - prop.Pose.PlayedAtSeconds) * prop.Pose.PlaybackRate);

                compared++;
                played += clock > 0d ? 1 : 0;
            }
        }

        TestContext.Out.WriteLine($"B876 z1800: {compared} client-side props compared, {played} with a played clock");

        compared.ShouldBeGreaterThan(0, "the control: the window draws client-side-animated props");
        played.ShouldBeGreaterThan(0, "the control: some has played its clock");
    }

    /// <summary>
    /// **A cold seek into a real match plays each client-side prop's clock over the skip grid's frames** (B876, the grid
    /// step): a backwards `demo_gototick` renders a frame after every 99 `Packet`/`Signon` commands from the file's start
    /// (`CDemoPlayer::ReadPacket`, engine.dll `0x1800741e0`), and each runs `FrameAdvance` once (`c_baseanimating.cpp:5476-5546`):
    /// the first frame after a creation stamps, each later one adds its interval at the rate it reads. Every prop drawn at
    /// the window's end whose clock its creation started is compared with that walk, run here over z1800's own grid. Only
    /// the real file holds the grid's real spacing — its signon, its packets per tick — which no synthetic fixture copies.
    /// The control: such props are drawn, and some has played a clock.
    /// </summary>
    [Test]
    public void PropsAt_AColdSeekIntoARealMatch_PlaysEachCreatedClientSidePropOverTheGrid()
    {
        DemoTimeline timeline = DemoTimeline.Build(File.ReadAllBytes(Corpus.Demo("z1800")));
        double interval = timeline.IntervalPerTick;
        int target = timeline.FirstTick + Window;
        List<(int Tick, int? Reads)> frames = [];

        for (int read = 0; timeline.LocalVision.LoopEndAfter(read) is { } through && through < target; read += LocalVisionHistory.SkipBatchCommands)
        {
            frames.Add((through, read + LocalVisionHistory.SkipBatchCommands));
        }

        frames.Add((target, null));

        List<SceneProp> props = [];
        timeline.PropsAt(target, props);
        int compared = 0;
        int played = 0;

        foreach (SceneProp prop in props.Where(prop => prop.Pose is { PlayedSeconds: not null, ClockStart: ClientClockStart.Creation }))
        {
            ScenePropTrack track = timeline.Props
                .Where(candidate => candidate.EntityIndex == prop.EntityIndex && candidate.FirstTick <= target)
                .MaxBy(candidate => candidate.FirstTick)!;
            double? stamp = null;
            double walked = 0d;

            foreach ((int frame, int? reads) in frames.Where(frame => frame.Tick >= track.FirstTick))
            {
                if (track.StatedAt(frame) is not { } stated)
                {
                    continue;
                }

                // The frame's stamp is curtime (B876 item 5(e)): a skip frame's, the drift test over its read loop (session
                // 5m); the target's, the played clock's highest since the join (B880 review 15 item 4). One at or below the
                // stamp does not restamp (below): the running maximum.
                double curtime = (reads is { } read
                    ? timeline.Clock.SkipCurTickAfter(read)!.Value
                    : timeline.Clock.HighestCurTickBetween(prop.Pose.AnimationJoinTick, frame)) * interval;

                if (stamp is not { } animationTime)
                {
                    stamp = curtime;
                    continue;
                }

                if (curtime - animationTime > 0.001d)
                {
                    walked += (curtime - animationTime) * stated.PlaybackRate;
                    stamp = curtime;
                }
            }

            ScenePose pose = prop.Pose;
            double now = timeline.Clock.HighestCurTickBetween(pose.AnimationJoinTick, target) * interval;
            double cold = pose.PlayedSeconds!.Value + (System.Math.Max(0d, now - pose.PlayedAtSeconds) * pose.PlaybackRate);
            cold.ShouldBe(walked, 1e-6, $"entity {prop.EntityIndex}, created at {track.FirstTick}");

            compared++;
            played += walked > 0d ? 1 : 0;
        }

        TestContext.Out.WriteLine($"B876 z1800 grid: {frames.Count} frames to {target}, {compared} created client-side props compared, {played} played");

        compared.ShouldBeGreaterThan(0, "the control: the seek draws client-side props its creation clocked");
        played.ShouldBeGreaterThan(0, "the control: some has played its clock");
    }
}
