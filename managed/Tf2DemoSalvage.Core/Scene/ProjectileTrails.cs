using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>What a projectile's own tables send that its trail is chosen by (B1025).</summary>
/// <param name="Owner">`m_hOwnerEntity`, resolved.</param>
/// <param name="Critical">`m_bCritical`.</param>
/// <param name="Deflected">`m_iDeflected`: how often it was sent back.</param>
/// <param name="DeflectOwner">A grenade's `m_hDeflectOwner`, resolved.</param>
/// <param name="Thrower">A grenade's `m_hThrower`, resolved.</param>
/// <param name="Type">A pipebomb's `m_iType` (`tf_weapon_grenade_pipebomb.h:22-33`).</param>
/// <param name="Alight">An arrow's `m_bArrowAlight`.</param>
/// <param name="Charged">An energy ball's `m_bChargedShot`.</param>
/// <param name="ColourOne">Its `m_vColor1`.</param>
/// <param name="ColourTwo">Its `m_vColor2`.</param>
public readonly record struct ProjectileSent(
    int? Owner,
    bool Critical,
    int Deflected,
    int? DeflectOwner,
    int? Thrower,
    int Type,
    bool Alight,
    bool Charged,
    (float X, float Y, float Z) ColourOne,
    (float X, float Y, float Z) ColourTwo)
{
    /// <summary>A Dragon's Fury fireball's `m_vecSpawnOrigin` and `m_vecInitialVelocity`; zero for anything else.</summary>
    public ((float X, float Y, float Z) Origin, (float X, float Y, float Z) Velocity) Fireball { get; init; }
}

/// <summary>
/// The particles a projectile's client class starts on it (B1025): each `CreateTrails` and `CreateTrailParticles`, as its `OnDataChanged`
/// calls it, a sticky's pulse from its `Simulate`, and an arrow's end of its glow from its think.
/// </summary>
/// <remarks>
/// Each body is quoted by its lines beside it, and in `ProjectileTrailsConformanceTests`. The projectile's deletion stops what is left
/// (`EffectDispatchFeed.StopEmission`), as `~CParticleProperty` does.
///
/// A syringe's and an old demo's ring's are started by the temporary entity itself, and the Dragon's Fury fireball's by the one its think
/// asks for (<see cref="Think"/>, B1032); their names are here with the rest.
///
/// *Not here*: the arrow's streak, a `CSpriteTrail` the server sends (<see cref="SceneSpriteTrail"/>); the grappling hook's rope.
/// </remarks>
public sealed class ProjectileTrails
{
    /// <summary>`PATTACH_ABSORIGIN_FOLLOW` and `PATTACH_POINT_FOLLOW`.</summary>
    private const int AbsOriginFollow = 1, PointFollow = 4;

    /// <summary>`TF_GL_MODE_REMOTE_DETONATE` and `TF_GL_MODE_REMOTE_DETONATE_PRACTICE`, which `HasStickyEffects` names.</summary>
    private const int RemoteDetonate = 1, RemoteDetonatePractice = 2;

    /// <summary>`FLAREGUN_GRORDBORT` and `FLAREGUN_SCORCHSHOT` (`tf_weapon_flaregun.h:23-29`).</summary>
    private const int Manmelter = 2, ScorchShot = 3;

    /// <summary>`TF_COND_BLASTJUMPING` and the powerups `GetLiveTime` asks (`tf_shareddefs.h:771-803`).</summary>
    private const int BlastJumping = 81, RuneHaste = 91, RuneKing = 109, KingBuffed = 113;

    /// <summary>`MASK_WATER`: `CONTENTS_WATER | CONTENTS_MOVEABLE | CONTENTS_SLIME`.</summary>
    private const int WaterMask = 0x20 | 0x4000 | 0x10;

    /// <summary>`TF_PARTICLE_WEAPON_*` (`tf_weaponbase.h:256-259`).</summary>
    private static readonly (float X, float Y, float Z) BlueOne = (0.345f, 0.52f, 0.635f), BlueTwo = (0.145f, 0.427f, 0.55f),
        RedOne = (0.72f, 0.22f, 0.23f), RedTwo = (0.5f, 0.18f, 0.125f);

