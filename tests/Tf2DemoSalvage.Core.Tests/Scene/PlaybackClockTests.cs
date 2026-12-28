using System;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// Turning elapsed real time into demo ticks.
/// </summary>
/// <remarks>
/// **The rate comes from the demo and is never assumed.** TF2's usual interval is 0.015 — 66 ticks
/// a second — but it is a server setting: a box left at its default runs 33. That is a property of
/// how the server was set up, not of when the demo was made, so it cannot be inferred from the
/// protocol or the date.
///
/// Pure arithmetic, deliberately: a clock driven by a UI timer can only be tested by waiting, and
/// waiting in a test is the thing this project bans. Feed it elapsed seconds and it says which tick
/// to show.
/// </remarks>
public sealed class PlaybackClockTests
{
    [Test]
    public void Advance_AtOneSecond_MovesOneSecondOfTicks()
    {
        // 0.015 seconds a tick is 66.67 a second, so a second of real time is 66 whole ticks and a
        // fraction that must not be thrown away - see the accumulation test below.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100_000);

        clock.Advance(1.0);

        clock.Tick.ShouldBe(66);
    }

    /// <summary>
    /// At the cap half a tick past the last, a host that has not stopped leaves no tick to cross, so a frame runs no host
    /// tick there rather than one per tick's worth of its time (B937 review 2, Gemini). The control: on the last tick
    /// there is a whole one to go. Half, so that no frame is moved onto a tick the demo has not (B954).
    /// </summary>
    [Test]
    public void SecondsToNextTick_AtTheCapBeforeTheHostStops_IsInfinite()
    {
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 10, stopped: static () => false);

        clock.Seek(10);
        clock.SecondsToNextTick(1.0).ShouldBe(0.015, 1e-9);

