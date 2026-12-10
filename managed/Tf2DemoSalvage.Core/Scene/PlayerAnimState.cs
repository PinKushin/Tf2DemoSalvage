using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// `CTFPlayerAnimState` on the client, stepped once per drawn frame (D283 step 6, group A players, step 2): held by the
/// player's <see cref="ClientEntity"/>, so a checkpoint copies it, and run by
/// <see cref="ClientEntityList.UpdateClientSideAnimations"/> before the base's latch and `FrameAdvance`, as
/// `C_TFPlayer::UpdateClientSideAnimation` runs it (`c_tf_player.cpp:4275-4303`).
/// </summary>
/// <remarks>
/// **Ported so far**: the feet, aim and movement pose parameters of `CTFPlayerAnimState::Update`
/// (`tf_playeranimstate.cpp:325-501`) for a player neither taunting nor in a kart, and `ShouldUpdateAnimState`.
/// **Not yet**: `ComputeSequences` (the main sequence and the gestures), the weapon's player pose parameters
/// (`:392-417`), the taunt's and the kart's pose parameters (`:425-486`), the match-summary stage's forced yaw (`:487-491`),
/// and the "robot2" sequence key that makes the legs eight-way (`multiplayer_animstate.cpp:1537-1551`).
/// </remarks>
public sealed class PlayerAnimState
{
    /// <summary>`EF_NODRAW`.</summary>
    private const int NoDraw = 0x020;

    /// <summary>`MOVING_MINIMUM_SPEED` (`multiplayer_animstate.cpp:33`).</summary>
    private const float MovingMinimumSpeed = 0.5f;

    /// <summary>`m_flEyeYaw`.</summary>
    public float EyeYaw { get; private set; }

    /// <summary>`m_flEyePitch`.</summary>
    public float EyePitch { get; private set; }

    /// <summary>`m_flGoalFeetYaw` and `m_flCurrentFeetYaw` (<see cref="FeetYaw"/>).</summary>
    public FeetYaw Feet { get; private set; }

    /// <summary>`m_PoseParameterData.m_flEstimateYaw`.</summary>
    public float EstimateYaw { get; private set; }

    /// <summary>`m_angRender[YAW]`: the yaw the body is drawn at.</summary>
    public float RenderYaw { get; private set; }

    /// <summary>`m_bForceAimYaw`.</summary>
    private bool _forceAimYaw;

    /// <summary>`m_PoseParameterData`'s indices, looked up once (`SetupPoseParameters`, `multiplayer_animstate.cpp:1400-1442`).</summary>
    private (int MoveX, int MoveY, int AimPitch, int AimYaw)? _indices;

    /// <summary>`CTFPlayerAnimState::Update( eyeYaw, eyePitch )` as far as it is ported.</summary>
    /// <param name="player">The player, received and interpolated this frame.</param>
    /// <param name="velocity">`EstimateAbsVelocity`, which `GetOuterAbsVelocity` reads on the client (`:1837-1844`).</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="eyes">The eye angles the caller hands it: the received ones for everyone but the local player.</param>
    public void Update(ClientEntity player, (float X, float Y, float Z) velocity, float frameTime, (float Pitch, float Yaw) eyes)
    {
        ArgumentNullException.ThrowIfNull(player);

        // `GetModelPtr()`: no studio header, no update (`tf_playeranimstate.cpp:336-338`).
        if (player.Model is not { } model)
        {
            return;
        }

        if (!ShouldUpdateAnimState(player))
        {
            return;
        }

        EyeYaw = AngleNormalize(eyes.Yaw);
        EyePitch = AngleNormalize(eyes.Pitch);

        _indices ??= (
            LookupPoseParameter(model, "move_x"),
            LookupPoseParameter(model, "move_y"),
            LookupPoseParameter(model, "body_pitch"),
            LookupPoseParameter(model, "body_yaw"));
        (int moveX, int moveY, int aimPitch, int aimYaw) = _indices.Value;

        bool taunting = player.Conditions.Has(PlayerConditions.Taunting);
        bool immobilized = taunting || IsControlStunned(player);

        if (!immobilized)
        {
            ComputePoseParamMoveYaw(player, model, velocity, frameTime, moveX, moveY);
        }

        if (!immobilized || taunting)
        {
            SetPoseParameter(player, model, aimPitch, -EyePitch);
            ComputePoseParamAimYaw(player, model, velocity, frameTime, aimYaw);
        }
    }

    /// <summary>`CTFPlayerAnimState::ShouldUpdateAnimState` with its base (`tf_playeranimstate.cpp:274-285`, `multiplayer_animstate.cpp:1381-1395`).</summary>
    /// <remarks>`m_bDying` is set by no client path ported yet, so a dead player is not updated.</remarks>
    private static bool ShouldUpdateAnimState(ClientEntity player) =>
        (player.Effects & NoDraw) == 0 && !player.IsDormant && player.LifeState == 0;

    /// <summary>`m_Shared.IsControlStunned()`: `TF_COND_STUNNED` with `TF_STUN_CONTROLS` (`tf_player_shared.cpp`).</summary>
    private static bool IsControlStunned(ClientEntity player) =>
        player.Conditions.Has(PlayerConditions.Stunned) && (player.StunFlags & StunControls) != 0;

    /// <summary>`TF_STUN_CONTROLS` (`tf_shareddefs.h`).</summary>
    private const int StunControls = 1 << 1;