    /// <summary>
    /// Every system named here, which a map loads whether or not the demo's table lists it, but a thrown bread's `trail_basic_*`, which no
    /// file TF2 ships declares.
    /// </summary>
    public static IReadOnlyList<string> Systems { get; } =
    [
        "pipebombtrail_red", "pipebombtrail_blue", "stickybombtrail_red", "stickybombtrail_blue",
        "critical_pipe_red", "critical_pipe_blue", "critical_grenade_red", "critical_grenade_blue",
        "stickybomb_pulse_red", "stickybomb_pulse_blue",
        "rockettrail", "rockettrail_underwater", "halloween_rockettrail", "rockettrail_airstrike", "rockettrail_airstrike_line",
        "rockettrail_RocketJumper", "critical_rocket_red", "critical_rocket_blue", "eyeboss_projectile",
        "flaregun_trail_red", "flaregun_trail_blue", "flaregun_trail_crit_red", "flaregun_trail_crit_blue",
        "scorchshot_trail_red", "scorchshot_trail_blue", "scorchshot_trail_crit_red", "scorchshot_trail_crit_blue",
        "drg_manmelter_projectile", "flying_flaming_arrow", "healshot_trail_red", "healshot_trail_blue",
        "drg_cow_rockettrail_normal", "drg_cow_rockettrail_normal_blue", "drg_cow_rockettrail_charged", "drg_cow_rockettrail_charged_blue",
        "drg_bison_projectile", "drg_pomson_projectile", "dxhr_lightningball_parent_red", "dxhr_lightningball_parent_blue",
        "stunballtrail_red", "stunballtrail_blue", "stunballtrail_red_crit", "stunballtrail_blue_crit",
        "peejar_trail_red", "peejar_trail_blu", "peejar_trail_red_glow", "peejar_trail_blu_glow",
        "spell_fireball_small_red", "spell_fireball_small_blue", "spell_batball_throw_red", "spell_batball_throw_blue",
        "unusual_bubbles_green_fumes", "spell_teleport_red", "spell_teleport_blue",
        "spell_lightningball_parent_red", "spell_lightningball_parent_blue",
        "nailtrails_medic_red", "nailtrails_medic_blue", "nailtrails_medic_red_crit", "nailtrails_medic_blue_crit",
        "projectile_fireball", "projectile_fireball_crit_red", "projectile_fireball_crit_blue",
        "drg_bison_projectile_crit", "drg_pomson_projectile_crit",
    ];

    /// <summary>The Dragon's Fury's networked shot, whose client makes another to be seen.</summary>
    internal const string FireballClass = "CTFProjectile_BallOfFire";

    /// <summary>
    /// `m_flTempProjCreationTime` less the interpolation it adds: when a fireball was made. Null, the 0 of its constructor, for one whose
    /// `OnDataChanged` returned before setting it, which is due at once.
    /// </summary>
    private float? _fireballMade;

    /// <summary>`m_bTempProjCreated`.</summary>
    private bool _fireballSeen;

    /// <summary>`pEffect` or `pEffectTrail`, `pEffectCrit` or `m_pCritEffect`, and an orb's `m_pTrailParticle`, by place in the feed.</summary>
    private int? _trail, _crit, _orb;

    /// <summary>`m_iCachedDeflect`, 0 from the constructor.</summary>
    private int _deflected;

    /// <summary>`m_bPulsed`.</summary>
    private bool _pulsed;

    /// <summary>An orb's `m_iTeamNumPrev`.</summary>
    private int _team;

