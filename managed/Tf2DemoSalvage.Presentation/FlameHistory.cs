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
/// <remarks>
/// Kept by the effect a manager held (<see cref="ClientFlameManager.Effect"/>), which it sets points on until it makes another or is gone: from
/// then on that one's stand where they were (`tf_flame.cpp:892-985`).
/// </remarks>
internal sealed class FlameHistory
{
    /// <summary>`flStartRadius` (`tf_flame.cpp:902`).</summary>
    private const float MuzzleRadius = 3f;

    private readonly (int Tick, Dictionary<int, (ParticleControlPoint? Muzzle, ParticlePoints Points)>? Flames)[] _slots =
        new (int, Dictionary<int, (ParticleControlPoint?, ParticlePoints)>?)[FramePresenter.PreRollTicks + 1];

    /// <summary>Starts a tick, nothing kept of it yet.</summary>
    /// <param name="tick">The whole tick shown.</param>
    public void Begin(int tick)
    {
        ref (int Tick, Dictionary<int, (ParticleControlPoint?, ParticlePoints)>? Flames) slot = ref _slots[Place(tick)];
        slot.Tick = tick;
        slot.Flames?.Clear();
    }

    /// <summary>Keeps a flame as a frame drew it.</summary>
    /// <param name="tick">The tick begun.</param>
    /// <param name="effect"><see cref="ClientFlameManager.Effect"/>.</param>
    /// <param name="flame">The manager.</param>
    /// <param name="muzzle">Where its weapon has its `muzzle`, or null.</param>
    public void Keep(int tick, int effect, ClientFlameManager flame, ParticleControlPoint? muzzle) =>
        (_slots[Place(tick)].Flames ??= [])[effect] = (muzzle, PointsOf(flame));

    /// <summary>An effect on a tick; null where no frame drew it, or its manager held another by then.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="effect">The effect's place in <see cref="EffectDispatchFeed.Created"/>.</param>
    /// <returns>Its muzzle, null where nobody posed it, and its points.</returns>
    public (ParticleControlPoint? Muzzle, ParticlePoints Points)? At(int tick, int effect) =>
        _slots[Place(tick)] is { Flames: { } flames } slot && slot.Tick == tick &&
        flames.TryGetValue(effect, out (ParticleControlPoint?, ParticlePoints) kept)
            ? kept
            : null;

    /// <summary>Where an effect's point 0 was last put, at a tick or before; null where no tick kept has it.</summary>
    /// <param name="tick">The tick.</param>
    /// <param name="effect">The effect.</param>
    /// <returns>The point.</returns>
    public ParticleControlPoint? LastMuzzle(int tick, int effect)
    {
        for (int back = 0; back < _slots.Length; back++)
        {
            if (At(tick - back, effect)?.Muzzle is { } muzzle)
            {
                return muzzle;
            }
        }

        return null;
    }

    /// <summary>Forgets every tick: another demo's.</summary>
    public void Forget() => Array.Clear(_slots);

    /// <summary>
    /// `UpdateWeaponParticleControlPoint` and `UpdateFlameParticleControlPoint` (`tf_flame.cpp:892-953`): point 0 moving as the newest point
    /// does, and each point as its own.
    /// </summary>
    /// <param name="flame">The manager.</param>
    /// <returns>The points.</returns>
    public static ParticlePoints PointsOf(ClientFlameManager flame)
    {
        IReadOnlyList<FlamePoint> points = flame.Points();
        Vector3 newest = points.Count == 0 ? Vector3.Zero : points[^1].Velocity;

        return new ParticlePoints(
            flame.Target,
            [
                (0, Vector3.Zero, new CarriedPoint(newest, MuzzleRadius, 1f)),
                .. points.Select(static point =>
                    (point.Point + 1, point.At, new CarriedPoint(point.Velocity, point.Radius, point.Density, point.Life))),
            ]);
    }

    private int Place(int tick) => ((tick % _slots.Length) + _slots.Length) % _slots.Length;
}
