using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>`UTIL_TraceRay` of a flame's point through a level (`tf_point_manager.cpp:323-328`, B1023).</summary>
/// <remarks>
/// Under `COLLISION_GROUP_DEBRIS`, which `CGameRules::ShouldCollide` (`gamerules.cpp:676-717`) lets meet an entity of `COLLISION_GROUP_NONE` or
/// `COLLISION_GROUP_PUSHAWAY` alone: a door, a cart, a solid prop. No player, building, projectile or dropped weapon is in either.
/// </remarks>
public static class FlameTraces
{
    /// <summary>`COLLISION_GROUP_NONE` and `COLLISION_GROUP_PUSHAWAY` (`const.h:398-424`).</summary>
    private const int Ungrouped = 0, PushAway = 17;

    /// <summary>`CTraceFilterSimple( the manager, … )`, which owns nothing solid.</summary>
    private const int Nobody = -1;

    /// <summary>The trace, against the level and the solid entities as the host has them now.</summary>
    /// <param name="at">What to trace against.</param>
    /// <param name="host">The host.</param>
    /// <returns>From, to and half extent, to what was met, or null for nothing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Func<Vector3, Vector3, float, FlameHit?> Through(ShotWorld at, DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(host);

        return Through(at, DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing, BulletSolids.Standing(host));
    }

    /// <summary>
    /// The taunt camera's traces (B1042): the world, its static props and its brush entities, and no other entity.
    /// </summary>
    /// <param name="level">What to trace against.</param>
    /// <param name="host">The host.</param>
    /// <returns>The trace.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// The one's mask is `MASK_SOLID_BRUSHONLY` (`c_tf_player.cpp:5773`) and `PositionCamera`'s `MASK_SOLID &amp; ~CONTENTS_MONSTER`
    /// (`cam_thirdperson.cpp:166`), the same bits, and `StandardFilterRules` (`util_shared.cpp:252-257`) refuses every entity that is no brush
    /// model where a mask lacks `CONTENTS_MONSTER`. So a player, a building, a cart or a solid prop stops neither. Their collision groups
    /// differ, which only a brush entity in a group of its own would show; the traces here know no group.
    /// </remarks>
    public static TauntCameraTrace ForCamera(MapLevel level, DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(host);

        return ForCamera(level, DemoMoments.DoorsOf(host, level.BrushModels).Standing);
    }

    /// <summary>The same, over brush entities a test can supply.</summary>
    internal static TauntCameraTrace ForCamera(MapLevel level, IReadOnlyList<SolidBrush> doors) =>
        (from, to, half) => level.TraceHull(
            (from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (-half, -half, -half), (half, half, half), BspLeafTree.MaskSolid, doors)?.Fraction ?? 1f;

    /// <summary>The same as <see cref="Through(ShotWorld, DemoHost)"/>, over solid entities a test can supply.</summary>
    internal static Func<Vector3, Vector3, float, FlameHit?> Through(ShotWorld at, IReadOnlyList<SolidBrush> doors, IReadOnlyList<SceneProp> props)
    {
        List<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids =
            [.. BulletSolids.Of(props, Nobody, spared: null).Where(static solid => solid.Prop.Collision?.CollisionGroup is Ungrouped or PushAway)];

        return (from, to, half) =>
        {
            Vector3 extents = new(half);
            FlameHit? nearest = at.Level.TraceHull(
                (from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (-half, -half, -half), (half, half, half), BspLeafTree.MaskSolid, doors) is { } world &&
                (world.StartSolid || world.Fraction < 1f)
                    ? new FlameHit(world.Fraction, world.StartSolid, new Vector3(world.Normal.X, world.Normal.Y, world.Normal.Z))
                    : null;

            foreach ((SceneProp prop, Vector3 min, Vector3 max) in solids)
            {
                if (nearest is { StartSolid: true })
                {
                    break;
                }

                FlameHit? met = Box(from, to, min - extents, max + extents);
                if (met is not null && BulletSolids.ByItsCollide(prop.Collision))
                {
                    met = ClientShots.Against(at, prop, from, to, extents) is { } hit ? new FlameHit(hit.Fraction, hit.Fraction <= 0f, hit.Normal) : null;
                }

                if (met is { } one && (nearest is not { } held || one.StartSolid || one.Fraction < held.Fraction))
                {
                    nearest = one;
                }
            }

            return nearest;
        };
    }

    /// <summary>`IntersectRayWithBox`: where a line enters a box, and by which face; null where it does not.</summary>
    private static FlameHit? Box(Vector3 from, Vector3 to, Vector3 min, Vector3 max)
    {
        float enters = -1f, leaves = 1f;
        Vector3 face = Vector3.Zero;

        for (int axis = 0; axis < 3; axis++)
        {
            float moves = to[axis] - from[axis];
            if (moves is 0f)
            {
                if (from[axis] <= min[axis] || from[axis] >= max[axis])
                {
                    return null;
                }

                continue;
            }

            float near = ((moves > 0f ? min[axis] : max[axis]) - from[axis]) / moves;
            float far = ((moves > 0f ? max[axis] : min[axis]) - from[axis]) / moves;
            if (near > enters)
            {
                enters = near;
                face = Vector3.Zero;
                face[axis] = moves > 0f ? -1f : 1f;
            }

            leaves = MathF.Min(leaves, far);
        }

        if (enters >= leaves || leaves <= 0f)
        {
            return null;
        }

        return enters < 0f ? new FlameHit(0f, StartSolid: true, Vector3.Zero) : new FlameHit(enters, StartSolid: false, face);
    }
}
