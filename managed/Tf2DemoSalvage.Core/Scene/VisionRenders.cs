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
///
/// **A frame that does not read on from the last render replays the playthrough** (D270, above Valve; B876): a jump, a
/// forward skip's landing, a paused scrub or a first frame renders what playing one frame a tick from the file's start to
/// its tick renders — one render per tick that has commands (<see cref="TickEnd"/>) — so its flags, and the render each
/// update was played by, are the playthrough's whatever path reached the tick. TF2's skip reads in loops of 99 commands
/// with a render each and a loading plaque before a reload (`SkipToTick` `0x180074e10`, `CDemoPlayer::ReadPacket`
/// `0x1800741e0`); that grouping, and the plaque, are superseded here (B873 reviews 10-16 built them).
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

    /// <summary>
    /// Every read count rendered since the last reload: the commands, the tick its first render drew, that render's flags,
    /// and the flags of the last render at the count (D283 group F round 4: above the tick rate, a second frame at one count
    /// runs the first's `OnDataChanged`s and renders again).
    /// </summary>
    private readonly List<(int Reads, double Tick, LocalVisionFlags Flags, LocalVisionFlags Last)> _log = [];

    /// <summary>Whether the open render is <see cref="_log"/>'s last entry: a render that read nothing new is not logged.</summary>
    private bool _openLogged;

    /// <summary>The tick the last render drew; a frame whose read tick it is reads on from <see cref="_read"/>.</summary>
    private double _lastTick = double.NaN;

    /// <summary>
    /// The playthrough's renders from the file's start, one per tick with commands: the log a reload rebuilds up to a
    /// checkpoint. Of <see cref="_history"/>'s recording, which only a reload changes.
    /// </summary>
    private readonly List<(int Reads, double Tick, LocalVisionFlags Flags, LocalVisionFlags Last)> _grid = [];

    /// <summary>The step after every <see cref="CheckpointRenders"/>th render of the playthrough, never run on.</summary>
    private readonly List<VisionStep> _checkpoints = [];

    /// <summary>
    /// How many of the playthrough's renders apart a reload's checkpoints are; 0 keeps none (B873 review 13, item 2). A
    /// reload restores the last checkpoint at or before its target and replays only from there, which reads exactly what a
    /// replay from the file's start would. Setting it drops the checkpoints kept at the old spacing (B873 review 14, item 8).
    /// </summary>
    internal int CheckpointRenders
    {
        get => _checkpointRenders;
        set
        {
            _checkpointRenders = value;
            _grid.Clear();
            _checkpoints.Clear();
        }
    }

    private int _checkpointRenders = DefaultCheckpointRenders;

    /// <summary>
    /// Two of the scene's checkpoint spans' worth of a tick-a-packet recording (B876): a reload replays at most this many
    /// renders, and z1800's 57,549 ticks keep about 225 step copies.
    /// </summary>
    internal const int DefaultCheckpointRenders = 256;

    /// <summary>How many reloads replayed from the file's start or a checkpoint: a test's count (B873 review 13, item 2).</summary>
    public int Reloads { get; private set; }

    /// <summary>How many of the playthrough's renders reloads have replayed: a test's count (B873 review 13b, item 1).</summary>
    public int ReplayedRenders { get; private set; }

    /// <summary>
    /// Whether the last render replaced its count's first, a show of the same host frame again (one render per host frame,
    /// `cdll_client_int.cpp:2151`, `:2194`), rather than being a later render at the count.
    /// </summary>
    internal bool ReplacedFirst { get; private set; }

    /// <summary>How many renders the log keeps: a test's count (B873 review 13, item 5).</summary>
    public int Logged => _log.Count;

    /// <summary>One drawn frame's render.</summary>
    /// <param name="history">The recording.</param>
    /// <param name="frameRead">The tick read before the frame's packets; negative infinity for a jump.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="hostFrame">
    /// The host frame showing it (`_Host_RunFrame`, counted by the presenter); null for a show outside one, which keeps the
    /// read-tick rule.
    /// </param>
    /// <returns>The render's flags.</returns>
    public LocalVisionFlags Frame(LocalVisionHistory history, double frameRead, double tick, long? hostFrame = null)
    {
        int target = history.ReadsThrough(tick);
        bool jump = double.IsNegativeInfinity(frameRead);
        _showingHostFrame = hostFrame;

        // The read tick is carried unchanged through a host frame's shows, so it is compared bit for bit — negative infinity
        // too: a jump's host frame shown twice (a reprojection) is one frame, not two reloads (B873 review 13, item 2). **And
        // the host frame itself, when known** (B873 review 14, item 1): every jump reads at negative infinity, so two host
        // frames of reverse play landing on one target would otherwise merge into one render. Told apart only when both are
        // known: a show outside any host frame (a scrub) is the frame the next host frame reprojects (review 11, 2).
        bool otherHostFrame = hostFrame is { } now && _openHostFrame is { } opened && now != opened;

        if (_open is { } open && BitConverter.DoubleToInt64Bits(open) == BitConverter.DoubleToInt64Bits(frameRead)
            && !otherHostFrame && target >= _read && ReferenceEquals(history, _history))
        {
            // The same host frame: its one render comes after every packet it reads.
            Advance(target);

            return Render(tick, replace: true, frameRead);
        }

        // **Reading on** from the render before: a frame whose read tick is the tick that render drew.
        bool readsOn = !jump && _step is not null && ReferenceEquals(history, _history)
            && BitConverter.DoubleToInt64Bits(_lastTick) == BitConverter.DoubleToInt64Bits(frameRead);

        if (readsOn)
        {
            Close();
        }
        else
        {
            // **Anything else replays the playthrough to the tick before the frame's packets** (D270): a jump's frame reads
            // its own tick's packets after every earlier tick rendered once, as the playthrough's frame at that tick does.
            Reload(history, Math.Min(jump ? history.ReadsThrough(tick - 1d) : history.ReadsThrough(frameRead), target));
        }

        Advance(target);

        return Render(tick, replace: false, frameRead);
    }

    /// <summary>The flags of the render that read an update: the first whose commands reach its packet's.</summary>
    /// <param name="updateRead">The commands read through the update's packet.</param>
    /// <returns>The flags; null when no render read it.</returns>
    /// <remarks>
    /// Keyed by command (B873 review 13, item 1). The log's counts never fall between reloads — <see cref="Advance"/> only
    /// reads forward — so the search holds whatever ticks the renders drew (item 8).
    /// </remarks>
    public LocalVisionFlags? PlayedBy(int updateRead)
    {
        int first = FirstReaching(updateRead);

        return first < _log.Count ? _log[first].Flags : null;
    }

    /// <summary>The index of the first logged render whose commands reach <paramref name="reads"/>; the count when none does.</summary>
    /// <remarks>The log's counts only rise between reloads (<see cref="Render"/> logs a render only when it read on).</remarks>
    private int FirstReaching(int reads) => FirstReaching(_log, reads);

    private static int FirstReaching(List<(int Reads, double Tick, LocalVisionFlags Flags, LocalVisionFlags Last)> renders, int reads)
    {
        int low = 0;
        int high = renders.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (renders[middle].Reads < reads)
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
    /// The flags of the last render that had read no more than <paramref name="reads"/> commands: what a game event of the
    /// next command's frame found, the frame before's computation (`cdll_client_int.cpp:2151`; B873 review 8, item 4).
    /// </summary>
    /// <param name="reads">The commands read before the event's frame.</param>
    /// <returns>The flags, or null with no such render.</returns>
    public LocalVisionFlags? HeardAt(int reads) => LastAt(reads)?.Flags;

    /// <summary>The last render that had read no more than <paramref name="reads"/> commands: its own count and flags.</summary>
    /// <param name="reads">The commands read.</param>
    /// <returns>The render, or null with none.</returns>
    public (int Reads, LocalVisionFlags Flags)? LastAt(int reads)
    {
        int past = FirstReaching(reads + 1);

        return past > 0 ? (_log[past - 1].Reads, _log[past - 1].Last) : null;
    }

    /// <summary>The first render whose commands reach <paramref name="reads"/>: its own count and flags.</summary>
    /// <param name="reads">The commands read.</param>
    /// <returns>The render, or null with none.</returns>
    public (int Reads, LocalVisionFlags Flags)? FirstFrom(int reads)
    {
        int first = FirstReaching(reads);

        return first < _log.Count ? (_log[first].Reads, _log[first].Flags) : null;
    }

    /// <summary>The flags of the render that ended having read exactly <paramref name="reads"/> commands; null when none did.</summary>
    /// <param name="reads">The commands read.</param>
    /// <returns>The flags, or null.</returns>
    public LocalVisionFlags? RenderedAt(int reads)
    {
        int at = FirstReaching(reads);

        return at < _log.Count && _log[at].Reads == reads ? _log[at].Flags : null;
    }

    /// <summary>
    /// A reload: the playthrough's renders from the file's start — or from the last checkpoint at or before
    /// <paramref name="through"/> — one per tick, through <paramref name="through"/> commands.
    /// </summary>
    private void Reload(LocalVisionHistory history, int through)
    {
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

        // The last checkpoint at or before the target: its step, and the renders before it.
        int known = FirstReaching(_grid, through + 1);
        int restored = CheckpointRenders > 0 ? Math.Min(known / CheckpointRenders, _checkpoints.Count) : 0;

        if (restored > 0)
        {
            int renders = restored * CheckpointRenders;
            _step = _checkpoints[restored - 1].Clone();
            _read = _grid[renders - 1].Reads;
            _log.AddRange(CollectionsMarshal.AsSpan(_grid)[..renders]);
        }
        else
        {
            _step = history.NewStep();
            _read = 0;
        }

        while (_read < through)
        {
            int end = Math.Min(TickEnd(history, _read), through);

            Loop(end);
            ReplayedRenders++;
            Keep(end);
        }
    }

    /// <summary>The commands read once every command at the tick of command <paramref name="read"/> (0-based) is: its tick's end.</summary>
    private static int TickEnd(LocalVisionHistory history, int read) => history.ReadsThrough(history.TickOfRead(read + 1));

    /// <summary>
    /// Keeps a replay's render that ended having read <paramref name="end"/> commands as the playthrough's next, and a
    /// checkpoint every <see cref="CheckpointRenders"/> renders. Only a render the recording has read past: the last
    /// command's inputs can still grow while the build runs (B873 review 15, Gemini;
    /// <c>Frame_ALoopEndingAtTheLastCommandRead_IsNotKeptWhileItsInputsCanGrow</c>).
    /// </summary>
    private void Keep(int end)
    {
        if (_log.Count != _grid.Count + 1 || _log[^1].Reads != end || end >= _history!.Reads)
        {
            return;
        }

        _grid.Add(_log[^1]);

        if (CheckpointRenders > 0 && _grid.Count % CheckpointRenders == 0 && _checkpoints.Count == _grid.Count / CheckpointRenders - 1)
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
        ReplacedFirst = replace && _openLogged;

        // One entry per count (B873 review 13, item 5), so the log grows with the commands read, not the frames drawn: the
        // FIRST render at a count, which played its updates, and the LAST, which a later count's frame found (D283 group F
        // round 4). A paused or repeated frame only moves the last.
        if (replace && _openLogged)
        {
            _log[^1] = (_read, tick, flags, flags);
        }
        else if (_log.Count == 0 || _log[^1].Reads < _read)
        {
            _log.Add((_read, tick, flags, flags));
            _openLogged = true;
        }
        else
        {
            _log[^1] = _log[^1] with { Last = flags };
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
