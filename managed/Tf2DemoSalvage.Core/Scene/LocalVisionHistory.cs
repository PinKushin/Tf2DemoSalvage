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
    /// <summary>The watcher's cvar `GetVisionFilterFlags` reads for a spectator (`c_tf_player.cpp:8083`).</summary>
    public const string SpectatePyrovision = "tf_spectate_pyrovision";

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
/// What the local player's vision flags are computed from, packet by packet, keyed by command ordinal (B873 review 12d),
/// with the watcher's `tf_spectate_pyrovision` left to the moment it is read.
/// </summary>
/// <remarks>
/// **The cvar is the only input of `GetVisionFilterFlags` that is the watcher's, not the recording's**: the opt-in
/// attribute, the holiday and the freeze cam's forced flags are all the demo's, and the view ORs `TF_VISION_FILTER_PYRO` in
/// (<see cref="LocalVisionFlags.With"/>).
///
/// **The flags are the playback's, not the build's** (review 12d; D259): `UpdateLocalPlayerVisionFlags` (`:2151`) and
/// `ProcessOnDataChangedEvents` (`:2194`) run once per RENDER, after all the packets that render read, so what a frame draws
/// depends on which packets each earlier render read — one read loop while skipping, one host frame while playing, which
/// the file does not hold. The build keeps every packet's inputs (<see cref="VisionInput"/>) and the playback runs one
/// <see cref="VisionStep"/> over them, rendering once per drawn frame (<see cref="FrameAt"/>). Reviews 7-12 noted two
/// records a packet and per-start variants instead; every grouping they could not foresee was a divergence.
/// </remarks>
public sealed class LocalVisionHistory
{
    /// <summary>The tick of every `Packet` and `Signon` command in file order, each no lower than the one before.</summary>
    private readonly List<int> _readTicks = [];

    /// <summary>Every recorded input, in command order.</summary>
    private readonly List<VisionInput> _inputs = [];

    /// <summary>The index in <see cref="_inputs"/> of each command's first input.</summary>
    private readonly List<int> _commandInputs = [];

    /// <summary>The install's facts the hooks are asked of; null for a recording built without them, which computes nothing.</summary>
    internal IModelFacts? Facts { get; set; }

    /// <summary>Every recorded input, in command order: for <see cref="TimelineFingerprint"/>.</summary>
    public IReadOnlyList<VisionInput> Inputs => _inputs;

    /// <summary>One input of the packet being read.</summary>
    /// <param name="input">The input.</param>
    internal void Record(in VisionInput input) => _inputs.Add(input);

    /// <summary>Command <paramref name="read"/>'s inputs (0-based); inputs recorded before the first command go with it.</summary>
    /// <param name="read">The command's ordinal, from 0.</param>
    /// <returns>Its span of inputs.</returns>
    internal ReadOnlySpan<VisionInput> InputsOf(int read)
    {
        // A window's grid reads the recording's commands; one past its own decode it holds no inputs of (B876 review 6, R6).
        if (read >= _commandInputs.Count && read > 0)
        {
            return [];
        }

        int start = read == 0 ? 0 : _commandInputs[read];
        int end = read + 1 < _commandInputs.Count ? _commandInputs[read + 1] : _inputs.Count;

        return System.Runtime.InteropServices.CollectionsMarshal.AsSpan(_inputs)[start..end];
    }

    /// <summary>A step over these inputs, from the file's start.</summary>
    internal VisionStep NewStep() => new(Facts!);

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
    /// reload, and its counter starts at 0 at the position. A command behind the last is counted at the last tick: no
    /// frame draws earlier than the frame before it.
    /// </remarks>
    internal void NoteRead(int tick)
    {
        _readTicks.Add(_readTicks.Count > 0 ? Math.Max(tick, _readTicks[^1]) : tick);
        _commandInputs.Add(_inputs.Count);
    }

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

        IReadOnlyList<int> ticks = Ticks;

        if (tick >= int.MaxValue)
        {
            return ticks.Count;
        }

