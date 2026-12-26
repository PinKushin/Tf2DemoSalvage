using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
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
///
/// **A jump into ground never drawn lands from the walk** (D284): a second host, on its own thread, plays the demo one
/// tick a frame from the start and snapshots at the same spacing, so a jump replays at most one spacing rather than every
/// frame up to it.
///
/// **The snapshots of the record are the recorder's** (B940): a third host replays the frames rendered and copies itself
/// when one is due, on its own thread once <see cref="RecordBehind"/> started it, so the frame drawing copies nothing.
/// </remarks>
public sealed class DemoPlayback : IDisposable
{
    // Each frame's time and the gates its `RenderView` drew through: the render writes the fog's normalisation back
    // (`viewrender.cpp:1562-1564`, `:1766-1768`), so a replay renders as the frame did. Null for a played frame not yet
    // rendered (<see cref="Render"/>).
    private readonly List<(double Time, ViewGates? Gates)> _frames = [];

    // The gates last rendered with, which a frame past the frames recorded renders through during a replay; and whether
    // the frame last played waits for its render, which `CViewRender::RenderView` runs after `SetUpViews` (D283 group B).
    private ViewGates _gates = ViewGates.Drawn;
    private bool _pending;
    private readonly List<Snapshot> _snapshots = [];
    private readonly SnapshotSpacing _spacing;
    private readonly IEnumerable<DemoCommand> _commands;
    private readonly ushort _protocol;
    private readonly ClientInterp _client;
    private readonly Func<DemoSchema, ClientEntityList> _entities;
    private readonly Func<DemoPlayer>? _view;
    private readonly Func<IHostHud>? _hud;

    // The walk's snapshots, added by its thread and read by a seek's; `_aheadLock` guards the list.
    private readonly List<Snapshot> _ahead = [];
    private readonly Lock _aheadLock = new();
    private Task? _walk;
    private volatile bool _disposed;

    // The walk's own host and its last snapshot, touched only by whoever steps it; `_walked` is how far it has played
    // since `dem_synctick` (guarded by `_aheadLock`), and `_walkEnded` says it will play no further.
    private DemoHost? _walker;
    private Snapshot? _walkLast;
    private int _walkFrames;
    private (int Tick, double Drawn) _walked = (int.MinValue, double.NegativeInfinity);
    private volatile bool _walkEnded;

    // Pulsed at each frame of the walk and its end, for a reader waiting on it (`AwaitWalk`).
    private readonly object _walkSignal = new();

    // The frames a jump landed at, each with the walk's snapshot it landed from and the end of the ground drawn before it,
    // and the snapshot the host was last restored from: reaching a landing frame any other way makes the record the latest
    // playthrough from there.
    private readonly Dictionary<int, Landing> _landings = [];
    private Snapshot? _restoredFrom;

    // The recorder (B940): a host of its own replays the frames rendered, from a snapshot of the record, and takes the
    // snapshots due, so the thread drawing copies nothing. `_recordLock` guards writes to `_frames`, the snapshots, and the
    // fields below that both sides touch. Forgetting frames the recorder has replayed bumps `_recordGeneration`, which
    // starts it again from `_recorderRestart`; a landing it reaches starts its host again from the landing. `_recorder` is
    // the recorder's alone.
    private readonly object _recordLock = new();
    private Task? _record;
    private DemoHost? _recorder;
    private Snapshot? _recorderLast;
    private Snapshot? _recorderRestart;
    private int _recorderFrame;
    private int _recordGeneration;
    private int _recorderGeneration = -1;
    private bool _recording;
    private bool _recordEnded;
    private SnapshotTiming _snapshotCost;

    // The playback and drawn ticks after the last frame recorded.
    private (int Tick, double Drawn) _recordEnd;
    private int _frame;
    private double? _frameTime;

    // The drawn tick before the frame now drawn ran, or NaN when that frame started unsynced or the host was replaced.
    private double _previousDrawn = double.NaN;

    // The least distance a jump past the walk plays here rather than waiting, when snapshots are closer than it (D284,
    // above Valve). A judgement, not the engine's: a quarter second, short enough to play on the spot.
    private const double NearJumpSeconds = 0.25;
    private const double SameFrameSeconds = 0.000001;
    private const double ShortestReplayFrameSeconds = 0.001;

    /// <summary>Starts playback.</summary>
    /// <param name="commands">The demo's commands, in file order.</param>
    /// <param name="protocol">The header's network protocol.</param>
    /// <param name="client">The watcher's interpolation settings.</param>
    /// <param name="entities">Makes the client entity list (<see cref="DemoHost"/>).</param>
    /// <param name="snapshotSeconds">
    /// Demo seconds between snapshots after the first frame past `dem_synctick`, which is always one; 0 snapshots every
    /// frame, infinity the start and that frame alone (<see cref="SnapshotSpacing.Fixed"/>).
    /// </param>
    /// <param name="view">Makes each host its own view half of `CDemoPlayer` (<see cref="DemoHost"/>); null for none.</param>
    /// <param name="hud">Makes each host its own HUD carry (<see cref="IHostHud"/>); null for none.</param>
    public DemoPlayback(
        IEnumerable<DemoCommand> commands,
        ushort protocol,
        ClientInterp client,
        Func<DemoSchema, ClientEntityList> entities,
        double snapshotSeconds,
        Func<DemoPlayer>? view = null,
        Func<IHostHud>? hud = null)
        : this(commands, protocol, client, entities, SnapshotSpacing.Fixed(snapshotSeconds), view, hud)
    {
    }

