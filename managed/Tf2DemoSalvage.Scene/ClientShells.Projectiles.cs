using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a projectile the client made itself carries past a shell's: `CTempEnts::ClientProjectile` (`c_te_legacytempents.cpp:1187-1228`).</summary>
public sealed class ProjectileFlight
{
    /// <summary>When it was made, and where: what its trail knows it by.</summary>
    public required (float CurTime, float X, float Y, float Z) Born { get; init; }

    /// <summary>The player who fired it, whom its trace passes over; −1 for none.</summary>
    public required int Shooter { get; init; }

    /// <summary>`m_nDamageType` of its impact: the team of the player `clientIndex` names, 0 when it names none.</summary>
    public int Team { get; init; }

    /// <summary>Its impact's number, or null for one with no `m_pszImpactEffect`.</summary>
    public int? Impact { get; init; }

    /// <summary>`FTENT_USEFASTCOLLISIONS`.</summary>
    public bool Fast { get; init; }

    /// <summary>`FTENT_COLLIDEPROPS`, which passes a player and every solid thing but a dynamic prop and a door.</summary>
    public bool PropsOnly { get; init; }

    /// <summary>`FTENT_COLLIDEKILL`, asked before `FTENT_ATTACHTOTARGET`, which every one has.</summary>
    public bool Kills { get; init; }

    /// <summary>`FTENT_COLLISIONGROUP` with `COLLISION_GROUP_DEBRIS`.</summary>
    public bool Debris { get; init; }

    /// <summary>Whether its model shows anything: false for `kRenderNone` and for `models/empty.mdl`.</summary>
    public bool Drawn { get; init; }

    /// <summary>`m_vecTempEntAcceleration`.</summary>
    public Vector3 Acceleration { get; set; }

    /// <summary>`FTENT_COLLIDEALL` or `FTENT_COLLIDEPROPS`, which one stuck in the world loses.</summary>
    public bool Collides { get; set; } = true;

    /// <summary>`m_iLastCollisionFrame`, 0 as `AllocZero` leaves it.</summary>
    public int LastTraced { get; set; }

    /// <summary>`m_vLastCollisionOrigin`, the map's origin until it has traced.</summary>
    public Vector3 LastEnd { get; set; }
}

/// <summary>
/// The projectiles the server hides and the client flies itself (B1032), each a `C_LocalTempEntity` with a trail on it:
/// - a syringe (`ClientsideProjectileSyringeCallback`, `tf_projectile_nail.cpp:121-142`), off the wire or the local player's own;
/// - the Dragon's Fury's fireball (`tf_projectile_dragons_fury.cpp:485-503`), which its networked entity asks for;
/// - an old demo's Bison and Pomson rings (`CreateClientSideEnergyRing`, `tf_projectile_energy_ring.cpp:387-441`).
/// </summary>
/// <remarks>
/// <code>
/// ClientsideProjectileCallback (tf_projectile_base.cpp:304-377)   nothing for an entity gone or dormant; from the "muzzle" of the player's active
///                             weapon unless he is the local player; gravity base * 800 as an ACCELERATION; model m_nMaterial; m_fFlags seconds
/// CTempEnts::ClientProjectile flags = COLLIDEALL | ATTACHTOTARGET | ALIGNTOMOTION: no FTENT_GRAVITY and no FTENT_FADEOUT
/// C_LocalTempEntity::Frame    velocity += acceleration * dt, then origin += velocity * dt; one trace in cl_fasttempentcollision frames, from where
///                             the last one ended; stopped: "Impact", StopEmission, and it stays in the world until `die`, or dies on the sky or an entity
/// </code>
/// **A syringe flies through a wall for up to four frames and is then put back on it**, as in TF2: the fast collisions look every fifth frame.
/// So how soon depends on the frame rate, and where it ends does not.
///
/// *Not here:* the syringe's `projectile_particle_name`, which no item TF2 ships has; and the local player's own from his gun's muzzle, which
/// `ShouldDrawLocalPlayer` asks for in a third-person view: they leave his eyes in every view, so that a seek agrees with playing.
/// </remarks>
public sealed partial class ClientShells
{
    /// <summary>`SYRINGE_MODEL`.</summary>
    private const string Syringe = "models/weapons/w_models/w_syringe_proj.mdl";

    /// <summary>`SYRINGE_GRAVITY * 800`, a constant and not `sv_gravity`.</summary>
    private const float SyringeGravity = 0.3f * 800f;

    /// <summary>`SYRINGE_VELOCITY`, and how far `GetProjectileFireSetup` looks for what it aims at.</summary>
    private const float SyringeSpeed = 1000f, AimReach = 2000f;

