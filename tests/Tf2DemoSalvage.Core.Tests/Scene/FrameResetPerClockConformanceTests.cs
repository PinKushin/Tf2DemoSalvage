using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 6, R10's open part: a frame reset exists per clock, because a frame is the clock's.
/// </summary>
/// <remarks>
/// **The engine** (read by the lead): `PreDataUpdate` calls `OnPreDataChanged` only on the frame's first
/// `AddDataChangeEvent` (<c>c_baseentity.cpp:2153-2157</c>), which saves `m_bLastClientSideFrameReset`
/// (<c>c_baseanimating.cpp:4760</c>); `OnDataChanged` runs once the frame's packets are read
/// (`ProcessOnDataChangedEvents`, <c>cdll_client_int.cpp:2052-2067</c>) and resets when the toggle differs under the
/// frame-end `m_bClientSideAnimation` (<c>c_baseanimating.cpp:5022-5028</c>), stamped at that frame's curtime. A
/// playthrough's frame is a tick; a seek's frames before its landing read 99 commands each (`SkipToTick`, engine.dll x64
/// <c>0x180074e10</c>), and its landing frame reads the rest.
///
/// **The fixture**: a locker stating every tick 100 to 400, one packet a tick, so a reload's read loops end at
/// <c>LoopEnd(1)</c> and <c>LoopEnd(2)</c> (a hundred ticks apart, after the header's commands). Every path is asked at
/// once (D269): the playthrough, a reload, a forward skip, a rewind (a reload from a later clock) and a checkpoint window
/// on the reload's clock. The control of each case is the same demo with no toggle.
/// </remarks>
public sealed class FrameResetPerClockConformanceTests
{
    private const float Interval = (float)ScenePropTrack.Tf2TickInterval;

    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

    /// <summary>
    /// **Two toggles in one skip frame are none on the seek's clock, two resets on the playthrough's**: client-side from
    /// 100, `m_bClientSideFrameReset` toggled at loop 2's start + 10 and back at + 20. Drawn at the landing (loop 2's end +
    /// 5): the playthrough's clock starts at the second reset's curtime; every seek's — a reload, a rewind, a forward skip
    /// from loop 1's end, a window — draws what the demo without toggles draws on it.
    /// </summary>
    [Test]
    public void PropsAt_TwoTogglesInOneSkipFrame_ResetOnlyOnThePlaythrough()
    {
        Locker scene = Built((tick, first, _) => tick >= first + 10 && tick < first + 20, clientSideFrom: 100);
        Locker control = Built((_, _, _) => false, clientSideFrom: 100);

        ScenePose played = scene.Played();
        played.ClockStart.ShouldBe(ClientClockStart.FrameReset);
        played.ClockStartSeconds.ShouldBe((scene.LoopEnd1 + 1 + 20) * (double)Interval);

        foreach ((string path, ScenePose pose, ScenePose expected) in scene.Seeks().Zip(control.Seeks(), (one, other) => (one.Path, one.Pose, other.Pose)))
        {
            control.Played().ClockStart.ShouldBe(ClientClockStart.Creation, "the control");
            (pose.ClockStart, pose.ClockStartSeconds, pose.Cycle).ShouldBe((expected.ClockStart, expected.ClockStartSeconds, expected.Cycle), path);
        }
    }

    /// <summary>
    /// **A toggle while server-animated, then a flip client-side, in one skip frame, resets on the seek's clock**: toggled
    /// at loop 2's start + 10 while server-animated, flipped at + 20. The playthrough's frame at + 10 is server-animated at
    /// its end, so no reset, and + 20 flips: the flip owns its clock. Every seek's frame holding both ends client-side with
    /// the toggle changed: a reset after the flip's `PostDataUpdate`, stamped at the skip frame's curtime.
    /// </summary>
    [Test]
    public void PropsAt_AToggleWhileServerAnimatedThenAFlipInOneSkipFrame_ResetsOnlyOnTheSeeksClock()
    {
        Locker scene = Built((tick, first, _) => tick >= first + 10, clientSideFrom: null);

        scene.Played().ClockStart.ShouldBe(ClientClockStart.Flip);

        foreach ((string path, ScenePose pose) in scene.Seeks())
        {
            pose.ClockStart.ShouldBe(ClientClockStart.FrameReset, path);
        }

        (ClientClock reload, _) = scene.Reload();
        scene.SeekPose(reload).ClockStartSeconds.ShouldBe(reload.SkipCurTickAfter(2 * LocalVisionHistory.SkipBatchCommands)!.Value * Interval);
    }

    /// <summary>
    /// **A toggle at the landing tick resets on every clock, stamped at the landing frame's curtime**: client-side from 100,
    /// toggled at the landing. The landing frame reads it: a reset on the seek's clock at the landing's curtime, as the
    /// playthrough's at its own.
    /// </summary>
    [Test]
    public void PropsAt_AToggleAtTheLandingTick_ResetsOnEveryClockAtItsCurtime()
    {
        Locker scene = Built((tick, _, landing) => tick >= landing, clientSideFrom: 100);

        ScenePose played = scene.Played();
        played.ClockStart.ShouldBe(ClientClockStart.FrameReset);
        played.ClockStartSeconds.ShouldBe(scene.Landing * (double)Interval);

        foreach ((string path, ScenePose pose) in scene.Seeks())
        {
            pose.ClockStart.ShouldBe(ClientClockStart.FrameReset, path);
        }

        (ClientClock reload, _) = scene.Reload();
        scene.SeekPose(reload).ClockStartSeconds.ShouldBe(reload.HighestCurTickBetween(100, scene.Landing) * Interval);
    }

