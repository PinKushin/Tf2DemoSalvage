using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 session 5m, the clock a seek leaves: after a skip, the client's clock is the one its read loops left, run on by
/// the drift rule, not the clock playing through would have.
/// </summary>
/// <remarks>
/// Engine read (engine.dll x64 PE stamp `0x6AC41507`, as B880 recorded the disassembly): `CL_ReadPackets`
/// (`0x18008e4f0`) advances the client tick once per host frame, unless `cl.IsPaused()`, before the frame's packets;
/// each packet's `net_Tick` runs `CClockDriftMgr::SetServerTick` (`0x180165fa0`), which slams the client tick to the
/// packet's only past the drift limit (10 ticks at 66.67 Hz); `GetTime` (`0x1800a4320`) is that tick plus the remainder.
/// A skip's frame reads 99 commands (`SkipToTick`, `0x180074e10`; `CDemoPlayer::ReadPacket`, `0x1800741e0`), so the
/// frame that reaches the target ends at its loop's last slam, and every frame after it advances one tick from there —
/// a lag set by the seek, which only a later slam moves. Nothing in the engine resets it to where playing through
/// would have left it.
/// The fixture: a prop stating every tick 100 to 400 (<see cref="SyntheticAnimatingProp.SlammedDemo"/>), two counted
/// commands before the first packet, so a reload's loops end at 196, 295 and 394 (`ClientClockGridConformanceTests`).
/// </remarks>
public sealed class ClientClockSeekConformanceTests
{
    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

    /// <summary>
    /// **A reload's landing ends at its loop's last slam, and the clock runs on from there** (hand-computed, limit 10).
    /// The server tick is the demo tick: loop 1 ends at 188 (`SkipCurTickAfter`), loop 2 starts at 189 and reads 197 to
    /// 250 — 200 slams, then every 11 to 244, and 250 is 6 past it. So the landing at 250 draws curtime 244, and with
    /// every later packet 6 ahead, within the limit, the clock stays 6 behind: 254 at 260, 394 at 400. Playing through
    /// slams once, at 100: curtime is the demo tick. **A slam both clocks take joins them** (<paramref name="jump"/>): the
    /// server 40 ahead from 300 is 34 past the seek's clock and 40 past the playthrough's, so both slam to it: 360 at 320.
    /// </summary>
    [TestCase(false, 250, 244d)]
    [TestCase(false, 260, 254d)]
    [TestCase(false, 400, 394d)]
    [TestCase(true, 299, 293d)]
    [TestCase(true, 320, 360d)]
    public void CurTickAt_AReloadLandingInsideAReadLoop_RunsOnFromItsLastSlam(bool jump, int tick, double curtime)
    {
        DemoTimeline timeline = Build(server => jump && server >= 300 ? server + 40 : server);

        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);