    /// <summary>The class's `OnDataChanged`, what of it is these.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="projectile">The projectile.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    /// <param name="received">A player as his fields now stand, whose items a hook on him asks.</param>
    internal void DataChanged(ClientEntityList list, ClientEntity projectile, bool created, Func<ClientEntity, ScenePlayer?>? received)
    {
        Thrown shot = new(list, projectile, received);
        bool deflected = _deflected != projectile.Shot.Deflected;

        if (projectile.Arrow != ArrowFamily.None)
        {
            Arrow(shot, created, deflected);
        }
        else if (projectile.Projectile == ProjectileKind.Pipebomb)
        {
            // Both of `:241-277`'s, for one made as already deflected; the second stops the first's.
            if (created)
            {
                Pipebomb(shot);
            }

            if (deflected)
            {
                Pipebomb(shot);
            }
        }
        else if (projectile.Projectile == ProjectileKind.Rocket)
        {
            // `CTFBaseRocket::OnDataChanged` (`tf_weaponbase_rocket.cpp:222-232`). A flare's own calls it once more on creation
            // (`c_tf_projectile_flare.cpp:46`), which stops the one just made and makes the same.
            if (created || deflected)
            {
                Rocket(shot, deflected);
            }

            Orb(shot, created);

            // `CTFProjectile_BallOfFire::OnDataChanged` (`tf_projectile_dragons_fury.cpp:458-483`).
            if (created && string.Equals(projectile.ClassName, FireballClass, StringComparison.Ordinal) &&
                projectile.Model?.LookupAttachment?.Invoke("empty") is > 0 && list.PlayerAt(projectile.Shot.Owner) is not null)
            {
                _fireballMade = projectile.Created?.CurTime;
            }
        }
        else if (created && string.Equals(projectile.ClassName, "CTFProjectile_EnergyRing", StringComparison.Ordinal))
        {
            EnergyRing(shot);
        }

        _deflected = projectile.Shot.Deflected;
    }

    /// <summary>`CTFGrenadePipebombProjectile::Simulate` (`tf_weapon_grenade_pipebomb.cpp:345-372`): an armed sticky pulses once.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="projectile">The projectile.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <remarks>`m_bDetonateOnPulse` is the server's.</remarks>
    internal void Simulate(ClientEntityList list, ClientEntity projectile, float curtime)
    {
        if (_pulsed || projectile.Projectile != ProjectileKind.Pipebomb || !IsSticky(projectile) ||
            projectile.ProjectileSpawnTime is not { } made || curtime - made < LiveTime(list, projectile))
        {
            return;
        }

        _pulsed = true;
        Create(new Thrown(list, projectile, null), projectile.Team == SceneTeams.Red ? "stickybomb_pulse_red" : "stickybomb_pulse_blue");
    }

    /// <summary>
    /// `CTFProjectile_BallOfFire::ClientThink` (`tf_projectile_dragons_fury.cpp:485-503`), what of it is drawn: the client's own fireball,
    /// once, on the first think at or past `m_flTempProjCreationTime`.
    /// </summary>
    /// <remarks>
    /// **The wait is for a model with an `empty` attachment**, and the one TF2 sends is a rocket's, which has none: `OnDataChanged` then
    /// leaves the time at 0, and the fireball is made on the first think after the entity. *Not here*: the recorder's own light
    /// (`DynamicLights`), and the whoosh of one passing by (<see cref="ClientEntityList.NearMisses"/>).
    /// </remarks>
    /// <param name="list">The client's entities.</param>
    /// <param name="projectile">The projectile.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="interpolation">`GetInterpolationAmount( 0 )`.</param>
    internal void Think(ClientEntityList list, ClientEntity projectile, float curtime, float interpolation)
    {
        if (_fireballSeen || !string.Equals(projectile.ClassName, FireballClass, StringComparison.Ordinal) ||
            curtime < (_fireballMade is { } made ? made + interpolation : 0f))
        {
            return;
        }

        _fireballSeen = true;
        ((float X, float Y, float Z) origin, (float X, float Y, float Z) velocity) = projectile.Shot.Fireball;
        list.AddFireball(new ClientFireball(
            projectile.Index,
            projectile.Shot.Owner,
            projectile.Shot.Critical ? Of(projectile.Team == SceneTeams.Blu, "projectile_fireball_crit_red", "projectile_fireball_crit_blue") : "projectile_fireball",
            new Vector3(origin.X, origin.Y, origin.Z),
            new Vector3(velocity.X, velocity.Y, velocity.Z)));
    }

    /// <summary>`C_TFProjectile_Arrow::ClientThink`'s: "Remove crit effect if we hit a wall" (`c_tf_projectile_arrow.cpp:107-112`).</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="arrow">The arrow.</param>
    internal void Struck(ClientEntityList list, ClientEntity arrow) => Stop(new Thrown(list, arrow, null), ref _crit);