    /// <summary>Starts playback with a spacing the walk and the recorder measure as they run.</summary>
    /// <param name="commands">The demo's commands, in file order.</param>
    /// <param name="protocol">The header's network protocol.</param>
    /// <param name="client">The watcher's interpolation settings.</param>
    /// <param name="entities">Makes the client entity list (<see cref="DemoHost"/>).</param>
    /// <param name="spacing">Demo seconds between snapshots after the first frame past `dem_synctick`, which is always one.</param>
    /// <param name="view">Makes each host its own view half of `CDemoPlayer` (<see cref="DemoHost"/>); null for none.</param>
    /// <param name="hud">Makes each host its own HUD carry (<see cref="IHostHud"/>); null for none.</param>
    public DemoPlayback(
        IEnumerable<DemoCommand> commands,
        ushort protocol,
        ClientInterp client,
        Func<DemoSchema, ClientEntityList> entities,
        SnapshotSpacing spacing,
        Func<DemoPlayer>? view = null,
        Func<IHostHud>? hud = null)
    {
        _commands = commands;
        _protocol = protocol;
        _client = client;
        _entities = entities;
        _view = view;
        _hud = hud;
        Host = NewHost();
        _spacing = spacing;
        _snapshots.Add(new Snapshot(0, 0, 0d, Synced: false, Host.Checkpoint()));
        _recordEnd = (Host.PlaybackTick, Host.DrawnTick);
    }

    /// <summary>A host at the demo's start, with a view and a HUD of its own.</summary>
    private DemoHost NewHost() => new(_commands, _protocol, _client, _entities, _view?.Invoke(), _hud?.Invoke());

    /// <summary>The host being drawn; a seek replaces it.</summary>
    public DemoHost Host { get; private set; }

    /// <summary>The demo seconds the viewer's clock just moved on by under `host_framerate`, a movie's among them; null for frames of real time.</summary>
    public Func<double?>? FixedStep { get; set; }

    /// <summary>The frames recorded, played or not: what a replay can run again.</summary>
    internal int RecordedFrames => _frames.Count;

    /// <summary>Runs one frame, then renders it (<see cref="DemoHost.RenderView"/>), and records both.</summary>
    /// <param name="frameTime">The frame's time in seconds, as <see cref="DemoHost.RequireFrameTime"/> takes it.</param>
    /// <param name="drawn">What the frame's render draws.</param>
    public void RunFrame(double frameTime, ViewGates drawn)
    {
        DemoHost.RequireFrameTime(frameTime, nameof(frameTime));
        Step(frameTime, drawn);
    }

    /// <summary>
    /// Renders the frame drawn (<see cref="DemoHost.RenderView"/>) with the gates its view decided, as
    /// `CViewRender::RenderView` follows `SetUpViews`: the frame <see cref="AdvanceTo(double, bool)"/> last played, recorded
    /// with them; otherwise the frame drawn is held with them (<see cref="DemoHost.RenderHeld"/>, D279).
    /// </summary>
    /// <param name="gates">What the frame's view decided it draws.</param>
    public void Render(ViewGates gates)
    {
        _gates = gates;
        if (!_pending)
        {
            Host.RenderHeld(gates);
            return;
        }

        _pending = false;

        // The frame recorded with other gates rendered the host to another state, so the record after it goes too.
        int played = _frame - 1;
        double time = _frames[played].Time;
        lock (_recordLock)
        {
            if (_frames[played].Gates is { } recorded && recorded != gates)
            {
                Forget(played, landing: null);
                _frames.Add((time, gates));
            }
            else
            {
                _frames[played] = (time, gates);
            }
        }

        // A played frame renders what it played: the render writes state the next frame reads (the fog's blend), so a
        // frame played while paused renders unheld, as the playthrough did, and is held again to be drawn (D279, D270).
        bool held = Host.Entities?.ReleasePaused() == true;
        Host.RenderView(gates);
        if (held)
        {
            Host.Entities?.HoldPaused();
        }

        Recorded();
    }

    /// <summary>
    /// Draws the host's frame as TF2 draws a paused one, or as it played (B399, B944): <see cref="ClientEntityList.HoldPaused"/>
    /// while the viewer is paused, given back once it is not and before any frame runs.
    /// </summary>
    /// <param name="paused">Whether the viewer is paused.</param>
    public void DrawPaused(bool paused)
    {
        if (paused)
        {
            Host.Entities?.HoldPaused();
        }
        else
        {
            _ = Host.Entities?.ReleasePaused();
        }
    }

    /// <summary>A played frame not yet rendered renders with the gates last given before anything runs past it.</summary>
    private void RenderPending()
    {
        if (_pending)
        {
            Render(_gates);
        }
    }

    /// <summary>Runs one frame and records it; renders it with <paramref name="drawn"/>, or leaves it to <see cref="Render"/>.</summary>
    private void Step(double frameTime, ViewGates? drawn)
    {
        RenderPending();

        // The viewer's pause is drawn, never played (D279): what it moved goes back before the frame runs.
        _ = Host.Entities?.ReleasePaused();

        // `dem_stop` ended playback (`CDemoPlayer::StopPlayback`): the last frame drawn holds (D279).
        if (Host.Stopped)
        {
            if (drawn is { } held)
            {
                Host.RenderHeld(held);
            }

            return;
        }

        _previousDrawn = Host.Synced ? Host.DrawnTick : double.NaN;

        // A jump's landing reached by playing rather than restored: the frames after it ran from the walk's state, not
        // this one, so this playthrough replaces them (D284).
        if (_landings.TryGetValue(_frame, out Landing? landing) && !ReferenceEquals(landing.Snapshot, _restoredFrom))
        {
            Forget(_frame, landing.Snapshot);
        }

        // Bit for bit, as the host sees it (the float `host_frametime`): a frame a hair longer runs the host to another
        // state, and two times with one float run it to the same one. Other gates render it to another state too.
        if (_frame < _frames.Count &&
            (BitConverter.SingleToInt32Bits((float)_frames[_frame].Time) != BitConverter.SingleToInt32Bits((float)frameTime) ||
             (drawn is not null && _frames[_frame].Gates != drawn)))
        {
            Forget(_frame, landing: null);
        }

        if (_frame == _frames.Count)
        {
            lock (_recordLock)
            {
                _frames.Add((frameTime, drawn));
            }
        }

        Host.RunFrame(frameTime);
        _frame++;
        if (drawn is not { } gates)
        {
            _pending = true;
            return;
        }

        Host.RenderView(gates);
        Recorded();
    }

