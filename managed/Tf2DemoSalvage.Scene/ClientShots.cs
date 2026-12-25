using System;
using System.Collections.Generic;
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
    }

    /// <inheritdoc />
    /// <remarks>
    /// Its place among the temp entities is 0, before every one the frame fires, as prediction runs before them; its number
    /// is drawn from the same count, so no two shots share a sound group or a decal's draw.
    /// </remarks>
    public void Shoot(DemoHost host, OwnShot shot)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(shot);

        Trace(host, shot.Shot with { Tick = host.PlaybackTick }, _shots++, shot.FirstTime);
    }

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

        // **A bullet into water splashes and does nothing else** (`FireBullet`, `tf_player_shared.cpp:10513`).
        foreach (ShotImpact impact in stopped)
        {
            // A door's decal is shot into its model where the door stood at the fire (`R_DecalShoot`, model space).
            _impacts.Add(BulletWater.Mark(
                impact with
                {
                    Brush = impact.BrushEntity >= 0 ? doors.Of(impact.BrushEntity) : null,
                    FrameTick = host.PlaybackTick,
                },
                shot.WeaponId,
                Contents(at.Level)));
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
    private static Func<Vector3, Vector3, BspTrace, BulletStop?>? EntitiesFor(ShotWorld at, Stand stand, int shooter, int? spared, bool bullet)
    {
        List<BulletTarget> targets = [];
        IReadOnlyList<(SceneProp Prop, Vector3 Min, Vector3 Max)> solids = BulletSolids.Of(stand.Solids, shooter, spared, debris: !bullet);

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

        if (targets.Count + solids.Count == 0)
        {
            return null;
        }

        ShotPoses poses = stand.Poses;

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

    /// <summary>A line against a `SOLID_VPHYSICS` entity's vcollide, placed where it stands, as a static prop's is.</summary>
    /// <param name="at">The world, which reads the collides.</param>
    /// <param name="prop">The entity.</param>
    /// <param name="from">The line's start.</param>
    /// <param name="to">Its end.</param>
    /// <returns>Where the collide stopped it, or null.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static (float Fraction, Vector3 Normal)? Against(ShotWorld at, SceneProp prop, Vector3 from, Vector3 to)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(prop);

        return StaticPropCollision.From(
                [new BspStaticProp(
                    prop.ModelPath, prop.Pose.X, prop.Pose.Y, prop.Pose.Z, prop.Pose.Pitch, prop.Pose.Yaw, prop.Pose.Roll, 1f, Solid: 6)],
                at.Collide,
                static _ => -1)
            .Trace((from.X, from.Y, from.Z), (to.X, to.Y, to.Z)) is { } hit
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

        // The server's own impacts and a bolt's `UTIL_ImpactTrace` join the client's bullets in one list, as the decal
        // pool is one ring whichever side traced the bullet.
        if ((ServerImpacts.Impact(index, dispatch, name, (from, to) => level.Trace(from, to, 0f)) ??
             BoltImpacts.Impact(index, dispatch, name, (from, to) => level.Trace(from, to, 0f))) is { } impact)
        {
            _impacts.Add(impact with { FrameTick = host.PlaybackTick });
        }

        if (BoltImpacts.Arrow(index, dispatch, name, (from, to) => HitsSky(at, from, to)) is { } arrow)
        {
            _arrows.Add(arrow);
        }
    }

    private static bool HitsSky(ShotWorld at, (float X, float Y, float Z) from, (float X, float Y, float Z) to) =>
        at.Level.Trace(from, to, 0f) is { Fraction: < 1f, Texinfo: >= 0 } hit &&
        hit.Texinfo < at.Texinfo.Count &&
        (at.Texinfo[hit.Texinfo].Flags & SurfaceProperties.Sky) != 0;

    private static Func<float, float, float, int> Contents(MapLevel level) =>
        (x, y, z) => level.Leaves?.ContentsAt(x, y, z) ?? 0;
}
