using System;
using System.Collections.Generic;
using System.Linq;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>An entity that may hang off a player, as a corpse's gear is walked (`CreateBoneAttachmentsFromWearables`).</summary>
/// <param name="EntityIndex">Its entity index.</param>
/// <param name="AttachedTo">The entity its move parent resolves to, or null.</param>
/// <param name="BoneMerged">Whether it rides its parent's skeleton.</param>
/// <param name="OfDisguise">`m_bDisguiseWearable`.</param>
/// <param name="ModelPath">Its model, empty for none.</param>
/// <param name="ClassName">Its network class.</param>
/// <param name="ItemDefinitionIndex">Its econ item definition, or null.</param>
internal readonly record struct PlayerChild(
    int EntityIndex, int? AttachedTo, bool BoneMerged, bool OfDisguise, string ModelPath, string ClassName, int? ItemDefinitionIndex)
{
    /// <summary>The timeline's prop track as a child.</summary>
    /// <param name="track">The track.</param>
    /// <returns>The child.</returns>
    public static PlayerChild Of(ScenePropTrack track) => new(
        track.EntityIndex, track.AttachedTo, track.BoneMerged, track.OfDisguise, track.ModelPath, track.ClassName, track.ItemDefinitionIndex);
}

/// <summary>
/// The corpses the host's entity list creates (D283 group F, finding 118): every `C_TFRagdoll` the received entities create,
/// described once, as `C_TFRagdoll::OnDataChanged( DATA_UPDATE_CREATED )` builds it (`c_tf_player.cpp:1157-1266`), in
/// creation order.
/// </summary>
/// <remarks>
/// A corpse is open (<see cref="Open"/>) while its entity is held and in the PVS: a dormant entity is not drawn, and one
/// that comes back is the same `C_TFRagdoll`. A `Delete` closes it for good. Closed corpses stay in the list, because a
/// corpse's place in it is its drawn index (`RagdollProps`) and its gibs outlive it. Its description is by the timeline's
/// own rule (<see cref="DemoTimeline.CorpseOf"/>), so the two agree on every field but the last tick, which the timeline
/// takes from the rest of the demo.
/// </remarks>
public sealed class CorpseFeed
{
    /// <summary>The last tick of a corpse whose entity is held and in the PVS.</summary>
    public const int Open = int.MaxValue;

    private readonly List<SceneRagdoll> _all = [];

    /// <summary>The place in <see cref="_all"/> of the last corpse made at each entity index, deleted or not.</summary>
    private readonly Dictionary<int, int> _last = [];

    /// <summary>The indices whose corpse was deleted.</summary>
    private readonly HashSet<int> _deleted = [];

    /// <summary>Each player's last held weapon while alive, as the timeline keeps it.</summary>
    private readonly Dictionary<int, int> _lastHeld = [];

    /// <summary>The serial of the player at each slot, to forget a slot's held weapon when another player takes it.</summary>
    private readonly Dictionary<int, int> _players = [];

    /// <summary>Every corpse made so far, in creation order: `FirstTick`, then entity index.</summary>
    public IReadOnlyList<SceneRagdoll> All => _all;

    /// <summary>Corpses in creation order: `FirstTick`, then entity index, the order <see cref="All"/> keeps.</summary>
    /// <param name="corpses">The corpses.</param>
    /// <returns>The same corpses, ordered.</returns>
    internal static IEnumerable<SceneRagdoll> InCreationOrder(IEnumerable<SceneRagdoll> corpses) =>
        corpses.OrderBy(corpse => corpse.FirstTick).ThenBy(corpse => corpse.EntityIndex);

    /// <summary>A packet's received entities: each corpse made, left, returned or deleted, then each player's held weapon.</summary>
    /// <param name="applied">The packet's entities, as applied to <paramref name="table"/>.</param>
    /// <param name="table">The entity table.</param>
    /// <param name="tick">The packet's tick.</param>
    /// <param name="recorderSlot">The local player's slot.</param>
    /// <param name="child">An entity as a child of a player.</param>
    internal void Observe(
        IReadOnlyList<DecodedEntity> applied, EntityStateTable table, int tick, int? recorderSlot, Func<EntityState, PlayerChild> child)
    {
        foreach (DecodedEntity entity in applied)
        {
            bool known = _last.TryGetValue(entity.EntityIndex, out int at);

            if (entity.UpdateType == EntityUpdateType.Delete)
            {
                if (known && _deleted.Add(entity.EntityIndex))
                {
                    Close(at, tick);
                }

                continue;
            }

            if (!table.TryGet(entity.EntityIndex, out EntityState? state) ||
                !DemoTimeline.CorpseClass.Equals(state.ClassName, StringComparison.Ordinal))
            {
                continue;
            }

            bool held = known && !_deleted.Contains(entity.EntityIndex) && _all[at].Serial == state.SerialNumber;
            if (held)
            {
                // The same `C_TFRagdoll`: dormant at a `Leave`, back at anything else. Not built again (`:1267-1274`).
                _all[at] = _all[at] with { LastTick = entity.UpdateType == EntityUpdateType.Leave ? tick : Open };
                continue;
            }

            // A slot taken by another serial ends the corpse it held at the tick before, as the timeline ends it.
            if (known && !_deleted.Contains(entity.EntityIndex))
            {
                Close(at, Math.Min(_all[at].LastTick, tick - 1));
            }

            // A deleted corpse's record has left the slot, as the timeline's leaves it: nothing of it carries to the next.
            SceneRagdoll made = DemoTimeline.CorpseOf(
                state, known && !_deleted.Contains(entity.EntityIndex) ? _all[at] : null, table, tick, recorderSlot, _lastHeld,
                table.All.Select(child));
            Add(made with { LastTick = entity.UpdateType == EntityUpdateType.Leave ? tick : Open });
            _deleted.Remove(entity.EntityIndex);
        }

        // Each player's held weapon after the corpses, as the timeline's frame reads it after its entities.
        foreach (EntityState player in table.OfClass(DemoTimeline.PlayerClassName))
        {
            if (_players.TryGetValue(player.EntityIndex, out int serial) && serial != player.SerialNumber)
            {
                _lastHeld.Remove(player.EntityIndex);
            }

            _players[player.EntityIndex] = player.SerialNumber;
            if (table.Resolve(player.ActiveWeaponHandle()) is { } holding)
            {
                _lastHeld[player.EntityIndex] = holding;
            }
        }
    }

    private void Close(int at, int tick) => _all[at] = _all[at] with { LastTick = tick };

    /// <summary>Places a new corpse in creation order, moving the places of any made later at the same tick.</summary>
    private void Add(SceneRagdoll corpse)
    {
        int at = _all.Count;
        while (at > 0 && (_all[at - 1].FirstTick, _all[at - 1].EntityIndex).CompareTo((corpse.FirstTick, corpse.EntityIndex)) > 0)
        {
            at--;
        }

        _all.Insert(at, corpse);
        foreach (int index in _last.Keys.ToList())
        {
            if (_last[index] >= at)
            {
                _last[index]++;
            }
        }

        _last[corpse.EntityIndex] = at;
    }
}
