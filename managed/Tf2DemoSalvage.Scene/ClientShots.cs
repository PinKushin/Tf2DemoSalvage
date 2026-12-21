using System;
using System.Collections.Generic;
using System.Numerics;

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
}

/// <summary>
/// The client's bullets, impacts and arrows, made as each temp entity fires (D283 group G): `C_TEFireBullets::PostDataUpdate`
/// (`c_tf_fx.cpp:48-58`) runs `FX_FireBullets` (`tf_fx_shared.cpp:158-405`) on `DATA_UPDATE_CREATED`, which `CL_FireEvents`
/// gives it as the event fires, and `C_TEEffectDispatch` runs the named callback likewise.
/// </summary>
/// <remarks>
/// **Everything is read at the fire, as the engine reads it**: who the shooter is and what he holds, the doors and the
/// players where they stand, `IsFixedWeaponSpreadEnabled()`. The timeline's feed read the shooter when the shot ARRIVED, an interpolation
/// window early, and traced every shot against the doors' recorded track once at load.
///
/// **The client's `tracerCount` is this object's**, copied with the host, so a seek that resumes a checkpoint resumes the
/// count where the playthrough had it. What it made is kept whole (<see cref="EffectLog{T}"/>) in fire order, so a window
/// over it is a window over the playthrough's.
///
/// *Not ported:* `FX_FireBullets`' client `DoAnimationEvent` for a non-local shooter, and `mult_bullets_per_shot`, which
/// neither the load's trace nor this applies (filed in finding 118). A building and a projectile stop no bullet.
/// </remarks>
/// <param name="world">The loaded map's, asked at each fire: null before a map, when nothing is traced.</param>
/// <param name="appearance">What the installed game says a player looks like, asked at each fire, for his hitboxes.</param>
public sealed class ClientShots(Func<ShotWorld?> world, Func<IPlayerAppearance> appearance) : ITempEntityReceiver
{
    /// <summary>`tf_use_fixed_weaponspreads`.</summary>
    public const string FixedSpreadConVar = "tf_use_fixed_weaponspreads";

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

    private void FireBullets(DemoHost host, DecodedTempEntity effect, int place, int index)
    {
        if (world() is not { } at || host.Table is not { } table)
        {
            return;
        }

        SceneShot shot = ShotFeed.Decode(effect, host.FiredTick, player => ShotShooter.Of(table, player)) with
        {
            TempEntity = place,
            Reliable = effect.IsReliable,
        };

        SolidBrushEntities doors = at.Level.BrushModels is { } models
            ? SolidBrushEntities.From(table, entity => host.Entities?.Get(entity)?.ModelPath, models)
            : SolidBrushEntities.None;
        bool fixedSpread = TimelineMoments.FixedWeaponSpreadFor(host.Frame?.Rules.MatchGroup ?? -1, host.ConVars.GetBool(FixedSpreadConVar));

        List<ShotImpact> stopped = [];
        List<ShotTracer> drawn = [];
        _tracerCount = at.Tracing.TraceShot(
            index, shot, (from, to) => at.Level.Trace(from, to, 0f, doors.Standing), fixedSpread, _tracerCount, stopped, drawn,
            PlayersFor(host, at, shot));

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
                    Reliable = shot.Reliable,
                    Brush = impact.BrushEntity >= 0 ? doors.Of(impact.BrushEntity) : null,
                    FrameTick = host.PlaybackTick,
                },
                shot.WeaponId,
                Contents(at.Level)));
        }
    }

    /// <summary>
    /// `FireBullet`'s `UTIL_PlayerBulletTrace` over the world's trace (`tf_player_shared.cpp:10289-10299`), against the players
    /// as the host's frame left them; null with nobody to strike.
    /// </summary>
    /// <remarks>
    /// `CTraceFilterSimple( this, … )` passes over the shooter, and a dead player is not solid. Under
    /// `GameModeUsesUpgrades()` `CTraceFilterIgnoreFriendlyCombatItems` passes over his teammates too.
    /// </remarks>
    private Func<Vector3, Vector3, BspTrace, (Vector3 End, int? Struck)>? PlayersFor(DemoHost host, ShotWorld at, SceneShot shot)
    {
        // ponytail: every player is built again for every shot (about 0.2 ms); keep one list a frame if shots ever show in a
        // measured frame.
        List<ScenePlayer> players = [];
        host.PlayersInto(players);

        int? spared = host.Frame?.Rules.UsesUpgrades is true ? shot.By?.Team : null;
        List<BulletTarget> targets = [];

        foreach (ScenePlayer player in players)
        {
            if (player.EntityIndex != shot.Shooter && (player.LifeState ?? Alive) == Alive && (spared is null || player.Team != spared))
            {
                targets.Add(new BulletTarget(
                    player.EntityIndex, new Vector3(player.X, player.Y, player.Z), ((player.Flags ?? 0) & Ducking) != 0));
            }
        }

        if (targets.Count == 0)
        {
            return null;
        }

        ShotPoses poses = new(players, appearance(), host.CurTime);

        return (start, end, stopped) => PlayerBulletTrace.Clip(
            start,
            end,
            stopped.Fraction,
            targets,
            (entity, from, delta) => at.Bodies?.Hitboxes(poses, entity, from, delta),
            (from, to) => at.Level.Sweep((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), 0f),
            stopped.BrushEntity >= 0);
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
            Reliable = effect.IsReliable,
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
