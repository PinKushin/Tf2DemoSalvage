using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The engine's model lookup over a level's assets (D283 group D, finding 118, "the loader port"): a precache entry loads in
/// the frame that asks for it or reads it, and a <c>DynamicModels</c> entry through a queue, a frame or more late, unloaded
/// again once nothing has referenced it for <c>mod_dynamicunloadtime</c>.
/// </summary>
/// <param name="assets">The level's assets, which hold every model loaded and read the ones that are not.</param>
/// <param name="clock">Milliseconds, as <c>Plat_MSTime</c> counts them: wall time, so a paused demo's still passes.</param>
/// <remarks>
/// One per model set, as each pass is its own client: the frame's and a seek's pass keep their own queues over one level's
/// assets, whose loads are serialised (<see cref="MapAssets.LoadModel"/>).
///
/// - **A precache entry**: `CClientState::GetModel` (engine.dll x64 <c>0x1800a2da0</c>) loads an empty slot synchronously
///   through <c>GetModelForName</c>, in the call that asks, which is how an entry without <c>RES_PRELOAD</c> loads.
/// - **A mid-match arrival with <c>RES_PRELOAD</c>**: <c>SetModel</c> (<c>0x1800a3d10</c>) loads it inside the message read,
///   so in the frame that reads it (<see cref="Arrive"/>, D286's hitch).
/// - **A dynamic model**: each entity holds one reference on its model (`m_AutoRefModelIndex`, `c_baseanimating.cpp:1040-
///   1056`), released when its model changes or it is deleted (`Clear`, `:5892`); a dormant one keeps it. `AddRef`
///   (<c>0x1800fb080</c>) queues a record neither queued nor loaded and starts the load at once when none is in flight.
///   `UpdateDynamicModels` (<c>0x1800ff260</c>) runs the load step (<c>0x180105910</c>), which finishes the load in flight
///   and, in the same call, starts the next; then the unload pass. Until its load finishes the entity draws nothing
///   (<c>ShouldDraw</c>, <c>c_baseentity.cpp:3158</c>).
/// - **The unload pass**: a record with no reference and no load in flight goes once <c>mod_dynamicunloadtime</c> (default
///   150 s, clamped 1–600) has passed since its last release or load (`Release` <c>0x1800fb170</c> stamps the time), or at
///   once when it never loaded, leaving the queue too.
///
/// A model D287 held at level load has no record here: it is resident and never unloaded (<see cref="DemoModels.LookAhead"/>).
/// </remarks>
public sealed class ModelLoader(MapAssets assets, Func<long>? clock = null)
{
    /// <summary><c>mod_dynamicunloadtime</c>'s default, seconds (string at engine.dll x64 <c>0x180391728</c>).</summary>
    public const float UnloadSeconds = 150f;

    /// <summary>A dynamic model the loader knows, the engine's 0x34-byte record.</summary>
    private sealed class Record
    {
        public int References;
        public long Stamp;
        public bool Queued;
        public bool Loaded;
    }

    private readonly Func<long> _clock = clock ?? (() => Environment.TickCount64);
    private readonly System.Threading.Lock _gate = new();
    private readonly Dictionary<string, Record> _records = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _queue = [];
    private readonly Dictionary<int, string> _referenced = [];
    private readonly HashSet<int> _seen = [];
    private readonly List<int> _gone = [];
    private readonly List<string> _finished = [];
    private readonly List<string> _unloaded = [];
    private string? _loading;

