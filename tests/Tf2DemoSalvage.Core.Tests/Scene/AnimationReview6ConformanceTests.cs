using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// B876 review 6: a window answers on a seek's clock as the whole timeline does; the cases the four seats found on
/// <c>0291f6108</c>.
/// </summary>
public sealed class AnimationReview6ConformanceTests
{
    /// <summary>
    /// **A window primes only the flips whose seed frame the trim drops** (R1, Sonnet 1, Fable 1, GLM F3): the scene of
    /// <see cref="AnimationReview5GroupAConformanceTests.PropsAt_AFlipSeededOnThePlaythroughThenDrawnOnASeeksClock_IsTheSeeksOwn"/>
    /// — server-animated every tick 100 to 260, flipped at 197, seeded at the grid frame 196 (`c_baseanimating.cpp:4648`,
    /// `:4689-4692`) — drawn through a window whose track history reaches back past 196 by more than the interpolation's
    /// reach. The seek's clock lags the packets by 6, so its seed is its own sample of 196, which the window still holds; a
    /// trim that primed every flip handed it the playthrough's.
    /// </summary>
    [Test]
    public void Window_AFlipSeedFrameTheTrimKept_SeedsOnTheSeeksClockAsTheWholeTimeline() =>
        WindowFlipOnASeeksClock(80);

    /// <summary>
    /// **A checkpoint keeps the history back to the grid frame a flip after its cut seeds from** (R3, all four seats): the
    /// scene above through a window whose track reach (16) puts its cut at 236, forty ticks after the flip's grid frame
    /// 196, with an update every tick between — far more than the trim's eight-entry tail. The seek's clock samples 196 on
    /// its own lag (`c_baseanimating.cpp:4648`, the target `curtime − lerp` on that clock), so the window must keep what
    /// that sample reads; cut at the track reach, it can only hand the playthrough's primed seed.
    /// </summary>
    [Test]
    public void Window_AFlipSeedFrameBehindTheTrackReach_SeedsOnTheSeeksClockAsTheWholeTimeline() =>
        WindowFlipOnASeeksClock(16);

