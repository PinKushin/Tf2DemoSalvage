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
/// <param name="Bullets">
/// `m_nBulletsPerShot` through `mult_bullets_per_shot`, which it asks of the shooter's active weapon and not of `pWpn`
/// (`tf_fx_shared.cpp:271`, `:303-306`): the engine gives it to a shot off the wire too, which this does not (finding 118).
/// </param>
/// <param name="FirstVariance">
/// The first bullet's `flVariance`: 0.5, or after a pause `mult_spread_scale_first_shot` over 0 (`tf_fx_shared.cpp:344-367`).
/// </param>
/// <param name="FixedPattern">`IsFixedWeaponSpreadEnabled( pWpn )`'s `fixed_shot_pattern` (`tf_fx_shared.cpp:425-431`).</param>
/// <param name="Roll">The roll of `EyeAngles() + GetPunchAngle()`, which a landing gives the punch and the wire does not carry.</param>
/// <param name="ViewRight">
/// The right of his view angles, without the punch: `ParticleTracerCallback` moves his own tracer's start 4 along it and half
/// a unit down (`fx_tracer.cpp:158-171`).
/// </param>
public readonly record struct OwnShotWeapon(int Bullets, float FirstVariance, bool FixedPattern, float Roll, Vector3 ViewRight)
{
    /// <summary>
    /// The beam it draws to where it stopped, and where that starts (`MaybeDrawRailgunBeam` and `GetHorriblyHackedRailgunPosition`,
    /// `tf_player_shared.cpp:10094-10162`); null for none.
    /// </summary>
    public (string System, Vector3 From)? Beam { get; init; }
}

/// <summary>One sound the local player's weapon makes while predicting, `WeaponSound( slot )` (`basecombatweapon_shared.cpp:1902-1959`).</summary>
/// <param name="Weapon">The weapon's entity index.</param>
/// <param name="Slot">The slot by its script name, such as `single_shot`.</param>
/// <param name="Script">The sound script itself, for a weapon whose `GetShootSound` or code names one; null to look the slot up.</param>
public readonly record struct OwnSound(int Weapon, string Slot, string? Script = null)
{
    /// <summary>Whether the weapon itself emits it, `CBaseEntity::EmitSound( name )`, rather than its owner.</summary>
    public bool FromWeapon { get; init; }

    /// <summary>When in the frame it is made: his prediction, but for one that another entity's think plays to him.</summary>
    public ClientSoundPhase Phase { get; init; } = ClientSoundPhase.Prediction;

    /// <summary>The watcher's ConVar that turns it off at 0; null for none.</summary>
    public string? Switch { get; init; }

    /// <summary>Whether it is `StopSound( name )`, which ends the script's sounds from that entity.</summary>
    public bool Stops { get; init; }

    /// <summary>
    /// `SND_CHANGE_VOL | SND_CHANGE_PITCH` with what they set, in place of the script's (`SoundEmitterSystem.cpp:475-484`); null for the
    /// script's, a null volume for the script's alone. Played as a start, which such a one is where its last has ended: for a sound shorter
    /// than the time to its next.
    /// </summary>
    public (float? Volume, int Pitch)? Changed { get; init; }
}

/// <summary>
/// One landing of the local player's melee swing, `CTFWeaponBaseMelee::Smack` as his client runs it (`tf_weaponbase_melee.cpp:702-790`,
/// B945). What it strikes decides its sound and its mark, so it is traced by the receiver, against the frame it was predicted in.
/// </summary>
/// <remarks>
/// A command run again smacks nothing: `m_flSmackTime` is no predicted field, so the first run's reset stands.
/// </remarks>
/// <param name="Shooter">The player, whom the trace passes over.</param>
/// <param name="Team">His team, whose combat items it does too.</param>
/// <param name="Weapon">The weapon's entity index.</param>
/// <param name="Start">`Weapon_ShootPosition()`.</param>
/// <param name="Forward">`EyeAngles()`' forward, without the punch.</param>
/// <param name="Range">`GetSwingRange()` through his model's scale and `melee_range_multiplier`.</param>
/// <param name="HalfExtent">Half the swung cube: 18 through `melee_bounds_multiplier` and his scale.</param>
public sealed record OwnSmack(int Shooter, int Team, int Weapon, Vector3 Start, Vector3 Forward, float Range, float HalfExtent)
{
    /// <summary>A wrench's, which first looks 70 units for a building of his own team and strikes nothing else if it finds one (`tf_weapon_wrench.cpp:145-199`).</summary>
    public bool Wrench { get; init; }

    /// <summary>`set_dmg_apply_to_sapper`: a sapped building of his own team is looked for first (`tf_weaponbase_melee.cpp:460-486`).</summary>
    public bool Sappers { get; init; }

    /// <summary>The sound scripts on a player and on anything else, for the Hot Hand, whose `GetShootSound` names its own (`tf_weapon_slap.cpp:231-243`).</summary>
    public (string Flesh, string World)? Sounds { get; init; }
}
