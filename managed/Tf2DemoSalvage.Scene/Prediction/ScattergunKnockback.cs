using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Prediction;

/// <summary>
/// What the Force-A-Nature does to the scout who fires it in the air: `CTFScatterGun::FireBullet` (`tf_weapon_shotgun.cpp:317-361`)
/// and the `StunPlayer( 0.3, 1, TF_STUN_MOVEMENT | TF_STUN_MOVEMENT_FORWARD_ONLY )` it makes (`tf_player_shared.cpp:9766-9933`), as his
/// client runs both (B947). The weapon decides it, and the movement of the commands after it starts from it.
/// </summary>
internal static class ScattergunKnockback
{
    private const float Duration = 0.3f;
    private const int Amount = 255; // the whole of `RemapValClamped( 1, 0, 1, 0, 255 )`
    private const int Movement = 1 << 0, ForwardOnly = 1 << 2; // TF_STUN_MOVEMENT, TF_STUN_MOVEMENT_FORWARD_ONLY

    /// <summary>
    /// His velocity after it: 300 backward along his view whatever he had along it, the rest of it kept, and 50 up. The force
    /// `AirBurstDamageForce` gives is computed there and used for nothing (`:337-341`).
    /// </summary>
    /// <param name="velocity">`GetAbsVelocity()`.</param>
    /// <param name="angles">`EyeAngles()`: pitch, yaw and roll.</param>
    /// <returns>The velocity.</returns>
    public static Vector3 Push(Vector3 velocity, Vector3 angles)
    {
        const float Back = -300f, Up = 50f;
        (float x, float y, float z) = AngleVectors.Forward(angles.X, angles.Y);
        Vector3 forward = new(x, y, z);
        return velocity + (forward * (Back - Vector3.Dot(velocity, forward))) + new Vector3(0f, 0f, Up);
    }

    /// <summary>`StunPlayer` on the client, for this stun.</summary>
    /// <param name="conditions">His conditions.</param>
    /// <param name="index">`m_iStunIndex`; `GetActiveStunInfo()` is non-null at zero or above.</param>
    /// <param name="active">`m_ActiveStunInfo`.</param>
    /// <param name="now">`curtime`.</param>
    /// <returns>The three after it.</returns>
    public static (PlayerConditions Conditions, int Index, (float ExpireTime, int Amount, int Flags) Active) Stun(
        PlayerConditions conditions, int index, (float ExpireTime, int Amount, int Flags) active, float now)
    {
        const int MegaHeal = 28, RadioWave = 71, Interception = 106; // TF_COND_*, tf_shareddefs.h:718, :761, :796

        if (conditions.Has(PlayerConditions.Phase) || conditions.Has(Interception) || conditions.Has(MegaHeal)
            || (conditions.Has(PlayerConditions.InvulnerableHideUnlessDamaged) && !conditions.Has(RadioWave)))
        {
            return (conditions, index, active);
        }

        (float ExpireTime, int Amount, int Flags) stun = (now + Duration, Amount, Movement | ForwardOnly);
        if (!conditions.Has(PlayerConditions.Stunned))
        {
            // One without the condition was "yanked in an unexpected way", and ends there.
            return index >= 0 ? (conditions, -1, active) : (conditions.With(PlayerConditions.Stunned, set: true), 0, stun);
        }

        // Already stunned: a weaker one is replaced, and one as strong that outlasts this is kept.
        return index >= 0 && Amount <= active.Amount && now + Duration < active.ExpireTime ? (conditions, index, active) : (conditions, Math.Max(index, 0), stun);
    }
}
