using System;
using System.Diagnostics;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// Drives playback: what the transport controls mean, and where the demo has got to.
/// </summary>
/// <remarks>
/// **Lifted out of `MainForm` on 2026-08-22 (D62), where it was four methods and three fields
/// entangled with a WinForms control.** None of it could be tested without constructing a form and
/// a real `Stopwatch`, which is why behaviour this careful had no tests at all — every rule below
/// was written from a bug and none of them was pinned.
///
/// **The stopwatch discipline is the whole of the difficulty**, and it is three separate rules:
///
/// - **Starting play restarts the clock.** Real time passed while paused is not playback time, and
///   feeding it in on the first tick jumps the demo forward by however long the user was reading
///   the map.
/// - **Pausing resets it**, so the same gap cannot be collected while stopped.
/// - **Changing speed restarts it, but only while playing**, so the frame straddling the change is
///   not counted at the new speed.
///
/// **A stall is not elapsed playback time**, either. Loading a map or dragging the window by its
/// title bar stops the loop for a while, and handing that whole gap to the clock teleports the demo.
/// Capping the step turns a hitch into a brief slowdown, which is what an engine does with its
/// frame time.
/// </remarks>
public sealed class PlaybackPresenter
{
    /// <summary>Longest step handed to the clock in one frame.</summary>
    /// <remarks>
    /// 100 ms, the engine's: `Host_FilterTime` (engine.dll x64 `0x1801a1920`) caps a demo playback
    /// frame at a tenth of a second times the timescales, which is this cap applied before the
    /// speed for any speed above zero (B931). A hitch becomes a slowdown rather than a jump.
    /// </remarks>
    public const double MaximumFrameSeconds = 0.1;

    /// <summary>Seconds of playing between two redraws of the scrubber and its readout.</summary>
    /// <remarks>
    /// Two window controls repainted on every one of 66 ticks a second cost near half a millisecond a frame, for a thumb
    /// that moves less than a pixel. A pause, a load and a scrub draw at once.
    /// </remarks>
    public const double DrawnTickSeconds = 0.1;

    private readonly IPlaybackView _view;
    private readonly IElapsedTime _elapsed;

    private PlaybackClock? _clock;

    /// <summary>Whether the moment last shown by <see cref="Advance"/> was shown playing, so a pause shows it again.</summary>
    private bool _shownPlaying;

    /// <summary>Seconds played since the scrubber was last redrawn.</summary>
    private double _sinceDrawn;

    /// <summary>Wires a presenter to its view.</summary>
    /// <param name="view">The transport controls.</param>
    /// <param name="elapsed">Where real time comes from; a stopwatch in production.</param>
    /// <exception cref="ArgumentNullException">Either argument is null.</exception>
    public PlaybackPresenter(IPlaybackView view, IElapsedTime elapsed)
    {
        ArgumentNullException.ThrowIfNull(view);
        ArgumentNullException.ThrowIfNull(elapsed);

        _view = view;
        _elapsed = elapsed;

        _view.Scrubbed += OnScrubbed;
        _view.PlayPauseToggled += OnPlayPauseToggled;
        _view.SpeedChanged += OnSpeedChanged;
    }

    /// <summary>The moment to draw, in ticks, including the fraction between them.</summary>
    /// <remarks>
    /// **The fractional position, not the whole tick.** Truncating here snaps every pose to the
    /// last packet and makes the interpolation layer a no-op that still passes all its own tests.
    /// </remarks>
    public event EventHandler<MomentEventArgs>? MomentChanged;

    /// <summary>Whether a demo is loaded and can be played.</summary>
    public bool HasDemo => _clock is not null;

    /// <summary>Whether reverse play is running: playing at a negative speed (D276's cheap HUD reset, <see cref="IReverseHudPolicy"/>).</summary>
    public bool Reversing => _view.Playing && _clock is { TimeScale: < 0d };

    /// <summary>Takes the clock for a newly loaded demo.</summary>
    /// <param name="clock">The demo's clock, or null when one is unloaded.</param>
    public void Load(PlaybackClock? clock)
    {
        _clock = clock;
        _shownPlaying = false;
        Jumps++;
        Readings++;

        _view.Playing = false;
        _elapsed.Reset();

        if (clock is not null)
        {
            _view.ShowTick(clock.Tick);
        }
    }

