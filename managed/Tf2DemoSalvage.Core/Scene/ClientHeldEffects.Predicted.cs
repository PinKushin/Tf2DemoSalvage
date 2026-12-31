using System;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What only the local player's own weapon makes, by what his client predicts of it (B1310).</summary>
/// <remarks>
/// <code>
/// CTFCannon           attack held with the fuse lit → "loose_cannon_sparks" at "cannon_fuse", "loose_cannon_buildup_smoke3" at "muzzle", once each;
///                       ResetDetonateTime: fired, put away, drawn, unable or a WeaponReset → StopEmission of both
///                                                                                              (tf_weapon_grenadelauncher.cpp:202-214, :549-593)
/// CTFFlareGun_Revenge StartCharge → WPN_DOUBLE's loop, "drg_manmelter_vacuum" at "muzzle" in his two colors;
///                       StopCharge → both ended                                               (tf_weapon_flaregun.cpp:332-385)
/// CTFMechanicalArm    OnDataChanged: his, no m_flNextSecondaryAttack to wait for, attack held, active, his eyes out of the water, his m_flNextAttack past
///                       → a line of 256 from his eyes under MASK_SHOT without hitboxes;  "dxhr_arm_muzzleflash2" at "muzzle", its point 1 that far
///                       from his origin;  "dxhr_arm_impact" at the gun's origin while the line ends on a player
///                       else both StopEmissionAndDestroyImmediately                            (tf_weapon_mechanical_arm.cpp:310-427)
/// </code>
/// Nobody else's is made: no other player's `m_nButtons` reaches a client, and his predicted weapon's code runs on his alone.
/// *Interpolated*: the line is traced in the frame's think and not in the `OnDataChanged` just before it, by the same buttons.
/// </remarks>
public sealed partial class ClientHeldEffects
{
    /// <summary>`GetChargeEffect()` of a Manmelter.</summary>
    private const string Vacuum = "drg_manmelter_vacuum";

    private const string Fuse = "loose_cannon_sparks", Smoke = "loose_cannon_buildup_smoke3";

    private const string Shock = "dxhr_arm_muzzleflash2", ShockHit = "dxhr_arm_impact";

    private const int InAttack = 1, Eyes = 3;

    private const float ShockReach = 256f;

    /// <summary>`m_pCannonCharge`, the Manmelter's vacuum, or `m_pParticleBeamSpark`.</summary>
    private readonly WeaponEffect _second = new();

    /// <summary>`m_pChargeLoop`.</summary>
    private SoundPatch? _loop;

    /// <summary>Whether the shock's line is to be traced this frame, and how far from his origin it last ended.</summary>
    private bool _traces;

    private Vector3 _reach;

    /// <summary>Control point 1 of the Short Circuit's beam and of its spark, where it is this frame.</summary>
    public Vector3 BeamEnd { get; private set; }

    /// <summary>Whether a Short Circuit's beam is on, or about to be.</summary>
    internal bool Zaps => _kind == Kind.ShortCircuit && (_traces || _effect.Runs);

    /// <summary>`StartChargeEffects` or `StopChargeEffects` of a Loose Cannon.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="cannon">The cannon.</param>
    /// <param name="lit">Which.</param>
    public void LightFuse(ClientEntityList list, ClientEntity cannon, bool lit)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(cannon);

        if (_kind != Kind.LooseCannon)
        {
            return;
        }

        if (!lit)
        {
            _effect.Stop(list, cannon);
            _second.Stop(list, cannon);
        }
        else if (!_effect.Runs)
        {
            _effect.Start(list, cannon, Fuse, "cannon_fuse");
            _second.Start(list, cannon, Smoke, Muzzle);
        }
    }

    /// <summary>The client's half of a Manmelter's `StartCharge` or `StopCharge`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="gun">The gun.</param>
    /// <param name="on">Which.</param>
    public void Pull(ClientEntityList list, ClientEntity gun, bool on)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(gun);

        if (_kind != Kind.Manmelter)
        {
            return;
        }

        if (!on)
        {
            list.WeaponSounds.Destroy(ref _loop, ClientSoundPhase.Prediction);
            _second.Stop(list, gun);
            return;
        }

        _loop ??= list.WeaponSounds.Play(gun.Index, "double_shot", list.FrameTick, ClientSoundPhase.Prediction);

        if (list.PlayerAt(gun.WeaponOwner) is { } owner)
        {
            _second.Start(list, gun, Vacuum, Muzzle, ProjectileTrails.TeamColours(owner.Team, other: true));
        }
    }

    /// <summary>`UpdateParticleBeam`, but for its trace.</summary>
    private void Zap(ClientEntityList list, ClientEntity arm, float curtime)
    {
        _traces = list.PlayerAt(arm.WeaponOwner) is { } owner && owner.Index == list.LocalPlayer && arm.Weapon.NextSecondaryAttack <= curtime &&
            (owner.PlayerLocal.Buttons & InAttack) != 0 && owner.ActiveWeapon == arm.Index && owner.WaterLevel != Eyes &&
            owner.PlayerNetworked.NextAttack < curtime;

        if (!_traces)
        {
            _effect.Destroy(list, arm);
            _second.Destroy(list, arm);
        }
    }

    /// <summary>The frame's: the shock's trace if an update asked for it, and its end moved with who holds it.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="arm">The weapon.</param>
    /// <param name="line">A line past a player, to where it ends and whether that is a player; null for no map.</param>
    internal void Think(ClientEntityList list, ClientEntity arm, Func<int, Vector3, Vector3, (Vector3 End, bool Player)>? line)
    {
        if (list.PlayerAt(arm.WeaponOwner) is not { } owner)
        {
            return;
        }

        Vector3 stands = new(owner.AbsOrigin.X, owner.AbsOrigin.Y, owner.AbsOrigin.Z);

        if (_traces)
        {
            _traces = false;

            (float pitch, float yaw) = list.LocalEyeAngles(owner);
            Vector3 eyes = stands + new Vector3(0f, 0f, owner.ViewOffsetZ ?? 0f);
            Vector3 end = eyes + (TauntCamera.AngleVectors(pitch, yaw, 0f).Forward * ShockReach);
            bool onPlayer = false;

            if (line is not null)
            {
                (end, onPlayer) = line(owner.Index, eyes, end);
            }

            _reach = end - stands;

            if (!_effect.Runs)
            {
                _effect.Start(list, arm, Shock, Muzzle, reaches: true);
            }

            if (!onPlayer)
            {
                _second.Destroy(list, arm);
            }
            else if (!_second.Runs)
            {
                _second.Start(list, arm, ShockHit, attachment: null, reaches: true);
            }
        }

        BeamEnd = stands + _reach;
    }
}