    /// <summary>
    /// After a frame's render: the record's end, and the recorder told of the frame (B940): on its own thread once
    /// <see cref="RecordBehind"/> started it, else here, before this returns.
    /// </summary>
    private void Recorded()
    {
        if (_frame == _frames.Count)
        {
            _recordEnd = (Host.PlaybackTick, Host.DrawnTick);
        }

        if (_record is null)
        {
            while (!RecorderHeld && RecordFrame())
            {
                // Each call replays one frame of the record.
            }

            return;
        }

        lock (_recordLock)
        {
            Monitor.PulseAll(_recordLock);
        }
    }

    /// <summary>Demo seconds between snapshots now, as <see cref="Due"/> reads it (B940): for tests.</summary>
    internal double SnapshotSeconds => _spacing.Seconds;

    /// <summary>What <see cref="SnapshotSeconds"/> was picked from (<see cref="SnapshotSpacing.Inputs"/>): for tests.</summary>
    internal (double Seconds, long FreeBytes, long LargestCopyBytes, double ReplayRate) SpacingInputs => _spacing.Inputs;

    /// <summary>
    /// The snapshots taken while playing, and the last one's playback tick, time, generation 0 collections and the thread
    /// that copied it: an instrument, carried from the copy itself (B933, B940).
    /// </summary>
    public SnapshotTiming SnapshotCost
    {
        get
        {
            lock (_recordLock)
            {
                return _snapshotCost;
            }
        }
    }

    /// <summary>
    /// Drops the record from a frame on: its frames, the snapshots after it and the landing there, which belonged to a
    /// playthrough no longer drawn. A recorder that replayed a frame dropped, or started from the landing dropped, starts
    /// again from the last snapshot left; one behind them goes on.
    /// </summary>
    private void Forget(int frame, Snapshot? landing)
    {
        lock (_recordLock)
        {
            _frames.RemoveRange(frame, _frames.Count - frame);
            _snapshots.RemoveAll(snapshot => snapshot.Frame > frame || ReferenceEquals(snapshot, landing));
            // A recorder yet to start again has replayed nothing past where it starts; the snapshots after that, landings
            // included, it has yet to reach, so it starts again from no later than that.
            bool restarting = _recorderGeneration != _recordGeneration;
            if (restarting || _recorderFrame > frame || (landing is not null && ReferenceEquals(_recorderLast, landing)))
            {
                int reached = Math.Min(frame, restarting ? _recorderRestart?.Frame ?? 0 : _recorderFrame);
                _recorderRestart = _snapshots.FindLast(snapshot => snapshot.Frame <= reached);
                _recordGeneration++;
                Monitor.PulseAll(_recordLock);
            }
        }

        foreach (int later in _landings.Keys.Where(key => key > frame || (key == frame && landing is not null)).ToList())
        {
            _landings.Remove(later);
        }
    }

    /// <summary>
    /// Starts the recorder (B940) on its own thread, once: from then on a frame's render copies nothing, and the snapshots
    /// due arrive from the recorder's host as it catches up. Until then each render replays its frame on that host here.
    /// </summary>
    /// <returns>The recorder, done once this playback is disposed; faulted if a frame fails to replay.</returns>
    /// <remarks>
    /// Below-normal priority, as the walk: a snapshot late only makes a seek replay farther.
    /// </remarks>
    public Task RecordBehind() =>
        _record ??= Task.Factory.StartNew(RecordLoop, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void RecordLoop()
    {
        Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
        try
        {
            while (true)
            {
                if (RecordFrame())
                {
                    continue;
                }

                lock (_recordLock)
                {
                    if (_disposed)
                    {
                        return;
                    }

                    if (!RecordWaiting())
                    {
                        Monitor.Wait(_recordLock);
                    }
                }
            }
        }
        finally
        {
            lock (_recordLock)
            {
                _recording = false;
                _recordEnded = true;
                Monitor.PulseAll(_recordLock);
            }

            _recorder?.Dispose();
        }
    }

    /// <summary>Whether the recorder has a frame to replay or a new start to take; under <c>_recordLock</c>.</summary>
    private bool RecordWaiting() =>
        _recorderGeneration != _recordGeneration || (_recorderFrame < _frames.Count && _frames[_recorderFrame].Gates is not null);

    /// <summary>
    /// Replays one rendered frame of the record on the recorder's host and takes the snapshot due after it: the recorder's
    /// thread calls it in a loop, and a render does before <see cref="RecordBehind"/>.
    /// </summary>
    /// <returns>Whether it replayed a frame; false once caught up with the frames rendered, or disposed.</returns>
    internal bool RecordFrame()
    {
        DemoHost? replaced = null;
        (double Time, ViewGates Gates) frame = default;
        bool replaying;
        int ran;
        int generation;
        lock (_recordLock)
        {
            if (_disposed)
            {
                return false;
            }

            if (_recorderGeneration != _recordGeneration)
            {
                _recorderGeneration = _recordGeneration;
                _recorderLast = _recorderRestart ?? _snapshots[0];
                _recorderFrame = _recorderLast.Frame;
                replaced = _recorder;
                _recorder = null;
            }

            // A landing at this frame starts a segment: the frames after it follow from the landing, not from playing on.
            if (SnapshotAt(_recorderFrame) is { } landing && !ReferenceEquals(landing, _recorderLast))
            {
                _recorderLast = landing;
                replaced ??= _recorder;
                _recorder = null;
            }

            replaying = _recorderFrame < _frames.Count && _frames[_recorderFrame].Gates is not null;
            if (replaying)
            {
                frame = (_frames[_recorderFrame].Time, _frames[_recorderFrame].Gates!.Value);
                _recorderFrame++;
            }

            _recording = replaying;
            ran = _recorderFrame;
            generation = _recorderGeneration;
            Monitor.PulseAll(_recordLock);
        }

        replaced?.Dispose();
        if (!replaying)
        {
            return false;
        }

        Snapshot last = _recorderLast!;
        DemoHost host = _recorder ??= DemoHost.FromCheckpoint(last.Host);
        long replayed = System.Diagnostics.Stopwatch.GetTimestamp();
        host.RunFrame(frame.Time);
        host.RenderView(frame.Gates);
        if (host.Synced)
        {
            // A seek back replays these very frames from a snapshot, so their rate is the seek's (B940).
            _spacing.Replayed(frame.Time, System.Diagnostics.Stopwatch.GetElapsedTime(replayed).TotalSeconds);
        }

        if (!host.Synced || !Due(last, host))
        {
            return true;
        }

        long at = System.Diagnostics.Stopwatch.GetTimestamp();
        int collections = GC.CollectionCount(0);
        TimeSpan paused = GC.GetTotalPauseDuration();
        Snapshot taken = new(ran, host.PlaybackTick, host.DrawnTick, Synced: true, Copy(host));
        SnapshotTiming cost = new(0, host.PlaybackTick, System.Diagnostics.Stopwatch.GetElapsedTime(at).TotalMilliseconds,
            GC.CollectionCount(0) - collections, (GC.GetTotalPauseDuration() - paused).TotalMilliseconds, Environment.CurrentManagedThreadId,
            _spacing.Inputs);
        lock (_recordLock)
        {
            // A record changed meanwhile starts the recorder again, and this snapshot is of a playthrough no longer drawn.
            if (generation == _recordGeneration)
            {
                // Before a landing at or after its frame, which a recorder behind playback has yet to reach.
                int index = _snapshots.FindIndex(snapshot => snapshot.Frame >= ran);
                _snapshots.Insert(index < 0 ? _snapshots.Count : index, taken);
                _recorderLast = taken;
                _snapshotCost = cost with { Taken = _snapshotCost.Taken + 1 };
            }
        }

        return true;
    }

    /// <summary>The last snapshot at a frame, or null; under <c>_recordLock</c>. The snapshots are in frame order.</summary>
    private Snapshot? SnapshotAt(int frame)
    {
        for (int i = _snapshots.Count - 1; i >= 0 && _snapshots[i].Frame >= frame; i--)
        {
            if (_snapshots[i].Frame == frame)
            {
                return _snapshots[i];
            }
        }

        return null;
    }

    /// <summary>Whether a host has played far enough past the last snapshot to take another.</summary>
    private bool Due(Snapshot last, DemoHost host) =>
        !last.Synced || host.PlaybackTick >= last.Tick + (_spacing.Seconds / host.IntervalPerTick);

    /// <summary>
    /// A host's checkpoint, its size measured for the spacing (B940): what the copy allocated on this thread, less the
    /// copier's own map. What snapshots share is not in it: the property bags no packet wrote since, and the events heard.
    /// </summary>
    private DemoHost Copy(DemoHost host)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        DemoHost copy = host.Checkpoint();
        _spacing.Copied(GC.GetAllocatedBytesForCurrentThread() - before - StateCopy.MapGrowth);
        return copy;
    }