    /// <summary>`HasStickyEffects` (`tf_weapon_grenade_pipebomb.h:53`).</summary>
    private static bool IsSticky(ClientEntity bomb) => bomb.Shot.Type is RemoteDetonate or RemoteDetonatePractice;

    /// <summary>`GetLiveTime` (`tf_weapon_grenade_pipebomb.cpp:1186-1210`), from the server's `tf_grenadelauncher_livetime`.</summary>
    private static float LiveTime(ClientEntityList list, ClientEntity bomb)
    {
        float live = list.ConVars?.Number("tf_grenadelauncher_livetime") ?? 0.8f;

        if (list.Get(bomb.Launcher ?? ClientEntity.NoParent) is { } launcher)
        {
            live = list.WeaponHook(launcher, "sticky_arm_time", live);
        }

        if (!list.GameRules.PowerupMode || list.PlayerAt(bomb.Shot.Thrower) is not { } thrower)
        {
            return live;
        }

        if (thrower.Conditions.Has(RuneHaste))
        {
            return live * 0.5f;
        }

        return thrower.Conditions.Has(RuneKing) || thrower.Conditions.Has(KingBuffed) ? live * 0.75f : live;
    }

    /// <summary>`CreateTrailParticles` (`:283-341`), and the stun ball's (`tf_weapon_bat.cpp:1012-1047`).</summary>
    private void Pipebomb(in Thrown shot)
    {
        ClientEntity bomb = shot.Entity;
        bool ball = bomb.ClassName is "CTFStunBall" or "CTFBall_Ornament";
        bool sticky = IsSticky(bomb);

        Stop(shot, ref _trail);
        Stop(shot, ref _crit);

        // The one who sent it back has it in his color, but for a sticky (`:202-210`, `:299-307`).
        int team = bomb.Shot.Deflected != 0 && (ball || bomb.Shot.Type != RemoteDetonate) && shot.List.PlayerAt(bomb.Shot.DeflectOwner) is { } sender
            ? sender.Team
            : bomb.Team;
        bool blue = team == SceneTeams.Blu;

        _trail = Create(shot, ball ? Of(blue, "stunballtrail_red", "stunballtrail_blue") : PipebombTrail(bomb, sticky, blue));

        if (!bomb.Shot.Critical)
        {
            return;
        }

        if (ball)
        {
            _crit = Create(shot, Of(blue, "stunballtrail_red_crit", "stunballtrail_blue_crit"));
        }
        else if (team is SceneTeams.Red or SceneTeams.Blu)
        {
            _crit = Create(
                shot, sticky ? Of(blue, "critical_grenade_red", "critical_grenade_blue") : Of(blue, "critical_pipe_red", "critical_pipe_blue"));
        }
    }

    /// <summary>Each class's `GetTrailParticleName`: the pipe's by whose it is now, its descendants' by their own team.</summary>
    private static string PipebombTrail(ClientEntity bomb, bool sticky, bool blue)
    {
        bool own = bomb.Team == SceneTeams.Blu, red = bomb.Team == SceneTeams.Red;

        return bomb.ClassName switch
        {
            // `tf_weapon_jar.cpp:766-775`, `:1155-1163`; the milk and the gas have the jar's.
            "CTFProjectile_Jar" or "CTFProjectile_JarMilk" or "CTFProjectile_JarGas" => Of(own, "peejar_trail_red", "peejar_trail_blu"),
            "CTFProjectile_Cleaver" => Of(own, "peejar_trail_red_glow", "peejar_trail_blu_glow"),

            // `tf_weapon_throwable.h:161`.
            "CTFProjectile_Throwable" or "CTFProjectile_ThrowableRepel" or "CTFProjectile_ThrowableBrick" or "CTFProjectile_ThrowableBreadMonster" =>
                Of(!red, "trail_basic_red", "trail_basic_blue"),

            // `tf_weapon_spellbook.cpp:1990`, `:2082-2433`, `:2624`, `:2742`.
            "CTFProjectile_SpellBats" or "CTFProjectile_SpellKartBats" => Of(!red, "spell_batball_throw_red", "spell_batball_throw_blue"),
            "CTFProjectile_SpellSpawnZombie" or "CTFProjectile_SpellSpawnHorde" or "CTFProjectile_SpellPumpkin" or "CTFProjectile_SpellMirv" or
                "CTFProjectile_SpellSpawnBoss" => "unusual_bubbles_green_fumes",
            "CTFProjectile_SpellMeteorShower" => Of(own, "spell_fireball_small_red", "spell_fireball_small_blue"),
            "CTFProjectile_SpellTransposeTeleport" => Of(!red, "spell_teleport_red", "spell_teleport_blue"),

            // `tf_weapon_grenade_pipebomb.cpp:198-235`.
            _ => sticky ? Of(blue, "stickybombtrail_red", "stickybombtrail_blue") : Of(blue, "pipebombtrail_red", "pipebombtrail_blue"),
        };
    }

