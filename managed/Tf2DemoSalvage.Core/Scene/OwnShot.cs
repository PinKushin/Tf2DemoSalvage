using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// One bullet shot of the local player's own, as his client fires it while predicting (B945): the server leaves the shooter
/// out of `TE_FireBullets`' recipients (`tf_fx.cpp:72-93`, `physics_main.cpp:1999`), so no demo of his carries it.
/// </summary>
/// <param name="Shot">
/// The call `CTFWeaponBaseGun::FireBullet` makes (`tf_weaponbase_gun.cpp:492-507`), its <see cref="SceneShot.Own"/> set and
/// its tick the receiver's to give.
/// </param>
/// <param name="FirstTime">
/// `IsFirstTimePredicted`: a command run again traces again and moves `tracerCount`, but `te->CanPredict()` lets none of its
/// effects through (`c_te.cpp:140-143`).
/// </param>
public sealed record OwnShot(SceneShot Shot, bool FirstTime);

/// <summary>What `FX_FireBullets` asks of a weapon it is given, `pWpn`, which is null for a shot off the wire.</summary>
/// <param name="Bullets">`m_nBulletsPerShot` through `mult_bullets_per_shot` (`tf_fx_shared.cpp:301-306`).</param>
/// <param name="FirstVariance">
/// The first bullet's `flVariance`: 0.5, or after a pause `mult_spread_scale_first_shot` over 0 (`tf_fx_shared.cpp:344-367`).
/// </param>
/// <param name="FixedPattern">`IsFixedWeaponSpreadEnabled( pWpn )`'s `fixed_shot_pattern` (`tf_fx_shared.cpp:425-431`).</param>
/// <param name="Roll">The roll of `EyeAngles() + GetPunchAngle()`, which a landing gives the punch and the wire does not carry.</param>
/// <param name="ViewRight">
/// The right of his view angles, without the punch: `ParticleTracerCallback` moves his own tracer's start 4 along it and half
/// a unit down (`fx_tracer.cpp:158-171`).
/// </param>
public readonly record struct OwnShotWeapon(int Bullets, float FirstVariance, bool FixedPattern, float Roll, Vector3 ViewRight);

/// <summary>One sound the local player's weapon makes while predicting, `WeaponSound( slot )` (`basecombatweapon_shared.cpp:1902-1959`).</summary>
/// <param name="Weapon">The weapon's entity index.</param>
/// <param name="Slot">The slot by its script name, such as `single_shot`.</param>
public readonly record struct OwnSound(int Weapon, string Slot);
