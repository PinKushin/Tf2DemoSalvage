using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// **A reference model of the engine's interpolated variables, the oracle the checkpoint sweep lacked** (B920 round
/// 12, D269). The sweep compared a window with the whole timeline, and round 10 showed the whole timeline can be the
/// wrong side; this model holds each variable's history as the engine does, deleting what it deletes, and computes
/// the value each frame draws with the engine's own arithmetic, for a test to compare with what the timeline drew.
/// </summary>
/// <remarks>
/// Transcribed from `game/client/interpolatedvar.h`, `lerp_functions.h` and `c_baseentity.cpp` (source-sdk-2013),
/// one list per watcher:
/// - `AddToHead` with its flush loop (`interpolatedvar.h:701-728`, the loop `:709-714`, epsilon `:711`); `Reset`'s
///   three unflushed entries (`:740-751`).
/// - `NoteChanged` (`:629-670`): `bRet` is the memcmp of the networked value against the head (`:636-640`), and it
///   prunes at `curtime − amount − EXTRA_INTERPOLATION_HISTORY_STORED` (`:667`) whatever `bRet` says. **That curtime
///   is the packet's server tick** (round 14, item 4): `CClientState::ProcessTick` (engine.dll x64 `0x1801fb8c0`)
///   writes `gpGlobals->curtime = net_Tick · interval` before the packet's entities are read, so a latch prunes on
///   the server's clock, not the client clock a frame interpolates on. `m_LastNetworkedTime` is that tick too
///   (`NoteLastNetworkedValue`, `:620-624`; `g_flLastPacketTimestamp` from `engine->GetLastTimeStamp()` at
///   `FRAME_NET_UPDATE_START`, `cdll_client_int.cpp:2303`).
/// - `OnLatchInterpolatedVariables` (`c_baseentity.cpp:2806-2836`): `bRet` sets `m_bNeedsToInterpolate`, and the
///   entity is added to the interpolation list at every latch.
/// - `Interp_Interpolate` (`c_baseentity.cpp:861-893`): a frame whose curtime is below the last listed frame's
///   re-arms every watcher; each armed watcher's `Interpolate` (`interpolatedvar.h:965-1059`) clears its arm on
///   `bNoMoreChanges` and prunes after (`:1057`); one with no entries answers 0 and stays armed (`:971-974`); the
///   entity leaves the list when no watcher is left (`c_baseentity.cpp:2927-2928`). A paused engine interpolates
///   nothing and the entity leaves the list (`InterpolateServerEntities`, `:3226-3229`; `BaseInterpolatePart1`,
///   `:2845-2850`).
/// - `GetInterpolationInfo` (`interpolatedvar.h:798-888`), the fallback without `bNoMoreChanges` included
///   (`:877-882`); then `_Interpolate`'s `Lerp` (`:1310-1341`), `_Interpolate_Hermite` with `TimeFixup2_Hermite`'s
///   respacing (`:1371-1458`) and `Lerp_Hermite` (`lerp_functions.h:41-57`), all in floats as the engine has them.
/// - Extrapolation past the head (`interpolatedvar.h:1003-1026`, `_Extrapolate` `:1344-1368`): on while not paused
///   (`cl_extrapolate`, `c_baseentity.cpp:3254-3260`), when the newest packet read is no newer than the watcher's
///   last latch. The timeline does not extrapolate (B866, OPEN); the frames it reaches are marked so.
/// - The watchers that only keep the entity listed (round 14, item 3): the angles, the pose parameters, and overlay
///   element 0 for as long as a life covers it (`ResizeAnimationLayerCallback`, `c_baseanimatingoverlay.cpp:67-111`:
///   a resize re-adds the watcher and `AddVar` arms it, `c_baseentity.cpp:6404`).
///
/// **What it takes from the timeline, and so does not check**: the latches themselves (each history's append log:
/// changetime, arrival and values, which is what the decoder and `PostDataUpdate`'s latch conditions produced), each
/// frame's delay and clock lag (`InterpolationSchedule`, `ClientClock`), the overlay's lives, and `ShouldInterpolate`
/// at each latch (`ScenePropTrack.ListedAt`). From the demo it takes each packet's `net_Tick`. What it checks is
/// everything after: flushing, both prunes, arming and re-arming, the list, settling and the arithmetic of the value.
/// **On the timeline's tick axis**: changetimes and targets are ticks, and a fraction is their quotient as a double
/// rounded to a float, where the engine divides float seconds (`:842-843`); the 0.0001 thresholds are seconds in the
/// engine and stand here as ticks, which on whole-tick changetimes decides nothing differently (round 14, item 17).
/// **Not modelled**: a looping variable (the generator's model loops nothing, `LoopingLerp`), and the overlay's own
/// value, which only its listing reaches here.
/// </remarks>
internal sealed class EngineInterpolationModel
{
    /// <summary>The engine's `0.0001f`, on a tick axis.</summary>
    private const double Epsilon = 0.0001d;