    /// <summary>A model's geometry as the engine's lookup answers it this frame; null for one not drawn yet or not a studio model.</summary>
    /// <param name="path">The model path, as the demo names it.</param>
    /// <returns>The frames, or null.</returns>
    /// <remarks>
    /// A brush entry (<c>*N</c>) and a sprite answer only what the level holds, as they have no file to read here. A dynamic
    /// model asked for with no entity referencing it (a panel's) takes a reference it keeps, as a panel's load callback does.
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
                return record.Loaded ? assets.Geometry(path) : null;
            }

            AddRef(path);
            return null;
        }
    }

    /// <summary>The frame's entity references, before it packs: one per entity on its model, a dormant one's kept.</summary>
    /// <param name="drawn">The entities the frame draws.</param>
    /// <param name="hidden">The entities it holds hidden.</param>
    /// <param name="undrawn">The entities it animates and does not draw.</param>
    /// <param name="dormant">Whether an entity absent from all three is dormant; null for none.</param>
    public void Reference(
        IReadOnlyList<SceneProp> drawn, IReadOnlyList<SceneProp> hidden, IReadOnlyList<SceneProp> undrawn, Func<int, bool>? dormant)
    {
        ArgumentNullException.ThrowIfNull(drawn);
        ArgumentNullException.ThrowIfNull(hidden);
        ArgumentNullException.ThrowIfNull(undrawn);

        lock (_gate)
        {
            _seen.Clear();
            Hold(drawn);
            Hold(hidden);
            Hold(undrawn);
            _gone.Clear();

            foreach ((int entity, string _) in _referenced)
            {
                if (!_seen.Contains(entity) && dormant?.Invoke(entity) != true)
                {
                    _gone.Add(entity);
                }
            }

            foreach (int entity in _gone)
            {
                Release(_referenced[entity]);
                _referenced.Remove(entity);
            }
        }
    }

    /// <summary>`UpdateDynamicModels`, once a frame before the frame's references and pack: the load step, then the unload pass.</summary>
    /// <returns>The models it finished, which the set packs again, and those it unloaded, which the set lets go.</returns>
    public (IReadOnlyList<string> Finished, IReadOnlyList<string> Unloaded) Step()
    {
        lock (_gate)
        {
            _finished.Clear();
            _unloaded.Clear();
            long now = _clock();

            if (_loading is { } path)
            {
                assets.LoadModel(path, assets.IsWorn(path));
                _queue.Remove(path);
                _loading = null;
                _finished.Add(path);

                if (_records.TryGetValue(path, out Record? done))
                {
                    done.Queued = false;
                    done.Loaded = true;
                    done.Stamp = now;
                }
            }

            StartNext();

            long unloadMs = (long)(Math.Clamp(UnloadSeconds, 1f, 600f) * 1000f);

            foreach ((string name, Record record) in _records)
            {
                if (record.References < 1 && !string.Equals(name, _loading, StringComparison.OrdinalIgnoreCase) &&
                    (now - record.Stamp >= unloadMs || !record.Loaded))
                {
                    _unloaded.Add(name);
                }
            }

            foreach (string name in _unloaded)
            {
                _queue.Remove(name);
                _records.Remove(name);
            }

            return (_finished, _unloaded);
        }
    }

    /// <summary>Loads each mid-match <c>modelprecache</c> arrival with <c>RES_PRELOAD</c>, as <c>SetModel</c> does in the read.</summary>
    /// <param name="arrivals">What the host read and still holds (<see cref="HudHeard.Precaches"/>); one already loaded costs a lookup.</param>
    public void Arrive(IReadOnlyList<PrecacheArrival> arrivals)
    {
        ArgumentNullException.ThrowIfNull(arrivals);

        foreach (PrecacheArrival arrival in arrivals)
        {
            if (arrival is { Signon: false, Preload: true, Table: ModelPrecache.TableName } &&
                ScenePropTrack.Classify(arrival.Name) == SceneModelKind.Studio)
            {
                assets.LoadModel(arrival.Name, assets.IsWorn(arrival.Name));
            }
        }
    }

    /// <summary>Each entity's reference on its model, the first list naming it deciding.</summary>
    private void Hold(IReadOnlyList<SceneProp> props)
    {
        foreach (SceneProp prop in props)
        {
            if (prop.FirstPerson || !_seen.Add(prop.EntityIndex))
            {
                continue;
            }

            bool had = _referenced.TryGetValue(prop.EntityIndex, out string? old);

            if (had && string.Equals(old, prop.ModelPath, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            // `CRefCountedModelIndex::Set` (ivmodelinfo.h:246-258): the new one referenced, then the old one released.
            if (IsTracked(prop.ModelPath))
            {
                AddRef(prop.ModelPath);
                _referenced[prop.EntityIndex] = prop.ModelPath;
            }
            else
            {
                _referenced.Remove(prop.EntityIndex);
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
        if (!_records.TryGetValue(path, out Record? record))
        {
            record = new Record();
            _records[path] = record;
        }

        record.References++;

        if (!record.Queued && !record.Loaded)
        {
            _queue.Add(path);
            record.Queued = true;

            if (_loading is null)
            {
                StartNext();
            }
        }
    }

    /// <summary>`Release` (<c>0x1800fb170</c>): one reference fewer, and the time stamped for the unload pass.</summary>
    private void Release(string path)
    {
        if (_records.TryGetValue(path, out Record? record) && record.References > 0)
        {
            record.References--;
            record.Stamp = _clock();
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