    /// <summary>Plays to the first frame after `dem_synctick` at or past a tick, or to `dem_stop`.</summary>
    /// <param name="tick">The demo tick.</param>
    /// <param name="viewerFrameTime">The frame time past the frames played, as <see cref="DemoHost.RequireFrameTime"/> takes it.</param>
    /// <param name="gates">
    /// What a frame past the frames played renders, and the landed frame is held with (<see cref="DemoHost.RenderHeld"/>).
    /// A recorded frame replays with its own.
    /// </param>
    /// <returns>Whether it landed; false, with the host untouched, while the walk has yet to reach the target (D284).</returns>
    public bool Seek(int tick, double viewerFrameTime, ViewGates gates)
    {
        DemoHost.RequireFrameTime(viewerFrameTime, nameof(viewerFrameTime));
        RenderPending();
        _gates = gates;
        return Rendered(Replay(tick, (at, _) => at < tick, (at, _) => at <= tick, host => host.PlaybackTick >= tick, viewerFrameTime), gates);
    }

    /// <summary>Renders a frame that drew, with <paramref name="gates"/>: what the overloads taking gates add.</summary>
    private bool Rendered(bool drawn, ViewGates gates)
    {
        if (drawn)
        {
            Render(gates);
        }

        return drawn;
    }

    /// <summary>
    /// Whether a replay from a drawn tick to the target runs no farther than a seek from a snapshot can: the widest gap
    /// between snapshots, the spacing now (which the gap still open can reach), or <see cref="NearJumpSeconds"/> when
    /// snapshots are closer than that.
    /// </summary>
    private bool Near(double from, double target) =>
        (target - from) * Host.IntervalPerTick <= Math.Max(Math.Max(_spacing.Seconds, WidestGap()), NearJumpSeconds);

    /// <summary>
    /// The widest gap a seek can replay across, read from the snapshots held, so one dropped leaves nothing behind (B940,
    /// reviews 21 to 24): between consecutive snapshots of the record and of the walk. Not behind the unsynced start; behind
    /// a landing only up to the ground drawn before the jump, since the ground it skipped a seek lands in from the walk
    /// (review 25, Sonnet). Drawing thread only, as every use of `_landings` is; the lock is for `_snapshots`, which the
    /// recorder inserts into.
    /// </summary>
    internal double WidestGap()
    {
        int widest = 0;
        lock (_recordLock)
        {
            for (int i = 1; i < _snapshots.Count; i++)
            {
                Snapshot after = _snapshots[i];
                int end = _landings.TryGetValue(after.Frame, out Landing? at) && ReferenceEquals(at.Snapshot, after)
                    ? at.DrawnBefore.Tick
                    : after.Tick;
                if (_snapshots[i - 1].Synced)
                {
                    widest = Math.Max(widest, end - _snapshots[i - 1].Tick);
                }
            }
        }

        lock (_aheadLock)
        {
            for (int i = 1; i < _ahead.Count; i++)
            {
                widest = Math.Max(widest, _ahead[i].Tick - _ahead[i - 1].Tick);
            }
        }

        return widest * Host.IntervalPerTick;
    }

