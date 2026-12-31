using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a weapon's own `OnDataChanged` makes on it, by what the server sends of it (B1310).</summary>
/// <remarks>
/// <code>
/// CTFCompoundBow         m_bArrowAlight, none running →"v_flaming_arrow" on the view model, "flaming_arrow" on the weapon,
///                          and EmitSound( "ArrowLight" );   not alight → StopEmission              (tf_weapon_compound_bow.cpp:533-607)
/// CTFSniperRifleClassic  m_bCharging → "tfc_sniper_charge_red" or "_blue" at "laser", by its team;
///                          else StopEmissionAndDestroyImmediately                                   (tf_weapon_sniperrifle.cpp:1858-1864, :2047-2064)
/// CTFParticleCannon      in the hand of one alive, m_iChargeEffect moved → "drg_cowmangler_muzzleflash_chargeup" at "muzzle"
///                                                                                                   (tf_weapon_particle_cannon.cpp:244-251, :365-378)
/// CTFFlareGun_Revenge    more revenge crits than at its last → WeaponSound( SPECIAL1 ), "drg_manmelter_vacuum_flames" at "muzzle"
///                                                                                                   (tf_weapon_flaregun.cpp:602-631)
/// CTFRocketPack          m_flInitLaunchTime moved → the last ones stopped;  "rocketpack_exhaust" at "charge_LA" and "charge_RA" of
///                          m_hExtraWearable;   "rocketpack_landed" of its owner, or a WeaponReset → stopped
///                                                                                                   (tf_weapon_rocketpack.cpp:105-131, :268-365)
/// </code>
/// *Interpolated*: the Manmelter's sound comes from the gun and not from who holds it, who is in the same place.
/// What only the local player's prediction starts is in the other half.
/// </remarks>
public sealed partial class ClientHeldEffects
{
    private const string Muzzle = "muzzle", Exhaust = "rocketpack_exhaust", Absorb = "drg_manmelter_vacuum_flames";

    /// <summary>`WEAPON_IS_ACTIVE`, and `PATTACH_POINT_FOLLOW`.</summary>
    private const int Active = 2, PointFollow = 4;

    private readonly Kind _kind;

    /// <summary>`m_pBurningArrowEffect`, `m_pChargedEffect`, `m_pCannonFuseSparkEffect` or `m_pParticleBeamEffect`.</summary>
    private readonly WeaponEffect _effect = new();

    /// <summary>`m_iChargeEffectBase`, or `m_nOldRevengeCrits`.</summary>
    private int _count;

    /// <summary>`m_flOldInitLaunchTime`.</summary>
    private float _launch;

    /// <summary>`m_hLeftTrail` and `m_hRightTrail`, and the pack they are on.</summary>
    private (int Pack, int Left, int Right)? _trails;

    private ClientHeldEffects(Kind kind) => _kind = kind;

    private enum Kind
    {
        Bow,
        Classic,
        Cannon,
        Manmelter,
        RocketPack,
        LooseCannon,
        ShortCircuit,
    }

    /// <summary>The systems it makes, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } =
    [
        "flaming_arrow", "v_flaming_arrow", "tfc_sniper_charge_red", "tfc_sniper_charge_blue", "drg_cowmangler_muzzleflash_chargeup", Absorb, Exhaust,
        Fuse, Smoke, Vacuum, Shock, ShockHit,
    ];

    /// <summary>One for a weapon of a class that has any, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <returns>Its effects.</returns>
    internal static ClientHeldEffects? For(string? className) => className switch
    {
        "CTFCompoundBow" => new ClientHeldEffects(Kind.Bow),
        "CTFSniperRifleClassic" => new ClientHeldEffects(Kind.Classic),
        "CTFParticleCannon" => new ClientHeldEffects(Kind.Cannon),
        "CTFFlareGun_Revenge" => new ClientHeldEffects(Kind.Manmelter),
        "CTFRocketPack" => new ClientHeldEffects(Kind.RocketPack),
        "CTFCannon" => new ClientHeldEffects(Kind.LooseCannon),
        "CTFMechanicalArm" => new ClientHeldEffects(Kind.ShortCircuit),
        _ => null,
    };