    /// <summary>Which `CreateTrails` a rocket's class has; `CTFBaseRocket`'s own makes nothing (`tf_weaponbase_rocket.h:77`).</summary>
    private void Rocket(in Thrown shot, bool deflected)
    {
        ClientEntity rocket = shot.Entity;

        if (rocket.IsDormant)
        {
            return;
        }

        switch (rocket.ClassName)
        {
            case "CTFProjectile_Flare":
                Stop(shot, ref _trail);
                _trail = Create(shot, FlareTrail(shot));
                break;

            case "CTFProjectile_EnergyBall":
                EnergyBall(shot, deflected);
                break;

            case "CTFProjectile_Rocket" or "CTFProjectile_SentryRocket" or "CTFProjectile_MechanicalArmOrb" or "CTFProjectile_SpellFireball" or
                "CTFProjectile_SpellLightningOrb" or "CTFProjectile_SpellKartOrb":
                Smoke(shot);
                break;

            default:
                break;
        }
    }

    /// <summary>`GetFlareTrailParticleName` (`c_tf_projectile_flare.cpp:52-83`), by the gun's `set_weapon_mode`.</summary>
    private static string FlareTrail(in Thrown shot)
    {
        bool blue = shot.Entity.Team == SceneTeams.Blu, crit = shot.Entity.Shot.Critical;
        int type = shot.Launcher is { ClassName: "CTFFlareGun" or "CTFFlareGun_Revenge" } gun ? shot.List.WeaponAttribute(gun, "set_weapon_mode") : 0;

        return type switch
        {
            Manmelter => "drg_manmelter_projectile",
            ScorchShot => crit
                ? Of(blue, "scorchshot_trail_crit_red", "scorchshot_trail_crit_blue")
                : Of(blue, "scorchshot_trail_red", "scorchshot_trail_blue"),
            _ => crit ? Of(blue, "flaregun_trail_crit_red", "flaregun_trail_crit_blue") : Of(blue, "flaregun_trail_red", "flaregun_trail_blue"),
        };
    }

    /// <summary>`C_TFProjectile_EnergyBall::CreateTrails` (`c_tf_projectile_energy_ball.cpp:47-103`), its colors in points 9 and 10.</summary>
    private void EnergyBall(in Thrown shot, bool deflected)
    {
        ClientEntity ball = shot.Entity;
        bool other = ball.Team != SceneTeams.Red;

        Stop(shot, ref _trail);
        string system = ball.Shot.Charged
            ? Of(other, "drg_cow_rockettrail_charged", "drg_cow_rockettrail_charged_blue")
            : Of(other, "drg_cow_rockettrail_normal", "drg_cow_rockettrail_normal_blue");

        _trail = Create(shot, system, colours: deflected ? TeamColours(ball.Team) : (ball.Shot.ColourOne, ball.Shot.ColourTwo));
    }