    private readonly ScenePropTrack _track;

    private readonly List<Watcher> _watchers;

    private readonly IReadOnlyDictionary<int, int> _packets;

    private readonly double _extra;

    /// <summary>`cl_extrapolate_amount`, 0.25 s (`interpolatedvar.cpp:29`), in ticks.</summary>
    private readonly double _extrapolateLimit;

    /// <summary>`_Extrapolate`'s `0.001f` (`interpolatedvar.h:1353`), in ticks.</summary>
    private readonly double _extrapolateSpan;

    private bool _listed;

    private double _lastInterpolationTime;

    private int? _lastStamp;

    private Watcher? _layer;

    private EngineInterpolationModel(ScenePropTrack track, IReadOnlyDictionary<int, int> packets)
    {
        _track = track;
        _packets = packets;
        _watchers =
        [
            new("origin", track.Simulation, ScenePropTrack.OriginVariable, [0, 1, 2]),
            new("angles", track.Simulation, new ScenePropTrack.HistoryVariable(3, 3), []),
            new("cycle", track.AnimationHistory, ScenePropTrack.CycleVariable, [0]),
            new("controller", track.ControllerHistory, ScenePropTrack.WholeVariable, [0]),
            new("pose", track.PoseParameterHistory, ScenePropTrack.WholeVariable, []),
        ];

        // `EXTRA_INTERPOLATION_HISTORY_STORED` is 0.05 s (`interpolatedvar.h:41`).
        double interval = track.Interpolation.IntervalPerTick > 0d
            ? track.Interpolation.IntervalPerTick
            : ScenePropTrack.Tf2TickInterval;
        _extra = 0.05d / interval;
        _extrapolateLimit = 0.25d / interval;
        _extrapolateSpan = 0.001d / interval;
    }

    /// <summary>The watchers compared, by name: the origin's X, Y and Z, the cycle, and bone controller 0.</summary>
    public static IReadOnlyList<string> Compared { get; } = ["origin", "cycle", "controller"];

    /// <summary>
    /// The key of <c>arms</c> that says the entity left the list at a pause and no latch has listed it.
    /// </summary>
    public const string OffSincePause = "off since a pause";

    /// <summary>
    /// The key of <c>arms</c> that says the newest latch's `ShouldInterpolate` refused: for a prop with no move
    /// children that is `IsVisible()` false or no model (`c_baseentity.cpp:3030-3050`).
    /// </summary>
    /// <remarks>
    /// **Not "nothing is drawn"** (round 16, item 11, which round 14 read so): a creation's latch runs before
    /// `ValidateModelIndex` (`c_baseentity.cpp:2583-2609`), so `GetModel()` is still null, and a PVS entry's before
    /// `OnDataChanged`'s `UpdateVisibility` gives it a render handle again; both refuse and both entities are drawn,
    /// with the members the update left. Those are the only refusals the generated demos make, so the frames are
    /// compared.
    /// </remarks>
    public const string Refused = "refused by its latch";

    /// <summary>The key of <c>arms</c> that says the frame was paused.</summary>
    public const string Paused = "paused";

    /// <summary>
    /// The key of <c>arms</c> that says a watcher had settled and a latch that changed nothing came since: the engine
    /// draws what it settled on, and B864 is the timeline re-blending there.
    /// </summary>
    /// <param name="name">A compared watcher's name.</param>
    /// <returns>The key.</returns>
    public static string QuietKey(string name) => name + " after a latch that changed nothing";

    /// <summary>The key of <c>arms</c> that says a watcher's value is an extrapolation past its head (B866).</summary>
    /// <param name="name">A compared watcher's name.</param>
    /// <returns>The key.</returns>
    public static string ExtrapolatedKey(string name) => name + " extrapolated";

    /// <summary>
    /// The key of <c>arms</c> that says a watcher's value is the oldest entry it held, its target below every one
    /// (`interpolatedvar.h:877-882`).
    /// </summary>
    /// <param name="name">A compared watcher's name.</param>
    /// <returns>The key.</returns>
    public static string BelowKey(string name) => name + " below every entry";

    /// <summary>
    /// The key of <c>arms</c> that says a back-step re-armed a watcher after a frame the overlay alone kept on the list,
    /// which the timeline does not count as a listing (B924), and it has not settled or changed since.
    /// </summary>
    /// <param name="name">A compared watcher's name.</param>
    /// <returns>The key.</returns>
    public static string LayerReArmKey(string name) => name + " re-armed after a layer's listing";

