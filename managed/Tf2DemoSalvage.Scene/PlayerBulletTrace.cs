using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Scene;

/// <summary>A player a bullet could strike: alive, not dormant, not the shooter.</summary>
/// <param name="Entity">Their entity index.</param>
/// <param name="Origin">`GetAbsOrigin()`, at their feet.</param>
/// <param name="Ducked">`FL_DUCKING`, which lowers their collision hull and so their `WorldSpaceCenter`.</param>
public readonly record struct BulletTarget(int Entity, Vector3 Origin, bool Ducked)
{
    /// <summary>`GetModelScale()`, by which every one of his boxes is scaled (`collisionproperty.cpp:713-725`, `:1204-1215`).</summary>
    public float Scale { get; init; } = 1f;
}

/// <summary>Where a bullet stops once players are counted — TF2's <c>UTIL_PlayerBulletTrace</c> (B415).</summary>
/// <remarks>
/// `tf_player_shared.cpp:10240`, in its own order:
///
/// <code>
/// UTIL_TraceLine( start, end, mask | CONTENTS_HITBOX, filter, trace );
/// if ( !trace-&gt;startsolid &amp;&amp; !trace-&gt;DidHitNonWorldEntity() )
/// {
///     UTIL_ClipTraceToPlayers( start, end + dir * 40, mask | CONTENTS_HITBOX, filter, &amp;playerClipTrace );
///     if ( playerClipTrace.m_pEnt )
///         validation: UTIL_TraceLine( hit, ( origin.x, origin.y, hit.z ), mask, only that player )
///         if ( validation.m_pEnt == playerClipTrace.m_pEnt )  trace = playerClipTrace;
/// }
/// </code>
///
/// **The first trace's entity pass only reaches players the spatial partition finds along the ray CLIPPED to the
/// world**, and a TF2 player's partition box is the standing hull whatever their stance —
/// `SetSurroundingBoundsType( USE_SPECIFIED_BOUNDS, VEC_HULL_MIN, VEC_HULL_MAX )`, `tf_player.cpp:3743`, "helps with
/// parts of the hitboxes that extend out of the crouching hitbox". A hitbox outside that box is reached only by the
/// second pass, which is the whole of Josh's fix: *"It's unfair if a player is poking through a thin wall and gets
/// shot!"*
///
/// **`UTIL_ClipTraceToPlayers` compares fractions of two different rays**: the candidate's is along the ray extended
/// by 40 units and the trace it must beat is along the original. Reproduced as Valve has it.
///
/// **A world trace here answers a fraction and no entity**, so the validation is decided by geometry: it succeeds
/// when the world lets it reach the player's collision hull, which is the first thing a trace towards their origin
/// meets. *Interpolated:* that nothing else — a building, a prop — stands between; the world sweep sees neither.
/// </remarks>
public static class PlayerBulletTrace
{
    /// <summary>`rayExtension`, how far past the end the player pass looks.</summary>
    private const float Extension = 40f;

    /// <summary>`maxRange` in `UTIL_ClipTraceToPlayers`.</summary>
    private const float MaximumRange = 60f;

    /// <summary>`VEC_HULL_MIN` / `MAX` for TF2, and the ducked top — `g_TFViewVectors`.</summary>
    private static readonly Vector3 HullMin = new(-24f, -24f, 0f);
    private static readonly Vector3 HullMax = new(24f, 24f, 82f);
    private static readonly Vector3 DuckHullMax = new(24f, 24f, 62f);