        int floor = (int)Math.Floor(tick);
        int low = 0;
        int high = ticks.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (ticks[middle] <= floor)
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

    /// <summary>The ordinal of every read that held an `svc_PacketEntities`, ascending (B891 round 12).</summary>
    private readonly List<int> _entityReads = [];

    /// <summary>The read being noted holds an `svc_PacketEntities`, an empty one included.</summary>
    internal void NoteEntities()
    {
        if (_entityReads.Count == 0 || _entityReads[^1] != Reads)
        {
            _entityReads.Add(Reads);
        }
    }

    /// <summary>
    /// The first read after read <paramref name="read"/> of tick <paramref name="tick"/> that holds an
    /// `svc_PacketEntities`, with its tick, or null after the last (B891 rounds 11-12): only such a read runs
    /// `CL_ReadPreserveEnt` and `PostDataUpdate`, which relink a move child. A point-of-view recording holds packets
    /// without one (13 on `tf2-2007-build3258-spec-pov-cp_granary`, `packets-without-entities`). A null or empty grid,
    /// a track built without a recording's commands, reads one every tick, each with entities.
    /// </summary>
    /// <param name="grid">The recording's grid.</param>
    /// <param name="tick">The grid tick of the leave's read.</param>
    /// <param name="read">The leave's read; 0 for one noted before its track had a grid.</param>
    /// <returns>The relinking read's tick and ordinal.</returns>
    internal static (int Tick, int Read)? RelinkAfter(LocalVisionHistory? grid, int tick, int read)
    {
        if (grid is null || grid.Ticks.Count == 0)
        {
            return (tick + 1, 0);
        }

        // A leave noted before the track had a grid: its tick's last read.
        if (read == 0)
        {
            read = grid.ReadsThrough(tick);
        }

        IReadOnlyList<int> entityReads = grid.EntityReads;
        int low = 0;
        int high = entityReads.Count;

        while (low < high)
        {
            int middle = (low + high) / 2;

            if (entityReads[middle] <= read)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low < entityReads.Count ? (grid.Ticks[entityReads[low] - 1], entityReads[low]) : null;
    }

    /// <summary>Every read noted, in order: what a walk hands its windows (B876 "Window vs whole").</summary>
    internal IReadOnlyList<int> ReadTicks => _readTicks;

    /// <summary>Every read holding entities, in order, handed to windows with <see cref="ReadTicks"/>.</summary>
    internal IReadOnlyList<int> EntityReadOrdinals => _entityReads;

    /// <summary>The whole recording's reads, for a window decoded short of the file's end; null for a whole build.</summary>
    private IReadOnlyList<int>? _recordingReads;

    /// <summary>The whole recording's reads holding entities, beside <see cref="_recordingReads"/>.</summary>
    private IReadOnlyList<int>? _recordingEntityReads;

    /// <summary>Hands a window the whole recording's reads, of which its own are the first (B876 "Window vs whole").</summary>
    /// <param name="reads">The walk's <see cref="ReadTicks"/>, final.</param>
    /// <param name="entityReads">The walk's <see cref="EntityReadOrdinals"/>, final.</param>
    internal void KnowRecording(IReadOnlyList<int> reads, IReadOnlyList<int> entityReads)
    {
        _recordingReads = reads;
        _recordingEntityReads = entityReads;
    }

    /// <summary>The reads holding entities: the whole recording's in a window, this history's own otherwise.</summary>
    private IReadOnlyList<int> EntityReads => _recordingEntityReads ?? _entityReads;

    /// <summary>
    /// The grid's reads: the whole recording's in a window, so a loop its decode stops inside ends, and is counted, where the
    /// whole recording's does; this history's own otherwise. Equal through the window's last command.
    /// </summary>
    private IReadOnlyList<int> Ticks => _recordingReads ?? _readTicks;

    /// <summary>The tick of the last command among the first <paramref name="read"/>; negative infinity for none.</summary>
    internal double TickOfRead(int read) => read > 0 ? Ticks[Math.Min(read, Ticks.Count) - 1] : double.NegativeInfinity;

    /// <summary>
    /// What a game event at <paramref name="tick"/> found in `g_nLocalPlayerVisionFlags` on the playthrough one frame a tick
    /// (D270, above Valve; B876): the computation of the frame drawing the tick before, since an event fires as its packet
    /// is read and the frame's own flags are computed after (`cdll_client_int.cpp:2151`; B873 review 8, item 4).
    /// </summary>
    /// <param name="tick">The event's tick.</param>
    /// <param name="playthrough">A playback of its own, never drawn: its renders are the playthrough's over the whole recording.</param>
    /// <returns>That render's computation; 0 before any render.</returns>
    /// <remarks>
    /// The answer for an event a seek's HUD hears from a window it did not play — a rewind's, a forward skip's, a cold
    /// seek's — so the feed holds what playing to the tick holds, whichever path reached it. Replaces TF2's skip loops and
    /// loading plaque (B873 reviews 10-13), which a seek no longer reads.
    /// </remarks>
    public LocalVisionFlags PlayedBefore(int tick, ConVarPlayback playthrough)
    {
        ArgumentNullException.ThrowIfNull(playthrough);

        // A jump to the last command's tick renders every tick of the recording once; asked again only as the recording grows.
        if (playthrough.Renders.ReadSoFar < Math.Min(ReadsThrough(tick), Reads))
        {
            playthrough.Renders.Frame(this, double.NegativeInfinity, TickOfRead(Reads));
        }

        return playthrough.Renders.HeardAt(ReadsThrough(tick - 1d)) ?? default;
    }

    /// <summary>
    /// The flags the drawn render before <paramref name="tick"/> computed, with `tf_spectate_pyrovision` as that render read
    /// it (D283 group F): what a wearable's last `ValidateModelIndex` used before a corpse made at the tick copied its model.
    /// </summary>
    /// <param name="tick">The corpse's first tick.</param>
    /// <param name="playback">The drawn playback, since its last reload: a rewind or a jump replays with the cvar then.</param>
    /// <returns><c>g_nLocalPlayerVisionFlags</c> and <c>…WeaponsCheck</c>; 0 before any render.</returns>
    /// <remarks>
    /// The render is the LAST at its read count, and the cvar the one it drew with (D283 group F round 4): above the tick
    /// rate or paused, a frame reading nothing new renders again, and every frame's `OnRenderStart` reads the cvar then
    /// (`cdll_client_int.cpp:2151`), which the next draw's `ValidateModelIndex` uses (`c_baseanimating.cpp:3195`).
    /// </remarks>
    public (int Vision, int WeaponVision) DrawnBefore(int tick, ConVarPlayback playback)
    {
        ArgumentNullException.ThrowIfNull(playback);

        (int Reads, LocalVisionFlags Flags)? render = playback.Renders.LastAt(ReadsThrough(tick - 1d));

        return (render?.Flags ?? default).With(playback.RenderedWith(render?.Reads ?? -1, first: false));
    }

    /// <summary>
    /// The flags the drawn render that read <paramref name="tick"/> computed, with the cvar it read: what an `OnDataChanged`
    /// of that frame validates with (`cdll_client_int.cpp:2151`, `:2194`) — a dying disguised spy's `UpdateWearables`
    /// (`c_tf_player.cpp:4591-4597`) before his corpse copies the models (D283 group F round 4).
    /// </summary>
    /// <param name="tick">The corpse's first tick.</param>
    /// <param name="playback">The drawn playback.</param>
    /// <returns><c>g_nLocalPlayerVisionFlags</c> and <c>…WeaponsCheck</c>; 0 when no render read it.</returns>
    public (int Vision, int WeaponVision) DrawnAt(int tick, ConVarPlayback playback)
    {
        ArgumentNullException.ThrowIfNull(playback);

        (int Reads, LocalVisionFlags Flags)? render = playback.Renders.FirstFrom(ReadsThrough(tick));

        return (render?.Flags ?? default).With(playback.RenderedWith(render?.Reads ?? -1, first: true));
    }

    /// <summary>One command's inputs, then its local player's `PostDataUpdate`.</summary>
    internal void Apply(VisionStep step, int read)
    {
        foreach (VisionInput input in InputsOf(read))
        {
            step.Apply(input);
        }

        step.EndPacket();
    }

    /// <summary>Whether the recording was built with the install's facts: false computes nothing.</summary>
    public bool Computed => Facts is not null;

    /// <summary>
    /// One drawn frame's flags, the cvar as this frame read it noted for the updates it plays: the one composition the moment
    /// source and every test read (B873 review 8, item 5; review 12d).
    /// </summary>
    /// <param name="frameRead">
    /// The tick the frame had read through before its own packets; negative infinity for a jump, a skip from the file's start.
    /// </param>
    /// <param name="tick">The tick it draws.</param>
    /// <param name="spectatePyrovision">The watcher's `tf_spectate_pyrovision` as this frame reads it.</param>
    /// <param name="playback">The playback's renders and the cvar as each update was played; one call per drawn frame.</param>
    /// <param name="hostFrame">The host frame showing it (<see cref="VisionRenders.Frame"/>); null outside one.</param>
    /// <returns>The frame's flags.</returns>
    /// <remarks>
    /// **One render per host frame** (`cdll_client_int.cpp:2151`, `:2194`): every show inside one host frame keeps the first
    /// show's read tick (<c>MomentPresenter</c>), so a call with the read tick and host frame of the render still open
    /// replaces it — the render happens once, after all the frame's packets. A new read tick or host frame closes the render
    /// before (its `OnDataChanged`s) and opens one. A frame that does not read on from the last render replays the
    /// playthrough, one render a tick (D270; <see cref="VisionRenders"/>).
    /// </remarks>
    public VisionFrame FrameAt(
        double frameRead,
        double tick,
        bool spectatePyrovision,
        ConVarPlayback playback,
        long? hostFrame = null)
    {
        ArgumentNullException.ThrowIfNull(playback);

        playback.Observe(frameRead, spectatePyrovision, playback.Renders.ReadSoFar);
        (int vision, int weaponVision) = playback.Renders.Frame(this, frameRead, tick, hostFrame).With(spectatePyrovision);
        playback.Rendered(playback.Renders.ReadSoFar, playback.Renders.ReplacedFirst);

        return new VisionFrame(vision, weaponVision, playback);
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
/// frames played and the ones this frame plays. A repeated frame (the same read tick) changes nothing, except a repeated
/// jump: every jump starts the record again (B873 reviews 15-16), a second show of one host frame taking the value its
/// replaced render draws with.
/// </remarks>
public sealed class ConVarPlayback
{
    /// <summary>Each change: the commands earlier frames had read (an update read past them is played with it) and the value.</summary>
    private readonly List<(int FromRead, bool Value)> _changes = [];

    private bool _baseline;

    private bool _current;

    private double _last = double.NaN;

    /// <summary>One frame: the tick it had read through and the value it read.</summary>
    /// <param name="frameRead">The tick read before this frame's packets; every update above it is this frame's.</param>
    /// <param name="value">The cvar as this frame read it.</param>
    /// <param name="readBefore">
    /// The commands the renders before this frame had read: an update read past them is this frame's or later's, played
    /// with this value (B873 review 14, item 3 — a tick a skip's loop ended inside splits there, not at the tick).
    /// </param>
    public void Observe(double frameRead, bool value, int readBefore)
    {
        // A jump reloads from the file's start (`SkipToTick`, `0x180074e10`), so it is a new playback even after a jump:
        // negative infinity is not below itself (B873 review 15, Gemini). A second show of one host frame at negative
        // infinity does not reload but REPLACES the frame's render, which then draws with this value, so taking it as the
        // baseline keeps every update that render played on it (review 16, judged).
        if (double.IsNaN(_last) || double.IsNegativeInfinity(frameRead) || frameRead < _last)
        {
            _baseline = value;
            _changes.Clear();
            _rendered.Clear();
            _renderedReads = -1;
        }
        else if (value != _current)
        {
            // Every update the earlier frames read was played by them, with the old value.
            _changes.Add((readBefore, value));
        }

        _current = value;
        _last = frameRead;
    }

    /// <summary>The renders this playback made: the vision step over the recording's inputs (B873 review 12d).</summary>
    internal VisionRenders Renders { get; } = new();

    /// <summary>
    /// The computation the render that read an update made — what its `OnDataChanged` translated with (B873 review 12, item
    /// 5): `OnRenderStart` computes once (`cdll_client_int.cpp:2151`) and every `OnDataChanged` of the render runs after it
    /// (`:2194`).
    /// </summary>
    /// <param name="updateRead">The commands read through the update's packet (<see cref="VisionUpdate.Read"/>).</param>
    /// <returns>The render's flags; null when this playback has made no render reading it.</returns>
    public LocalVisionFlags? PlayedBy(int updateRead) => Renders.PlayedBy(updateRead);

    /// <summary>
    /// Each read count whose renders drew with a value other than the count before's last: the count, its first render's
    /// value and its last's (D283 group F round 4). Keyed on the render, not on the commands it read past, because a frame
    /// reading no new command (above the tick rate, a pause) draws with this frame's value, and one reading several draws
    /// none of them with it until its own render.
    /// </summary>
    private readonly List<(int Reads, bool First, bool Last)> _rendered = [];

    /// <summary>The read count of the last render noted; -1 for none since the playback began.</summary>
    private int _renderedReads = -1;

    /// <summary>A drawn frame rendered, having read <paramref name="reads"/> commands, with this frame's value.</summary>
    /// <param name="reads">The commands the render had read (<see cref="VisionRenders.ReadSoFar"/> after it).</param>
    /// <param name="replacesFirst">
    /// Whether it replaced its count's first render, a show of the same host frame again (<see cref="VisionRenders.ReplacedFirst"/>):
    /// the replaced show was not a render, so its value is not the count's first.
    /// </param>
    internal void Rendered(int reads, bool replacesFirst = false)
    {
        // The entry of the renders at the count before, rebuilt: this render joins them, or the show it replaces was none.
        bool same = reads == _renderedReads;
        if ((same || replacesFirst) && _rendered.Count > 0 && _rendered[^1].Reads == _renderedReads)
        {
            _rendered.RemoveAt(_rendered.Count - 1);
        }

        bool before = _rendered.Count > 0 ? _rendered[^1].Last : _baseline;
        if (!same || replacesFirst)
        {
            _renderedFirst = _current;
        }

        // Kept only where the count's renders drew with a value other than the count before's last.
        if (_renderedFirst != before || _current != before)
        {
            _rendered.Add((reads, _renderedFirst, _current));
        }

        _renderedReads = reads;
    }

    /// <summary>The value the first render at <see cref="_renderedReads"/> drew with.</summary>
    private bool _renderedFirst;

    /// <summary>The value the render at <paramref name="reads"/> drew with: the count's first or last render.</summary>
    /// <param name="reads">The render's own count (<see cref="VisionRenders.LastAt"/>, <see cref="VisionRenders.FirstFrom"/>).</param>
    /// <param name="first">Whether the count's first render is meant, rather than its last.</param>
    /// <returns>The value.</returns>
    internal bool RenderedWith(int reads, bool first)
    {
        for (int at = _rendered.Count - 1; at >= 0; at--)
        {
            if (_rendered[at].Reads <= reads)
            {
                return first && _rendered[at].Reads == reads ? _rendered[at].First : _rendered[at].Last;
            }
        }

        return _baseline;
    }

    /// <summary>The value an update was played with, keyed by the commands read through its packet as its render is.</summary>
    /// <param name="updateRead">The commands read through the update's packet (<see cref="VisionUpdate.Read"/>).</param>
    /// <returns>The value.</returns>
    public bool PlayedWith(int updateRead)
    {
        bool value = _baseline;

        foreach ((int fromRead, bool changed) in _changes)
        {
            if (fromRead < updateRead)
            {
                value = changed;
            }
        }

        return value;
    }
}