    /// <summary>
    /// Draws a demo tick, fraction and all, as the viewer's clock asks each frame: a played frame of the time to it, or,
    /// after a jump, behind the tick drawn or before `dem_synctick`, a replay to the first frame drawing it or later (D270;
    /// at it exactly when playing drew it, since the replay runs that playthrough's frames).
    /// </summary>
    /// <param name="tick">The demo tick to draw: finite.</param>
    /// <param name="jumped">Whether the viewer jumped to it (a seek, a scrub, a load) rather than played to it.</param>
    /// <param name="gates">
    /// What a played frame, or a frame past the frames played, renders. A recorded frame replays with its own; a frame
    /// already drawn, and the frame a replay lands on, is held with them (<see cref="DemoHost.RenderHeld"/>, D279).
    /// </param>
    /// <returns>
    /// Whether the host draws it; false, with the host untouched, while the walk has yet to reach a jump's target (D284).
    /// </returns>
    public bool AdvanceTo(double tick, bool jumped, ViewGates gates)
    {
        RenderPending();
        _gates = gates;
        return Rendered(AdvanceTo(tick, jumped), gates);
    }

    /// <summary>
    /// <see cref="AdvanceTo(double, bool, ViewGates)"/> without the render, which <see cref="Render"/> then runs with the
    /// gates the frame's own view decided: a played frame waits for it, and asking again for the tick drawn plays nothing
    /// and renders nothing. A frame past the frames played renders with the gates last given.
    /// </summary>
    /// <param name="tick">The demo tick to draw: finite.</param>
    /// <param name="jumped">Whether the viewer jumped to it (a seek, a scrub, a load) rather than played to it.</param>
    /// <returns>
    /// Whether the host draws it; false, with the host untouched, while the walk has yet to reach a jump's target (D284).
    /// </returns>
    public bool AdvanceTo(double tick, bool jumped)
    {
        // A non-finite tick reaches no frame, so its replay would play to `dem_stop`.
        if (!double.IsFinite(tick))
        {
            throw new ArgumentOutOfRangeException(nameof(tick), tick, "A tick is finite.");
        }

        // Within a millionth of a second is the tick already drawn: a paused viewer asks again for the tick it reached,
        // which the host's remainder holds only to the last bit. Behind the tick drawn but past the frame before: the
        // frame now drawn is the first to draw it. Ahead after `dem_stop`: nothing more is played. "Past" by a millionth
        // of a second: a frame landed on a tick through the float `host_frametime` stops a hair short of it, and a strict
        // compare would keep the later frame. Each holds the frame drawn, which steps nothing (D279).
        if (Holds(tick))
        {
            return true;
        }

        double ahead = (tick - Host.DrawnTick) * Host.IntervalPerTick;

        // `host_framerate` is the frame's time itself (`Host_FilterTime`, `0x1801a1920`), not the way between two ticks, which rounds to one
        // float or its neighbor: an animation event a frame into its sequence then fired in one film and not in the next (B1042). The clock moves by
        // the same number (`PlaybackPresenter.FixedStep`), so the two stay within a double's rounding; any other way is a pause's end or a seek's.
        if (FixedStep?.Invoke() is { } step && Math.Abs(ahead - step) < SameFrameSeconds)
        {
            ahead = step;
        }

        // A played frame is one frame however long it runs (B931): `Host_FilterTime` (engine.dll `0x1801a1920`) caps it at a
        // tenth of a second times the timescale, which the viewer's clock does (`PlaybackPresenter.MaximumFrameSeconds`),
        // and the engine skips only on `demo_gototick`.
        if (!jumped && Host.Synced && ahead > 0d)
        {
            _frameTime = ahead;
            Step(ahead, drawn: null);
            return true;
        }

        return Replay(
            tick,
            (_, drawn) => drawn < tick,
            (_, drawn) => (drawn - tick) * Host.IntervalPerTick < SameFrameSeconds,
            host => (tick - host.DrawnTick) * host.IntervalPerTick < SameFrameSeconds,
            _frameTime ?? Host.IntervalPerTick);
    }

    /// <summary>
    /// Whether a jump to <paramref name="tick"/> would wait on the walk now (D284): what <see cref="AdvanceTo(double, bool)"/> answers
    /// false for, asked without running or restoring anything. The seek path holds the frame drawn while it is true, as
    /// TF2's skip freezes the screen (D292). The answer is kept: the walk runs at normal priority up to a tick last
    /// answered true for (<see cref="WalkPriority"/>), and a jump that does not wait takes its place.
    /// </summary>
    /// <param name="tick">The jump's target.</param>
    /// <returns>Whether the jump would wait.</returns>
    public bool WaitsFor(double tick)
    {
        bool waits = double.IsFinite(tick) && !Holds(tick) &&
            PlanReplay(tick, (_, drawn) => drawn < tick, (_, drawn) => (drawn - tick) * Host.IntervalPerTick < SameFrameSeconds).Waits;

        Volatile.Write(ref _awaited, waits ? tick : double.NegativeInfinity);
        return waits;
    }

    /// <summary>The tick the last jump asked about waits on the walk for (<see cref="WaitsFor"/>); negative infinity when it does not wait.</summary>
    private double _awaited = double.NegativeInfinity;

    /// <summary>
    /// The walk's priority now: below normal, but normal until it passes a tick a jump waits for (B1000). TF2's skip is read
    /// on the main thread, and below normal the walk waits behind any program that keeps the processors busy.
    /// </summary>
    internal ThreadPriority WalkPriority =>
        _walked.Drawn < Volatile.Read(ref _awaited) ? ThreadPriority.Normal : ThreadPriority.BelowNormal;

    /// <summary>
    /// Waits until a jump to <paramref name="tick"/> can land (<see cref="WaitsFor"/>), as `demo_gototick` reads every packet
    /// to its target before it returns. Returns at once with no walk on its own thread: nothing more comes by waiting.
    /// </summary>
    /// <param name="tick">The jump's target.</param>
    public void AwaitWalk(double tick)
    {
        lock (_walkSignal)
        {
            while (_walk is not null && WaitsFor(tick))
            {
                Monitor.Wait(_walkSignal);
            }
        }
    }

