using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>
/// Each flame's points and muzzle on the ticks a landing steps its effect over again (B1023, D270), as <see cref="DrawnPlayerHistory"/> keeps
/// the players. No particle of a flame lives two seconds.
/// </summary>
internal sealed class FlameHistory
{
    /// <summary>`flStartRadius` (`tf_flame.cpp:902`).</summary>
    private const float MuzzleRadius = 3f;

    private readonly (int Tick, Dictionary<(int Manager, float Born), (ParticleControlPoint? Muzzle, ParticlePoints Points)>? Flames)[] _slots =
        new (int, Dictionary<(int, float), (ParticleControlPoint?, ParticlePoints)>?)[FramePresenter.PreRollTicks + 1];

    /// <summary>Keeps every flame as a frame drew it.</summary>
    /// <param name="tick">The whole tick shown.</param>
    /// <param name="entities">The client's entities.</param>
    /// <param name="muzzle">Where a manager's weapon has its `muzzle`, or null.</param>
    public void Keep(int tick, ClientEntityList entities, Func<ClientFlameManager, ParticleControlPoint?> muzzle)
    {
        ref (int Tick, Dictionary<(int Manager, float Born), (ParticleControlPoint?, ParticlePoints)>? Flames) slot = ref _slots[Place(tick)];
        slot.Tick = tick;
        slot.Flames?.Clear();

        foreach (ClientEntity entity in entities.All)
        {
            if (entity.FlameManager is { } flame)
            {
                (slot.Flames ??= [])[(entity.Index, flame.Born)] = (muzzle(flame), PointsOf(flame));
            }
        }
    }

    /// <summary>A flame on a tick; null for one no frame drew.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="manager">The manager's index.</param>
    /// <param name="born"><see cref="ClientFlameManager.Born"/>.</param>
    /// <returns>Its muzzle, null where nobody posed it, and its points.</returns>
    public (ParticleControlPoint? Muzzle, ParticlePoints Points)? At(int tick, int manager, float born) =>
        _slots[Place(tick)] is { Flames: { } flames } slot && slot.Tick == tick &&
        flames.TryGetValue((manager, born), out (ParticleControlPoint?, ParticlePoints) kept)
            ? kept
            : null;

    /// <summary>Forgets every tick: another demo's.</summary>
    public void Forget() => Array.Clear(_slots);

    /// <summary>
    /// `UpdateWeaponParticleControlPoint` and `UpdateFlameParticleControlPoint` (`tf_flame.cpp:893-953`): point 0 moving as the newest point
    /// does, and each point as its own.
    /// </summary>
    /// <param name="flame">The manager.</param>
    /// <returns>The points.</returns>
    public static ParticlePoints PointsOf(ClientFlameManager flame)
    {
        Vector3 newest = flame.Points.Count == 0 ? Vector3.Zero : flame.Points[^1].Velocity;

        return new ParticlePoints(
            flame.Target,
            [
                (0, Vector3.Zero, new CarriedPoint(newest, MuzzleRadius, 1f)),
                .. flame.Points.Select(static point =>
                    (point.Point + 1, point.At, new CarriedPoint(point.Velocity, point.Radius, point.Density, point.Life))),
            ]);
    }

    private int Place(int tick) => ((tick % _slots.Length) + _slots.Length) % _slots.Length;
}
