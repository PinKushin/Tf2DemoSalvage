using System;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`ClientEffectsThink`: what a Dr. Grordbort weapon gives off now and then in the hands of the local player (B1073).</summary>
/// <remarks>
/// <code>
/// Deploy, or ItemPostFrame while not thinking:   m_bEffectsThinking = true;  the think at now + first
/// Holster:                                       m_bEffectsThinking = false, so the think that is still due ends there
/// the think:   not the local player's, or not thinking → over
///   CTFRaygun, CTFDRGPomson   first rand() % 5;  the next in 2 + rand() % 5;  the idle effect at "muzzle"        (tf_weapon_raygun.cpp:153-208)
///   CTFParticleCannon         the same times;  none while he taunts;  at one of "crit_frontspark1" to 4          (tf_weapon_particle_cannon.cpp:383-425)
///   CTFFlareGun, the Manmelter   first 0.25, the next in 0.25;  once it can fire again, "drg_bison_idle" and "drg_manmelter_idle", and
///                                 "Weapon_SniperRailgun.NonScoped" the first time since it was drawn or fired    (tf_weapon_flaregun.cpp:287-330)
///   CTFFlameThrower           first now, the next in 0.1 + RandomFloat( 1, 5 ) * ( 1 - rage );  with rage alone, "drg_bison_idle"
///                                                                                                                (tf_weapon_flamethrower.cpp:2650-2684)
/// </code>
/// The effect takes `GetParticleColor( 1 )` and `( 2 )`, his team's two. His commands run the think, so its clock is his `m_nTickBase`.
/// *The dice are ours*: the client's `rand()` and `RandomFloat` run on from whatever else it drew, which no demo carries.
/// </remarks>
public sealed class ClientWeaponSparks
{
    /// <summary>The systems it makes, which a map loads whether or not the demo's table lists them.</summary>
    public static System.Collections.Generic.IReadOnlyList<string> Systems { get; } =
        [Bison, Pomson, "drg_cow_idle", "drg_cow_idle_blue", Manmelter];

    private const string Bison = "drg_bison_idle", Pomson = "drg_pomson_idle", Manmelter = "drg_manmelter_idle", Muzzle = "muzzle";

    /// <summary>`WEAPON_IS_ACTIVE`, and `FLAREGUN_GRORDBORT` (`tf_weapon_flaregun.h:29`).</summary>
    private const int Active = 2, Grordbort = 2;

    private const float FlarePause = 0.25f;

    private readonly Kind _kind;
    private readonly UniformRandomStream _random = new();

    /// <summary>`m_bEffectsThinking`.</summary>
    private bool _thinking;

    /// <summary>`m_bReadyToFire`: the last shot, `m_flLastFireTime`, after which it hummed; null for false. Every `PrimaryAttack` clears it (`tf_weapon_flaregun.cpp:139-141`).</summary>
    internal float? Ready { get; set; }

    /// <summary>`SetContextThink`'s tick.</summary>
    private int _next;

    private ClientWeaponSparks(Kind kind) => _kind = kind;

    private enum Kind
    {
        Raygun,
        Pomson,
        Cannon,
        FlareGun,
        FlameThrower,
    }

    /// <summary>One for a weapon of a class that has the think, or null.</summary>
    /// <param name="className">The server class.</param>
    /// <returns>Its sparks.</returns>
    internal static ClientWeaponSparks? For(string? className) => className switch
    {
        "CTFRaygun" => new ClientWeaponSparks(Kind.Raygun),
        "CTFDRGPomson" => new ClientWeaponSparks(Kind.Pomson),
        "CTFParticleCannon" => new ClientWeaponSparks(Kind.Cannon),
        "CTFFlareGun" or "CTFFlareGun_Revenge" => new ClientWeaponSparks(Kind.FlareGun),
        "CTFFlameThrower" => new ClientWeaponSparks(Kind.FlameThrower),
        _ => null,
    };

