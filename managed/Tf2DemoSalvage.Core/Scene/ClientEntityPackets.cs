using System;
using System.Collections.Generic;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// `CL_ProcessPacketEntities` for <see cref="ClientEntityList"/> (D283 subscriber 2): a packet's applied entities written
/// into the client entities in two phases, every `PreDataUpdate` and receive first, then every `PostDataUpdate`
/// (`iclientnetworkable.h:68-69`; B873 review 4, item 1).
/// </summary>
/// <param name="list">The client entities.</param>
/// <param name="tickInterval">
/// `TICK_INTERVAL`, which turns a received tick into `m_flSimulationTime`'s seconds; read at each packet, since
/// `svc_ServerInfo` may set it after the list is made.
/// </param>
/// <param name="boneMerged">
/// `IsEffectActive( EF_BONEMERGE )`: the wire's bit or the class's own `Spawn` (<see cref="EntityState.IsBoneMerged"/>'s
/// other half), which only the caller's schema can answer.
/// </param>
public sealed class ClientEntityPackets(ClientEntityList list, Func<float> tickInterval, Func<EntityState, bool> boneMerged)
{
    /// <summary>`kRenderFxRagdoll` (`const.h:393`).</summary>
    private const int RenderFxRagdoll = 23;

    /// <summary>`MOVETYPE_NONE`.</summary>
    private const int MoveTypeNone = 0;

    private readonly List<(ClientEntity Entity, bool Created)> _written = [];

    /// <summary>Applies one packet's entities, after the table has applied them.</summary>
    /// <param name="applied">What the table applied, in its order: a full packet's releases first.</param>
    /// <param name="table">The table holding each entity's received state.</param>
    /// <param name="clock">The clocks a latch reads.</param>
    /// <remarks>
    /// A `Leave` runs no `PreDataUpdate` (`NotifyShouldTransmit( SHOULDTRANSMIT_END )` only, `c_baseentity.cpp:2073-2134`),
    /// so it writes nothing here; a `Delete` destroys the entity. A new object is the table's
    /// <see cref="EntityState.JustCreated"/>: a new serial, or any `Enter` of a full packet (`CL_CopyNewEntity`,
    /// `0x180088f40`).
    /// </remarks>
    public void Apply(IReadOnlyList<DecodedEntity> applied, EntityStateTable table, ClientFrameClock clock)
    {
        ArgumentNullException.ThrowIfNull(applied);
        ArgumentNullException.ThrowIfNull(table);
        _written.Clear();

        foreach (DecodedEntity decoded in applied)
        {
            int index = decoded.EntityIndex;
            if (decoded.UpdateType == EntityUpdateType.Delete)
            {
                list.Remove(index);
                continue;
            }

            if (decoded.UpdateType == EntityUpdateType.Leave || !table.TryGet(index, out EntityState? state))
            {
                continue;
            }

            ClientEntity? held = list.Get(index);
            bool created = state.JustCreated || held is null;
            ClientEntity entity = created ? list.Create(index) : held!;
            ClientEntityList.PreDataUpdate(entity, created);
            Receive(entity, state, table);
            _written.Add((entity, created));
        }

        foreach ((ClientEntity entity, bool created) in _written)
        {
            list.PostDataUpdate(entity, created, clock);
        }
    }

    /// <summary>The receive: what `RecvTable_Decode` and the proxies leave in the entity's networked fields.</summary>
    private void Receive(ClientEntity entity, EntityState state, EntityStateTable table)
    {
        (float x, float y, float z) = state.Origin() ?? default;
        entity.NetworkOrigin[0] = x;
        entity.NetworkOrigin[1] = y;
        entity.NetworkOrigin[2] = z;

        (float pitch, float yaw, float roll) = state.Angles() ?? default;
        entity.NetworkAngles[0] = pitch;
        entity.NetworkAngles[1] = yaw;
        entity.NetworkAngles[2] = roll;

        // `RecvProxy_SimulationTime` (`:344-370`) stores a time; an entity never sent one holds the zeroed field.
        float interval = tickInterval();
        entity.SimulationTime = (state.SimulatedAtTick ?? 0) * interval;
        entity.AnimTime = (state.AnimatedAtTick ?? 0) * interval;

        // `RecvProxy_IntToMoveParent` turns the wire's invalid handle into `INVALID_EHANDLE_INDEX`, the default's value.
        int? parent = state.MoveParent();
        entity.NetworkMoveParent = parent is null || parent == EntityState.NoHandle ? ClientEntity.NoParent : parent.Value;
        entity.ParentAttachment = state.ParentAttachment() ?? 0;
        entity.InterpolationFrame = (byte)state.HeldNoInterpolationParity;
        entity.IsRagdollRenderFx = state.RenderFx() == RenderFxRagdoll;

        // `IsFollowingEntity` (`:3176-3179`): bone-merged, `MOVETYPE_NONE`, and a move parent that resolves.
        entity.IsFollowingEntity = boneMerged(state)
            && (state.MoveType ?? MoveTypeNone) == MoveTypeNone
            && table.Resolve(parent) is not null;
    }
}
