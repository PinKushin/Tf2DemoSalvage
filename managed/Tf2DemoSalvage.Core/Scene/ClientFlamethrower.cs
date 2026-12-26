using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`CTFFlameThrower`'s client sounds (`tf_weapon_flamethrower.cpp:2183-2520`, B1023).</summary>
/// <remarks>
/// <code>
/// OnDataChanged: the carrier alive, the weapon active, and for the local player ammo left:
///                    state above idle → StartFlame, but not the local player's airblast, which his prediction starts;  idle → StartPilotLight
///                else StopFlame, StopPilotLight
/// StartFlame:    airblast → EmitSound( WPN_DOUBLE ), each time.   A crit begun or ended → StopFlame( abrupt ), no start sound this time
///                StopPilotLight;  nothing playing → SINGLE at 1 fading to 0 over 3.5 s, and the loop (BURST or SPECIAL1) from 0 to 1;
///                    after a crit's change the loop alone, at 1
///                m_bHitTarget moved → the hit loop starts or StopHitSound
/// StopFlame:     a start or loop playing and not abrupt → EmitSound( SPECIAL3 );  both destroyed;  not abrupt → StopHitSound
/// StopHitSound:  the hit loop destroyed, m_bHitTarget = false — on the entity, so the server's next hit is a change only once it has sent false
/// the local player's: m_iDamagingFlames / m_iActiveFlames, 1 to 100: from 60 the loop at pitch 140 and "FireHitHard", else 100
/// </code>
/// *Not here:* the spin-up sound of `mod_flamethrower_spinup_time` (`:675-698`), which only the local player's prediction plays, and
/// `ClientEffectsThink`'s sparks on his own Phlogistinator (`:2650`).
/// </remarks>
public sealed class ClientFlamethrower
{
    private const int Idle = 0, Secondary = 3;

    /// <summary>`WEAPON_IS_ACTIVE` (`shareddefs.h`).</summary>
    private const int Active = 2;

    /// <summary>`TF_FLAMETHROWER_MODE_RAINBOW`.</summary>
    private const int Rainbow = 3;

    private const float Crossfade = 3.5f;

    private const string Start = "single_shot", Loop = "special1", CritLoop = "burst", Pilot = "special2", WindDown = "special3", AirBlast = "double_shot";

    private SoundPatch? _start, _loop, _hit, _accuracy, _pilot;

    /// <summary>`m_bFiringLoopCritical` and `m_bFiringHitTarget`.</summary>
    private bool _loopCrit, _playsHit;

    /// <summary>Whether it was in his hands at the last update, for <c>Deploy</c>.</summary>
    private bool _active;

    /// <summary>`m_flPrevFlameHitRatio`, −1 from `Deploy`.</summary>
    private float _ratio = -1f;

    /// <summary>`m_FlameEffects` and `m_MmmmphEffect`.</summary>
    private readonly WeaponEffect _flame = new(), _full = new();

    /// <summary>`m_iParticleWaterLevel`, null for −1.</summary>
    private int? _waterLevel;

    /// <summary>`WL_Eyes`.</summary>
    private const int Eyes = 3;

    private const string Muzzle = "muzzle";

    /// <summary>
    /// `GetParticleEffectName` (`:2617-2645`) with `FlameEffectName` and `FlameCritEffectName` (`:2550-2612`), by the holder's team.
    /// </summary>
    /// <remarks>
    /// The Halloween flame is the local player's alone: `m_bHasHalloweenSpell` is sent to the holder, and another client's stays false until
    /// a `recalculate_holidays` event, which is not heard here.
    /// </remarks>
    /// <param name="list">The client's entities.</param>
    /// <param name="gun">The flamethrower.</param>
    /// <returns>The system, or null with no holder.</returns>
    internal static string? FlameName(ClientEntityList list, ClientEntity gun)
    {
        if (list.PlayerAt(gun.WeaponOwner) is not { } owner)
        {
            return null;
        }

        bool blue = owner.Team == SceneTeams.Blu, crit = gun.CritFire;

        if (owner.WaterLevel == Eyes)
        {
            return "flamethrower_underwater";
        }

        if (gun.HalloweenFlame)
        {
            return (crit, blue) switch
            {
                (false, _) => "flamethrower_halloween_new_flame",
                (_, true) => "flamethrower_halloween_crit_blue_new_flame",
                _ => "flamethrower_halloween_crit_red_new_flame",
            };
        }

        // `TF_FLAMETHROWER_MODE_PHLOG`, `_GIANT` and `_RAINBOW` (`tf_weapon_flamethrower.h:43-49`).
        return (list.WeaponAttribute(gun, "set_weapon_mode"), crit) switch
        {
            (1, false) => "drg_phlo_stream_new_flame",
            (1, true) => "drg_phlo_stream_crit_new_flame",
            (2, false) => "flamethrower_giant_mvm_new_flame",
            (2, true) => "flamethrower_crit_giant_mvm_new_flame",
            (Rainbow, _) => "flamethrower_rainbow_new_flame",
            (_, false) => "new_flame",
            _ => blue ? "new_flame_crit_blue" : "new_flame_crit_red",
        };
    }

