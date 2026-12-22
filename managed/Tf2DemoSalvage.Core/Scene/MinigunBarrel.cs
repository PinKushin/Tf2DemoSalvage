using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// A `CTFMinigun`'s client-side barrel state, zero from its constructor (`WeaponReset`, `tf_weapon_minigun.cpp:144-147`).
/// None of it is networked, predicted or restored.
/// </summary>
/// <param name="Target">`m_flBarrelTargetVelocity`, radians a second.</param>
/// <param name="Velocity">`m_flBarrelCurrentVelocity`.</param>
/// <param name="Angle">`m_flBarrelAngle`, radians; it does not wrap.</param>
public readonly record struct BarrelSpin(float Target, float Velocity, float Angle);

/// <summary>
/// The minigun's barrel spin, which the CLIENT computes rather than the animation (B347).
/// </summary>
/// <remarks>
/// `CTFMinigun::StandardBlendingRules` (<c>tf_weapon_minigun.cpp:1068-1091</c>) runs `UpdateBarrelMovement` and then
/// ASSIGNS the bone `barrel`'s rotation, so whatever `fire_loop` put there is discarded.
///
/// **Its target speed is set by activities, not by `m_iWeaponState`** (<see cref="TargetVelocity"/>, D283 group G); the
/// state only stops it (`WeaponSoundUpdate`, <c>:1383-1402</c>).
/// </remarks>
public static class MinigunBarrel
{
    /// <summary><c>MAX_BARREL_SPIN_VELOCITY</c> (<c>tf_weapon_minigun.cpp:34</c>).</summary>
    public const float FullSpinVelocity = 20f;

    /// <summary>`AC_STATE_IDLE` (<c>tf_weapon_minigun.h:30</c>); every state above it is wound up.</summary>
    public const int Idle = 0;

    /// <summary>`AC_STATE_FIRING` (<c>tf_weapon_minigun.h:32</c>).</summary>
    public const int Firing = 2;

    /// <summary>How fast the barrel comes up to speed, per CALL of `UpdateBarrelMovement`.</summary>
    /// <param name="canHolsterWhileSpinning">`mod_minigun_can_holster_while_spinning`, the Tomislav's.</param>
    /// <returns>The step <see cref="Approach"/> takes.</returns>
    /// <remarks>
    /// **Per frame, not per second, and that is TF2's arithmetic** (<c>:1105</c>): a minigun spins up five times faster at
    /// 300fps than at 60.
    /// </remarks>
    public static float Acceleration(bool canHolsterWhileSpinning) =>
        canHolsterWhileSpinning ? 0.5f : 0.1f;

    /// <summary>The velocity `CTFMinigun::SendWeaponAnim` sets for an activity (<c>:945-957</c>).</summary>
    /// <param name="activity">The activity sent.</param>
    /// <returns>Full speed, zero, or null for an activity that leaves it alone.</returns>
    /// <remarks>**The crouched and swimming activities are not named there**, so a crouched windup spins nothing.</remarks>
    public static float? TargetVelocity(string? activity) => activity switch
    {
        "ACT_MP_ATTACK_STAND_PRIMARYFIRE" or "ACT_MP_ATTACK_STAND_PREFIRE" => FullSpinVelocity,
        "ACT_MP_ATTACK_STAND_POSTFIRE" => 0f,
        _ => null,
    };

    /// <summary>`Approach` (<c>mathlib_base.cpp:3433</c>): a step toward the target, snapping once inside one step.</summary>
    /// <param name="target">Where it is heading.</param>
    /// <param name="value">Where it is.</param>
    /// <param name="speed">How far it may move.</param>
    /// <returns>The new value.</returns>
    public static float Approach(float target, float value, float speed)
    {
        float delta = target - value;

        if (delta > speed)
        {
            return value + speed;
        }

        return delta < -speed ? value - speed : target;
    }

    /// <summary>`CTFMinigun::UpdateBarrelMovement` (<c>:1096-1119</c>), one call.</summary>
    /// <param name="spin">The barrel before it.</param>
    /// <param name="canHolsterWhileSpinning">The weapon's attribute.</param>
    /// <param name="seconds">`gpGlobals->frametime`.</param>
    /// <returns>The barrel after it.</returns>
    public static BarrelSpin Step(BarrelSpin spin, bool canHolsterWhileSpinning, float seconds)
    {
        float velocity = Approach(spin.Target, spin.Velocity, Acceleration(canHolsterWhileSpinning));
        return spin with { Velocity = velocity, Angle = spin.Angle + (velocity * seconds) };
    }

    /// <summary>The barrel bone's rotation for an angle.</summary>
    /// <param name="angle">The angle, in radians.</param>
    /// <returns>The quaternion, as x, y, z, w.</returns>
    /// <remarks>
    /// `AngleQuaternion( RadianEuler( 0, 0, m_flBarrelAngle ), … )`: `RadianEuler` is `x, y, z` (<c>vector.h:1692</c>), and
    /// `AngleQuaternion` reads `z` as yaw (<c>mathlib_base.cpp:2039</c>), so with roll and pitch zero this is a pure Z
    /// rotation. The commented-out alternative in the same function sets `a.x`, which is roll and another axis.
    /// </remarks>
    public static (float X, float Y, float Z, float W) Rotation(float angle) =>
        (0f, 0f, MathF.Sin(angle * 0.5f), MathF.Cos(angle * 0.5f));
}
