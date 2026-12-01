using System;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876, the skip grid: what the skip-frame replay reads off the frames TF2's backwards `demo_gototick` renders, and the
/// client-side clock rules the grid step's tests also held for playback.
/// </summary>
/// <remarks>
/// Engine read (B876 session 5c Part A, 5d; engine.dll PE stamp `0x6ac41507`): a backwards `demo_gototick` reloads and
/// skips from the file's first command (`SkipToTick`, `0x180074e10`); while skipping, `CDemoPlayer::ReadPacket`
/// (`0x1800741e0`) answers NULL at its 100th call, so each host frame renders after 99 `Packet`/`Signon` commands
/// (<see cref="LocalVisionHistory.LoopEndAfter"/>). **The cold clock no longer runs on that grid** (D270, above Valve): a
/// seek draws what playing there draws, so the tests that held a cold seek's cycle to the grid's per-frame walk went with
/// it; the skip-frame replay (<see cref="DemoTimeline.SkipLatchFrames"/>) still reads the grid.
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
    /// **A frame draws only the changes it has read**: server-animated at 100, flipped at 110 at rate 1, rate 3 at 112. A
    /// frame at 111 has read the flip and not the rate: its `FrameAdvance` spans back to the server's last
    /// `m_flAnimTime`, 100 (item 5(a)), at rate 1 — 11 ticks. Taking the later update's change as read gave 31. The control
    /// states rate 1 at 112: 11 either way.
    /// </summary>
    [TestCase(3f)]
    [TestCase(1f)]
    public void At_AFrameBeforeALaterChange_UsesOnlyWhatItRead(float later)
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
    /// **What a seek replays the per-frame animation latch over** (session 5m, (b)): each frame a backwards skip to 400
    /// renders before it, at its skip curtime (188, 288, 388), with the wire pose its read loop left — pose parameter 0.2
    /// until 220, 0.8 from 220 (read by 295), 0.5 from 300 (read by 394).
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
    /// **The frame before a flip draws the cycle the view's history holds** (session 5m, item 8): a view that never set the
    /// entity up has its cycle history reset by every update (B878, `c_baseanimating.cpp:4738-4747`: the constructor's −1
    /// parity differs from all), so the frame before the flip at 197 holds the reset's value — 196's own cycle, three
    /// entries at its arrival with the target before them (`interpolatedvar.h:740-751`, `:877-882`) — and the flip seeds
    /// it. The control, no view, seeds the blend drawn there.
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

        Math.Abs(plain - reset).ShouldBeGreaterThan(1e-4f, "the control: with no view the frame before blends");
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

    /// <summary>A client-side prop stating every tick 100 to 400.</summary>
    private static byte[] Demo(Func<int, float>? pose = null, Func<int, int>? model = null)
    {
        int[] ticks = [.. Enumerable.Range(100, 301)];

        return SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            model is null ? Models : [.. Models, Other],
            [.. ticks.Select(_ => (bool?)true)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, model?.Invoke(tick) ?? 1, pose is null ? Array.Empty<float>() : [pose(tick)], (float?)null, (int?)null))]);
    }

    /// <summary>A second model, index 2 when a fixture asks for it.</summary>
    private const string Other = "models/props_gameplay/orange_cone001a.mdl";
}
