using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The playback side of the vision flags (B873 review 12d): one <see cref="VisionStep"/> over a recording's inputs,
/// rendered once per drawn frame, as `OnRenderStart` does (`cdll_client_int.cpp:2151`, `:2194`).
/// </summary>
/// <remarks>
/// **A render is open until the next one starts**: its `UpdateLocalPlayerVisionFlags` is computed when the frame is shown,
/// and its `OnDataChanged`s run when the next frame begins — before that frame's packets, as the engine's render precedes
/// the next `ReadPacket`. That lets a later show inside the SAME host frame (same read tick) replace the open render, which
/// the engine computes once after all of the host frame's loops; a replaced render leaves no cache fill behind.
/// </remarks>
internal sealed class VisionRenders
{
    private LocalVisionHistory? _history;

    private VisionStep? _step;

    /// <summary>How many commands the step has applied.</summary>
    private int _read;

    /// <summary>The commands the renders so far have read: where the next frame's packets start (B873 review 14, item 3).</summary>
    internal int ReadSoFar => _read;

    /// <summary>The read tick of the open render; null when none is open.</summary>
    private double? _open;

    /// <summary>The host frame of the open render (<see cref="Frame"/>); null for a show outside one.</summary>
    private long? _openHostFrame;

    /// <summary>The host frame of the show <see cref="Frame"/> is making, which its render opens under.</summary>
    private long? _showingHostFrame;

    /// <summary>Every render since the last reload: the commands it had read, the tick it drew, its flags.</summary>
    private readonly List<(int Reads, double Tick, LocalVisionFlags Flags)> _log = [];

    /// <summary>Whether the open render is <see cref="_log"/>'s last entry: a render that read nothing new is not logged.</summary>
    private bool _openLogged;

    /// <summary>The tick the last render drew; a frame whose read tick it is reads on from <see cref="_read"/>.</summary>
    private double _lastTick = double.NaN;

    /// <summary>Whether <see cref="Plaque"/> is already this coming reload's (<see cref="TakePlaque"/>).</summary>
    private bool _plaqueTaken;

    /// <summary>
    /// A replay from the file's start, its loops' renders in order: the log a reload rebuilds up to a checkpoint. Of
    /// <see cref="_history"/>'s recording, which only a reload changes.
    /// </summary>
    private readonly List<(int Reads, double Tick, LocalVisionFlags Flags)> _grid = [];

    /// <summary>The step after every <see cref="CheckpointLoops"/>th loop of a replay from the file's start, never run on.</summary>
    private readonly List<VisionStep> _checkpoints = [];

    /// <summary>
    /// How many read loops apart a reload's checkpoints are; 0 keeps none (B873 review 13, item 2). A backward jump —
    /// reverse play (D246, above Valve) on every frame, a capture's back skip — restores the last checkpoint at or before
    /// its target and replays only from there, which reads exactly what a replay from the file's start would. Setting it
    /// drops the checkpoints kept at the old spacing (B873 review 14, item 8).
    /// </summary>
    internal int CheckpointLoops
    {
        get => _checkpointLoops;
        set
        {
            _checkpointLoops = value;
            _grid.Clear();
            _checkpoints.Clear();
        }
    }

    private int _checkpointLoops = DefaultCheckpointLoops;

    /// <summary>Chosen by measurement (`vision-reverse`, B873 review 13b, item 1): see RISKS B873.</summary>
    internal const int DefaultCheckpointLoops = 8;

    /// <summary>How many reloads replayed from the file's start or a checkpoint: a test's count (B873 review 13, item 2).</summary>
    public int Reloads { get; private set; }

    /// <summary>How many read loops reloads have replayed: a test's and the probe's count (B873 review 13b, item 1).</summary>
    public int ReplayedLoops { get; private set; }

    /// <summary>How many renders the log keeps: a test's count (B873 review 13, item 5).</summary>
    public int Logged => _log.Count;

