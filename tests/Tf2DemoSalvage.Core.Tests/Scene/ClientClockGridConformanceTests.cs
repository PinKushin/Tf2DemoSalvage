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
/// (its loop helpers removed with D270). **The cold clock no longer runs on that grid** (D270, above Valve): a
/// seek draws what playing there draws, so the tests that held a cold seek's cycle to the grid's per-frame walk went with
/// it, and so did the skip-frame latch replay that read the grid.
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

    /// <summary>
    /// **A run before a model change advanced at the model it played under** (D294 review 1): `FrameAdvance` reads the rate
    /// from the model the entity has that frame (`c_baseanimating.cpp:5492`). Client-side from 110 on sequence 0 of the
    /// locker, which plays it at 1; at 120 the model changes to a second locker and the sequence to 1. The interval on 0
    /// moved into the seed at the first locker's rate, so the second locker's rate for 0, 1 or 3, changes nothing at 125.
    /// The control changes the first locker's rate for 0 instead, which the seed did read.
    /// </summary>
    [Test]
    public void At_ARunBeforeAModelChange_SeedsAtTheRateOfTheModelThen()
    {
        const string Second = "models/props_gameplay/resupply_locker_second.mdl";

        static float CycleAt125(float firstRate, float secondRate)
        {
            ModelResetConformanceTests.FixedFacts facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
            {
                [Locker] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (sequence, _) => sequence == 0 ? firstRate : 2f },
                [Second] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (sequence, _) => sequence == 0 ? secondRate : 2f },
            });

            DemoTimeline timeline = DemoTimeline.Build(
                SyntheticAnimatingProp.SlammedDemo(
                    tick => tick,
                    ["", Locker, Second],
                    [false, true, true],
                    [1f, 1f, 1f],
                    [false, false, false],
                    [0, 0, 1],
                    (100, 1, [], 0.1f, null), (110, 1, [], 0.1f, null), (120, 2, [], 0.1f, null)),
                models: facts);

            return timeline.Props.ShouldHaveSingleItem().At(125)!.Value.Cycle;
        }

        float plain = CycleAt125(1f, 1f);

        Math.Abs(CycleAt125(3f, 1f) - plain).ShouldBeGreaterThan(1e-4f, "the control: the seed read the first locker's rate");
        CycleAt125(1f, 3f).ShouldBe(plain, 1e-6f);
    }

    /// <summary>
    /// **A model change inside one run splits it** (D294 review 2): the build sets the model after it notes the rate
    /// (`NoteRate` before `SetModel` in one update), so a change of model with the same sequence and rate starts no run, and
    /// each frame's `FrameAdvance` still reads its own model's rate (`c_baseanimating.cpp:5492`). Client-side from 110 on
    /// sequence 0 of the locker, the second locker from 115 on the same sequence, sequence 1 from 120. The flip's first
    /// advance spans back to the animation time it stamped at 100 (`:5492-5493`), so 100 to 115 seeds at the first locker's
    /// rate for 0 and 115 to 120 at the second's: raising either from 1 to 3 adds two cycles a second over its span, 0.45
    /// for fifteen ticks and 0.15 for five at 15 ms a tick, each the other's control.
    /// </summary>
    [Test]
    public void At_AModelChangeInsideARun_SeedsEachStretchAtItsOwnModel()
    {
        const string Second = "models/props_gameplay/resupply_locker_second.mdl";

        static float CycleAt125(float firstRate, float secondRate)
        {
            ModelResetConformanceTests.FixedFacts facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
            {
                [Locker] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (sequence, _) => sequence == 0 ? firstRate : 2f },
                [Second] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (sequence, _) => sequence == 0 ? secondRate : 2f },
            });

            DemoTimeline timeline = DemoTimeline.Build(
                SyntheticAnimatingProp.SlammedDemo(
                    tick => tick,
                    ["", Locker, Second],
                    [false, true, true, true],
                    [1f, 1f, 1f, 1f],
                    [false, false, false, false],
                    [0, 0, 0, 1],
                    (100, 1, [], 0.1f, null), (110, 1, [], 0.1f, null), (115, 2, [], 0.1f, null), (120, 2, [], 0.1f, null)),
                models: facts);

            return timeline.Props.ShouldHaveSingleItem().At(125)!.Value.Cycle;
        }

        float plain = CycleAt125(1f, 1f);

        (CycleAt125(3f, 1f) - plain).ShouldBe(0.45f, 1e-4f, "the flip's advance from 100 and 110 to 115 at the first locker's rate");
        (CycleAt125(1f, 3f) - plain).ShouldBe(0.15f, 1e-4f, "115 to 120 at the second locker's rate");
    }

    /// <summary>
    /// **The current sequence's run splits at a model change too** (D294 review 3): client-side from 110 on sequence 0 of
    /// the locker, the second locker from 115 on the same sequence, and nothing after. The clock is multiplied by the model
    /// the prop has now, so 100 to 115 — the flip's advance and the first locker's five ticks — goes to the seed at the
    /// first locker's rate, and 115 to 125 stays on the clock for the scene to multiply by the second's: raising the first
    /// from 1 to 3 adds 0.45 for fifteen ticks to the seed, and raising the second adds nothing to it, the control.
    /// </summary>
    [Test]
    public void At_AModelChangeInsideTheCurrentRun_SeedsWhatTheEarlierModelPlayed()
    {
        const string Second = "models/props_gameplay/resupply_locker_second.mdl";

        static float CycleAt125(float firstRate, float secondRate)
        {
            ModelResetConformanceTests.FixedFacts facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
            {
                [Locker] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => firstRate },
                [Second] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => secondRate },
            });

            DemoTimeline timeline = DemoTimeline.Build(
                SyntheticAnimatingProp.SlammedDemo(
                    tick => tick,
                    ["", Locker, Second],
                    [false, true, true],
                    [1f, 1f, 1f],
                    [false, false, false],
                    [0, 0, 0],
                    (100, 1, [], 0.1f, null), (110, 1, [], 0.1f, null), (115, 2, [], 0.1f, null)),
                models: facts);

            return timeline.Props.ShouldHaveSingleItem().At(125)!.Value.Cycle;
        }

        float plain = CycleAt125(1f, 1f);

        (CycleAt125(3f, 1f) - plain).ShouldBe(0.45f, 1e-4f, "the flip's advance from 100 and 110 to 115 at the first locker's rate");
        CycleAt125(1f, 3f).ShouldBe(plain, 1e-6f, "115 to 125 stays on the clock, which the scene multiplies by the model now");
    }

    /// <summary>
    /// **A rate change inside the current run, before the model change, bounds the stretch before it** (D294 review 4,
    /// Fable): `FrameAdvance` multiplies by `m_flPlaybackRate` as each frame reads it (`c_baseanimating.cpp:5492-5493`).
    /// Client-side from 110 at playback rate 1, rate 2 from 113, the second locker from 115, all sequence 0: 100 to 113 seeds
    /// at rate 1 and 113 to 115 at rate 2, so raising the first locker's cycle rate from 1 to 3 adds two cycles a second
    /// over thirteen ticks plus four over two, 0.39 + 0.12 = 0.51 at 15 ms a tick. Run to the model change at rate 1, it
    /// would add 0.45 and then 0.12 again, 0.57.
    /// </summary>
    [Test]
    public void At_ARateChangeBeforeAModelChangeInTheCurrentRun_SeedsEachRateToItsChange()
    {
        const string Second = "models/props_gameplay/resupply_locker_second.mdl";

        static float CycleAt125(float firstRate)
        {
            ModelResetConformanceTests.FixedFacts facts = new(new Dictionary<string, ModelFacts>(StringComparer.Ordinal)
            {
                [Locker] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => firstRate },
                [Second] = new([], StaticProp: false, SequenceLoops: null) { SequenceCycleRate = (_, _) => 1f },
            });

            DemoTimeline timeline = DemoTimeline.Build(
                SyntheticAnimatingProp.SlammedDemo(
                    tick => tick,
                    ["", Locker, Second],
                    [false, true, true, true],
                    [1f, 1f, 2f, 2f],
                    [false, false, false, false],
                    [0, 0, 0, 0],
                    (100, 1, [], 0.1f, null), (110, 1, [], 0.1f, null), (113, 1, [], 0.1f, null), (115, 2, [], 0.1f, null)),
                models: facts);

            return timeline.Props.ShouldHaveSingleItem().At(125)!.Value.Cycle;
        }

        (CycleAt125(3f) - CycleAt125(1f)).ShouldBe(0.51f, 1e-4f);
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
}
