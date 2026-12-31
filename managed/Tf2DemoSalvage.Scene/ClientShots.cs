using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a map gives the client's shots to trace against: its geometry, the game's weapon scripts, its surfaces.</summary>
/// <param name="Level">The map's geometry, static props included.</param>
/// <param name="Tracing">The game's weapon scripts, read once for every host.</param>
/// <param name="Texinfo">The map's texinfo, whose sky flag stops a bolt's arrow.</param>
public sealed record ShotWorld(MapLevel Level, HitscanTracers Tracing, IReadOnlyList<BspTexinfo> Texinfo)
{
    /// <summary>The players' hitboxes; null for a map with no models, where a player's collision box stands in.</summary>
    public HostBodies? Bodies { get; init; }

    /// <summary>A surface property's index by its name, −1 for none.</summary>
    public Func<string, int> SurfaceIndex { get; init; } = static _ => -1;

    /// <summary>A model's first solid, which a `SOLID_VPHYSICS` entity is traced by; null for one with none.</summary>
    public Func<string, IvpStaticPropCollide?> Collide { get; init; } = static _ => null;

    /// <summary>
    /// A model's own `$surfaceprop`, as a surface index: the surface `ClipRayToCollideable` (engine.dll `0x18018f510`) gives a studio entity
    /// struck by its box or its collide and not by a hitbox; −1 for none.
    /// </summary>
    public Func<string, int> ModelSurface { get; init; } = static _ => -1;
}

/// <summary>
/// The client's bullets, impacts and arrows, made as each temp entity fires (D283 group G): `C_TEFireBullets::PostDataUpdate`
/// (`c_tf_fx.cpp:48-58`) runs `FX_FireBullets` (`tf_fx_shared.cpp:158-405`) on `DATA_UPDATE_CREATED`, which `CL_FireEvents`
/// gives it as the event fires, and `C_TEEffectDispatch` runs the named callback likewise.
/// </summary>
/// <remarks>
/// **Everything is read at the fire, as the engine reads it**: who the shooter is and what he holds, the doors and the
/// players where they stand, `IsFixedWeaponSpreadEnabled()`. Our feed once read the shooter when the shot ARRIVED, an interpolation
/// window early, and traced every shot against the doors' recorded track once at load.
///
/// **The client's `tracerCount` is this object's**, copied with the host, so a seek that resumes a checkpoint resumes the
/// count where the playthrough had it. What it made is kept whole (<see cref="EffectLog{T}"/>) in fire order, so a window
/// over it is a window over the playthrough's.
///
/// **The local player's own shots come from his prediction** (<see cref="Shoot"/>, B945), not a temp entity: the server sends
/// him none of them.
///
/// *Not ported:* `FX_FireBullets`' client `DoAnimationEvent` for a non-local shooter, and another player's
/// `mult_bullets_per_shot` (filed in finding 118).
/// </remarks>
/// <param name="world">The loaded map's, asked at each fire: null before a map, when nothing is traced.</param>
/// <param name="appearance">What the installed game says a player looks like, asked at each fire, for his hitboxes.</param>
public sealed class ClientShots(Func<ShotWorld?> world, Func<IPlayerAppearance> appearance) : ITempEntityReceiver
{
    /// <summary>`tf_use_fixed_weaponspreads`.</summary>
    public const string FixedSpreadConVar = "tf_use_fixed_weaponspreads";

    /// <summary>A trace filter's pass entity where it is `NULL`.</summary>
    private const int Nobody = -1;

    /// <summary>`MASK_SHOT` (`bspflags.h:126`): solid, window, moveable, monster, debris and hitbox, no grate.</summary>
    internal const int MaskShot = 0x1 | 0x2 | 0x4000 | 0x2000000 | 0x4000000 | 0x40000000;

    /// <summary>`LIFE_ALIVE`.</summary>
    private const int Alive = 0;

    /// <summary>`FL_DUCKING`.</summary>
    private const int Ducking = 1 << 1;

    private readonly EffectLog<ShotTracer> _tracers = new();
    private readonly EffectLog<ShotImpact> _impacts = new();
    private readonly EffectLog<StuckArrow> _arrows = new();
    private int _tracerCount;
    private int _shots;
    private int _dispatches;

    /// <summary>Every tracer drawn so far, in fire order.</summary>
    public IReadOnlyList<ShotTracer> Tracers => _tracers;

    /// <summary>Every bullet the world or a player stopped so far — the client's, the server's and the bolts' — in fire order.</summary>
    public IReadOnlyList<ShotImpact> Impacts => _impacts;

    /// <summary>Every arrow a bolt left standing so far, in fire order.</summary>
    public IReadOnlyList<StuckArrow> Arrows => _arrows;

    /// <inheritdoc />
    public void Receive(DemoHost host, string className, DecodedTempEntity effect)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(className);
        ArgumentNullException.ThrowIfNull(effect);

        // Its place among every event fired, the order its sounds fall in on a frame (B505).
        int place = host.Fired;