    /// <summary>
    /// `C_TFProjectile_Rocket::CreateTrails` (`c_tf_projectile_rocket.cpp:48-144`). **Only the glow is kept and stopped**: sent back, a
    /// rocket's first smoke goes on beside its second.
    /// </summary>
    private void Smoke(in Thrown shot)
    {
        ClientEntity rocket = shot.Entity;

        Stop(shot, ref _crit);

        if (rocket.Model?.LookupAttachment?.Invoke("trail") is not (> 0 and int tail))
        {
            return;
        }

        (float x, float y, float z) = rocket.AbsOrigin;

        if (((shot.List.PointContents?.Invoke(x, y, z) ?? 0) & WaterMask) != 0 || rocket.Team == SceneTeams.Unassigned)
        {
            Create(shot, "rockettrail_underwater", tail);
        }
        else if (RocketTrail(shot) is { } trail)
        {
            Create(shot, trail, tail);

            if (string.Equals(trail, "rockettrail_airstrike", StringComparison.Ordinal) &&
                shot.List.PlayerAt(rocket.Shot.Owner) is { } owner && owner.Conditions.Has(BlastJumping))
            {
                Create(shot, "rockettrail_airstrike_line", tail);
            }
        }

        if (rocket.Shot.Critical)
        {
            _crit = Create(shot, rocket.Team switch
            {
                SceneTeams.Blu => "critical_rocket_blue",
                SceneTeams.Red => "critical_rocket_red",
                _ => "eyeboss_projectile",
            });
        }
    }

    /// <summary>The Halloween spell's, the Air Strike's, or the class's own (`:75-126`, `:150-163`).</summary>
    private static string? RocketTrail(in Thrown shot)
    {
        ClientEntityList list = shot.List;
        int? owner = shot.Entity.Shot.Owner;
        bool built = false;

        // `GetOwnerEntity()->IsBaseObject()`: a sentry gun's rocket asks its builder.
        if (list.Get(owner ?? ClientEntity.NoParent) is { ClassName: SceneBuilding.SentrygunClass } sentry)
        {
            built = true;
            owner = sentry.Builder;
        }

        if (list.HalloweenOrFullMoon() && shot.PlayerHook(owner, "halloween_pumpkin_explosions") > 0)
        {
            return "halloween_rockettrail";
        }

        if (!built && shot.Launcher is { } air && list.WeaponAttribute(air, "mini_rockets") != 0)
        {
            return "rockettrail_airstrike";
        }

        return shot.Entity.ClassName switch
        {
            // Null by its override: the orb is its own (`tf_weapon_mechanical_arm.h:99`, `tf_weapon_spellbook.cpp:3018`).
            "CTFProjectile_MechanicalArmOrb" or "CTFProjectile_SpellLightningOrb" => null,
            "CTFProjectile_SpellFireball" => Of(shot.Entity.Team == SceneTeams.Blu, "spell_fireball_small_red", "spell_fireball_small_blue"),
            "CTFProjectile_SpellKartOrb" => "halloween_rockettrail",
            _ => shot.Launcher is { } launcher && list.WeaponAttribute(launcher, "no_self_blast_dmg") != 0 ? "rockettrail_RocketJumper" : "rockettrail",
        };
    }