    /// <summary>
    /// Whether the frame drawn answers <paramref name="tick"/> as it is: the tick already drawn, a tick behind it but past
    /// the frame before, or ahead after `dem_stop` (D279).
    /// </summary>
    private bool Holds(double tick)
    {
        double ahead = (tick - Host.DrawnTick) * Host.IntervalPerTick;
        return Math.Abs(ahead) < SameFrameSeconds ||
            (ahead < 0d && Host.Synced && (tick - _previousDrawn) * Host.IntervalPerTick >= SameFrameSeconds) || (ahead > 0d && Host.Stopped);
    }

    /// <summary>
    /// Restores the latest snapshot the target is not yet reached at, then plays to the target. Past the ground drawn on
    /// from that snapshot, the walk's latest snapshot before the target lands it, when that is past the ground too (D284).
    /// </summary>
    /// <param name="target">The target tick, to judge how far a replay would run.</param>
    /// <param name="before">Whether a playback tick and drawn tick come before the target.</param>
    /// <param name="notPast">Whether a playback tick and drawn tick are not past the target, as a landing's own frame.</param>
    /// <param name="reached">Whether a host has reached the target.</param>
    /// <param name="viewerFrameTime">The frame time past the frames recorded.</param>
    /// <returns>Whether it landed; false while a walk under way has yet to reach a target in ground never drawn.</returns>
    /// <remarks>A frame past the frames recorded renders with the gates last given; the landed frame is left to <see cref="Render"/>.</remarks>
    private bool Replay(
        double target,
        Func<int, double, bool> before,
        Func<int, double, bool> notPast,
        Func<DemoHost, bool> reached,
        double viewerFrameTime)
    {
        RenderPending();

        (Snapshot start, int? skipped, Snapshot? ahead, bool hostNear, bool waits) = PlanReplay(target, before, notPast);

        // The walk will get nearer: the owner's choice is to wait for it rather than replay the rest here (D284); the seek
        // path holds the last frame landed meanwhile, as TF2's skip freezes it (D292, `WaitsFor`).
        if (waits)
        {
            return false;
        }

        if (ahead is not null && !hostNear)
        {
            Land(ahead, skipped, viewerFrameTime);
        }
        else
        {
            // The latest start the landing frame comes after: that snapshot, or the frame now drawn. A landing at the
            // frame now drawn but not restored is another segment's ground, so the host there is not on it.
            bool currentBefore = !Host.Stopped && !(Host.Synced && reached(Host));
            bool otherSegment = start.Frame == _frame && !ReferenceEquals(start, _restoredFrom) &&
                _landings.TryGetValue(_frame, out Landing? here) && ReferenceEquals(here.Snapshot, start);
            if (!currentBefore || start.Frame > _frame || otherSegment)
            {
                Restore(start);
            }
        }

        // ponytail: past the frames played the viewer's frame time is a guess, and one that runs no tick never arrives; a
        // millisecond is the floor (the 1000 fps target). The viewer saying how long its frames are would replace both.
        double pastPlayed = Math.Max(viewerFrameTime, ShortestReplayFrameSeconds);
        while (!Host.Stopped && !(Host.Synced && reached(Host)))
        {
            if (_frame < _frames.Count)
            {
                Step(_frames[_frame].Time, _frames[_frame].Gates ?? _gates);
            }
            else
            {
                Step(pastPlayed, _gates);
            }
        }

        // The landed frame is held with the viewer's gates by `Render` (D279): a restored snapshot or a recorded frame drew
        // its own, and a host already at the target or stopped ran no frame.
        return true;
    }

    /// <summary>
    /// Where a replay to <paramref name="target"/> would start, and whether it would wait on the walk; reads only.
    /// </summary>
    /// <param name="target">The target tick.</param>
    /// <param name="before">Whether a playback tick and drawn tick come before the target.</param>
    /// <param name="notPast">Whether a playback tick and drawn tick are not past the target, as a landing's own frame.</param>
    /// <returns>The latest snapshot before the target, the landing that skipped past it, the walk's snapshot to land from,
    /// whether the host now drawn is near enough to play on, and whether the jump waits.</returns>
    private (Snapshot Start, int? Skipped, Snapshot? Ahead, bool HostNear, bool Waits) PlanReplay(
        double target,
        Func<int, double, bool> before,
        Func<int, double, bool> notPast)
    {
        // The latest snapshot of the record before the target, and the end of the ground drawn on from it: the record's
        // end, or where a later jump left it. Past that end nothing was drawn, so there is nothing there to match (D270).
        Snapshot start;
        lock (_recordLock)
        {
            start = _snapshots.FindLast(snapshot => !snapshot.Synced || before(snapshot.Tick, snapshot.Drawn))!;
        }

        int? skipped = NextLanding(start);

        // A target the next landing does not pass is the landing's frame, and the record goes on from it: before is
        // strict, so the landing alone is not the latest snapshot before the target. For a seek that is the landing's
        // own playback tick; for a drawn tick, its own drawn tick.
        if (skipped is { } at && notPast(_landings[at].Snapshot.Tick, _landings[at].Snapshot.Drawn))
        {
            start = _landings[at].Snapshot;
            skipped = NextLanding(start);
        }

        (int Tick, double Drawn) drawnEnd = skipped is { } next ? _landings[next].DrawnBefore : _recordEnd;
        bool pastDrawn = before(drawnEnd.Tick, drawnEnd.Drawn);

        // The walk's state before its snapshots: a walk that passes the target between the two reads has listed the
        // snapshot that lands it.
        bool walking = pastDrawn && Walking(before);
        Snapshot? ahead = pastDrawn ? Ahead(before) : null;
        ahead = ahead is not null && ahead.Tick > drawnEnd.Tick ? ahead : null;

        // A target within a spacing of the host now drawn is played to here, as a short skip is (a hitch is a played frame
        // and never reaches this, B931): a jump
        // lands from the walk only when it would otherwise replay farther than a seek from a snapshot does. A walk snapshot
        // past the host is nearer the target, so when it saves more than a quarter second it wins: a spacing picked from
        // memory can be a minute or more (B940), and the host would replay all of it here.
        bool hostNear = !Host.Stopped && before(Host.PlaybackTick, Host.DrawnTick) && Near(Host.DrawnTick, target) &&
            (ahead is null || (ahead.Drawn - Host.DrawnTick) * Host.IntervalPerTick <= NearJumpSeconds);

        // The walk will get nearer than the host or its snapshot: wait for it.
        bool waits = walking && !hostNear && (ahead is null || !Near(ahead.Drawn, target));

        return (start, skipped, ahead, hostNear, waits);
    }