        if (string.Equals(className, ShotFeed.EventClassName, StringComparison.Ordinal))
        {
            FireBullets(host, effect, place, _shots++);
        }
        else if (string.Equals(className, EffectDispatchFeed.EventClassName, StringComparison.Ordinal))
        {
            Dispatch(host, effect, place, _dispatches++);
        }
        else if (string.Equals(className, SceneBlast.EventClassName, StringComparison.Ordinal))
        {
            Blast(host, SceneBlast.Of(effect, host.FiredTick));
        }
    }

    /// <summary>The effect of a shot that struck nothing it marks, for what only a client has in its way.</summary>
    private const string RagdollImpactEffect = "RagdollImpact";

    /// <summary>
    /// `C_TEExplosion::PostDataUpdate`'s `AffectRagdolls`, for the map's loose props, the dead and their pieces (<see cref="ClientProps.Thrown"/>,
    /// B1037, B1061).
    /// </summary>
    /// <remarks>
    /// What is seen of it is <see cref="BlastEffects"/>, and goes away from what stands round it now: `Probe` (`fx_explosion.cpp:759-779`) is a
    /// `UTIL_TraceLine` with `CONTENTS_SOLID` and no one passed over. That mask has no `CONTENTS_MONSTER`, without which `StandardFilterRules`
    /// (`util_shared.cpp:241-271`) passes every entity that is no brush, a player too; nor a window, nor what moves by `MOVETYPE_PUSH`. So it is the
    /// world, its static props and the brushes that stand still.
    /// </remarks>
    private void Blast(DemoHost host, SceneBlast blast)
    {
        if (world() is not { } at)
        {
            return;
        }

        Vector3 center = new(blast.Position.X, blast.Position.Y, blast.Position.Z);
        IReadOnlyList<SolidBrush> still =
        [
            .. DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing.Where(brush =>
                host.Entities?.Get(brush.Entity) is not { RenderMode: not RenderModes.Normal } and not { MoveType: MoveTypePush }),
        ];

        host.Effects.Blasts.Turn(Tuple(BlastEffects.ForceDirection(
            center, blast.Magnitude, (from, to) => at.Level.Trace(Tuple(from), Tuple(to), (0f, 0f, 0f), BspLeafTree.ContentsSolid, still))));

        if (ClientPhysics.Of(host) is not { } physics || physics.Props.Count + physics.Corpses.Count == 0)
        {
            return;
        }

        (int radius, int magnitude) = (blast.Radius, blast.Magnitude);

        // `UTIL_TraceLine( …, MASK_SHOT_HULL, NULL, … )`: the world, every player's box and every solid entity, which what it asks about never is.
        Stand stand = StandOf(host);
        Func<Vector3, Vector3, Vector3, MeleeHit?> boxes = BoxesOf(
            at, DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing, TargetsOf(stand, Nobody), BulletSolids.Of(stand.Solids, Nobody, spared: null, debris: true));

        bool Sees(Vector3 from, Vector3 to) => boxes(from, to, Vector3.Zero) is null;
        physics.Props.Blast(host, center, radius, magnitude, Sees);

        foreach (CorpseBody body in physics.Corpses.Responsive(host.PlaybackTick))
        {
            if (physics.Corpses.Root(body.Entity) is { } root && ClientProps.Thrown(center, radius, magnitude, root, Sees) is { } thrown)
            {
                ClientCorpses.Blown(body, thrown, host.CurTime);
            }
        }
    }

    /// <summary>
    /// Keeps the impact of a trace of this client's, `UTIL_ImpactTrace` and the `"Impact"` it dispatches, which first strikes what lies in its way
    /// (<see cref="AffectRagdolls"/>).
    /// </summary>
    private void Impact(DemoHost host, ShotWorld at, ShotImpact impact) =>
        _impacts.Add(impact with
        {
            MetRagdoll = Dispatches(host, at, impact) && AffectRagdolls(host, at, impact.Start, impact.End, impact.DamageType),
        });

    /// <summary>
    /// Whether such a trace's impact comes to `Impact` at all: no bullet that splashed (`tf_player_shared.cpp:10513`), none into the sky or a side
    /// that is not drawn, and none on the shooter's own team (`tf_fx_impacts.cpp:36-51`).
    /// </summary>
    internal static bool Dispatches(DemoHost host, ShotWorld at, ShotImpact impact)
    {
        if (impact.WaterEntry is not null)
        {
            return false;
        }

        if (impact.Solid is { } solid)
        {
            return solid.Takes(impact);
        }

        if (impact.Struck is { } who)
        {
            return host.Entities?.Get(who) is { } entity && host.PlayerOf(entity) is { } victim &&
                victim.Team != impact.Team && ServerImpacts.Impacts(impact.DamageType, victim);
        }

        return impact.DisplacementTexdata >= 0 || impact.Texinfo < 0 || impact.Texinfo >= at.Texinfo.Count ||
            (at.Texinfo[impact.Texinfo].Flags & (SurfaceProperties.Sky | SurfaceProperties.NoDraw)) == 0;
    }

    /// <inheritdoc />
    /// <remarks>
    /// Its place among the temp entities is 0, before every one the frame fires, as prediction runs before them; its number
    /// is drawn from the same count, so no two shots share a sound group or a decal's draw. **A command run again takes no
    /// number**: how often one is depends on where the frames fell, and a seek's fall elsewhere (D270). The engine's `tracerCount`
    /// does move with each, so it still does.
    /// </remarks>
    public void Shoot(DemoHost host, OwnShot shot)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(shot);

        Trace(host, shot.Shot with { Tick = host.PlaybackTick }, shot.FirstTime ? _shots++ : _shots, shot.FirstTime);
    }

    /// <inheritdoc />
    public void Smack(DemoHost host, OwnSmack smack)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(smack);

        if (world() is not { } at || StruckBy(host, at, smack) is not { } hit)
        {
            return;
        }

        // `OnSwingHit` (`tf_weaponbase_melee.cpp:553-694`): "Hit sound - immediate". Its Mann vs. Machine sound asks for a
        // `CTFPlayer` that is not `IsPlayer()`, which none is.
        (string slot, string? script) = hit.Player is not null ? ("melee_hit", smack.Sounds?.Flesh) : ("melee_hit_world", smack.Sounds?.World);
        host.Entities?.AddOwnSound(new OwnSound(smack.Weapon, slot, script));

        // `DoMeleeDamage`'s `UTIL_ImpactTrace` (`:959-966`), whose test of his own team is the impact's readers', as a bullet's is.
        Impact(host, at, ImpactOf(host, at, _shots++, smack.Shooter, smack.Team, DamageClub, smack.Start, hit));
    }

    /// <inheritdoc />
    public SwingStruck? Struck(DemoHost host, OwnSmack smack)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(smack);

        if (world() is not { } at)
        {
            return null;
        }

        MeleeHit? hit = StruckBy(host, at, smack);
        return new SwingStruck(hit is not null, hit?.Player);
    }

    /// <summary>`CONTENTS_HITBOX|CONTENTS_MONSTER|CONTENTS_SOLID`: a window, a grate and debris let it by, and by what it lacks so do more (<see cref="NearMiss"/>).</summary>
    private const int NearMissMask = 0x40000000 | 0x2000000 | BspLeafTree.ContentsSolid;

    /// <summary>`MOVETYPE_PUSH`.</summary>
    private const int MoveTypePush = 7;

    /// <inheritdoc />
    /// <remarks>
    /// `CTraceFilterSimple( the projectile, COLLISION_GROUP_NONE )` (`util_shared.cpp:288-314`) under a mask without `CONTENTS_WINDOW`, `CONTENTS_MOVEABLE`
    /// and `CONTENTS_DEBRIS`:
    /// <code>
    /// StandardFilterRules       nothing transparent, IsTransparent(), and nothing that moves by MOVETYPE_PUSH: no door, no train    :259, :267
    /// PassServerEntityFilter    not the projectile, its owner or what the projectile owns; what its owner owns is met            :212-235
    /// ShouldCollide             not COLLISION_GROUP_DEBRIS                                                   baseentity_shared.cpp:619-626
    /// </code>
    /// *Not carried*: a model translucent by its materials (`modelinfo->IsTranslucent`, `c_baseentity.cpp:1825`) counts as met here.
    /// </remarks>
    public void NearMiss(DemoHost host, NearMiss miss)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (world() is not { } at || host.Entities is not { } list)
        {
            return;
        }

        BspTrace ahead = at.Level.Trace(
            Tuple(miss.From), Tuple(miss.To), (0f, 0f, 0f), NearMissMask,
            [.. DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing.Where(brush => Meets(brush.Entity))]);

        if (ahead.Fraction < 1f || ahead.StartSolid)
        {
            return;
        }

        Stand stand = StandOf(host);
        List<BulletTarget> men = TargetsOf(stand, miss.Owner ?? Nobody);
        List<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids =
            [.. BulletSolids.Of(stand.Solids, miss.Projectile, spared: null).Where(solid => Meets(solid.Prop.EntityIndex))];

        if (EntitiesAmong(at, stand.Poses, men, solids, bullet: false)?.Invoke(miss.From, miss.To, ahead) is null)
        {
            list.AddOwnSound(new OwnSound(list.LocalPlayer, string.Empty, miss.Sound) { FromWeapon = true, Phase = ClientSoundPhase.Simulate });
        }

        bool Meets(int entity) =>
            entity != miss.Owner && list.Get(entity) is not { RenderMode: not RenderModes.Normal } and not { MoveType: MoveTypePush };
    }

    /// <summary>The impact of a line that met a box, a solid entity or the world.</summary>
    private static ShotImpact ImpactOf(DemoHost host, ShotWorld at, int shot, int shooter, int team, int damage, Vector3 start, MeleeHit hit)
    {
        BspTrace surface = hit.World;
        return new ShotImpact(
            shot, 0, host.PlaybackTick, shooter, team, Tuple(start), Tuple(hit.End), Tuple(hit.Reach),
            hit.IsBrush ? surface.Texinfo : -1, Tuple(hit.Normal), DamageType: damage)
        {
            Struck = hit.Player,
            Solid = hit.Solid is { } solid ? new StruckSolid(solid.EntityIndex, solid.TeamNumber ?? 0, at.ModelSurface(solid.ModelPath)) : null,
            DisplacementTexdata = surface.DisplacementTexdata,
            SurfaceProp2 = surface.SurfaceProp2,
            StudioSurfaceProp = surface.StudioSurfaceProp,
            StaticProp = surface.StaticProp,
            BrushEntity = surface.BrushEntity,
            Brush = surface.BrushEntity >= 0 ? DemoMoments.DoorsOf(host, at.Level.BrushModels).Of(surface.BrushEntity) : null,
            FrameTick = host.PlaybackTick,
        };
    }

    /// <summary>
    /// The `"Impact"` a projectile the client made itself dispatches where it strikes (`C_LocalTempEntity::Frame`,
    /// `c_te_legacytempents.cpp:491-522`, B1032): after every event of its frame, as `tempents->Update()` is.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <param name="number">Its number, past any shot's (<see cref="ClientShells"/>), which its decal and sound are drawn by.</param>
    /// <param name="shooter">The player who fired it.</param>
    /// <param name="team">`m_nDamageType`: his team, or 0 for one no player is the `clientIndex` of.</param>
    /// <param name="start">`trace.startpos`.</param>
    /// <param name="hit">What it struck.</param>
    internal void Strike(DemoHost host, int number, int shooter, int team, Vector3 start, MeleeHit hit)
    {
        if (world() is { } at)
        {
            Impact(host, at, ImpactOf(host, at, number, shooter, team, team, start, hit) with { Place = host.Fired });
        }
    }

    /// <summary>`UTIL_TraceLine( …, MASK_SOLID, shooter, group )` against the frame as the host left it, for what the client flies itself (B1032).</summary>
    /// <param name="host">The host.</param>
    /// <returns>
    /// The entity the filter is given, the player it passes over with it, the team whose combat items it does too, and whether the group is
    /// `COLLISION_GROUP_DEBRIS`, to a line's start and end to what it met; null before a map. The frame's doors and solids are read once, and
    /// what each asker can meet once.
    /// </returns>
    /// <remarks>
    /// `PassServerEntityFilter` (`util_shared.cpp:212-235`) passes over the entity given, what it owns and what owns it: a player given is both
    /// of the first two; a gun given leaves its holder out as its owner, and what the holder owns in.
    /// </remarks>
    internal Func<int, int, int?, bool, Func<Vector3, Vector3, MeleeHit?>>? BoxLinesOf(DemoHost host)
    {
        if (world() is not { } at)
        {
            return null;
        }

        SolidBrushEntities brushes = DemoMoments.DoorsOf(host, at.Level.BrushModels);
        Stand stand = StandOf(host);

        Dictionary<(int Passed, int Player, int? Spared, bool Debris), Func<Vector3, Vector3, MeleeHit?>> asked = [];

        return (passed, player, spared, debris) =>
        {
            if (!asked.TryGetValue((passed, player, spared, debris), out Func<Vector3, Vector3, MeleeHit?>? line))
            {
                IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids = BulletSolids.Of(stand.Solids, passed, spared);
                Func<Vector3, Vector3, Vector3, MeleeHit?> boxes = BoxesOf(
                    at, debris ? brushes.MetByDebris : brushes.Standing, debris ? [] : TargetsOf(stand, player), debris ? BulletSolids.MetByDebris(solids) : solids);
                asked[(passed, player, spared, debris)] = line = (from, to) => boxes(from, to, Vector3.Zero);
            }

            return line;
        };
    }

    /// <summary>`UTIL_TraceLine( …, MASK_SHOT &amp; ~CONTENTS_HITBOX, player, … )` against the frame as the host left it (<see cref="ClientEntityList.ShotLines"/>).</summary>
    /// <param name="host">The host; null for none.</param>
    /// <returns>The line, or null before a map.</returns>
    public static Func<int, Vector3, Vector3, (Vector3 End, bool Player)>? ShotLinesOf(DemoHost? host) =>
        host is null ? null : DemoMoments.ShotsOf(host)?.ShotLines(host);

    private Func<int, Vector3, Vector3, (Vector3 End, bool Player)>? ShotLines(DemoHost host)
    {
        if (world() is not { } at)
        {
            return null;
        }

        IReadOnlyList<SolidBrush> doors = DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing;
        Stand stand = StandOf(host);

        return (player, from, to) =>
        {
            MeleeHit? hit = BoxesOf(
                at, doors, TargetsOf(stand, player), BulletSolids.Of(stand.Solids, player, spared: null), MaskShot & ~Hitbox)(from, to, Vector3.Zero);

            return (hit?.End ?? to, hit?.Player is not null);
        };
    }

    /// <summary>`CONTENTS_HITBOX`.</summary>
    private const int Hitbox = 0x40000000;

    /// <summary>
    /// `UTIL_TraceLine( …, MASK_SOLID, CTraceFilterIgnoreTeammatesAndTeamObjects( player, COLLISION_GROUP_NONE, team ) )` against the frame as the host
    /// left it (`tf_player_shared.cpp:14540-14560`, B1310): past everything of the team, anyone who is disguised as one of it, and anyone cloaked.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <returns>
    /// The player and the team the filter passes over, to a line's start and end to its `endpos`; null before a map. The frame's doors, players and
    /// solids are read once for every asker.
    /// </returns>
    internal Func<int, int, Func<Vector3, Vector3, Vector3>>? OpposingLinesOf(DemoHost host)
    {
        if (world() is not { } at)
        {
            return null;
        }

        IReadOnlyList<SolidBrush> doors = DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing;
        Stand stand = StandOf(host);

        return (player, team) =>
        {
            Stand opposed = stand with
            {
                Players = [.. stand.Players.Where(other =>
                    other.Team != team && !other.Conditions.IsStealthed && !(other.Conditions.Has(PlayerConditions.Disguised) && other.DisguiseTeam == team))],
                Solids = [.. stand.Solids.Where(solid => solid.TeamNumber != team)],
            };
            Func<Vector3, Vector3, Vector3, MeleeHit?> boxes = BoxesOf(
                at, OpposingDoors(doors, host.Entities, team), TargetsOf(opposed, player), BulletSolids.Of(opposed.Solids, player, spared: null));

            return (from, to) => boxes(from, to, Vector3.Zero)?.End ?? to;
        };
    }

    /// <summary>The doors that are not of a team (`pEntity->GetTeamNumber() == m_iIgnoreTeam`, `tf_player_shared.cpp:14544`).</summary>
    /// <param name="doors">The doors.</param>
    /// <param name="entities">The client's entities, which say each one's.</param>
    /// <param name="team">The team.</param>
    /// <returns>The others.</returns>
    internal static IReadOnlyList<SolidBrush> OpposingDoors(IReadOnlyList<SolidBrush> doors, ClientEntityList? entities, int team) =>
        [.. doors.Where(door => entities?.Get(door.Entity)?.Team != team)];

    /// <summary>`trace.surface.flags &amp; SURF_SKY`.</summary>
    /// <param name="hit">What a line met.</param>
    /// <returns>True for the sky.</returns>
    internal bool IsSky(MeleeHit hit) =>
        hit.IsBrush && world() is { } at && hit.World.Texinfo is >= 0 and int texinfo && texinfo < at.Texinfo.Count &&
        (at.Texinfo[texinfo].Flags & SurfaceProperties.Sky) != 0;

    /// <summary>`DMG_CLUB`.</summary>
    private const int DamageClub = 1 << 7;

    /// <summary>`TF_WEAPON_SNIPERRIFLE` and `TF_WEAPON_SNIPERRIFLE_DECAP`, whose `GetDamageType` asks for the scope.</summary>
    private const int SniperRifle = 17, SniperRifleDecap = 77;

    /// <summary>
    /// A shot's `nDamageType` as far as anything the client does with it can tell (B799): exactly `DMG_BULLET` for a sniper rifle out of its
    /// scope (`tf_weapon_sniperrifle.cpp:907-917` takes `DMG_USE_HITLOCATIONS` off), else 0.
    /// </summary>
    /// <param name="shot">The shot.</param>
    /// <param name="shooter">The shooter's conditions as the client has them now.</param>
    /// <returns>The damage type of its impacts.</returns>
    /// <remarks>
    /// Every other gun's bits are two or more (`g_aWeaponDamageTypes`, `tf_shareddefs.cpp:715-828`), as a critical shot's are, and what reads
    /// them compares the whole with one bit or a team's number, but for a hat's piece asking for `DMG_BLAST`, which no gun has: so 0 answers
    /// as they do. The Classic (99) keeps its bit out of the scope too (`:1970-1973`).
    /// </remarks>
    internal static int DamageOf(SceneShot shot, PlayerConditions shooter) =>
        shot is { WeaponId: SniperRifle or SniperRifleDecap, Critical: false, By.Weapon: not null } && !shooter.Has(PlayerConditions.Zoomed)
            ? ClientProps.DamageBullet
            : 0;

    private static (float X, float Y, float Z) Tuple(Vector3 at) => (at.X, at.Y, at.Z);

    /// <summary>
    /// What a swing struck, or null: a building its weapon looks for first, then `DoSwingTraceInternal`. A wrench that found one of
    /// its own team strikes nothing here: "`OnFriendlyBuildingHit`" is the server's, and so is its sound, which it sends him
    /// (`tf_weapon_wrench.cpp:104-143`, `:176-198`).
    /// </summary>
    private MeleeHit? StruckBy(DemoHost host, ShotWorld at, OwnSmack smack)
    {
        const float WrenchReach = 70f, WrenchHalf = 18f;

        IReadOnlyList<SolidBrush> doors = DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing;
        Stand stand = StandOf(host);
        Vector3 end = smack.Start + (smack.Forward * smack.Range);

        // `CTraceFilterIgnorePlayers( NULL, … )`, which passes over nobody's own things.
        Func<Vector3, Vector3, Vector3, MeleeHit?> unmanned = BoxesOf(at, doors, [], BulletSolids.Of(stand.Solids, Nobody, spared: null));
        if (smack.Wrench)
        {
            Vector3 reach = smack.Start + (smack.Forward * WrenchReach);
            if ((unmanned(smack.Start, reach, Vector3.Zero) ?? unmanned(smack.Start, reach, new Vector3(WrenchHalf))) is { } found && FriendlyBuilding(found, smack.Team) is not null)
            {
                return null;
            }
        }

        if (smack.Sappers &&
            (unmanned(smack.Start, end, Vector3.Zero) ?? unmanned(smack.Start, end, new Vector3(smack.HalfExtent))) is { } sapped &&
            FriendlyBuilding(sapped, smack.Team) is { } building && Sapped(host, building.EntityIndex))
        {
            return sapped;
        }

        List<BulletTarget> targets = TargetsOf(stand, smack.Shooter);
        return MeleeSwing.Strike(
            smack.Start, end, smack.HalfExtent,
            BoxesOf(at, doors, targets, BulletSolids.Of(stand.Solids, smack.Shooter, smack.Team)),
            BoxesOf(at, doors, targets, BulletSolids.Of(stand.Solids, smack.Shooter, spared: null)));
    }

    /// <summary>`IsBaseObject() &amp;&amp; GetTeamNumber() == pPlayer-&gt;GetTeamNumber()`: every networked `CObject…` is a `CBaseObject`.</summary>
    private static SceneProp? FriendlyBuilding(MeleeHit hit, int team) =>
        hit.Solid is { } solid && solid.TeamNumber == team && solid.ClassName.StartsWith("CObject", StringComparison.Ordinal) ? solid : null;

    private static bool Sapped(DemoHost host, int entity)
    {
        foreach (SceneBuilding building in host.Frame?.Buildings ?? [])
        {
            if (building.EntityIndex == entity)
            {
                return building.Sapped;
            }
        }

        return false;
    }

    /// <summary>
    /// `UTIL_TraceLine` and `UTIL_TraceHull` under a plain `MASK_SOLID`: with no `CONTENTS_HITBOX` a player and a building are their boxes
    /// (engine.dll `ClipRayToCollideable`, `0x18018f510`). From, to and half a box's size to what was met, or null.
    /// </summary>
    private static Func<Vector3, Vector3, Vector3, MeleeHit?> BoxesOf(
        ShotWorld at, IReadOnlyList<SolidBrush> doors, List<BulletTarget> targets, IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids,
        int mask = BspLeafTree.MaskSolid) =>
        (from, to, extents) =>
        {
            BspTrace hit = at.Level.Trace(Tuple(from), Tuple(to), Tuple(extents), mask, doors);
            SolidStrike? solid = BulletSolids.First(
                solids, from, to, hit.Fraction, static (_, _, _) => null, (prop, start, end) => Against(at, prop, start, end, extents), extents);
            float best = solid?.Fraction ?? hit.Fraction;
            int? player = null;
            foreach (BulletTarget target in targets)
            {
                if (PlayerBulletTrace.ClipRayToHull(target, from, to, extents) is { } fraction && fraction < best)
                {
                    (best, player) = (fraction, target.Entity);
                }
            }

            if (best >= 1f)
            {
                return null;
            }

            Vector3 end = from + ((to - from) * best);
            if (player is not null)
            {
                return new MeleeHit(end, to, player, null, Nothing, default);
            }

            return solid is { } met
                ? new MeleeHit(end, to, null, met.Prop, Nothing, met.Normal)
                : new MeleeHit(end, to, null, null, hit, new Vector3(hit.Normal.X, hit.Normal.Y, hit.Normal.Z));
        };

    /// <summary>The world's trace for one an entity stopped, whose surface is not the world's.</summary>
    private static readonly BspTrace Nothing = new(1f, -1, default, false);

    private void FireBullets(DemoHost host, DecodedTempEntity effect, int place, int index)
    {
        if (host.Table is { } table)
        {
            SceneShot shot = ShotFeed.Decode(effect, host.FiredTick, player => ShotShooter.Of(table, player)) with
            {
                TempEntity = place,
            };
            Trace(host, shot, index, effects: true);
        }
    }

    /// <summary>One shot's bullets against the frame as it stands; <paramref name="effects"/> false moves the tracer count alone.</summary>
    private void Trace(DemoHost host, SceneShot shot, int index, bool effects)
    {
        if (world() is not { } at)
        {
            return;
        }

        SolidBrushEntities doors = DemoMoments.DoorsOf(host, at.Level.BrushModels);
        bool fixedSpread = DemoMoments.FixedWeaponSpreadFor(host.Frame?.Rules.MatchGroup ?? -1, host.ConVars.GetBool(FixedSpreadConVar));

        List<ShotImpact> stopped = [];
        List<ShotTracer> drawn = [];
        _tracerCount = at.Tracing.TraceShot(
            index, shot, (from, to) => at.Level.Trace(from, to, 0f, doors.Standing), fixedSpread, _tracerCount, stopped, drawn,
            EntitiesFor(at, StandOf(host), shot.Shooter, host.Frame?.Rules.UsesUpgrades is true ? shot.By?.Team : null, bullet: true));
        if (!effects)
        {
            return;
        }

        foreach (ShotTracer tracer in drawn)
        {
            _tracers.Add(tracer);
        }

        int damage = DamageOf(shot, host.Entities?.Get(shot.Shooter)?.Conditions ?? default);

        // **A bullet into water splashes and does nothing else** (`FireBullet`, `tf_player_shared.cpp:10513`).
        Func<float, float, float, int> contents =
            (host.Entities is { } entities ? BrushWater.Now(at.Level, entities) : null) ?? (static (_, _, _) => 0);

        foreach (ShotImpact impact in stopped)
        {
            // A door's decal is shot into its model where the door stood at the fire (`R_DecalShoot`, model space).
            Impact(host, at, BulletWater.Mark(
                impact with
                {
                    Brush = impact.BrushEntity >= 0 ? doors.Of(impact.BrushEntity) : null,
                    FrameTick = host.PlaybackTick,
                    DamageType = damage,
                },
                shot.WeaponId,
                contents));
        }
    }

    /// <summary>
    /// `UTIL_TraceLine( …, MASK_SHOT, CTraceFilterIgnoreFriendlyCombatItems( shooter, COLLISION_GROUP_NONE, team ) )` against the frame as the
    /// host left it. Not a bullet's trace: a grate lets it by and debris stops it.
    /// </summary>
    /// <param name="host">The host.</param>
    /// <returns>
    /// A shooter, whom the filter passes over, and his team, whose combat items it does, to a line's start and end to its `endpos`; null before
    /// a map. The frame's doors, solids and poses are read once for every shooter.
    /// </returns>
    /// <exception cref="ArgumentNullException"><paramref name="host"/> is null.</exception>
    public Func<int, int, Func<Vector3, Vector3, Vector3>>? LinesOf(DemoHost host)
    {
        ArgumentNullException.ThrowIfNull(host);

        if (world() is not { } at)
        {
            return null;
        }

        IReadOnlyList<SolidBrush> doors = DemoMoments.DoorsOf(host, at.Level.BrushModels).Standing;
        Stand stand = StandOf(host);

        return (shooter, team) =>
        {
            Func<Vector3, Vector3, BspTrace, BulletStop?>? entities = EntitiesFor(at, stand, shooter, team, bullet: false);

            return (from, to) =>
            {
                BspTrace hit = at.Level.Trace((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (0f, 0f, 0f), MaskShot, doors);

                return entities?.Invoke(from, to, hit)?.End ?? (from + ((to - from) * hit.Fraction));
            };
        };
    }

    /// <summary>What a frame has for a line to meet but the world: its players, posed on demand, and its solid entities.</summary>
    private sealed record Stand(IReadOnlyList<ScenePlayer> Players, IReadOnlyList<SceneProp> Solids, ShotPoses Poses);

    private Stand StandOf(DemoHost host)
    {
        IReadOnlyList<ScenePlayer> players = host.PlayersNow();

        return new Stand(
            players, BulletSolids.Standing(host),
            new ShotPoses(players, appearance(), host.CurTime) { Entity = index => BulletSolids.Placed(host, index) });
    }

    /// <summary>
    /// `FireBullet`'s `UTIL_PlayerBulletTrace` over the world's trace (`tf_player_shared.cpp:10289-10299`), against the players
    /// and the solid entities as the host's frame left them; null with nothing to strike.
    /// </summary>
    /// <remarks>
    /// `CTraceFilterSimple( this, … )` passes over the shooter, and a dead player is not solid. **A teammate stops a bullet in
    /// Mann vs. Machine as anywhere** (B964): "Ignore teammates and their (physical) upgrade items" says the comment, but
    /// `CTraceFilterIgnoreFriendlyCombatItems` passes only what `IsCombatItem()`, and its test of a player is commented out.
    /// </remarks>
    /// <param name="at">What to trace against.</param>
    /// <param name="stand">The frame's players and solid entities.</param>
    /// <param name="shooter">Whom the filter passes over.</param>
    /// <param name="spared">The team whose combat items it passes over; null for none.</param>
    /// <param name="bullet">
    /// Whether it is a bullet's, `MASK_SOLID` with a look 40 units past the world for a player poking through it; a plain line's is `MASK_SHOT`,
    /// which debris stops, and has no such look.
    /// </param>
    private static Func<Vector3, Vector3, BspTrace, BulletStop?>? EntitiesFor(ShotWorld at, Stand stand, int shooter, int? spared, bool bullet) =>
        EntitiesAmong(at, stand.Poses, TargetsOf(stand, shooter), BulletSolids.Of(stand.Solids, shooter, spared, debris: !bullet), bullet);

    /// <summary>The first of these men and entities a line meets before what stopped it, or null where there is none to meet.</summary>
    private static Func<Vector3, Vector3, BspTrace, BulletStop?>? EntitiesAmong(
        ShotWorld at, ShotPoses poses, List<BulletTarget> targets, IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids, bool bullet)
    {
        if (targets.Count + solids.Count == 0)
        {
            return null;
        }

        return (start, end, stopped) =>
        {
            SolidStrike? solid = BulletSolids.First(
                solids, start, end, stopped.Fraction,
                (entity, from, delta) => at.Bodies?.Strike(poses, entity, from, delta),
                (prop, from, to) => Against(at, prop, from, to));

            (Vector3 at1, int? struck) = PlayerBulletTrace.Clip(
                start,
                end,
                solid?.Fraction ?? stopped.Fraction,
                targets,
                (entity, from, delta) => at.Bodies?.Hitboxes(poses, entity, from, delta),
                (from, to) => at.Level.Sweep((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 0f),
                !bullet || solid is not null || stopped.BrushEntity >= 0);

            if (struck is not null)
            {
                return new BulletStop(at1, struck);
            }

            if (solid is not { } met)
            {
                return null;
            }

            int surface = met.SurfaceProp is { } name ? at.SurfaceIndex(name) : -1;
            return new BulletStop(
                at1, Player: null, new StruckSolid(met.Prop.EntityIndex, met.Prop.TeamNumber ?? 0, surface), met.Normal);
        };
    }

    /// <summary>Everyone alive but the shooter.</summary>
    private static List<BulletTarget> TargetsOf(Stand stand, int shooter)
    {
        List<BulletTarget> targets = [];
        foreach (ScenePlayer player in stand.Players)
        {
            if (player.EntityIndex != shooter && (player.LifeState ?? Alive) == Alive)
            {
                targets.Add(new BulletTarget(
                    player.EntityIndex, new Vector3(player.X, player.Y, player.Z), ((player.Flags ?? 0) & Ducking) != 0)
                {
                    Scale = player.ModelScale ?? 1f,
                });
            }
        }

        return targets;
    }

    /// <summary>A line against a `SOLID_VPHYSICS` entity's vcollide, placed where it stands, as a static prop's is.</summary>
    /// <param name="at">The world, which reads the collides.</param>
    /// <param name="prop">The entity.</param>
    /// <param name="from">The line's start.</param>
    /// <param name="to">Its end.</param>
    /// <param name="extents">Half the size of a box swept along the line, centred; zero for a line.</param>
    /// <returns>Where the collide stopped it, or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (float Fraction, Vector3 Normal)? Against(ShotWorld at, SceneProp prop, Vector3 from, Vector3 to, Vector3 extents = default)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(prop);

        return StaticPropCollision.From(
                [new BspStaticProp(
                    prop.ModelPath, prop.Pose.X, prop.Pose.Y, prop.Pose.Z, prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll, 1f, Solid: 6)],
                at.Collide,
                static _ => -1)
            .Trace((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (extents.X, extents.Y, extents.Z), BspLeafTree.MaskSolid) is { } hit
                ? (hit.Fraction, hit.Normal)
                : null;
    }

    private void Dispatch(DemoHost host, DecodedTempEntity effect, int place, int index)
    {
        if (world() is not { } at)
        {
            return;
        }

        SceneEffectDispatch dispatch = EffectDispatchFeed.Decode(effect, host.FiredTick) with
        {
            TempEntity = place,
        };
        string? name = host.EffectName(dispatch.Name);
        MapLevel level = at.Level;

        // A server's shot's, whatever it struck, or `RagdollImpact` for one lost in water (`baseentity_shared.cpp:1919-1928`).
        bool met = (string.Equals(name, RagdollImpactEffect, StringComparison.Ordinal) ||
                (string.Equals(name, ServerImpacts.ImpactEffect, StringComparison.Ordinal) &&
                 (dispatch.Entity == 0 || ServerImpacts.Impacts(dispatch with { Struck = StruckEntity.Of(host.Entities?.Get(dispatch.Entity)) })))) &&
            AffectRagdolls(host, at, dispatch.Start, dispatch.Origin, dispatch.DamageType);

        // The server's own impacts and a bolt's `UTIL_ImpactTrace` join the client's bullets in one list, as the decal
        // pool is one ring whichever side traced the bullet. `ClipRayToEntity( ray, MASK_SHOT, world )` (`c_baseentity.cpp:3703-3710`) meets the
        // brushes and terrain, no grate and no prop (B802). *Interpolated:* a static prop's own trace (`AddDecalToStaticProp`, closed) takes the
        // same mask, and here what stands before the prop as well.
        if (ServerImpacts.Impact(
                index, dispatch, name,
                (from, to) => dispatch.HitBox == 0
                    ? level.TraceBrushOnly(from, to, 0f, MaskShot)
                    : level.Trace(from, to, (0f, 0f, 0f), MaskShot, [])) is { } impact)
        {
            _impacts.Add(impact with { FrameTick = host.PlaybackTick, MetRagdoll = met });
        }
        else if (BoltImpacts.Impact(index, dispatch, name, (from, to) => level.Trace(from, to, 0f)) is { } bolt)
        {
            Impact(host, at, bolt with { FrameTick = host.PlaybackTick });
        }

        if (BoltImpacts.Arrow(index, dispatch, name, (from, to) => HitsSky(at, from, to)) is { } arrow)
        {
            _arrows.Add(arrow);
        }
    }

    /// <summary>
    /// `FX_AffectRagdolls` (`fx_impact.cpp:36-89`, from `Impact`, `:122-130`): what is only the client's, a loose prop, a corpse or a piece of one,
    /// stops no trace of anybody's (<see cref="BulletSolids.Standing"/>), and is struck here, the one that lies between a shot's muzzle and its end.
    /// </summary>
    /// <returns>Whether one was: `ImpactTrace` of the first, and no more.</returns>
    /// <remarks>
    /// Its first line, which leaves them be while two ragdolls or more still move, asks `s_RagdollLRU`: only a `C_ClientRagdoll` is on it
    /// (`c_baseanimating.cpp:371, 4836`), and a player's corpse is a `C_TFRagdoll`, so no number of dead players makes it hold.
    /// *Interpolated:* the nearest is the first. The engine takes the first its partition hands over, whose order is not read.
    /// </remarks>
    private bool AffectRagdolls(
        DemoHost host, ShotWorld at, (float X, float Y, float Z) start, (float X, float Y, float Z) end, int damageType)
    {
        if (ClientPhysics.Of(host) is not { } physics || physics.Props.Count + physics.Corpses.Count == 0)
        {
            return false;
        }

        (Vector3 from, Vector3 to) = (new(start.X, start.Y, start.Z), new(end.X, end.Y, end.Z));
        List<SceneProp> loose = [];
        physics.Props.SolidsAlong(from, to, loose);
        ShotPoses poses = new([], appearance(), host.CurTime) { Entity = index => BulletSolids.Placed(host, index) };
        SolidStrike? prop = BulletSolids.First(
            BulletSolids.Of(loose, Nobody, spared: null, debris: true), from, to, worldFraction: 1f,
            (entity, origin, delta) => at.Bodies?.Strike(poses, entity, origin, delta), (solid, origin, reach) => Against(at, solid, origin, reach));

        float nearest = prop?.Fraction ?? 1f;
        CorpseBody? struck = null;
        (float Fraction, Vector3 Normal, string? SurfaceProp, int Element) where = default;
        foreach (CorpseBody body in physics.Corpses.Responsive(host.PlaybackTick))
        {
            if ((at.Bodies?.StrikeDead(body, from, to - from, host.CurTime) ?? ByItsCollide(body)) is { } hit && hit.Fraction < nearest)
            {
                (nearest, struck, where) = (hit.Fraction, body, hit);
            }
        }

        Vector3 reached = from + ((to - from) * nearest);
        if (struck is not null)
        {
            // The one struck alone: one a nearer body then beat still answers with the body it did.
            struck.Element = where.Element;
            ClientCorpses.Struck(struck, from, reached, host.CurTime);

            // `C_PhysPropClientside::ImpactTrace` dispatches "Impact" on itself (`physpropclientside.cpp:578-595`); a `C_TFRagdoll`'s does not, nor a
            // fallen hat's (`C_EconWearableGib::ImpactTrace`, `econ_wearable.cpp:745-783`, B1008).
            if (struck is { Gib: true, Wearable: false } && struck.Standing() is { } piece)
            {
                Mark(piece, where.Normal, where.SurfaceProp);
            }

            return true;
        }

        if (prop is not { } met)
        {
            return false;
        }

        physics.Props.Struck(host, Mark(met.Prop, met.Normal, met.SurfaceProp));
        return true;

        // One without a hitbox is met by its collide, as any solid is.
        (float Fraction, Vector3 Normal, string? SurfaceProp, int Element)? ByItsCollide(CorpseBody body) =>
            body.Gib && body.Standing() is { } whole && Against(at, whole, from, to) is { } face ? (face.Fraction, face.Normal, null, 0) : null;

        // The one struck answers `Impact` like any entity, and nobody's team: only `ImpactCallback`'s own gate is asked (`tf_fx_impacts.cpp:36`).
        ShotImpact Mark(SceneProp on, Vector3 normal, string? surface)
        {
            ShotImpact impact = ImpactOf(host, at, _shots++, Nobody, Nobody, damageType, from, new MeleeHit(reached, to, null, on, Nothing, normal));
            impact = impact with
            {
                Solid = new StruckSolid(on.EntityIndex, 0, surface is null ? at.ModelSurface(on.ModelPath) : at.SurfaceIndex(surface)),
            };
            _impacts.Add(impact);
            return impact;
        }
    }

    private static bool HitsSky(ShotWorld at, (float X, float Y, float Z) from, (float X, float Y, float Z) to) =>
        at.Level.Trace(from, to, 0f) is { Fraction: < 1f, Texinfo: >= 0 } hit &&
        hit.Texinfo < at.Texinfo.Count &&
        (at.Texinfo[hit.Texinfo].Flags & SurfaceProperties.Sky) != 0;
}