    /// <summary>The class's `OnDataChanged`, after its base's.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity weapon, float curtime = 0f)
    {
        switch (_kind)
        {
            case Kind.Bow:
                Burn(list, weapon);
                break;

            case Kind.Classic:
                ManageChargeBeam(list, weapon, weapon.Weapon.Charging);
                break;

            case Kind.Cannon:
                Charge(list, weapon);
                break;

            case Kind.Manmelter:
                Absorbed(list, weapon);
                break;

            case Kind.RocketPack:
                Launch(list, weapon);
                break;

            case Kind.ShortCircuit:
                Zap(list, weapon, curtime);
                break;

            default:
                break;
        }
    }

    /// <summary>`WeaponReset`: what it clears of these.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    internal void Reset(ClientEntityList list, ClientEntity weapon)
    {
        weapon.ArrowAlight = false;
        weapon.ChargeBegan = 0f;

        if (_kind == Kind.Classic)
        {
            weapon.Weapon.Charging = false;
            ManageChargeBeam(list, weapon, charging: false);
        }
        else if (_kind == Kind.RocketPack && list.PlayerAt(weapon.WeaponOwner) is not null)
        {
            // With nobody to own it, it returns before any of this (`tf_weapon_rocketpack.cpp:108-110`).
            weapon.Weapon.InitLaunchTime = _launch = 0f;
            StopTrails(list);
        }
        else if (_kind == Kind.LooseCannon)
        {
            weapon.Weapon.DetonateTime = 0f;
            LightFuse(list, weapon, lit: false);
        }
        else if (_kind == Kind.Manmelter)
        {
            Pull(list, weapon, on: false);
        }
    }

    /// <summary>`UpdateOnRemove`, and the Classic's destructor.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    internal void Removed(ClientEntityList list, ClientEntity weapon)
    {
        if (_kind is Kind.Classic or Kind.ShortCircuit)
        {
            _effect.Destroy(list, weapon);
            _second.Destroy(list, weapon);
        }
        else
        {
            _effect.Stop(list, weapon);
            _second.Stop(list, weapon);
        }

        list.WeaponSounds.Destroy(ref _loop, ClientSoundPhase.Network);
        StopTrails(list);
    }

    /// <summary>`CleanupParticles`, which "rocketpack_landed" runs as well.</summary>
    /// <param name="list">The client's entities.</param>
    internal void StopTrails(ClientEntityList list)
    {
        if (_trails is { } trails)
        {
            list.Particles.StopCreated(trails.Pack, trails.Left, list.FrameTick);
            list.Particles.StopCreated(trails.Pack, trails.Right, list.FrameTick);
            _trails = null;
        }
    }

    /// <summary>`Holster` on the local player's client, of what it ends of these: the arrow's fire (`tf_weapon_compound_bow.cpp:370-384`), the Classic's
    /// beam (`tf_weapon_sniperrifle.cpp:1981-1986`), a Cow Mangler's charge (`tf_weapon_particle_cannon.cpp:97-122`), a Manmelter's pull
    /// (`tf_weapon_flaregun.cpp:425`) and a Loose Cannon's fuse (`tf_weapon_grenadelauncher.cpp:136`).</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon put away.</param>
    /// <remarks>`SetArrowAlight` does nothing while the bow shoots (`:645-651`), when `LaunchGrenade` has put it out already.</remarks>
    public void Holster(ClientEntityList list, ClientEntity weapon)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(weapon);

        weapon.ArrowAlight = false;
        weapon.ChargeBegan = 0f;
        Pull(list, weapon, on: false);
        LightFuse(list, weapon, lit: false);

