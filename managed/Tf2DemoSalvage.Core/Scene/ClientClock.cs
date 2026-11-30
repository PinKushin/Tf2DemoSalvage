using System;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// How far the engine's playback clock lags the demo's at each tick, against the first <c>net_Tick</c>'s (B880 reviews
/// 10 and 11).
/// </summary>
/// <remarks>
/// **The engine plays a demo on the client's clock, which a packet's <c>net_Tick</c> moves only past the drift
/// limit.** Every <c>net_Tick</c> runs <c>CClockDriftMgr::SetServerTick</c> (engine.dll x64, PE stamp
/// <c>0x6AC41507</c>, <c>0x180165fa0</c>, <em>disassembly</em>). With <c>cl_clock_correction_force_server_tick</c> at its
/// default 999 it compares the packet's tick <c>n</c> with the client's tick at the end of this frame,
/// <c>clientTick + simTicksThisFrame − 1</c>, and slams the client to <c>n − simTicksThisFrame + 1</c> — so the frame
/// ends at <c>n</c> — only when correction is off, <c>clientTick + simTicksThisFrame − 1</c> is 0 (the engine's test is
/// that sum, not the client tick alone), or the two differ by more than
/// <c>(int)(cl_clockdrift_max_ms · 0.001 / interval + 0.5)</c> ticks (150 ms: 10 at 66.67 Hz;
/// <c>cl_clockdrift_max_ms_threadmode</c> instead under the threaded-host flag). Correction is on when
/// <c>cl_clock_correction</c> is set and the threaded-host flag or <c>NET_IsMultiplayer</c> holds (less a listen server
/// with no fake lag). **During <c>playdemo</c> it is on** — <em>observed</em> live, B880 review 11: TF2 with
/// <c>cl_clock_showdebuginfo 1</c> printed <c>CClockDriftMgr::ShowDebugInfo</c>'s drift line (same predicate,
/// <c>0x180166120</c>), never "Clock drift disabled.", and its frame-time adjustment stays 0.00 ms because
/// <c>AdjustFrameTime</c> (<c>0x180165c70</c>) skips a demo being played back. So a ±1 or ±2 offset step moves nothing;
/// only a jump past the limit does.
///
/// Each packet is compared at its demo tick: the frame reading it ends there, one tick a frame, so
/// <c>clientTick + simTicksThisFrame − 1</c> is <c>d − c</c> (c the client's demo-minus-client offset) and a slam sets
/// <c>c</c> to the packet's own offset <c>d − n</c>. The <c>simTicksThisFrame</c> terms cancel: within a burst of packets
/// read in one frame each compares against the tick the last slam left. Live on <c>tf2-2026-pub-pov-clean</c> this rule
/// reproduced every number the engine printed — after the 4,506 burst the client ends 9 ticks behind the last packet
/// (<c>ex: -9</c>, samples <c>lo -12</c>, mean −3.000), and the packet at 4,553 finds it 37 ahead and slams it back
/// (<c>hi 37</c>, mean 2.312).
///
/// A stamp is carried onto the demo's clock at ONE offset, the first <c>net_Tick</c>'s, <c>d₀ − n₀</c> (the sum above is
/// 0 then, so that packet always slams). Spans between entries are the engine's, and a frame's target is moved back
/// by this lag, <c>c − (d₀ − n₀)</c>.
/// </remarks>
public sealed class ClientClock
{
    /// <summary><c>cl_clockdrift_max_ms</c>'s default; a cheat, so a demo's viewer runs it.</summary>
    /// <remarks>
    /// **Not <c>cl_clockdrift_max_ms_threadmode</c>** (B880 review 12, item 10): <c>SetServerTick</c> takes that one when
    /// the threaded-host flag <c>DAT_1807531a8</c> is set. Its default is "0" (registered at <c>FUN_18000bf90</c>, string
    /// <c>0x18035fe18</c>, cheat flag <c>0x4000</c>), which would make every off-by-one packet slam. The flag is written
    /// only by <c>FUN_1801a4860</c> (the host frame): cleared unless the process is not dedicated, has two or more
    /// processors, <c>[0x1805389ac]</c> is 6, <c>[0x1806dd9a8]</c> is clear and <c>host_thread_mode</c> (the convar at
    /// <c>0x180756c38</c>) is nonzero — 1 sets it from a call's result, 2 sets it outright. <em>Read</em> from the
    /// disassembly; which state <c>[0x1805389ac]</c> is during <c>playdemo</c> is not settled here. <em>Observed</em>: the
    /// live playback of review 11 printed numbers this 150 ms limit reproduces and a limit of 0 does not, so the flag was
    /// clear there.
    /// </remarks>
    private const float ClockDriftMaxMs = 150f;

    private readonly ChunkedList<int> _ticks = new();
    private readonly ChunkedList<int> _lags = new();

    /// <summary>The client's demo-minus-client offset, once a <c>net_Tick</c> has set it.</summary>
    private int? _offset;

    /// <summary>A clock that never lags: a track built without a recording, or a recording whose clocks never part.</summary>
    public static ClientClock None { get; } = new();

    /// <summary>The seconds per tick the drift limit is counted in: the recording's <c>svc_ServerInfo</c>.</summary>
    internal float IntervalPerTick { get; set; } = (float)ScenePropTrack.Tf2TickInterval;

    /// <summary>The first <c>net_Tick</c>'s demo-minus-server offset: the one every stamp is carried by, null before.</summary>
    public int? FirstOffset { get; private set; }

