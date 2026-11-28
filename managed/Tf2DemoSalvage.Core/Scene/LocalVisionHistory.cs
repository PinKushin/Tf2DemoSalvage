using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One computation of `UpdateLocalPlayerVisionFlags` (`cdll_util.cpp:94-104`) without the watcher's
/// `tf_spectate_pyrovision`, which is read when the flags are used (B873 review 6, items 2-3).
/// </summary>
/// <param name="Vision">`GetVisionFilterFlags( false )` without the cvar.</param>
/// <param name="Spectator">Whether the local player is on `TEAM_SPECTATOR`, where the cvar joins.</param>
/// <param name="Forced">`m_nForceVisionFilterFlags`, the freeze cam's.</param>
public readonly record struct LocalVisionFlags(int Vision, bool Spectator, int Forced)
{
    /// <summary>`g_nLocalPlayerVisionFlags` and `g_nLocalPlayerVisionFlagsWeaponsCheck` with the cvar as read.</summary>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision`.</param>
    /// <returns>Both flag sets.</returns>
    /// <remarks>
    /// `if ( GetTeamNumber() == TEAM_SPECTATOR )` ORs `TF_VISION_FILTER_PYRO` while the cvar is true
    /// (`c_tf_player.cpp:8080-8087`); the weapon check returns the forced flags first when they are nonzero
    /// (`:8048-8051`), which the cvar never reaches.
    /// </remarks>
    public (int Vision, int WeaponVision) With(bool spectatePyrovision)
    {
        int vision = Spectator && spectatePyrovision ? Vision | VisionModels.PyroFlag : Vision;

        return (vision, Forced != 0 ? Forced : vision);
    }
}

/// <summary>
/// The local player's vision flags as each frame of the recording computed them, two per packet (B873 review 7, items 1
/// and 9c), with the watcher's `tf_spectate_pyrovision` left to the moment it is read.
/// </summary>
/// <remarks>
/// **The cvar is the only input of `GetVisionFilterFlags` that is the watcher's, not the recording's**: the opt-in
/// attribute, the holiday and the freeze cam's forced flags are all the demo's, so the build keeps them per frame and
/// the view ORs `TF_VISION_FILTER_PYRO` in (<see cref="LocalVisionFlags.With"/>).
///
/// **Two records a packet** (`cdll_client_int.cpp:2151`, `:2194`): the frame that READS packet T computes its flags after
/// T's `PostDataUpdate`s and before T's `OnDataChanged`s — over the providers registered through T-1 — and draws with
/// them; every later frame recomputes over the providers T's `OnDataChanged`s registered. Review 6 noted both at T and the
/// second overwrote the first, so no frame could ever be answered with the receiving frame's flags.
///
/// **Which frame reads a packet** is the view's to say: <see cref="At"/> takes the tick the frame had read through before
/// its packets (`FRAME_START`, B860). A packet above it was read by this frame; one at or below it, by an earlier one.
///
/// **Two packets at one tick** (B881: 19,196 on `etf2l-12025`) cannot be told apart by any drawn tick, so one frame reads them all:
/// the receiving record is the LAST packet's state over the providers and caches before the tick's first packet (review 11,
/// item 3), and the later record the LAST packet's.
/// **A packet behind the last** (`DemoPlayer` plays them in file order) is noted at the last tick: its frame draws no
/// earlier tick than the frame before it (S3).
/// </remarks>
public sealed class LocalVisionHistory
{
    private readonly List<int> _ticks = [];

    private readonly List<(LocalVisionFlags Receiving, LocalVisionFlags After)> _values = [];

    /// <summary>How many kept records through each one changed a provider list in their `OnDataChanged`s: a running count.</summary>
    private readonly List<int> _registered = [];

    private int _lastTick = int.MinValue;

    /// <summary>The tick of every `Packet` and `Signon` command in file order, each no lower than the one before.</summary>
    private readonly List<int> _readTicks = [];

    /// <summary>How many commands one read loop of a skip takes: `CDemoPlayer::ReadPacket` answers NULL at its 100th call.</summary>
    public const int SkipBatchCommands = 99;

    /// <summary>The most demo seconds a host frame carries: `Host_FilterTime` (engine.dll FUN_18019ffe0) caps it at 0.1 s.</summary>
    public const double LongestFrameSeconds = 0.1;