    /// <summary>
    /// What the last reload's loading plaque computed: its two `SCR_UpdateScreen` renders run before the reload, over the
    /// state the viewer left (`SCR_BeginLoadingPlaque`, engine.dll `0x1800e9ba0`; B873 review 11, item 9); null before any.
    /// </summary>
    public LocalVisionFlags? Plaque { get; private set; }

    /// <summary>One drawn frame's render.</summary>
    /// <param name="history">The recording.</param>
    /// <param name="frameRead">The tick read before the frame's packets; negative infinity for a jump from the file's start.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="reads">
    /// For a skip's frame, the commands its read loop ended having read (B873 review 13, item 1): a loop boundary can split
    /// a tick, so the tick drawn does not say; null reads every command at or below <paramref name="tick"/>.
    /// </param>
    /// <param name="hostFrame">
    /// The host frame showing it (`_Host_RunFrame`, counted by the presenter); null for a show outside one, which keeps the
    /// read-tick rule.
    /// </param>
    /// <returns>The render's flags.</returns>
    public LocalVisionFlags Frame(
        LocalVisionHistory history, double frameRead, double tick, int? reads = null, long? hostFrame = null)
    {
        int target = reads ?? history.ReadsThrough(tick);
        bool jump = double.IsNegativeInfinity(frameRead);
        _showingHostFrame = hostFrame;

        // The read tick is carried unchanged through a host frame's shows, so it is compared bit for bit — negative infinity
        // too: a jump's host frame shown twice (a reprojection, a second batch) is one skip, not two reloads (B873 review 13,
        // item 2). **And the host frame itself, when known** (B873 review 14, item 1): every jump reads at negative infinity,
        // so two host frames of reverse play landing on one target would otherwise merge into one render. Told apart only when
        // both are known: a show outside any host frame (a scrub) is the frame the next host frame reprojects (review 11, 2).
        bool otherHostFrame = hostFrame is { } now && _openHostFrame is { } opened && now != opened;

        if (_open is { } open && BitConverter.DoubleToInt64Bits(open) == BitConverter.DoubleToInt64Bits(frameRead)
            && !otherHostFrame && target >= _read && ReferenceEquals(history, _history))
        {
            if (jump && GoesOnAlongTheGrid(target))
            {
                Advance(target);

                return Render(tick, replace: false, frameRead);
            }

            // The same host frame: its one render comes after every loop it reads.
            Advance(target);

            return Render(tick, replace: true, frameRead);
        }

        // A frame reads on from where the render before it stopped: that render's commands when it drew the read tick, since
        // a skip's loop can stop inside a tick (B873 review 13, item 1); else every command through the read tick.
        int from = history.ReadsThrough(frameRead);

        if (jump)
        {
            from = LocalVisionHistory.LoopStart(target, 0);
        }
        else if (ReferenceEquals(history, _history) && BitConverter.DoubleToInt64Bits(_lastTick) == BitConverter.DoubleToInt64Bits(frameRead))
        {
            from = _read;
        }

        if (_step is null || !ReferenceEquals(history, _history) || jump || from < _read)
        {
            Reload(history, from);
        }
        else
        {
            // A frame that does not reload ends whatever plaque an event asked for ahead of a reload that did not come.
            _plaqueTaken = false;
            Close();

            // Commands a frame this playback never saw read: that frame's render.
            if (from > _read)
            {
                Loop(from);
            }
        }

        Advance(target);

        return Render(tick, replace: false, frameRead);
    }

    /// <summary>The flags of the render that read an update: the first whose commands reach its packet's.</summary>
    /// <param name="updateRead">The commands read through the update's packet.</param>
    /// <returns>The flags; null when no render read it.</returns>
    /// <remarks>
    /// Keyed by command (B873 review 13, item 1): a skip's loop can end inside a tick. The log's counts never fall between
    /// reloads — <see cref="Advance"/> only reads forward — so the search holds whatever ticks the renders drew (item 8).
    /// </remarks>
    public LocalVisionFlags? PlayedBy(int updateRead)
    {
        int first = FirstReaching(updateRead);

        return first < _log.Count ? _log[first].Flags : null;
    }

