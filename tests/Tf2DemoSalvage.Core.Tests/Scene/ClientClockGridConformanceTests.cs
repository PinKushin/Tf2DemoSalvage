using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876, the skip grid step: a client-side cycle after a cold seek is the per-frame rule run over the frames TF2's
/// backwards `demo_gototick` renders.
/// </summary>
/// <remarks>
/// Engine read (B876 session 5c Part A, 5d; engine.dll PE stamp `0x6ac41507`): a backwards `demo_gototick` reloads and
/// skips from the file's first command (`SkipToTick`, `0x180074e10`); while skipping, `CDemoPlayer::ReadPacket`
/// (`0x1800741e0`) answers NULL at its 100th call, so each host frame renders after 99 `Packet`/`Signon` commands
/// (<see cref="LocalVisionHistory.LoopEndAfter"/>), and the frame that reaches the target renders it. Each of those frames runs
/// `C_BaseAnimating::FrameAdvance` once for a client-side-animated entity (`c_baseanimating.cpp:5134-5146`):
/// `cycle += (curtime − m_flAnimTime) × GetSequenceCycleRate( GetSequence() ) × m_flPlaybackRate` at the frame's own sequence
/// and rate, nothing at or below 0.001 s, then `m_flAnimTime = curtime` (`:5476-5546`). `m_flAnimTime` is never sent for
/// such an entity (`baseentity.cpp:148-157`), so its first frame advances nothing and stamps (`:5487-5490`); a frame reset
/// is `SetCycle( 0 )` alone (`c_baseanimating.h:348`), so the next frame integrates from the frame before it.
/// The reference here is that loop, run over the grid; the code under test is the track's cold clock.
/// </remarks>
public sealed class ClientClockGridConformanceTests
{
    /// <summary>The interval the synthetic demo states, a float widened: every clock stamp is on this axis.</summary>
    private const double DemoInterval = (double)0.015f;

    private const string Locker = "models/props_gameplay/resupply_locker.mdl";

    private static readonly string[] Models = ["", Locker];