    /// <summary>The most read loops one host frame can run (B873 review 12, item 3).</summary>
    /// <param name="intervalPerTick">Seconds per tick; zero before the recording says.</param>
    /// <returns>At least one.</returns>
    /// <remarks>
    /// `_Host_RunFrame` (FUN_1801a4570) adds the frame's time, capped by `Host_FilterTime`, to its remainder of less than one
    /// tick and runs one client tick — one read loop while skipping, one batch of packets while playing — per whole tick in
    /// the sum: at most ⌊0.1 / interval⌋ + 1, seven at TF2's 0.015 s.
    /// </remarks>
    public static int MostLoopsPerHostFrame(float intervalPerTick) =>
        intervalPerTick > 0f ? (int)(LongestFrameSeconds / intervalPerTick) + 1 : 1;

    /// <summary>The recording's tick interval, which bounds how many loops one host frame reads; set at `svc_ServerInfo`.</summary>
    internal float IntervalPerTick { get; set; }

    /// <summary>
    /// How many commands one host frame can read, all its loops together: the furthest back a frame computing now can have
    /// started (B873 review 12, item 3).
    /// </summary>
    public int HostFrameCommands => MostLoopsPerHostFrame(IntervalPerTick) * SkipBatchCommands;

    /// <summary>One `ReadPacket` a skip makes: a `Packet` or `Signon` command, in file order.</summary>
    /// <param name="tick">The command's tick.</param>
    /// <remarks>
    /// **The engine's batch grid, keyed by command** (B873 review 10, item 3; review 11, items 5-6; B876 session 5d's design,
    /// built here): while skipping, `CDemoPlayer::ReadPacket` (engine.dll `0x1800741e0`, PE stamp `0x6ac41507`) adds one to
    /// its counter (+0x5c8) per call, returns NULL at the 100th and resets it, ending `CNetChan::ProcessPlayback`'s read loop,
    /// and the host frame renders; any call made while not skipping resets the counter to 0. Only `Packet` and `Signon`
    /// return; synctick, usercmd, consolecmd, datatables and stringtables are handled inside the call. A backwards
    /// `demo_gototick` reloads and skips from the file's first command (`SkipToTick`, `0x180074e10`: a reload only when the
    /// target is behind, and the signon is read while skipping), as does a demo opened part-way; a forward one does not
    /// reload, and its counter starts at 0 at the position. A command behind the last is counted at the last tick, as
    /// <see cref="Note"/> places it.
    /// </remarks>
    internal void NoteRead(int tick) => _readTicks.Add(_readTicks.Count > 0 ? Math.Max(tick, _readTicks[^1]) : tick);

    /// <summary>How many `Packet` and `Signon` commands were noted: the ordinal of the last.</summary>
    public int Reads => _readTicks.Count;