    /// <summary>The index of the first logged render whose commands reach <paramref name="reads"/>; the count when none does.</summary>
    /// <remarks>The log's counts only rise between reloads (<see cref="Render"/> logs a render only when it read on).</remarks>
    private int FirstReaching(int reads)
    {
        int low = 0;
        int high = _log.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (_log[middle].Reads < reads)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    /// <summary>
    /// What a game event read in the loop after <paramref name="start"/> commands found: the last render whose commands do
    /// not pass it (B873 review 13, item 6). Several loops in one host frame render once after all of them
    /// (`_Host_RunFrame`, findings/31), so an event in the frame's second loop finds the render before the frame, not one
    /// between its loops.
    /// </summary>
    /// <param name="start">The commands read before the event's loop.</param>
    /// <returns>The flags, or null with no such render.</returns>
    public LocalVisionFlags? HeardAt(int start)
    {
        int past = FirstReaching(start + 1);

        return past > 0 ? _log[past - 1].Flags : null;
    }

    /// <summary>
    /// The loading plaque's render (B873 review 13, item 3): taken once per reload, at its start or when a game event of
    /// the reload's first loop asks first — `HeardInSkip` runs before the batch's show that reloads.
    /// </summary>
    /// <param name="history">The recording the reload reads.</param>
    /// <returns>The plaque's flags; 0 with no player before it.</returns>
    public LocalVisionFlags TakePlaque(LocalVisionHistory history)
    {
        if (!_plaqueTaken)
        {
            if (_step is not null && ReferenceEquals(history, _history))
            {
                Close();
                Plaque = _step.Render();
            }
            else
            {
                Plaque = null;
            }

            _plaqueTaken = true;
        }

        return Plaque ?? default;
    }

    /// <summary>
    /// A later show of a jump's host frame past the loop its open render ended in: the skip goes on along the file-start
    /// grid (B873 review 13, item 2). The open render stands as its loop's when it ended on the grid; else no loop ended
    /// there and it is dropped. False when the show stays inside the open render's loop.
    /// </summary>
    private bool GoesOnAlongTheGrid(int target)
    {
        int last = LocalVisionHistory.LoopStart(target, 0);
        bool onGrid = _read % LocalVisionHistory.SkipBatchCommands == 0;

        if (onGrid ? target <= _read : last <= _read)
        {
            return false;
        }

        if (onGrid)
        {
            Close();
        }
        else
        {
            if (_openLogged)
            {
                _log.RemoveAt(_log.Count - 1);
            }

            _open = null;
        }

        for (int end = (_read / LocalVisionHistory.SkipBatchCommands + 1) * LocalVisionHistory.SkipBatchCommands; end <= last; end += LocalVisionHistory.SkipBatchCommands)
        {
            Loop(end);
        }

        return true;
    }

    /// <summary>The flags of the render after the loop that ended having read <paramref name="reads"/> commands; null when none did.</summary>
    /// <param name="reads">The commands read through the loop.</param>
    /// <returns>The flags, or null.</returns>
    public LocalVisionFlags? RenderedAt(int reads)
    {
        int at = FirstReaching(reads);

        return at < _log.Count && _log[at].Reads == reads ? _log[at].Flags : null;
    }

    /// <summary>
    /// A reload (`demo_gototick` backwards, `SkipToTick` `0x180074e10`, or a jump): the plaque renders over the old state,
    /// then the skip replays from the file's first command in read loops of 99, each one render.
    /// </summary>
    private void Reload(LocalVisionHistory history, int through)
    {
        TakePlaque(history);
        _plaqueTaken = false;
        Reloads++;

        if (!ReferenceEquals(history, _history))
        {
            _grid.Clear();
            _checkpoints.Clear();
        }

        _history = history;
        _open = null;
        _openLogged = false;
        _lastTick = double.NaN;
        _log.Clear();

        // The last checkpoint at or before the target: its step, and the renders of the loops before it.
        int restored = CheckpointLoops > 0 ? Math.Min(through / LocalVisionHistory.SkipBatchCommands / CheckpointLoops, _checkpoints.Count) : 0;

        if (restored > 0)
        {
            int loops = restored * CheckpointLoops;
            _step = _checkpoints[restored - 1].Clone();
            _read = loops * LocalVisionHistory.SkipBatchCommands;
            _log.AddRange(CollectionsMarshal.AsSpan(_grid)[..loops]);
        }
        else
        {
            _step = history.NewStep();
            _read = 0;
        }

        for (int end = _read + LocalVisionHistory.SkipBatchCommands; end <= through; end += LocalVisionHistory.SkipBatchCommands)
        {
            Loop(end);
            ReplayedLoops++;
            Keep(end);
        }

        if (through % LocalVisionHistory.SkipBatchCommands != 0)
        {
            Loop(through);
        }
    }

    /// <summary>
    /// Keeps a replay's loop that ended having read <paramref name="end"/> commands from the file's start, and a checkpoint
    /// every <see cref="CheckpointLoops"/> loops. Only a loop the recording has read past: the last command's inputs can
    /// still grow while the build runs. A jump's reload stops at the loop before its target, but a first frame that reads on
    /// — a fresh playback, a new recording — reloads through every command it read (B873 review 15, Gemini, which put back
    /// the guard review 14 cut; <c>Frame_ALoopEndingAtTheLastCommandRead_IsNotKeptWhileItsInputsCanGrow</c>).
    /// </summary>
    private void Keep(int end)
    {
        int loop = end / LocalVisionHistory.SkipBatchCommands;

        if (loop != _grid.Count + 1 || end >= _history!.Reads)
        {
            return;
        }

        _grid.Add(_log[^1]);

        if (CheckpointLoops > 0 && loop % CheckpointLoops == 0 && _checkpoints.Count == loop / CheckpointLoops - 1)
        {
            _checkpoints.Add(_step!.Clone());
        }
    }

    private void Loop(int end)
    {
        double read = _history!.TickOfRead(_read);
        Advance(end);
        Render(_history.TickOfRead(end), replace: false, read);
        Close();
    }

    private void Advance(int through)
    {
        for (; _read < through; _read++)
        {
            _history!.Apply(_step!, _read);
        }
    }

    /// <summary>Opens a render: `UpdateLocalPlayerVisionFlags` over what the step has read.</summary>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="replace">Whether it replaces the open render of the same host frame.</param>
    /// <param name="frameRead">The frame's read tick, which a later show of the same host frame repeats.</param>
    private LocalVisionFlags Render(double tick, bool replace, double frameRead)
    {
        LocalVisionFlags flags = _step!.Render();

        // Only a render that read on is kept (B873 review 13, item 5): every question asks for the FIRST render at a count,
        // so a paused or repeated frame adds nothing, and the log grows with the commands read, not the frames drawn.
        if (replace && _openLogged)
        {
            _log[^1] = (_read, tick, flags);
        }
        else if (_log.Count == 0 || _log[^1].Reads < _read)
        {
            _log.Add((_read, tick, flags));
            _openLogged = true;
        }
        else
        {
            _openLogged = false;
        }

        _open = frameRead;
        _openHostFrame = _showingHostFrame;
        _lastTick = tick;

        return flags;
    }

    /// <summary>The open render's `OnDataChanged`s (`:2194`), with the cache fills its computation made.</summary>
    private void Close()
    {
        if (_open is null)
        {
            return;
        }

        _step!.CommitRender();
        _step.DataChangedAll();
        _open = null;
    }
}
