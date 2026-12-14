using System;
using System.Threading;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Demo seconds between a playback's snapshots, picked from the machine (D283 Q6, B940). Above Valve.</summary>
/// <remarks>
/// **The owner's target** (D283 Q6): a snapshot as often as every second, picked from memory and speed. The rule, picked
/// from a menu on 2026-12-14 (D183): **memory sets it, speed may widen it.** Memory: the walk and the record each hold
/// the demo once, so two snapshots a spacing over its length must fit in <see cref="MemoryShare"/> of the free memory
/// read at load. Speed: a seek replays at most one spacing, so a spacing the host replays within
/// <see cref="SeekSeconds"/> still seeks at once and saves memory. Never under <see cref="ShortestSeconds"/>.
///
/// The measurements arrive as the walk and the recorder run, and each moves the spacing for the snapshots after it; those
/// taken stay. Read and written from the walk's, the recorder's and the drawing thread.
/// </remarks>
public sealed class SnapshotSpacing
{
    /// <summary>The closest snapshots ever are: the owner's "up to every second".</summary>
    public const double ShortestSeconds = 1d;

    /// <summary>A seek's replay that still reads as instant. A judgement, not measured: a tenth of a second.</summary>
    public const double SeekSeconds = 0.1d;

    /// <summary>The share of the free memory at load the snapshots may hold. A judgement, not measured: a quarter.</summary>
    public const double MemoryShare = 0.25d;

    private readonly double _demoSeconds;
    private readonly long _freeBytes;
    private readonly bool _fixed;
    private readonly Lock _lock = new();
    private long _largestCopy;
    private double _replayedDemo;
    private double _replayedWall;
    private double _seconds;
    private double _widest;

    /// <summary>A spacing picked from the machine.</summary>
    /// <param name="demoSeconds">The demo's length.</param>
    /// <param name="freeBytes">
    /// The free memory at load. 0 or less is none to spare: once a copy is measured, no snapshot after the first synced
    /// frame's.
    /// </param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="demoSeconds"/> is NaN or negative.</exception>
    public SnapshotSpacing(double demoSeconds, long freeBytes)
        : this(ShortestSeconds, demoSeconds, freeBytes, isFixed: false)
    {
        // Not a length: a NaN spacing compares false in `Due`, so it would never snapshot and never say so.
        if (double.IsNaN(demoSeconds) || demoSeconds < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(demoSeconds), demoSeconds, "A demo's length is a number, not negative.");
        }
    }

    private SnapshotSpacing(double seconds, double demoSeconds, long freeBytes, bool isFixed)
    {
        _seconds = seconds;
        _demoSeconds = demoSeconds;
        _freeBytes = freeBytes;
        _fixed = isFixed;
    }

    /// <summary>Demo seconds between snapshots now: what the next one waits for.</summary>
    public double Seconds => Volatile.Read(ref _seconds);

    /// <summary>
    /// The farthest a seek may replay: the widest gap left between two snapshots taken, or the spacing now, which the gap
    /// still open after the last can reach.
    /// </summary>
    public double Widest => Math.Max(Volatile.Read(ref _widest), Seconds);

    /// <summary>A gap left: the demo seconds between a snapshot just taken and the one before it.</summary>
    /// <param name="gapSeconds">The gap.</param>
    public void Left(double gapSeconds)
    {
        lock (_lock)
        {
            Volatile.Write(ref _widest, Math.Max(_widest, gapSeconds));
        }
    }

    /// <summary>
    /// The spacing with what it was picked from, read together: the free memory read, the largest copy, and demo seconds
    /// replayed a wall second.
    /// </summary>
    public (double Seconds, long FreeBytes, long LargestCopyBytes, double ReplayRate) Inputs
    {
        get
        {
            lock (_lock)
            {
                return (_seconds, _freeBytes, _largestCopy, _replayedWall > 0d ? _replayedDemo / _replayedWall : 0d);
            }
        }
    }

    /// <summary>A spacing no measurement moves: for tests, and for a caller that knows its own.</summary>
    /// <param name="seconds">0 snapshots every frame, infinity the start and the first synced frame alone.</param>
    /// <returns>The spacing.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="seconds"/> is NaN or negative.</exception>
    public static SnapshotSpacing Fixed(double seconds)
    {
        // Not a spacing: a NaN compares false, so it would silently act as infinity.
        if (double.IsNaN(seconds) || seconds < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), seconds, "Snapshot spacing is a number, not negative.");
        }

        return new SnapshotSpacing(seconds, 0d, 0L, isFixed: true);
    }

    /// <summary>A spacing picked from this machine's free memory now, as the runtime reads it.</summary>
    /// <param name="demoSeconds">The demo's length.</param>
    /// <returns>The spacing.</returns>
    public static SnapshotSpacing ForMachine(double demoSeconds)
    {
        GCMemoryInfo memory = GC.GetGCMemoryInfo();
        return new SnapshotSpacing(demoSeconds, memory.TotalAvailableMemoryBytes - memory.MemoryLoadBytes);
    }

    /// <summary>One snapshot's size; the largest seen decides.</summary>
    /// <param name="bytes">What its copy allocated.</param>
    public void Copied(long bytes)
    {
        lock (_lock)
        {
            _largestCopy = Math.Max(_largestCopy, bytes);
            Pick();
        }
    }

    /// <summary>A stretch replayed: demo seconds played and the wall seconds they took.</summary>
    /// <param name="demoSeconds">Demo seconds played.</param>
    /// <param name="wallSeconds">The time they took.</param>
    public void Replayed(double demoSeconds, double wallSeconds)
    {
        lock (_lock)
        {
            _replayedDemo += demoSeconds;
            _replayedWall += wallSeconds;
            Pick();
        }
    }

    /// <summary>The spacing from what is measured; under <c>_lock</c>.</summary>
    private void Pick()
    {
        if (_fixed)
        {
            return;
        }

        double memory = ShortestSeconds;
        if (_largestCopy > 0)
        {
            memory = _freeBytes > 0 ? 2d * _demoSeconds * _largestCopy / (MemoryShare * _freeBytes) : double.PositiveInfinity;
        }
        double speed = _replayedWall > 0d ? SeekSeconds * (_replayedDemo / _replayedWall) : ShortestSeconds;
        // The next snapshots follow the measurement; a gap already left wider stays in `Widest`, recorded where it is left
        // (review 21, Grok; reviews 22 and 23, Fable).
        Volatile.Write(ref _seconds, Math.Max(ShortestSeconds, Math.Max(memory, speed)));
    }
}
