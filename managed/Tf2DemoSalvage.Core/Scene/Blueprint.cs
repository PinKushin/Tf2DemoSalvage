using System;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a blueprint's trace met.</summary>
/// <param name="Fraction">`trace.fraction`.</param>
/// <param name="StartSolid">`trace.startsolid`.</param>
/// <param name="NormalZ">`trace.plane.normal.z`.</param>
/// <param name="Train">Whether it is a `func_tracktrain`.</param>
public readonly record struct BlueprintHit(float Fraction, bool StartSolid = false, float NormalZ = 1f, bool Train = false);

/// <summary>`UTIL_TraceHull` for a blueprint, of `COLLISION_GROUP_PLAYER_MOVEMENT`.</summary>
/// <param name="from">The start.</param>
/// <param name="to">The end.</param>
/// <param name="mins">The hull's low corner.</param>
/// <param name="maxs">Its high corner.</param>
/// <param name="others">`MASK_SOLID`, which players and buildings stop too, and not `MASK_PLAYERSOLID_BRUSHONLY`.</param>
/// <returns>What was met.</returns>
public delegate BlueprintHit BlueprintTrace(Vector3 from, Vector3 to, Vector3 mins, Vector3 maxs, bool others);

/// <summary>Where the client itself puts a building that is being placed (`baseobject_shared.cpp:509-750`, B1370). The server sends no place for one.</summary>
/// <remarks>
/// <code>
/// yaw       the builder's EyeAngles().y, and the turn of his alt-fire on the building alone
/// distance  the box's radius and the player's, each the length of its half sides, and 4
/// ground    from the top of both boxes down to the bottom, eight tries, each a step lower, until the box fits over what the sweep met
/// corners   each within 32 of ground no steeper than 0.65
/// else      where the box would be, in the air, and it may not stand there
/// </code>
/// </remarks>
public static class Blueprint
{
    /// <summary>`TF_OBJ_GROUND_CLEARANCE` (`baseobject_shared.h:34`).</summary>
    private const float Clearance = 32f;

    private const float Steepest = 0.65f;
    private const int Tries = 8;

    /// <summary>`CalculatePlacementPos`.</summary>
    /// <param name="center">The builder's `WorldSpaceCenter()`.</param>
    /// <param name="player">Half his box.</param>
    /// <param name="yaw">His `EyeAngles().y`.</param>
    /// <param name="mins">`m_vecBuildMins`.</param>
    /// <param name="maxs">`m_vecBuildMaxs`.</param>
    /// <param name="trace">What to trace against.</param>
    /// <returns>`m_vecBuildOrigin`, and whether there is ground for it.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="trace"/> is null.</exception>
    public static (Vector3 Origin, bool Stands) Place(Vector3 center, Vector3 player, float yaw, Vector3 mins, Vector3 maxs, BlueprintTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        (float sin, float cos) = MathF.SinCos(float.DegreesToRadians(yaw));
        Vector2 radius = new(MathF.Max(MathF.Abs(mins.X), MathF.Abs(maxs.X)), MathF.Max(MathF.Abs(mins.Y), MathF.Abs(maxs.Y)));
        float distance = radius.Length() + new Vector2(player.X, player.Y).Length() + 4f;
        Vector3 at = center + (new Vector3(cos, sin, 0f) * distance);
        Vector3 size = maxs - mins, half = size * 0.5f, flat = half with { Z = 0f };
        Vector3 nowhere = at - half - mins;

        float top = center.Z + player.Z + size.Z, bottom = center.Z - player.Z - size.Z;
        float step = (bottom - top) / (Tries - 1);
        float ground = 0f;
        BlueprintHit met = default;
        bool fits = false;

        for (int attempt = 0; attempt < Tries && !fits; attempt++)
        {
            met = trace(at with { Z = top }, at with { Z = bottom }, -flat, flat, false);
            ground = top + ((bottom - top) * met.Fraction);

            if (met.Fraction >= 1f)
            {
                return (nowhere, false);
            }

            fits = top - ground > size.Z && !met.StartSolid;
            top += fits ? 0f : step;
        }

        if (!fits)
        {
            return (nowhere, false);
        }

        if (met.Train)
        {
            return (at, false);
        }

        Vector3 under = at with { Z = ground };

        for (int corner = 0; corner < 4; corner++)
        {
            if (!Holds(under + new Vector3(corner is 0 or 3 ? -half.X : half.X, corner is 0 or 2 ? -half.Y : half.Y, 2f), trace))
            {
                return (nowhere, false);
            }
        }

        return ((at - half) with { Z = ground } - mins, true);
    }

    /// <summary>`VerifyCorner` (:643): from 2 over the ground to 30 under it.</summary>
    private static bool Holds(Vector3 from, BlueprintTrace trace)
    {
        BlueprintHit met = trace(from, from - new Vector3(0f, 0f, Clearance), Vector3.Zero, Vector3.Zero, false);

        return !met.StartSolid && met.Fraction < 1f && met.NormalZ >= Steepest;
    }

    /// <summary>`IsPlacementPosValid` past the ground (:674-738) but for the buildings near it, which the list knows: it fits there, and its builder sees it.</summary>
    /// <param name="origin">`m_vecBuildOrigin`.</param>
    /// <param name="eye">The builder's `EyePosition()`.</param>
    /// <param name="mins">The building's own low corner.</param>
    /// <param name="maxs">Its high corner.</param>
    /// <param name="height">`m_vecBuildMaxs[2]`.</param>
    /// <param name="trace">What to trace against.</param>
    /// <returns>Whether it may stand there.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="trace"/> is null.</exception>
    public static bool Fits(Vector3 origin, Vector3 eye, Vector3 mins, Vector3 maxs, float height, BlueprintTrace trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        Vector3 small = new(2f);

        return trace(origin, origin, mins, maxs, true) is { StartSolid: false, Fraction: >= 1f } &&
            trace(eye, origin + new Vector3(0f, 0f, height * 0.5f), -small, small, false).Fraction >= 1f;
    }

    /// <summary>`UpdateDesiredBuildRotation` (:744): a quarter turn for each alt-fire, at 250 degrees a second.</summary>
    /// <param name="turn">`m_flCurrentBuildRotation`.</param>
    /// <param name="turns">`m_iDesiredBuildRotations`.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <returns>The turn now, by `ApproachAngle` (`mathlib_base.cpp:3448`): the shorter way round.</returns>
    public static float Turn(float turn, int turns, float frameTime)
    {
        float target = WholeTurn(90f * turns), now = WholeTurn(turn), left = target - now, most = TurnSpeed * frameTime;

        if (MathF.Abs(left) > 180f)
        {
            left -= MathF.CopySign(360f, left);
        }

        return MathF.Abs(left) > most ? now + MathF.CopySign(most, left) : target;
    }

    /// <summary>`tf_obj_build_rotation_speed` (:27), which no server sets.</summary>
    private const float TurnSpeed = 250f;

    private static float WholeTurn(float angle) => ((angle % 360f) + 360f) % 360f;
}
