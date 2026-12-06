using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// Every track by entity slot and every movement child by parent: what `C_BaseEntity::ShouldInterpolate`'s move-child
/// clause walks (<c>c_baseentity.cpp:3029-3053</c>), over whichever tracks exist.
/// </summary>
/// <remarks>
/// **Its own object so a checkpoint's trim can ask the real predicate** (B876 review 4, item 3): `Builder.Trim` runs
/// before a <see cref="DemoTimeline"/> exists, and a trim carries listings `ShouldInterpolate` decides. It builds one over
/// the tracks built so far, which hold every tick the trim can ask about; the timeline builds its own over the finished set.
/// </remarks>
internal sealed class TrackSlots
{
    private readonly List<ScenePropTrack> _tracks;

    private readonly Lazy<Dictionary<int, List<int>>> _moveChildren;

    /// <summary>Indexes the tracks, props before players: the order <see cref="TrackFor"/> searches.</summary>
    /// <param name="tracks">Every track, props first.</param>
    public TrackSlots(IEnumerable<ScenePropTrack> tracks)
    {
        _tracks = [.. tracks];

        // **Every occupant of each slot, built here and never lazily** (B548): `TrackFor(entity, tick)` and the move-child
        // walk ask it per child per sample, and a cache written on first read is a write a concurrent reader can race.
        foreach (ScenePropTrack track in _tracks)
        {
            if (!BySlot.TryGetValue(track.EntityIndex, out List<ScenePropTrack>? occupants))
            {
                BySlot[track.EntityIndex] = occupants = [];
            }

            occupants.Add(track);
        }

        // Lazily, because it reads every track's facts and only the move-child clause needs it; `Lazy` publishes it once
        // for concurrent samplers, where the timeline's `??=` field could build it twice.
        _moveChildren = new Lazy<Dictionary<int, List<int>>>(MoveChildren);
    }

    /// <summary>
    /// `engine->IsHLTV()` (B891 round 10): each frame after a packet, `C_HLTVCamera::CalcView` runs
    /// `FixupMovmentParents` (<c>hltvcamera.cpp:494-517</c>, from `OnRenderStart`, <c>view.cpp:503</c>,
    /// <c>:660-662</c>, <c>cdll_client_int.cpp:2184</c>, before the latch at <c>:2189</c>), which relinks every entity
    /// to its network move parent (<c>c_baseentity.cpp:2373-2379</c>), dormant or not. Set before any question is
    /// asked.
    /// </summary>
    public bool SourceTv { get; set; }

    /// <summary>Every track that has ever occupied each slot, in the order they were recorded.</summary>
    public Dictionary<int, List<ScenePropTrack>> BySlot { get; } = [];

    /// <summary>Movement children by parent, which is <c>FirstMoveChild</c>/<c>NextMovePeer</c>.</summary>
    public Dictionary<int, List<int>> Children => _moveChildren.Value;

    /// <summary>The occupant of a slot alive at a tick, or null.</summary>
    /// <param name="entityIndex">The slot.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>The first occupant <see cref="ScenePropTrack.Alive"/> then.</returns>
    public ScenePropTrack? TrackFor(int entityIndex, double tick)
    {
        if (BySlot.TryGetValue(entityIndex, out List<ScenePropTrack>? occupants))
        {
            foreach (ScenePropTrack track in occupants)
            {
                if (track.Alive(tick))
                {
                    return track;
                }
            }
        }

        return null;
    }

    /// <summary>The first tick after this one at which any occupant of a slot is born, or infinity (B548).</summary>
    /// <param name="entityIndex">The slot.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>That tick.</returns>
    public double NextBirthInSlot(int entityIndex, double tick)
    {
        double next = double.PositiveInfinity;

        if (BySlot.TryGetValue(entityIndex, out List<ScenePropTrack>? occupants))
        {
            foreach (ScenePropTrack occupant in occupants)
            {
                if (occupant.FirstTick > tick && occupant.FirstTick < next)
                {
                    next = occupant.FirstTick;
                }
            }
        }

        return next;
    }

    /// <summary>The last tick at or before a tick any occupant below a slot in the move hierarchy changed state at.</summary>
    /// <param name="entityIndex">The parent slot.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>That tick, or <see cref="int.MinValue"/>.</returns>
    public int DescendantsStateSetAt(int entityIndex, int tick)
    {
        int since = int.MinValue;

        foreach (ScenePropTrack occupant in Descendants(entityIndex))
        {
            since = Math.Max(since, occupant.OwnStateSetAt(tick));
        }

        // A relink is a state change no keyframe records (B891 round 11, Sonnet, Fable).
        if (RelinkAfterTheLastLeave(entityIndex, tick) is { } relink && relink <= tick)
        {
            since = Math.Max(since, relink);
        }

        return since;
    }

