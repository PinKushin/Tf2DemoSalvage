using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// The engine's model lookup over a level's assets (D283 group D, finding 118, "the loader port"): a precache entry loads in
/// the frame that asks for it or reads it, and a <c>DynamicModels</c> entry through a queue, a frame or more late.
/// </summary>
/// <param name="assets">The level's assets, which hold every model loaded and read the ones that are not.</param>
/// <remarks>
/// One per model set, as each pass is its own client: the frame's and a seek's pass keep their own queues over one level's
/// assets, whose loads are serialised (<see cref="MapAssets.LoadModel"/>).
///
/// - **A precache entry**: `CClientState::GetModel` (engine.dll x64 <c>0x1800a2da0</c>) loads an empty slot synchronously
///   through <c>GetModelForName</c>, in the call that asks, which is how an entry without <c>RES_PRELOAD</c> loads.
/// - **A mid-match arrival with <c>RES_PRELOAD</c>**: <c>SetModel</c> (<c>0x1800a3d10</c>) loads it inside the message read,
///   so in the frame that reads it (<see cref="Arrive"/>, D286's hitch).
/// - **A dynamic model**: `AddRefDynamicModel` (<c>0x1801ca720</c>) queues it and starts the load at once when none is in
///   flight; the per-frame `UpdateDynamicModels` (<c>0x1800ff260</c>) finds it finished on a later frame, one model at a time,
///   and the entity draws nothing until then (<c>ShouldDraw</c>, <c>c_baseentity.cpp:3158</c>). So at least two frames.
///
/// Above Valve in what it leaves out: no unload pass (`mod_dynamicunloadtime`), so a model once loaded stays.
/// </remarks>
public sealed class ModelLoader(MapAssets assets)
{
    private readonly System.Threading.Lock _gate = new();
    private readonly Queue<string> _queue = new();
    private readonly HashSet<string> _queued = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _finished = [];
    private string? _loading;

    /// <summary>A model's geometry as the engine's lookup answers it this frame; null for one not drawn yet or not a studio model.</summary>
    /// <param name="path">The model path, as the demo names it.</param>
    /// <returns>The frames, or null.</returns>
    /// <remarks>A brush entry (<c>*N</c>) and a sprite answer only what the level holds, as they have no file to read here.</remarks>
    public PropModels.ModelFrames? Geometry(string path)
    {
        ArgumentNullException.ThrowIfNull(path);

        if (assets.Geometry(path) is { } held)
        {
            return held;
        }

        if (ScenePropTrack.Classify(path) != SceneModelKind.Studio)
        {
            return null;
        }

        if (!assets.IsDynamic(path))
        {
            return assets.LoadModel(path, assets.IsWorn(path));
        }

        lock (_gate)
        {
            if (_queued.Add(path))
            {
                _queue.Enqueue(path);
                _loading ??= _queue.Dequeue();
            }
        }

        return null;
    }

    /// <summary>The dynamic loader's step, once a frame before the frame packs its models.</summary>
    /// <returns>The models it finished, which the set must pack again; empty for none.</returns>
    /// <remarks>
    /// Finishes the load in flight and starts the next. That the next one starts in the same step is *interpolated*: the read
    /// gives two frames per model as a floor, not whether the finishing step also starts the next (finding 118).
    /// </remarks>
    public IReadOnlyList<string> Step()
    {
        lock (_gate)
        {
            _finished.Clear();

            if (_loading is { } path)
            {
                assets.LoadModel(path, assets.IsWorn(path));
                _finished.Add(path);
                _loading = _queue.Count > 0 ? _queue.Dequeue() : null;
            }

            return _finished;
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
}