        seek.CurTickAt(tick).ShouldBe(curtime);
        timeline.Clock.CurTickAt(tick).ShouldBe(jump && tick >= 300 ? tick + 40d : tick, "the control: playing through");
    }

    /// <summary>
    /// **A seek's clock can run AHEAD of the playthrough's, and then the frame after the landing must not step back.** The
    /// server 9 ahead from 105, within the limit, so playing through never slams again: curtime is the demo tick, 9 behind
    /// every packet. A reload's loops slam to them: loop 1 slams 100, 114 (at 105), then every 11 to 202; loop 2 starts at
    /// 203 and slams every 11 to 258 (at 249), and 250's 259 is 1 past it. So the landing at 250 draws 258, the frame after
    /// 259 — where the playthrough's 251 would step back 7 and be read as a backwards seek.
    /// </summary>
    [Test]
    public void CurTickAt_AReloadWhoseLoopsSlamAhead_IsAheadOfThePlaythroughAndRunsOnFromTheLanding()
    {
        DemoTimeline timeline = Build(server => server >= 105 ? server + 9 : server);
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);

        (seek.CurTickAt(250), seek.CurTickAt(251), seek.CurTickAt(300)).ShouldBe((258d, 259d, 308d));
        (timeline.Clock.CurTickAt(250), timeline.Clock.CurTickAt(251)).ShouldBe((250d, 251d), "the control: playing through");
        timeline.ClockAfter(seek, 250, 251, skipping: false).ShouldBeSameAs(seek, "a frame played on keeps the clock");
        timeline.ClockAfter(seek, 250, 251, skipping: true).ShouldBeSameAs(
            seek, "a skip frame of one tick is a played frame: the same clock, so a kept sample stays (a rewind's pre-roll)");
    }

    /// <summary>
    /// **A forward skip does not reload: its frames run on from the clock playback had** (`SkipToTick` reloads only for a
    /// target behind, B876 session 5c Part A). From 200 (curtime 200, server = demo), each frame advances one and reads its
    /// 99 commands. To 299 in one frame: 201, then slams every 11 to 289; 299 is 10 past, within the limit. To 400 the skip
    /// renders 299 (289), 398 (290, then every 11 to 389) and lands at 400 (390; 399 and 400 are within 10).
    /// </summary>
    [TestCase(299, 289d)]
    [TestCase(400, 390d)]
    public void CurTickAt_AForwardSkipFromPlayback_RunsEachReadLoopFromThePlayedClock(int target, double curtime)
    {
        DemoTimeline timeline = Build(server => server);

        ClientClock skipped = timeline.ClockAfter(timeline.Clock, 200, target, skipping: true);

        skipped.CurTickAt(target).ShouldBe(curtime);
        // A moment before the landing is the skip frame that drew it (B876 review 6, R10): 250 is the first loop's, curtime
        // 289 whether that loop is the landing (299) or not (400); 200, the skip's origin, was played.
        skipped.CurTickAt(250).ShouldBe(289d);
        skipped.CurTickAt(200).ShouldBe(200d);
        timeline.Clock.CurTickAt(target).ShouldBe(target, "the control: playing through");
    }

    /// <summary>
    /// A reload to a moment whose landing clock is the playthrough's runs the playthrough's time. **Not one instance any
    /// more** (B876 review 6, R10): its landing frame read the header's commands and 100's together, where playing through
    /// drew them as two frames, and which frame resets exist is the frames' — so the clock carries its skip.
    /// </summary>
    [Test]
    public void ClockAfter_AReloadThatLandsOnThePlaythroughsClock_RunsThePlaythroughsTimeOnItsOwnFrames()
    {
        DemoTimeline timeline = Build(server => server);

        // Loop 1's last slam is 188, at its last packet 196 it is 8 behind; at 100 the first net_Tick slams to 100 itself.
        ClientClock reloaded = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 100, skipping: true);

        Enumerable.Range(100, 301).Select(tick => reloaded.CurTickAt(tick))
            .ShouldBe(Enumerable.Range(100, 301).Select(tick => timeline.Clock.CurTickAt(tick)));
        reloaded.Skips.ShouldHaveSingleItem();
    }

    /// <summary>
    /// **The interpolation target is on the frame's clock** (`tick − delay − lag`, B880 review 10): a pose parameter stating
    /// (tick − 100) / 300 every tick to 240, then holding, drawn at 251 under the 8-tick delay (`(int)(0.5 + 0.1 / 0.015) +
    /// 1`, <see cref="ScenePropTrack.DelayTicksFor"/>). Playing through, the lag is 0: target 243, past the last change, so
    /// settled at 140 / 300. On the reload's clock to 250 (6 behind, the first test), target 237: 137 / 300. The settled
    /// track is not re-sampled by a kept sample, so the seek's clock must rebuild it, and the playthrough's after it again.
    /// </summary>
    [Test]
    public void PropsAt_UnderAReloadsClock_InterpolatesAtThatClocksTarget()
    {
        DemoTimeline timeline = Build(server => server, pose: tick => (Math.Min(tick, 240) - 100) / 300f);
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];

        timeline.PropsAt(251, props);
        float played = props.ShouldHaveSingleItem().Pose.PoseParameters[0];
        timeline.PropsAt(251, props, clock: seek);
        float sought = props.ShouldHaveSingleItem().Pose.PoseParameters[0];
        timeline.PropsAt(251, props);

        played.ShouldBe(140 / 300f, 1e-5f, "the control: the playthrough's clock");
        sought.ShouldBe(137 / 300f, 1e-5f);
        props.ShouldHaveSingleItem().Pose.PoseParameters[0].ShouldBe(140 / 300f, 1e-5f, "the kept sample is rebuilt for the playthrough again");
    }

    /// <summary>
    /// **A kept sample is rebuilt when the frame's clock changes** (B876 session 5m): stepped from 251 on the playthrough to
    /// 252 on the reload's clock, the settled track has no wake at 252, so only the clock's change re-derives it; it must
    /// draw what a fresh timeline draws at 252 on that clock (138 / 300, target 238).
    /// </summary>
    [Test]
    public void PropsAt_SteppedOntoASeeksClock_MatchesAFreshSampleOnIt()
    {
        static DemoTimeline Scene() => Build(server => server, pose: tick => (Math.Min(tick, 240) - 100) / 300f);

        DemoTimeline fresh = Scene();
        ClientClock seek = fresh.ClockAfter(fresh.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];
        fresh.PropsAt(252, props, clock: seek);
        float cold = props.ShouldHaveSingleItem().Pose.PoseParameters[0];

        DemoTimeline stepped = Scene();
        props.Clear();
        stepped.PropsAt(251, props);
        props.Clear();
        stepped.PropsAt(252, props, clock: stepped.ClockAfter(stepped.Clock, double.NegativeInfinity, 250, skipping: true));

        cold.ShouldBe(138 / 300f, 1e-5f, "the control: the seek's clock draws the delayed target");
        props.ShouldHaveSingleItem().Pose.PoseParameters[0].ShouldBe(cold);
    }

    /// <summary>
    /// **A forward skip's read loop draws at its own curtime, not the landing's lag carried back** (B876 review 6, R10):
    /// from 200 to 400 with the server jumping 40 ahead at 320, inside the second loop. The first loop (201 to 299) slams
    /// to 289 as it would landing at 299 alone — the oracle: a skip from 200 to 299 is that one frame. The second loop and
    /// the landing take the jump, so the landing's lag is not the first loop's; carried back, 250 drew another curtime.
    /// </summary>
    [Test]
    public void CurTickAt_AForwardSkipWhoseLaterLoopSlams_DrawsEachLoopAtItsOwnCurtime()
    {
        DemoTimeline timeline = Build(server => server >= 320 ? server + 40 : server);

        ClientClock skipped = timeline.ClockAfter(timeline.Clock, 200, 400, skipping: true);
        double firstLoop = timeline.ClockAfter(timeline.Clock, 200, 299, skipping: true).CurTickAt(299);
        int landingLag = 400 - (int)skipped.CurTickAt(400);

        (250 - landingLag).ShouldNotBe((int)firstLoop, "the control: the landing's lag carried back is another curtime");
        skipped.CurTickAt(250).ShouldBe(firstLoop);
        skipped.LagAt(250).ShouldBe(250 - (int)firstLoop);
        skipped.HighestCurTickBetween(200, 300).ShouldBe(Math.Max(firstLoop, skipped.CurTickAt(300)));
    }

    /// <summary>
    /// **The highest curtime a forward skip drew counts its read loops** (R10; `m_flAnimTime` never set back, B880 review 14):
    /// the server 200 ahead from 250 to 299, inside the first loop of a skip from 200 to 400, then back. That loop ends far
    /// ahead (the oracle: a skip from 200 to 299 alone), and the landing slams back below it; the highest from 200 is the
    /// loop's. The control: the landing is below it.
    /// </summary>
    [Test]
    public void HighestCurTickBetween_AForwardSkipsLoopAboveItsLanding_IsTheLoops()
    {
        DemoTimeline timeline = Build(server => server is >= 250 and < 300 ? server + 200 : server);

        ClientClock skipped = timeline.ClockAfter(timeline.Clock, 200, 400, skipping: true);
        double firstLoop = timeline.ClockAfter(timeline.Clock, 200, 299, skipping: true).CurTickAt(299);

        skipped.CurTickAt(400).ShouldBeLessThan(firstLoop, "the control: the landing slams back below the loop");
        skipped.HighestCurTickBetween(200, 400).ShouldBe(firstLoop);
    }

    private static readonly ModelResetConformanceTests.FixedFacts Facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
    {
        [Models[1]] = new([false], StaticProp: false, SequenceLoops: null),
    });

    private static DemoTimeline Build(Func<int, int> serverTick, Func<int, float>? pose = null)
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];

        return DemoTimeline.Build(
            SyntheticAnimatingProp.SlammedDemo(
                serverTick,
                Models,
                [.. ticks.Select(_ => (bool?)null)],
                [.. ticks.Select(_ => (float?)null)],
                [.. ticks.Select(_ => (bool?)null)],
                [.. ticks.Select(_ => (int?)null)],
                [.. ticks.Select(tick => (tick, 1, pose is null ? Array.Empty<float>() : [pose(tick)], (float?)null, (int?)null))]),
            models: Facts);
    }
}
