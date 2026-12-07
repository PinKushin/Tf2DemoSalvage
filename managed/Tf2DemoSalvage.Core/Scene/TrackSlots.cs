using System;
using System.Collections.Concurrent;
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

    private readonly Lazy<Dictionary<int, List<int>>> _parents;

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
        _parents = new Lazy<Dictionary<int, List<int>>>(Parents);
    }

    /// <summary>
    /// `engine->IsHLTV()` (B891 round 10): each frame after a packet, `C_HLTVCamera::CalcView` runs
    /// `FixupMovmentParents` (<c>hltvcamera.cpp:494-517</c>, from `OnRenderStart`, <c>view.cpp:503</c>,
    /// <c>:660-662</c>, <c>cdll_client_int.cpp:2184</c>, before the latch at <c>:2189</c>), which relinks every entity
    /// to its network move parent (<c>c_baseentity.cpp:2373-2379</c>), dormant or not. Set before any question is
    /// asked.
    /// </summary>
    public bool SourceTv { get; set; }

    /// <summary>
    /// Whether an entity is the local player, the slot `engine->GetLocalPlayer()` names
    /// (<c>c_baseplayer.cpp:823-831</c>): the recorder, or on SourceTV its own client's slot. Read when asked, because
    /// the timeline learns the recorder after it builds its slots. <c>C_BasePlayer::ShouldInterpolate</c> answers true
    /// for him first (<c>c_baseplayer.cpp:1426-1437</c>), as a root and as a move child (B891 round 21). On SourceTV
    /// the slot holds SourceTV's own `CTFPlayer` (measured on f12: entity 1), listed every frame as the engine lists
    /// it.
    /// </summary>
    public Func<int, bool> IsLocalPlayer { get; init; } = static _ => false;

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

    /// <summary>
    /// The last tick at or before a tick any occupant above or below a slot with move children changed state at: the
    /// move-child clause walks the root's ancestors as well as its children (`DemoTimeline.AMoveChildInterpolates` reads
    /// each ancestor's parent and occupant at the tick; B891 round 26, Gemini, Sonnet, Fable). A slot nothing ever hung
    /// from answers <see cref="int.MinValue"/>: the clause reads nothing for it (round 27).
    /// </summary>
    /// <param name="entityIndex">The parent slot.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>That tick, or <see cref="int.MinValue"/>.</returns>
    public int DescendantsStateSetAt(int entityIndex, int tick)
    {
        int since = int.MinValue;

        foreach (ScenePropTrack occupant in Hierarchy(entityIndex))
        {
            since = Math.Max(since, occupant.OwnStateSetAt(tick));
        }

        // A relink is a state change no keyframe records (B891 round 11, Sonnet, Fable), and so is an ancestor's leave
        // (round 12, Fable).
        (int? left, int? relink, _) = HierarchyLeaves(entityIndex, tick);

        if (left is { } leave)
        {
            since = Math.Max(since, leave);
        }

        if (relink is { } relinked && relinked <= tick)
        {
            since = Math.Max(since, relinked);
        }

        return since;
    }

    /// <summary>
    /// On a point-of-view recording: the newest leave by a tick of anything a slot ever hung from, and its first after
    /// the tick; and the tick of the first packet with entities after the newest leave over the slot, anything below
    /// it and anything above it, which relinks every child still in the PVS that leave unlinked
    /// (`DemoTimeline.Linked`, <c>c_baseentity.cpp:2473-2486</c>, <c>:2662-2668</c>). Nulls on SourceTV, whose frame
    /// relinks every child.
    /// </summary>
    /// <remarks>
    /// One leave for the whole hierarchy, not each chain's own: an older leave's relink is at or before the newest
    /// leave, a change itself, or it is the same packet, so the answers stay bounds. Every parent ever, as
    /// <see cref="Children"/> holds them: a superset only adds change points, which a bound allows.
    /// </remarks>
    private (int? Left, int? Relink, int? NextLeave) HierarchyLeaves(int entityIndex, int tick)
    {
        if (SourceTv)
        {
            return default;
        }

        (int Tick, int Read)? left = null;
        int? nextLeave = null;
        LocalVisionHistory? grid = null;

        foreach (ScenePropTrack occupant in Hierarchy(entityIndex))
        {
            // Any track's grid: every track of a recording shares one (GLM, round 12).
            grid ??= occupant.Grid;

            // Every leave of the hierarchy, its own and its descendants' included (round 17, Sonnet): a leave is
            // filed at the grid's tick of its read and its keyframe at the track's arrival, which differ where
            // packet ticks regress, so a keyframe does not stand in for it. An extra change point is a bound.
            if (occupant.LastLeaveBefore(tick, int.MaxValue) is { } leave
                && (left is not { } newest || leave.CompareTo(newest) > 0))
            {
                left = leave;
            }

            if (occupant.FirstLeaveAfter(tick) is { } later && !(nextLeave <= later))
            {
                nextLeave = later;
            }
        }

        return (left?.Tick, left is { } last ? LocalVisionHistory.RelinkAfter(grid, last.Tick, last.Read)?.Tick : null,
            nextLeave);
    }

    /// <summary>Every occupant of a slot and of every slot it ever hung from, each slot once.</summary>
    private IEnumerable<ScenePropTrack> Ancestry(int entityIndex)
    {
        HashSet<int> walked = [entityIndex];
        Queue<int> pending = new([entityIndex]);

        while (pending.TryDequeue(out int slot))
        {
            foreach (ScenePropTrack occupant in BySlot.GetValueOrDefault(slot) ?? [])
            {
                yield return occupant;
            }

            foreach (int parent in _parents.Value.GetValueOrDefault(slot) ?? [])
            {
                if (walked.Add(parent))
                {
                    pending.Enqueue(parent);
                }
            }
        }
    }

    /// <summary>
    /// Every parent each slot's occupants ever stated, built once (B891 lead review): the listing walks ask
    /// <see cref="Ancestry"/> at every step, and a scan of every ancestor's facts per step cost a whole history each.
    /// </summary>
    private Dictionary<int, List<int>> Parents()
    {
        Dictionary<int, List<int>> parents = [];

        foreach (ScenePropTrack track in _tracks)
        {
            foreach ((int _, ScenePropFacts facts) in track.FactsHistory)
            {
                if (facts.AttachedTo is not { } parent)
                {
                    continue;
                }

                if (!parents.TryGetValue(track.EntityIndex, out List<int>? ever))
                {
                    parents[track.EntityIndex] = ever = [];
                }

                if (!ever.Contains(parent))
                {
                    ever.Add(parent);
                }
            }
        }

        return parents;
    }

    /// <summary>
    /// The first tick after a tick any occupant above or below a slot with move children changes state at, as
    /// <see cref="DescendantsStateSetAt"/> walks it; null for a slot nothing ever hung from.
    /// </summary>
    /// <param name="entityIndex">The parent slot.</param>
    /// <param name="tick">The moment.</param>
    /// <returns>That tick, or null.</returns>
    public int? DescendantsStateChangesAfter(int entityIndex, int tick)
    {
        int? next = null;

        foreach (ScenePropTrack occupant in Hierarchy(entityIndex))
        {
            if (occupant.OwnStateChangesAfter(tick) is { } change && (next is not { } so || change < so))
            {
                next = change;
            }
        }

        (_, int? relink, int? nextLeave) = HierarchyLeaves(entityIndex, tick);

        foreach (int? change in (ReadOnlySpan<int?>)[relink > tick ? relink : null, nextLeave])
        {
            if (change is { } then && (next is not { } so || then < so))
            {
                next = then;
            }
        }

        return next;
    }

    /// <summary>
    /// Every occupant of a slot, of every slot it ever hung from and of every slot that ever hung below it, walked once
    /// per slot (B891 merge blocker, 2026-12-06): the per-frame latch's stretches ask it at every state change, and a
    /// fresh walk allocated its sets and queues each time. Fixed, as <see cref="Children"/> and <see cref="BySlot"/>
    /// are, so a <see cref="TrackSlots"/> is never added to after it is built; `GetOrAdd` may walk twice under a race,
    /// alike. Empty for a slot nothing ever hung from: `DemoTimeline.AMoveChildInterpolates` answers false for it
    /// without reading anything, so nothing it could read changes the answer (round 27, Sonnet).
    /// </summary>
    private ScenePropTrack[] Hierarchy(int entityIndex)
    {
        if (_hierarchy.TryGetValue(entityIndex, out ScenePropTrack[]? known))
        {
            return known;
        }

        ScenePropTrack[] walked =
            Children.ContainsKey(entityIndex) ? [.. Ancestry(entityIndex), .. DescendantsOf(entityIndex)] : [];

        return _hierarchy.GetOrAdd(entityIndex, walked);
    }

    private readonly ConcurrentDictionary<int, ScenePropTrack[]> _hierarchy = new();

    /// <summary>Every occupant of every slot that ever hung below a slot, each slot once (a demo may state a cycle).</summary>
    private IEnumerable<ScenePropTrack> DescendantsOf(int entityIndex)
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
