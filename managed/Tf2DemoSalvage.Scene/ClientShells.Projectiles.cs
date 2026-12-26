using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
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

    /// <summary>`GetOwnerEntity()` where that is his gun and not he: an old demo's ring's. Null for the rest.</summary>
    public int? Gun { get; init; }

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

    /// <summary>
    /// `FTENT_COLLIDEALL` or `FTENT_COLLIDEPROPS`. One stuck in the world loses the first (`:543`); one with the second never sticks, as it
    /// also has `FTENT_COLLIDEKILL`.
    /// </summary>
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
/// **The local player's own is two**, one from his eyes for the view in them and one from his gun's muzzle for every other, as
/// `ShouldDrawLocalPlayer()` picks when it is fired: the view can change since, and a seek has none (`docs/ABOVE-VALVE.md`).
///
/// *Not here:* the syringe's `projectile_particle_name`, which no item TF2 ships has.
/// </remarks>
public sealed partial class ClientShells
{
    /// <summary>`SYRINGE_MODEL`.</summary>
    private const string Syringe = "models/weapons/w_models/w_syringe_proj.mdl";

    /// <summary>`SYRINGE_GRAVITY * 800`, a constant and not `sv_gravity`.</summary>
    private const float SyringeGravity = 0.3f * 800f;

    /// <summary>`SYRINGE_VELOCITY`, and how far `GetProjectileFireSetup` looks for what it aims at.</summary>
    private const float SyringeSpeed = 1000f, AimReach = 2000f;

    /// <summary>`DMG_CRITICAL`, `DMG_ACID`'s bit (`shareddefs.h`).</summary>
    private const int CriticalDamage = 1 << 20;

    /// <summary>Where the impacts' numbers start, past any shot's: a syringe's by its dispatch, then the local player's own by its command.</summary>
    private const int WireImpacts = 1 << 23, OwnImpacts = 1 << 24;

    /// <summary>`cl_fasttempentcollision` now.</summary>
    /// <param name="client">The watcher's cvars, null for one never set; null for no watcher.</param>
    /// <returns>Frames.</returns>
    internal static int FastCollisionOf(Func<string, string?>? client)
    {
        const string Name = "cl_fasttempentcollision";
        return (int)(client?.Invoke(Name) is { } set ? ConVarNumber.GetFloat(set) : EngineConVars.ByName(Name).Number);
    }

    /// <summary>What a frame's traces are against, read by the first to ask.</summary>
    private struct FrameLines(ClientShots? shots)
    {
        private Func<int, int, int?, bool, Func<Vector3, Vector3, MeleeHit?>>? _stood;

        /// <summary>The frame's shots, or null.</summary>
        public readonly ClientShots? Shots => shots;

        /// <summary><see cref="ClientShots.BoxLinesOf"/>'s for one asker; meets nothing before a map.</summary>
        public Func<Vector3, Vector3, MeleeHit?> For(DemoHost host, int passed, int player, int? spared, bool debris) =>
            (_stood ??= shots?.BoxLinesOf(host))?.Invoke(passed, player, spared, debris) ?? (static (_, _) => null);
    }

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
    private static bool Launches(DemoHost host, ClientEntityList list) =>
        list.OwnSyringes.Count + list.Fireballs.Count > 0 || host.Effects.Dispatches.FrameStart < host.Effects.Dispatches.All.Count;

