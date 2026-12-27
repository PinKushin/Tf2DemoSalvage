using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// Where each played frame drew every player and every projectile, tick by tick, for the particle effects a landing steps again (D221, D283
/// group G).
/// </summary>
/// <remarks>
/// **The engine keeps none**: `CParticleProperty::UpdateControlPoint` (particle_property.cpp:560-640) reads a followed point
/// from the entity as it stands, one frame at a time. A landing here rebuilds its effects from an offer, stepping each from
/// up to two seconds back, so it needs where the point stood on each of those ticks. The seek's own window drew exactly those
/// ticks on the way (<see cref="FramePresenter.PreRollTicks"/>), so what it drew is kept instead of asked of the recording. A
/// projectile's place is kept for longer, from ticks it stood on and nothing drew (<see cref="FramePresenter.ShotTicks"/>).
/// </remarks>
internal sealed class DrawnPlayerHistory
{
    private readonly Slot[] _slots = new Slot[FramePresenter.ShotTicks + 1];

    /// <summary>Keeps what a frame drew, in place of what an earlier frame of the same tick did.</summary>
    /// <param name="tick">The whole tick shown.</param>
    /// <param name="players">The players as drawn.</param>
    /// <param name="dormant">The players out of the PVS, at their last place.</param>
    public void Keep(int tick, IReadOnlyList<ScenePlayer> players, IReadOnlyList<SceneDormantPlayer> dormant)
    {
        ref Slot slot = ref _slots[Place(tick)];
        slot.Players ??= [];
        slot.Dormant ??= [];
        slot.Shots ??= [];
        slot.Tick = tick;
        slot.Shots.Clear();
        slot.Players.Clear();
        slot.Dormant.Clear();
        slot.Dormant.AddRange(dormant);

        foreach (ScenePlayer player in players)
        {
            slot.Players[player.EntityIndex] = player;
        }
    }

    /// <summary>Keeps where a projectile was on the tick last kept (B1025).</summary>
    /// <param name="tick">The tick, as <see cref="Keep"/> was given it.</param>
    /// <param name="entity">The projectile.</param>
    /// <param name="shot">When the client made it, and where it was.</param>
    public void KeepShot(int tick, int entity, DrawnShot shot) => _slots[Place(tick)].Shots![entity] = shot;

    /// <summary>Where a projectile was on a tick; null for a tick no frame drew it on.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="entity">The projectile.</param>
    /// <param name="born">When the client made it, which tells it from another in its place.</param>
    /// <returns>Where it was, or null.</returns>
    public DrawnShot? ShotAt(int tick, int entity, (float CurTime, float X, float Y, float Z) born) =>
        Holds(tick) && _slots[Place(tick)].Shots!.TryGetValue(entity, out DrawnShot shot) && shot.Born == born ? shot : null;

    /// <summary>Where a projectile now gone was last drawn, for the trail it leaves; null when no tick kept has it.</summary>
    /// <param name="tick">The tick shown.</param>
    /// <param name="entity">The projectile.</param>
    /// <param name="born">When the client made it.</param>
    /// <returns>Where it was, or null.</returns>
    public DrawnShot? LastShot(int tick, int entity, (float CurTime, float X, float Y, float Z) born)
    {
        // Asked every frame until its last particle is gone, and it does not come back: found once, until the clock goes back.
        if (_last.TryGetValue(entity, out FoundShot last) && last.Born == born && last.Tick <= tick)
        {
            return last.Shot;
        }

        DrawnShot? found = null;
        for (int back = 0; back < _slots.Length && found is null; back++)
        {
            found = ShotAt(tick - back, entity, born);
        }

        _last[entity] = new FoundShot(tick, born, found);
        return found;
    }

    /// <summary>Where the attachments an entity's own effects follow were on the last tick before this one that kept them; null for none.</summary>
    /// <param name="tick">The tick being kept.</param>
    /// <param name="entity">The entity.</param>
    /// <param name="born">When the client made it.</param>
    /// <returns>The points, not to be written.</returns>
    public (int Attachment, ParticleControlPoint At)[]? PointsBefore(int tick, int entity, (float CurTime, float X, float Y, float Z) born)
    {
        // Nearly always the tick before: every frame that poses it keeps them, so the whole walk is a new entity's first frame.
        for (int back = 1; back < _slots.Length; back++)
        {
            if (ShotAt(tick - back, entity, born)?.Points is { Length: > 0 } points)
            {
                return points;
            }
        }

        return null;
    }

    /// <summary>What <see cref="LastShot"/> found of each entity's last one gone.</summary>
    private readonly Dictionary<int, FoundShot> _last = [];

    /// <summary>When it was asked, of which projectile, and where that was; null for one gone before every tick kept.</summary>
    private readonly record struct FoundShot(int Tick, (float CurTime, float X, float Y, float Z) Born, DrawnShot? Shot);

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
    public void Forget()
    {
        System.Array.Clear(_slots);
        _last.Clear();
    }

    private static readonly Dictionary<int, ScenePlayer> Nobody = [];

    // A demo's first tick can be negative.
    private int Place(int tick) => ((tick % _slots.Length) + _slots.Length) % _slots.Length;

    private struct Slot
    {
        public int Tick;
        public Dictionary<int, ScenePlayer>? Players;
        public List<SceneDormantPlayer>? Dormant;
        public Dictionary<int, DrawnShot>? Shots;
    }
}

/// <summary>Where one tick drew a projectile (B1025), or anything else whose own effects follow it (B1026).</summary>
/// <param name="Born">When the client made it (`ClientEntity.Created`).</param>
/// <param name="Stands">Its `GetAbsOrigin()` and the axes of its angles.</param>
/// <param name="Tail">The attachment its trail hangs on, or null for a model without one, or one not posed on that tick.</param>
internal readonly record struct DrawnShot(
    (float CurTime, float X, float Y, float Z) Born, ParticleControlPoint Stands, ParticleControlPoint? Tail)
{
    /// <summary>Where the attachments its own effects follow were (`ClientEntity.EffectPoints`); null for one with none, or not posed on that tick.</summary>
    public (int Attachment, ParticleControlPoint At)[]? Points { get; init; }

    /// <summary>Where one of those was; null for one not kept.</summary>
    /// <param name="attachment">The attachment, one-based.</param>
    /// <returns>Where, or null.</returns>
    public ParticleControlPoint? PointAt(int attachment) => PointAt(Points ?? [], attachment);

    /// <summary>Where one of these is; null for one not among them.</summary>
    /// <param name="points">The points.</param>
    /// <param name="attachment">The attachment, one-based.</param>
    /// <returns>Where, or null.</returns>
    public static ParticleControlPoint? PointAt((int Attachment, ParticleControlPoint At)[] points, int attachment)
    {
        foreach ((int number, ParticleControlPoint at) in points)
        {
            if (number == attachment)
            {
                return at;
            }
        }

        return null;
    }
}
