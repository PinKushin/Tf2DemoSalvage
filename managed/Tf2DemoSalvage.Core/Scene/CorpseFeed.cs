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
/// <param name="Vision">What its <c>ValidateModelIndex</c> chooses among (<see cref="ScenePropTrack.Vision"/>), or null.</param>
internal readonly record struct PlayerChild(
    int EntityIndex, int? AttachedTo, bool BoneMerged, bool OfDisguise, string ModelPath, string ClassName, int? ItemDefinitionIndex,
    VisionModels? Vision = null)
{
    /// <summary>The timeline's prop track as a child.</summary>
    /// <param name="track">The track.</param>
    /// <returns>The child.</returns>
    public static PlayerChild Of(ScenePropTrack track) => new(
        track.EntityIndex, track.AttachedTo, track.BoneMerged, track.OfDisguise, track.ModelPath, track.ClassName, track.ItemDefinitionIndex,
        track.Vision);
}

/// <summary>
/// The corpses the host's entity list creates (D283 group F, finding 118): every `C_TFRagdoll` the received entities create,
/// built once by its queued `OnDataChanged( DATA_UPDATE_CREATED )` (`c_tf_player.cpp:1157-1266`) at the frame's
/// `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2194`), in creation order.
/// </summary>
/// <remarks>
/// A corpse is open (<see cref="Open"/>) while its entity is held and in the PVS: a dormant entity is not drawn, and one
/// that comes back is the same `C_TFRagdoll`. It is closed for good when its client object is released: a `Delete`, or a new
/// object made in its slot (`EntityState.JustCreated`: a new serial, or any `Enter` of a full packet, B877). One released
/// before its frame's events run is never built, as `~C_BaseEntity` clears its queued event (`c_baseentity.cpp:986`).
/// Closed corpses stay in the list, because a corpse's place in it is its drawn index (`RagdollProps`) and its gibs outlive
/// it. Its description is the timeline's own rule (<see cref="DemoTimeline.CorpseOf"/>).
/// </remarks>
public sealed class CorpseFeed
{
    /// <summary>The last tick of a corpse whose entity is held and in the PVS.</summary>
    public const int Open = int.MaxValue;

    private readonly List<SceneRagdoll> _all = [];

    /// <summary>The place in <see cref="_all"/> of the corpse each slot holds now.</summary>
    private readonly Dictionary<int, int> _held = [];

    /// <summary>Each slot's corpse created this frame and not yet built: its serial, first tick and last.</summary>
    private readonly Dictionary<int, (int Serial, int FirstTick, int LastTick)> _created = [];

    /// <summary>This frame's corpses released before their event ran, which are never built.</summary>
    private readonly List<(int Key, int Serial, int FirstTick, int LastTick, bool Unbuilt)> _unbuilt = [];

    /// <summary>Each player's last held weapon while alive, as the timeline keeps it.</summary>
    private readonly Dictionary<int, int> _lastHeld = [];

    /// <summary>The serial of the player at each slot, to forget a slot's held weapon when another player takes it.</summary>
    private readonly Dictionary<int, int> _players = [];

    /// <summary>Every corpse built so far, in creation order: `FirstTick`, then entity index.</summary>
    public IReadOnlyList<SceneRagdoll> All => _all;

    /// <summary>Corpses in creation order: `FirstTick`, then entity index, the order <see cref="All"/> keeps.</summary>
    /// <param name="corpses">The corpses.</param>
    /// <returns>The same corpses, ordered.</returns>
    internal static IEnumerable<SceneRagdoll> InCreationOrder(IEnumerable<SceneRagdoll> corpses) =>
        corpses.OrderBy(corpse => corpse.FirstTick).ThenBy(corpse => corpse.EntityIndex);

