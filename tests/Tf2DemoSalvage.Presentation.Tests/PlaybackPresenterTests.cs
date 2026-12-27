using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// Playback: what the transport controls mean, and where the demo has got to.
/// </summary>
/// <remarks>
/// **Every rule tested here was written from a bug and none of them had a test**, because the logic
/// lived in `MainForm` entangled with a WinForms control and a real `Stopwatch`. Reaching it needed
/// a form, a message pump and the desktop lock; so it was never reached.
///
/// That is the concrete claim D54 made when MVP was chosen over MVVM, and this file is it being
/// collected: no window, no STA thread, no `run-exclusive.ps1`, and the whole suite runs in
/// milliseconds on any machine including the Linux measurement boxes.
/// </remarks>
public sealed class PlaybackPresenterTests
{
    /// <summary>A clock over a demo with a known length.</summary>
    /// <remarks>
    /// 0.015 s per tick is <c>DEFAULT_TICK_INTERVAL</c> from Valve's <c>const.h</c>, so a second of
    /// real time is 66.67 ticks and the arithmetic below is the engine's rather than invented.
    /// </remarks>
    private static PlaybackClock Clock(int lastTick = 1000) =>
        new(PlaybackClock.DefaultIntervalPerTick, lastTick);

    [Test]
    public void Position_WithNoDemoOpen_IsNull()
    {
        // **Null rather than zero.** Zero is a real tick — the start of a demo — so a presenter with
        // nothing loaded must not claim playback is sitting at the beginning of something.
        new PlaybackPresenter(new FakePlaybackView(), new FakeElapsedTime()).Position.ShouldBeNull();
    }

    [Test]
    public void Seek_ThenPosition_ReportsWhereItWent()
    {
        // **These exist so nobody else holds the clock.** `MainForm` kept its own `PlaybackClock?`
        // — the same object this already had — and asked it directly. Two references to one piece
        // of state is how two answers to one question appear.
        (PlaybackPresenter presenter, _, _) = Wired(lastTick: 1000);

        presenter.Seek(400);

        presenter.Position.ShouldBe(400d);
    }

    [Test]
    public void Seek_PastTheEnd_IsClampedByTheClockRatherThanTheCaller()
    {
        // The clock knows the demo's length; a caller does not. Clamping here rather than at every
        // call site is the difference between one rule and a rule per caller.
        (PlaybackPresenter presenter, _, _) = Wired(lastTick: 1000);

        presenter.Seek(999_999);

        presenter.Position.ShouldBe(1000d);
    }

    [Test]
    public void Seek_WithNoDemoOpen_DoesNothingRatherThanThrowing()
    {
        // A seek before a demo is loaded is ordinary — a launch option asks for one.
        PlaybackPresenter presenter = new(new FakePlaybackView(), new FakeElapsedTime());

        Should.NotThrow(() => presenter.Seek(400));
        presenter.Position.ShouldBeNull();
    }

    /// <remarks>**A jump is a seek or a scrub, never a played frame** (D221): only `demo_gototick` skips in the engine.</remarks>
    /// <remarks>A load is a jump too, so a jiggle bone held across it re-seeds (D279 review 5, GLM).</remarks>
    [Test]
    public void Jumps_ALoad_CountsOne()
    {
        (PlaybackPresenter presenter, _, _) = Wired(lastTick: 1000);
        int before = presenter.Jumps;

        presenter.Load(Clock(500));

        presenter.Jumps.ShouldBe(before + 1);
    }

