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
        Host = new DemoHost(commands, protocol, client, entities);
        _snapshotSeconds = snapshotSeconds;
        _snapshots.Add(new Snapshot(0, 0, Synced: false, Host.Checkpoint()));
    }

    /// <summary>The host being drawn; a seek replaces it.</summary>
    public DemoHost Host { get; private set; }

    /// <summary>Runs one frame and records it.</summary>
    /// <param name="frameTime">The frame's time in seconds.</param>
    public void RunFrame(double frameTime)
    {
        // Bit for bit: a frame a hair longer runs the host to another state.
        if (_frame < _frames.Count && BitConverter.DoubleToInt64Bits(_frames[_frame]) != BitConverter.DoubleToInt64Bits(frameTime))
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
            _snapshots.Add(new Snapshot(_frame, Host.PlaybackTick, Synced: true, Host.Checkpoint()));
        }
    }

    /// <summary>Plays to the first frame after `dem_synctick` at or past a tick, or to `dem_stop`.</summary>
    /// <param name="tick">The demo tick.</param>
    /// <param name="viewerFrameTime">The frame time past the frames played.</param>
    public void Seek(int tick, double viewerFrameTime)
    {
        // The latest start the landing frame comes after: a snapshot before the target, or the frame now drawn.
        Snapshot start = _snapshots.FindLast(snapshot => !snapshot.Synced || snapshot.Tick < tick)!;
        bool currentBefore = !Host.Stopped && !(Host.Synced && Host.PlaybackTick >= tick);
        if (!currentBefore || start.Frame > _frame)
        {
            Host.Dispose();
            Host = DemoHost.FromCheckpoint(start.Host);
            _frame = start.Frame;
        }

        while (!Host.Stopped && !(Host.Synced && Host.PlaybackTick >= tick))
        {
            RunFrame(_frame < _frames.Count ? _frames[_frame] : viewerFrameTime);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Host.Dispose();

    /// <summary>The host as it stood after a frame.</summary>
    /// <param name="Frame">Frames run before it.</param>
    /// <param name="Tick">Its playback tick.</param>
    /// <param name="Synced">Whether `dem_synctick` was read; the start's snapshot is not.</param>
    /// <param name="Host">The copy, never played.</param>
    private sealed record Snapshot(int Frame, int Tick, bool Synced, DemoHost Host);
}