    /// <summary>How many commands playback has read once it has drawn a tick: every one at or below it.</summary>
    /// <param name="tick">The tick drawn.</param>
    /// <returns>The count.</returns>
    public int ReadsThrough(double tick)
    {
        if (double.IsNaN(tick) || double.IsNegativeInfinity(tick))
        {
            return 0;
        }

        if (tick >= int.MaxValue)
        {
            return _readTicks.Count;
        }

        int floor = (int)Math.Floor(tick);
        int low = 0;
        int high = _readTicks.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (_readTicks[middle] <= floor)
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

    /// <summary>The tick the read loop starting after <paramref name="read"/> commands ends at; null when the file ends first.</summary>
    /// <param name="read">The commands read before the loop.</param>
    /// <returns>The tick of its 99th command.</returns>
    public int? LoopEndAfter(int read) =>
        read >= 0 && read + SkipBatchCommands <= _readTicks.Count ? _readTicks[read + SkipBatchCommands - 1] : null;

    /// <summary>How many commands were read before the loop that reads command <paramref name="read"/>, in a skip from <paramref name="origin"/>.</summary>
    private static int LoopStart(int read, int origin) => origin + (Math.Max(read - origin, 1) - 1) / SkipBatchCommands * SkipBatchCommands;

    /// <summary>The tick of the last command among the first <paramref name="read"/>; negative infinity for none.</summary>
    private double TickOfRead(int read) => read > 0 ? _readTicks[Math.Min(read, _readTicks.Count) - 1] : double.NegativeInfinity;

    /// <summary>
    /// The tick the read loop before the one that reads a tick ended at, in a skip from <paramref name="from"/>; negative
    /// infinity in the first loop of a skip from the file's start.
    /// </summary>
    /// <param name="tick">A tick the skip reads.</param>
    /// <param name="from">
    /// The tick read through when the reading began: negative infinity for a reload (the file's start), else the position
    /// — a forward jump's, or the frame before's while playing, since any non-skipping `ReadPacket` call resets the counter
    /// (B873 review 12, item 1). Its first loop answers the last command at or below it.
    /// </param>
    /// <returns>The last tick read before the loop that reads <paramref name="tick"/>'s last command.</returns>
    /// <remarks>
    /// A tick is drawn once all its commands are read, so it is drawn by the loop that reads its last; with a loop boundary
    /// inside the tick, the loop before ends AT it (review 11, item 6). *Interpolated, one part*: which loops share a host
    /// frame — `_Host_RunFrame` runs one per tick the frame built up (FUN_1801a4570), the watcher's frame timing, which the
    /// file does not hold (a named D259 exception) — taken as one, as <c>DemoSkip.Frames</c> takes it.
    /// </remarks>
    public double SkipReadBefore(double tick, double from = double.NegativeInfinity) =>
        TickOfRead(LoopStart(ReadsThrough(tick), ReadsThrough(from)));

    /// <summary>
    /// What a game event found in `g_nLocalPlayerVisionFlags` when a skip read it: the flags of the last render before its
    /// read loop (B873 review 10, item 3; review 11, item 5).
    /// </summary>
    /// <param name="eventRead">The ordinal of the command that carried it (<see cref="SceneGameEvent.Read"/>).</param>
    /// <param name="from">The tick the skip started from — a forward jump's position — or null for one from the file's start.</param>
    /// <param name="reloadedFrom">For a skip from the file's start, the tick drawn before the reload; null for a first open.</param>
    /// <returns>
    /// That render's computation. In the first loop: for a reload, the loading plaque's renders (below) — the after record at
    /// the tick drawn before it, or 0 for a first open; for a forward skip null, the frame the viewer drew before the jump,
    /// which the caller holds.
    /// </returns>
    /// <remarks>
    /// An event fires as its packet is read; `UpdateLocalPlayerVisionFlags` runs at the render after the loop
    /// (`cdll_client_int.cpp:2151`). That render drew the loop before's last tick, having read through the loop before it.
    ///
    /// **A reload's first loop reads the pre-rewind flags, not 0** (B873 review 11, item 9; engine.dll x64 PE stamp
    /// `0x6ac41507`, disassembly read 2026-11-28): `CDemoPlayer::StartPlayback` (`0x180074ed0`, "Playing demo from %s") calls
    /// `SCR_BeginLoadingPlaque` (`0x1800e9ba0`) first, which runs `SCR_UpdateScreen` (`0x1800e9d40`, gl_screen.cpp) twice
    /// BEFORE setting `scr_disabled_for_loading` — each sends `FRAME_RENDER_START` (`FUN_18006f940(5)`), so `OnRenderStart`
    /// (`cdll_client_int.cpp:2270-2285`, `:2151`) computes with the old, still-connected local player. No render runs again
    /// until `CL_FullyConnected` (`0x18008d120`) ends the plaque at signon, inside the first loop, so its events find those
    /// flags. A first open has no player then: `cdll_util.cpp:95-97` zeroes them.
    /// </remarks>
    public LocalVisionFlags? HeardInSkip(int eventRead, int? from, int? reloadedFrom)
    {
        int origin = from is { } position ? ReadsThrough(position) : 0;
        int start = LoopStart(eventRead, origin);

        if (start <= origin)
        {
            // A reload's first loop: the plaque's renders computed after the last frame's `OnDataChanged`s (`:2194`), so the
            // tick drawn before the reload's after record; a first open's had no player, 0 (B873 review 12, item 8). A
            // forward skip's: the frame drawn before it, the caller's.
            if (from is not null)
            {
                return null;
            }

            return reloadedFrom is { } left ? At(left, left) : default(LocalVisionFlags);
        }

        int before = start - SkipBatchCommands;

        return AtFirst(TickOfRead(start), before > 0 ? FirstAbove(TickOfRead(before)) : 0);
    }

    /// <summary>Whether any packet was noted: false for a recording built without the install's facts.</summary>
    public bool Computed => _ticks.Count > 0;

    /// <summary>Every kept record, in tick order: for <see cref="TimelineFingerprint"/> (B873 review 7, S4).</summary>
    /// <remarks>
    /// `Registers` is whether the record's `OnDataChanged`s changed anything the next computation reads that its own did
    /// not: a provider list, or the local player's cached opt-in hook (B873 review 10, item 8). Both are the engine's rule
    /// for a frame reading several packets — it computes once before any of their `OnDataChanged`s (`cdll_client_int.cpp:2151`,
    /// `:2194`), so it sees the providers AND the cache as they stood before the first. Counting a cache clear changed the
    /// fingerprint of every timeline whose local player's cache was cleared, which re-keys any cached walk of it.
    /// </remarks>
    public IReadOnlyList<(int Tick, LocalVisionFlags Receiving, LocalVisionFlags After, bool Registers, IReadOnlyList<(int Registered, LocalVisionFlags Flags)> Variants)> Records =>
        [.. _ticks.Select((tick, at) => (tick, _values[at].Receiving, _values[at].After, _registered[at] > RegisteredBefore(at), _variants[at]))];

    /// <summary>
    /// Each record's receiving computation under the provider lists and caches of an earlier frame start, by that start's
    /// registered count (B873 review 11, item 3); a start absent here computes the record's own receiving flags.
    /// </summary>
    private readonly List<IReadOnlyList<(int Registered, LocalVisionFlags Flags)>> _variants = [];

    /// <summary>How many kept records changed a provider list or the local player's cache: the latest frame start's key.</summary>
    public int Registered => _registered.Count > 0 ? _registered[^1] : 0;

    /// <summary>One packet's two computations.</summary>
    /// <param name="tick">The packet's tick.</param>
    /// <param name="receiving">The frame that reads it: before its `OnDataChanged`s.</param>
    /// <param name="after">Every frame after: over the providers its `OnDataChanged`s registered.</param>
    /// <param name="registers">
    /// Whether its `OnDataChanged`s changed any provider list (`AddProvider`, `RemoveProvider`) or cleared the local player's
    /// opt-in cache (review 9, item 6; review 10, item 8): when false, <paramref name="after"/> is
    /// <paramref name="receiving"/> by construction (B873 review 8, item 1b).
    /// </param>
    /// <param name="variants">
    /// Its receiving computation as a frame that started at an earlier registering record computes it
    /// (<c>TfWeaponModels.VisionUnderFrameStarts</c>, review 11, item 3); empty when none differs.
    /// </param>
    internal void Note(
        int tick,
        LocalVisionFlags receiving,
        LocalVisionFlags after,
        bool registers = false,
        IReadOnlyList<(int Registered, LocalVisionFlags Flags)>? variants = null)
    {
        tick = Math.Max(tick, _lastTick);
        _lastTick = tick;
        variants ??= [];

        if (_ticks.Count > 0 && _ticks[^1] == tick)
        {
            // A repeated tick: one frame reads both packets (no drawn tick tells them apart) and computes once, after both
            // `PostDataUpdate`s and before either's `OnDataChanged`s (`cdll_client_int.cpp:2151`, `:2194`) — the later
            // packet's state over the providers and caches before the first (B873 review 11, item 3): its variant under the
            // frame start before the tick when an earlier packet at it registered. The last packet's after record replaces.
            bool earlierRegistered = _registered[^1] > RegisteredBefore(_registered.Count - 1);

            _values[^1] = (earlierRegistered ? Variant(variants, RegisteredBefore(_registered.Count - 1), receiving) : receiving, after);
            _variants[^1] = variants;

            // The merged record registers when either packet did; counted once.
            if (registers && !earlierRegistered)
            {
                _registered[^1]++;
            }

            return;
        }

        // Only a change is kept: a packet whose two records equal a settled previous one, and which registered nothing,
        // answers every frame the same.
        if (!registers && variants.Count == 0 && _values.Count > 0 && _values[^1] is var (lastReceiving, lastAfter)
            && lastReceiving == lastAfter && receiving == lastAfter && after == lastAfter)
        {
            return;
        }

        _ticks.Add(tick);
        _values.Add((receiving, after));
        _variants.Add(variants);
        _registered.Add((_registered.Count > 0 ? _registered[^1] : 0) + (registers ? 1 : 0));
    }

    /// <summary>The flags of the frame drawing a tick.</summary>
    /// <param name="tick">The tick the frame draws.</param>
    /// <param name="frameRead">
    /// The tick the frame had read through before its own packets; negative infinity for a jump, which reads on from the
    /// read loop before its tick's (<see cref="SkipReadBefore"/>).
    /// </param>
    /// <returns>The computation that frame drew with; all zero before the first packet.</returns>
    /// <remarks>
    /// **A frame that reads several packets computes once** (`cdll_client_int.cpp:2151`), after all their
    /// `PostDataUpdate`s and before any of their `OnDataChanged`s (`:2194`, B873 review 8, item 2): the local player's
    /// state is the LAST packet's, his providers and caches those before the FIRST's `OnDataChanged`s. The last packet's
    /// receiving record is exactly that when no packet before it in the frame changed a provider list or a cache; otherwise
    /// its variant under the frame start before the first (B873 review 11, item 3), which the build computed for every start
    /// within one read loop.
    /// </remarks>
    public LocalVisionFlags At(double tick, double frameRead) =>
        // The first record this frame read: the first above the tick it had read through. A jump is the last read loop of a
        // skip from the file's start, which read on from the loop before it (B873 review 10, item 3).
        AtFirst(tick, FirstAbove(double.IsNegativeInfinity(frameRead) ? SkipReadBefore(tick) : frameRead));

    /// <summary><see cref="At"/> for a frame whose first record read is known by index.</summary>
    private LocalVisionFlags AtFirst(double tick, int first)
    {
        int at = _ticks.BinarySearch((int)Math.Floor(tick));
        int index = at >= 0 ? at : ~at - 1;

        if (index < 0)
        {
            return default;
        }

        if (first > index)
        {
            return _values[index].After;
        }

        // Any record in [first, index) that changed a provider list: the last record's state over the frame start before
        // `first` (B873 review 11, item 3).
        int start = RegisteredBefore(first);

        return RegisteredBefore(index) > start ? Variant(_variants[index], start, _values[index].Receiving) : _values[index].Receiving;
    }

    /// <summary>The variant computed under a frame start; <paramref name="own"/> when none was kept, which computes the same.</summary>
    private static LocalVisionFlags Variant(IReadOnlyList<(int Registered, LocalVisionFlags Flags)> variants, int start, LocalVisionFlags own)
    {
        foreach ((int registered, LocalVisionFlags flags) in variants)
        {
            if (registered == start)
            {
                return flags;
            }
        }

        return own;
    }

    /// <summary>How many of the records before an index changed a provider list.</summary>
    private int RegisteredBefore(int index) => index > 0 ? _registered[index - 1] : 0;

    /// <summary>
    /// One drawn frame's flags, the cvar as this frame read it noted for the updates it plays: the one composition the moment
    /// source and every test read (B873 review 8, item 5).
    /// </summary>
    /// <param name="frameRead">The tick the frame had read through before its own packets.</param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision` as this frame reads it.</param>
    /// <param name="playback">The record of the cvar as each update was played; one call per drawn frame.</param>
    /// <returns>The frame's flags.</returns>
    public VisionFrame FrameAt(double frameRead, double tick, bool spectatePyrovision, ConVarPlayback playback)
    {
        ArgumentNullException.ThrowIfNull(playback);

        playback.Observe(frameRead, spectatePyrovision);
        playback.Played(double.IsNegativeInfinity(frameRead) ? SkipReadBefore(tick) : frameRead, tick);
        (int vision, int weaponVision) = At(tick, frameRead).With(spectatePyrovision);

        return new VisionFrame(vision, weaponVision, playback, this);
    }

    /// <summary>The index of the first record above a tick; the count when none is.</summary>
    private int FirstAbove(double frameRead)
    {
        if (double.IsNegativeInfinity(frameRead) || double.IsNaN(frameRead))
        {
            return 0;
        }

        if (frameRead >= int.MaxValue)
        {
            return _ticks.Count;
        }

        int above = (int)Math.Floor(frameRead) + 1;
        int at = _ticks.BinarySearch(above);

        return at >= 0 ? at : ~at;
    }

    /// <summary>
    /// `ConVar::GetBool()`: `!!GetInt()`, whose integer is `(int)( fNewValue )` of `( float )atof( value )`
    /// (`ConVar::InternalSetValue`, `convar.cpp:792`, `:802`).
    /// </summary>
    /// <param name="value">The cvar's string; null for its default.</param>
    /// <returns>Whether it reads as true.</returns>
    /// <remarks>
    /// `atof` reads the longest numeric prefix and stops at the first character that cannot continue it — "1abc" is 1,
    /// "0.5" is 0.5, "abc" is 0 (B873 review 6, item 10). **Through a float** (review 7, S6): "0.9999999999" is 1.0f, so
    /// true, where the double truncates to 0.
    /// </remarks>
    public static bool IsTrue(string? value)
    {
        if (value is null)
        {
            return false;
        }

        string text = value.TrimStart();

        // The longest prefix `double.TryParse` accepts is `atof`'s, for the decimal forms a cvar holds.
        for (int length = text.Length; length > 0; length--)
        {
            if (double.TryParse(
                text.AsSpan(0, length),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture,
                out double number))
            {
                return (int)(float)number != 0;
            }
        }

        return false;
    }
}

/// <summary>
/// The value `tf_spectate_pyrovision` had when each update was PLAYED, which a TF weapon's world-model translation baked
/// in (B873 review 6, item 3).
/// </summary>
/// <remarks>
/// **The engine keeps a weapon's translated model until its next update**: `CTFWeaponBase::UpdateModelIndex` and
/// `C_BaseCombatWeapon::OnDataChanged` translate at an update, and a console change runs `VisionMode_ChangeCallback`
/// (`c_tf_player.cpp:153-160`), whose `CalculateVisionUsingCurrentFlags` re-validates wearables only (`:8112-8131`). So
/// an update played before the change keeps the old value's model, one played after takes the new. **A seek backwards
/// replays every update with the value then**, as a demo rewind does — so it starts the record again.
///
/// **Its contract is one call per drawn frame, in playback order** (review 7, item 7): the presenter's `Show` is the only
/// caller, and it passes the tick its frame had READ through (`_frameRead`), the boundary between the updates earlier
/// frames played and the ones this frame plays. A repeated frame (the same read tick) changes nothing.
/// </remarks>
public sealed class ConVarPlayback
{
    private readonly List<(double Tick, bool Value)> _changes = [];