    private static void WindowFlipOnASeeksClock(int lookback)
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 197))],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0))]);

        DemoTimeline whole = DemoTimeline.Build(demo);
        List<SceneProp> props = [];
        whole.PropsAt(252, props, clock: whole.ClockAfter(whole.Clock, double.NegativeInfinity, 250, skipping: true));
        float expected = props.ShouldHaveSingleItem().Pose.Cycle;
        whole.PropsAt(252, props);
        float played = props.ShouldHaveSingleItem().Pose.Cycle;

        DemoTimeline window = DemoTimeline.Checkpoints.Walk(demo, 2, lookback)!.Window(252, 253);
        window.PropsAt(252, props, clock: window.ClockAfter(window.Clock, double.NegativeInfinity, 250, skipping: true));

        System.Math.Abs(expected - played).ShouldBeGreaterThan(1e-4f, "the control: the two clocks seed differently");
        props.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(expected);
    }

    /// <summary>
    /// **A flip whose networked `m_flAnimTime` is ahead of its frame's curtime holds the seed until curtime passes it**
    /// (R2, Sonnet 2, Gemini, Fable 6): `FrameAdvance` returns before advancing or restamping while
    /// <c>curtime − m_flAnimTime &lt;= 0.001</c> (<c>c_baseanimating.cpp:5480-5485</c>), so the first advance runs from
    /// `m_flAnimTime`, not from the flip. Server-animated 100 to 194 (each update stating its own time), flipped at 195,
    /// inside a reload's first read loop (it ends at 196): on a reload to 250 that loop's frame draws the flip at its
    /// curtime, 188 (B876 review 6, R10 — the skip frame's, not the landing's lag carried back), and the last networked
    /// time is 194. The cold pose must play nothing before 194: its integral 0, measured to 194. A negative lead drew the
    /// seed less 6 ticks there. The control is the playthrough, with no gap: measured from the flip.
    /// </summary>
    [Test]
    public void PropsAt_AFlipBehindTheNetworkedAnimTimeOnASeeksClock_HoldsTheSeedUntilThatTime()
    {
        int[] ticks = [.. Enumerable.Range(100, 161)];
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.SlammedDemo(
            tick => tick,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(tick => (bool?)(tick >= 195))],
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

        played.FlipAnimTimeSeconds.ShouldBeLessThan(played.ClockStartSeconds, "the control: no gap on the playthrough");
        played.PlayedAtSeconds.ShouldBe(played.ClockStartSeconds, "the control: measured from the flip");
        pose.ClockStartSeconds.ShouldBeLessThan(pose.FlipAnimTimeSeconds, "the instrument: the flip frame is behind the networked time");
        pose.PlayedSeconds!.Value.ShouldBe(0d);
        pose.PlayedAtSeconds.ShouldBe(pose.FlipAnimTimeSeconds);
    }

    /// <summary>
    /// **A flip's stamp is one answer on every clock, read with every command at its tick** (R8, Fable 7): a frame draws a
    /// tick once all its commands are read, so whether the flip's tick is a skip grid frame — a read loop ending at it —
    /// is a question about all of them (`LocalVisionHistory.SkipReadBefore`; B873 review 11, item 6). Five packets at 150,
    /// the flip in the first, padded so a loop ends at a later packet of that tick: the build noted the flip with only the
    /// first read, saw no loop ending at 150 and stamped the playthrough's curtime there, where a seek's clock, asking with
    /// every command, stamps the grid frame's (`StampAt`). Both must be the grid frame's.
    /// </summary>
    [Test]
    public void PropsAt_AFlipInABurstALoopEndsInside_StampsTheSameOnEveryClock()
    {
        static byte[] Demo(int pad)
        {
            (int Tick, int ModelIndex, float[] Pose, float? Cycle, int? Parity)[] frames =
            [
                .. Enumerable.Range(100, 50).Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)((tick - 100) / 200f), (int?)0)),
                .. Enumerable.Repeat((150, 1, System.Array.Empty<float>(), (float?)null, (int?)0), 5),
                .. Enumerable.Range(151, 110).Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)null, (int?)0)),
            ];

            return SyntheticAnimatingProp.PaddedServerFaithfulDemo(
                pad,
                ["", "models/props_gameplay/resupply_locker.mdl"],
                [.. frames.Select(frame => (bool?)(frame.Tick >= 150))],
                [.. frames.Select(_ => (float?)1f)],
                frames);
        }

        // The padding that puts a loop's end at the third or fourth packet of 150: after the flip's, at its tick.
        DemoTimeline? timeline = null;

        for (int pad = 0; pad < LocalVisionHistory.SkipBatchCommands && timeline is null; pad++)
        {
            DemoTimeline built = DemoTimeline.Build(Demo(pad));
            int before = built.LocalVision.ReadsThrough(149);
            int into = (before + 3) % LocalVisionHistory.SkipBatchCommands;

            timeline = into is 0 or 1 && built.LocalVision.ReadsThrough(150) == before + 5 ? built : null;
        }

        timeline.ShouldNotBeNull("the instrument: a padding puts a loop end inside the burst");
        ClientClock seek = timeline.ClockAfter(timeline.Clock, double.NegativeInfinity, 250, skipping: true);
        List<SceneProp> props = [];

        timeline.PropsAt(252, props);
        ScenePose played = props.ShouldHaveSingleItem().Pose;
        timeline.PropsAt(252, props, clock: seek);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        played.ClockStart.ShouldBe(ClientClockStart.Flip, "the instrument: the flip owns the clock");
        timeline.Props.ShouldHaveSingleItem().FrameBefore(151).ShouldBe(150d, "the instrument: a loop ends at 150");
        played.ClockStartSeconds.ShouldBe(pose.ClockStartSeconds);
    }

    /// <summary>
    /// **A TF weapon's `OnNewModel` question reads the state before its update** (R9, Fable 8; C5): `CTFWeaponBase::
    /// PostDataUpdate` runs `UpdateModelIndex` first (`tf_weaponbase.cpp:3455-3484`), whose `SetModelPointer` asks
    /// `OnNewModel`'s `ShouldInterpolate` with the new model set and before its own `UpdateVisibility`
    /// (<c>c_baseentity.cpp:1782-1791</c>, <c>c_baseanimating.cpp:1156-1158</c>) — so `IsVisible()` is still the update
    /// before's. A weapon drawn at 0 takes a new model before its latch at 14 and turns `kRenderNone` there: the latch,
    /// after that `UpdateVisibility`, refuses; `OnNewModel` found it visible and listed it. Asked of this update's pose it
    /// refused too. The control is `kRenderNone` at 0 as well: neither lists.
    /// </summary>
    [TestCase(RenderModes.Normal, true)]
    [TestCase(RenderModes.None, false)]
    public void OnTheListAt_AWeaponsNewModelBeforeItsLatch_IsAskedOfTheStateBefore(int modeAtZero, bool listed)
    {
        const string Before = "models/weapons/w_models/w_rocketlauncher.mdl";
        const string After = "models/weapons/w_models/w_shotgun.mdl";
        ScenePropTrack weapon = new(3, Before);

        weapon.Stamp(0);
        weapon.Add(0, new ScenePose { X = 0f, RenderMode = modeAtZero });
        weapon.Follow(After);
        weapon.Stamp(14);
        weapon.ModelSetBeforeLatch(14);
        weapon.OnNewModel([], 14, staticPropModel: false);
        weapon.Add(14, new ScenePose { X = 100f, RenderMode = RenderModes.None }, 14);

        _ = DemoTimeline.ForTracks([weapon]);

        weapon.OnTheListAt(14, weapon.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// **A window's grid answers past its own decode end** (R6, Fable 4): a window's reads are the whole recording's
    /// (B876 "Window vs whole"), but its inputs and its clock's loop starts are its own, so a reload landing past the
    /// window's last command, or a vision replay reading past it, indexed past them. The reload's clock is then the walk's,
    /// whose answer the whole timeline's is; inputs the window never decoded are none. The control is the whole timeline.
    /// </summary>
    [Test]
    public void ClockAfter_AReloadPastTheWindowsDecodeEnd_IsTheWholeTimelines()
    {
        int[] ticks = [.. Enumerable.Range(100, 400)];
        byte[] demo = SyntheticAnimatingProp.SlammedDemo(
            tick => tick < 300 ? tick : tick + 30,
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (float?)1f)],
            [.. ticks.Select(_ => (bool?)false)],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (tick, 1, System.Array.Empty<float>(), (float?)0.5f, (int?)0))]);

        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline window = DemoTimeline.Checkpoints.Walk(demo, 2, 16)!.Window(150, 151);
        ClientClock expected = whole.ClockAfter(whole.Clock, double.NegativeInfinity, 450, skipping: true);
        ClientClock reloaded = window.ClockAfter(window.Clock, double.NegativeInfinity, 450, skipping: true);

        window.LocalVision.ReadsThrough(450).ShouldBeGreaterThan(window.LocalVision.Reads, "the instrument: past the window's own reads");
        window.LocalVision.InputsOf(window.LocalVision.Reads + 5).Length.ShouldBe(0);
        reloaded.CurTickAt(450).ShouldBe(expected.CurTickAt(450));
    }

    /// <summary>
    /// **A frame-reset toggle is asked once per frame, after every packet of it** (R10, GLM F1): `OnPreDataChanged` saves
    /// `m_bLastClientSideFrameReset` at the frame's first update (`PreDataUpdate` registers the event once,
    /// <c>c_baseentity.cpp:2153-2157</c>; <c>c_baseanimating.cpp:4756-4761</c>) and `OnDataChanged` runs from
    /// `ProcessOnDataChangedEvents` once the frame's packets are read (<c>cdll_client_int.cpp:2051-2067</c>, <c>:2194</c>),
    /// so it tests the frame's last `m_bClientSideAnimation` and toggle against the value before the frame
    /// (<c>c_baseanimating.cpp:5021-5028</c>). A locker server-animated at 100 (0.3); at 120 one packet toggles
    /// `m_bClientSideFrameReset` while still server-animated (0.6), a second flips it client-side. `ResetClientsideFrame`
    /// zeroes the cycle after the second's `SetCycle( m_flOldCycle )`: the clock is the reset's, from 0. Consumed by the
    /// first packet, the toggle was lost and the flip seeded 0.6. The control toggles nothing: a flip, 0.6.
    /// </summary>
    [TestCase(true, ClientClockStart.FrameReset, 0f)]
    [TestCase(false, ClientClockStart.Flip, 0.6f)]
    public void PropsAt_AFrameResetToggledWhileServerAnimatedThenFlippedInOneFrame_Resets(
        bool toggles, ClientClockStart start, float cycle)
    {
        DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.ServerFaithfulDemo(
            ["", "models/props_gameplay/resupply_locker.mdl"],
            [false, false, true],
            [1f, 1f, 1f],
            [false, toggles, toggles],
            (100, 1, [], 0.3f, null),
            (120, 1, [], 0.6f, null),
            (120, 1, [], null, null)));
        List<SceneProp> props = [];

        timeline.PropsAt(120, props);
        ScenePose pose = props.ShouldHaveSingleItem().Pose;

        pose.ClockStart.ShouldBe(start);
        pose.Cycle.ShouldBe(cycle, 1e-4f);
    }

    /// <summary>
    /// **A window answers a seek's clock as the whole timeline does with the arm behind its cut** (R3, the settle half): a
    /// sentry's pose parameter 0.2, latched 0.6 at <paramref name="arm"/> (the arming) and unchanged every tick after, then
    /// 0.9 written without a new time at <paramref name="write"/>. The checkpoint's track reach is 7 ticks — the
    /// interpolation delay `WindowReach` gives a 0.1 s `cl_interp` — so the trim drops the arm's keyframe and carries its
    /// settle (`ScenePropTrack.TrimBefore`). A reload just before <paramref name="write"/> runs on a lagging clock (the
    /// skip frames' curtime), whose target has not reached the arm: 0.2, where the playthrough draws 0.6. The window must
    /// draw the seek's answer. **It is the history tail that answers it, not the carry**: priming removed, still green; the
    /// tail cut from 8 entries to 2, both cases draw the playthrough's side. A sweep of every arm 150-210 and write 2-22
    /// ticks after it at reaches 7, 8 and 10 found no case where the live write lands between the two clocks' settle frames
    /// with the arm already behind the kept history — the one a playthrough-clock carry could answer wrongly.
    /// </summary>
    [TestCase(150, 166)]
    [TestCase(162, 178)]
    public void Window_AnArmBehindTheCut_DrawsOnASeeksClockAsTheWholeTimeline(int arm, int write)
    {
        int[] ticks = [.. Enumerable.Range(100, write - 94)];
        byte[] demo = SyntheticAnimatingProp.EffectsDemo(
            ["", "models/buildables/sentry1.mdl"],
            [.. ticks.Select(_ => (int?)0)],
            [.. ticks.Select(tick => (int?)(tick == write ? write - 1 : tick))],
            [.. ticks.Select(tick => (tick, 1, new[] { Stated(tick), 0f }, (float?)null, (int?)null))]);

        float Stated(int tick)
        {
            if (tick < arm)
            {
                return 0.2f;
            }

            return tick < write ? 0.6f : 0.9f;
        }

        DemoTimeline whole = DemoTimeline.Build(demo);
        DemoTimeline window = DemoTimeline.Checkpoints.Walk(demo, 2, 16, trackLookbackTicks: 7)!.Window(write, write + 1);
        List<SceneProp> props = [];
        whole.PropsAt(write, props);
        float played = props.ShouldHaveSingleItem().Pose.PoseParameters[0];
        whole.PropsAt(write, props, clock: whole.ClockAfter(whole.Clock, double.NegativeInfinity, write - 2, skipping: true));
        float expected = props.ShouldHaveSingleItem().Pose.PoseParameters[0];
        window.PropsAt(write, props, clock: window.ClockAfter(window.Clock, double.NegativeInfinity, write - 2, skipping: true));

        window.Props.ShouldHaveSingleItem().Keyframes.Min(keyframe => keyframe.Tick).ShouldBeGreaterThan(arm, "the instrument: the arm is behind the cut");
        played.ShouldNotBe(expected, "the control: the two clocks draw differently");
        props.ShouldHaveSingleItem().Pose.PoseParameters[0].ShouldBe(expected);
    }

    /// <summary>
    /// **A later packet of the frame toggling back undoes the reset** (R10's ceiling, GLM F1): `OnDataChanged` runs once,
    /// after the frame's packets, and compares the frame's LAST `m_bClientSideFrameReset` against the value saved at its
    /// first `PreDataUpdate` (<c>c_baseanimating.cpp:5021-5028</c>, <c>:4756-4761</c>; <c>cdll_client_int.cpp:2052-2067</c>),
    /// so two toggles in one frame are none. A locker at 100, then two packets at 120: the first toggles, the second
    /// toggles back. Client-side throughout, the clock is the creation's; flipped client-side by the first packet, the flip
    /// seeds as if nothing toggled. Noted at the first packet, the reset stood and owned the clock. The control toggles
    /// nothing; the instrument leaves the toggle standing: a reset.
    /// </summary>
    [TestCase(true)]
    [TestCase(false)]
    public void PropsAt_AFrameResetToggledAndBackInOneFrame_DoesNotReset(bool clientSideBefore)
    {
        ScenePose Drawn(bool first, bool second)
        {
            DemoTimeline timeline = DemoTimeline.Build(SyntheticAnimatingProp.ServerFaithfulDemo(
                ["", "models/props_gameplay/resupply_locker.mdl"],
                [clientSideBefore, true, true],
                [1f, 1f, 1f],
                [false, first, second],
                (100, 1, [], 0.3f, null),
                (120, 1, [], 0.6f, null),
                (120, 1, [], null, null)));
            List<SceneProp> props = [];
            timeline.PropsAt(130, props);
            return props.ShouldHaveSingleItem().Pose;
        }

        ScenePose control = Drawn(first: false, second: false);
        ScenePose back = Drawn(first: true, second: false);

        Drawn(first: true, second: true).ClockStart.ShouldBe(ClientClockStart.FrameReset, "the instrument: a toggle that stands resets");
        back.ClockStart.ShouldBe(control.ClockStart);
        back.ClockStartSeconds.ShouldBe(control.ClockStartSeconds);
        back.Cycle.ShouldBe(control.Cycle);
    }

    /// <summary>
    /// **An update landing on a paused frame makes the members the wire's** (R5, Fable 3): `PreDataUpdate` restores every
    /// interpolated member to its last networked value (`Interp_RestoreToLastNetworked`, <c>c_baseentity.cpp:2164-2167</c>)
    /// and the update unpacks over it; the paused frames after it only move the origin and angles
    /// (<c>:2841-2849</c>). The crate of
    /// <see cref="AnimationReview5GroupBConformanceTests.PropsAt_AfterAPauseOffTheList_DrawsTheCycleTheLastInterpolatedFrameLeft"/>
    /// — 0 at 0, 0.5 at 10, paused 12 to 20 — with an update at 15 stating 0.7: at 25, still off the list (no latch since
    /// the unpause), it draws 0.7, not frame 11's 0.15. The control has no update in the pause: frame 11's 0.15.
    /// </summary>
    [TestCase(15, 0.7f)]
    [TestCase(null, 0.15f)]
    public void PropsAt_AnUpdateOnAPausedFrame_DrawsTheWiresMembers(int? arrival, float cycle)
    {
        ClientClock clock = new();
        clock.Note(0, 0);
        clock.Pause(12, paused: true);
        clock.Pause(20, paused: false);
        ScenePropTrack crate = new(entityIndex: 1, "models/props_farm/wooden_barrel.mdl")
        {
            Interpolation = InterpolationSchedule.From(new ClientInterp(), new ServerConVars(), [], ScenePropTrack.Tf2TickInterval),
            Clock = clock,
        };

        crate.Add(0, new ScenePose { Cycle = 0f }, 0, 0, 0, AnimationSent.Everything, predictable: false);
        crate.ResetLatched(0);
        crate.Add(10, new ScenePose { Cycle = 0.5f }, 10, 10, 10, AnimationSent.Everything, predictable: false);

        if (arrival is { } at)
        {
            crate.Add(at, new ScenePose { Cycle = 0.7f }, at, at, at, AnimationSent.Everything, predictable: false);
        }

        List<SceneProp> props = [];
        DemoTimeline.ForTracks([crate]).PropsAt(25d, props);

        crate.OffTheListAfterAPause(25).ShouldBeTrue("the instrument: no latch since the unpause");
        props.ShouldHaveSingleItem().Pose.Cycle.ShouldBe(cycle, 1e-4f);
    }

    /// <summary>
    /// **A parent's latch walks a higher-index child as of the parent's own packet** (R9's child-walk half, Fable 8):
    /// `CL_ProcessPacketEntities` (engine.dll x64 <c>0x180089550</c>) finishes one packet — its `PostDataUpdate`s, then its
    /// `NotifyShouldTransmit`s — before the next is read, and inside a packet a higher index has decoded only its draw flag
    /// when a lower one latches. A `kRenderNone` mover at 5 and a crate at 6 hanging from it, `EF_NODRAW` at 10; at 40 the
    /// first packet moves the mover (its latch asks `ShouldInterpolate`, <c>c_baseentity.cpp:2829</c>) and a second shows
    /// the crate. The mover's latch saw the crate still hidden: not listed. Walked as the tick's newest update left it, the
    /// crate was visible and listed the mover. The control shows the crate in the first packet: listed. **And a lower index
    /// the same** (mover at 7): its later packet's update has not been read at the mover's latch, which read it as the
    /// tick's newest.
    /// </summary>
    [TestCase(5, true, false)]
    [TestCase(5, false, true)]
    [TestCase(7, true, false)]
    [TestCase(7, false, true)]
    public void OnTheListAt_AChildShownInALaterPacketOfTheParentsTick_IsWalkedAsThePacketBefore(int moverSlot, bool shownLater, bool listed)
    {
        const int NoDraw = 0x020;
        byte[] demo = Siblings(
            moverSlot,
            (10, 0f, 2f, NoDraw),
            (40, 10f, shownLater ? null : 2f, 0),
            (40, null, shownLater ? 2f : null, 0),
            (60, null, null, 0));
        DemoTimeline timeline = DemoTimeline.Build(demo);
        ScenePropTrack mover = timeline.Props.Single(track => track.EntityIndex == moverSlot);

        timeline.LocalVision.ReadsThrough(40).ShouldBe(timeline.LocalVision.ReadsThrough(39) + 2, "the instrument: two packets at 40");
        mover.OnTheListAt(41, mover.Interpolation).ShouldBe(listed);
    }

    /// <summary>
    /// A `kRenderNone` mover at <paramref name="mover"/> and a crate at 6 parented to it, one packet per frame — two frames
    /// may share a tick: each frame the mover's X and the crate's X (null leaves either out) and the crate's `m_fEffects`.
    /// </summary>
    private static byte[] Siblings(int mover, params (int Tick, float? MoverX, float? CrateX, int CrateEffects)[] frames)
    {
        const int Crate = 6;
        DemoSchema schema = new(
            [
                new SendTable("DT_BaseEntity", NeedsDecoder: true,
                [
                    new SendProperty(SendPropType.Int, "m_nModelIndex", 1, string.Empty, 0f, 0f, 13, 0),
                    new SendProperty(SendPropType.VectorXY, "m_vecOrigin", 1, string.Empty, -16384f, 16384f, 32, 0),
                    new SendProperty(SendPropType.Float, "m_vecOrigin[2]", 1, string.Empty, -16384f, 16384f, 32, 0),
                    new SendProperty(SendPropType.Int, "moveparent", 1, string.Empty, 0f, 0f, 21, 0),
                    new SendProperty(SendPropType.Int, "m_nRenderMode", 1, string.Empty, 0f, 0f, 8, 0),
                    new SendProperty(SendPropType.Int, "m_fEffects", 1, string.Empty, 0f, 0f, 10, 0),
                ]),
                new SendTable("DT_DynamicProp", NeedsDecoder: true,
                    [new SendProperty(SendPropType.DataTable, "baseentity", 1, "DT_BaseEntity", 0f, 0f, 0, 0)]),
            ],
            [new ServerClass(0, "CDynamicProp", "DT_DynamicProp")]);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(1));
        IReadOnlyList<FlatProperty> flat = decoder.FlattenedFor(0);
        const int Serial = 3;
        const int NoParent = (1 << 21) - 1;

        List<DemoCommand> commands =
        [
            SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, 0,
                SyntheticDemo.StringTable(ModelPrecache.TableName, [string.Empty, "models/a.mdl"], maxEntries: 8)),
            SyntheticDemo.DataTables(schema),
        ];

        for (int index = 0; index < frames.Length; index++)
        {
            bool entering = index == 0;

            DecodedEntity Prop(int slot, float x, int parent, int renderMode, int effects) => new(
                slot,
                0,
                SerialNumber: Serial,
                entering ? EntityUpdateType.Enter : EntityUpdateType.Delta,
                [
                    .. new (string Name, PropertyValue Value)[]
                    {
                        ("m_nModelIndex", PropertyValue.FromInt(1)),
                        ("m_vecOrigin", PropertyValue.FromVectorXY(x, 0f)),
                        ("m_vecOrigin[2]", PropertyValue.FromFloat(0f)),
                        ("moveparent", PropertyValue.FromInt(parent)),
                        ("m_nRenderMode", PropertyValue.FromInt(renderMode)),
                        ("m_fEffects", PropertyValue.FromInt(effects)),
                    }
                    .Select(property =>
                    {
                        int at = flat.ToList().FindIndex(candidate => candidate.Property.Name == property.Name);
                        return new DecodedProperty(at, flat[at], property.Value);
                    })
                    .OrderBy(property => property.Index),
                ]);

            List<DecodedEntity> entities = [];

            if (frames[index].MoverX is { } moverX)
            {
                entities.Add(Prop(mover, moverX, NoParent, RenderModes.None, 0));
            }

            if (frames[index].CrateX is { } crateX)
            {
                entities.Add(Prop(Crate, crateX, mover | (Serial << 11), RenderModes.Normal, frames[index].CrateEffects));
            }

            // A packet lists its entities in index order.
            entities.Sort((left, right) => left.EntityIndex.CompareTo(right.EntityIndex));
            byte[] body = decoder.EncodeEntities(entities, [], isDelta: index > 0, 0, out int bits);

            commands.Add(SyntheticDemo.Packet(SyntheticDemo.DefaultProtocol, frames[index].Tick, new PacketEntitiesMessage(
                MaxEntries: 64,
                IsDelta: index > 0,
                DeltaFromTick: index > 0 ? frames[index - 1].Tick : null,
                BaselineIndex: false,
                UpdatedEntries: entities.Count,
                LengthBits: bits,
                UpdateBaseline: false,
                Body: body)));
        }

        return SyntheticDemo.From(SyntheticDemo.DefaultProtocol, [.. commands]);
    }
}