    /// <summary>`cl_fasttempentcollision`.</summary>
    private const int FastCollision = 5;

    /// <summary>`DMG_CRITICAL`, `DMG_ACID`'s bit (`shareddefs.h`).</summary>
    private const int CriticalDamage = 1 << 20;

    /// <summary>Where the impacts' numbers start, past any shot's: a syringe's by its dispatch, then the local player's own by its command.</summary>
    private const int WireImpacts = 1 << 23, OwnImpacts = 1 << 24;

    /// <summary>How many of the host's dispatches have been read.</summary>
    private int _dispatched;

    /// <summary>One in flight or stuck, by what its trail knows it by; null once it is freed.</summary>
    /// <param name="entity">Its entity index.</param>
    /// <param name="born">When it was made.</param>
    /// <returns>It, or null.</returns>
    public ThrownShell? Flying(int entity, (float CurTime, float X, float Y, float Z) born)
    {
        foreach (ThrownShell shell in _shells)
        {
            if (shell.Flight is { } flight && shell.Entity == entity && flight.Born == born)
            {
                return shell;
            }
        }

        return null;
    }

    /// <summary>Whether a frame has one to make.</summary>
    private bool Launches(DemoHost host, ClientEntityList list) =>
        list.OwnSyringes.Count + list.Fireballs.Count > 0 || _dispatched < host.Effects.Dispatches.All.Count;

    /// <summary>Makes what the frame asked for: the local player's own in its prediction, a fireball's in its think, the rest as the events fired.</summary>
    private void Launch(DemoHost host, ClientEntityList list, ShellWorld at, Func<int, int?, bool, Func<Vector3, Vector3, MeleeHit?>>? lines, ref ShotPoses? poses)
    {
        foreach (OwnSyringe own in list.OwnSyringes)
        {
            (Vector3 from, Vector3 velocity) = Aim(own, lines?.Invoke(own.Shooter, list.GameRules.UsesUpgrades ? own.Team : null, false));
            Shoot(
                host, Syringe, from, velocity, own.CurTime + 6f, SyringeTrail(own.Team, own.Critical),
                SyringeFlight(host, own.Shooter, own.Team, OwnImpacts + own.Tick, from), own.Team);
        }

        foreach (ClientFireball fireball in list.Fireballs)
        {
            Shoot(
                host, "models/empty.mdl", fireball.Origin, fireball.Velocity, host.CurTime + 2f, fireball.System,
                new ProjectileFlight { Born = BornAt(host, fireball.Origin), Shooter = fireball.Owner ?? -1, Debris = true });
        }

        for (IReadOnlyList<SceneEffectDispatch> all = host.Effects.Dispatches.All; _dispatched < all.Count; _dispatched++)
        {
            SceneEffectDispatch one = all[_dispatched];

            switch (host.EffectName(one.Name))
            {
                case "ClientProjectile_Syringe":
                    ShootSyringe(host, list, at, one, WireImpacts + _dispatched, ref poses);
                    break;

                case "ClientProjectile_EnergyRing":
                    ShootRing(host, list, one, WireImpacts + _dispatched, penetrates: true);
                    break;

                case "ClientProjectile_EnergyRingPomson":
                    ShootRing(host, list, one, WireImpacts + _dispatched, penetrates: false);
                    break;

                default:
                    break;
            }
        }
    }

    private void ShootSyringe(DemoHost host, ClientEntityList list, ShellWorld at, SceneEffectDispatch sent, int number, ref ShotPoses? poses)
    {
        if (list.Get(sent.Entity) is not { IsPlayer: true, IsDormant: false } player || host.ModelName(sent.Material) is not { } model)
        {
            Refuse("no player or model for a syringe");
            return;
        }

        Vector3 from = new(sent.Origin.X, sent.Origin.Y, sent.Origin.Z);

        if (player.Index != list.LocalPlayer && player.ActiveWeapon is { } weapon)
        {
            poses ??= ShotPoses.Of(host, at.Appearance);

            // ponytail: a gun with no `muzzle` gives its own origin, his feet; none is known, and one with no model here keeps the wire's place.
            from = at.Bodies.WeaponPoint(poses, player.Index, weapon, "muzzle")?.At ?? from;
        }

        Shoot(
            host, model, from, new Vector3(sent.Start.X, sent.Start.Y, sent.Start.Z), host.CurTime + sent.Flags,
            SyringeTrail(player.Team, (sent.DamageType & CriticalDamage) != 0), SyringeFlight(host, player.Index, player.Team, number, from), player.Team);
    }