    /// <summary>
    /// TF2 reads a demo from its start for a load and for a way back, by a seek or a scrub, and reads on for a way forward (B1071). To the tick it
    /// stands at is neither.
    /// </summary>
    [Test]
    public void Readings_ByEachMove_CountsALoadAndEachWayBack()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, _) = Wired(lastTick: 1000);
        int first = presenter.Readings;
        List<int> read = [];

        presenter.Seek(400);
        Note();
        view.Scrub(600);
        Note();
        view.Scrub(600);
        Note();
        view.Scrub(500);
        Note();
        presenter.Seek(499);
        Note();
        presenter.Load(Clock(500));
        Note();

        read.ShouldBe([0, 0, 0, 1, 2, 3]);

        void Note() => read.Add(presenter.Readings - first);
    }

    /// <summary>A clock part of the way into a tick stands at that tick: asked for again, it is no way back (B1071 review 2).</summary>
    [Test]
    public void Readings_ASeekToTheTickPlayedInto_CountsNone()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired(lastTick: 1000);
        view.PressPlayPause(true);
        time.Seconds = 0.1;
        presenter.Advance();
        double at = presenter.Position.ShouldNotBeNull();
        (at % 1d).ShouldBeGreaterThan(0d, "the control: between two ticks");
        int before = presenter.Readings;

        presenter.Seek((int)at);
        presenter.Readings.ShouldBe(before);

        presenter.Seek((int)at - 1);
        presenter.Readings.ShouldBe(before + 1);
    }

    [Test]
    public void Jumps_ASeekAgainstAPlayedFrame_CountsOnlyTheSeek()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired(lastTick: 1000);
        int before = presenter.Jumps;

        view.PressPlayPause(true);
        time.Seconds = 0.1;
        presenter.Advance();
        presenter.Jumps.ShouldBe(before, "a played frame is no jump");

        presenter.Seek(400);
        presenter.Jumps.ShouldBe(before + 1);
    }

    [Test]
    public void Advance_WhilePaused_DoesNothing()
    {
        // The host calls Advance every frame without asking whether anything is playing, so this is
        // the common case rather than an edge one.
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        time.Seconds = 1.0;
        presenter.Advance();

        view.ShownTicks.ShouldBeEmpty();
    }

    /// <summary>Playing, the scrubber is redrawn ten times a second and told every tick; the first paused frame redraws it.</summary>
    [Test]
    public void Advance_WhilePlaying_RedrawsTheScrubberEveryTenthOfASecondAndAtAPause()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);

        for (int frame = 0; frame < 9; frame++)
        {
            time.Seconds = 0.015;    // exactly one tick
            presenter.Advance();
        }

        view.ShownTicks.ShouldBe([1, 2, 3, 4, 5, 6, 7, 8, 9]);
        view.DrawnTicks.ShouldBe([0, 7], "the load, then the seven ticks that fill the first 0.1 s");
        view.CurrentTick.ShouldBe(9, "what the frame reads is never late");

        view.PressPlayPause(false);
        presenter.Advance();
        presenter.Advance();

        view.DrawnTicks.ShouldBe([0, 7, 9]);
    }

    [Test]
    public void Advance_WhilePlaying_MovesTheClockByTheElapsedTime()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        time.Seconds = 0.015;    // exactly one tick
        presenter.Advance();

        view.LastShownTick.ShouldBe(1);
    }

    /// <remarks>
    /// **The ticks a frame moved over are its host ticks, each a `Cbuf_Execute`** (B832; `_Host_RunFrame_Input`,
    /// `engine.dll` build 1007 FUN_1801a74d0): 0.05 seconds at 0.015 a tick crosses three, and a paused frame none. The
    /// control: the same time paused moves nothing.
    /// </remarks>
    [TestCase(true, 3)]
    [TestCase(false, 0)]
    public void Advance_AFrameOfThreeTicks_RunsTheConsoleBeforeEach(bool playing, int ticks)
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();
        int called = 0;

        view.PressPlayPause(playing);
        time.Seconds = 0.05;
        presenter.Advance(_ => called++);

        called.ShouldBe(ticks);
    }

    /// <remarks>
    /// **Each console call is told the tick the clock is on, before it moves** (B832 review 1, Fable): three ticks of time
    /// call three times, at ticks 0, 1 and 2, and reach tick 3.
    /// </remarks>
    [Test]
    public void Advance_AFrameOfExactlyThreeTicks_RunsTheConsoleThreeTimes()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();
        int called = 0;

        view.PressPlayPause(true);
        time.Seconds = 3 * (double)0.015f;
        List<int> ticks = [];
        presenter.Advance(tick =>
        {
            called++;
            ticks.Add(tick);
        });

        ticks.ShouldBe([0, 1, 2], "each call is told the tick the clock is on, before it moves");

        called.ShouldBe(3);
        view.LastShownTick.ShouldBe(3);
    }

    /// <remarks>
    /// **The console runs before each tick, and a pause it makes stops the clock on the tick reached** (B838): `_Host_RunFrame`
    /// (`engine.dll` build 1007 FUN_1801a5eb0) runs `_Host_RunFrame_Input`'s `Cbuf_Execute` before each host tick's client
    /// step. A command that pauses before the third tick of 0.05 seconds leaves the demo on tick 2. The control: run
    /// nothing, and it reaches tick 3, the callback called three times.
    /// </remarks>
    [TestCase(99, 3, 3)]
    [TestCase(3, 2, 3)]
    public void Advance_ACommandThatPausesBeforeATick_StopsOnTheTickReached(int pauseAt, int shown, int calls)
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();
        int called = 0;

        view.PressPlayPause(true);
        time.Seconds = 0.05;
        presenter.Advance(_ =>
        {
            if (++called == pauseAt)
            {
                view.Playing = false;
            }
        });

        called.ShouldBe(calls);
        view.LastShownTick.ShouldBe(shown);

        // The frame a command paused in redraws the scrubber, which no paused frame after it does.
        view.DrawnTicks[^1].ShouldBe(view.Playing ? 0 : shown);
    }

    /// <remarks>
    /// **A speed the console sets inside a frame times the next frame** (B832 review 2, Sonnet): `_Host_RunFrame`
    /// (`engine.dll` build 1007 FUN_1801a5eb0) counts the frame's host ticks before its loop, so 0.045 seconds runs three
    /// ticks at 1x though the first one's console doubled the speed, and the console runs before each of the three. The
    /// next frame of 0.015 seconds plays two at 2x. Read at once, the doubled speed would have reached tick 6.
    /// </remarks>
    [Test]
    public void Advance_ASpeedSetBeforeTheFirstTick_TimesTheNextFrame()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();
        int called = 0;

        view.PressPlayPause(true);
        time.Seconds = 3 * (double)0.015f;
        presenter.Advance(_ =>
        {
            if (++called == 1)
            {
                view.ChooseSpeed(2f);
            }
        });

        called.ShouldBe(3);
        view.LastShownTick.ShouldBe(3);

        time.Seconds = 0.015f;
        presenter.Advance();
        view.LastShownTick.ShouldBe(5, "the doubled speed holds for the next frame");
    }

    /// <remarks>
    /// **A frame that reaches the end stops there, whatever speed a command inside it set** (B832 review 3, Sonnet): the
    /// frame played towards the end at its own speed, so a `demo_timescale 0` from its console does not leave playback
    /// claiming to play at the last tick.
    /// </remarks>
    [Test]
    public void Advance_AFrameThatReachesTheEndWithASpeedSetToZero_Stops()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired(lastTick: 3);
        bool set = false;

        view.PressPlayPause(true);
        time.Seconds = 0.1;
        presenter.Advance(_ =>
        {
            if (!set)
            {
                set = true;
                view.ChooseSpeed(0f);
            }
        });

        view.LastShownTick.ShouldBe(3);
        view.Playing.ShouldBeFalse();
    }

    /// <remarks>
    /// **A frame a rounding error short of the next tick reaches it, the console run before it** (B832 review 2, Fable,
    /// Sonnet): half a tick in, a frame of the other half less 1e-12 seconds counts as reaching tick 1.
    /// </remarks>
    [Test]
    public void Advance_AFrameARoundingErrorShortOfATick_ReachesIt()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();
        int called = 0;

        view.PressPlayPause(true);
        time.Seconds = 0.5 * 0.015f;
        presenter.Advance();
        double rest = (1 - presenter.Position!.Value) * 0.015f;

        time.Seconds = rest - 1e-12;
        presenter.Advance(_ => called++);

        called.ShouldBe(1);
        view.LastShownTick.ShouldBe(1);
    }

    /// <remarks>A skip's frames spend no playback time (B708): the frame after its landing moves by that frame, not the walk.</remarks>
    [Test]
    public void HoldClock_WhilePlaying_RestartsTheElapsedTime()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        int restarts = time.Restarts;

        presenter.HoldClock();

        time.Restarts.ShouldBe(restarts + 1);
    }

    [Test]
    public void Advance_AStallLongerThanTheCap_IsClampedRatherThanTeleporting()
    {
        // **A stall is not elapsed playback time.** Loading a map or dragging the window by its
        // title bar stops the loop; handing that whole gap to the clock jumps the demo by however
        // long the hitch was. Ten seconds of stall must advance 100 ms of playback, not ten
        // seconds' worth.
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        time.Seconds = 10.0;
        presenter.Advance();

        int capped = (int)(PlaybackPresenter.MaximumFrameSeconds / PlaybackClock.DefaultIntervalPerTick);

        view.LastShownTick.ShouldBe(capped, "100 ms at 0.015 s a tick is 6 ticks");
        view.LastShownTick.ShouldBeLessThan(
            100, "and nowhere near the 666 ticks ten seconds would have been");
    }

    [Test]
    public void Advance_ZeroElapsed_DoesNotRestartTheClock()
    {
        // Restarting on a zero-length frame would discard the fraction accumulating toward the next
        // tick, so a fast enough loop would never advance at all — the position would be reset just
        // before it crossed.
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        int restartsAfterPlay = time.Restarts;

        time.Seconds = 0;
        presenter.Advance();

        time.Restarts.ShouldBe(restartsAfterPlay);
        view.ShownTicks.ShouldBeEmpty();
    }

    [Test]
    public void PlayPause_Starting_RestartsTheElapsedClock()
    {
        // **Real time passed while paused is not playback time.** Without this the first frame
        // after resuming feeds the whole pause into the clock and the demo jumps forward by however
        // long the user spent reading the map.
        (_, FakePlaybackView view, FakeElapsedTime time) = Wired();

        time.Seconds = 45.0;    // the user was paused for three quarters of a minute
        view.PressPlayPause(true);

        time.Restarts.ShouldBe(1);
        time.Seconds.ShouldBe(0, "the pause is discarded rather than carried in");
    }

    /// <remarks>
    /// **`demo_togglepause` pauses while playing and plays while paused** (B825): one press each way, and a paused clock
    /// does not move. The control: the tick a played frame moves to, which the pause must stop.
    /// </remarks>
    [Test]
    public void TogglePause_PlayingThenPaused_PausesThenPlaysAgain()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();
        view.PressPlayPause(true);

        presenter.TogglePause();
        view.Playing.ShouldBeFalse("the first press pauses");
        time.Seconds = 0.015;
        presenter.Advance();
        view.ShownTicks.ShouldBeEmpty("a paused clock does not move");

        presenter.TogglePause();
        view.Playing.ShouldBeTrue("the second press plays");
        time.Seconds = 0.015;
        presenter.Advance();
        view.LastShownTick.ShouldBe(1, "the control: a playing clock moves a tick");
    }

    [Test]
    public void PlayPause_Stopping_ResetsTheElapsedClock()
    {
        (_, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        view.PressPlayPause(false);

        time.Resets.ShouldBeGreaterThan(0);
    }

    [Test]
    public void Speed_ChangedWhilePlaying_RestartsSoTheStraddlingFrameIsNotRescaled()
    {
        // The frame in progress was measured at the old speed; counting it at the new one applies a
        // rate to time that never elapsed under it.
        (_, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        int before = time.Restarts;

        view.ChooseSpeed(2f);

        time.Restarts.ShouldBe(before + 1);
    }

    [Test]
    public void Speed_ChangedWhilePaused_DoesNotRestart()
    {
        // **The control for the test above**, and without it "restarts on speed change" and
        // "restarts on everything" are the same observation. Nothing is elapsing while paused, so
        // there is nothing to discard.
        (_, FakePlaybackView view, FakeElapsedTime time) = Wired();

        int before = time.Restarts;
        view.ChooseSpeed(2f);

        time.Restarts.ShouldBe(before);
    }

    [Test]
    public void Advance_AtDoubleSpeed_ScalesElapsedTimeRatherThanTheTickRate()
    {
        // Valve's own replay editor multiplies elapsed by host_timescale
        // (replayperformanceeditor.cpp). Scaling the RATE instead would move the current position
        // the instant the speed changed, because the position is measured in ticks.
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        view.ChooseSpeed(2f);

        view.ShownTicks.ShouldBeEmpty("changing speed alone must not move the position");

        time.Seconds = 0.015;
        presenter.Advance();

        view.LastShownTick.ShouldBe(2, "one tick of real time at double speed is two ticks");
    }

    [Test]
    public void Advance_ReachingTheEnd_StopsPlaying()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired(lastTick: 10);

        view.PressPlayPause(true);

        for (int frame = 0; frame < 20; frame++)
        {
            time.Seconds = PlaybackPresenter.MaximumFrameSeconds;
            presenter.Advance();
        }

        view.Playing.ShouldBeFalse();
        view.LastShownTick.ShouldBe(10);
    }

    /// <remarks>
    /// **Playback ends when the host reads `dem_stop`, not at the clock's last tick** (B937; `CDemoPlayer::ReadPacket`'s
    /// stop case calls `StopPlayback`, engine-2011 `0x100c88c1`): past the last tick it plays on until the host has stopped.
    /// </remarks>
    [Test]
    public void Advance_PastTheLastTickUntilTheHostStops_KeepsPlaying()
    {
        FakePlaybackView view = new();
        FakeElapsedTime time = new();
        PlaybackPresenter presenter = new(view, time);
        bool stopped = false;
        presenter.Load(new PlaybackClock(0.015f, 10, () => stopped));
        view.PressPlayPause(true);

        for (int frame = 0; frame < 3; frame++)
        {
            time.Seconds = PlaybackPresenter.MaximumFrameSeconds;
            presenter.Advance();
        }

        view.Playing.ShouldBeTrue("past the last tick, the host has not stopped");
        presenter.Position.ShouldNotBeNull().ShouldBeGreaterThan(10);

        stopped = true;
        time.Seconds = PlaybackPresenter.MaximumFrameSeconds;
        presenter.Advance();

        view.Playing.ShouldBeFalse();
    }

    [Test]
    public void Advance_ReachingTheStartInReverse_AlsoStopsPlaying()
    {
        // **Stopping only at the end leaves reverse playback spinning against tick zero**, still
        // claiming to play. The forward case alone cannot catch that, which is why both directions
        // are tested rather than one.
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired(lastTick: 100);

        view.Scrub(50);
        view.PressPlayPause(true);
        view.ChooseSpeed(-1f);

        for (int frame = 0; frame < 40; frame++)
        {
            time.Seconds = PlaybackPresenter.MaximumFrameSeconds;
            presenter.Advance();
        }

        view.Playing.ShouldBeFalse();
        view.LastShownTick.ShouldBe(0);
    }

    /// <summary>
    /// **Reverse play is running only while playing at a negative speed** (D276: what the overlay's cheap HUD reset keys on):
    /// paused at -1 it is not, playing at -1 it is, playing at 1 it is not, and it ends at the start, where playback stops.
    /// </summary>
    [Test]
    public void Reversing_PlayingAtANegativeSpeed_IsTrueUntilPausedForwardOrAtTheStart()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired(lastTick: 100);

        view.Scrub(2);
        view.ChooseSpeed(-1f);
        bool paused = presenter.Reversing;

        view.PressPlayPause(true);
        bool playing = presenter.Reversing;

        view.ChooseSpeed(1f);
        bool forwards = presenter.Reversing;

        view.ChooseSpeed(-1f);
        time.Seconds = PlaybackPresenter.MaximumFrameSeconds;
        presenter.Advance();

        paused.ShouldBeFalse();
        playing.ShouldBeTrue();
        forwards.ShouldBeFalse();
        view.LastShownTick.ShouldBe(0, "the control: the frame reached the start");
        presenter.Reversing.ShouldBeFalse();
    }

    [Test]
    public void Scrub_ToATick_SeeksTheClockAndReportsTheMomentWithoutPlaying()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, _) = Wired();

        List<double> moments = [];
        presenter.MomentChanged += (_, e) => moments.Add(e.Position);

        view.Scrub(400);

        moments.ShouldBe([400.0]);
        view.Playing.ShouldBeFalse("scrubbing does not start playback");
    }

    [Test]
    public void MomentChanged_WhilePlaying_CarriesTheFractionNotTheWholeTick()
    {
        // **Truncating here snaps every pose to the last packet** and makes the interpolation layer
        // a no-op that still passes all of its own tests. Half a tick must arrive as 0.5, not 0.
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        List<double> moments = [];
        presenter.MomentChanged += (_, e) => moments.Add(e.Position);

        view.PressPlayPause(true);
        time.Seconds = PlaybackClock.DefaultIntervalPerTick / 2;
        presenter.Advance();

        moments.Count.ShouldBe(1);
        moments[0].ShouldBe(0.5, 0.0001);
        ((int)moments[0]).ShouldBe(0, "and the whole tick is still zero, so a truncating reader sees nothing");
    }

    [Test]
    public void Advance_WithNoDemoLoaded_DoesNothing()
    {
        FakePlaybackView view = new();
        FakeElapsedTime time = new();
        PlaybackPresenter presenter = new(view, time);

        presenter.HasDemo.ShouldBeFalse();

        view.PressPlayPause(true);
        time.Seconds = 1.0;
        presenter.Advance();

        view.ShownTicks.ShouldBeEmpty();
    }

    [Test]
    public void Load_ANewDemo_StopsPlaybackAndShowsItsFirstTick()
    {
        (_, FakePlaybackView view, FakeElapsedTime time) = Wired();

        view.PressPlayPause(true);
        view.ShownTicks.Clear();

        PlaybackPresenter presenter = new(view, time);
        presenter.Load(Clock());

        view.Playing.ShouldBeFalse("a freshly loaded demo is not running");
        view.ShownTicks.ShouldBe([0]);
    }

    [Test]
    public void Constructor_ANullArgument_Throws()
    {
        Should.Throw<ArgumentNullException>(() => new PlaybackPresenter(null!, new FakeElapsedTime()));
        Should.Throw<ArgumentNullException>(() => new PlaybackPresenter(new FakePlaybackView(), null!));
    }

    /// <summary>A presenter wired to a fake view and a controllable clock, with a demo loaded.</summary>
    /// <summary>
    /// Setting the view's flag does not start playback; only telling the presenter does.
    /// </summary>
    /// <remarks>
    /// **The regression this pins shipped and the owner lived with it:** *"the ui says its playing
    /// but the demo is not actually playing, no ticks go by, i have to 'pause' which does nothing
    /// then hit play again to get it started"*.
    ///
    /// The cause is a correct decision meeting a caller that did not know about it.
    /// `TransportBar.Playing`'s setter deliberately does NOT raise `PlayPauseToggled`, because the
    /// presenter assigns it when playback reaches an end and a raising setter made the presenter
    /// re-enter its own handler. So assigning the property is not "start playing" — it is "show
    /// that we are playing" — and the elapsed clock, which only `OnPlayPauseToggled` starts, stayed
    /// stopped. `Advance` then returns on a non-positive elapsed for ever.
    ///
    /// **The first half of this test is the state the bug produced** and must keep failing to
    /// advance: a caller that only sets the flag gets nothing, which is the contract the setter's
    /// own remarks describe. The second half is what a caller is supposed to do instead.
    ///
    /// The comment in `MainForm` says this exact fault was found and fixed once before — *"the
    /// button showed playing while no time was fed to a clock that did not exist, and the demo sat
    /// still until the user paused and played again"* — and it came back, because nothing tested it.
    /// The owner: *"idk when it regressed, we dont actually check playback in the ui tests"*.
    /// </remarks>
    [Test]
    public void Play_RatherThanAssigningTheFlag_IsWhatStartsTheClock()
    {
        (PlaybackPresenter presenter, FakePlaybackView view, FakeElapsedTime time) = Wired();

        // What the autoplay path used to do: set the flag, which relabels the button and tells the
        // presenter nothing.
        view.Playing = true;
        time.Seconds = 0.5d;

        presenter.Advance();

        view.LastShownTick.ShouldBe(
            -1,
            "assigning the flag is a display change, so nothing has been fed to the clock");

        // What it must do instead.
        presenter.Play();

        time.Seconds = 0.5d;
        presenter.Advance();

        view.Playing.ShouldBeTrue();
        view.LastShownTick.ShouldBeGreaterThan(0, "half a second of a demo is some ticks");
    }

    /// <summary>Playing a presenter with no demo loaded does nothing rather than throwing.</summary>
    /// <remarks>
    /// The startup path calls this before it is certain a demo was decoded — a file with no
    /// schema still opens and still has a length — so "no clock" is an ordinary state here rather
    /// than a caller's mistake.
    /// </remarks>
    [Test]
    public void Play_WithNoDemoLoaded_DoesNothing()
    {
        FakePlaybackView view = new();
        FakeElapsedTime time = new();
        PlaybackPresenter presenter = new(view, time);

        Should.NotThrow(presenter.Play);

        view.Playing.ShouldBeFalse("there is nothing to play");
        time.Restarts.ShouldBe(0);
    }

    private static (PlaybackPresenter Presenter, FakePlaybackView View, FakeElapsedTime Time) Wired(
        int lastTick = 1000)
    {
        FakePlaybackView view = new();
        FakeElapsedTime time = new();
        PlaybackPresenter presenter = new(view, time);

        presenter.Load(Clock(lastTick));
        view.ShownTicks.Clear();

        return (presenter, view, time);
    }
}
