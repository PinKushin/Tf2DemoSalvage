using System.Collections.Generic;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// **The client's time through a server pause** (B880 review 13b, item 2): `GetFrameTime` (engine.dll x64 PE stamp
/// <c>0x6AC41507</c>, <c>0x1800a4040</c>) is 0 while `cl.IsPaused()`, and `GetTime` (<c>0x1800a4320</c>) carries no tick
/// remainder outside simulation. The demo: packets 1 to 10, the server paused by packet 3 and unpaused by packet 7, so
/// frames 3 to 6 are paused (<see cref="ClientClock.ServerPausedAt"/>).
/// </summary>
public sealed class ClientFrameTimeTests
{
    private static readonly byte[] PausedDemo = SyntheticProp.DemoWithMotionAndPauses(
        [(3, true), (7, false)],
        [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + (tick is > 3 and < 7 ? 3 : tick), (int?)null, (float?)tick, true))]);

    private static readonly DemoTimeline Paused = DemoTimeline.Build(PausedDemo);

    /// <summary>A fractional moment inside the pause: curtime the whole tick, frametime 0, not running — every consumer the
    /// viewer's own pause holds (cycles, events, interpolation, client sounds) holds.</summary>
    [Test]
    public void Of_AFractionalTickInsideAServerPause_IsTheWholeTickWithNoFrameTime()
    {
        ClientFrameTime frame = ClientFrameTime.Of(Paused, playing: true, 4.5, 0.015);

        (frame, Paused.CurTickAt(frame.Tick)).ShouldBe((new ClientFrameTime(false, 4d, 0d), 3d));
    }

    /// <summary>The control: past the unpause the client runs on the transport's moment and frame time, four paused ticks behind.</summary>
    [Test]
    public void Of_AFractionalTickAfterTheUnpause_RunsOnTheTransportsTime()
    {
        ClientFrameTime frame = ClientFrameTime.Of(Paused, playing: true, 8.5, 0.015);

        (frame, Paused.CurTickAt(frame.Tick)).ShouldBe((new ClientFrameTime(true, 8.5, 0.015), 4.5));
    }

    /// <summary>
    /// **The run clock never falls** (B880 review 16, item 1, reverting review 15 item 11). The pause is read at 3 and lifted
    /// at 7. The viewer draws sub-tick moments, so the sum of `GetFrameTime` (0 on a paused frame, `0x1800a4040`) reaches 2.9
    /// before the pause and holds at the held client tick, 3, until 7: 2.5, 2.9, 3, 3, 3, 3, 3.5, 5. Holding at 2 from frame
    /// 3 made 2.9 read above 3.0's run time, a frame-time sum falling. With no slam it agrees with curtime throughout.
    /// </summary>
    [TestCase(2.5, 2.5)]
    [TestCase(2.9, 2.9)]
    [TestCase(3d, 3d)]
    [TestCase(3.5, 3d)]
    [TestCase(6.99, 3d)]
    [TestCase(7d, 3d)]
    [TestCase(7.5, 3.5)]
    [TestCase(9d, 5d)]
    public void ClientTickAt_AroundAServerPause_HoldsAtThePausedTickAndAgreesWithCurtime(double tick, double run) =>
        new[] { Paused.ClientTickAt(tick), Paused.CurTickAt(tick) }.ShouldBe([run, run], 1e-9);

    /// <summary>The run clock is monotone across a pause: every step of a hundredth of a tick from 2 to 8 reads no lower than the last.</summary>
    [Test]
    public void ClientTickAt_SteppedThroughAServerPause_NeverFalls()
    {
        double last = double.MinValue;
        double fell = 0;

        for (int step = 200; step <= 800; step++)
        {
            double run = Paused.ClientTickAt(step / 100d);
            fell = System.Math.Max(fell, last - run);
            last = run;
        }

        fell.ShouldBe(0d);
    }

    /// <summary>
    /// The sprite family on the one clock (B880 review 14, item 1): `SpriteClock`, the curtime a sprite's ramps read, stands
    /// at client tick 3 inside the pause (`ThinkSprite` stamps on the same clock) and runs four ticks behind after it.
    /// </summary>
    [TestCase(2.5, 2.5)]
    [TestCase(5d, 3d)]
    [TestCase(8.5, 4.5)]
    public void SpriteClock_AroundAServerPause_IsTheClientsClock(double shown, double client) =>
        FrameParticles.SpriteClock(new ParticleFrame(Paused, null, (int)shown, new FreeCamera(), [], 0f, 0, false, shown))
            .ShouldBe(client * Paused.IntervalPerTick, 1e-9);

    /// <summary>
    /// The frame's own clock (B880 review 14, item 1): `ViewFrame.CurTick`, what the effect entities' frame time and
    /// curtime are taken from, holds through the pause.
    /// </summary>
    [TestCase(2.5, 2.5)]
    [TestCase(5d, 3d)]
    [TestCase(8.5, 4.5)]
    public void CurTick_AroundAServerPause_IsTheClientsClock(double shown, double client) =>
        new ViewFrame(Paused, null, null, (int)shown, shown, true, false, null, 0, 0, 0f, 0d, false, false, false, 0, 0) { TransportPaused = false }
            .CurTick.ShouldBe(client);

    /// <summary>
    /// A client-animated cycle stands through the pause (B880 review 13c, item 1): the moment each frame shows is built with
    /// the curtime `FrameAdvance` reads, the client tick, held at 3 on frames 3 to 6 and on 7 (the unpause frame, whose
    /// tick advance ran before it read the unpause). Controls: 2.5 before the pause; 8.5 runs again, four paused ticks behind.
    /// </summary>
    [TestCase(2.5, 2.5)]
    [TestCase(3.5, 3d)]
    [TestCase(4.5, 3d)]
    [TestCase(6.5, 3d)]
    [TestCase(7.5, 3.5)]
    [TestCase(8.5, 4.5)]
    public void Show_AFrameOfAServerPause_BuildsTheCycleOnTheHeldClientTick(double transport, double clientTick)
    {
        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(Paused),
        };

        PlayTo(presenter, ClientFrameTime.Of(Paused, playing: true, transport, 0.015).Tick, (int)transport);

        presenter.BuiltFor.ShouldNotBeNull().Seconds.ShouldBe(clientTick * Paused.IntervalPerTick, 1e-9);
    }

    /// <summary>
    /// An animation restarted after a pause is stamped on the client's clock (B880 review 13d): `m_flAnimTime = curtime`
    /// (`c_baseanimating.cpp:5480`) at the restart, demo tick 9, is client tick 5 (four ticks paused), and frame 10 builds
    /// client tick 6, so the cycle's elapsed time (`seconds − AnimationStartSeconds`, `EntityModels.Simulation`) is exactly one
    /// tick. Stamped on the demo's tick it would be three ticks before the restart.
    /// </summary>
    [Test]
    public void Show_AFrameAfterARestartFollowingAServerPause_RunsTheCycleOneTickFromItsStamp()
    {
        DemoTimeline restarted = DemoTimeline.Build(SyntheticProp.DemoWithFrameResetsAndPauses(
            [(3, true), (7, false)],
            Enumerable.Range(1, 10).ToDictionary(tick => tick, tick => tick >= 9 ? 1 : 0),
            [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + (tick is > 3 and < 7 ? 3 : tick), (int?)null, (float?)tick, true))]));

        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(restarted),
        };

        PlayTo(presenter, ClientFrameTime.Of(restarted, playing: true, 10, 0.015).Tick, 10);

        // As drawn (B876 review 6, R10): a client-side frame reset is the drawing clock's, no longer on the stored keyframe.
        double stamp = restarted.Props.Single().Held(10)!.Value.AnimationStartSeconds;
        stamp.ShouldBe(5 * restarted.IntervalPerTick, 1e-9, "stamped at the restart's client tick");
        (presenter.BuiltFor.ShouldNotBeNull().Seconds - stamp).ShouldBe(restarted.IntervalPerTick, 1e-9);
    }

    /// <summary>
    /// **A joiner's cycle runs from its own first `FrameAdvance`** (B880 review 16, item 5): a new entity's `m_flAnimTime` is
    /// 0 (`c_baseentity.cpp:1018`), so its first `FrameAdvance` takes an interval of 0 and stamps its own curtime
    /// (`c_baseanimating.cpp:5488-5491, 5525`); its cycle runs from there, never restarted. Joined at 1 (curtime 1) and
    /// paused 2 to 4, frame 8 (client tick 6) has run it five ticks. From the recording's start it would be six.
    /// </summary>
    [Test]
    public void Show_AClientAnimatedPropNeverRestarted_RunsItsCycleFromItsJoinsCurtime()
    {
        DemoTimeline joined = DemoTimeline.Build(SyntheticProp.DemoWithFrameResetsAndPauses(
            [(2, true), (4, false)],
            Enumerable.Range(1, 10).ToDictionary(tick => tick, _ => 0),
            [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + (tick is > 2 and < 4 ? 2 : tick), (int?)null, (float?)tick, true))]));

        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(joined),
        };

        PlayTo(presenter, 8, 8);

        double interval = joined.IntervalPerTick;
        ScenePose pose = joined.Props.Single().Keyframes[^1].Pose;

        pose.AnimationJoinTick.ShouldBe(1, "the control: it joined at its first update");
        pose.AnimationStartSeconds.ShouldBe(1 * interval, 1e-9, "stamped at its join's curtime");
        ((CycleSeconds(presenter.BuiltFor.ShouldNotBeNull(), 1) - pose.AnimationStartSeconds) / interval).ShouldBe(5d, 1e-6);
    }

    /// <summary>
    /// **A prop the server animated, then the client, runs on from the last networked `m_flAnimTime`** (B880 review 16, item
    /// 7): `SendProxy_ClientSideAnimation` (baseentity.cpp:148-157) stops sending it, so the first `FrameAdvance` takes
    /// <c>curtime − m_flAnimTime</c> (`c_baseanimating.cpp:5480-5491`). Server tick 1000 + t, anim time 1002 networked at 3,
    /// client-animated from 5: frame 8 has run it six ticks from tick 2. The control: with no anim time ever networked it is
    /// a new object's zeroed 0, and runs from its join's curtime, three ticks.
    /// </summary>
    [TestCase(true, 2d, 6d)]
    [TestCase(false, 5d, 3d)]
    public void Show_APropTheClientTakesOver_RunsItsCycleFromTheLastNetworkedAnimTime(bool networked, double start, double elapsed)
    {
        DemoTimeline turned = DemoTimeline.Build(SyntheticProp.DemoTurningClientAnimated(
            5,
            networked ? (3, 1002) : null,
            [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + tick, (int?)null, (float?)tick, true))]));

        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(turned),
        };

        PlayTo(presenter, 8, 8);

        double interval = turned.IntervalPerTick;
        ScenePose pose = turned.Props.Single().Keyframes[^1].Pose;

        pose.AnimationJoinTick.ShouldBe(5, "the control: it joined when the client took it over");
        pose.AnimationStartSeconds.ShouldBe(start * interval, 1e-9);
        ((CycleSeconds(presenter.BuiltFor.ShouldNotBeNull(), 5) - pose.AnimationStartSeconds) / interval).ShouldBe(elapsed, 1e-6);
    }

    /// <summary>
    /// **A rejoin runs from the anim time networked in the server's spell** (B880 review 17, item 6): client-animated from 1,
    /// the server's from 6 to 10 (networking 1007 at 8), the client's again from 11. The network overwrote `m_flAnimTime`
    /// meanwhile, so the rejoin at 11 runs from 7: frame 15 has run it eight ticks. The control: no anim time networked in
    /// the spell — the client's own stamp stands, the first join's at 1, fourteen ticks.
    /// </summary>
    [TestCase(true, 11, 7d, 8d)]
    [TestCase(false, 1, 1d, 14d)]
    public void Show_APropTheServerAnimatesBetweenTwoClientSpells_RunsFromTheLastNetworkedAnimTime(
        bool networked, int joined, double start, double elapsed)
    {
        DemoTimeline toggled = DemoTimeline.Build(SyntheticProp.DemoTogglingClientAnimated(
            tick => tick is <= 5 or >= 11,
            networked ? new Dictionary<int, int> { [8] = 1007 } : [],
            [.. Enumerable.Range(1, 20).Select(tick => (tick, 1000 + tick, (int?)null, (float?)tick, true))]));

        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(toggled),
        };

        PlayTo(presenter, 15, 15);

        double interval = toggled.IntervalPerTick;
        ScenePose pose = toggled.Props.Single().Keyframes[^1].Pose;

        pose.AnimationJoinTick.ShouldBe(joined);
        pose.AnimationStartSeconds.ShouldBe(start * interval, 1e-9);
        ((CycleSeconds(presenter.BuiltFor.ShouldNotBeNull(), joined) - pose.AnimationStartSeconds) / interval).ShouldBe(elapsed, 1e-6);
    }

    /// <summary>
    /// The frames playback draws to a moment: each whole tick from the demo's first, then the moment. Played, as these
    /// tests' numbers are the playthrough's (a seek draws the same since D270).
    /// </summary>
    private static void PlayTo(MomentPresenter presenter, double tick, int current)
    {
        for (int frame = 1; frame < tick; frame++)
        {
            presenter.Show(frame, new MomentView(CurrentTick: frame, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f));
        }

        presenter.Show(tick, new MomentView(CurrentTick: current, FirstPerson: false, Followed: null, Eye: null, ViewmodelFieldOfView: 54f));
    }

    /// <summary>The cycle clock production hands the models for an entity that joined at a tick (<see cref="MomentInfo.CycleSeconds"/>).</summary>
    private static double CycleSeconds(MomentInfo built, int joined) =>
        MomentInfo.CycleSeconds(built.Clock, joined, built.Tick, built.SecondsPerTick);

    /// <summary>
    /// **Only an anim time an update writes is a networked overwrite** (B880 review 18, item 3): the server networks 1002 at
    /// 2, the client animates from 4 to 8, the server again from 9 to 12 writing none, the client from 13. The decoded value
    /// persists through the second spell, but nothing overwrote the client's stamp there, so no rejoin: the join stays 4,
    /// the start the anim time networked before it, 2.
    /// </summary>
    [Test]
    public void Show_AServerSpellThatWritesNoAnimTime_KeepsTheFirstJoin()
    {
        DemoTimeline toggled = DemoTimeline.Build(SyntheticProp.DemoTogglingClientAnimated(
            tick => tick is (>= 4 and <= 8) or >= 13,
            new Dictionary<int, int> { [2] = 1002 },
            [.. Enumerable.Range(1, 20).Select(tick => (tick, 1000 + tick, (int?)null, (float?)tick, true))]));

        ScenePose pose = toggled.Props.Single().Keyframes[^1].Pose;

        pose.AnimationJoinTick.ShouldBe(4);
        pose.AnimationStartSeconds.ShouldBe(2 * toggled.IntervalPerTick, 1e-9);
    }

    /// <summary>
    /// **A client-animated cycle across a slam's back-step and fall** (B880 review 14, item 5): `FrameAdvance` returns on
    /// <c>curtime − m_flAnimTime &lt;= 0.001</c> without restamping (<c>c_baseanimating.cpp:5480-5485</c>) and otherwise adds
    /// the whole interval (<c>:5525</c>), so the cycle runs on the highest curtime drawn. The demo: frames 1 to 40, offset
    /// −1000, the animation restarted at 10 (stamped at curtime 10); at 20 the offset −975 slams the client back 25 (curtime
    /// −5, the peak approached before it 20), at 35 −990 slams it forward (lag 10: curtime 25). Elapsed ticks at 19, 20,
    /// 30, 34, 35: 9, 10, 10, 10, 15 — held across the back-step, the fall added. The control is curtime itself, which
    /// steps back: 9, −15, −5, −1, 15.
    /// </summary>
    [TestCase(19, 9d, 9d)]
    [TestCase(20, 10d, -15d)]
    [TestCase(30, 10d, -5d)]
    [TestCase(34, 10d, -1d)]
    [TestCase(35, 15d, 15d)]
    public void Show_ARestartedCycleAcrossASlamsBackStepAndFall_RunsOnTheHighestCurtime(int tick, double cycle, double curtime)
    {
        DemoTimeline slammed = Slammed;

        MomentPresenter presenter = new(new MomentScene(new EntityModelSet(), new ViewmodelScene(), NullLogger.Instance), new FrameLedger(), NullLogger.Instance)
        {
            Source = new TimelineMoments(slammed),
        };

        PlayTo(presenter, tick, tick);

        double interval = slammed.IntervalPerTick;
        // As drawn (B876 review 6, R10): a client-side frame reset is the drawing clock's, no longer on the stored keyframe.
        double stamp = slammed.Props.Single().Held(tick)!.Value.AnimationStartSeconds;
        MomentInfo built = presenter.BuiltFor.ShouldNotBeNull();

        stamp.ShouldBe(10 * interval, 1e-9, "stamped at the restart's highest curtime");
        slammed.Props.Single().Keyframes[^1].Pose.AnimationJoinTick.ShouldBe(1, "it joined the animation list at its first frame");
        ((CycleSeconds(built, 1) - stamp) / interval).ShouldBe(cycle, 1e-6);
        ((built.Seconds - stamp) / interval).ShouldBe(curtime, 1e-6, "the control: curtime steps back");
    }

    /// <summary>
    /// The HUD's `gpGlobals->curtime` is the host's, which a slam moves (B880 review 14, item 5): on <see cref="Slammed"/>
    /// the client runs a tick ahead of the server at 19 (1020), the `net_Tick` at 20 sets it to the server's 995, 25 back,
    /// and the one at 35 to 1025, 5 on from 19. Before and after each slam the HUD reads the host's own curtime.
    /// </summary>
    [TestCase(19, 0f)]
    [TestCase(20, -25f)]
    [TestCase(35, 5f)]
    public void For_AcrossASlam_TheHudsCurTimeSteps(int tick, float ticksFrom19)
    {
        float interval = Slammed.IntervalPerTick;
        float from = HudStates.For(Hosted.At(SlammedDemo, 19)).CurTime;
        DemoHost host = Hosted.At(SlammedDemo, tick);
        float curTime = HudStates.For(host).CurTime;

        curTime.ShouldBe(host.CurTime);
        ((curTime - from) / interval).ShouldBe(ticksFrom19, 1e-3f);
    }

    /// <summary>
    /// **A panel tells a seek by the run clock** (B880 review 15, item 3): across the slam's back-step at 20 the HUD's
    /// <c>HudState.SeekClock</c> runs on a tick where curtime steps 25 back — so no panel resets, re-arms its throttle or
    /// replays an unlock line, as the engine keeps `m_flNextThink` through it. The control: a seek from 30 back to 19 sets
    /// the seek clock back.
    /// </summary>
    [Test]
    public void For_AcrossASlam_TheHudsSeekClockRunsOnWhereCurtimeStepsBack()
    {
        float interval = Slammed.IntervalPerTick;

        Scene.Hud.HudState before = HudStates.For(Hosted.At(SlammedDemo, 19));
        Scene.Hud.HudState at = HudStates.For(Hosted.At(SlammedDemo, 20));

        ((at.SeekClock - before.SeekClock) / interval).ShouldBe(1f, 1e-3f);
        ((at.CurTime - before.CurTime) / interval).ShouldBe(-25f, 1e-3f);
        before.SeekClock.ShouldBeLessThan(HudStates.For(Hosted.At(SlammedDemo, 30)).SeekClock, "the control: a seek back");
    }

    /// <summary>
    /// Frames 1 to 40 of a client-animated prop, restarted at 10, whose `net_Tick`s slam the client back 25 at 20 (offset
    /// −1000 to −975) and forward 15 at 35 (−990).
    /// </summary>
    private static readonly byte[] SlammedDemo = SyntheticProp.DemoWithFrameResetsAndPauses(
        [],
        Enumerable.Range(1, 40).ToDictionary(frame => frame, frame => frame >= 10 ? 1 : 0),
        [.. Enumerable.Range(1, 40).Select(frame => (frame, frame + ServerOffset(frame), (int?)null, (float?)frame, true))]);

    private static readonly DemoTimeline Slammed = DemoTimeline.Build(SlammedDemo);

    /// <summary>Server minus demo tick: 1000, then 975 from the back-step at 20, then 990 from the fall at 35.</summary>
    private static int ServerOffset(int frame)
    {
        if (frame < 20)
        {
            return 1000;
        }

        return frame < 35 ? 975 : 990;
    }

    /// <summary>
    /// The HUD's `gpGlobals->curtime` is the client's clock (B880 review 14, item 1), which a server pause holds: from tick 2,
    /// 9 is 3 ticks on, the pause from 3 to 7 taking 4; 3, before the pause holds anything, is 1 on.
    /// </summary>
    [TestCase(3, 1d)]
    [TestCase(9, 3d)]
    public void For_AroundAServerPause_TheHudsCurTimeIsTheClientsClock(int tick, double ticksFrom2)
    {
        float from = HudStates.For(Hosted.At(PausedDemo, 2)).CurTime;

        ((HudStates.For(Hosted.At(PausedDemo, tick)).CurTime - from) / Paused.IntervalPerTick).ShouldBe((float)ticksFrom2, 1e-3f);
    }

    /// <summary>
    /// The viewer's own pause (B399): no frame time, and the whole tick — `IsPaused` (<c>0x1800a47c0</c>) is true under
    /// `demo_pause` too, so `insimulation` is set and `GetTime` drops the remainder (B880 review 14, item 8).
    /// </summary>
    [Test]
    public void Of_TheViewersOwnPause_StopsTheFrameTimeAndDrawsTheWholeTick()
    {
        ClientFrameTime frame = ClientFrameTime.Of(Paused, playing: false, 8.5, 0.015);

        (frame, Paused.CurTickAt(frame.Tick)).ShouldBe((new ClientFrameTime(false, 8d, 0d), 4d));
    }
}