        if (_kind == Kind.Classic)
        {
            ManageChargeBeam(list, weapon, charging: false);
        }
    }

    /// <summary>`CTFSniperRifleClassic::ManageChargeBeam`, which the local player's own `WeaponReset` runs too.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="rifle">The rifle.</param>
    /// <param name="charging">`m_bCharging`.</param>
    public void ManageChargeBeam(ClientEntityList list, ClientEntity rifle, bool charging)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(rifle);

        if (!charging)
        {
            _effect.Destroy(list, rifle);
        }
        else if (!_effect.Runs)
        {
            _effect.Start(list, rifle, rifle.Team == SceneTeams.Red ? "tfc_sniper_charge_red" : "tfc_sniper_charge_blue", "laser");
        }
    }

    private void Burn(ClientEntityList list, ClientEntity bow)
    {
        if (!bow.ArrowAlight)
        {
            _effect.Stop(list, bow);
        }
        else if (!_effect.Runs)
        {
            // `LookupAttachment( "muzzle" )` (`:594`) is not asked: it is the bow's and not that of the arms holding it (`econ_entity.cpp:1967-1973`),
            // and all three models of TF2's bows have one (items 56, 1005 and 1092: `c_bow`, `c_bow_xmas`, `c_bow_thief`).
            _effect.Start(list, bow, "flaming_arrow", Muzzle, inHisEyes: "v_flaming_arrow");
            list.AddOwnSound(new OwnSound(bow.Index, string.Empty, "ArrowLight") { FromWeapon = true, Phase = ClientSoundPhase.DataChanged });
        }
    }

    private void Charge(ClientEntityList list, ClientEntity cannon)
    {
        // `IsCarrierAlive` asks his health (`c_basecombatweapon.cpp:187-193`).
        if (list.PlayerAt(cannon.WeaponOwner) is { Health: > 0 } owner && cannon.Weapon.State == Active && cannon.ChargeEffect != _count)
        {
            Dispatch(list, cannon, owner, "drg_cowmangler_muzzleflash_chargeup");
            _count = cannon.ChargeEffect;
        }
    }

    private void Absorbed(ClientEntityList list, ClientEntity gun)
    {
        if (list.PlayerAt(gun.WeaponOwner) is not { } owner)
        {
            return;
        }

        if (_count < owner.RevengeCrits)
        {
            list.WeaponSounds.Emit(gun.Index, "special1", ClientSoundPhase.DataChanged);
            Dispatch(list, gun, owner, Absorb);
        }

        _count = owner.RevengeCrits;
    }

    private void Launch(ClientEntityList list, ClientEntity weapon)
    {
#pragma warning disable S1244 // `if ( m_flOldInitLaunchTime != m_flInitLaunchTime )`
        if (_launch == weapon.Weapon.InitLaunchTime)
#pragma warning restore S1244
        {
            return;
        }

        StopTrails(list);
        _launch = weapon.Weapon.InitLaunchTime;

        if (weapon.ExtraWearable is { } pack && list.Get(pack) is not null)
        {
            _trails = (pack, Trail("charge_LA"), Trail("charge_RA"));

            int Trail(string at) => list.Particles.Create(pack, Exhaust, PointFollow, -1, list.FrameTick, whoeverWatches: true, named: at);
        }
    }

    /// <summary>`DispatchParticleEffect( …, GetAppropriateWorldOrViewModel(), "muzzle", GetParticleColor( 1 ), GetParticleColor( 2 ) )`, which nothing stops.</summary>
    /// <remarks>
    /// Of `GetParticleColor` (`tf_weaponbase.cpp:6592-6634`) the item's tint is not asked, which no item of these guns has and no paint can goes on, nor
    /// whether there is an item, which each of these has always been.
    /// </remarks>
    private static void Dispatch(ClientEntityList list, ClientEntity weapon, ClientEntity owner, string system) =>
        new WeaponEffect().Start(list, weapon, system, Muzzle, ProjectileTrails.TeamColours(owner.Team, other: true));
}
