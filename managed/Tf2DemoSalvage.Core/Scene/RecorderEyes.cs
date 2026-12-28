using System;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A view as `CalcView` leaves it.</summary>
/// <param name="Origin">`eyeOrigin`.</param>
/// <param name="Angles">`eyeAngles`.</param>
public readonly record struct EyeView(Vector3 Origin, (float Pitch, float Yaw, float Roll) Angles);

/// <summary>What `CBasePlayer::CalcPlayerView` reads of the local player and the server's settings this frame.</summary>
/// <param name="Origin">`GetAbsOrigin()`.</param>
/// <param name="LocalZ">`GetLocalOrigin().z`, which the stairs are smoothed by.</param>
/// <param name="ViewOffsetZ">`GetViewOffset().z`.</param>
/// <param name="EyeAngles">`EyeAngles()`.</param>
public readonly record struct RecorderEyesInput(Vector3 Origin, float LocalZ, float ViewOffsetZ, (float Pitch, float Yaw, float Roll) EyeAngles)
{
    /// <summary>`m_Local.m_vecPunchAngle`.</summary>
    public Vector3 PunchAngle { get; init; }

    /// <summary>`GetAbsAngles()`.</summary>
    public (float Pitch, float Yaw, float Roll) AbsAngles { get; init; }

    /// <summary>`GetAbsVelocity()`.</summary>
    public Vector3 AbsVelocity { get; init; }

    /// <summary>`GetMoveType() == MOVETYPE_NOCLIP`.</summary>
    public bool NoClip { get; init; }

    /// <summary>`GetGroundEntity()` is there and of `MOVETYPE_NONE`.</summary>
    public bool StandsStill { get; init; }

    /// <summary>`smoothstairs`.</summary>
    public bool SmoothStairs { get; init; } = true;

    /// <summary>`sv_rollangle`, 0 unless a server says otherwise.</summary>
    public float RollAngle { get; init; }

    /// <summary>`sv_rollspeed`.</summary>
    public float RollSpeed { get; init; } = 200f;

    /// <summary>`gpGlobals->curtime`.</summary>
    public float CurTime { get; init; }

    /// <summary>`gpGlobals->frametime`.</summary>
    public float FrameTime { get; init; }
}

/// <summary>`CBasePlayer::CalcPlayerView`.</summary>
public sealed class RecorderEyes
{
    /// <summary>`vieweffects`.</summary>
    public ScreenShakes Shakes { get; } = new();

    /// <summary>`m_flOldPlayerZ` and `m_flOldPlayerViewOffsetZ`.</summary>
    private float _oldZ, _oldViewOffsetZ;

    /// <summary>`CalcPlayerView` (`baseplayer_shared.cpp:1582-1642`).</summary>
    /// <param name="input">What it reads.</param>
    /// <returns>The view.</returns>
    /// <remarks>`GetPredictionErrorSmoothingVector` adds nothing while a demo plays (`c_baseplayer.cpp:2718-2722`).</remarks>
    public EyeView CalcPlayerView(in RecorderEyesInput input)
    {
        Vector3 origin = input.Origin + new Vector3(0f, 0f, input.ViewOffsetZ + SmoothViewOnStairs(input));
        Shakes.Calc(input.CurTime, input.FrameTime);

        (float pitch, float yaw, float roll) = input.EyeAngles;
        Vector3 punch = input.PunchAngle;
        return new EyeView(
            origin + Shakes.Offset, (pitch + punch.X, yaw + punch.Y, roll + (input.NoClip ? 0f : CalcRoll(input)) + punch.Z + Shakes.Angle));
    }

    /// <summary>`SmoothViewOnStairs` (`:1446-1498`): how far his eyes are still behind his feet.</summary>
    private float SmoothViewOnStairs(in RecorderEyesInput input)
    {
        const float Speed = 150f, Step = 18f;

        float z = input.LocalZ;
#pragma warning disable S1244 // Valve's own exact compares (`:1454-1456`).
        bool steps = input.StandsStill && z != _oldZ && input.SmoothStairs && _oldViewOffsetZ == input.ViewOffsetZ;
#pragma warning restore S1244
        if (!steps)
        {
            (_oldZ, _oldViewOffsetZ) = (z, input.ViewOffsetZ);
            return 0f;
        }

        float climbed = MathF.Max(input.FrameTime, 0f) * Speed;
        _oldZ = z > _oldZ ? MathF.Max(MathF.Min(_oldZ + climbed, z), z - Step) : MathF.Min(MathF.Max(_oldZ - climbed, z), z + Step);
        return _oldZ - z;
    }

    /// <summary>`CalcRoll` (`:1727-1754`).</summary>
    private static float CalcRoll(in RecorderEyesInput input)
    {
        const float Radians = MathF.PI / 180f;
        (float sp, float cp) = MathF.SinCos(input.AbsAngles.Pitch * Radians);
        (float sy, float cy) = MathF.SinCos(input.AbsAngles.Yaw * Radians);
        (float sr, float cr) = MathF.SinCos(input.AbsAngles.Roll * Radians);
        Vector3 right = new((-sr * sp * cy) + (cr * sy), (-sr * sp * sy) - (cr * cy), -sr * cp);

        float side = Vector3.Dot(input.AbsVelocity, right);
        float share = MathF.Abs(side) < input.RollSpeed ? MathF.Abs(side) / input.RollSpeed : 1f;
        return input.RollAngle * share * (side < 0f ? -1f : 1f);
    }
}