    /// <summary>Makes what the frame asked for: the local player's own in its prediction, a fireball's in its think, the rest as the events fired.</summary>
    private void Launch(DemoHost host, ClientEntityList list, ShellWorld at, ref FrameLines lines, ref ShotPoses? poses)
    {
        foreach (OwnSyringe own in list.OwnSyringes)
        {
            (Vector3 from, Vector3 velocity) = Aim(
                own, lines.For(host, own.Shooter, own.Shooter, list.GameRules.UsesUpgrades ? own.Team : null, debris: false));
            string trail = SyringeTrail(own.Team, own.Critical);

            // His callback asks `ShouldDrawLocalPlayer()`, which is the view's and a seek does not know: one is made for each answer. His
            // eyes' strikes and marks; the other, from his gun's muzzle, only flies and stops.
            if (Shoot(
                    host, Syringe, from, velocity, own.CurTime + 6f, trail,
                    SyringeFlight(host, own.Shooter, own.Team, OwnImpacts + own.Tick, from), own.Team, seen: (own.Shooter, SeenFrom.HisEyes)))
            {
                Vector3 outside = list.Get(own.Shooter) is { } shooter ? Muzzle(host, at, shooter, ref poses) ?? from : from;
                Shoot(
                    host, Syringe, outside, velocity, own.CurTime + 6f, trail,
                    SyringeFlight(host, own.Shooter, own.Team, number: null, outside), own.Team, seen: (own.Shooter, SeenFrom.OutsideHim));
            }
        }

        foreach (ClientFireball fireball in list.Fireballs)
        {
            Shoot(
                host, "models/empty.mdl", fireball.Origin, fireball.Velocity, host.CurTime + 2f, fireball.System,
                new ProjectileFlight { Born = BornAt(host, fireball.Origin), Shooter = fireball.Owner ?? -1, Debris = true });
        }

        // The frame's own: what fired before a map was there was made in no world, and is not made late.
        IReadOnlyList<SceneEffectDispatch> all = host.Effects.Dispatches.All;

        for (int index = host.Effects.Dispatches.FrameStart; index < all.Count; index++)
        {
            SceneEffectDispatch one = all[index];

            switch (host.EffectName(one.Name))
            {
                case "ClientProjectile_Syringe":
                    ShootSyringe(host, list, at, one, WireImpacts + index, ref poses);
                    break;

                case "ClientProjectile_EnergyRing":
                    ShootRing(host, list, one, WireImpacts + index, penetrates: true);
                    break;

                case "ClientProjectile_EnergyRingPomson":
                    ShootRing(host, list, one, WireImpacts + index, penetrates: false);
                    break;

                default:
                    break;
            }
        }
    }

    /// <summary>`GetActiveWeapon()->GetAttachment( "muzzle" )`; null for a player with no weapon, or one with no model or no `muzzle` here.</summary>
    /// <remarks>
    /// ponytail: a gun with no `muzzle` gives its own origin, his feet; none is known, and one with no model here keeps the place sent.
    /// </remarks>
    private static Vector3? Muzzle(DemoHost host, ShellWorld at, ClientEntity player, ref ShotPoses? poses)
    {
        if (player.ActiveWeapon is not { } weapon)
        {
            return null;
        }

        poses ??= ShotPoses.Of(host, at.Appearance);
        return at.Bodies.WeaponPoint(poses, player.Index, weapon, "muzzle")?.At;
    }

    private void ShootSyringe(DemoHost host, ClientEntityList list, ShellWorld at, SceneEffectDispatch sent, int number, ref ShotPoses? poses)
    {
        if (list.Get(sent.Entity) is not { IsPlayer: true, IsDormant: false } player || host.ModelName(sent.Material) is not { } model)
        {
            Refuse("no player or model for a syringe");
            return;
        }

        Vector3 from = new(sent.Origin.X, sent.Origin.Y, sent.Origin.Z);

        // One sent of the local player's own is not known: the server leaves him out.
        if (player.Index != list.LocalPlayer)
        {
            from = Muzzle(host, at, player, ref poses) ?? from;
        }

        Shoot(
            host, model, from, new Vector3(sent.Start.X, sent.Start.Y, sent.Start.Z), host.CurTime + sent.Flags,
            SyringeTrail(player.Team, (sent.DamageType & CriticalDamage) != 0), SyringeFlight(host, player.Index, player.Team, number, from), player.Team);
    }

