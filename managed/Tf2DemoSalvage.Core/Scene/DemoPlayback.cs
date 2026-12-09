using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The host's frames as played, with snapshots to seek from (D283 step 4). Valve's `demo_gototick` behind the playback
/// tick reloads the file and skips from its start, once `dem_synctick` is read, to the first tick at or past the target
/// (finding 118, `CDemoPlayer::SkipToTick`, `0x180074e10`). Above Valve: the reload is a snapshot of the host, the nearest
/// before the target, and the skip replays the frames playing ran (D282), so a seek lands on the state playing reached
/// there (D270). Past the frames played, it runs frames of the viewer's frame time.
/// </summary>
/// <remarks>
/// **The latest playthrough is the record.** A frame played after a seek that differs from the one recorded there
/// replaces it and every frame and snapshot after it, which belonged to a playthrough no longer drawn.
/// </remarks>
public sealed class DemoPlayback : IDisposable
{
    private readonly List<double> _frames = [];
    private readonly List<Snapshot> _snapshots = [];
    private readonly double _snapshotSeconds;
    private int _frame;
    private double? _frameTime;

    // The drawn tick before the frame now drawn ran, or NaN when that frame started unsynced or the host was replaced.
    private double _previousDrawn = double.NaN;

    // ponytail: a guess at "the viewer jumped": its frames are milliseconds even at a fast play rate, and a forward click
    // past a quarter second replays the playthrough rather than drawing one long frame. Replace with the viewer saying it
    // seeked if a hitch that long is ever drawn as a seek. The engine caps a playback frame at a tenth of a second times
    // the timescale (`Host_FilterTime`, finding 118); porting that cap reworks this rule.
    private const double LongestFrameSeconds = 0.25;
    private const double SameFrameSeconds = 0.000001;
    private const double ShortestReplayFrameSeconds = 0.001;

    /// <summary>Starts playback.</summary>
    /// <param name="commands">The demo's commands, in file order.</param>
    /// <param name="protocol">The header's network protocol.</param>
    /// <param name="client">The watcher's interpolation settings.</param>
    /// <param name="entities">Makes the client entity list (<see cref="DemoHost"/>).</param>
    /// <param name="snapshotSeconds">
    /// Demo seconds between snapshots after the first frame past `dem_synctick`, which is always one; 0 snapshots every
    /// frame, infinity the start and that frame alone.
    /// </param>
    public DemoPlayback(
        IEnumerable<DemoCommand> commands,
        ushort protocol,
        ClientInterp client,
        Func<DemoSchema, ClientEntityList> entities,
        double snapshotSeconds)
    {
        // Not a spacing: a NaN compares false, so it would silently act as infinity.
        if (double.IsNaN(snapshotSeconds) || snapshotSeconds < 0d)
        {
            throw new ArgumentOutOfRangeException(nameof(snapshotSeconds), snapshotSeconds, "Snapshot spacing is a number, not negative.");
        }

        Host = new DemoHost(commands, protocol, client, entities);
        _snapshotSeconds = snapshotSeconds;
        _snapshots.Add(new Snapshot(0, 0, 0d, Synced: false, Host.Checkpoint()));
    }

    /// <summary>The host being drawn; a seek replaces it.</summary>
    public DemoHost Host { get; private set; }

    /// <summary>The frames recorded, played or not: what a replay can run again.</summary>
    internal int RecordedFrames => _frames.Count;

    /// <summary>Runs one frame and records it.</summary>
    /// <param name="frameTime">The frame's time in seconds, as <see cref="DemoHost.RequireFrameTime"/> takes it.</param>
    public void RunFrame(double frameTime)
    {
        DemoHost.RequireFrameTime(frameTime, nameof(frameTime));

        // `dem_stop` ended playback (`CDemoPlayer::StopPlayback`): the last frame drawn holds.
        if (Host.Stopped)
        {
            return;
        }

        _previousDrawn = Host.Synced ? Host.DrawnTick : double.NaN;

        // Bit for bit, as the host sees it (the float `host_frametime`): a frame a hair longer runs the host to another
        // state, and two times with one float run it to the same one.
        if (_frame < _frames.Count &&
            BitConverter.SingleToInt32Bits((float)_frames[_frame]) != BitConverter.SingleToInt32Bits((float)frameTime))
        {
            _frames.RemoveRange(_frame, _frames.Count - _frame);
            _snapshots.RemoveAll(snapshot => snapshot.Frame > _frame);
        }

        if (_frame == _frames.Count)
        {
            _frames.Add(frameTime);
        }

        Host.RunFrame(frameTime);
        _frame++;

        Snapshot last = _snapshots[^1];
        if (Host.Synced && _frame > last.Frame &&
            (!last.Synced || Host.PlaybackTick >= last.Tick + (_snapshotSeconds / Host.IntervalPerTick)))
        {
            _snapshots.Add(new Snapshot(_frame, Host.PlaybackTick, Host.DrawnTick, Synced: true, Host.Checkpoint()));
        }
    }