    private bool _baseline;

    private bool _current;

    private double _last = double.NaN;

    /// <summary>One frame: the tick it had read through and the value it read.</summary>
    /// <param name="frameRead">The tick read before this frame's packets; every update above it is this frame's.</param>
    /// <param name="value">The cvar as this frame read it.</param>
    public void Observe(double frameRead, bool value)
    {
        if (double.IsNaN(_last) || frameRead < _last)
        {
            _baseline = value;
            _changes.Clear();
            _frames.Clear();
        }
        else if (value != _current)
        {
            // Every update through the read tick was played by an earlier frame, with the old value.
            _changes.Add((frameRead, value));
        }

        _current = value;
        _last = frameRead;
    }

    /// <summary>Every frame since the last restart that read more than one tick: the tick read before it and the tick it drew.</summary>
    private readonly List<(double Read, double Tick)> _frames = [];

    /// <summary>One frame's span, after <see cref="Observe"/>; kept only when it read more than one tick.</summary>
    /// <param name="read">The tick read before its packets; for a jump, the read loop before its tick's.</param>
    /// <param name="tick">The tick it drew.</param>
    /// <remarks>
    /// **A weapon's update translates with its frame's computation** (B873 review 12, item 5): `OnRenderStart` computes once
    /// (`cdll_client_int.cpp:2151`) and every `OnDataChanged` of the frame runs after it (`:2194`), so an update read with
    /// later packets takes the LAST packet's state over the providers before the first. A frame reading one tick computes
    /// exactly the update's own record, which the build keeps; only a wider frame needs remembering.
    /// </remarks>
    internal void Played(double read, double tick)
    {
        if (Math.Floor(tick) - Math.Floor(read) > 1)
        {
            _frames.Add((read, tick));
        }
    }

    /// <summary>The frame that read an update, when it read more than one tick; null when the update's own record is its frame's.</summary>
    /// <param name="updateTick">The update's tick.</param>
    /// <returns>The tick read before that frame and the tick it drew.</returns>
    public (double Read, double Tick)? PlayedBy(int updateTick)
    {
        foreach ((double read, double tick) frame in _frames)
        {
            if (frame.read < updateTick && updateTick <= frame.tick)
            {
                return frame;
            }
        }

        return null;
    }

    /// <summary>The value the update at a tick was played with.</summary>
    /// <param name="updateTick">The update's tick.</param>
    /// <returns>The value.</returns>
    public bool PlayedWith(int updateTick)
    {
        bool value = _baseline;

        foreach ((double tick, bool changed) in _changes)
        {
            if (tick < updateTick)
            {
                value = changed;
            }
        }

        return value;
    }
}
