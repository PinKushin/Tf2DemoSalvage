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
/// frames 3 to 6 are paused (<see cref="DemoHost.Paused"/>).
/// </summary>
public sealed class ClientFrameTimeTests
{
    private static readonly byte[] PausedDemo = SyntheticProp.DemoWithMotionAndPauses(
        [(3, true), (7, false)],
        [.. Enumerable.Range(1, 10).Select(tick => (tick, 1000 + (tick is > 3 and < 7 ? 3 : tick), (int?)null, (float?)tick, true))]);

    /// <summary>The clock of a client that has played the demo to its end, so it has read every pause.</summary>
    private static readonly ClientClock Clock = Hosted.At(PausedDemo, 10).Table.ShouldNotBeNull().Clock;

    /// <summary>What `curtime` is ahead of the run time by: the server's tick less the demo's (B1267).</summary>
    private const double Served = 1000d;

    private static readonly float Interval = Hosted.Build(PausedDemo).IntervalPerTick;

    /// <summary>A fractional moment inside the pause: curtime the whole tick, frametime 0, not running — every consumer the
    /// viewer's own pause holds (cycles, events, interpolation, client sounds) holds.</summary>
    [Test]
    public void Of_AFractionalTickInsideAServerPause_IsTheWholeTickWithNoFrameTime()
    {
        ClientFrameTime frame = ClientFrameTime.Of(serverPaused: true, playing: true, 4.5, 0.015);

        (frame, Clock.CurTickAt(frame.Tick)).ShouldBe((new ClientFrameTime(false, 4d, 0d), Served + 3d));
    }

    /// <summary>The control: past the unpause the client runs on the transport's moment and frame time, four paused ticks behind.</summary>
    [Test]
    public void Of_AFractionalTickAfterTheUnpause_RunsOnTheTransportsTime()
    {
        ClientFrameTime frame = ClientFrameTime.Of(serverPaused: false, playing: true, 8.5, 0.015);

        (frame, Clock.CurTickAt(frame.Tick)).ShouldBe((new ClientFrameTime(true, 8.5, 0.015), Served + 4.5));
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
        new[] { Clock.ClientTickAt(tick), Clock.CurTickAt(tick) }.ShouldBe([run, Served + run], 1e-9);

    /// <summary>The run clock is monotone across a pause: every step of a hundredth of a tick from 2 to 8 reads no lower than the last.</summary>
    [Test]
    public void ClientTickAt_SteppedThroughAServerPause_NeverFalls()
    {
        double last = double.MinValue;
        double fell = 0;

        for (int step = 200; step <= 800; step++)
        {
            double run = Clock.ClientTickAt(step / 100d);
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
        FrameParticles.SpriteClock(new ParticleFrame(null, (int)shown, new FreeCamera(), [], 0f, 0, false, shown, Host: Hosted.At(PausedDemo, 10)))
            .ShouldBe((Served + client) * Interval, 1e-9);

    /// <summary>
    /// The frame's own clock (B880 review 14, item 1): `ViewFrame.CurTick`, what the effect entities' frame time and
    /// curtime are taken from, holds through the pause.
    /// </summary>
    [TestCase(2.5, 2.5)]
    [TestCase(5d, 3d)]
    [TestCase(8.5, 4.5)]
    public void CurTick_AroundAServerPause_IsTheClientsClock(double shown, double client) =>
        new ViewFrame(PlayedToTheEnd(), null, null, (int)shown, shown, true, false, null, 0, 0, 0f, 0d, false, false, false) { TransportPaused = false }
            .CurTick.ShouldBe(Served + client);

    private static DemoMoments PlayedToTheEnd()
    {
        DemoMoments moments = Hosted.Build(PausedDemo);

        for (int tick = 1; tick <= 10; tick++)
        {
            moments.Run(tick, playing: true);
        }

        return moments;
    }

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
            Source = Hosted.Build(PausedDemo),
        };

        PlayTo(presenter, ClientFrameTime.Of(serverPaused: transport is >= 3d and < 7d, playing: true, transport, 0.015).Tick, (int)transport);

        presenter.BuiltFor.ShouldNotBeNull().Seconds.ShouldBe((Served + clientTick) * Interval, 1e-9);
        presenter.BuiltFor.ShouldNotBeNull().RunSeconds.ShouldBe(clientTick * Interval, 1e-9, "what a voice line is aged by");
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

    /// <summary>
    /// The HUD's `gpGlobals->curtime` is the host's, which a slam moves (B880 review 14, item 5): on <see cref="Slammed"/>
    /// the client stands on the server's 1019 at 19, the `net_Tick` at 20 sets it to the server's 995, 24 back,
    /// and the one at 35 to 1025, 6 on from 19. Before and after each slam the HUD reads the host's own curtime.
    /// </summary>
    [TestCase(19, 0f)]
    [TestCase(20, -24f)]
    [TestCase(35, 6f)]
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
    /// **One `curtime`, whichever is asked** (B1267): the host's own, which TF2's was seen to be, and the clock's that the drawing asks by tick, on each frame
    /// of a demo begun at the server's tick 1,000 and slammed twice, and of one the server paused.
    /// </summary>
    [TestCase(true, 40)]
    [TestCase(false, 10)]
    public void CurTickAt_OnEachFrameOfADemo_IsTheHostsCurTime(bool slammed, int last)
    {
        byte[] demo = slammed ? SlammedDemo : PausedDemo;

        foreach (int tick in Enumerable.Range(1, last))
        {
            DemoHost host = Hosted.At(demo, tick);

            (host.Table.ShouldNotBeNull().Clock.CurTickAt(host.DrawnTick) * host.IntervalPerTick).ShouldBe(host.CurTime, 1e-4, $"at {tick}");
        }
    }

    /// <summary>
    /// **A panel tells a seek by the run clock** (B880 review 15, item 3): across the slam's back-step at 20 the HUD's
    /// <c>HudState.SeekClock</c> runs on a tick where curtime steps 24 back — so no panel resets, re-arms its throttle or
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
        ((at.CurTime - before.CurTime) / interval).ShouldBe(-24f, 1e-3f);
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

    private static readonly DemoMoments Slammed = Hosted.Build(SlammedDemo);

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

        ((HudStates.For(Hosted.At(PausedDemo, tick)).CurTime - from) / Interval).ShouldBe((float)ticksFrom2, 1e-3f);
    }

    /// <summary>
    /// The viewer's own pause (B399): no frame time, and the whole tick — `IsPaused` (<c>0x1800a47c0</c>) is true under
    /// `demo_pause` too, so `insimulation` is set and `GetTime` drops the remainder (B880 review 14, item 8).
    /// </summary>
    [Test]
    public void Of_TheViewersOwnPause_StopsTheFrameTimeAndDrawsTheWholeTick()
    {
        ClientFrameTime frame = ClientFrameTime.Of(serverPaused: false, playing: false, 8.5, 0.015);

        (frame, Clock.CurTickAt(frame.Tick)).ShouldBe((new ClientFrameTime(false, 8d, 0d), Served + 4d));
    }
}