    /// <summary>
    /// Lands a jump from the walk's snapshot as a new segment at the end of the record (D284).
    /// </summary>
    /// <param name="ahead">The walk's snapshot.</param>
    /// <param name="skipped">The landing of a later jump that skipped the ground this one lands in, or null.</param>
    /// <param name="viewerFrameTime">The frame time of a first frame, when none is recorded.</param>
    /// <remarks>That first frame renders with the gates last given.</remarks>
    private void Land(Snapshot ahead, int? skipped, double viewerFrameTime)
    {
        // Into ground a later jump skipped: what was drawn after that jump no longer follows from here, so this lands
        // where it did and the record from there is dropped, as playing through it would.
        if (skipped is { } next)
        {
            _recordEnd = _landings[next].DrawnBefore;
            Forget(next, _landings[next].Snapshot);
        }

        // A landing at frame 0 would share the start snapshot's frame: the opening frame is this playback's own.
        if (_frames.Count == 0)
        {
            Step(Math.Max(viewerFrameTime, ShortestReplayFrameSeconds), _gates);
        }

        // A landing already at that frame ran no frame of its own, so this one replaces it, after the same drawn ground.
        _frame = _frames.Count;
        (int Tick, double Drawn) drawnBefore = _recordEnd;
        Snapshot landing = ahead with { Frame = _frame };
        lock (_recordLock)
        {
            if (_landings.Remove(_frame, out Landing? replaced))
            {
                _snapshots.RemoveAll(snapshot => ReferenceEquals(snapshot, replaced.Snapshot));
                drawnBefore = replaced.DrawnBefore;

                // A recorder that reached the landing replaced ran nothing from it (it ran no frame): it starts from this one.
                if (ReferenceEquals(_recorderLast, replaced.Snapshot))
                {
                    _recorderLast = landing;
                }
            }

            // The recorder starts again from the landing once it reaches the landing's frame: the frames after it are this
            // segment's, and those before it still need the snapshots it has yet to take.
            _snapshots.Add(landing);
        }

        _landings[_frame] = new Landing(landing, drawnBefore);
        _recordEnd = (landing.Tick, landing.Drawn);
        Restore(landing);
    }

    /// <summary>
    /// The frame of the first landing after a snapshot's, or null: where the ground drawn on from that snapshot ends. A
    /// snapshot taken at a landing's frame by playing up to it comes before that landing.
    /// </summary>
    private int? NextLanding(Snapshot snapshot) =>
        _landings.Where(pair => pair.Key > snapshot.Frame || (pair.Key == snapshot.Frame && !ReferenceEquals(pair.Value.Snapshot, snapshot)))
            .Select(pair => (int?)pair.Key)
            .Min();

    /// <summary>Replaces the host with a snapshot's copy, at the snapshot's frame.</summary>
    private void Restore(Snapshot snapshot)
    {
        Host.Dispose();
        Host = DemoHost.FromCheckpoint(snapshot.Host);
        _frame = snapshot.Frame;
        _restoredFrom = snapshot;
        _previousDrawn = double.NaN;
    }

    /// <summary>The walk's latest snapshot before the target, or null.</summary>
    private Snapshot? Ahead(Func<int, double, bool> before)
    {
        lock (_aheadLock)
        {
            return _ahead.FindLast(snapshot => before(snapshot.Tick, snapshot.Drawn));
        }
    }

