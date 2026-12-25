using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a melee swing's trace met.</summary>
/// <param name="End">`trace.endpos`: a box's centre where the box stopped.</param>
/// <param name="Reach">Where the trace that met it would have ended.</param>
/// <param name="Player">The player struck, or null.</param>
/// <param name="Solid">The other entity struck, or null.</param>
/// <param name="World">The world's own trace, which stands when neither is struck; a brush entity and a static prop are among it.</param>
/// <param name="Normal">`trace.plane.normal`; zero for a player, whose impact reads none.</param>
public sealed record MeleeHit(Vector3 End, Vector3 Reach, int? Player, SceneProp? Solid, BspTrace World, Vector3 Normal)
{
    /// <summary>`!pHit || pHit->IsBSPModel()`: the world, a static prop, which answers as the world, or a brush entity.</summary>
    public bool IsBrush => Player is null && Solid is null;
}

/// <summary>`CTFWeaponBaseMelee::DoSwingTraceInternal` (`tf_weaponbase_melee.cpp:392-538`) for one target (B945).</summary>
public static class MeleeSwing
{
    /// <summary>`VEC_DUCK_HULL_MIN` and `VEC_DUCK_HULL_MAX`, which <see cref="Intersection"/> is handed.</summary>
    private static readonly Vector3 HullMin = new(-24f, -24f, 0f);
    private static readonly Vector3 HullMax = new(24f, 24f, 62f);

    /// <summary>A line first, then a cube along it; a cube the world stopped looks for the surface with lines.</summary>
    /// <param name="start">`vecSwingStart`.</param>
    /// <param name="end">`vecSwingEnd`.</param>
    /// <param name="halfExtent">Half the cube's side.</param>
    /// <param name="swing">The swing's own trace from, to and half a box's size: what it met, or null.</param>
    /// <param name="any">`FindHullIntersection`'s, whose filter passes over him alone.</param>
    /// <returns>What it struck, or null.</returns>
    /// <exception cref="ArgumentNullException">A trace is null.</exception>
    public static MeleeHit? Strike(
        Vector3 start,
        Vector3 end,
        float halfExtent,
        Func<Vector3, Vector3, Vector3, MeleeHit?> swing,
        Func<Vector3, Vector3, Vector3, MeleeHit?> any)
    {
        ArgumentNullException.ThrowIfNull(swing);
        ArgumentNullException.ThrowIfNull(any);

        if (swing(start, end, Vector3.Zero) is { } line)
        {
            return line;
        }

        MeleeHit? box = swing(start, end, new Vector3(halfExtent));
        return box is { IsBrush: true } ? Intersection(start, box, any) : box;
    }

    /// <summary>
    /// `FindHullIntersection` (`tf_weaponbase.cpp:113-153`): a line twice as far, else the nearest of eight to the corners of a ducked
    /// player's box about that end. The box's own hit stands when none meets anything.
    /// </summary>
    private static MeleeHit Intersection(Vector3 start, MeleeHit box, Func<Vector3, Vector3, Vector3, MeleeHit?> any)
    {
        Vector3 end = start + ((box.End - start) * 2f);
        if (any(start, end, Vector3.Zero) is { } straight)
        {
            return straight;
        }

        MeleeHit nearest = box;
        float distance = 1e6f;
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 to = end + new Vector3(
                (corner & 4) == 0 ? HullMin.X : HullMax.X, (corner & 2) == 0 ? HullMin.Y : HullMax.Y, (corner & 1) == 0 ? HullMin.Z : HullMax.Z);
            if (any(start, to, Vector3.Zero) is { } met && (met.End - start).Length() is float away && away < distance)
            {
                (nearest, distance) = (met, away);
            }
        }

        return nearest;
    }
}