    /// <summary>`ComputePoseParam_MoveYaw` for nine-way legs (`multiplayer_animstate.cpp:1566-1644`).</summary>
    private void ComputePoseParamMoveYaw(
        ClientEntity player, ModelFacts model, (float X, float Y, float Z) velocity, float frameTime, int moveX, int moveY)
    {
        ComputeEstimateYaw(player, velocity, frameTime);

        float yaw = AngleNormalize(-(AngleNormalize(EyeYaw) - EstimateYaw));

        // `CalcMovementSpeed` (`:1048-1063`).
        float speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y));
        if (speed <= MovingMinimumSpeed)
        {
            SetPoseParameter(player, model, moveX, 0f);
            SetPoseParameter(player, model, moveY, 0f);
            return;
        }

        // "convert YAW back into vector", then "push edges out to -1 to 1 box".
        float radians = yaw * (MathF.PI / 180f);
        float x = MathF.Cos(radians);
        float y = -MathF.Sin(radians);
        float invScale = MathF.Max(MathF.Abs(x), MathF.Abs(y));
        if (invScale != 0f)
        {
            x /= invScale;
            y /= invScale;
        }

        // "find what speed was actually authored", with the parameters just set.
        SetPoseParameter(player, model, moveX, x);
        SetPoseParameter(player, model, moveY, y);
        float maxSpeed = model.SequenceGroundSpeed?.Invoke(player.Sequence, player.PoseParameters) ?? 0f;

        if (maxSpeed > speed)
        {
            x *= speed / maxSpeed;
            y *= speed / maxSpeed;
        }

        SetPoseParameter(player, model, moveX, x);
        SetPoseParameter(player, model, moveY, y);
    }

    /// <summary>`EstimateYaw` (`multiplayer_animstate.cpp:1649-1684`).</summary>
    /// <remarks>
    /// `GetLocalAngles()` is the player's `m_angRotation`, which his table excludes (`tf_player.cpp:774`) and
    /// `C_TFPlayer::OnDataChanged` echoes into the network angles (`c_tf_player.cpp:4415`).
    /// </remarks>
    private void ComputeEstimateYaw(ClientEntity player, (float X, float Y, float Z) velocity, float frameTime)
    {
        if (frameTime == 0f)
        {
            return;
        }

        if (velocity.X == 0f && velocity.Y == 0f)
        {
            float delta = AngleNormalize(player.Angles[1] - EstimateYaw);
            delta *= frameTime < 0.25f ? frameTime * 4f : frameTime;

            // `AngleNormalize( m_flEstimateYaw )` discards its result (`:1677`).
            EstimateYaw += delta;
        }
        else
        {
            EstimateYaw = Math.Clamp((float)(Math.Atan2(velocity.Y, velocity.X) * 180f / Math.PI), -180f, 180f);
        }
    }

    /// <summary>`ComputePoseParam_AimYaw` (`multiplayer_animstate.cpp:1702-1784`), with <see cref="FeetYaw"/>'s feet.</summary>
    private void ComputePoseParamAimYaw(
        ClientEntity player, ModelFacts model, (float X, float Y, float Z) velocity, float frameTime, int aimYaw)
    {
        float speed = MathF.Sqrt((velocity.X * velocity.X) + (velocity.Y * velocity.Y) + (velocity.Z * velocity.Z));
        FeetYaw feet = Feet;
        feet.Advance(EyeYaw, _forceAimYaw ? float.PositiveInfinity : speed, frameTime);
        Feet = feet;
        RenderYaw = feet.Current;
        SetPoseParameter(player, model, aimYaw, feet.AimYaw(EyeYaw));
        _forceAimYaw = false;
    }

    /// <summary>`C_BaseAnimating::SetPoseParameter( hdr, index, value )` (`c_baseanimating.cpp:5849-5865`).</summary>
    private static void SetPoseParameter(ClientEntity player, ModelFacts model, int index, float value)
    {
        if (index < 0 || index >= model.PoseParameters.Count || index >= player.PoseParameters.Length)
        {
            return;
        }

        player.PoseParameters[index] = Normalized(model.PoseParameters[index], value);
    }

    /// <summary>`Studio_SetPoseParameter`'s stored value (`bone_setup.cpp:5099-5126`).</summary>
    internal static float Normalized(ModelPoseParameter parameter, float value)
    {
        if (parameter.Loop != 0f)
        {
            float wrap = (float)(((parameter.Start + parameter.End) / 2.0) + (parameter.Loop / 2.0));
            float shift = parameter.Loop - wrap;
            value -= parameter.Loop * MathF.Floor((value + shift) / parameter.Loop);
        }

        float normalized = (value - parameter.Start) / (parameter.End - parameter.Start);
        return Math.Clamp(normalized, 0f, 1f);
    }

    /// <summary>`C_BaseAnimating::LookupPoseParameter` (`c_baseanimating.cpp:5825-5840`): −1 when the model lacks it.</summary>
    private static int LookupPoseParameter(ModelFacts model, string name)
    {
        IReadOnlyList<ModelPoseParameter> parameters = model.PoseParameters;
        for (int i = 0; i < parameters.Count; i++)
        {
            if (string.Equals(parameters[i].Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>`AngleNormalize` (`mathlib_base.cpp`): into (−180, 180].</summary>
    private static float AngleNormalize(float angle)
    {
        angle %= 360f;
        if (angle > 180f)
        {
            angle -= 360f;
        }

        if (angle < -180f)
        {
            angle += 360f;
        }

        return angle;
    }
}