    /// <summary>A frame's thinks.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="weapon">The weapon.</param>
    internal void Think(ClientEntityList list, ClientEntity weapon)
    {
        if (weapon.WeaponOwner != list.LocalPlayer || weapon.Weapon.State != Active || list.PlayerAt(weapon.WeaponOwner) is not { } owner)
        {
            (_thinking, Ready) = (false, null);
            return;
        }

        int now = owner.TickBase;

        if (!_thinking)
        {
            _thinking = true;
            _next = now + Ticks(list, First());
        }

        // A frame can hold several commands, and each thinks on its own tick, so the next is counted from when this one was due (D270).
        while (_next <= now)
        {
            Think(list, weapon, owner, _next);
        }
    }

    /// <summary>`PrimaryAttack` with his eyes under water, which fires nothing and still clears `m_bReadyToFire` (`tf_weapon_flaregun.cpp:125-141`): a held trigger hums at each think.</summary>
    public void AttackedUnderWater() => Ready = null;

    private void Think(ClientEntityList list, ClientEntity weapon, ClientEntity owner, int due)
    {
        switch (_kind)
        {
            case Kind.Raygun or Kind.Pomson:
                _next = due + Ticks(list, 2f + _random.RandomInt(0, 4));
                Spark(list, weapon, owner, _kind == Kind.Pomson ? Pomson : Bison, Muzzle);
                break;

            case Kind.Cannon:
                _next = due + Ticks(list, 2f + _random.RandomInt(0, 4));
                if (!owner.Conditions.Has(PlayerConditions.Taunting))
                {
                    Spark(
                        list, weapon, owner, weapon.Team == SceneTeams.Red ? "drg_cow_idle" : "drg_cow_idle_blue",
                        _random.RandomInt(0, 3) switch { 0 => "crit_frontspark1", 1 => "crit_frontspark2", 2 => "crit_frontspark3", _ => "crit_frontspark4" });
                }

                break;

            case Kind.FlareGun:
                _next = due + Ticks(list, FlarePause);
                Manmelted(list, weapon, owner, due);
                break;

            default:
                float calm = list.WeaponAttribute(weapon, "set_buff_type") > 0 ? 1f - (owner.RageMeter / 100f) : 1f;
                if (calm < 1f)
                {
                    Spark(list, weapon, owner, Bison, Muzzle);
                }

                _next = due + Ticks(list, 0.1f + (_random.RandomFloat(1f, 5f) * calm));
                break;
        }
    }

    private float First() => _kind switch
    {
        Kind.FlareGun => FlarePause,
        Kind.FlameThrower => 0f,
        _ => _random.RandomInt(0, 4),
    };

    private void Manmelted(ClientEntityList list, ClientEntity gun, ClientEntity owner, int now)
    {
        if (list.WeaponAttribute(gun, "set_weapon_mode") != Grordbort || gun.Weapon.NextPrimaryAttack > now * list.IntervalPerTick)
        {
            return;
        }

        Spark(list, gun, owner, Bison, Muzzle);
        new WeaponEffect().Start(list, gun, Manmelter, Muzzle);

        if (Ready is not { } heard || gun.Weapon.LastFireTime > heard)
        {
            Ready = gun.Weapon.LastFireTime;
            list.AddOwnSound(new OwnSound(gun.Index, string.Empty, "Weapon_SniperRailgun.NonScoped") { FromWeapon = true });
        }
    }

    private static void Spark(ClientEntityList list, ClientEntity weapon, ClientEntity owner, string system, string attachment) =>
        new WeaponEffect().Start(list, weapon, system, attachment, ProjectileTrails.TeamColours(owner.Team, other: true));

    /// <summary>`TIME_TO_TICKS`.</summary>
    private static int Ticks(ClientEntityList list, float seconds) => (int)(0.5f + (seconds / list.IntervalPerTick));
}
