using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 6, R10: a frame reset is a played frame's, and every path draws the playthrough's (D270).
/// </summary>
/// <remarks>
/// **The engine** (read by the lead): `PreDataUpdate` calls `OnPreDataChanged` only on the frame's first
/// `AddDataChangeEvent` (<c>c_baseentity.cpp:2153-2157</c>), which saves `m_bLastClientSideFrameReset`
/// (<c>c_baseanimating.cpp:4760</c>); `OnDataChanged` runs once the frame's packets are read
/// (`ProcessOnDataChangedEvents`, <c>cdll_client_int.cpp:2052-2067</c>) and resets when the toggle differs under the
/// frame-end `m_bClientSideAnimation` (<c>c_baseanimating.cpp:5022-5028</c>), stamped at that frame's curtime. A
/// playthrough's frame is a tick. These tests asserted TF2's seek — 99 commands a skip frame, so a seek's resets differed
/// from the playthrough's — and were re-pointed by D270: a seek draws what playing there draws.
///
/// **The fixture**: a locker stating every tick 100 to 400, one packet a tick. Every path is asked at once (D269): a
/// reload, a forward skip, a rewind and a checkpoint window, each against the playthrough at the landing.
/// </remarks>
public sealed class FrameResetPerClockConformanceTests
{
    private const float Interval = (float)ScenePropTrack.Tf2TickInterval;

    private static readonly string[] Models = ["", "models/props_gameplay/resupply_locker.mdl"];

    /// <summary>
    /// **Two toggles in two played frames are two resets**: client-side from 100, `m_bClientSideFrameReset` toggled at
    /// loop 2's start + 10 and back at + 20. The playthrough's clock starts at the second reset's curtime, and every path
    /// draws it.
    /// </summary>
    [Test]
    public void PropsAt_TwoTogglesInTwoFrames_ResetTwiceOnEveryPath()
    {
        Locker scene = Built((tick, first, _) => tick >= first + 10 && tick < first + 20, clientSideFrom: 100);

        ScenePose played = scene.Played();
        played.ClockStart.ShouldBe(ClientClockStart.FrameReset);
        played.ClockStartSeconds.ShouldBe((scene.LoopEnd1 + 1 + 20) * (double)Interval);
        scene.ShouldDrawThePlaythroughOnEveryPath(played);
    }

    /// <summary>
    /// **A toggle while server-animated, then a flip client-side a frame later, is a flip**: toggled at loop 2's start + 10
    /// while server-animated, flipped at + 20. The frame at + 10 is server-animated at its end, so no reset, and + 20 flips:
    /// the flip owns its clock, on every path.
    /// </summary>
    [Test]
    public void PropsAt_AToggleWhileServerAnimatedThenALaterFlip_IsAFlipOnEveryPath()
    {
        Locker scene = Built((tick, first, _) => tick >= first + 10, clientSideFrom: null);

        ScenePose played = scene.Played();
        played.ClockStart.ShouldBe(ClientClockStart.Flip);
        scene.ShouldDrawThePlaythroughOnEveryPath(played);
    }

    /// <summary>
    /// **A toggle at the landing tick resets at that frame's curtime**: client-side from 100, toggled at the landing, on
    /// every path.
    /// </summary>
    [Test]
    public void PropsAt_AToggleAtTheLandingTick_ResetsAtItsCurtimeOnEveryPath()
    {
        Locker scene = Built((tick, _, landing) => tick >= landing, clientSideFrom: 100);

        ScenePose played = scene.Played();
        played.ClockStart.ShouldBe(ClientClockStart.FrameReset);
        played.ClockStartSeconds.ShouldBe(scene.Landing * (double)Interval);
        scene.ShouldDrawThePlaythroughOnEveryPath(played);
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

        public ScenePose Played() => PoseOn(Whole, Whole.Clock);

        /// <summary>Every seek path to the landing draws <paramref name="played"/>: its clock start, stamp and cycle.</summary>
        public void ShouldDrawThePlaythroughOnEveryPath(ScenePose played)
        {
            ClientClock later = Whole.ClockAfter(Whole.Clock, double.NegativeInfinity, 390, skipping: true);
            DemoTimeline window = DemoTimeline.Checkpoints.Walk(Bytes, 2, 16)!.Window(Landing, Landing + 1);

            (string Path, ScenePose Pose)[] seeks =
            [
                ("reload", PoseOn(Whole, Whole.ClockAfter(Whole.Clock, double.NegativeInfinity, Landing, skipping: true))),
                ("rewind", PoseOn(Whole, Whole.ClockAfter(later, double.NegativeInfinity, Landing, skipping: true))),
                ("forward skip", PoseOn(Whole, Whole.ClockAfter(Whole.Clock, LoopEnd1, Landing, skipping: true))),
                ("window", PoseOn(window, window.ClockAfter(window.Clock, double.NegativeInfinity, Landing, skipping: true))),
            ];

            foreach ((string path, ScenePose pose) in seeks)
            {
                (pose.ClockStart, pose.ClockStartSeconds, pose.Cycle).ShouldBe((played.ClockStart, played.ClockStartSeconds, played.Cycle), path);
            }
        }

        private ScenePose PoseOn(DemoTimeline timeline, ClientClock clock)
        {
            List<SceneProp> props = [];
            timeline.PropsAt(Landing, props, clock: clock);
            return props.ShouldHaveSingleItem().Pose;
        }
    }
}
