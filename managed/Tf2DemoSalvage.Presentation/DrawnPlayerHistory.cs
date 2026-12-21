using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// Where each played frame drew every player, tick by tick, for the particle effects a landing steps again (D221, D283
/// group G).
/// </summary>
/// <remarks>
/// **The engine keeps none**: `CParticleProperty::UpdateControlPoint` (particle_property.cpp:560-640) reads a followed point
/// from the entity as it stands, one frame at a time. A landing here rebuilds its effects from an offer, stepping each from
/// up to two seconds back, so it needs where the point stood on each of those ticks. The seek's own window drew exactly those
/// ticks on the way (<see cref="SceneCheckpoints.PreRollTicks"/>), so what it drew is kept instead of asked of the recording.
/// </remarks>
internal sealed class DrawnPlayerHistory
{
    private readonly Slot[] _slots = new Slot[SceneCheckpoints.PreRollTicks + 1];

    /// <summary>Keeps what a frame drew, in place of what an earlier frame of the same tick did.</summary>
    /// <param name="tick">The whole tick shown.</param>
    /// <param name="players">The players as drawn.</param>
    /// <param name="dormant">The players out of the PVS, at their last place.</param>
    public void Keep(int tick, IReadOnlyList<ScenePlayer> players, IReadOnlyList<SceneDormantPlayer> dormant)
    {
        ref Slot slot = ref _slots[Place(tick)];
        slot.Players ??= [];
        slot.Dormant ??= [];
        slot.Tick = tick;
        slot.Players.Clear();
        slot.Dormant.Clear();
        slot.Dormant.AddRange(dormant);

        foreach (ScenePlayer player in players)
        {
            slot.Players[player.EntityIndex] = player;
        }
    }

    /// <summary>Whether a frame drew a tick that is still kept.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>Whether it is kept.</returns>
    public bool Holds(int tick) => _slots[Place(tick)] is { Players: not null } slot && slot.Tick == tick;

    /// <summary>The players drawn on a tick by entity; none for a tick no frame drew.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The players, valid until the tick's place is taken by a later one.</returns>
    public Dictionary<int, ScenePlayer> PlayersAt(int tick) => Holds(tick) ? _slots[Place(tick)].Players! : Nobody;

    /// <summary>The dormant players of a tick; none for a tick no frame drew.</summary>
    /// <param name="tick">The tick.</param>
    /// <returns>The players, valid until the tick's place is taken by a later one.</returns>
    public IReadOnlyList<SceneDormantPlayer> DormantAt(int tick) => Holds(tick) ? _slots[Place(tick)].Dormant! : [];

    /// <summary>Forgets every tick: another demo's.</summary>
    public void Forget() => System.Array.Clear(_slots);

    private static readonly Dictionary<int, ScenePlayer> Nobody = [];

    // A demo's first tick can be negative.
    private int Place(int tick) => ((tick % _slots.Length) + _slots.Length) % _slots.Length;

    private struct Slot
    {
        public int Tick;
        public Dictionary<int, ScenePlayer>? Players;
        public List<SceneDormantPlayer>? Dormant;
    }
}