    /// <summary>
    /// On a point-of-view recording, the first packet after the newest leave by a tick of a slot or anything below it,
    /// which relinks every child still in the PVS that leave unlinked (`DemoTimeline.Linked`,
    /// <c>c_baseentity.cpp:2473-2486</c>, <c>:2662-2668</c>); null for none.
    /// </summary>
    /// <remarks>
    /// One leave for the whole hierarchy, not each chain's own: an older leave's packet is at or before the newest
    /// leave, whose own keyframe is a change already, or it is the same packet, so the answers stay bounds.
    /// </remarks>
    private int? RelinkAfterTheLastLeave(int entityIndex, int tick)
    {
        if (SourceTv)
        {
            return null;
        }

        int? left = null;
        LocalVisionHistory? grid = null;

        IEnumerable<ScenePropTrack>[] hierarchy =
            [BySlot.GetValueOrDefault(entityIndex) ?? [], Descendants(entityIndex)];

        foreach (IEnumerable<ScenePropTrack> tracks in hierarchy)
        {
            foreach (ScenePropTrack occupant in tracks)
            {
                if (occupant.LastLeaveAtOrBefore(tick) is { } leave && !(left >= leave))
                {
                    left = leave;
                    grid = occupant.Grid;
                }
            }
        }

        return left is { } newest ? LocalVisionHistory.NextReadAfter(grid, newest) : null;
    }

    /// <summary>The first tick after a tick any occupant below a slot in the move hierarchy changes state at.</summary>
    /// <param name="entityIndex">The parent slot.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>That tick, or null.</returns>
    public int? DescendantsStateChangesAfter(int entityIndex, int tick)
    {
        int? next = null;

        foreach (ScenePropTrack occupant in Descendants(entityIndex))
        {
            if (occupant.OwnStateChangesAfter(tick) is { } change && (next is not { } so || change < so))
            {
                next = change;
            }
        }

        if (RelinkAfterTheLastLeave(entityIndex, tick) is { } relink && relink > tick
            && (next is not { } then || relink < then))
        {
            next = relink;
        }

        return next;
    }

    /// <summary>Every occupant of every slot that ever hung below a slot, each slot once (a demo may state a cycle).</summary>
    private IEnumerable<ScenePropTrack> Descendants(int entityIndex)
    {
        HashSet<int> walked = [entityIndex];
        Queue<int> pending = new([entityIndex]);

        while (pending.TryDequeue(out int parent))
        {
            if (!Children.TryGetValue(parent, out List<int>? hanging))
            {
                continue;
            }

            foreach (int child in hanging)
            {
                if (!walked.Add(child))
                {
                    continue;
                }

                pending.Enqueue(child);

                foreach (ScenePropTrack occupant in BySlot.GetValueOrDefault(child) ?? [])
                {
                    yield return occupant;
                }
            }
        }
    }

    /// <summary>Movement children by parent.</summary>
    /// <returns>Every entity that hangs off another, indexed by what it hangs off.</returns>
    /// <remarks>
    /// **Built once and not maintained, because sampling happens after decoding.** `AttachedTo` is kept current per delta
    /// while the timeline is being built (`m_hMoveParent` follows the engine's `HierarchySetParent`). A checkpoint's trim
    /// builds its own over the tracks so far, which hold every parent any tick up to the cut had.
    ///
    /// **Keyed by entity rather than by track, which is the reuse hazard**
    /// (`docs/memory/an-entity-index-does-not-name-a-track.md`). A slot reused by a second prop parented elsewhere
    /// contributes both parents, so the walk considers a child that is no longer there — which errs toward interpolating
    /// a mover, and that direction is never a visible defect. The engine's own list holds ENTITIES.
    /// </remarks>
    private Dictionary<int, List<int>> MoveChildren()
    {
        Dictionary<int, List<int>> children = [];

        // **Every parent the child EVER had, not its last** (B548): the walk keeps only the child whose parent at the
        // asked tick is the one it came from, so a wearable that changed hands is visited under each. **Players too**:
        // `FirstMoveChild` is a property of every `C_BaseEntity` (B548).
        foreach (ScenePropTrack track in _tracks)
        {
            foreach ((int _, ScenePropFacts facts) in track.FactsHistory)
            {
                // Stryker disable once : a mutant that empties the guard body leaves 'parent'
                // unassigned (CS0165), and Safe Mode then drops every mutation in this method — B410.
                if (facts.AttachedTo is not { } parent || parent == track.EntityIndex)
                {
                    continue;
                }

                if (!children.TryGetValue(parent, out List<int>? hanging))
                {
                    children[parent] = hanging = [];
                }

                if (!hanging.Contains(track.EntityIndex))
                {
                    hanging.Add(track.EntityIndex);
                }
            }
        }

        return children;
    }
}