    /// <summary>
    /// The entity is what a player owns, his gun, so the ring leaves the place sent, its impact has no team, and its trace is given the gun: it
    /// passes the shooter, who owns that, and not what he owns himself. The Bison's dies on what it strikes and passes men and buildings; the
    /// Pomson's is as a syringe.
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
                Gun = gun.Index,
                Impact = number,
                Fast = !penetrates,
                PropsOnly = penetrates,
                Kills = penetrates,
            },
            colours: (sent.ColourOne, sent.ColourTwo));
    }

    /// <summary>`TempEntAlloc` and what `ClientProjectile` sets on it, with its trail; false for a full pool.</summary>
    private bool Shoot(
        DemoHost host,
        string model,
        Vector3 from,
        Vector3 velocity,
        float die,
        string system,
        ProjectileFlight flight,
        int team = Red,
        ((float X, float Y, float Z) One, (float X, float Y, float Z) Two)? colours = null,
        (int Player, SeenFrom From)? seen = null)
    {
        if (seen?.From != SeenFrom.OutsideHim && IsFull(seen?.Player))
        {
            return false;
        }

        ThrownShell shot = new()
        {
            Index = _thrown++,
            Owner = seen?.Player,
            Seen = seen?.From ?? default,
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
        host.Effects.Dispatches.CreateOnTempEntity(
            shot.Entity, system, host.PlaybackTick, flight.Born, colours, seen?.Player, seen?.From == SeenFrom.HisEyes);
        return true;
    }

    /// <summary>`m_TempEnts.AddToTail`.</summary>
    internal void Keep(ThrownShell shell) => _shells.Add(shell);

    private static ProjectileFlight SyringeFlight(DemoHost host, int shooter, int team, int? number, Vector3 from) => new()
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
    /// <param name="every">`cl_fasttempentcollision`.</param>
    /// <param name="frame">`gpGlobals->framecount`.</param>
    /// <param name="trace">Its trace, asked only on a frame that looks.</param>
    /// <param name="kind">Whether what it met is the world, the sky, a door or dynamic prop, or anything else.</param>
    /// <returns>Where the trace that stopped it started, and what it met; null for one nothing stopped this frame.</returns>
    internal static (Vector3 From, MeleeHit Hit)? Fly(
        ThrownShell shot, ProjectileFlight flight, float frameTime, float curTime, int every, int frame,
        Func<Vector3, Vector3, MeleeHit?> trace, Func<MeleeHit, Met> kind)
    {
        Vector3 from = shot.Origin;
        Drift(shot, flight, frameTime);

        if (!Looks(flight, every, frame))
        {
            return null;
        }

        if (flight.Fast && every > 0)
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

    /// <summary>Its frame's move, `FTENT_ALIGNTOMOTION` with it.</summary>
    private static void Drift(ThrownShell shot, ProjectileFlight flight, float frameTime)
    {
        shot.Velocity += flight.Acceleration * frameTime;
        shot.Origin += shot.Velocity * frameTime;

        if (shot.Velocity != Vector3.Zero)
        {
            shot.Angles = Facing(shot.Velocity);
        }
    }

    /// <summary>`bShouldCollide`: whether it traces this frame.</summary>
    private static bool Looks(ProjectileFlight flight, int every, int frame) =>
        flight.Collides && !(flight.Fast && every > 0 && flight.LastTraced + every > frame);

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

    /// <summary>
    /// What `dynamic_cast` finds a `CBaseDoor` or a `CDynamicProp`: those, and the networked classes under the second (`C_BasePropDoor`,
    /// `c_props.cpp:121`; `C_PropVehicleChoreoGeneric`, `c_vehicle_choreo_generic.cpp:34`; `CTFItem`, `tf_item.h:28`, whose one is the flag). A server
    /// class with no table of its own arrives as the one above it.
    /// </summary>
    private static readonly HashSet<string> DoorsAndProps = new(StringComparer.Ordinal)
    {
        "CBaseDoor", "CDynamicProp", "CBasePropDoor", "CPropVehicleChoreoGeneric", "CTFItem", "CCaptureFlag",
    };

    /// <summary>What a trace met.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="shots">Whose map says which face is sky.</param>
    /// <param name="hit">What it met.</param>
    /// <returns>Its kind.</returns>
    internal static Met KindOf(ClientEntityList list, ClientShots? shots, MeleeHit hit)
    {
        if (hit.IsBrush && hit.World.BrushEntity < 0)
        {
            return shots?.IsSky(hit) is true ? Met.Sky : Met.World;
        }

        return hit.Player is null && (hit.Solid?.ClassName ?? list.Get(hit.World.BrushEntity)?.ClassName) is { } name && DoorsAndProps.Contains(name)
            ? Met.DoorOrProp
            : Met.Other;
    }

    /// <summary>One projectile's frame that looks: moved, and what it struck marked and its trail ended.</summary>
    private static void Look(
        DemoHost host, ClientEntityList list, ThrownShell shot, ProjectileFlight flight, int every, ref FrameLines lines)
    {
        ClientShots? shots = lines.Shots;
        if (Fly(
                shot, flight, host.FrameTime, host.CurTime, every, list.FrameCount,
                lines.For(host, flight.Gun ?? flight.Shooter, flight.Shooter, spared: null, flight.Debris),
                hit => KindOf(list, shots, hit)) is not { } stopped)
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
