using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The engine's model lookup over a level's assets (D283 group D, finding 118, "the loader port"): a precache entry loads in
/// the frame that asks for it or reads it, and a <c>DynamicModels</c> entry through a queue, a frame or more late, unloaded
/// again once nothing has referenced it for <c>mod_dynamicunloadtime</c>.
/// </summary>
/// <param name="assets">The level's assets, which hold every model loaded and read the ones that are not.</param>
/// <param name="clock">Milliseconds of wall time, as <c>Plat_MSTime</c> counts them, for a played frame's step.</param>
/// <remarks>
/// One per posing pipeline over one level's assets: the window's, and the background checkpoint pass's (D271) on its own
/// thread, whose late reads <see cref="MapAssets.LoadModel"/> serialises. **A stepper with checkpoints** (D270, B928): its
/// state is saved with the set's (<see cref="Save"/>, through <see cref="EntityModelSet.Save"/>), so a seek restores the
/// nearest checkpoint and steps on to its target as the playthrough did.
///
/// - **A precache entry**: `CClientState::GetModel` (engine.dll x64 <c>0x1800a2da0</c>) loads an empty slot synchronously
///   through <c>GetModelForName</c>, in the call that asks, which is how an entry without <c>RES_PRELOAD</c> loads.
/// - **A mid-match arrival with <c>RES_PRELOAD</c>**: <c>SetModel</c> (<c>0x1800a3d10</c>) loads it inside the message read,
///   so in the frame that reads it (<see cref="Arrive"/>, D286's hitch).
/// - **A dynamic model**: each entity holds one reference on its model (`m_AutoRefModelIndex`, `c_baseanimating.cpp:1040-
///   1056`), released when its model changes or it is deleted (`Clear`, `:5892`); a dormant or no-draw one keeps it.
///   `AddRef` (<c>0x1800fb080</c>) queues a record neither queued nor loaded and starts the load at once when none is in
///   flight. `UpdateDynamicModels` (<c>0x1800ff260</c>) runs the load step (<c>0x180105910</c>), which finishes the load in
///   flight and, in the same call, starts the next; then the unload pass. Until its load finishes the entity draws nothing
///   (<c>ShouldDraw</c>, <c>c_baseentity.cpp:3158</c>).
/// - **The unload pass**: a record with no reference and no load in flight goes once <c>mod_dynamicunloadtime</c> (default
///   150 s, clamped 1–600) has passed since its last release or load (`Release` <c>0x1800fb170</c> stamps the time), or at
///   once when it never loaded, leaving the queue too.
///
/// **Its clock is its own count of milliseconds**, advanced by each step: by wall time on a played frame (<see cref="Step"/>,
/// `Plat_MSTime`), and by demo time on a pass's or a pre-roll's frame (<see cref="StepAt"/>), the 1x playthrough's clock. A
/// checkpoint keeps the count, so a stamp and the time compared with it are always on one clock.
///
/// A model D287 held at level load has no record here: it is resident and never unloaded (<see cref="DemoModels.LookAhead"/>).
/// </remarks>
public sealed class ModelLoader(MapAssets assets, Func<long>? clock = null)
{
    /// <summary><c>mod_dynamicunloadtime</c>'s default, seconds (string at engine.dll x64 <c>0x180391728</c>).</summary>
    public const float UnloadSeconds = 150f;

    /// <summary>A dynamic model the loader knows, the engine's 0x34-byte record; immutable, so a checkpoint shares it.</summary>
    internal sealed record Record(int References, long Stamp, bool Queued, bool Loaded)
    {
        /// <summary>Loaded while the viewer was paused, which the frozen frame does not draw until it resumes (D279).</summary>
        public bool LoadedWhileFrozen { get; init; }
    }

    /// <summary>Who holds a reference: an entity's prop, the n-th of its own in the frame's lists, first person apart.</summary>
    internal readonly record struct Holder(int Entity, bool FirstPerson, int Ordinal);

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<string, Record> _records = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _queue = [];
    private readonly Dictionary<Holder, string> _referenced = [];

