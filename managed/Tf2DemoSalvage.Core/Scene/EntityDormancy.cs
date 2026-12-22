using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// When each entity was dormant — out of the recorder's PVS but still on the client (B478).
/// </summary>
/// <remarks>
/// **A snapshot says it**: <c>LeavePVS</c> makes the client entity dormant and keeps it, and <c>EnterPVS</c> or a delete
/// ends that (`EntityUpdateType`). A track keeps drawing its last pose through the gap; this is the separate answer the
/// engine's <c>IsDormant()</c> gives, read where a rule asks for it — the rope's <c>DrawModel</c> (`c_rope.cpp:1462-1467`).
/// </remarks>
public sealed class EntityDormancy
{
    private readonly Dictionary<int, List<(int From, int To)>> _spans = [];
    private readonly Dictionary<int, int> _serials = [];

    /// <summary>Notes what one snapshot said of one entity.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <param name="update">What the snapshot said.</param>
    /// <param name="tick">The tick it arrived on.</param>
    /// <param name="serial">Its serial number when the snapshot sent one; an enter with a new serial is a new entity in an old slot.</param>
    /// <returns>Whether the snapshot ended the entity the slot held: a delete, or an enter under a new serial.</returns>
    public bool Observe(int entityIndex, EntityUpdateType update, int tick, int serial = -1)
    {
        // **A slot reused without a delete between is still the old entity's end** — the serial says which entity it is.
        bool ended = update == EntityUpdateType.Delete;

        if (update == EntityUpdateType.Enter && serial >= 0)
        {
            if (_serials.TryGetValue(entityIndex, out int was) && was != serial)
            {
                ended = Observe(entityIndex, EntityUpdateType.Delete, tick);
            }

            _serials[entityIndex] = serial;
        }

        if (update == EntityUpdateType.Leave)
        {
            if (!_spans.TryGetValue(entityIndex, out List<(int From, int To)>? spans))
            {
                _spans[entityIndex] = spans = [];
            }

            if (spans.Count == 0 || spans[^1].To != int.MaxValue)
            {
                spans.Add((tick, int.MaxValue));
            }

            return ended;
        }

        if (update is EntityUpdateType.Enter or EntityUpdateType.Delete &&
            _spans.TryGetValue(entityIndex, out List<(int From, int To)>? open) &&
            open.Count > 0 && open[^1].To == int.MaxValue)
        {
            open[^1] = (open[^1].From, tick);
        }

        return ended;
    }

    /// <summary>Whether an entity was dormant at a tick.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>True from its leave up to, not including, its next enter or delete.</returns>
    public bool IsDormant(int entityIndex, int tick) => DormantSince(entityIndex, tick) is not null;

    /// <summary>How many of the ticks between two an entity was dormant in.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <param name="from">The first tick.</param>
    /// <param name="to">The tick past the last.</param>
    /// <returns>The count.</returns>
    public int DormantTicks(int entityIndex, int from, int to)
    {
        int count = 0;

        if (_spans.TryGetValue(entityIndex, out List<(int From, int To)>? spans))
        {
            for (int at = spans.Count - 1; at >= 0 && spans[at].To > from; at--)
            {
                count += Math.Max(0, Math.Min(to, spans[at].To) - Math.Max(from, spans[at].From));
            }
        }

        return count;
    }

    /// <summary>The tick the entity's dormant spell holding <paramref name="tick"/> began — its leave — or null when awake.</summary>
    /// <param name="entityIndex">The entity.</param>
    /// <param name="tick">The tick.</param>
    /// <returns>The leave's tick; the entity was last received awake before it (B69 review 6).</returns>
    public int? DormantSince(int entityIndex, int tick)
    {
        if (!_spans.TryGetValue(entityIndex, out List<(int From, int To)>? spans))
        {
            return null;
        }

        foreach ((int from, int to) in spans)
        {
            if (tick >= from && tick < to)
            {
                return from;
            }
        }

        return null;
    }
}