    /// <summary>
    /// Starts the walk ahead of playback (D284) on its own thread, once: a host of its own plays the demo one tick a frame
    /// from the start to `dem_stop`, snapshotting at this playback's spacing.
    /// </summary>
    /// <returns>The walk, done at `dem_stop` or once this playback is disposed; faulted if the demo fails to play.</returns>
    /// <remarks>
    /// A thread of its own at below-normal priority: a whole demo's decode on the pool would
    /// starve the frame's workers. Normal while a jump waits on it (<see cref="WalkPriority"/>).
    /// </remarks>
    public Task WalkAhead() =>
        _walk ??= Task.Factory.StartNew(Walk, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private void Walk()
    {
        ThreadPriority priority = Thread.CurrentThread.Priority = WalkPriority;
        try
        {
            // Each call runs one frame of the walk.
            while (WalkFrame())
            {
                if (priority != WalkPriority)
                {
                    priority = Thread.CurrentThread.Priority = WalkPriority;
                }
            }
        }
        finally
        {
            // Ended, by `dem_stop`, disposal or a throw: a reader waiting on it is let go.
            lock (_walkSignal)
            {
                _walkEnded = true;
                Monitor.PulseAll(_walkSignal);
            }

            _walker?.Dispose();
        }
    }

    /// <summary>
    /// What the walk holds of the whole demo once it has read `dem_stop`: every corpse, the clock they were made on, and
    /// everybody `userinfo` named, and what the client threw (<see cref="ClientEntityList.ClientTempModels"/>). Null before
    /// that, or when the walk ended any other way.
    /// </summary>
    public (IReadOnlyList<SceneRagdoll> Corpses, ClientClock Clock, IReadOnlyDictionary<int, PlayerInfo> Roster, IClientFrameStep? Thrown)? Walked =>
        _walkEnded && !_disposed && _walker is { Stopped: true, Table: { } table } walker
            ? (walker.Corpses.All, table.Clock, walker.Roster, walker.Entities?.ClientTempModels)
            : null;

    /// <summary>Each player's earliest stated team and class, as far as the walk has played (D217, above the engine).</summary>
    public FirstStatedRoster FirstStated { get; } = new();

    private void Wake()
    {
        lock (_walkSignal)
        {
            Monitor.PulseAll(_walkSignal);
        }
    }

    /// <summary>The walk's own host, for a probe that steps it; null before its first frame.</summary>
    internal DemoHost? Walker => _walker;

    /// <summary>How far the walk has played, in demo ticks.</summary>
    internal int WalkedTick => _walked.Tick;

    /// <summary>
    /// Runs one frame of the walk, snapshotting it when due: the walk's thread calls it in a loop, and a test steps it.
    /// </summary>
    /// <returns>Whether it ran a frame; false at `dem_stop` or once disposed, when the walk has ended.</returns>
    internal bool WalkFrame()
    {
        if (_disposed || (_walker ??= NewHost()).Stopped)
        {
            _walkEnded = true;
            return false;
        }

        // Ground never drawn, so no frame's gates to replay: rendered whole, so a snapshot does not depend on when the walk's
        // thread ran. A playthrough's frames with closed gates write back otherwise (finding 118, D270 divergence).
        _walker.RunFrame(_walker.IntervalPerTick);
        _walker.RenderView(ViewGates.Drawn);
        _walker.StatedInto(FirstStated);
        _walkFrames++;
        Snapshot? taken = null;
        if (_walker.Synced && (_walkLast is null || Due(_walkLast, _walker)))
        {
            taken = _walkLast = new Snapshot(_walkFrames, _walker.PlaybackTick, _walker.DrawnTick, Synced: true, Copy(_walker));
        }

        lock (_aheadLock)
        {
            if (taken is not null)
            {
                _ahead.Add(taken);
            }

            _walked = _walker.Synced ? (_walker.PlaybackTick, _walker.DrawnTick) : _walked;
        }

        // Every frame, not only a snapshot's: a jump lands once the walk passes its target (`AwaitWalk`).
        Wake();
        return true;
    }

    /// <summary>Whether a walk has started, has not ended, and has yet to reach the target.</summary>
    private bool Walking(Func<int, double, bool> before)
    {
        if ((_walk is null && _walker is null) || _walkEnded)
        {
            return false;
        }

        lock (_aheadLock)
        {
            return before(_walked.Tick, _walked.Drawn);
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// A walk or recorder on its thread stops at its next frame and disposes its own host; a stepped one is disposed here.
    /// </remarks>
    public void Dispose()
    {
        lock (_recordLock)
        {
            _disposed = true;
            Monitor.PulseAll(_recordLock);
        }

        Host.Dispose();
        if (_walk is null)
        {
            _walker?.Dispose();
        }

        if (_record is null)
        {
            _recorder?.Dispose();
        }
    }

    /// <summary>Whether a render leaves the recorder behind, before <see cref="RecordBehind"/>: for tests of a lagging one.</summary>
    internal bool RecorderHeld { get; set; }

    /// <summary>The drawn tick of the walk's first snapshot at or after one, or null: for tests that land on one.</summary>
    internal double? WalkSnapshotFrom(double drawn)
    {
        lock (_aheadLock)
        {
            return _ahead.Find(snapshot => snapshot.Drawn >= drawn)?.Drawn;
        }
    }

    /// <summary>The frame and playback tick of each snapshot the record holds, in order: for tests.</summary>
    internal IReadOnlyList<(int Frame, int Tick)> SnapshotsHeld
    {
        get
        {
            lock (_recordLock)
            {
                return [.. _snapshots.Select(snapshot => (snapshot.Frame, snapshot.Tick))];
            }
        }
    }

    /// <summary>Blocks until the recorder has caught up with the frames rendered, or the playback is disposed: for tests.</summary>
    internal void WaitForRecorder()
    {
        lock (_recordLock)
        {
            while (_record is not null && !_disposed && !_recordEnded && (_recording || RecordWaiting()))
            {
                Monitor.Wait(_recordLock);
            }
        }
    }

    /// <summary>The host as it stood after a frame.</summary>
    /// <param name="Frame">Frames run before it.</param>
    /// <param name="Tick">Its playback tick.</param>
    /// <param name="Drawn">Its drawn tick (<see cref="DemoHost.DrawnTick"/>).</param>
    /// <param name="Synced">Whether `dem_synctick` was read; the start's snapshot is not.</param>
    /// <param name="Host">The copy, never played.</param>
    private sealed record Snapshot(int Frame, int Tick, double Drawn, bool Synced, DemoHost Host);

    /// <summary>A jump's landing in the record (D284).</summary>
    /// <param name="Snapshot">The walk's snapshot it landed from, at the landing's frame.</param>
    /// <param name="DrawnBefore">The playback and drawn ticks where the ground drawn before the jump ended.</param>
    private sealed record Landing(Snapshot Snapshot, (int Tick, double Drawn) DrawnBefore);
}

/// <summary>What the playback's snapshots cost (<see cref="DemoPlayback.SnapshotCost"/>).</summary>
/// <param name="Taken">Snapshots taken while playing.</param>
/// <param name="Tick">The last one's playback tick.</param>
/// <param name="Milliseconds">The last one's copy, timed.</param>
/// <param name="Collections">Generation 0 collections during that copy.</param>
/// <param name="PausedMilliseconds">The runtime's pause for collections during that copy, any thread's.</param>
/// <param name="CopiedOn">The managed thread that copied it.</param>
/// <param name="Spacing">The spacing just after that copy, with what it was picked from (<see cref="SnapshotSpacing.Inputs"/>).</param>
public readonly record struct SnapshotTiming(
    int Taken,
    int Tick,
    double Milliseconds,
    int Collections,
    double PausedMilliseconds,
    int CopiedOn,
    (double Seconds, long FreeBytes, long LargestCopyBytes, double ReplayRate) Spacing);
