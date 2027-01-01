using System;
using System.Collections.Generic;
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

        return Through(at, DemoMoments.DoorsOf(host, at.Level.BrushModels).MetByDebris, BulletSolids.Standing(host));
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
    /// model where a mask lacks `CONTENTS_MONSTER`. So a player, a building or a solid prop stops neither. The first is of
    /// `COLLISION_GROUP_DEBRIS`, which a door of a group of its own passes, and `PositionCamera`'s of `COLLISION_GROUP_NONE`.
    /// </remarks>
    public static TauntCameraTrace ForCamera(MapLevel level, DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(host);

        SolidBrushEntities brushes = DemoMoments.DoorsOf(host, level.BrushModels);
        return ForCamera(level, brushes.Standing, brushes.MetByDebris);
    }

    /// <summary>The same, over brush entities a test can supply.</summary>
    internal static TauntCameraTrace ForCamera(MapLevel level, IReadOnlyList<SolidBrush> standing, IReadOnlyList<SolidBrush> metByDebris) =>
        (from, to, half, debris) => level.TraceHull(
            (from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (-half, -half, -half), (half, half, half), BspLeafTree.MaskSolid, debris ? metByDebris : standing)?.Fraction ?? 1f;

    /// <summary>The same as <see cref="Through(ShotWorld, DemoHost)"/>, over solid entities a test can supply.</summary>
    internal static Func<Vector3, Vector3, float, FlameHit?> Through(ShotWorld at, IReadOnlyList<SolidBrush> doors, IReadOnlyList<SceneProp> props)
    {
        List<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids =
            [.. BulletSolids.MetByDebris(BulletSolids.Of(props, Nobody, spared: null))];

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
                    // No normal is a start inside; a hit nearer than the trace's epsilon is at 0 too, and has one (B1390).
                    met = ClientShots.Against(at, prop, from, to, extents) is { } hit ? new FlameHit(hit.Fraction, hit.Normal == Vector3.Zero, hit.Normal) : null;
                }

                if (met is { } one && (nearest is not { } held || one.StartSolid || one.Fraction < held.Fraction))
                {
                    nearest = one;
                }
            }

            return nearest;
        };
    }

    /// <summary>
    /// `trace.startsolid` of a hull that goes nowhere: `C_TFPlayer::DropWearable`'s "Check that the entity wouldn't be spawned in a wall"
    /// (`c_tf_player.cpp:7564-7575`, B1008), `MASK_SOLID` of `COLLISION_GROUP_NONE` past every player.
    /// </summary>
    /// <param name="at">What to trace against.</param>
    /// <param name="host">The host, whose players are in no list asked here.</param>
    /// <param name="owner">`this`, whom and whose own things the filter passes over.</param>
    /// <param name="position">Where the hull stands.</param>
    /// <param name="mins">Its low corner from there.</param>
    /// <param name="maxs">Its high corner.</param>
    /// <returns>Whether something solid is in it.</returns>
    internal static bool InSolid(ShotWorld at, DemoHost host, int owner, Vector3 position, Vector3 mins, Vector3 maxs) =>
        InSolid(at, DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing, BulletSolids.Of(BulletSolids.Standing(host), owner, spared: null), position, mins, maxs);

    /// <summary>The same, over solid entities a test can supply.</summary>
    internal static bool InSolid(
        ShotWorld at, IReadOnlyList<SolidBrush> doors, IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids, Vector3 position, Vector3 mins, Vector3 maxs)
    {
        (float X, float Y, float Z) stands = (position.X, position.Y, position.Z);
        if (at.Level.TraceHull(stands, stands, (mins.X, mins.Y, mins.Z), (maxs.X, maxs.Y, maxs.Z), BspLeafTree.MaskSolid, doors) is { } world &&
            (world.StartSolid || world.AllSolid || world.Fraction < 1f))
        {
            return true;
        }

        Vector3 centre = position + ((mins + maxs) * 0.5f), extents = (maxs - mins) * 0.5f;
        foreach ((SceneProp prop, Vector3 min, Vector3 max) in solids)
        {
            if (Box(centre, centre, min - extents, max + extents) is not null &&
                (!BulletSolids.ByItsCollide(prop.Collision) || ClientShots.Against(at, prop, centre, centre, extents) is not null))
            {
                return true;
            }
        }

        return false;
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
