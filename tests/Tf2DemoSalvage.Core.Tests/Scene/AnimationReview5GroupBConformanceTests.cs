using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 5, group B and group A's leftovers: every stamp of the client's clock evaluated on the frame's own clock,
/// two latches at one simulation time, facts per packet, and the paths review 5 found untested.
/// </summary>
public sealed class AnimationReview5GroupBConformanceTests
{
    /// <summary>The recording's `svc_ServerInfo` interval, a float, as every stamp multiplies by it.</summary>
    private const double Interval = (float)ScenePropTrack.Tf2TickInterval;

    /// <summary>
    /// **Every stamp of the client's clock is taken on the clock the frame runs** (C1, Sonnet 4): a stamp is
    /// `gpGlobals->curtime` at the frame that set it (<c>c_baseanimating.cpp:5480-5525</c>), and a reload's frames run on
    /// the reload's client tick, not the playthrough's (`CL_ReadPackets`/`SetServerTick`, B880). A prop created
    /// client-side at 100, updated every tick to 260: a reload to 250 lands 6 behind the packets
    /// (<see cref="ClientClockSeekConformanceTests"/>), and every moment before the landing reads that lag. So the creation's
    /// stamp drawn on the reload's clock is its curtime there, and the creation is still named a creation — the stamp
    /// taken on the playthrough's clock and compared with the reload's curtime named it a frame reset.
    /// </summary>
    [Test]
    public void PropsAt_ACreationDrawnOnASeeksClock_StampsAndNamesItOnThatClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)null, (int?)0))]));
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];

        timeline.PropsAt(252, props, clock: seek);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        seek.CurTickAt(100).ShouldNotBe(timeline.Clock.CurTickAt(100), "the instrument: the two clocks part at the creation");
        pose.AnimationStartSeconds.ShouldBe(seek.CurTickAt(100) * Interval);
        timeline.PropsAt(252, props);
        props.ShouldHaveSingleItem().Pose.ClockStart.ShouldBe(ClientClockStart.Creation, "the control: the playthrough's");
        pose.ClockStart.ShouldBe(ClientClockStart.Creation);
    }

    /// <summary>
    /// **A flip's stamp is the flip frame's curtime on the frame's own clock** (C1): server-animated 100 to 196, flipped
    /// to client-side at 197 — not a read loop's end, so its stamp is the client's curtime there
    /// (<see cref="ScenePropTrack.StampAt"/>), which the reload's clock puts 6 ticks earlier than the playthrough's.
    /// </summary>
    [Test]
    public void PropsAt_AFlipDrawnOnASeeksClock_StartsItsClockOnThatClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 197))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose played = props.ShouldHaveSingleItem().Pose;
        timeline.PropsAt(252, props, clock: seek);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        played.ClockStart.ShouldBe(ClientClockStart.Flip, "the control: the playthrough's clock starts at the flip");
        played.ClockStartSeconds.ShouldBe(timeline.Clock.CurTickAt(197) * Interval, "the control");
        pose.ClockStart.ShouldBe(ClientClockStart.Flip);
        pose.ClockStartSeconds.ShouldBe(seek.CurTickAt(197) * Interval);
    }

    /// <summary>
    /// **A rate change's stamp and the integral run over it are the frame's clock's** (C1): server-animated 100 to 149,
    /// flipped at 150 and its rate raised from 1 to 2 at 170 — both inside the first read loop, whose frames are not grid
    /// frames, so each is stamped at its own curtime. On the reload's clock (6 behind) the flip's first `FrameAdvance`
    /// waits for curtime to pass the last networked `m_flAnimTime` (<c>c_baseanimating.cpp:5480-5485</c>) and rate 1 then
    /// plays until the frame reading 170's update, at curtime <c>CurTickAt(170)</c> on that clock — not at 170's stamp on
    /// the playthrough's. The control is the playthrough itself.
    /// </summary>
    [Test]
    public void PropsAt_ARateChangeDrawnOnASeeksClock_PlaysToItOnThatClock()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 150))],
            [.. ticks.Select(tick => (float?)(tick >= 170 ? 2f : 1f))],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose played = props.ShouldHaveSingleItem().Pose;
        timeline.PropsAt(252, props, clock: seek);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        timeline.Props.ShouldHaveSingleItem().FrameBefore(170).ShouldBe(170d, "the instrument: 170 is inside the first loop");
        played.PlayedSeconds!.Value.ShouldBe((170 * Interval) - played.FlipAnimTimeSeconds, 1e-9, "the control");
        pose.PlayedSeconds!.Value.ShouldBe((seek.CurTickAt(170) * Interval) - pose.FlipAnimTimeSeconds, 1e-9);
    }

    /// <summary>
    /// **A frame reset's cold `m_flAnimTime` is the frame clock's** (C1): server-animated 100 to 229, flipped at 230 and
    /// reset (`m_bClientSideFrameReset` toggled) at 240, both in the second read loop (197 on), so the frame reading the
    /// reset integrates from the later of the grid frame before (196) and the join — the join, 230, not a grid frame, whose
    /// stamp is its curtime on the frame's clock (`SetCycle( 0 )` alone, <c>c_baseanimating.h:348</c>).
    /// </summary>
    [Test]
    public void PropsAt_AFrameResetDrawnOnASeeksClock_IntegratesFromThatClocksStamp()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 230))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(tick => (bool?)(tick >= 240))],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]));
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose played = props.ShouldHaveSingleItem().Pose;
        timeline.PropsAt(252, props, clock: seek);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        played.ClockStart.ShouldBe(ClientClockStart.FrameReset, "the instrument: the reset owns the clock");
        played.PlayedAtSeconds.ShouldBe(230 * Interval, "the control");
        pose.PlayedAtSeconds.ShouldBe(seek.CurTickAt(230) * Interval);
    }

    /// <summary>
    /// **Two latches sharing one simulation time keep only the second** (C4): `NoteChanged` calls
    /// <c>AddToHead( changetime, m_pValue, true )</c> (<c>interpolatedvar.h:649</c>), whose flush removes every head entry
    /// with <c>changetime + 0.0001 &gt; changeTime</c> (<c>:701-712</c>) — the first latch's entry at 14 included. So the
    /// history `GetInterpolationInfo` walks (<c>:815-879</c>) is 0@0, 200@14, never 100@14: at 14 the target is 6, and the
    /// walk brackets 0@0 and 200@14, 200 × 6/14. Group A's note that the engine brackets the older of two entries at one
    /// changetime read the walk without the flush before it. The control is the first packet stamped 13, which no flush
    /// removes: 100 × 6/13.
    /// </summary>
    [TestCase(14, 200f * 6f / 14f)]
    [TestCase(13, 100f * 6f / 13f)]
    public void PropsAt_TwoLatchesAtOneSimulationTime_BracketsTheSecond(int firstSimulationTime, float expected)
    {
        ScenePropTrack track = new(3, "models/props/crate.mdl");

        track.Add(0, new ScenePose { X = 0f });
        track.Add(14, new ScenePose { X = 100f }, firstSimulationTime);
        track.Add(14, new ScenePose { X = 200f }, 14);

        List<SceneProp> props = [];
        DemoTimeline.ForTracks([track]).PropsAt(14d, props);

        props.ShouldHaveSingleItem().Pose.X.ShouldBe(expected, 1e-4f);
    }
}