        clock.Advance(1.0);
        clock.Position.ShouldBe(10.5);
        clock.SecondsToNextTick(1.0).ShouldBe(double.PositiveInfinity);
    }

    /// <remarks>
    /// **The next whole tick is a quarter tick off, at the scale's speed, either way it travels** (B838): at 0.25 forward
    /// three quarters remain, 0.75 of 0.02 s at double speed; backward the quarter behind it, at half speed. Stepping lands on
    /// that tick exactly. At an end it travels towards, there is none.
    /// </remarks>
    [TestCase(2.0, 0.0075, 1.0)]
    [TestCase(-0.5, 0.01, 0.0)]
    public void SecondsToNextTick_AQuarterIntoATick_IsTheRestOfItAtTheScale(double scale, double seconds, double stepped)
    {
        PlaybackClock clock = new(intervalPerTick: 0.02f, lastTick: 100) { TimeScale = 1.0 };
        clock.Advance(0.005);
        clock.Position.ShouldBe(0.25, 1e-6, "the control: a quarter tick in");
        clock.SecondsToNextTick(scale).ShouldBe(seconds, 1e-9);
        clock.StepToNextTick(scale);

        clock.Position.ShouldBe(stepped);
    }

    [Test]
    public void SecondsToNextTick_AtTheEndPlayingForward_IsInfinite()
    {
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 10);
        clock.Seek(10);

        clock.SecondsToNextTick(1.0).ShouldBe(double.PositiveInfinity);
        clock.SecondsToNextTick(0.0).ShouldBe(double.PositiveInfinity, "stopped, it reaches no tick");
    }

    [Test]
    public void Advance_AtThirtyThreeTick_MovesHalfAsFar()
    {
        // **The case that a hardcoded 66.67 gets wrong**, and it is not hypothetical: a server left
        // at its default runs 33, which is a setup difference rather than an era one. Replayed at
        // 66 such a demo plays at double speed, and that looks like a fast server rather than a
        // bug.
        PlaybackClock clock = new(intervalPerTick: 0.030f, lastTick: 100_000);

        clock.Advance(1.0);

        clock.Tick.ShouldBe(33);
    }

    [Test]
    public void Advance_InSmallSteps_DoesNotLoseTheRemainder()
    {
        // **A frame is not a tick, and the leftover is where drift comes from.** At 60 frames a
        // second each frame is 0.0167 seconds, which is 1.11 ticks; truncating each frame loses
        // 0.11 of a tick sixty times a second and the demo runs ten per cent slow. The clock keeps
        // a fractional position for exactly this.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100_000);

        for (int frame = 0; frame < 60; frame++)
        {
            clock.Advance(1.0 / 60.0);
        }

        clock.Tick.ShouldBe(66, "one second of frames is one second of ticks");
    }

    [Test]
    public void Advance_AtHalfSpeed_MovesHalfAsFar()
    {
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100_000) { TimeScale = 0.5 };

        clock.Advance(1.0);

        clock.Tick.ShouldBe(33);
    }

    [Test]
    public void Advance_PastTheLastTick_StopsAtTheEndRatherThanRunningPast()
    {
        // The scrub bar's maximum is the last tick, and a clock that walked past it would ask the
        // demo for frames that do not exist - which answers with the last one anyway, so the
        // demo would appear to freeze while still claiming to play.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100);

        clock.Advance(10.0);

        clock.Tick.ShouldBe(100);
        clock.AtEnd.ShouldBeTrue();
    }

    /// <remarks>
    /// **The engine plays until `dem_stop`, not to a count** (B937): `CDemoPlayer::ReadPacket`'s stop case calls
    /// `StopPlayback` (engine-2011 `0x100c88c1`, `FUN_100c7d40`), and nothing reads the header's tick count to end playback.
    /// A clock given the host's stop runs past its last tick until the host has read it.
    /// </remarks>
    [Test]
    public void AtEnd_PastTheLastTickBeforeTheHostStops_IsNotReachedUntilItStops()
    {
        bool stopped = false;
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100, () => stopped);

        clock.Advance(1.50375);

        clock.Position.ShouldBe(100.25, 1e-4, "playing on past the last tick");
        clock.AtEnd.ShouldBeFalse();
        clock.SecondsToNextTick(1.0).ShouldBeLessThan(double.PositiveInfinity);
        clock.Advance(1.0);
        clock.Position.ShouldBe(100.5, "at most half a tick past it, while the host has yet to stop");

        stopped = true;

        clock.AtEnd.ShouldBeTrue();
    }

    [Test]
    public void Advance_ForwardAfterTheHostStopped_StaysPut()
    {
        bool stopped = false;
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100, () => stopped);
        clock.Advance(1.5075);
        stopped = true;
        double end = clock.Position;

        clock.Advance(0.1);

        clock.Position.ShouldBe(end);
        clock.Advance(0.015, -1.0);
        clock.Position.ShouldBe(end - 1, 1e-6, "the control: reverse still moves");
    }

    [Test]
    public void AtEnd_ASeekBackFromAStoppedHost_IsNotReached()
    {
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100, () => true);

        clock.Seek(50);

        clock.AtEnd.ShouldBeFalse("the host's stop is the old host's until the seek's replay");
    }

    [Test]
    public void Seek_WithARemainderPending_MovesWithoutCarryingIt()
    {
        // Scrubbing sets the position outright. A leftover fraction from before the seek would make
        // the first tick after it arrive early, which is a subtle wrongness that only shows up as
        // playback that does not line up with the scrub bar.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100_000);

        clock.Advance(0.014);
        clock.Seek(5_000);

        clock.Tick.ShouldBe(5_000);

        clock.Advance(0.014);

        clock.Tick.ShouldBe(5_000, "less than one tick of time has passed since the seek");
    }

    [Test]
    public void Advance_ANegativeTimeScale_PlaysBackwards()
    {
        // **Something the real engine cannot do.** TF2 streams a demo forward and each snapshot is
        // a delta against the last, so there is nothing to step back into - the engine would have
        // to replay from the start to show the previous second. This project decodes the whole
        // demo into absolute positions first, which makes running it backwards no harder than
        // running it forwards.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100_000);

        clock.Seek(1_000);
        clock.TimeScale = -1.0;
        clock.Advance(1.0);

        // 1000 minus 66.67 is 933.33, and the position floors the same way going backwards as
        // forwards - the tick that has occurred, not the one being approached.
        clock.Tick.ShouldBe(933, "a second of reverse is a second of ticks back");
    }

    [Test]
    public void Advance_ReversingPastTheStart_StopsRatherThanGoingNegative()
    {
        // The scrub bar's minimum is zero and a negative tick has no frame. Clamping here means
        // reverse simply stops, the way forward playback stops at the end.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100_000);

        clock.Seek(10);
        clock.TimeScale = -4.0;
        clock.Advance(1.0);

        clock.Tick.ShouldBe(0);
        clock.AtStart.ShouldBeTrue();
    }

    [Test]
    public void AtEnd_WhileReversing_IsNotReached()
    {
        // The control for the pair above: a clock that reported AtEnd on any clamp would stop
        // reverse playback the instant it started, since both ends share the clamping code.
        PlaybackClock clock = new(intervalPerTick: 0.015f, lastTick: 100);

        clock.Seek(100);
        clock.AtEnd.ShouldBeTrue();

        clock.TimeScale = -1.0;
        clock.Advance(0.5);

        clock.AtEnd.ShouldBeFalse("reversing away from the end is no longer at it");
        clock.AtStart.ShouldBeFalse();
    }

    [Test]
    public void Constructor_AnIntervalOfZero_FallsBackToTheEngineDefault()
    {
        // **A demo with no svc_ServerInfo still has to play.** DEFAULT_TICK_INTERVAL from Valve's
        // const.h is 0.015, and choosing it here rather than inside the demo keeps the reader
        // honest about what the demo actually said.
        PlaybackClock clock = new(intervalPerTick: 0f, lastTick: 100_000);

        clock.Advance(1.0);

        clock.Tick.ShouldBe(66);
    }
}