    /// <summary>The event a latch on a paused frame counts: its write is the unpack's, which a pause does not stop.</summary>
    public const string LatchInAPause = "latch in a pause";

    /// <summary>What a run found, and the events its controls count.</summary>
    /// <param name="Drawn">Per compared watcher, the value each frame draws, null before it holds anything.</param>
    /// <param name="Arms">Per key, a flag each frame: a watcher armed after it, and the classes the keys name.</param>
    /// <param name="Events">
    /// Counts: <c>re-arm</c> (a back-step re-arming a settled watcher), <c>paused</c>, <c>off since a pause</c>,
    /// <c>deep flush</c> (an append flushing three entries or more), <c>hermite</c>, <c>extrapolated</c>,
    /// <c>listed by a layer</c> (a frame the overlay alone kept on the list), <see cref="LatchInAPause"/>.
    /// </param>
    /// <param name="Excused">
    /// Per <see cref="ExtrapolatedKey"/> and <see cref="LayerReArmKey"/>, the value the timeline is known to draw on a
    /// frame of that filed class (B920 round 16, item 10): the head an extrapolation started from (B866), and what the
    /// watcher had settled on when the back-step re-armed it (B924). A mismatch is that class only when it draws that.
    /// </param>
    internal sealed record Result(
        Dictionary<string, float[]?[]> Drawn, Dictionary<string, bool[]> Arms, Dictionary<string, int> Events,
        Dictionary<string, float[]?[]> Excused);

    /// <summary>Runs a track's latches through the model, from the first arrival to <paramref name="last"/>.</summary>
    /// <param name="track">The whole timeline's track, whose append logs drive the model.</param>
    /// <param name="packets">Each packet's demo tick and its `net_Tick`, on the stamp axis.</param>
    /// <param name="last">The last frame.</param>
    /// <param name="trace">When given, one line per frame: the list, the times and every watcher's state.</param>
    /// <param name="oldest">
    /// When given, filled per watcher by name (the overlay's is <c>layer</c>) with the changetime of the oldest entry it
    /// held at each frame after the frame's latches pruned and before its interpolation did: the floor a target below
    /// every entry answers (`interpolatedvar.h:877-882`). Every frame, interpolating or not (round 16, item 15).
    /// </param>
    /// <param name="steps">
    /// Frames per tick (B920 port, part 3): 1 draws the whole ticks alone; more adds frames at <c>n + k / steps</c>,
    /// each a frame as the engine runs one between packets. No packet is read there, so no latch, update or overlay
    /// change; `Interp_Interpolate` runs at its own target and its `Interpolate` prunes after computing the value
    /// (`interpolatedvar.h:1057`), as a whole tick's does. Every array of the result is indexed
    /// <c>n · steps + k</c>.
    /// </param>
    /// <returns>What it found.</returns>
    /// <param name="betweenTicksKept">
    /// True, the engine: a frame between ticks keeps what it did (its prune, settle, write). False is an instrument,
    /// not the engine: each such frame is drawn from the state the whole tick left and then forgotten, the reading a
    /// timeline that is a function of the tick alone can match.
    /// </param>
    public static Result Run(
        ScenePropTrack track, IReadOnlyDictionary<int, int> packets, int last, List<string>? trace = null,
        Dictionary<string, double?[]>? oldest = null, int steps = 1, bool betweenTicksKept = true)
    {
        EngineInterpolationModel model = new(track, packets)
        {
            _trace = trace, _oldest = oldest, _betweenTicksKept = betweenTicksKept,
        };

        return model.Play(last, steps);
    }

    private bool _betweenTicksKept;

    /// <summary>Everything a frame can change, and how to put it back.</summary>
    private Action Keep()
    {
        bool listed = _listed;
        double lastInterpolationTime = _lastInterpolationTime;
        bool offSincePause = _offSincePause;
        bool lastListedByLayer = _lastListedByLayer;
        Dictionary<string, int> events = new(_events, StringComparer.Ordinal);
        List<Action> watchers = [.. _watchers.Select(watcher => watcher.Keep())];

        return () =>
        {
            _listed = listed;
            _lastInterpolationTime = lastInterpolationTime;
            _offSincePause = offSincePause;
            _lastListedByLayer = lastListedByLayer;
            _events.Clear();

            foreach ((string name, int count) in events)
            {
                _events[name] = count;
            }

            watchers.ForEach(restore => restore());
        };
    }

    private List<string>? _trace;

    private Dictionary<string, double?[]>? _oldest;

    private bool _offSincePause;

    /// <summary>Whether the last listed frame was kept on the list by the overlay alone (B924).</summary>
    private bool _lastListedByLayer;

    private bool _refused;

    private readonly Dictionary<string, int> _events = new(StringComparer.Ordinal);