    /// <summary>Plays to the first frame after `dem_synctick` at or past a tick, or to `dem_stop`.</summary>
    /// <param name="tick">The demo tick.</param>
    /// <param name="viewerFrameTime">The frame time past the frames played, as <see cref="DemoHost.RequireFrameTime"/> takes it.</param>
    public void Seek(int tick, double viewerFrameTime)
    {
        DemoHost.RequireFrameTime(viewerFrameTime, nameof(viewerFrameTime));
        Replay(snapshot => snapshot.Tick < tick, host => host.PlaybackTick >= tick, viewerFrameTime);
    }

    /// <summary>
    /// Draws a demo tick, fraction and all, as the viewer's clock asks each frame: a frame of the time to it, or, behind
    /// the tick drawn, before `dem_synctick` or more than <see cref="LongestFrameSeconds"/> ahead, a replay to the first
    /// frame drawing it or later (D270; at it exactly when playing drew it, since the replay runs that playthrough's
    /// frames).
    /// </summary>
    /// <param name="tick">The demo tick to draw: finite.</param>
    public void AdvanceTo(double tick)
    {
        // A non-finite tick reaches no frame, so its replay would play to `dem_stop`.
        if (!double.IsFinite(tick))
        {
            throw new ArgumentOutOfRangeException(nameof(tick), tick, "A tick is finite.");
        }

        // Within a millionth of a second is the tick already drawn: a paused viewer asks again for the tick it reached,
        // which the host's remainder holds only to the last bit.
        double ahead = (tick - Host.DrawnTick) * Host.IntervalPerTick;
        if (Math.Abs(ahead) < SameFrameSeconds)
        {
            return;
        }

        // Behind the tick drawn but past the frame before: the frame now drawn is the first to draw it. Ahead after
        // `dem_stop`: nothing more is played. "Past" by a millionth of a second, as above: a frame landed on a tick
        // through the float `host_frametime` stops a hair short of it, and a strict compare would keep the later frame.
        if ((ahead < 0d && Host.Synced && (tick - _previousDrawn) * Host.IntervalPerTick >= SameFrameSeconds) || (ahead > 0d && Host.Stopped))
        {
            return;
        }

        if (Host.Synced && ahead is > 0d and <= LongestFrameSeconds)
        {
            _frameTime = ahead;
            RunFrame(ahead);
            return;
        }

        Replay(
            snapshot => snapshot.Drawn < tick,
            host => (tick - host.DrawnTick) * host.IntervalPerTick < SameFrameSeconds,
            _frameTime ?? Host.IntervalPerTick);
    }

    /// <summary>Restores the latest snapshot the target is not yet reached at, then plays to the target.</summary>
    private void Replay(Func<Snapshot, bool> before, Func<DemoHost, bool> reached, double viewerFrameTime)
    {
        // The latest start the landing frame comes after: a snapshot before the target, or the frame now drawn.
        Snapshot start = _snapshots.FindLast(snapshot => !snapshot.Synced || before(snapshot))!;
        bool currentBefore = !Host.Stopped && !(Host.Synced && reached(Host));
        if (!currentBefore || start.Frame > _frame)
        {
            Host.Dispose();
            Host = DemoHost.FromCheckpoint(start.Host);
            _frame = start.Frame;
            _previousDrawn = double.NaN;
        }

        // ponytail: past the frames played the viewer's frame time is a guess, and one that runs no tick never arrives; a
        // millisecond is the floor (the 1000 fps target). The viewer saying how long its frames are would replace both.
        double pastPlayed = Math.Max(viewerFrameTime, ShortestReplayFrameSeconds);
        while (!Host.Stopped && !(Host.Synced && reached(Host)))
        {
            RunFrame(_frame < _frames.Count ? _frames[_frame] : pastPlayed);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Host.Dispose();

    /// <summary>The host as it stood after a frame.</summary>
    /// <param name="Frame">Frames run before it.</param>
    /// <param name="Tick">Its playback tick.</param>
    /// <param name="Drawn">Its drawn tick (<see cref="DemoHost.DrawnTick"/>).</param>
    /// <param name="Synced">Whether `dem_synctick` was read; the start's snapshot is not.</param>
    /// <param name="Host">The copy, never played.</param>
    private sealed record Snapshot(int Frame, int Tick, double Drawn, bool Synced, DemoHost Host);
}