    /// <summary>Runs one <c>net_Tick</c> through <c>SetServerTick</c>.</summary>
    /// <param name="demoTick">
    /// The demo tick of the packet carrying it; <see cref="int.MinValue"/> for a signon read before every packet, whose
    /// block tick is not a playback tick — taken as read at demo tick 0.
    /// </param>
    /// <param name="serverTick">The tick it carries.</param>
    internal void Note(int demoTick, int serverTick)
    {
        int offset = (demoTick == int.MinValue ? 0 : demoTick) - serverTick;
        int maxDriftTicks = MaxDriftTicks;
        int paused = PausedThrough(demoTick);

        FirstOffset ??= offset;
        NotePacket(demoTick == int.MinValue ? 0 : demoTick, serverTick);

        // The same test on a skip frame's client tick, which no packet advances (`NoteRead`).
        if (_skipClient is not { } skip || Math.Abs(serverTick - skip) > maxDriftTicks)
        {
            _skipClient = serverTick;
        }

        // The client's offset now: what the last slam left, plus every frame a pause held its tick since.
        if (_offset is { } held && Math.Abs(offset - (held + paused)) <= maxDriftTicks)
        {
            return;
        }

        // Stored without the pauses, which `LagAt` adds back by tick.
        _offset = offset - paused;

        int lag = offset - paused - FirstOffset.Value;

        // A second slam in one frame replaces the first: the frame draws only what the last left. A packet stamped below
        // the newest change (B881, or a signon tick written out of order) is read after it, so it counts from there.
        Slam(demoTick, lag);
    }

    /// <summary>The client tick of each skip frame from the file's start, on the server's axis, one per read loop closed.</summary>
    private readonly ChunkedList<int> _skipClients = new();

    /// <summary>The client tick of the skip frame now reading, on the server's axis; null before the first <c>net_Tick</c>.</summary>
    private int? _skipClient;

    /// <summary>Commands read in the skip frame now reading.</summary>
    private int _loopReads;

    /// <summary>
    /// One `ReadPacket` of a skip from the file's start (<see cref="LocalVisionHistory.NoteRead"/>, the same commands): the
    /// 100th call ends the read loop, and the next frame advances the client tick once before reading its packets.
    /// </summary>
    /// <remarks>
    /// **A skip frame's curtime is the drift test run over its whole read loop** (B876 session 5m; engine.dll x64 PE stamp
    /// <c>0x6AC41507</c>, as B880 recorded it): `CL_ReadPackets` (<c>0x18008e4f0</c>) advances the client tick once per
    /// frame, unless paused, before the frame's packets, and each packet's <c>net_Tick</c> runs `SetServerTick`
    /// (<c>0x180165fa0</c>), which slams only past the drift limit (<see cref="Note"/>). A read loop of 99 packets spans ~98
    /// server ticks, so the frame slams each time a packet is more than the limit past the last slam, and ends at the last
    /// slam's tick — not its last packet's: up to the limit behind it. Kept per loop (one entry per 99 commands).
    /// </remarks>
    internal void NoteRead()
    {
        if (_loopReads == LocalVisionHistory.SkipBatchCommands)
        {
            _skipClients.Add(_skipClient ?? int.MinValue);
            _loopReads = 0;

            bool paused = _pauseEnds.Count > 0 && _pauseEnds[^1] == int.MaxValue;

            if (!paused && _skipClient is { } client)
            {
                _skipClient = client + 1;
            }

            _loopStarts.Add(_skipClient ?? int.MinValue);
        }

        _loopReads++;
        _reads++;
    }

    /// <summary>`gpGlobals->curtime` in ticks at the skip frame that rendered after <paramref name="reads"/> commands (<see cref="NoteRead"/>).</summary>
    /// <param name="reads">The commands read through the frame: a positive multiple of 99.</param>
    /// <returns>Its curtime on the stamp axis (<see cref="CurTickAt"/>'s); null for no such frame, or none before a <c>net_Tick</c>.</returns>
    internal double? SkipCurTickAfter(int reads)
    {
        int loop = (reads / LocalVisionHistory.SkipBatchCommands) - 1;
        int? client = null;

        if (loop >= 0 && loop < _skipClients.Count)
        {
            client = _skipClients[loop];
        }
        else if (loop >= 0 && _recording._whole is { } whole)
        {
            // A window decoded short of the file's end: the loop closes where the whole recording closes it (B876 "Window vs
            // whole").
            return whole.SkipCurTickAfter(reads);
        }
        else if (loop == _skipClients.Count && _recording._loopReads == LocalVisionHistory.SkipBatchCommands)
        {
            // The last loop, which no later command has closed: the recording's, which a seek's clock shares (B876 review
            // 5, C1 — a grid frame's curtime is the same on every clock).
            client = _recording._skipClient;
        }

        return client is { } server && server != int.MinValue && FirstOffset is { } first ? server + (double)first : null;
    }

    /// <summary>The drift limit in ticks: <c>(int)(cl_clockdrift_max_ms · 0.001 / interval + 0.5)</c>.</summary>
    private int MaxDriftTicks => (int)((ClockDriftMaxMs * 0.001f / IntervalPerTick) + 0.5f);

    /// <summary>Commands read so far (<see cref="NoteRead"/>): the ordinal of the one a <c>net_Tick</c> now noted came in.</summary>
    private int _reads;

    /// <summary>The client tick each skip loop after the first starts at, on the server's axis: the last's end, advanced unless paused.</summary>
    private readonly ChunkedList<int> _loopStarts = new();

    /// <summary>
    /// Every <c>net_Tick</c> read, run-length coded (a seek's clock runs the drift test over them again): a run is packets
    /// one command, one demo tick and one server tick apart, kept as its first's command ordinal, demo tick, server tick
    /// and its length — a packet a tick at a steady offset is one run however long.
    /// </summary>
    private readonly ChunkedList<int> _runReads = new();

    private readonly ChunkedList<int> _runTicks = new();
    private readonly ChunkedList<int> _runServers = new();
    private readonly ChunkedList<int> _runCounts = new();