    /// <summary>`RestartParticleEffect` (`:2531-2545`).</summary>
    private void RestartFlame(ClientEntityList list, ClientEntity gun)
    {
        if (gun.Weapon.WeaponState is Idle or Secondary || FlameName(list, gun) is not { } name)
        {
            return;
        }

        _waterLevel = list.PlayerAt(gun.WeaponOwner)?.WaterLevel;
        _flame.Start(list, gun, name, Muzzle);
    }

    /// <summary>`FireAirBlast` on the local player's client (`:965-1022`): his flame stops, and the blast is drawn. Its sound is his prediction's.</summary>
    internal void OwnAirBlast(ClientEntityList list, ClientEntity gun)
    {
        StopFlame(list, gun, abrupt: false, ClientSoundPhase.Prediction);
        new WeaponEffect().Start(list, gun, "pyro_blast", Muzzle);
    }

    /// <summary>The local player's full Mmmph (`:2272-2284`): his rage is sent to him alone.</summary>
    private void FullRage(ClientEntityList list, ClientEntity gun, ClientEntity owner)
    {
        if (list.WeaponAttribute(gun, "set_buff_type") <= 0 || owner.RageMeter < 100f)
        {
            _full.Stop(list, gun);
        }
        else if (!_full.Runs)
        {
            _full.Start(list, gun, gun.Team == SceneTeams.Blu ? "medicgun_invulnstatus_fullcharge_blue" : "medicgun_invulnstatus_fullcharge_red", Muzzle);
        }
    }

    /// <summary>`WeaponReset` (`:457-475`): idle, whatever was sent before; its `DestroySounds` plays no end.</summary>
    internal void Reset(ClientEntityList list, ClientEntity gun)
    {
        gun.Weapon.WeaponState = Idle;
        gun.CritFire = false;
        DestroySounds(list, gun, ClientSoundPhase.DataChanged);
        _full.Stop(list, gun);
    }

    /// <summary>The destructor's `DestroySounds`.</summary>
    internal void Removed(ClientEntityList list, ClientEntity gun) => DestroySounds(list, gun, ClientSoundPhase.Network);

    /// <summary>`SetDormant( true )` for another player's (`:2291-2307`).</summary>
    internal void Dormant(ClientEntityList list, ClientEntity gun)
    {
        if (gun.WeaponOwner != list.LocalPlayer)
        {
            StopFlame(list, gun, abrupt: false, ClientSoundPhase.Network);
            list.WeaponSounds.Destroy(ref _pilot, ClientSoundPhase.Network);
            _full.Stop(list, gun);
        }
    }

    /// <summary>`OnDataChanged` after its base (`:2183-2285`).</summary>
    internal void DataChanged(ClientEntityList list, ClientEntity gun)
    {
        const ClientSoundPhase Phase = ClientSoundPhase.DataChanged;

        ClientEntity? owner = list.PlayerAt(gun.WeaponOwner);
        bool local = owner is not null && owner.Index == list.LocalPlayer;

        // `Deploy` (`:2148-2168`), which only his own client's prediction runs, as he takes it in hand.
        // One first seen in his hand passes here too, where TF2 ran none, to no effect: its ratio is new and its effect not begun.
        bool active = gun.Weapon.State == Active;
        if (active && !_active && local)
        {
            _ratio = -1f;
            _full.Stop(list, gun);
        }

        _active = active;

        // `IsCarrierAlive` asks his health (`c_basecombatweapon.cpp:187-193`).
        if (owner is { Health: > 0 } && active && (!local || AmmoOf(owner, gun.Weapon.PrimaryAmmoType) > 0))
        {
            if (gun.Weapon.WeaponState <= Idle)
            {
                StartPilotLight(list, gun);
            }
            else if (gun.Weapon.WeaponState != Secondary || !local)
            {
                StartFlame(list, gun);
            }
        }
        else
        {
            StopFlame(list, gun, abrupt: false, Phase);
            list.WeaponSounds.Destroy(ref _pilot, Phase);
            _full.Stop(list, gun);
        }

        if (!local)
        {
            return;
        }

        // `PrimaryAttack`'s "Restart our particle effect if we've transitioned across water boundaries" (`:789-797`), his prediction's.
        if (_flame.Runs && _waterLevel != owner!.WaterLevel && (_waterLevel == Eyes || owner.WaterLevel == Eyes))
        {
            RestartFlame(list, gun);
        }

        if (_loop is null)
        {
            list.WeaponSounds.Destroy(ref _accuracy, Phase);
        }
        else if (!Accuracy(list, gun, _loop))
        {
            return;
        }

        FullRage(list, gun, owner!);
    }