    /// <summary>A packet's received entities: each corpse created, left, returned or released, then each player's held weapon.</summary>
    /// <param name="applied">The packet's entities, as applied to <paramref name="table"/>, with any releases.</param>
    /// <param name="table">The entity table.</param>
    /// <param name="tick">The packet's tick.</param>
    internal void Observe(IReadOnlyList<DecodedEntity> applied, EntityStateTable table, int tick)
    {
        foreach (DecodedEntity entity in applied)
        {
            int index = entity.EntityIndex;
            if (entity.UpdateType == EntityUpdateType.Delete)
            {
                Released(index, tick);
                continue;
            }

            if (!table.TryGet(index, out EntityState? state))
            {
                continue;
            }

            // A new client object in the slot: the one before it was released at the tick before.
            if (state.JustCreated)
            {
                Released(index, tick - 1);
            }

            if (!DemoTimeline.CorpseClass.Equals(state.ClassName, StringComparison.Ordinal))
            {
                continue;
            }

            // Dormant at a `Leave`, back at anything else.
            int last = entity.UpdateType == EntityUpdateType.Leave ? tick : Open;
            if (state.JustCreated)
            {
                _created[index] = (state.SerialNumber, tick, last);
            }
            else if (_created.TryGetValue(index, out (int Serial, int FirstTick, int LastTick) queued))
            {
                _created[index] = queued with { LastTick = last };
            }
            else if (_held.TryGetValue(index, out int at))
            {
                // The same `C_TFRagdoll`, not built again (`:1267-1274`).
                _all[at] = _all[at] with { LastTick = last };
            }
        }

        // Each player's held weapon after the corpses, as the timeline's frame reads it after its entities.
        foreach (EntityState player in table.OfClass(DemoTimeline.PlayerClassName))
        {
            if (_players.TryGetValue(player.EntityIndex, out int serial) && serial != player.SerialNumber)
            {
                _lastHeld.Remove(player.EntityIndex);
                _parachuting.Remove(player.EntityIndex);
            }

            _players[player.EntityIndex] = player.SerialNumber;
            if (table.Resolve(player.ActiveWeaponHandle()) is { } holding)
            {
                _lastHeld[player.EntityIndex] = holding;
            }
        }
    }

    /// <summary>
    /// The frame's `ProcessOnDataChangedEvents` (`cdll_client_int.cpp:2194`): each corpse created this frame is built, from
    /// the player as the client holds him after every packet of the frame (`CreateTFRagdoll`, `c_tf_player.cpp:681-930`).
    /// </summary>
    /// <param name="table">The entity table.</param>
    /// <param name="recorderSlot">The local player's slot.</param>
    /// <param name="child">An entity as a child of a player.</param>
    internal void DataChanged(EntityStateTable table, int? recorderSlot, Func<EntityState, PlayerChild> child)
    {
        // Built in creation order, so each is appended in place (a frame's ticks follow the frames before).
        foreach ((int index, int serial, int first, int last, bool unbuilt) in _created
            .Select(created => (created.Key, created.Value.Serial, created.Value.FirstTick, created.Value.LastTick, Unbuilt: false))
            .Concat(_unbuilt)
            .OrderBy(created => created.FirstTick)
            .ThenBy(created => created.Key))
        {
            if (unbuilt || !table.TryGet(index, out EntityState? state) || state.SerialNumber != serial)
            {
                // Never built and never drawn: no class, and gone before it began. Kept so each later corpse keeps the place,
                // and so the drawn index, the timeline gives it (`RagdollProps`, D181).
                _all.Add(new SceneRagdoll(index, serial, null, null, 0f, 0f, 0f, false, false, false, false, first, first - 1));
                continue;
            }

            int? dead = DemoTimeline.DeadPlayer(state, table);
            IEnumerable<PlayerChild> children = table.All
                .Where(entity => dead is not null && table.Resolve(entity.AttachmentHandle()) == dead)
                .Select(child);
            _held[index] = _all.Count;
            _all.Add(DemoTimeline.CorpseOf(state, table, first, recorderSlot, _lastHeld, children, _parachuting) with { LastTick = last });
        }

        _created.Clear();
        _unbuilt.Clear();

        // The players as this frame's draws validate their packs, for the next frame's corpses (D283 group F).
        foreach (EntityState player in table.OfClass(DemoTimeline.PlayerClassName))
        {
            TfWeaponModels.NoteParachute(_parachuting, player);
        }
    }

    /// <summary>The players the last frame drew holding `TF_COND_PARACHUTE_ACTIVE`.</summary>
    private readonly HashSet<int> _parachuting = [];

    /// <summary>The client object in a slot is released: a corpse not yet built never is; a built one ends.</summary>
    private void Released(int index, int end)
    {
        // `~C_BaseEntity` clears the queued `DATA_UPDATE_CREATED` (`c_baseentity.cpp:986`, `cdll_client_int.cpp:2044-2048`).
        if (_created.Remove(index, out (int Serial, int FirstTick, int LastTick) queued))
        {
            _unbuilt.Add((index, queued.Serial, queued.FirstTick, queued.FirstTick - 1, true));
        }

        if (_held.Remove(index, out int at))
        {
            // A dormant corpse keeps the tick it left on.
            _all[at] = _all[at] with { LastTick = Math.Min(_all[at].LastTick, end) };
        }
    }
}