    /// <summary>Starts playback, as pressing Play does.</summary>
    /// <remarks>
    /// **Because assigning the view's flag is not the same thing, and the difference shipped as a
    /// bug.** `TransportBar.Playing`'s setter deliberately does not raise `PlayPauseToggled` — it
    /// would make this presenter re-enter its own handler through the control it had just updated —
    /// so setting the property relabels the button and tells the clock nothing. The elapsed timer
    /// stays stopped, `Advance` returns on a non-positive elapsed for ever, and the viewer sits at
    /// tick zero insisting it is playing.
    ///
    /// The owner met exactly that: *"the ui says its playing but the demo is not actually playing,
    /// no ticks go by, i have to 'pause' which does nothing then hit play again to get it
    /// started"*. Pause-then-play works because the button goes through the user path, which raises.
    ///
    /// **So there has to be a way to say "play" that is not a property assignment**, and it belongs
    /// here rather than in the host: the presenter owns the clock (D62), and the host cannot start
    /// one it cannot see. `MainForm` had reinvented it as an assignment, and the comment beside that
    /// assignment records the same fault being found and fixed once before.
    ///
    /// Silent when nothing is loaded, because the startup path calls it before it knows whether a
    /// demo was decoded.
    /// </remarks>
    /// <summary>Where playback currently is, in ticks, or null when no demo is open.</summary>
    /// <remarks>
    /// **Exposed so nobody else has to hold the clock** (D98 follow-up). `MainForm` kept its own
    /// `PlaybackClock?` field — the same object this already had, handed to both by
    /// `DemoSystems.Open` — which is two references to one piece of state and the usual way two
    /// answers to one question appear.
    ///
    /// **The fraction is kept**, as everywhere else: truncating to a whole tick snaps every pose to
    /// the last packet and makes the interpolation layer a no-op that still passes its own tests.
    /// </remarks>
    public double? Position => _clock?.Position;

    /// <summary>What says a frame's length is fixed, or null for never.</summary>
    internal FrameTime? Time { get; init; }

    /// <summary>
    /// The demo seconds the last frame moved on by where `host_framerate` fixes them, or null: the step times the speed, multiplied as floats, as
    /// `Host_FilterTime` multiplies them (engine.dll of 2026-12-23, <c>0x1801a4085</c>). The clock moves by the same number from where the host stands
    /// (<see cref="Drawn"/>), so the two never drift apart (B1042).
    /// </summary>
    public double? FixedStep { get; private set; }

    /// <summary>The tick the host has drawn, fraction and all, or null for no host.</summary>
    public Func<double?>? Drawn { get; set; }

    /// <summary>How near the clock, in ticks, the host is still the frame before's: farther is a seek or a stop.</summary>
    private const double SameTick = 0.001;

    /// <summary>Where a frame of a given length leaves playback, before it is played: null with no demo open.</summary>
    /// <param name="seconds">The frame's length.</param>
    /// <returns>The position, in ticks, within the demo.</returns>
    public double? PositionAfter(double seconds) => _clock is { } clock ? clock.PositionAfter(seconds, clock.TimeScale) : null;

    /// <summary>Move playback to a tick.</summary>
    /// <param name="tick">Where to go; the clock clamps it to the demo's length.</param>
    /// <remarks>
    /// **Does nothing when no demo is open**, rather than refusing. A seek arriving before a demo
    /// is loaded is ordinary — a launch option asks for one — and the clock is what knows the
    /// bounds, so clamping stays there rather than being duplicated by every caller.
    /// </remarks>
    public void Seek(int tick)
    {
        if (_clock is { } clock)
        {
            SeekTo(clock, tick);
        }

        Jumps++;
    }

    private void SeekTo(PlaybackClock clock, int tick)
    {
        if (tick < clock.Position)
        {
            Readings++;
        }

        clock.Seek(tick);
    }

    /// <summary>
    /// How many times TF2 would have read a demo from its start to be where the watcher is: once for each opened and once for each seek or scrub
    /// back, which plays it from the start again, where a skip forward reads on (B1071). Reverse play, which TF2 has not, is none.
    /// </summary>
    public int Readings { get; private set; }