    /// <summary>Where the bullet stops, and whom it struck.</summary>
    /// <param name="start">`vecStart`, the bullet's origin.</param>
    /// <param name="end">`vecEnd`, the origin plus the whole range.</param>
    /// <param name="worldFraction">How far along start→end the world let it get.</param>
    /// <param name="players">Everyone it could strike.</param>
    /// <param name="hitboxes">A player's posed hitboxes against a ray (start, delta): the fraction, or null.</param>
    /// <param name="world">The world alone between two points: the fraction, 1 when clear.</param>
    /// <param name="hitEntity">
    /// Whether what stopped the world trace was an entity, such as a door: `DidHitNonWorldEntity()`, after which the
    /// extended pass is not run.
    /// </param>
    /// <returns>`trace.endpos`, and the player struck or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (Vector3 End, int? Struck) Clip(
        Vector3 start,
        Vector3 end,
        float worldFraction,
        IReadOnlyList<BulletTarget> players,
        Func<int, Vector3, Vector3, float?> hitboxes,
        Func<Vector3, Vector3, float> world,
        bool hitEntity = false)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(hitboxes);
        ArgumentNullException.ThrowIfNull(world);

        Vector3 delta = end - start;
        Vector3 clipped = start + (delta * worldFraction);

        float best = worldFraction;
        int? struck = null;

        // The main trace: players whose partition box the world-clipped ray reaches, by their hitboxes.
        foreach (BulletTarget player in players)
        {
            // "Bloat a little bit" (`collisionproperty.cpp:1424-1431`): the partition holds the box a unit wider all round.
            if (SegmentHitsBox(
                    start, clipped, player.Origin + Bottom(player) - BulletSolids.Bloat,
                    player.Origin + (HullMax * player.Scale) + BulletSolids.Bloat) is not null &&
                ClipRayToEntity(player, start, delta, hitboxes) is { } fraction && fraction < best)
            {
                best = fraction;
                struck = player.Entity;
            }
        }

        if (struck is not null)
        {
            return (start + (delta * best), struck);
        }

        if (hitEntity)
        {
            return (clipped, null);
        }

        // `UTIL_ClipTraceToPlayers`, down a ray 40 units longer.
        Vector3 direction = Vector3.Normalize(delta);
        Vector3 extendedEnd = end + (direction * Extension);
        Vector3 extended = extendedEnd - start;

        float smallest = worldFraction;
        BulletTarget? chosen = null;

        foreach (BulletTarget player in players)
        {
            float range = DistanceToRay(Centre(player), start, extendedEnd);

            if (range < 0f || range > MaximumRange)
            {
                continue;
            }

            if (ClipRayToEntity(player, start, extended, hitboxes) is { } fraction && fraction < smallest)
            {
                smallest = fraction;
                chosen = player;
            }
        }

        if (chosen is not { } target)
        {
            return (clipped, null);
        }

        Vector3 hit = start + (extended * smallest);
        Vector3 towards = new(target.Origin.X, target.Origin.Y, hit.Z);

        float reachesPlayer = SegmentHitsBox(hit, towards, target.Origin + Bottom(target), target.Origin + Top(target)) ?? 1f;

        return world(hit, towards) >= reachesPlayer ? (hit, target.Entity) : (clipped, null);
    }

    /// <summary>
    /// `CEngineTrace::ClipRayToEntity` against a player with a hitbox mask: his hitboxes, and his collision box only when
    /// they could not be tested — engine.dll `ClipRayToCollideable` (`0x18018f510`) falls through to the `SOLID_BBOX` clip
    /// (`0x1801905e0`) only when `ClipRayToHitboxes` (`0x180190a40`) returns false, which a line against a model with
    /// hitboxes never does. A MISS is a full-length answer, 1 or more.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="start">`ray.m_Start`.</param>
    /// <param name="delta">`ray.m_Delta`.</param>
    /// <param name="hitboxes">His posed hitboxes against the ray: the fraction, 1 or more for a miss, or null when they
    /// could not be tested — a player no pass posed, for whom the box stands in (*interpolated*).</param>
    /// <returns>The fraction the ray stops at, or null when it misses both.</returns>
    public static float? ClipRayToEntity(
        BulletTarget player, Vector3 start, Vector3 delta, Func<int, Vector3, Vector3, float?> hitboxes)
    {
        ArgumentNullException.ThrowIfNull(hitboxes);

        return hitboxes(player.Entity, start, delta) ??
               SegmentHitsBox(start, start + delta, player.Origin + Bottom(player), player.Origin + Top(player));
    }

    /// <summary>A segment against a player's collision hull — what `MASK_SOLID` stops on for a player.</summary>
    /// <param name="player">The player.</param>
    /// <param name="start">The segment's start.</param>
    /// <param name="end">The segment's end.</param>
    /// <param name="extents">Half the size of a box swept along it, centred; zero for a line.</param>
    /// <returns>The fraction the segment enters the hull at, 0 from inside, or null when it misses.</returns>
    public static float? ClipRayToHull(BulletTarget player, Vector3 start, Vector3 end, Vector3 extents = default) =>
        SegmentHitsBox(start, end, player.Origin + Bottom(player) - extents, player.Origin + Top(player) + extents);

    /// <summary>The top of a player's collision hull, ducked or not.</summary>
    private static Vector3 Top(BulletTarget player) => (player.Ducked ? DuckHullMax : HullMax) * player.Scale;

    /// <summary>Its bottom.</summary>
    private static Vector3 Bottom(BulletTarget player) => HullMin * player.Scale;

    /// <summary>`WorldSpaceCenter()`: the middle of the collision hull.</summary>
    private static Vector3 Centre(BulletTarget player) => player.Origin + ((Bottom(player) + Top(player)) * 0.5f);

    /// <summary>`DistanceToRay` (`util_shared.h:399`): the distance to the segment, negated past either end.</summary>
    private static float DistanceToRay(Vector3 position, Vector3 rayStart, Vector3 rayEnd)
    {
        Vector3 to = position - rayStart;
        Vector3 direction = rayEnd - rayStart;
        float length = direction.Length();

        direction /= length;

        float along = Vector3.Dot(direction, to);

        if (along < 0f)
        {
            return -(position - rayStart).Length();
        }

        if (along > length)
        {
            return -(position - rayEnd).Length();
        }

        return (position - (rayStart + (direction * along))).Length();
    }

    /// <summary>Where a segment enters an axis-aligned box, as a fraction of it; 0 from inside; null when it misses.</summary>
    internal static float? SegmentHitsBox(Vector3 from, Vector3 to, Vector3 min, Vector3 max) => EnterBox(from, to, min, max)?.Fraction;

    /// <summary>Where a segment enters an axis-aligned box, and by which face.</summary>
    /// <param name="from">The segment's start.</param>
    /// <param name="to">Its end.</param>
    /// <param name="min">The box's low corner.</param>
    /// <param name="max">Its high corner.</param>
    /// <returns>The fraction and the face's normal, 0 and zero from inside; null when it misses.</returns>
    public static (float Fraction, Vector3 Normal)? EnterBox(Vector3 from, Vector3 to, Vector3 min, Vector3 max)
    {
        Vector3 delta = to - from;
        float enter = 0f;
        float leave = 1f;
        Vector3 normal = Vector3.Zero;

        for (int axis = 0; axis < 3; axis++)
        {
            float origin = At(from, axis);
            float step = At(delta, axis);
            float low = At(min, axis);
            float high = At(max, axis);

            if (step == 0f)
            {
                if (origin < low || origin > high)
                {
                    return null;
                }

                continue;
            }

            float first = (low - origin) / step;
            float second = (high - origin) / step;

            if (MathF.Min(first, second) > enter)
            {
                enter = MathF.Min(first, second);
                normal = Vector3.Zero;
                normal[axis] = step > 0f ? -1f : 1f;
            }

            leave = MathF.Min(leave, MathF.Max(first, second));
        }

        return enter <= leave ? (enter, normal) : null;
    }

    private static float At(Vector3 v, int axis) => axis switch { 0 => v.X, 1 => v.Y, _ => v.Z };
}