    /// <summary>
    /// The Short Circuit's orb (`tf_weapon_mechanical_arm.cpp:895-934`), made again for another team, and the lightning spell's
    /// (`tf_weapon_spellbook.cpp:3019-3027`).
    /// </summary>
    /// <remarks>
    /// The Short Circuit's `OnDataChanged` calls the whole of `CreateTrails` once more, its rocket half too: made in water or by a spell, it
    /// has two of those trails.
    /// ponytail: the engine destroys a turned orb's old effect at once (`StopEmissionAndDestroyImmediately`), where this one fades; the
    /// feed has no such stop, and gains one when a picture shows the difference.
    /// </remarks>
    private void Orb(in Thrown shot, bool created)
    {
        bool blue = shot.Entity.Team == SceneTeams.Blu;

        switch (shot.Entity.ClassName)
        {
            case "CTFProjectile_MechanicalArmOrb" when created || _team != shot.Entity.Team:
                _team = shot.Entity.Team;
                Rocket(shot, deflected: false);
                Stop(shot, ref _orb);
                _orb = Create(shot, Of(blue, "dxhr_lightningball_parent_red", "dxhr_lightningball_parent_blue"));
                break;

            // Outside the dormancy its base asks about, and kept once made.
            case "CTFProjectile_SpellLightningOrb" when created:
                _orb = Create(shot, Of(blue, "spell_lightningball_parent_red", "spell_lightningball_parent_blue"));
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// `CTFProjectile_EnergyRing::OnDataChanged` (`tf_projectile_energy_ring.cpp:338-385`): the Bison's or the Pomson's, by its owner's
    /// `energy_weapon_penetration`, in the gun's colors.
    /// </summary>
    /// <remarks>
    /// Never the crit's: `CTFBaseProjectile::m_bCritical` is not sent (`tf_projectile_base.cpp:32-44`), so the client's is false. The
    /// colors' second is asked first (`GetParticleColor( 0 )`), as written. *Not asked*: `GetModifiedRGBValue`, a paint, which no gun takes.
    /// </remarks>
    private static void EnergyRing(in Thrown shot)
    {
        ((float, float, float), (float, float, float))? colours = null;

        if (shot.Launcher is { } gun)
        {
            // `GetParticleColor` of nobody's gun is black (`tf_weaponbase.cpp:6592-6596`).
            ((float, float, float) one, (float, float, float) two) =
                shot.List.PlayerAt(gun.WeaponOwner) is { } holder ? TeamColours(holder.Team, other: true) : default;
            colours = (two, one);
        }

        Create(
            shot, shot.PlayerHook(shot.Entity.Shot.Owner, "energy_weapon_penetration") != 0 ? "drg_bison_projectile" : "drg_pomson_projectile",
            colours: colours);
    }

    /// <summary>
    /// `C_TFProjectile_Arrow::OnDataChanged` with `CreateCritTrail` (`c_tf_projectile_arrow.cpp:63-82`, `:163-193`), after the healing
    /// bolt's own (`:196-210`). The grappling hook is an arrow whose crit nothing sets.
    /// </summary>
    private void Arrow(in Thrown shot, bool created, bool deflected)
    {
        ClientEntity arrow = shot.Entity;
        string? team = arrow.Team switch { SceneTeams.Blu => "blue", SceneTeams.Red => "red", _ => null };

        if (created && team is not null && string.Equals(arrow.ClassName, "CTFProjectile_HealingBolt", StringComparison.Ordinal))
        {
            Create(shot, "healshot_trail_" + team);
        }

        if (created && arrow.Shot.Alight && arrow.Model?.LookupAttachment?.Invoke("muzzle") is (> 0 and int muzzle))
        {
            Create(shot, "flying_flaming_arrow", muzzle);
        }

        if (arrow.Shot.Critical && (created || deflected) && !arrow.IsDormant)
        {
            Stop(shot, ref _crit);

            if (team is not null)
            {
                _crit = Create(shot, "critical_rocket_" + team);
            }
        }
    }

    private static string Of(bool blue, string red, string blu) => blue ? blu : red;

    /// <summary>`TF_PARTICLE_WEAPON_*`: the ball asks for BLU, a gun for RED, and either has the rest in the other's.</summary>
    internal static ((float X, float Y, float Z) One, (float X, float Y, float Z) Two) TeamColours(int team, bool other = false) =>
        team == SceneTeams.Blu || (other && team != SceneTeams.Red) ? (BlueOne, BlueTwo) : (RedOne, RedTwo);

    private static int Create(
        in Thrown shot, string system, int? attachment = null, ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? colours = null) =>
        shot.List.Particles.Create(
            shot.Entity.Index, system, attachment is null ? AbsOriginFollow : PointFollow, attachment ?? -1, shot.List.FrameTick,
            projectile: shot.Entity.Created, colours: colours);

    private static void Stop(in Thrown shot, ref int? held)
    {
        if (held is { } index)
        {
            shot.List.Particles.StopCreated(shot.Entity.Index, index, shot.List.FrameTick);
            held = null;
        }
    }

    /// <summary>The projectile and what is asked of it.</summary>
    private readonly record struct Thrown(ClientEntityList List, ClientEntity Entity, Func<ClientEntity, ScenePlayer?>? Received)
    {
        /// <summary>`GetLauncher()`.</summary>
        public ClientEntity? Launcher => List.Get(Entity.Launcher ?? ClientEntity.NoParent);

        /// <summary>`CALL_ATTRIB_HOOK_INT_ON_OTHER` on a player, from 0.</summary>
        public int PlayerHook(int? player, string attributeClass) =>
            List.PlayerAt(player) is { } him && Received?.Invoke(him) is { } standing
                ? (int)MathF.Round(List.PlayerAttribute?.Invoke(standing, attributeClass) ?? 0f, MidpointRounding.ToEven)
                : 0;
    }
}
