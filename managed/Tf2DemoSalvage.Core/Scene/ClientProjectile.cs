using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A Dragon's Fury shot as its networked entity tells the client to make its own (`tf_projectile_dragons_fury.cpp:485-503`, B1032).</summary>
/// <param name="Entity">The networked projectile, whose place in the frame numbers it.</param>
/// <param name="Owner">`GetOwnerEntity()`, whom its trace passes over; null for none.</param>
/// <param name="System">`GetParticle( IsCritical() )`.</param>
/// <param name="Origin">`m_vecSpawnOrigin`.</param>
/// <param name="Velocity">`m_vecInitialVelocity`.</param>
public readonly record struct ClientFireball(int Entity, int? Owner, string System, Vector3 Origin, Vector3 Velocity);

/// <summary>
/// One syringe of the local player's, as his client fires it while predicting: `CTFWeaponBaseGun::FireNail` (`tf_weaponbase_gun.cpp:604-642`),
/// whose server leaves him out of the effect's recipients, as `TE_FireBullets`' does (B1032).
/// </summary>
/// <remarks>Its aim is traced by the receiver, against the frame it was predicted in, as an <see cref="OwnSmack"/> is.</remarks>
/// <param name="Shooter">The player.</param>
/// <param name="Team">His team.</param>
/// <param name="Tick">The command's tick, which numbers it.</param>
/// <param name="CurTime">`gpGlobals->curtime` in the command, which its lifetime runs from.</param>
/// <param name="Eye">`Weapon_ShootPosition()`.</param>
/// <param name="Angles">`GetSpreadAngles()`, degrees.</param>
/// <param name="Offset">`vecOffset`: forward, right and up of the eye.</param>
/// <param name="Spread">What `RandomFloat( -flSpread, flSpread )` added to the pitch and to the yaw.</param>
/// <param name="Critical">`IsCurrentAttackACrit()`.</param>
public sealed record OwnSyringe(
    int Shooter, int Team, int Tick, float CurTime, Vector3 Eye, Vector3 Angles, Vector3 Offset, (float Pitch, float Yaw) Spread, bool Critical);
