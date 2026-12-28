using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CTFMinigun`'s client sounds (`tf_weapon_minigun.cpp:1381-1515`, B1023): one patch, chosen by the weapon's state.</summary>
/// <remarks>
/// <code>
/// idle:      no spin sounds, playing SPECIAL2 → left alone; spin sounds and the barrel turning → SPECIAL2, its target 0; else none
/// starting:  SPECIAL1;   firing: BURST for a crit, else WPN_DOUBLE;   spinning: SPECIAL3, or with no spin sounds what plays;   dry: EMPTY
/// pitch:     1, or RemapValClamped( ApplyFireDelay( 1 ), 1.5, 0.5, 80, 120 ) where a rune or an attribute changes the rate; / 1.65 draining rage
/// the same sound, the drain unchanged: a new pitch over 0.3 s.   Else: destroyed; Play( 1, 100 ), and the pitch at once unless 1
/// </code>
/// **A pitch gone back to 1 is a pitch of 1%, as written**: the unchanged rate's `1.0f` and `Play`'s 100 are not one scale, so a gun whose
/// rune ends while it fires ramps to 1.
///
/// Called from `OnDataChanged`, from `UpdateBarrelMovement` as the barrel comes to rest, from the local player's predicted `WindUp` and
/// `WindDown` (<see cref="ClientEntityList.WindBarrel"/>), and from `SetDormant`, where nothing it reads has changed.
/// </remarks>
public sealed class ClientMinigun
{
    private const int Starting = 1, Firing = MinigunBarrel.Firing, Spinning = 3, DryFire = 4;

    /// <summary>The slots by `GetShootSound`'s names in a weapon script.</summary>
    private const string WindUp = "special1", WindDown = "special2", Spin = "special3", Fire = "double_shot", CritFire = "burst", Empty = "empty";

    private SoundPatch? _sound;

    /// <summary>`m_iMinigunSoundCur`, null for −1.</summary>
    private string? _current;

    /// <summary>`m_flMinigunSoundCurrentPitch`.</summary>
    private float _pitch = 1f;

    private bool _previousDraining;

    /// <summary>`m_iPrevMinigunState`.</summary>
    private int _previousState;

    /// <summary>`m_pMuzzleEffect` and `m_pEjectBrassEffect`.</summary>
    private readonly WeaponEffect _muzzle = new(), _brass = new();

    /// <summary>`HandleBrassEffect` and `HandleMuzzleEffect` (`:1304-1330`): both run while it fires.</summary>
    private void Effects(ClientEntityList list, ClientEntity gun)
    {
        bool fires = gun.Weapon.WeaponState == Firing;

        if (fires && !_brass.Runs)
        {
            _brass.Start(list, gun, "eject_minigunbrass", "eject_brass");
        }

        if (fires && !_muzzle.Runs)
        {
            _muzzle.Start(list, gun, "muzzle_minigun_constant", "muzzle");
        }

        if (!fires)
        {
            StopEffects(list, gun);
        }
    }

    private void StopEffects(ClientEntityList list, ClientEntity gun)
    {
        _brass.Stop(list, gun);
        _muzzle.Stop(list, gun);
    }

    /// <summary>`SetDormant( true )` for another player's, wound up (`:1168-1190`): the effects stop, and its sound, asked again, plays on.</summary>
    internal void Dormant(ClientEntityList list, ClientEntity gun)
    {
        if (gun.WeaponOwner != list.LocalPlayer && gun.Weapon.WeaponState != MinigunBarrel.Idle)
        {
            StopEffects(list, gun);
        }
    }

    /// <summary>`WeaponReset` (`:117-162`): idle, whatever was sent before, and silent. The barrel is the list's.</summary>
    internal void Reset(ClientEntityList list, ClientEntity gun)
    {
        gun.Weapon.WeaponState = MinigunBarrel.Idle;
        gun.CritShot = false;
        StopEffects(list, gun);
        list.WeaponSounds.Destroy(ref _sound, ClientSoundPhase.DataChanged);
        _current = null;
        _pitch = 1f;
    }

    /// <summary>`UpdateOnRemove` (`:1149-1163`); its effects end with it, as every deleted entity's do (`EffectDispatchFeed.StopEmission`).</summary>
    internal void Removed(ClientEntityList list) => list.WeaponSounds.Destroy(ref _sound, ClientSoundPhase.Network);

    /// <summary>`OnDataChanged` after its base (`:1131-1145`).</summary>
    internal void DataChanged(ClientEntityList list, ClientEntity gun)
    {
        int state = gun.Weapon.WeaponState;
        Effects(list, gun);
        Update(list, gun, ClientSoundPhase.DataChanged);

        // "Turn off the firing sound here for the Tomislav".
        if (_previousState == Firing && state is Spinning or MinigunBarrel.Idle)
        {
            PlayStopFiringSound(list, gun, ClientSoundPhase.DataChanged);
        }

        _previousState = state;
    }

    /// <summary>`PlayStopFiringSound` (`:1498-1513`) of a gun with no spin sounds, whose two callers each ask that first (`:858-863`, `:1134-1143`).</summary>
    internal void PlayStopFiringSound(ClientEntityList list, ClientEntity gun, ClientSoundPhase phase)
    {
        if (!HasSpinSounds(list, gun))
        {
            list.WeaponSounds.Destroy(ref _sound, phase);
            _current = WindDown;
            _sound = list.WeaponSounds.Play(gun.Index, WindDown, list.FrameTick, phase);
        }
    }

    /// <summary>`WeaponSoundUpdate`.</summary>
    internal void Update(ClientEntityList list, ClientEntity gun, ClientSoundPhase phase)
    {
        string? wanted;

        switch (gun.Weapon.WeaponState)
        {
            case Starting:
                wanted = WindUp;
                break;
            case Firing:
                wanted = gun.CritShot ? CritFire : Fire;
                break;
            case Spinning when HasSpinSounds(list, gun):
                wanted = Spin;
                break;
            case Spinning:
                return;
            case DryFire:
                wanted = Empty;
                break;
            default:
                bool spins = HasSpinSounds(list, gun);
                if (!spins && _current == WindDown)
                {
                    return;
                }

                wanted = spins && gun.Barrel.Velocity > 0f ? WindDown : null;
                break;
        }

        bool draining = gun.FiresOnRage;
        float pitch = PitchOf(list.FireDelay(gun)) / (draining ? 1.65f : 1f);

        if (wanted == _current && draining == _previousDraining)
        {
#pragma warning disable S1244 // `if ( m_flMinigunSoundCurrentPitch != flPitch )`
            if (pitch != _pitch)
#pragma warning restore S1244
            {
                _pitch = pitch;
                _sound?.ChangePitch(pitch, 0.3f);
            }

            return;
        }

        list.WeaponSounds.Destroy(ref _sound, phase);
        _current = wanted;
        if (wanted is null)
        {
            return;
        }

        _pitch = pitch;
        _sound = list.WeaponSounds.Play(gun.Index, wanted, list.FrameTick, phase);
        if (pitch is not 1f)
        {
            _sound.ChangePitch(pitch, 0f);
        }

        _previousDraining = draining;
    }

    private static float PitchOf(float speed) =>
        speed is 1f ? 1f : 80f + (Math.Clamp((speed - 1.5f) / (0.5f - 1.5f), 0f, 1f) * (120f - 80f));

    /// <summary>`HasSpinSounds` (`tf_weapon_minigun.h:94`).</summary>
    private static bool HasSpinSounds(ClientEntityList list, ClientEntity gun) => list.WeaponAttribute(gun, "minigun_no_spin_sounds") != 1;
}