    /// <summary>
    /// The entity is what a player owns, his gun, so the ring leaves the place sent, and its impact has no team. The Bison's dies on what it
    /// strikes and passes men and buildings; the Pomson's is as a syringe.
    /// </summary>
    private void ShootRing(DemoHost host, ClientEntityList list, SceneEffectDispatch sent, int number, bool penetrates)
    {
        if (list.Get(sent.Entity) is not { IsDormant: false } gun ||
            list.Get(host.OwnerEntityOf(gun.Index) ?? ClientEntity.NoParent) is not { IsPlayer: true } player || host.ModelName(sent.Material) is not { } model)
        {
            Refuse("no gun, owner or model for a ring");
            return;
        }

        string system = penetrates ? "drg_bison_projectile" : "drg_pomson_projectile";
        Vector3 from = new(sent.Origin.X, sent.Origin.Y, sent.Origin.Z);
        Shoot(
            host, model, from, new Vector3(sent.Start.X, sent.Start.Y, sent.Start.Z), host.CurTime + sent.Flags,
            (sent.DamageType & CriticalDamage) != 0 ? system + "_crit" : system,
            new ProjectileFlight
            {
                Born = BornAt(host, from),
                Shooter = player.Index,
                Impact = number,
                Fast = !penetrates,
                PropsOnly = penetrates,
                Kills = penetrates,
            },
            colours: (sent.ColourOne, sent.ColourTwo));
    }

    /// <summary>`TempEntAlloc` and what `ClientProjectile` sets on it, with its trail.</summary>
    private void Shoot(
        DemoHost host,
        string model,
        Vector3 from,
        Vector3 velocity,
        float die,
        string system,
        ProjectileFlight flight,
        int team = Red,
        ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? colours = null)
    {
        if (IsFull(owner: null))
        {
            return;
        }

        ThrownShell shot = new()
        {
            Index = _thrown++,
            Owner = null,
            Skin = team == Red ? 0 : 1,
            Model = model,
            Tick = host.PlaybackTick,
            Die = die,
            Origin = from,
            Velocity = velocity,
            Angles = Facing(velocity),
            Flight = flight,
        };
        Keep(shot);
        host.Effects.Dispatches.CreateOnTempEntity(shot.Entity, system, host.PlaybackTick, flight.Born, colours);
    }

    /// <summary>`m_TempEnts.AddToTail`.</summary>
    internal void Keep(ThrownShell shell) => _shells.Add(shell);

    private static ProjectileFlight SyringeFlight(DemoHost host, int shooter, int team, int number, Vector3 from) => new()
    {
        Born = BornAt(host, from),
        Shooter = shooter,
        Team = team,
        Impact = number,
        Fast = true,
        Drawn = true,
        Acceleration = new Vector3(0f, 0f, -SyringeGravity),
    };

    private static (float CurTime, float X, float Y, float Z) BornAt(DemoHost host, Vector3 at) => (host.CurTime, at.X, at.Y, at.Z);

    /// <summary>`GetSyringeTrailParticleName`'s own names (`tf_projectile_nail.cpp:108-116`): BLU's, or RED's for anyone else.</summary>
    private static string SyringeTrail(int team, bool critical) =>
        (team == SceneTeams.Blu ? "nailtrails_medic_blue" : "nailtrails_medic_red") + (critical ? "_crit" : string.Empty);

    /// <summary>The end of `GetProjectileFireSetup` (`tf_weaponbase.cpp:5766-5808`) and `FireNail`'s spread: where a syringe starts and how it goes.</summary>
    /// <param name="own">The syringe.</param>
    /// <param name="line">What a line from his eyes meets.</param>
    /// <returns>Its origin and its velocity.</returns>
    internal static (Vector3 From, Vector3 Velocity) Aim(OwnSyringe own, Func<Vector3, Vector3, MeleeHit?>? line)
    {
        (Vector3 forward, Vector3 right, Vector3 up) = Axes(own.Angles.X, own.Angles.Y, own.Angles.Z);
        Vector3 end = own.Eye + (forward * AimReach);
        Vector3 from = own.Eye + (own.Offset.X * forward) + (own.Offset.Y * right) + (own.Offset.Z * up);

        // "Only use the trace end if it wasn't too close, which results in visually bizarre forward angles".
        Vector3 aim = line?.Invoke(own.Eye, end) is { } met && Vector3.Distance(own.Eye, met.End) > 0.1f * AimReach ? met.End : end;
        Vector3 angles = Facing(aim - from);
        (float x, float y, float z) = AngleVectors.Forward(angles.X + own.Spread.Pitch, angles.Y + own.Spread.Yaw);
        return (from, SyringeSpeed * new Vector3(x, y, z));
    }