    private void NotePacket(int demoTick, int serverTick)
    {
        if (_runReads.Count > 0)
        {
            int count = _runCounts[^1];

            if (_reads == _runReads[^1] + count && demoTick == _runTicks[^1] + count && serverTick == _runServers[^1] + count)
            {
                _runCounts.RemoveLast();
                _runCounts.Add(count + 1);
                return;
            }
        }

        _runReads.Add(_reads);
        _runTicks.Add(demoTick);
        _runServers.Add(serverTick);
        _runCounts.Add(1);
    }

    /// <summary>The first run holding a packet read after command <paramref name="read"/>.</summary>
    private int RunAfter(int read)
    {
        int low = 0;
        int high = _runReads.Count;

        while (low < high)
        {
            int middle = low + ((high - low) >> 1);

            if (_runReads[middle] + _runCounts[middle] - 1 <= read)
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

    /// <summary>The playthrough's clock a seek's is made from; this one for a playthrough.</summary>
    private readonly ClientClock _recording;

    /// <summary>The walk's clock over the whole file, for a window's playthrough clock (B876 "Window vs whole"); null otherwise.</summary>
    private ClientClock? _whole;

    /// <summary>Hands a window's clock the walk's, finished, for the skip frames past the window's last command.</summary>
    /// <param name="whole">The walk's clock.</param>
    internal void KnowRecording(ClientClock whole) => _whole = whole;

    /// <summary>A playthrough's clock, empty until its recording's packets are noted.</summary>
    public ClientClock()
    {
        _recording = this;
    }

    /// <summary>A seek's clock over <paramref name="recording"/>'s packets and pauses, with slams of its own.</summary>
    private ClientClock(ClientClock recording)
    {
        _recording = recording;
        IntervalPerTick = recording.IntervalPerTick;
        FirstOffset = recording.FirstOffset;
        _skipClients = recording._skipClients;
        _loopStarts = recording._loopStarts;
        _runReads = recording._runReads;
        _runTicks = recording._runTicks;
        _runServers = recording._runServers;
        _runCounts = recording._runCounts;
        _pauseStarts = recording._pauseStarts;
        _pauseEnds = recording._pauseEnds;
    }

    /// <summary>
    /// The clock a reload leaves at <paramref name="tick"/>: a skip from the file's start, ninety-nine commands a frame,
    /// whose last frame reads the rest through <paramref name="tick"/> — and from there, the client tick run on a tick a
    /// frame through the drift test (B876 session 5m, (A)).
    /// </summary>
    /// <param name="grid">The commands' ticks (<see cref="LocalVisionHistory"/>).</param>
    /// <param name="tick">The moment the reload lands on.</param>
    /// <returns>The seek's clock; the playthrough's own when the landing leaves the client where playing through would.</returns>
    /// <remarks>
    /// `CL_ReadPackets` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x18008e4f0</c>) advances the client tick once a host
    /// frame, unless paused, before its packets; each packet's <c>net_Tick</c> runs `SetServerTick` (<c>0x180165fa0</c>),
    /// which slams only past the drift limit (<see cref="Note"/>). The landing frame is one such frame over the commands
    /// after the last whole loop (<see cref="NoteRead"/>): it ends at its last slam. Every frame after it is played, so it
    /// advances one tick and compares its packets with where the landing left the client — the lag is the seek's until a
    /// packet slams it, which may be never (a steady offset within the limit). Nothing resets the client to the clock
    /// playing through would have. **Moments before the landing read the skip frame that drew them** (B876 review 6, R10;
    /// <see cref="SkipFrameCurTick"/>): a read loop's curtime, the landing frame's for what it read — no longer the
    /// landing's lag carried back.
    /// </remarks>
    public ClientClock AfterReload(LocalVisionHistory grid, double tick)
    {
        ArgumentNullException.ThrowIfNull(grid);

        int reads = grid.ReadsThrough(tick);

        if (FirstOffset is null || reads <= 0)
        {
            return this;
        }

        int loop = (reads - 1) / LocalVisionHistory.SkipBatchCommands;

        // A window's reads are the recording's (B876 "Window vs whole"): a landing past its own decode is the walk's (review 6, R6).
        if (_recording._whole is { } whole && (loop > _recording._loopStarts.Count || reads > _recording._reads))
        {
            return whole.AfterReload(grid, tick);
        }

        int? client = loop == 0 || _recording._loopStarts[loop - 1] == int.MinValue ? null : _recording._loopStarts[loop - 1];
        int after = loop * LocalVisionHistory.SkipBatchCommands;

        // A reload's read loops are the recording's, whose curtimes every clock shares (`SkipCurTickAfter`).
        double?[] curtimes = new double?[loop];

        for (int index = 0; index < loop; index++)
        {
            curtimes[index] = _recording.SkipCurTickAfter((index + 1) * LocalVisionHistory.SkipBatchCommands);
        }

        return _recording.Landed(client, after, reads, (int)Math.Floor(tick), _recording)
            .Skipped([], new SkipRun(0, after, reads, grid, curtimes, Before: null), grid);
    }

    /// <summary>
    /// A skip a clock's frames ran (B876 review 6, R10): its origin (the commands read before it), the commands read before
    /// its landing frame, and through it; the grid it read; each read loop's curtime as that loop's frame left it, on the
    /// stamp axis (null before any `net_Tick`); and the clock it skipped from, which drew every moment before its origin
    /// (null for a reload, which starts at the file).
    /// </summary>
    internal sealed record SkipRun(int Origin, int After, int Reads, LocalVisionHistory Grid, IReadOnlyList<double?> LoopCurTicks, ClientClock? Before);

    /// <summary>
    /// The skips this clock's frames ran before it played on, oldest first (B876 review 6, R10). Empty for a playthrough. A
    /// reload's is one from the file's start; a forward skip adds one to the clock it skipped from.
    /// </summary>
    internal IReadOnlyList<SkipRun> Skips { get; private set; } = [];

    /// <summary>
    /// `gpGlobals->curtime` of the skip frame that drew a moment before this clock's landing, in ticks: the read loop that
    /// read the moment's last command, the landing frame's own curtime for a moment it read, the clock skipped from for a
    /// moment before the skip (B876 review 6, R10 — the engine's frames, not the landing's lag carried back). Null for a
    /// moment the clock plays: at or after the landing, or with no skip.
    /// </summary>
    private double? SkipFrameCurTick(double tick)
    {
        if (Skips.Count == 0)
        {
            return null;
        }

        SkipRun run = Skips[^1];
        int reads = run.Grid.ReadsThrough(tick);

        if (reads >= run.Reads)
        {
            return null;
        }

        if (reads <= run.Origin)
        {
            return run.Before?.CurTickAt(tick);
        }

        if (reads > run.After)
        {
            return PlayedCurTickAt(run.Grid.TickOfRead(run.Reads));
        }

        return run.LoopCurTicks[(reads - run.Origin - 1) / LocalVisionHistory.SkipBatchCommands];
    }

    /// <summary>
    /// The frame of this clock that read command <paramref name="read"/>, as the reads before it and through it: a skip's
    /// read loop or landing (<see cref="Skips"/>), else the tick's — a played frame draws a tick once all its commands
    /// are read.
    /// </summary>
    /// <param name="grid">The commands' ticks.</param>
    /// <param name="read">The command's ordinal.</param>
    /// <returns>
    /// The frame's bounds, and a read loop's curtime as its frame left it (<see cref="SkipRun.LoopCurTicks"/>); null for a
    /// landing or a played frame.
    /// </returns>
    internal (int After, int Through, double? LoopCurTick) FrameOf(LocalVisionHistory grid, int read)
    {
        for (int index = Skips.Count - 1; index >= 0; index--)
        {
            SkipRun run = Skips[index];

            if (read > run.Origin && read <= run.Reads)
            {
                if (read > run.After)
                {
                    return (run.After, run.Reads, null);
                }

                int start = LocalVisionHistory.LoopStart(read, run.Origin);
                return (start, start + LocalVisionHistory.SkipBatchCommands, run.LoopCurTicks[(start - run.Origin) / LocalVisionHistory.SkipBatchCommands]);
            }
        }

        double tick = grid.TickOfRead(read);
        return (grid.ReadsThrough(tick - 1d), grid.ReadsThrough(tick), null);
    }

    /// <summary>
    /// This clock with <paramref name="skip"/> after <paramref name="before"/>: the same instance where every frame of the
    /// skip reads one whole tick, as a played frame does (a skip of one tick), else a copy carrying them — a reload whose
    /// landing leaves the client where playing through would still grouped its commands differently.
    /// </summary>
    private ClientClock Skipped(IReadOnlyList<SkipRun> before, SkipRun skip, LocalVisionHistory grid) =>
        Carrying(OneTickFrames(skip, grid) ? before : [.. before, skip]);

    /// <summary>This clock carrying <paramref name="skips"/>: itself when it already does or is new, else a copy.</summary>
    private ClientClock Carrying(IReadOnlyList<SkipRun> skips)
    {
        if (Skips.SequenceEqual(skips))
        {
            return this;
        }

        // A clock already handed out (the playthrough's, or the one the frame before ran on) is never changed.
        ClientClock copy = (ClientClock)MemberwiseClone();
        copy.Skips = skips;
        return copy;
    }

    /// <summary>Whether every frame of a skip reads exactly one tick's commands.</summary>
    private static bool OneTickFrames(SkipRun skip, LocalVisionHistory grid)
    {
        for (int start = skip.Origin; start < skip.Reads;)
        {
            int through = start >= skip.After ? skip.Reads : start + LocalVisionHistory.SkipBatchCommands;
            double tick = grid.TickOfRead(through);

            if (grid.ReadsThrough(tick - 1d) != start || grid.ReadsThrough(tick) != through)
            {
                return false;
            }

            start = through;
        }

        return true;
    }

    /// <summary>
    /// The clock a forward skip leaves at <paramref name="tick"/>, from this clock at <paramref name="frameRead"/>: a skip
    /// does not reload for a target ahead (`SkipToTick`, <c>0x180074e10</c>), so its frames run on from the client tick
    /// playback had, ninety-nine commands each, the last reading the rest (<see cref="AfterReload"/>).
    /// </summary>
    /// <param name="grid">The commands' ticks.</param>
    /// <param name="frameRead">The tick read through when the skip began.</param>
    /// <param name="tick">The moment it lands on.</param>
    /// <returns>The seek's clock, or this one when nothing is read.</returns>
    public ClientClock AfterSkip(LocalVisionHistory grid, double frameRead, double tick)
    {
        ArgumentNullException.ThrowIfNull(grid);

        int start = grid.ReadsThrough(frameRead);
        int reads = grid.ReadsThrough(tick);

        if (FirstOffset is not { } first || reads <= start)
        {
            return this;
        }

        int client = (int)Math.Floor(CurTickAt(Math.Floor(frameRead))) - first;
        int origin = start;
        List<double?> curtimes = [];

        // Each whole loop is a frame of its own, its curtime the client tick its packets left (R10); the landing reads the rest.
        for (; reads - start > LocalVisionHistory.SkipBatchCommands; start += LocalVisionHistory.SkipBatchCommands)
        {
            client = SkipDrift(Advanced(client, grid, start), start, start + LocalVisionHistory.SkipBatchCommands) ?? client;
            curtimes.Add(client + (double)first);
        }

        return _recording.Landed(Advanced(client, grid, start), start, reads, (int)Math.Floor(tick), this)
            .Skipped(Skips, new SkipRun(origin, start, reads, grid, curtimes, Before: this), grid);
    }

    /// <summary>A frame's one advance of the client tick before its packets, held while a pause read by then is open.</summary>
    private int Advanced(int client, LocalVisionHistory grid, int read) =>
        read > 0 && ServerPausedAt(grid.TickOfRead(read)) ? client : client + 1;

    /// <summary>A skip frame's drift test over the packets read after command <paramref name="after"/> through <paramref name="through"/>.</summary>
    private int? SkipDrift(int? client, int after, int through)
    {
        int max = MaxDriftTicks;

        for (int run = RunAfter(after); run < _runReads.Count && _runReads[run] <= through; run++)
        {
            for (int at = Math.Max(0, after + 1 - _runReads[run]); at < _runCounts[run] && _runReads[run] + at <= through; at++)
            {
                int server = _runServers[run] + at;

                if (client is not { } held || Math.Abs(server - held) > max)
                {
                    client = server;
                }
            }
        }

        return client;
    }

    /// <summary>
    /// The landing frame's drift test from <paramref name="client"/>, then the played rule (<see cref="Note"/>'s) over every
    /// later packet until the clock is this one's again.
    /// </summary>
    /// <param name="client">The client tick on the server's axis as the landing frame starts, advanced; null before any net_Tick.</param>
    /// <param name="after">The commands read before the landing frame.</param>
    /// <param name="reads">The commands read through the landing.</param>
    /// <param name="tick">The demo tick the landing draws.</param>
    /// <param name="current">
    /// The clock the frame before ran on, kept — the same instance — when the landing leaves the client where it would
    /// have been (a skip frame of one tick is a played frame): every later frame runs the same rule from the same tick, so
    /// a sample kept under it stays good.
    /// </param>
    private ClientClock Landed(int? client, int after, int reads, int tick, ClientClock current)
    {
        if (SkipDrift(client, after, reads) is not { } landed || FirstOffset is not { } first)
        {
            return current;
        }

        // Stored as `Note` stores its offset: without the pauses, which `LagAt` adds back by tick.
        int held = tick - PausedThrough(tick) - landed;

        if (held - first == current.SlamLagAt(tick))
        {
            return current;
        }

        if (held - first == SlamLagAt(tick))
        {
            return this;
        }

        ClientClock clock = new(this);
        int max = MaxDriftTicks;
        int last = tick;

        // The moments before the landing read its lag (`AfterReload`): one entry no walk counts as a slam.
        clock._ticks.Add(int.MinValue);
        clock._lags.Add(held - first);

        for (int run = RunAfter(reads); run < _runReads.Count; run++)
        {
            for (int at = Math.Max(0, reads + 1 - _runReads[run]); at < _runCounts[run]; at++)
            {
                int demo = _runTicks[run] + at;

                // Every packet through `last` read by both: the same client from here on, so the same clock.
                if (demo != last && held - first == SlamLagAt(last))
                {
                    for (int index = LastAtOrBefore(last) + 1; index < _ticks.Count; index++)
                    {
                        clock.Slam(_ticks[index], _lags[index]);
                    }

                    return clock;
                }

                last = demo;

                int offset = demo - (_runServers[run] + at);
                int paused = PausedThrough(demo);

                if (Math.Abs(offset - (held + paused)) > max)
                {
                    held = offset - paused;
                    clock.Slam(demo, held - first);
                }
            }
        }

        return clock;
    }

    /// <summary>A slam at a demo tick, as <see cref="Note"/> keeps one: a second in one frame replaces the first.</summary>
    private void Slam(int at, int lag)
    {
        if (_ticks.Count > 0 && _ticks[^1] >= at)
        {
            at = _ticks[^1];
            _ticks.RemoveLast();
            _lags.RemoveLast();
        }

        if ((_lags.Count == 0 ? 0 : _lags[^1]) != lag)
        {
            _ticks.Add(at);
            _lags.Add(lag);
        }
    }

    /// <summary>The lag in ticks for the frame drawing a moment: the clock as the packets at or before its whole tick left it.</summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>The lag, 0 before the first change.</returns>
    /// <remarks>Each frame a server pause held the client tick adds one (<see cref="Pause"/>).</remarks>
    public int LagAt(double tick)
    {
        int whole = (int)Math.Floor(tick);

        // A moment a skip frame drew lags by that frame's curtime (R10), as `CurTickAt` reads it.
        if (SkipFrameCurTick(whole) is { } skipped)
        {
            return whole - (int)Math.Floor(skipped);
        }

        int index = LastAtOrBefore(whole);

        return (index < 0 ? 0 : _lags[index]) + PausedThrough(whole);
    }

    /// <summary>A <c>svc_SetPause</c> read: the client tick stops from the next frame, or runs again from the next.</summary>
    /// <param name="demoTick">The demo tick it was read at; <see cref="int.MinValue"/> for a signon read before every packet.</param>
    /// <param name="paused">The message's <c>m_bPaused</c>.</param>
    /// <remarks>
    /// `CL_ReadPackets` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x18008e4f0</c>) advances the client tick only
    /// <c>if ( !cl.IsPaused() )</c> (<c>0x1800a47c0</c>, `m_bPaused` at +0x1bc, set by `SVC_SetPause`), and before it reads
    /// the frame's packets; the demo player's tick runs on `host_tickcount`, which a pause does not stop. So a pause read at
    /// <c>s</c> and an unpause at <c>e</c> hold the client tick on frames <c>s + 1</c> through <c>e</c>, one lag tick each,
    /// while the frozen server's <c>net_Tick</c>s keep matching it: no slam.
    /// </remarks>
    internal void Pause(int demoTick, bool paused)
    {
        int at = demoTick == int.MinValue ? 0 : demoTick;
        bool open = _pauseEnds.Count > 0 && _pauseEnds[^1] == int.MaxValue;

        if (paused && !open)
        {
            _pauseStarts.Add(at);
            _pauseEnds.Add(int.MaxValue);
        }
        else if (!paused && open)
        {
            _pauseEnds[^1] = Math.Max(at, _pauseStarts[^1]);
        }
    }

    /// <summary>Whether the frame drawing a moment ran with the server paused: <c>engine-&gt;IsPaused()</c> at its render.</summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>True from the frame that read the pause up to, not including, the frame that read the unpause.</returns>
    /// <remarks>
    /// `C_BaseEntity::InterpolateServerEntities` (<c>c_baseentity.cpp:3226-3229</c>) clears <c>s_bInterpolate</c> when
    /// <c>engine-&gt;IsPaused()</c>, which is <c>cl.IsPaused()</c> (engine.dll x64 PE stamp <c>0x6AC41507</c>, thunk
    /// <c>0x180071ba0</c>, <c>0x1800a47c0</c>: `m_bPaused` at +0x1bc). It runs at render start, after the frame's
    /// `CL_ReadPackets`, so the frame that reads `svc_SetPause` true already draws uninterpolated and the frame that reads
    /// the unpause interpolates again (B880 review 13, item 1) — the same no-interpolation path as the viewer's own pause
    /// (B399).
    /// </remarks>
    public bool ServerPausedAt(double tick)
    {
        int whole = (int)Math.Floor(tick);

        for (int index = 0; index < _pauseStarts.Count && _pauseStarts[index] <= whole; index++)
        {
            if (whole < _pauseEnds[index])
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Whether a frame is the pause holding, its own floor included, rather than a scrub (B880 review 17, item 2): a frame
    /// that does not run, drawn at the last moment a consumer stepped to or less than a tick behind it. `GetTime` drops the
    /// remainder under `IsPaused` (<c>0x1800a47c0</c>, `demo_pause` included) and `GetFrameTime` is 0, so the engine steps
    /// nothing there; the consumer keeps its last value. A step back of a tick or more is a scrub; a step forward is not the
    /// pause holding — a scrub, or a server pause's whole ticks with the transport playing — and steps as a frame would.
    /// </summary>
    /// <param name="running">Whether the frame runs.</param>
    /// <param name="now">The frame's moment, on the consumer's clock.</param>
    /// <param name="last">The last moment the consumer stepped to, on the same clock.</param>
    /// <param name="oneTick">One tick on that clock: 1 in ticks, the interval in seconds.</param>
    /// <returns>True to keep the last value and take no step.</returns>
    public static bool HeldAtThePauseFloor(bool running, double now, double last, double oneTick) =>
        !running && now <= last && now > last - oneTick;

    /// <summary>The tick of a pause the recording never lifts, from which the client's clocks hold for good; null if none.</summary>
    public int? UnendedPauseFrom => _pauseEnds.Count > 0 && _pauseEnds[^1] == int.MaxValue ? _pauseStarts[^1] : null;

    /// <summary>The frame that read the last unpause at or before a frame, or null when no pause has ended by then.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The first unpaused frame after the latest pause ended at or before it.</returns>
    public int? LastPauseEndAtOrBefore(int frame)
    {
        int? end = null;

        for (int index = 0; index < _pauseEnds.Count && _pauseEnds[index] <= frame; index++)
        {
            // **A pause and its unpause read at one tick held no frame** (B880 review 15, item 8): no paused frame ran, so
            // nothing left the interpolation list (`ServerPausedAt` is false throughout).
            if (_pauseEnds[index] > _pauseStarts[index])
            {
                end = _pauseEnds[index];
            }
        }

        return end;
    }

    /// <summary>
    /// The later of the server's last unpause and the viewer's own resume at or before a frame: the end of the last pause
    /// that took entities off the interpolation list (B880 review 16, item 9 — one rule for the props and the viewmodels).
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <param name="viewerResumedAt">The tick after the viewer's last paused frame (`MomentPresenter`), or null.</param>
    /// <returns>That end; the frame before it is the last one paused. Null when neither has ended by the frame.</returns>
    /// <remarks>
    /// `IsPaused` (<c>0x1800a47c0</c>) is true under `demo_pause` as under `m_bPaused`, so both end a pause alike. **The
    /// viewer's end counts from its held tick** (B880 review 17, item 4): a resume part-way through the held tick (11.7,
    /// held 11, end 12) draws frame 11 off the list, which a server pause cannot do — its held frames are all paused.
    /// </remarks>
    public int? LastPauseEndAtOrBefore(int frame, int? viewerResumedAt)
    {
        int? viewer = viewerResumedAt - 1 <= frame ? viewerResumedAt : null;

        return LastPauseEndAtOrBefore(frame) is { } server && !(viewer > server) ? server : viewer;
    }

    /// <summary>The last frame at or before a whole tick that ran unpaused, so interpolated (<see cref="ServerPausedAt"/>).</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>It, or the frame before the pause holding it.</returns>
    /// <remarks>
    /// A paused frame calls `MoveToLastReceivedPosition` and returns `INTERPOLATE_STOP` before `Interp_Interpolate`
    /// (<c>c_baseentity.cpp:2841-2849</c>), so it prunes nothing and settles nothing: the frame drawn before a fall that
    /// lands inside a pause is the one before the pause (B880 review 13, item 6). It does take the entity off the
    /// interpolation list (`bNoMoreChanges` 1, <c>:2927</c>), until its next latch (B880 review 14, item 4;
    /// <see cref="ScenePropTrack.OffTheListAfterAPause"/>).
    /// </remarks>
    public int LastUnpausedAtOrBefore(int frame)
    {
        for (int index = _pauseStarts.Count - 1; index >= 0; index--)
        {
            if (_pauseStarts[index] <= frame && frame < _pauseEnds[index])
            {
                return _pauseStarts[index] - 1;
            }
        }

        return frame;
    }

    /// <summary>Frames a server pause held the client tick, through the frame drawing a moment (B880 review 13c, item 1).</summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>The paused frames at or before its whole tick: what `gpGlobals->curtime` lost against the demo's time.</returns>
    public int PausedTicksAt(double tick) => PausedThrough((int)Math.Floor(tick));

    /// <summary>
    /// **The client's running time**: the sum of `gpGlobals->frametime`, in ticks, through the frame drawing a moment — what
    /// a consumer stepping by the frame time reads (B880 review 14, item 1; review 16, item 1). A slam does not move it;
    /// `gpGlobals->curtime`, which a slam does move, is <see cref="CurTickAt"/> (item 5).
    /// </summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>The held client tick: the demo tick less the frames a pause held, a whole tick on a paused frame.</returns>
    /// <remarks>
    /// `GetFrameTime` (engine.dll x64 PE stamp <c>0x6AC41507</c>, <c>0x1800a4040</c>) answers 0 on a frame that renders with
    /// `cl.IsPaused()`. **The viewer draws sub-tick moments**, so the sum the frames before the pause reached is the tick the
    /// pause is read at, <c>s</c>, less one frame; it holds through the paused frames and runs again from the unpause, <c>e</c>:
    /// the limit of the sum is the held client tick, within one frame — item 9's bound. **Never the whole-tick reading**
    /// (review 15 item 11, reverted in review 16 item 1): holding from <c>s − 1</c> made a sub-tick moment before the pause
    /// (2.9) read above the paused frame's (2), a frame-time sum falling, which cleared every dynamic light, reset the whiz,
    /// tripped every HUD seek test and stepped particles back at each pause's first frame.
    ///
    /// **The held client tick, with no slam** — what <see cref="CurTickAt"/> moves by the slams. `CL_ReadPackets`
    /// (<c>0x18008e4f0</c>) advances the client tick only while `!cl.IsPaused()` (<see cref="PausedTicksAt"/>), and
    /// `_Host_RunFrame` sets `insimulation = IsPaused()` (<c>0x1801a6662</c>-<c>0x1801a6670</c>) before `GetTime`
    /// (<c>0x1800a4320</c>), which adds the tick remainder only outside simulation — so a paused frame's is the whole tick.
    /// Held from the frame reading the pause through the one reading the unpause: monotone, no step back.
    /// </remarks>
    public double ClientTickAt(double tick) => (ServerPausedAt(tick) ? Math.Floor(tick) : tick) - PausedTicksAt(tick);

    /// <summary>
    /// **`gpGlobals->curtime` in ticks**: <see cref="ClientTickAt"/> moved by every slam since the first <c>net_Tick</c>
    /// (B880 review 14, item 5).
    /// </summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>The client tick the frame drawing it reads, which a slam steps back or forward.</returns>
    /// <remarks>
    /// `CClockDriftMgr::SetServerTick` (<c>0x180165fa0</c>) sets the client tick itself, and `GetTime` (<c>0x1800a4320</c>)
    /// is that tick plus the remainder — so curtime steps where the clock is slammed. `gpGlobals->frametime` does not: it is
    /// `host_frametime` (`Host_FilterTime`, <c>0x1801a1920</c>), and a consumer that sums it reads <see cref="ClientTickAt"/>.
    /// This is the clock a frame's interpolation target already lags by (<see cref="LagAt"/>): <c>tick − LagAt(tick)</c>.
    /// </remarks>
    public double CurTickAt(double tick) => SkipFrameCurTick(tick) ?? PlayedCurTickAt(tick);

    /// <summary>Curtime at a moment the clock plays (<see cref="CurTickAt"/> without a skip frame's).</summary>
    private double PlayedCurTickAt(double tick) => ClientTickAt(tick) - SlamLagAt(tick);

    /// <summary>
    /// The highest <see cref="CurTickAt"/> the frames from one demo tick to a moment drew: the `m_flAnimTime` a
    /// client-animated entity's `FrameAdvance` has restamped to since it joined (B880 review 14, item 5; review 15, item 4).
    /// </summary>
    /// <param name="from">The first frame, a whole demo tick; <see cref="int.MinValue"/> for the recording's start.</param>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>Curtime now, or the peak a back-step since <paramref name="from"/> left above it.</returns>
    /// <remarks>
    /// `C_BaseAnimating::FrameAdvance` (<c>c_baseanimating.cpp:5480-5485</c>) returns on <c>curtime − m_flAnimTime &lt;=
    /// 0.001</c> WITHOUT restamping, and otherwise adds the whole interval and stamps <c>m_flAnimTime = curtime</c>
    /// (<c>:5525</c>). So across a back-step the cycle stands until curtime passes the old stamp, and across a fall it adds the
    /// fall: the cycle's clock is the running maximum. The peak before a slam at <c>k</c> is taken as the frames before
    /// <c>k</c> approach it — the frame at <c>k − 1</c> plus its whole tick, or that frame's whole tick if paused. Also for
    /// a timer that, once curtime reaches it, acts for good — a temp entity's `die`, a client prop's death time: a back-step
    /// after does not bring the entity back.
    /// </remarks>
    // ponytail: walks every slam up to the moment; a running peak per slam if a demo with many slams ever profiles.
    public double HighestCurTickBetween(int from, double tick)
    {
        int whole = (int)Math.Floor(tick);
        double highest = CurTickAt(tick);
        int played = int.MinValue;

        // **A seek's frames before its landing are its skip's** (R10): each read loop's curtime, the landing's, and the clock
        // skipped from before the skip's origin; only a slam after the landing was approached by a frame this clock played.
        if (Skips.Count > 0)
        {
            highest = Math.Max(highest, SkipFramesHighest(Skips[^1], from, whole));
            played = (int)Skips[^1].Grid.TickOfRead(Skips[^1].Reads);

            if (from < played && played <= whole)
            {
                highest = Math.Max(highest, PlayedCurTickAt(played));
            }
        }

        for (int index = 0; index < _ticks.Count && _ticks[index] <= whole; index++)
        {
            // A slam no frame preceded — at or before the first frame asked about, or a signon's at `int.MinValue`, whose
            // frame before would wrap — leaves no peak behind it (B880 review 15, item 13).
            if (_ticks[index] <= from || _ticks[index] == int.MinValue || _ticks[index] <= played)
            {
                continue;
            }

            int before = _ticks[index] - 1;
            double approached = ServerPausedAt(before) ? ClientTickAt(before) : ClientTickAt(before) + 1d;
            highest = Math.Max(highest, approached - (index == 0 ? 0 : _lags[index - 1]));
        }

        return highest;
    }

    /// <summary>The highest curtime a skip's frames drew after tick <paramref name="from"/> through <paramref name="whole"/>.</summary>
    // ponytail: walks the skip's loops in range; a running maximum per loop if a long skip asked often ever profiles.
    private static double SkipFramesHighest(SkipRun run, int from, int whole)
    {
        double highest = double.NegativeInfinity;
        double origin = run.Grid.TickOfRead(run.Origin);

        if (run.Before is { } before && from < origin)
        {
            highest = before.HighestCurTickBetween(from, Math.Min(whole, origin));
        }

        // The first loop ending after `from`, by its end's tick (they rise with the loops).
        int low = 0;
        int high = run.LoopCurTicks.Count;

        while (low < high)
        {
            int middle = low + ((high - low) >> 1);

            if (LoopEndTick(run, middle) <= from)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        for (int loop = low; loop < run.LoopCurTicks.Count && LoopEndTick(run, loop) <= whole; loop++)
        {
            if (run.LoopCurTicks[loop] is { } curtime)
            {
                highest = Math.Max(highest, curtime);
            }
        }

        return highest;
    }

    /// <summary>The tick a skip's read loop ends at.</summary>
    private static double LoopEndTick(SkipRun run, int loop) =>
        run.Grid.TickOfRead(run.Origin + ((loop + 1) * LocalVisionHistory.SkipBatchCommands));

    /// <summary>The slams' share of <see cref="LagAt"/>: the client tick's offset since the first <c>net_Tick</c>, without the pauses.</summary>
    private int SlamLagAt(double tick)
    {
        int index = LastAtOrBefore((int)Math.Floor(tick));

        return index < 0 ? 0 : _lags[index];
    }

    /// <summary>The first demo tick whose frame the client's clock reads a given time on: <see cref="ClientTickAt"/>'s inverse.</summary>
    /// <param name="clientTick">A time on the client's clock, in ticks.</param>
    /// <returns>The demo tick; a pause's held time maps to the frame that read the pause, whose world the pause keeps.</returns>
    /// <remarks>
    /// For a consumer that counts its age on the client's clock and still asks the recording for a past tick's state
    /// (a particle replay's points and its owner's dormancy, B880 review 14 item 1): the server is frozen through the pause,
    /// so the held frames all show the first one's world. **A pause the recording never lifts holds every later time at
    /// its frame** (B880 review 16, item 9b): no frame reaches past it, and adding its <see cref="int.MaxValue"/> end made a
    /// tick no cast survives, which aged a burst asleep or released it for good where the engine holds both frozen.
    /// </remarks>
    public double DemoTickAt(double clientTick)
    {
        double demo = clientTick;

        for (int index = 0; index < _pauseStarts.Count && _pauseStarts[index] < demo; index++)
        {
            if (_pauseEnds[index] == int.MaxValue)
            {
                return _pauseStarts[index];
            }

            demo += (double)_pauseEnds[index] - _pauseStarts[index];
        }

        return demo;
    }

    /// <summary>Paused frames from the first pause through a tick: how far the client tick fell behind the demo's.</summary>
    // ponytail: walks every pause on each call; a running sum per pause if a demo with many pauses ever profiles.
    private int PausedThrough(int tick)
    {
        int frames = 0;

        for (int index = 0; index < _pauseStarts.Count && _pauseStarts[index] < tick; index++)
        {
            frames += Math.Min(tick, _pauseEnds[index]) - _pauseStarts[index];
        }

        return frames;
    }

    private readonly List<int> _pauseStarts = [];
    private readonly List<int> _pauseEnds = [];

    /// <summary>The first demo tick after a moment at which a slam changes the lag, or null if none does again.</summary>
    /// <param name="tick">The moment, on the demo's clock.</param>
    /// <returns>The tick of the next slam that moved it.</returns>
    /// <remarks>
    /// **Slams only** (B880 review 13, item 6): <see cref="LagAt"/> also grows by one every frame a server pause holds the
    /// client tick (<see cref="Pause"/>), and those frames are not changes here. A paused frame's target does not fall — the
    /// demo tick and the lag rise together — so no reader of rises needs them.
    /// </remarks>
    public int? NextChangeAfter(double tick)
    {
        int next = LastAtOrBefore((int)Math.Floor(tick)) + 1;

        return next < _ticks.Count ? _ticks[next] : null;
    }

    private int LastAtOrBefore(int tick)
    {
        int low = 0;
        int high = _ticks.Count - 1;

        while (low <= high)
        {
            int middle = low + ((high - low) >> 1);

            if (_ticks[middle] <= tick)
            {
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        return high;
    }
}