    private void Count(string name) => _events[name] = _events.GetValueOrDefault(name) + 1;

    private Result Play(int last, int steps)
    {
        int length = (last + 1) * steps;
        Dictionary<string, float[]?[]> drawn = Compared.ToDictionary(name => name, _ => new float[]?[length]);
        Dictionary<string, bool[]> arms = Compared.Append(OffSincePause).Append(Refused).Append(Paused)
            .Concat(Compared.Select(QuietKey)).Concat(Compared.Select(ExtrapolatedKey)).Concat(Compared.Select(BelowKey))
            .Concat(Compared.Select(LayerReArmKey)).ToDictionary(name => name, _ => new bool[length]);
        Dictionary<string, float[]?[]> excused = Compared.Select(ExtrapolatedKey).Concat(Compared.Select(LayerReArmKey))
            .ToDictionary(name => name, _ => new float[]?[length]);

        // Each history's appends by arrival, the animation group's first (`c_baseentity.cpp:2583-2591`).
        foreach (Watcher watcher in _watchers)
        {
            watcher.Appends = Log(watcher.History);
        }

        int first = _watchers.Where(watcher => watcher.Appends.Count > 0)
            .Min(watcher => watcher.Appends[0].Received);

        for (int frame = first; frame <= last; frame++)
        {
            _lastStamp = _packets.TryGetValue(frame, out int stamp) ? stamp : _lastStamp;
            Overlay(frame);

            // `PreDataUpdate` puts every variable back to its last networked value before an update unpacks
            // (`Interp_RestoreToLastNetworked`, `c_baseentity.cpp:2164-2167`): what a settled watcher last wrote is
            // gone at the next update, latched or not.
            if (_track.UpdatedAt(frame))
            {
                foreach (Watcher watcher in _watchers.Where(watcher => watcher.Networked is not null))
                {
                    watcher.Write(watcher.Networked!, extrapolated: false);
                }
            }

            foreach (Watcher watcher in _watchers.OrderBy(watcher => watcher.History == _track.Simulation ? 1 : 0))
            {
                Latch(watcher, frame);
            }

            // A server pause holds until a packet lifts it, so a frame between packets is paused as its tick is.
            bool paused = _track.Clock.LastUnpausedAtOrBefore(frame) != frame;

            for (int step = 0; step < steps; step++)
            {
                Action? restore = step > 0 && !_betweenTicksKept ? Keep() : null;
                Frame(frame + ((double)step / steps), frame * steps + step, paused, length);
                restore?.Invoke();
            }
        }

        return new Result(drawn, arms, _events, excused);

        // One drawn frame after its packet's latches, if any: the oldest entries, the interpolation, the record.
        void Frame(double time, int index, bool paused, int length)
        {
            bool listed = _listed;

            if (_oldest is { } oldest)
            {
                foreach (Watcher watcher in _watchers.Where(watcher => watcher.Entries.Count > 0))
                {
                    if (!oldest.TryGetValue(watcher.Name, out double?[]? read))
                    {
                        oldest[watcher.Name] = read = new double?[length];
                    }

                    read[index] = watcher.Entries[^1].Ct;
                }
            }

            if (_listed)
            {
                Interpolate(time, paused);
            }

            if (paused)
            {
                Count(Paused);
            }

            if (_offSincePause && !paused)
            {
                Count(OffSincePause);
            }

            double curtime = time - _track.Clock.LagAt(time);
            _trace?.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{time}: listed {listed} paused {paused} curtime {curtime} target {FrameTarget(time)} | ") +
                string.Join(
                    " | ",
                    _watchers.Select(watcher =>
                        $"{watcher.Name} {(watcher.Armed ? "armed" : "-")} " +
                        $"[{string.Join(" ", watcher.Entries.Select(entry => entry.Ct))}] " +
                        $"{Describe(watcher.Drawn)}")));

            foreach (Watcher watcher in _watchers.Where(watcher => Compared.Contains(watcher.Name)))
            {
                drawn[watcher.Name][index] = watcher.Drawn is { } value ? [.. value] : null;
                arms[watcher.Name][index] = watcher.Armed;
                arms[QuietKey(watcher.Name)][index] = watcher.QuietLatch;
                arms[ExtrapolatedKey(watcher.Name)][index] = watcher.Extrapolated;
                arms[BelowKey(watcher.Name)][index] = watcher.Below;
                arms[LayerReArmKey(watcher.Name)][index] = watcher.LayerReArm;
                excused[ExtrapolatedKey(watcher.Name)][index] = watcher.Extrapolated ? watcher.Head : null;
                excused[LayerReArmKey(watcher.Name)][index] = watcher.LayerReArm ? watcher.SettledOn : null;
            }

            arms[OffSincePause][index] = _offSincePause;
            arms[Refused][index] = _refused;
            arms[Paused][index] = paused;
        }
    }

    /// <summary>A value as the trace prints it.</summary>
    public static string Describe(float[]? value) =>
        value is null
            ? "none"
            : string.Join(",", value.Select(component => component.ToString("R", CultureInfo.InvariantCulture)));

    /// <summary>
    /// Overlay element 0's watcher: added, armed, when a life begins and dropped when it ends (`ResizeAnimation
    /// LayerCallback`, `c_baseanimatingoverlay.cpp:67-111`), before the packet's latches.
    /// </summary>
    private void Overlay(int frame)
    {
        InterpolatedHistory? life = _track.LayerHistoryAt(0, frame);

        if (ReferenceEquals(life, _layer?.History))
        {
            return;
        }

        if (_layer is not null)
        {
            _watchers.Remove(_layer);
        }

        _layer = life is null
            ? null
            : new Watcher("layer", life, ScenePropTrack.WholeVariable, []) { Appends = Log(life), Armed = true };

        if (_layer is not null)
        {
            _layer.Next = _layer.Appends.Count(logged => logged.Received < frame);
            _watchers.Add(_layer);
        }
    }

    /// <summary>One history's appends, oldest first, with whether each is a `Reset` seed.</summary>
    private static List<(int Received, Entry Entry, bool Reset)> Log(InterpolatedHistory history)
    {
        List<(int, Entry, bool)> log = [];

        int index = 0;

        while (index < history.Count)
        {
            // A `Reset` seeds three entries of one changetime and arrival, a new run (`interpolatedvar.h:740-751`).
            bool reset = history.GenerationStartAt(index) == index && index + 2 < history.Count &&
                history.GenerationStartAt(index + 2) == index &&
                history.ArrivalAt(index + 2).Received == history.ArrivalAt(index).Received &&
                SameTime(history.ChangeTimeAt(index + 2), history.ChangeTimeAt(index));
            int seeds = reset ? 3 : 1;

            for (int seed = 0; seed < seeds; seed++)
            {
                log.Add((history.ArrivalAt(index + seed).Received, Of(history, index + seed), reset));
            }

            index += seeds;
        }

        return log;
    }

    private static Entry Of(InterpolatedHistory history, int index) =>
        new(history.ChangeTimeAt(index), history.ValuesAt(index).ToArray());

    private void Latch(Watcher watcher, int frame)
    {
        while (watcher.Next < watcher.Appends.Count && watcher.Appends[watcher.Next].Received == frame)
        {
            (_, Entry entry, bool reset) = watcher.Appends[watcher.Next];

            if (reset)
            {
                // `ClearHistory`, then three `AddToHead( curtime, m_pValue, false )`: no flush, no prune, no arm. The
                // value they copy is the one drawn until something interpolates (a model's resize zeroes it).
                watcher.Entries.Clear();

                for (int seed = 0; seed < 3; seed++)
                {
                    watcher.Entries.Insert(0, watcher.Appends[watcher.Next + seed].Entry);
                }

                watcher.Networked = Value(watcher, watcher.Entries[0]);
                watcher.Write(watcher.Networked, extrapolated: false);
                watcher.Next += 3;
                continue;
            }

            // A latch on a paused frame (round 16, item 6, GLM): its write below is the member the update unpacked after
            // `PreDataUpdate` restored the last networked value (`c_baseentity.cpp:2164-2167`), which `NoteChanged` then
            // copies, so the pause does not stop it; only `Interpolate`'s write is the pause's to stop.
            if (_track.Clock.LastUnpausedAtOrBefore(frame) != frame)
            {
                Count(LatchInAPause);
            }

            // `NoteChanged`: the memcmp against the head before the append (`interpolatedvar.h:636-640`).
            bool changed = watcher.Entries.Count == 0 || !Same(watcher.Entries[0], entry, watcher.Variable);

            // `AddToHead( changetime, m_pValue, true )`: newest first, while the head is at or after it (`:709-714`).
            int flushed = 0;

            while (watcher.Entries.Count > 0 && watcher.Entries[0].Ct + Epsilon > entry.Ct)
            {
                watcher.Entries.RemoveAt(0);
                flushed++;
            }

            if (flushed >= 3)
            {
                Count("deep flush");
            }

            watcher.Entries.Insert(0, entry);

            // Pruned at the packet's `curtime`, its `net_Tick` (`0x1801fb8c0`), under the amount this frame's
            // `FRAME_START` set.
            RemoveEntriesPreviousTo(watcher, Stamp(frame) - Delay(frame) - _extra);
            watcher.Armed |= changed;
            watcher.LayerReArm &= !changed;
            watcher.QuietLatch = !watcher.Armed;
            watcher.Networked = Value(watcher, entry);
            watcher.Write(watcher.Networked, extrapolated: false);
            watcher.LastNetworked = Stamp(frame);
            watcher.Next++;

            // `if ( ShouldInterpolate() ) AddToInterpolationList();` (`c_baseentity.cpp:2832-2835`), the answer the
            // timeline's (`ScenePropTrack.ListedAt`); a refused latch arms without listing.
            _refused = !_track.ListedAt(frame);

            if (!_refused)
            {
                _listed = true;
                _offSincePause = false;
            }
        }
    }

    /// <summary>The `net_Tick` of the packet a latch at a frame came in.</summary>
    private int Stamp(int frame) =>
        _packets.TryGetValue(frame, out int stamp)
            ? stamp
            : throw new InvalidOperationException($"a latch at {frame} with no packet");

    private void Interpolate(double frame, bool paused)
    {
        if (paused)
        {
            // `!IsInterpolationEnabled()`: `MoveToLastReceivedPosition`, `INTERPOLATE_STOP`, off the list.
            foreach (Watcher watcher in _watchers.Where(watcher => watcher.History == _track.Simulation))
            {
                if (watcher.Networked is { } networked)
                {
                    watcher.Write(networked, extrapolated: false);
                }
            }

            _listed = false;
            _offSincePause = true;
            return;
        }

        double curtime = frame - _track.Clock.LagAt(frame);

        if (curtime < _lastInterpolationTime)
        {
            if (_watchers.Any(watcher => !watcher.Armed))
            {
                Count("re-arm");
            }

            foreach (Watcher watcher in _watchers)
            {
                // The timeline does not list an entity for its overlay (B924): a back-step after a frame the layers
                // alone kept on the list re-arms what it cannot see re-armed.
                if (!watcher.Armed && _lastListedByLayer)
                {
                    watcher.LayerReArm = true;
                    watcher.SettledOn = watcher.Drawn;
                }

                watcher.Armed = true;
                watcher.QuietLatch = false;
            }
        }

        _lastInterpolationTime = curtime;
        bool noMoreChanges = true;
        bool layerAlone = true;
        double target = FrameTarget(frame);

        foreach (Watcher watcher in _watchers.Where(watcher => watcher.Armed))
        {
            // `if (!GetInterpolationInfo( … )) return noMoreChanges;` with it still 0 (`interpolatedvar.h:971-974`).
            if (watcher.Entries.Count == 0)
            {
                noMoreChanges = false;
                layerAlone &= watcher == _layer;
                continue;
            }

            bool below = target < watcher.Entries[^1].Ct;
            (float[] value, bool settled, bool extrapolated) = Info(watcher, target, frame);
            watcher.Write(value, extrapolated);
            watcher.Below = below;
            RemoveEntriesPreviousTo(watcher, target - _extra);

            if (settled)
            {
                watcher.Armed = false;
                watcher.QuietLatch = false;
                watcher.LayerReArm = false;
            }
            else
            {
                noMoreChanges = false;
                layerAlone &= watcher == _layer;
            }
        }

        _lastListedByLayer = !noMoreChanges && layerAlone;

        if (noMoreChanges)
        {
            _listed = false;
        }
        else if (layerAlone)
        {
            Count("listed by a layer");
        }
    }

    /// <summary>
    /// `GetInterpolationInfo` (`interpolatedvar.h:798-888`) and `Interpolate`'s write (`:976-1050`): the value,
    /// `bNoMoreChanges`, and whether the value is an extrapolation.
    /// </summary>
    private (float[] Value, bool NoMoreChanges, bool Extrapolated) Info(Watcher watcher, double target, double frame)
    {
        List<Entry> history = watcher.Entries;
        int newer = -1;
        int older = -1;

        for (int index = 0; index < history.Count; index++)
        {
            older = index;
            double olderTime = history[index].Ct;

            if (SameTime(olderTime, 0d))
            {
                break;
            }

            if (target < olderTime)
            {
                newer = index;
                continue;
            }

            if (newer < 0)
            {
                // Past every entry: `newer == older`, which extrapolates where it may (`:1003-1026`).
                watcher.Head = Value(watcher, history[index]);

                return Extrapolate(watcher, index, target, frame) is { } extrapolated
                    ? (extrapolated, true, true)
                    : (Value(watcher, history[index]), true, false);
            }

            Entry newest = history[newer];
            Entry start = history[index];
            double span = newest.Ct - olderTime;

            // `frac` stays 0 across an empty span, and `_Interpolate` lerps by it (`:842-847`, `:1310-1341`).
            if (span <= Epsilon)
            {
                return (Lerp(watcher, 0f, start, newest), false, false);
            }

            float fraction = (float)Math.Min((target - olderTime) / span, 2d);
            Entry? oldest = index + 1 < history.Count ? history[index + 1] : null;
            bool hermite = oldest is { } third && olderTime - third.Ct > Epsilon;
            bool settled = newer == 0 && Same(newest, start, watcher.Variable) &&
                (!hermite || Same(newest, oldest!, watcher.Variable));

            if (!hermite)
            {
                return (Lerp(watcher, fraction, start, newest), settled, false);
            }

            Count("hermite");
            return (Hermite(watcher, fraction, oldest!, start, newest), settled, false);
        }

        // "Didn't find any, return last entry???" and the single-element case (`:877-886`): no `bNoMoreChanges`,
        // and `newer == older` with nothing older to extrapolate from.
        return (Value(watcher, history[newer >= 0 ? newer : older]), false, false);
    }

    /// <summary>
    /// `_Extrapolate` (`interpolatedvar.h:1344-1368`) where `Interpolate` calls it (`:1003-1026`), or null where it
    /// does not or where it writes the head's value.
    /// </summary>
    private float[]? Extrapolate(Watcher watcher, int head, double target, double frame)
    {
        List<Entry> history = watcher.Entries;

        if (head + 1 >= history.Count || SameTime(history[head + 1].Ct, 0d) || Delay(frame) <= 0 ||
            _lastStamp is not { } stamp || watcher.LastNetworked is not { } networked || stamp > networked)
        {
            return null;
        }

        Entry before = history[head + 1];
        Entry newest = history[head];

        if (Math.Abs(before.Ct - newest.Ct) < _extrapolateSpan || target <= newest.Ct)
        {
            return null;
        }

        double amount = Math.Min(target - newest.Ct, _extrapolateLimit);
        float divisor = (float)(1d / (newest.Ct - before.Ct));

        Count("extrapolated");
        return Lerp(watcher, 1f + ((float)amount * divisor), before, newest);
    }

    /// <summary>`Lerp( t, A, B )`: <c>A + (B − A) · t</c> (`mathlib.h:629-635`), per compared component.</summary>
    private static float[] Lerp(Watcher watcher, float fraction, Entry from, Entry to) =>
        [.. watcher.Components.Select(component => At(from, component) +
            ((At(to, component) - At(from, component)) * fraction))];

    /// <summary>
    /// `_Interpolate_Hermite` (`interpolatedvar.h:1420-1458`): `TimeFixup2_Hermite` respaces the third sample to the
    /// pair's span (`:1371-1406`), then `Lerp_Hermite` (`lerp_functions.h:41-57`), per compared component.
    /// </summary>
    private static float[] Hermite(Watcher watcher, float fraction, Entry oldest, Entry older, Entry newer)
    {
        double span = newer.Ct - older.Ct;
        double previousSpan = older.Ct - oldest.Ct;
        bool respaced = Math.Abs(span - previousSpan) > Epsilon && previousSpan > Epsilon;
        float renormal = (float)(span / previousSpan);
        float tSqr = fraction * fraction;
        float tCube = fraction * tSqr;

        return [.. watcher.Components.Select(component =>
        {
            float p0 = At(oldest, component);
            float p1 = At(older, component);
            float p2 = At(newer, component);

            // `fixup = Lerp( 1-frac, prev, start )`.
            if (respaced)
            {
                p0 += (p1 - p0) * (1f - renormal);
            }

            float d1 = p1 - p0;
            float d2 = p2 - p1;
            float output = p1 * ((2f * tCube) - (3f * tSqr) + 1f);
            output += p2 * ((-2f * tCube) + (3f * tSqr));
            output += d1 * (tCube - (2f * tSqr) + fraction);
            output += d2 * (tCube - tSqr);

            return output;
        })];
    }

    /// <summary>An entry's value as the watcher holds it, each compared component.</summary>
    private static float[] Value(Watcher watcher, Entry entry) =>
        [.. watcher.Components.Select(component => At(entry, component))];

    /// <summary>A component of an entry, +0 past a stored entry's end (B870).</summary>
    private static float At(Entry entry, int component) =>
        component < entry.Values.Length ? entry.Values[component] : 0f;

    /// <summary>
    /// `RemoveEntriesPreviousTo` (`interpolatedvar.h:782-795`): the first entry below the time and two more.
    /// </summary>
    private static void RemoveEntriesPreviousTo(Watcher watcher, double time)
    {
        for (int index = 0; index < watcher.Entries.Count; index++)
        {
            if (watcher.Entries[index].Ct < time)
            {
                int keep = Math.Min(index + 3, watcher.Entries.Count);
                watcher.Entries.RemoveRange(keep, watcher.Entries.Count - keep);
                return;
            }
        }
    }

    /// <summary>The amount a frame's `FRAME_START` set, in ticks.</summary>
    /// <remarks>
    /// A frame between ticks started after the packets of its whole tick were read, so it knows the schedule through
    /// that tick; a frame at a whole tick, through the tick before.
    /// </remarks>
    private int Delay(double frame) =>
        _track.Interpolation.AsOf((int)Math.Ceiling(frame) - 1).TicksAt(frame);

    private double FrameTarget(double frame) => frame - Delay(frame) - _track.Clock.LagAt(frame);

    private static bool Same(Entry left, Entry right, ScenePropTrack.HistoryVariable variable) =>
        Slice(left, variable).SequenceEqual(Slice(right, variable));

    /// <remarks>
    /// A whole-entry variable without its trailing +0 slots: a stored entry may stop short of the width and reads +0
    /// past its end (B870), so two widths of one value compare alike.
    /// </remarks>
    private static int[] Slice(Entry entry, ScenePropTrack.HistoryVariable variable)
    {
        int count = variable.Count < 0 ? entry.Values.Length - variable.First : variable.Count;
        int[] bits = [.. entry.Values.Skip(variable.First).Take(count).Select(BitConverter.SingleToInt32Bits)];
        int kept = bits.Length;

        while (variable.Count < 0 && kept > 0 && bits[kept - 1] == 0)
        {
            kept--;
        }

        return bits[..kept];
    }

    /// <summary>Two times the engine compares exactly, as the same bits.</summary>
    private static bool SameTime(double left, double right) =>
        BitConverter.DoubleToInt64Bits(left) == BitConverter.DoubleToInt64Bits(right);

    /// <summary>An entry as the engine holds it: its changetime and its values.</summary>
    private sealed record Entry(double Ct, float[] Values);

    /// <summary>One watcher: its list, newest first, its arm, and what it last wrote.</summary>
    private sealed class Watcher(
        string name, InterpolatedHistory history, ScenePropTrack.HistoryVariable variable, int[] components)
    {
        public string Name { get; } = name;

        public InterpolatedHistory History { get; } = history;

        public ScenePropTrack.HistoryVariable Variable { get; } = variable;

        /// <summary>The history columns the value is computed for: the compared ones, none for a listing watcher.</summary>
        public int[] Components { get; } = components;

        public List<(int Received, Entry Entry, bool Reset)> Appends { get; set; } = [];

        public int Next { get; set; }

        public List<Entry> Entries { get; } = [];

        public bool Armed { get; set; }

        /// <summary>Settled, and a latch that changed nothing has come since (B864's case).</summary>
        public bool QuietLatch { get; set; }

        /// <summary>Re-armed by a back-step after a frame the overlay alone listed, unsettled since (B924).</summary>
        public bool LayerReArm { get; set; }

        /// <summary>What it had drawn when a back-step after a layer's listing re-armed it (B924's excuse).</summary>
        public float[]? SettledOn { get; set; }

        /// <summary>The head's value on the last frame that found the target past every entry (B866's excuse).</summary>
        public float[]? Head { get; set; }

        /// <summary>The `net_Tick` of its last latch: `m_LastNetworkedTime` (`interpolatedvar.h:620-624`).</summary>
        public int? LastNetworked { get; set; }

        /// <summary>
        /// `m_LastNetworkedValue`: the last latch's value, or a `Reset`'s (`interpolatedvar.h:750`), which a paused
        /// frame's `MoveToLastReceivedPosition` and every update's `PreDataUpdate` restore.
        /// </summary>
        public float[]? Networked { get; set; }

        /// <summary>Whether the last interpolation aimed below every entry it held (`interpolatedvar.h:877-882`).</summary>
        public bool Below { get; set; }

        public float[]? Drawn { get; private set; }

        /// <summary>Whether <see cref="Drawn"/> was written by an extrapolation (B866).</summary>
        public bool Extrapolated { get; private set; }

        /// <summary>Its state now, and how to put it back.</summary>
        public Action Keep()
        {
            List<Entry> entries = [.. Entries];
            (bool armed, bool quiet, bool layer, float[]? settledOn, float[]? head, bool below, float[]? drawn,
                bool extrapolated) = (Armed, QuietLatch, LayerReArm, SettledOn, Head, Below, Drawn, Extrapolated);

            return () =>
            {
                Entries.Clear();
                Entries.AddRange(entries);
                (Armed, QuietLatch, LayerReArm, SettledOn, Head, Below, Drawn, Extrapolated) =
                    (armed, quiet, layer, settledOn, head, below, drawn, extrapolated);
            };
        }

        public void Write(float[] value, bool extrapolated)
        {
            Drawn = value;
            Extrapolated = extrapolated;
            Below = false;
        }
    }
}