    /// <summary>`C_LocalTempEntity::Frame` (`c_te_legacytempents.cpp:295-625`) for what `ClientProjectile` leaves on one.</summary>
    /// <param name="shot">It.</param>
    /// <param name="flight">Its flight.</param>
    /// <param name="frameTime">The frame's length.</param>
    /// <param name="curTime">`gpGlobals->curtime`.</param>
    /// <param name="frame">`gpGlobals->framecount`.</param>
    /// <param name="trace">Its trace, asked only on a frame that looks.</param>
    /// <param name="kind">Whether what it met is the world, the sky, a door or dynamic prop, or anything else.</param>
    /// <returns>Where the trace that stopped it started, and what it met; null for one nothing stopped this frame.</returns>
    internal static (Vector3 From, MeleeHit Hit)? Fly(
        ThrownShell shot, ProjectileFlight flight, float frameTime, float curTime, int frame,
        Func<Vector3, Vector3, MeleeHit?> trace, Func<MeleeHit, Met> kind)
    {
        Vector3 from = shot.Origin;
        shot.Velocity += flight.Acceleration * frameTime;
        shot.Origin += shot.Velocity * frameTime;

        if (shot.Velocity != Vector3.Zero)
        {
            shot.Angles = Facing(shot.Velocity);
        }

        if (!flight.Collides || (flight.Fast && flight.LastTraced + FastCollision > frame))
        {
            return null;
        }

        if (flight.Fast)
        {
            from = flight.LastEnd == Vector3.Zero ? from : flight.LastEnd;
            flight.LastTraced = frame;
        }

        MeleeHit? met = trace(from, shot.Origin);
        Met what = met is null ? Met.Other : kind(met);

        if (met is not null && flight.PropsOnly && what == Met.Other)
        {
            return null;
        }

        flight.LastEnd = met?.End ?? shot.Origin;

        if (met is null)
        {
            return null;
        }

        shot.Origin = met.End;

        if (!flight.Kills && what == Met.World)
        {
            shot.Velocity = Vector3.Zero;
            flight.Acceleration = Vector3.Zero;
            flight.Collides = false;
        }
        else
        {
            shot.Die = curTime;
        }

        return (from, met);
    }

    /// <summary>What a projectile's trace met, as `C_LocalTempEntity::Frame` asks.</summary>
    internal enum Met
    {
        /// <summary>A player, a building, a brush entity that is no door: `FTENT_COLLIDEPROPS` passes it, and nothing sticks in it.</summary>
        Other,

        /// <summary>`CBaseDoor` or `CDynamicProp`.</summary>
        DoorOrProp,

        /// <summary>`DidHitWorld()`, a static prop with it, but not the sky.</summary>
        World,

        /// <summary>The world's `SURF_SKY`.</summary>
        Sky,
    }

    private static Met KindOf(ClientEntityList list, ClientShots? shots, MeleeHit hit)
    {
        if (hit.IsBrush && hit.World.BrushEntity < 0)
        {
            return shots?.IsSky(hit) is true ? Met.Sky : Met.World;
        }

        string? name = hit.Solid?.ClassName ?? list.Get(hit.World.BrushEntity)?.ClassName;
        return hit.Player is null && name is "CBaseDoor" or "CDynamicProp" ? Met.DoorOrProp : Met.Other;
    }

    /// <summary>One projectile's frame: moved, and what it struck marked and its trail ended.</summary>
    private static void Fly(
        DemoHost host, ClientEntityList list, ThrownShell shot, ProjectileFlight flight, ClientShots? shots,
        Func<int, int?, bool, Func<Vector3, Vector3, MeleeHit?>>? lines)
    {
        if (Fly(
                shot, flight, host.FrameTime, host.CurTime, list.FrameCount,
                (from, to) => lines?.Invoke(flight.Shooter, null, flight.Debris)(from, to), hit => KindOf(list, shots, hit)) is not { } stopped)
        {
            return;
        }

        if (flight.Impact is { } number)
        {
            shots?.Strike(host, number, flight.Shooter, flight.Team, stopped.From, stopped.Hit with { Reach = Reach(stopped.From, stopped.Hit.End) });
        }

        host.Effects.Dispatches.StopEmission(shot.Entity, host.PlaybackTick);
    }

    /// <summary>`Impact`'s own ray, 8 past where it ended and a tenth longer, as a server's impact has (<see cref="ServerImpacts"/>).</summary>
    private static Vector3 Reach(Vector3 from, Vector3 end)
    {
        float length = Vector3.Distance(from, end);
        return length > 0f ? from + ((end - from) / length * (length + 8f) * 1.1f) : end;
    }
}