    /// <summary>Sequences 0, 1 and 2 play at 1, 2 and 4 cycles a second; nothing else is known of the model.</summary>
    private static readonly ModelResetConformanceTests.FixedFacts Facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
    {
        [Locker] = new([], StaticProp: false, SequenceLoops: null)
        {
            SequenceCycleRate = (sequence, _) => sequence switch { 0 => 1f, 1 => 2f, _ => 4f },
        },
    });

    /// <summary>
    /// **Rate changes take the whole interval of the first frame that reads them** (items 5(f), 4 of session 5d): created at
    /// 100 at rate 1, 2 from 220, 0.5 from 320, an update every tick to 400. The grid's frames are 196, 295 and 394: two
    /// counted commands precede the first packet (arithmetic from the grid this asserts), so 97 packets close the first loop
    /// and 99 each later one.
    /// At 350: 196 stamps; 295 reads rate 2 over 99 ticks, 198; 350 reads 0.5 over 55, 27.5 — 225.5 ticks of clock. The
    /// closed form, which integrates each rate from its own update and starts at the creation tick, says 120 + 200 + 15 = 335.
    /// **Each skip frame's curtime is its read loop's last slam** (session 5m, `ClientClock.NoteRead`): the first net_Tick
    /// (100) slams, then every 11 server ticks — 188 at 196; the next loop starts at 189 and slams at 200, … 288 at 295; 388
    /// at 394. So at 350: 196 stamps 188, 295 reads rate 2 over 100 ticks, 200; 350 (played, curtime 350) reads 0.5 over 62,
    /// 31: 231, where a frame's tick taken as its curtime gave 225.5. At 300: 200 + 2 × 12 = 224 (208); at 400: 200 + 0.5 ×
    /// 100 + 0.5 × 12 = 256 (250.5).
    /// </summary>
    [TestCase(300, 224d)]
    [TestCase(350, 231d)]
    [TestCase(400, 256d)]
    public void At_AColdSeekAcrossRateChanges_IsTheSteppedWalkOnTheGrid(int target, double ticks)
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(rate: tick => tick switch { >= 320 => 0.5f, >= 220 => 2f, _ => 1f }), models: Facts);

        Frames(timeline, 400).ShouldBe([196, 295, 394, 400], "the instrument: the grid this fixture's numbers are written on");
        (timeline.Clock.SkipCurTickAfter(99), timeline.Clock.SkipCurTickAfter(198), timeline.Clock.SkipCurTickAfter(297))
            .ShouldBe((188d, 288d, 388d), "the instrument: each skip frame's curtime");
        double walked = Walk(timeline, target, resetAt: null);

        walked.ShouldBe(ticks * DemoInterval, 1e-9, "the reference: the per-frame rule over the grid");
        Cold(timeline, target).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A frame reset integrates from the frame before it** (session 5d, frame reset): created at 100, the reset bit toggled
    /// at 250. 295 zeroes the cycle and advances from 196, 100 ticks on the skip frames' curtimes (188 to 288, the first
    /// test's); 350 adds 62: 162. The closed form starts at 250: 100.
    /// </summary>
    [Test]
    public void At_AColdSeekAfterAFrameReset_IntegratesFromTheGridFrameBeforeIt()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(reset: tick => tick >= 250), models: Facts);

        double walked = Walk(timeline, 350, resetAt: 250);

        walked.ShouldBe(162 * DemoInterval, 1e-9);
        Cold(timeline, 350).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A sequence change applies to the whole interval of the first frame that reads it, at that sequence's cycle rate**
    /// (item 5(d), `ModelFacts.SequenceCycleRate`): created at 100 on sequence 0 (1 cycle a second), 1 from 220 (2), 2 from
    /// 320 (4). On the skip frames' curtimes (the first test's), 295 reads sequence 1 over 100 ticks, 200 cycle-ticks; 350
    /// reads sequence 2 over 62, 248: 448. The closed form multiplied the whole clock by the current sequence's rate: 250 × 4
    /// = 1000.
    /// </summary>
    [Test]
    public void At_AColdSeekAcrossSequenceChanges_AdvancesEachIntervalAtItsFramesSequence()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(sequence: tick => tick switch { >= 320 => 2, >= 220 => 1, _ => 0 }), models: Facts);

        double walked = Walk(timeline, 350, resetAt: null);

        walked.ShouldBe(448 * DemoInterval, 1e-9);
        Cold(timeline, 350).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A prop created in the loop that reaches the target has played nothing** (session 5d, creation): with four packets
    /// the skip reads them all in one loop, so the frame drawing 350 is the prop's first, which stamps only. The closed form
    /// played 250 ticks.
    /// </summary>
    [Test]
    public void At_AColdSeekLandingInTheCreatingLoop_HasPlayedNothing()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.ServerFaithfulDemo(
                Models, [true, true, true], [1f, 1f, 1f], [false, false, false], [0, 0, 0],
                (100, 1, [], null, null), (200, 1, [], null, null), (300, 1, [], null, null)),
            models: Facts);

        Walk(timeline, 350, resetAt: null).ShouldBe(0d);
        Cold(timeline, 350).ShouldBe(0d);
    }

    /// <summary>
    /// **A frame draws only the changes it has read** (the grid step): server-animated at 100, where padding ends the first
    /// read loop, flipped at 110 at rate 1, rate 3 at 112 — inside the same loop, so on the grid it counts from 100, before
    /// the flip. A cold seek to 111 lands on a frame that read the flip and not the rate: its one `FrameAdvance` spans back
    /// to the server's last `m_flAnimTime`, 100 (item 5(a)), at rate 1 — 11 ticks. Taking the later update's change as
    /// read gave 31. The control states rate 1 at 112: 11 either way.
    /// </summary>
    [TestCase(3f)]
    [TestCase(1f)]
    public void At_AColdSeekBeforeALaterChangeOnTheSameGridFrame_UsesOnlyWhatItRead(float later)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.PaddedServerFaithfulDemo(
            AnimationReview4ConformanceTests.CreationClosesTheFirstLoop,
            Models,
            [false, true, true],
            [1f, 1f, later],
            (100, 1, [], 0.3f, null),
            (110, 1, [], 0.3f, null),
            (112, 1, [], 0.3f, null)));

        ScenePose pose = timeline.Props.ShouldHaveSingleItem().At(111)!.Value;

        pose.ClockStart.ShouldBe(ClientClockStart.Flip);
        AnimationReview4ConformanceTests.PlayedBy(pose, 111 * DemoInterval).ShouldBe(11 * DemoInterval, 1e-9);
    }

    /// <summary>
    /// **Every stamp is on curtime** (item 5(e), after B880): `FrameAdvance` measures `curtime − m_flAnimTime`
    /// (`c_baseanimating.cpp:5480-5481`), so a slam that moves the client's clock moves each grid frame's interval with it.
    /// The rates of the first test, the server jumping 30 ticks ahead at <paramref name="slamAt"/> (past the drift limit of
    /// 10, so the clock follows): each frame's curtime is its tick plus 30 from the slam on. At 150, before the creating
    /// loop's frame, 196 stamps at 226, 295 reads rate 2 over 99 ticks, 350 (curtime 380) reads 0.5 over 55: 225.5 — the
    /// unslammed number, the clock shifted whole; on demo ticks the creation stamps at 196 and the last change at 295,
    /// 198 + 0.5 × (380 − 295) = 240.5. At 250, between two frames: 295's interval is 129, 258 + 27.5 = 285.5, where demo
    /// ticks give 240.5 again. **Each skip frame on its read loop's last slam** (session 5m): at 150, loop 1 slams 100, 111,
    /// 122, 133, 144, then 180 (tick 150), … 224; loop 2 starts at 225 and slams 236 … 324. 295 reads rate 2 over 100, 200;
    /// 350 (380) 0.5 over 56, 28: 228. At 250, loop 1 is the unslammed 188; loop 2 slams 200 … 244, 280 (tick 250), … 324:
    /// 272 + 28 = 300.
    /// </summary>
    [TestCase(150, 228d)]
    [TestCase(250, 300d)]
    public void At_AColdSeekAcrossASlam_RunsEachGridFrameOnCurtime(int slamAt, double ticks)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            Demo(rate: tick => tick switch { >= 320 => 0.5f, >= 220 => 2f, _ => 1f }, serverTick: tick => tick >= slamAt ? tick + 30 : tick),
            models: Facts);

        timeline.Clock.CurTickAt(350).ShouldBe(380d, "the instrument: the slam moved curtime");
        double walked = Walk(timeline, 350, resetAt: null);

        walked.ShouldBe(ticks * DemoInterval, 1e-9, "the reference: the per-frame rule over the grid, on curtime");
        Cold(timeline, 350).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **What a seek replays the per-frame animation latch over** (session 5m, (b)): each frame a backwards skip to 400
    /// renders before it, at its skip curtime (188, 288, 388, the first test's), with the wire pose its read loop left —
    /// pose parameter 0.2 until 220, 0.8 from 220 (read by 295), 0.5 from 300 (read by 394).
    /// </summary>
    [Test]
    public void SkipLatchFrames_ASeekAcrossTwoWireChanges_IsEachSkipFrameAtItsCurtimeWithTheWiresPose()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(pose: tick => tick switch { >= 300 => 0.5f, >= 220 => 0.8f, _ => 0.2f }), models: Facts);

        int entity = timeline.Props.ShouldHaveSingleItem().EntityIndex;
        IReadOnlyList<SkipLatchFrame> frames = timeline.SkipLatchFrames(entity, 400);

        frames.Select(frame => (frame.Seconds, frame.Stated.PoseParameters[0])).ShouldBe(
            [(188 * DemoInterval, 0.2f), (288 * DemoInterval, 0.8f), (388 * DemoInterval, 0.5f)]);
        timeline.SkipLatchFrames(entity, 250).Count.ShouldBe(1, "the control: a seek to 250 renders only 196 before it");
    }

    /// <summary>
    /// **Each skip frame names the model it held** (session 5m, item 4; `ValidateModelIndex` re-applies `m_nModelIndex` every
    /// update, `c_baseentity.cpp:2531`): the prop is <see cref="Other"/> through 250 and the locker after, so a seek to 400
    /// replays 196 under <see cref="Other"/> and 295 and 394 under the seek moment's own model, named null.
    /// </summary>
    [Test]
    public void SkipLatchFrames_ASeekAcrossAModelChange_NamesEachFramesEarlierModel()
    {
        DemoTimeline timeline = DemoTimeline.Build(Demo(pose: _ => 0.2f, model: tick => tick <= 250 ? 2 : 1), models: Facts);

        int entity = timeline.Props.ShouldHaveSingleItem().EntityIndex;
        timeline.Props[0].FactsAt(400).ModelPath.ShouldBe(Locker, "the instrument: the model at the seek");

        timeline.SkipLatchFrames(entity, 400).Select(frame => frame.ModelPath).ShouldBe([Other, null, null]);
    }

    /// <summary>
    /// **A skip frame whose curtime stepped back stamps nothing** (session 5m; `FrameAdvance` returns on `curtime −
    /// m_flAnimTime &lt;= 0.001` without restamping, `c_baseanimating.cpp:5480-5485`): the server 120 ticks behind from
    /// 300. Loop 3 starts at 289; 296-299 are within 10, 300 (server 180) slams back, then every 11 to 268 — below 295's
    /// 288. A frame reset at 396 is read by the target, 400, whose played curtime is the peak before the back-step, 300: the
    /// cycle restarts and advances from `m_flAnimTime`, still 288, 12 ticks. Stamped from 394's own 268 it advances 32.
    /// </summary>
    [Test]
    public void At_AColdSeekPastASkipFrameThatSteppedBack_IntegratesFromTheHighestStampSinceTheJoin()
    {
        DemoTimeline timeline = DemoTimeline.Build(
            Demo(reset: tick => tick >= 396, serverTick: tick => tick >= 300 ? tick - 120 : tick), models: Facts);

        timeline.Clock.SkipCurTickAfter(297).ShouldBe(268d, "the instrument: the skip frame at 394 stepped back");
        double walked = Walk(timeline, 400, resetAt: 396);

        walked.ShouldBe(12 * DemoInterval, 1e-9, "the reference: the per-frame rule over the grid");
        Cold(timeline, 400).ShouldBe(walked, 1e-6);
    }

    /// <summary>
    /// **A flip's first frame stamps curtime and spans back to the networked `m_flAnimTime`** (items 5(a), 5(e)):
    /// `flInterval = curtime − m_flAnimTime`, then `m_flAnimTime = curtime` (`c_baseanimating.cpp:5480-5481`, `:5525`).
    /// Server-animated at 100, sending anim time 100; the server 30 ticks ahead from 105, so the flip at 110 is read at
    /// curtime 140: the clock starts at 140 and its first advance is 40 ticks. On demo ticks it started at 110 and spanned
    /// 10. The control has no slam: 110 and 10.
    /// </summary>
    [TestCase(30, 140, 40)]
    [TestCase(0, 110, 10)]
    public void At_AFlipAfterASlam_StampsCurtimeAndSpansBackToTheNetworkedTime(int ahead, int stamp, int span)
    {
        DemoTimeline timeline = DemoTimeline.Build(
            SyntheticAnimatingProp.SlammedDemo(
                tick => tick >= 105 ? tick + ahead : tick,
                Models, [false, true, true], [1f, 1f, 1f], [false, false, false], [0, 0, 0],
                (100, 1, [], 0.3f, null), (110, 1, [], 0.3f, null), (120, 1, [], 0.3f, null)),
            models: Facts);

        ScenePose pose = timeline.Props.ShouldHaveSingleItem().At(111)!.Value;

        pose.ClockStart.ShouldBe(ClientClockStart.Flip);
        pose.ClockStartSeconds.ShouldBe(stamp * DemoInterval, 1e-9);
        pose.PlayedSeconds!.Value.ShouldBe(span * DemoInterval, 1e-9);
        pose.FlipAnimTimeSeconds.ShouldBe(100 * DemoInterval, 1e-9, "the stepped flip frame's span starts here (session 5m)");
    }

    /// <summary>
    /// **Each frame clamps or wraps by the sequence it played** (`FrameAdvance`, `c_baseanimating.cpp:5533-5544`): a
    /// non-looping sequence's cycle stops at 1 at the end of the frame that passed it, so what a later sequence adds starts
    /// from 1. Created at 100 on sequence 0 (1 cycle a second), non-looping; sequence 1 (2, looping) from 320. On the skip
    /// frames' curtimes (the first test's), 295 plays 0 for 100 ticks, 1.5, clamped to 1; 350 plays 1 for 62, 1.86: 2.86,
    /// wrapped to 0.86. Summed unclamped it is 3.36, 0.36 wrapped. The control makes sequence 0 loop: 1.5 wraps to 0.5, then
    /// 2.36 wraps to 0.36 — the sum's answer. (Session 5m moved it off sequence 2, whose 100 ticks are a whole 6 cycles and
    /// clamp and wrap alike.)
    /// </summary>
    [TestCase(false, 0.86d)]
    [TestCase(true, 0.36d)]
    public void At_AColdSeekPastANonLoopingSequencesEnd_ClampsBeforeTheNextSequenceAdds(bool twoLoops, double cycle)
    {
        ModelResetConformanceTests.FixedFacts facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
        {
            [Locker] = Facts.FactsOf(Locker)! with { SequenceLooping = sequence => twoLoops || sequence != 0 },
        });
        DemoTimeline timeline = DemoTimeline.Build(Demo(sequence: tick => tick >= 320 ? 1 : 0), models: facts);

        double walked = Walk(timeline, 350, resetAt: null, facts.FactsOf(Locker)!.SequenceLooping);

        walked.ShouldBe(cycle, 1e-5, "the reference: the per-frame rule over the grid, each frame clamped or wrapped");
        Wrapped(Cold(timeline, 350), looping: true).ShouldBe(walked, 1e-5);
    }

    /// <summary>
    /// **A cold seek's flip seeds `m_flCycle` as its skip frame's read loop left it** (session 5m, open part (a)):
    /// `PreDataUpdate` saves `m_flOldCycle = GetCycle()` before anything else (`c_baseanimating.cpp:4648`) and the flip's
    /// `PostDataUpdate` puts it back (`:4689-4692`). Between frames only the packets write `m_flCycle`: each update of the
    /// entity restores the last networked value and unpacks what it carried (`c_baseentity.cpp:2164-2167`), and
    /// `InterpolateServerEntities` runs once, after the read loop. Server-animated every tick from 100 with cycle
    /// (tick − 100) / 200, flipped at <paramref name="flip"/>; the grid's first frame is 196. At 250 the update at 249, read
    /// earlier in the same loop, left its own cycle; at 197, the first packet of its loop, nothing came before it in the
    /// loop, so the seed is the cycle drawn at 196. The control is the old seed, the moment just before the flip.
    /// </summary>
    [TestCase(250, 249)]
    [TestCase(197, null)]
    public void At_AColdSeekToAFlip_SeedsTheCycleItsReadLoopLeft(int flip, int? writtenAt)
    {
        ScenePropTrack track = DemoTimeline.Build(FlipDemo(flip)).Props.ShouldHaveSingleItem();
        track.FrameBefore(flip).ShouldBe(196d, "the instrument: the grid frame before the flip's loop");

        float expected = writtenAt is { } written ? track.StatedAt(written)!.Value.Cycle : track.At(196d)!.Value.Cycle;
        float stepped = track.At(Math.BitDecrement((double)flip))!.Value.Cycle;

        Math.Abs(expected - stepped).ShouldBeGreaterThan(1e-4f, "the control: the moment before the flip draws another cycle");
        track.At(flip + 3)!.Value.Cycle.ShouldBe(expected);
    }

    /// <summary>
    /// **The grid frame before draws the cycle the view's history holds** (session 5m, item 8): a view that never set the
    /// entity up has its cycle history reset by every update (B878, `c_baseanimating.cpp:4738-4747`: the constructor's −1
    /// parity differs from all), so the frame at 196 holds the reset's value — 196's own cycle, three entries at its arrival
    /// with the target before them (`interpolatedvar.h:740-751`, `:877-882`) — and a flip at 197 seeds it. The control, no
    /// view, seeds the blend drawn at 196.
    /// </summary>
    [Test]
    public void PropsAt_AFlipAfterAResetTheViewDidNotSee_SeedsTheResetsCycle()
    {
        DemoTimeline timeline = DemoTimeline.Build(FlipDemo(197));
        float reset = timeline.Props.ShouldHaveSingleItem().StatedAt(196)!.Value.Cycle;
        List<SceneProp> props = [];

        timeline.PropsAt(200, props, setups: new BoneSetups());
        float unseen = props.ShouldHaveSingleItem().Pose.Cycle;
        timeline.PropsAt(200, props);
        float plain = props.ShouldHaveSingleItem().Pose.Cycle;

        Math.Abs(plain - reset).ShouldBeGreaterThan(1e-4f, "the control: with no view the frame at 196 blends");
        unseen.ShouldBe(reset);
    }

    /// <summary>A prop updated every tick 100 to 260, its cycle (tick − 100) / 200, server-animated until <paramref name="flip"/>.</summary>
    private static byte[] FlipDemo(int flip)
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];

        return SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            Models,
            [.. ticks.Select(tick => (bool?)(tick >= flip))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);
    }

    /// <summary>`FrameAdvance`'s end: a looping cycle wraps by truncation, any other clamps to [0, 1] (`:5533-5544`).</summary>
    private static double Wrapped(double cycle, bool looping)
    {
        if (cycle is >= 0d and < 1d)
        {
            return cycle;
        }

        return looping ? cycle - (int)cycle : Math.Clamp(cycle, 0d, 1d);
    }

    /// <summary>A client-side prop stating every tick 100 to 400.</summary>
    private static byte[] Demo(
        Func<int, float>? rate = null,
        Func<int, bool>? reset = null,
        Func<int, int>? sequence = null,
        Func<int, int>? serverTick = null,
        Func<int, float>? pose = null,
        Func<int, int>? model = null)
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];

        return SyntheticAnimatingProp.SlammedDemo(
            serverTick ?? (tick => tick),
            model is null ? Models : [.. Models, Other],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(tick => (float?)(rate?.Invoke(tick) ?? 1f))],
            [.. ticks.Select(tick => (bool?)(reset?.Invoke(tick) ?? false))],
            [.. ticks.Select(tick => (int?)(sequence?.Invoke(tick) ?? 0))],
            [.. ticks.Select(tick => (tick, model?.Invoke(tick) ?? 1, pose is null ? Array.Empty<float>() : [pose(tick)], (float?)null, (int?)null))]);
    }

    /// <summary>A second model, index 2 when a fixture asks for it.</summary>
    private const string Other = "models/props_gameplay/orange_cone001a.mdl";

    /// <summary>
    /// The reference: `FrameAdvance` once per frame a backwards `demo_gototick` to <paramref name="target"/> renders, in
    /// cycles, each frame at the sequence and rate the updates it has read state.
    /// </summary>
    private static double Walk(DemoTimeline timeline, int target, int? resetAt, Func<int, bool>? looping = null)
    {
        ScenePropTrack track = timeline.Props.ShouldHaveSingleItem();
        double? animationTime = null;
        double cycle = 0d;
        int previous = int.MinValue;

        foreach ((int frame, int? reads) in GridFrames(timeline, target))
        {
            if (track.StatedAt(frame) is not { } stated)
            {
                continue;
            }

            // The frame's curtime: a skip frame's is the drift test over its read loop (session 5m); the target's, the
            // played clock's highest since the join (B880 review 15, item 4). A curtime at or below the stamp does not
            // restamp (below), which is the running maximum.
            double curtime = (reads is { } read
                ? timeline.Clock.SkipCurTickAfter(read)!.Value
                : timeline.Clock.HighestCurTickBetween(track.AnimationJoinTick, frame)) * DemoInterval;

            if (resetAt is { } reset && previous < reset && reset <= frame)
            {
                cycle = 0d;
            }

            previous = frame;

            if (animationTime is not { } stamp)
            {
                animationTime = curtime;
                continue;
            }

            double interval = curtime - stamp;

            if (interval <= 0.001d)
            {
                continue;
            }

            cycle += interval * CyclesPerSecond(stated.Sequence) * stated.PlaybackRate;
            cycle = looping is null ? cycle : Wrapped(cycle, looping(stated.Sequence));
            animationTime = curtime;
        }

        return cycle;
    }

    /// <summary>The frames a backwards `demo_gototick` to <paramref name="target"/> renders: each read loop's end, then the target.</summary>
    private static List<int> Frames(DemoTimeline timeline, int target) => [.. GridFrames(timeline, target).Select(frame => frame.Tick)];

    /// <summary><see cref="Frames"/> with the commands each loop's frame had read; null for the target.</summary>
    private static List<(int Tick, int? Reads)> GridFrames(DemoTimeline timeline, int target)
    {
        LocalVisionHistory grid = timeline.LocalVision;
        List<(int, int?)> frames = [];

        for (int read = 0; grid.LoopEndAfter(read) is { } through && through < target; read += LocalVisionHistory.SkipBatchCommands)
        {
            frames.Add((through, read + LocalVisionHistory.SkipBatchCommands));
        }

        frames.Add((target, null));
        return frames;
    }

    /// <summary>The cold seek's cycle, unwrapped, as the scene extends the track's clock to the frame (`EntityModels.Simulation`).</summary>
    private static double Cold(DemoTimeline timeline, int target)
    {
        ScenePose pose = timeline.Props.ShouldHaveSingleItem().At(target)!.Value;
        double clock = timeline.Clock.HighestCurTickBetween(pose.AnimationJoinTick, target) * DemoInterval;
        double played = pose.PlayedSeconds!.Value + (Math.Max(0d, clock - pose.PlayedAtSeconds) * pose.PlaybackRate);

        return pose.Cycle + (played * CyclesPerSecond(pose.Sequence));
    }

    private static double CyclesPerSecond(int sequence) => Facts.FactsOf(Locker)!.SequenceCycleRate!(sequence, []);
}