    /// <summary>The model each own holder's occupant named on the wire when it was last listed.</summary>
    private readonly Dictionary<Holder, string> _wireOf = [];
    private readonly HashSet<Holder> _seen = [];
    private readonly Dictionary<(int Entity, bool FirstPerson), int> _ordinals = [];
    private readonly List<Holder> _gone = [];
    private readonly List<string> _finished = [];
    private readonly List<string> _frozenFinished = [];
    private readonly List<string> _unloaded = [];
    private string? _loading;
    private long _now;
    private long? _wallAt;
    private double? _demoAt;
    private bool _frozen;
    private bool _stepped;
    private int _arrived;

    /// <summary>A model's geometry as the engine's lookup answers it this frame; null for one not drawn yet or not a studio model.</summary>
    /// <param name="path">The model path, as the demo names it.</param>
    /// <returns>The frames, or null.</returns>
    /// <remarks>
    /// A brush entry (<c>*N</c>) and a sprite answer only what the level holds, as they have no file to read here. A dynamic
    /// model asked for with no prop referencing it (a panel's, a corpse's) takes a reference it keeps, as a panel's load
    /// callback does; a prop's reference is taken before the frame packs (<see cref="Reference"/>).
    /// </remarks>
    public PropModels.ModelFrames? Geometry(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (ScenePropTrack.Classify(path) != SceneModelKind.Studio)
        {
            return assets.Geometry(path);
        }

        if (!IsTracked(path))
        {
            return assets.LoadModel(path, assets.IsWorn(path));
        }

        lock (_gate)
        {
            if (_records.TryGetValue(path, out Record? record))
            {
                return record.Loaded && !record.LoadedWhileFrozen ? assets.Geometry(path) : null;
            }

            AddRef(path);
            return null;
        }
    }

    /// <summary>The frame's references, before it packs: one per prop on its model, and an entity left out keeps its own while it holds that model.</summary>
    /// <param name="drawn">The entities the frame draws.</param>
    /// <param name="hidden">The entities it holds hidden.</param>
    /// <param name="undrawn">The entities it animates and does not draw.</param>
    /// <param name="occupant">
    /// The model each slot's occupant names on the wire, dormant or no-draw included, or null for an empty slot: an entity in
    /// none of the three keeps its reference while that is unchanged since it was last listed, as the engine releases only
    /// on a model change or a delete (`Clear`, <c>c_baseanimating.cpp:5892</c>). Null for a caller that knows of none.
    /// </param>
    /// <remarks>
    /// The wire's name, not the drawn one (review 3, Fable): a prop's path can be rewritten for drawing (a weapon's world
    /// model, a disguise), so the two need not match.
    /// </remarks>
    public void Reference(
        IReadOnlyList<SceneProp> drawn,
        IReadOnlyList<SceneProp> hidden,
        IReadOnlyList<SceneProp> undrawn,
        Func<int, string?>? occupant)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(undrawn);

        lock (_gate)
        {
            _seen.Clear();
            _ordinals.Clear();
            Hold(drawn);
            Hold(hidden);
            Hold(undrawn);
            _gone.Clear();

            foreach (Holder holder in _referenced.Keys)
            {
                // Only an entity's own model is the entity's: a second prop of it, or a first-person one, goes with its prop.
                bool own = holder is { FirstPerson: false, Ordinal: 0 };
                string? named = own ? occupant?.Invoke(holder.Entity) : null;

                if (_seen.Contains(holder))
                {
                    SetOrForget(_wireOf, holder, named);
                }
                else if (named is null || !_wireOf.TryGetValue(holder, out string? listed) ||
                    !string.Equals(named, listed, StringComparison.OrdinalIgnoreCase))
                {
                    _gone.Add(holder);
                }
            }

            foreach (Holder holder in _gone)
            {
                Release(_referenced[holder]);
                _referenced.Remove(holder);
                _wireOf.Remove(holder);
            }
        }