    /// <summary>How many times playback has jumped — a seek, a scrub or a new clock — rather than played (D221).</summary>
    /// <remarks>
    /// **What makes a move a skip, and the only thing.** The engine skips only on an explicit jump (`demo_gototick`);
    /// a played frame is never a skip however many ticks it covers. Counted here, where every jump passes.
    /// </remarks>
    public int Jumps { get; private set; }

    /// <summary>Sizes the controls for a demo of the given length.</summary>
    /// <param name="lastTick">Highest tick in the demo; zero disables playback.</param>
    /// <remarks>
    /// **A forward, and it exists so that nobody reaches past the presenter to the control** (D62,
    /// D118). The window used to call the transport itself, immediately after the call that starts
    /// autoplay — and since sizing the controls also clears the playing flag, that silently undid
    /// it. One owner of the order is the fix; a second caller agreeing to go first is not.
    ///
    /// Deliberately NOT folded into <see cref="Load"/>, though the two are always called together
    /// on the success path: a demo whose schema failed to decode has a LENGTH from its header and
    /// no clock at all, and folding them would leave that demo's scrub bar dead. That case is
    /// ordinary here — decoding is what this project is still finishing.
    /// </remarks>
    public void SetDemoLength(int lastTick) => _view.SetDemoLength(lastTick);

    /// <summary>A frame that moved the clock some other way: the next <see cref="Advance"/> counts only the time since this one.</summary>
    /// <remarks>Host frame time accumulates per frame; a skip's frames read the demo and spend none of it on playback (B708).</remarks>
    public void HoldClock() => _elapsed.Restart();

    /// <summary>Seconds within which a frame's time counts as reaching the next tick: far below one tick, far above a
    /// double's rounding of a frame.</summary>
    private const double TickTolerance = 1e-9;

    /// <summary>`demo_togglepause`: pauses while playing, plays while paused (B825).</summary>
    public void TogglePause()
    {
        if (_view.Playing)
        {
            _view.Playing = false;
            _elapsed.Reset();
            return;
        }

        Play();
    }

    /// <summary>Starts playback, when a demo is loaded.</summary>
    public void Play()
    {
        if (_clock is null)
        {
            return;
        }

        _view.Playing = true;
        _elapsed.Restart();
    }

    /// <summary>Moves playback on by however long has passed since the last frame, one tick at a time.</summary>
    /// <param name="beforeEachTick">
    /// Run with the tick the clock is on before each whole tick the frame crosses, as TF2 runs `Cbuf_Execute` in each host tick's input step before that
    /// tick's client step (B832, B838; `_Host_RunFrame`, `engine.dll` build 1007 FUN_1801a5eb0). A command it runs that
    /// pauses playback stops the clock on the tick reached, as a waited `demo_pause` stops TF2's demo there.
    /// </param>
    /// <remarks>
    /// Called once per frame by the host's render loop. Does nothing unless playing, so the caller need not ask first.
    /// A demo plays one tick per host tick, and TF2 adds no frame time while the demo is paused (its demo player's
    /// `IsPlaybackPaused`), so a paused frame runs no tick.
    /// </remarks>
    public void Advance(Action<int>? beforeEachTick = null)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'clock'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (_clock is not { } clock)
        {
            return;
        }

        if (!_view.Playing)
        {
            // **The first paused frame is drawn again, paused** (B399): TF2 draws every paused frame with `s_bInterpolate`
            // false (`c_baseentity.cpp:3226-3229`), each entity at its last received origin, so the frame shown while
            // playing is not the one a pause shows, however the pause came.
            if (_shownPlaying)
            {
                _shownPlaying = false;
                _view.ShowTick(clock.Tick);
                MomentChanged?.Invoke(this, new MomentEventArgs(clock.Position));
            }

            return;
        }

        double seconds = _elapsed.Seconds;

        if (seconds <= 0)
        {
            return;
        }

        _elapsed.Restart();

        // The cap is for a frame that ran long: `Host_FilterTime` (0x1801a1920) clamps no `host_framerate` step.
        double left = Time?.Step is null ? Math.Min(seconds, MaximumFrameSeconds) : seconds;
        FixedStep = null;

