using System;
using System.Diagnostics;

namespace Tf2DemoSalvage.Presentation;

/// <summary>How long each frame is: the real time it took, or `host_framerate`'s fixed step.</summary>
/// <remarks>
/// **One answer for every clock a frame moves**, playback's, the HUD's and the sound's, because a clip whose demo steps a
/// sixtieth of a second a frame while its kill feed fades by the wall is wrong in the file. `Host_FilterTime`
/// (engine.dll x64 build 1007 `0x1801a1920`): with `host_framerate` above zero, and cheats or a demo playing back, the
/// frame time is that value, or its inverse above one. A recording sets it (finding 122).
/// </remarks>
public sealed class FrameTime
{
    private readonly Func<double> _real;

    /// <summary>What the running clock is ahead of the real one by: what fixed steps have added.</summary>
    private double _ahead;

    /// <summary>The running clock while the step is fixed.</summary>
    private double _stepped;

    /// <summary>Frames timed by the machine's clock.</summary>
    public FrameTime()
        : this(Running())
    {
    }

    /// <summary>Frames timed by a clock a test holds.</summary>
    /// <param name="real">Seconds, running.</param>
    internal FrameTime(Func<double> real) => _real = real;

    /// <summary>Seconds this frame steps by, or null for however long it took.</summary>
    public double? Step { get; private set; }

    /// <summary>Seconds since the start, by the frames' own lengths: it never goes back.</summary>
    public double Now => Step is null ? _real() + _ahead : _stepped;

    /// <summary>Begins a frame.</summary>
    /// <param name="step">The seconds it steps by, or null for real time.</param>
    public void BeginFrame(double? step)
    {
        double now = Now;
        Step = step;

        if (step is { } seconds)
        {
            _stepped = now + seconds;
        }
        else
        {
            _ahead = now - _real();
        }
    }

    /// <summary>What `host_framerate` makes a frame's length.</summary>
    /// <param name="hostFramerate">The cvar's value.</param>
    /// <returns>Seconds: the value, or its inverse above one; null at zero and below, which is real time.</returns>
    public static double? StepOf(float hostFramerate) => hostFramerate switch
    {
        // Divided as a float (`divss`, `0x1801a403f` in engine.dll of 2026-12-23), so that the clock and the host's float frame time are one number.
        > 1f => 1f / hostFramerate,
        > 0f => hostFramerate,
        _ => null,
    };

    /// <summary>A clock that is <paramref name="real"/> until a step is fixed, and the step while it is.</summary>
    /// <param name="real">The clock.</param>
    /// <returns>The clock to read.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="real"/> is null.</exception>
    public IElapsedTime Over(IElapsedTime real)
    {
        ArgumentNullException.ThrowIfNull(real);

        return new SteppedTime(this, real);
    }

    private static Func<double> Running()
    {
        Stopwatch clock = Stopwatch.StartNew();

        return () => clock.Elapsed.TotalSeconds;
    }

    private sealed class SteppedTime(FrameTime time, IElapsedTime real) : IElapsedTime
    {
        private bool _running;

        public double Seconds => time.Step switch
        {
            null => real.Seconds,
            { } step when _running => step,
            _ => 0d,
        };

        public void Restart()
        {
            _running = true;
            real.Restart();
        }

        public void Reset()
        {
            _running = false;
            real.Reset();
        }
    }
}