        static void SetOrForget(Dictionary<Holder, string> into, Holder holder, string? named)
        {
            if (named is null)
            {
                into.Remove(holder);
            }
            else
            {
                into[holder] = named;
            }
        }
    }

    /// <summary>`UpdateDynamicModels` on a played frame: the clock advanced by the wall time since the last played step.</summary>
    /// <param name="frozen">Whether the viewer is paused (D279, above Valve): a load finishing now is drawn once it resumes.</param>
    /// <returns>The models it finished, which the set packs, and those it unloaded, which the set lets go.</returns>
    public (IReadOnlyList<string> Finished, IReadOnlyList<string> Unloaded) Step(bool frozen = false)
    {
        lock (_gate)
        {
            long wall = _clock();
            _now += Math.Max(0L, wall - (_wallAt ?? wall));
            _wallAt = wall;
            _demoAt = null;
            _stepped = true;
            return StepNow(frozen);
        }
    }

    /// <summary>
    /// <see cref="StepAt"/>, unless a played frame's <see cref="Step"/> ran since the last call or restore: the frame's one
    /// step was taken. A restore forgets it (review 3, Fable), so a seek's first tick steps on the checkpoint's clock.
    /// </summary>
    /// <param name="demoSeconds">The frame's demo time.</param>
    /// <param name="frozen">Whether the frame is the viewer's paused one, as a paused seek's landing is (review 4, Fable F2, Gemini).</param>
    /// <returns>What <see cref="StepAt"/> answers, or null when the step was taken.</returns>
    public (IReadOnlyList<string> Finished, IReadOnlyList<string> Unloaded)? StepAtUnlessStepped(double demoSeconds, bool frozen = false)
    {
        lock (_gate)
        {
            if (_stepped)
            {
                _stepped = false;
                return null;
            }

            return StepAt(demoSeconds, frozen);
        }
    }

    /// <summary>`UpdateDynamicModels` on a pass's or a pre-roll's frame: the clock advanced by the demo time since the last such step.</summary>
    /// <param name="demoSeconds">The frame's demo time.</param>
    /// <param name="frozen">Whether the frame is the viewer's paused one (D279): a load finishing now is drawn once it resumes.</param>
    /// <returns>The models it finished and those it unloaded, as <see cref="Step"/>.</returns>
    public (IReadOnlyList<string> Finished, IReadOnlyList<string> Unloaded) StepAt(double demoSeconds, bool frozen = false)
    {
        lock (_gate)
        {
            _now += Math.Max(0L, (long)Math.Round((demoSeconds - (_demoAt ?? demoSeconds)) * 1000d));
            _demoAt = demoSeconds;
            _wallAt = null;
            return StepNow(frozen);
        }
    }

    private (IReadOnlyList<string> Finished, IReadOnlyList<string> Unloaded) StepNow(bool frozen)
    {
        _finished.Clear();
        _unloaded.Clear();

        // A resume shows what finished while paused (D279): the frozen frame held it back.
        if (!frozen && _frozen)
        {
            foreach (string shown in _frozenFinished)
            {
                if (_records.TryGetValue(shown, out Record? held))
                {
                    _records[shown] = held with { LoadedWhileFrozen = false };
                    _finished.Add(shown);
                }
            }

            _frozenFinished.Clear();
        }

        _frozen = frozen;

        if (_loading is { } path)
        {
            // Null only for assets with no late reader or no error model: the same answer at every ask, drawn as nothing.
            assets.LoadModel(path, assets.IsWorn(path));
            _queue.Remove(path);
            _loading = null;

            if (_records.TryGetValue(path, out Record? done))
            {
                _records[path] = done with { Queued = false, Loaded = true, Stamp = _now, LoadedWhileFrozen = frozen };
            }

            (frozen ? _frozenFinished : _finished).Add(path);
        }

        StartNext();

        long unloadMs = (long)(Math.Clamp(UnloadSeconds, 1f, 600f) * 1000f);

        foreach ((string name, Record record) in _records)
        {
            if (record.References < 1 && !string.Equals(name, _loading, StringComparison.OrdinalIgnoreCase) &&
                (_now - record.Stamp >= unloadMs || !record.Loaded))
            {
                _unloaded.Add(name);
            }
        }

        foreach (string name in _unloaded)
        {
            _queue.Remove(name);
            _records.Remove(name);
            _frozenFinished.Remove(name);
        }

        return (_finished, _unloaded);
    }

    /// <summary>
    /// Loads each <c>modelprecache</c> arrival with <c>RES_PRELOAD</c> read since the last call, through
    /// <paramref name="tick"/>, as <c>SetModel</c> does in the read.
    /// </summary>
    /// <param name="arrivals">Every arrival the recording read, in read order (<see cref="DemoTimeline.Precached"/>).</param>
    /// <param name="tick">The tick the frame has read through.</param>
    /// <remarks>
    /// From the whole record rather than what the host still holds, so a seek far past an arrival loads it, as playing there
    /// would have (D270). The signon's and the block's are the level load's (<see cref="PrecacheArrivals.AtLevelLoad"/>). A
    /// rewind reads nothing again: a precache model is never unloaded, so the playthrough to an earlier tick holds it too.
    /// </remarks>
    public void Arrive(IReadOnlyList<PrecacheArrival> arrivals, double tick)
    {
        ArgumentNullException.ThrowIfNull(arrivals);

        lock (_gate)
        {
            // A level load's entry is passed whatever its tick (review 3, Fable): the record is in read order with raw command
            // ticks, so a signon or block entry stamped past a later packet would otherwise hold back every arrival after it.
            while (_arrived < arrivals.Count && (arrivals[_arrived].Signon || arrivals[_arrived].Tick <= tick))
            {
                PrecacheArrival arrival = arrivals[_arrived++];

                if (arrival is { Signon: false, Preload: true, Table: ModelPrecache.TableName } &&
                    ScenePropTrack.Classify(arrival.Name) == SceneModelKind.Studio)
                {
                    assets.LoadModel(arrival.Name, assets.IsWorn(arrival.Name));
                }
            }
        }
    }

    /// <summary>The loader's state, copied for a checkpoint (D270).</summary>
    /// <returns>The copy, which <see cref="Restore"/> puts back.</returns>
    public SavedLoader Save()
    {
        lock (_gate)
        {
            // A load the frozen frame held back is the playthrough's loaded model (review 3, Fable, Gemini): the pause and its
            // reveal are not saved, so a restored record kept the flag would answer nothing for good.
            return new SavedLoader(
                _records.ToDictionary(
                    static pair => pair.Key,
                    static pair => pair.Value with { LoadedWhileFrozen = false },
                    StringComparer.OrdinalIgnoreCase),
                [.. _queue],
                new Dictionary<Holder, string>(_referenced),
                new Dictionary<Holder, string>(_wireOf),
                _loading,
                _now,
                _demoAt);
        }
    }

    /// <summary>The state a checkpoint kept put back, or everything forgotten for null: a pre-roll from the demo's first tick.</summary>
    /// <param name="saved">What <see cref="Save"/> copied, or null.</param>
    /// <returns>
    /// The models drawn before and not after, which the set lets go, and those drawn after and not before, which it packs:
    /// the set's packed models follow what the loader has loaded.
    /// </returns>
    public (IReadOnlyList<string> Lost, IReadOnlyList<string> Gained) Restore(SavedLoader? saved)
    {
        lock (_gate)
        {
            HashSet<string> before = Drawable(_records);
            RestoreUnderGate(saved);
            HashSet<string> after = Drawable(_records);

            return ([.. before.Where(path => !after.Contains(path))], [.. after.Where(path => !before.Contains(path))]);
        }

        static HashSet<string> Drawable(Dictionary<string, Record> records) =>
            new(records.Where(static pair => pair.Value is { Loaded: true, LoadedWhileFrozen: false }).Select(static pair => pair.Key), StringComparer.OrdinalIgnoreCase);
    }

    private void RestoreUnderGate(SavedLoader? saved)
    {
        _records.Clear();
        _queue.Clear();
        _referenced.Clear();
        _wireOf.Clear();
        _frozenFinished.Clear();
        _frozen = false;
        _stepped = false;
        _wallAt = null;
        _loading = saved?.Loading;
        _now = saved?.Now ?? 0L;
        _demoAt = saved?.DemoAt;

        if (saved is null)
        {
            return;
        }

        foreach ((string path, Record record) in saved.Records)
        {
            _records[path] = record;
        }

        _queue.AddRange(saved.Queue);

        foreach ((Holder holder, string path) in saved.Referenced)
        {
            _referenced[holder] = path;
        }

        foreach ((Holder holder, string path) in saved.WireOf)
        {
            _wireOf[holder] = path;
        }
    }

    /// <summary>Each prop's reference on its model, the first list naming a holder deciding.</summary>
    private void Hold(IReadOnlyList<SceneProp> props)
    {
        foreach (SceneProp prop in props)
        {
            (int, bool) of = (prop.EntityIndex, prop.FirstPerson);
            int ordinal = _ordinals.GetValueOrDefault(of);
            _ordinals[of] = ordinal + 1;
            Holder holder = new(prop.EntityIndex, prop.FirstPerson, ordinal);

            if (!_seen.Add(holder))
            {
                continue;
            }

            bool had = _referenced.TryGetValue(holder, out string? old);

            if (had && string.Equals(old, prop.ModelPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // `CRefCountedModelIndex::Set` (ivmodelinfo.h:246-258): the new one referenced, then the old one released.
            if (IsTracked(prop.ModelPath))
            {
                AddRef(prop.ModelPath);
                _referenced[holder] = prop.ModelPath;
            }
            else
            {
                _referenced.Remove(holder);
            }

            if (had)
            {
                Release(old!);
            }
        }
    }

    /// <summary>A dynamic model the loader keeps a record for: not one D287 held at level load.</summary>
    private bool IsTracked(string path) =>
        assets.IsDynamic(path) && !assets.HeldFromLevelLoad(path) && ScenePropTrack.Classify(path) == SceneModelKind.Studio;

    /// <summary>`AddRef` (<c>0x1800fb080</c>): counts the reference, queues a record neither queued nor loaded, starts a load.</summary>
    private void AddRef(string path)
    {
        Record record = _records.TryGetValue(path, out Record? known) ? known : new Record(0, _now, Queued: false, Loaded: false);
        record = record with { References = record.References + 1 };

        if (!record.Queued && !record.Loaded)
        {
            _queue.Add(path);
            record = record with { Queued = true };
        }

        _records[path] = record;
        StartNext();
    }

    /// <summary>`Release` (<c>0x1800fb170</c>): one reference fewer, and the time stamped for the unload pass.</summary>
    private void Release(string path)
    {
        if (_records.TryGetValue(path, out Record? record) && record.References > 0)
        {
            _records[path] = record with { References = record.References - 1, Stamp = _now };
        }
    }

    /// <summary>The load step's start: the queue's head goes in flight when none is.</summary>
    private void StartNext()
    {
        if (_loading is null && _queue.Count > 0)
        {
            _loading = _queue[0];
        }
    }
}

/// <summary>A <see cref="ModelLoader"/>'s state at one tick: its records, queue, references and clock (D270).</summary>
/// <remarks>The records are immutable and the collections the copy's own, so nothing here is shared with a live loader.</remarks>
public sealed class SavedLoader
{
    internal SavedLoader(
        IReadOnlyDictionary<string, ModelLoader.Record> records,
        IReadOnlyList<string> queue,
        IReadOnlyDictionary<ModelLoader.Holder, string> referenced,
        IReadOnlyDictionary<ModelLoader.Holder, string> wireOf,
        string? loading,
        long now,
        double? demoAt)
    {
        Records = records;
        Queue = queue;
        Referenced = referenced;
        WireOf = wireOf;
        Loading = loading;
        Now = now;
        DemoAt = demoAt;
    }

    internal IReadOnlyDictionary<string, ModelLoader.Record> Records { get; }

    internal IReadOnlyList<string> Queue { get; }

    internal IReadOnlyDictionary<ModelLoader.Holder, string> Referenced { get; }

    internal IReadOnlyDictionary<ModelLoader.Holder, string> WireOf { get; }

    internal string? Loading { get; }

    internal long Now { get; }

    internal double? DemoAt { get; }

    /// <summary>Every value held, in key order: two equal fingerprints are two equal loader states.</summary>
    /// <returns>One line.</returns>
    public string Fingerprint() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"loader now={Now} loading={Loading} queue={string.Join(',', Queue)} records=") +
        string.Join(' ', Records.OrderBy(static pair => pair.Key, StringComparer.OrdinalIgnoreCase).Select(static pair => pair.Key + "=" + pair.Value)) +
        " refs=" + string.Join(' ', Referenced.Select(static pair => pair.Key + "=" + pair.Value).Order(StringComparer.Ordinal)) +
        " wire=" + string.Join(' ', WireOf.Select(static pair => pair.Key + "=" + pair.Value).Order(StringComparer.Ordinal));
}