        if (Time?.Step is { } step && clock.TimeScale != 0d)
        {
            double speed = Math.Abs(clock.TimeScale);
            double demoSeconds = (float)step * (float)speed;
            FixedStep = demoSeconds;
            left = demoSeconds / speed;

            // From where the host stands, which is a rounding away from here: it drops its ticks as an int times a float, as the engine does.
            if (Drawn?.Invoke() is { } drawn && clock.TimeScale > 0d && Math.Abs(drawn - clock.Position) < SameTick)
            {
                left += (drawn - clock.Position) * clock.IntervalPerTick / speed;
            }
        }

        // **The frame's ticks are counted at the speed it began with** (B832 review 2, Sonnet): `_Host_RunFrame` (FUN_1801a5eb0)
        // fixes how many host ticks the frame runs from its frame time before the loop, so a speed a command sets inside
        // it times the next frame; a tick the console ran for is always stepped, in the direction the frame began in.
        double frameScale = clock.TimeScale;

        while (true)
        {
            double toTick = clock.SecondsToNextTick(frameScale);

            // Within a rounding error of the tick counts as reaching it (B832 review 1, Sonnet): otherwise `Advance`
            // could land on the tick without the console running before it.
            if (toTick - left > TickTolerance)
            {
                clock.Advance(left, frameScale);
                break;
            }

            beforeEachTick?.Invoke(clock.Tick);

            if (!_view.Playing)
            {
                break;
            }

            clock.StepToNextTick(frameScale);
            left -= toTick;
        }

        _sinceDrawn += seconds;
        // A command that paused inside this frame leaves no first paused frame to draw it.
        bool draw = _sinceDrawn >= DrawnTickSeconds || !_view.Playing;
        _sinceDrawn = draw ? 0d : _sinceDrawn;
        _view.ShowTick(clock.Tick, draw);
        _shownPlaying = _view.Playing;
        MomentChanged?.Invoke(this, new MomentEventArgs(clock.Position));

        // **Whichever end it is travelling towards.** Stopping only at the end would leave reverse
        // playback spinning against tick zero while still claiming to play. The end the frame travelled towards, at its
        // own speed, whatever a command inside it set for the next (B832 review 3, Sonnet).
        if ((frameScale > 0 && clock.AtEnd) || (frameScale < 0 && clock.AtStart))
        {
            _view.Playing = false;
            _elapsed.Reset();
        }
    }

    private void OnScrubbed(object? sender, TickEventArgs e)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'clock'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (_clock is not { } clock)
        {
            return;
        }

        // A scrub is a seek: the clock takes the new position outright and drops whatever part-tick
        // it had accumulated, or the next tick after a drag arrives early.
        SeekTo(clock, e.Tick);
        Jumps++;

        MomentChanged?.Invoke(this, new MomentEventArgs(e.Tick));
    }

    private void OnPlayPauseToggled(object? sender, PlayingEventArgs e)
    {
        if (e.Playing && _clock is not null)
        {
            _elapsed.Restart();
        }
        else
        {
            _elapsed.Reset();
        }
    }

    private void OnSpeedChanged(object? sender, SpeedEventArgs e)
    {
        // Stryker disable once : a mutant that empties the guard body leaves 'clock'
        // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
        if (_clock is not { } clock)
        {
            return;
        }

        // **The scale multiplies elapsed time, not the tick rate**, which is how Valve's own replay
        // editor does it — `replayperformanceeditor.cpp` multiplies its elapsed by `host_timescale`.
        // Scaling the rate instead moves the current position the instant the speed changes,
        // because the position is measured in ticks.
        clock.TimeScale = e.Speed;

        if (_view.Playing)
        {
            _elapsed.Restart();
        }
    }
}

/// <summary>Real elapsed time, from a <see cref="Stopwatch"/>.</summary>
/// <remarks>
/// The production implementation, and deliberately trivial: everything worth testing lives in the
/// presenter, which is why this exists at all.
/// </remarks>
public sealed class StopwatchTime : IElapsedTime
{
    private readonly Stopwatch _watch = new();

    /// <inheritdoc />
    public double Seconds => _watch.Elapsed.TotalSeconds;

    /// <inheritdoc />
    public void Restart() => _watch.Restart();

    /// <inheritdoc />
    public void Reset() => _watch.Reset();
}