    /// <summary>
    /// `:2220-2270`: "We play accent sounds based on accuracy". False where a new low one returns from `OnDataChanged` itself (`:2253`), before the
    /// rage that follows.
    /// </summary>
    private bool Accuracy(ClientEntityList list, ClientEntity gun, SoundPatch loop)
    {
        const float High = 60f;

        // `GetFlameHitRatio` (`:2006-2016`).
        float hits = gun.Flames.Active == 0 ? 0.1f : (float)gun.Flames.Damaging / gun.Flames.Active;
        float ratio = 1f + (Math.Clamp(hits, 0f, 1f) * 99f);

#pragma warning disable S1244 // `if ( m_flFlameHitRatio != m_flPrevFlameHitRatio )`
        if (ratio == _ratio)
#pragma warning restore S1244
        {
            return true;
        }

        _ratio = ratio;
        loop.ChangePitch(ratio >= High ? 140f : 100f, 0.1f);

        if (ratio < High)
        {
            list.WeaponSounds.Destroy(ref _accuracy, ClientSoundPhase.DataChanged);
            return false;
        }

        _accuracy ??= list.WeaponSounds.Play(
            gun.Index, null, list.FrameTick, ClientSoundPhase.DataChanged, script: "Weapon_FlameThrower.FireHitHard");
        return true;
    }

    private void StartFlame(ClientEntityList list, ClientEntity gun)
    {
        const ClientSoundPhase Phase = ClientSoundPhase.DataChanged;
        SoundPatches sounds = list.WeaponSounds;

        if (gun.Weapon.WeaponState == Secondary)
        {
            // `GetAppropriateWorldOrViewModel()->ParticleProp()->Create( "pyro_blast", … )` (`:2336`), which nothing stops.
            new WeaponEffect().Start(list, gun, "pyro_blast", Muzzle);
            sounds.Emit(gun.Index, AirBlast, Phase);
            return;
        }

        bool turned = _loop is not null && gun.CritFire != _loopCrit;
        if (turned)
        {
            StopFlame(list, gun, abrupt: true, Phase);
        }

        sounds.Destroy(ref _pilot, Phase);

        if (_start is null && _loop is null)
        {
            RestartFlame(list, gun);

            if (!turned)
            {
                _start = sounds.Play(gun.Index, Start, list.FrameTick, Phase);
                _start.ChangeVolume(0f, Crossfade);
            }

            _loop = sounds.Play(gun.Index, gun.CritFire ? CritLoop : Loop, list.FrameTick, Phase, volume: turned ? 1f : 0f);
            _loop.ChangeVolume(1f, turned ? 0f : Crossfade);
            _loopCrit = gun.CritFire;
        }

        if (gun.HitTarget == _playsHit)
        {
            return;
        }

        if (gun.HitTarget)
        {
            _hit = sounds.Play(
                gun.Index, null, list.FrameTick, Phase,
                script: list.WeaponAttribute(gun, "set_weapon_mode") == Rainbow ? "Weapon_Rainblower.FireHit" : "Weapon_FlameThrower.FireHit");
            _playsHit = true;
        }
        else
        {
            StopHitSound(list, gun, Phase);
        }
    }

    private void StopHitSound(ClientEntityList list, ClientEntity gun, ClientSoundPhase phase)
    {
        list.WeaponSounds.Destroy(ref _hit, phase);
        gun.HitTarget = false;
        _playsHit = false;
    }

    private void StopFlame(ClientEntityList list, ClientEntity gun, bool abrupt, ClientSoundPhase phase)
    {
        if ((_loop is not null || _start is not null) && !abrupt)
        {
            list.WeaponSounds.Emit(gun.Index, WindDown, phase);
        }

        list.WeaponSounds.Destroy(ref _loop, phase);
        list.WeaponSounds.Destroy(ref _start, phase);
        _flame.Stop(list, gun);
        _waterLevel = null;

        if (!abrupt)
        {
            StopHitSound(list, gun, phase);
        }
    }

    private void StartPilotLight(ClientEntityList list, ClientEntity gun)
    {
        if (_pilot is null)
        {
            StopFlame(list, gun, abrupt: false, ClientSoundPhase.DataChanged);
            _pilot = list.WeaponSounds.Play(gun.Index, Pilot, list.FrameTick, ClientSoundPhase.DataChanged);
        }
    }

    private void DestroySounds(ClientEntityList list, ClientEntity gun, ClientSoundPhase phase)
    {
        list.WeaponSounds.Destroy(ref _start, phase);
        list.WeaponSounds.Destroy(ref _loop, phase);
        list.WeaponSounds.Destroy(ref _pilot, phase);
        list.WeaponSounds.Destroy(ref _accuracy, phase);
        StopHitSound(list, gun, phase);
    }

    private static int AmmoOf(ClientEntity player, int type) =>
        type is >= 0 and < ClientEntity.MaxAmmoSlots ? player.PlayerNetworked.Ammo[type] : 0;
}