    /// <summary>
    /// **A reset in a forward skip's read loop is stamped at that loop's curtime** (R10): client-side from 100, toggled at
    /// 250, skipped forward from 200 to 400 with the server jumping 40 ahead at 320, so the first loop (to 299) and the
    /// landing lag differently. The reset is the first loop's, at its curtime — the oracle: a skip from 200 to 299 is that
    /// one frame. Stamped on the landing's lag carried back, it was another.
    /// </summary>
    [Test]
    public void PropsAt_AResetInAForwardSkipsReadLoop_IsStampedAtThatLoopsCurtime()
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            server => server >= 320 ? server + 40 : server,
            Models,
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)(tick >= 250))],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)null, (int?)0))]));
        ClientClock skipped = timeline.ClockAfter(timeline.Clock, 200, 400, skipping: true);
        double firstLoop = timeline.ClockAfter(timeline.Clock, 200, 299, skipping: true).CurTickAt(299);
        List<SceneProp> props = [];

        timeline.PropsAt(400, props, clock: skipped);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        (299 - (400 - (int)skipped.CurTickAt(400))).ShouldNotBe((int)firstLoop, "the control: the landing's lag carried back");
        pose.ClockStart.ShouldBe(ClientClockStart.FrameReset);
        pose.ClockStartSeconds.ShouldBe(firstLoop * Interval);
    }

    /// <summary>Builds the locker: <paramref name="toggled"/>(tick, loop 2's first tick, the landing) gives the toggle each tick.</summary>
    private static Locker Built(System.Func<int, int, int, bool> toggled, int? clientSideFrom)
    {
        // The grid is the commands', so the loop ends are read off a first build of the same packets.
        int[] ticks = [.. Enumerable.Range(100, 301)];
        DemoTimeline probe = DemoTimeline.Build(Demo(ticks, _ => false, clientSideFrom ?? 0));
        int loopEnd1 = probe.LocalVision.LoopEndAfter(0)!.Value;
        int loopEnd2 = probe.LocalVision.LoopEndAfter(LocalVisionHistory.SkipBatchCommands)!.Value;
        int first = loopEnd1 + 1;

        // Server-animated cases flip client-side at loop 2's start + 20.
        int flip = clientSideFrom ?? first + 20;
        byte[] demo = Demo(ticks, tick => toggled(tick, first, loopEnd2 + 5), flip);

        return new Locker(demo, DemoTimeline.Build(demo), loopEnd1, loopEnd2);
    }

    private static byte[] Demo(int[] ticks, System.Func<int, bool> toggled, int clientSideFrom) =>
        SyntheticAnimatingProp.ServerFaithfulDemo(
            Models,
            [.. ticks.Select(tick => (bool?)(tick >= clientSideFrom))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)toggled(tick))],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 400f), (int?)null))]);

    /// <summary>A built scene and its paths, all drawn at the landing (loop 2's end + 5).</summary>
    private sealed record Locker(byte[] Bytes, DemoTimeline Whole, int LoopEnd1, int LoopEnd2)
    {
        public int Landing => LoopEnd2 + 5;

        public ScenePose Played()
        {
            List<SceneProp> props = [];
            Whole.PropsAt(Landing, props);
            return props.ShouldHaveSingleItem().Pose;
        }

        public (ClientClock Clock, DemoTimeline Timeline) Reload() =>
            (Whole.ClockAfter(Whole.Clock, double.NegativeInfinity, Landing, skipping: true), Whole);

        public ScenePose SeekPose(ClientClock clock, DemoTimeline? timeline = null)
        {
            List<SceneProp> props = [];
            (timeline ?? Whole).PropsAt(Landing, props, clock: clock);
            return props.ShouldHaveSingleItem().Pose;
        }

        /// <summary>Every seek path to the landing, each on its own clock.</summary>
        public IEnumerable<(string Path, ScenePose Pose)> Seeks()
        {
            yield return ("reload", SeekPose(Reload().Clock));

            ClientClock later = Whole.ClockAfter(Whole.Clock, double.NegativeInfinity, 390, skipping: true);
            yield return ("rewind", SeekPose(Whole.ClockAfter(later, double.NegativeInfinity, Landing, skipping: true)));

            yield return ("forward skip", SeekPose(Whole.ClockAfter(Whole.Clock, LoopEnd1, Landing, skipping: true)));

            DemoTimeline window = DemoTimeline.Checkpoints.Walk(Bytes, 2, 16)!.Window(Landing, Landing + 1);
            yield return ("window", SeekPose(window.ClockAfter(window.Clock, double.NegativeInfinity, Landing, skipping: true), window));
        }
    }
}
