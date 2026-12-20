using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a map gives the client's shots to trace against: its geometry, the game's weapon scripts, its surfaces.</summary>
/// <param name="Level">The map's geometry, static props included.</param>
/// <param name="Tracing">The game's weapon scripts, read once for every host.</param>
/// <param name="Texinfo">The map's texinfo, whose sky flag stops a bolt's arrow.</param>
public sealed record ShotWorld(MapLevel Level, HitscanTracers Tracing, IReadOnlyList<BspTexinfo> Texinfo);

/// <summary>
/// The client's bullets, impacts and arrows, made as each temp entity fires (D283 group G): `C_TEFireBullets::PostDataUpdate`
/// (`c_tf_fx.cpp:48-58`) runs `FX_FireBullets` (`tf_fx_shared.cpp:158-405`) on `DATA_UPDATE_CREATED`, which `CL_FireEvents`
/// gives it as the event fires, and `C_TEEffectDispatch` runs the named callback likewise.
/// </summary>
/// <remarks>
/// **Everything is read at the fire, as the engine reads it**: who the shooter is and what he holds, the doors where they
/// stand, `IsFixedWeaponSpreadEnabled()`. The timeline's feed read the shooter when the shot ARRIVED, an interpolation
/// window early, and traced every shot against the doors' recorded track once at load.
///
/// **The client's `tracerCount` is this object's**, copied with the host, so a seek that resumes a checkpoint resumes the
/// count where the playthrough had it. What it made is kept whole (<see cref="EffectLog{T}"/>) in fire order, so a window
/// over it is a window over the playthrough's.
///
/// *Not ported:* `FX_FireBullets`' client `DoAnimationEvent` for a non-local shooter, and `mult_bullets_per_shot`, which
/// neither the load's trace nor this applies (filed in finding 118).
/// </remarks>
/// <param name="world">The loaded map's, asked at each fire: null before a map, when nothing is traced.</param>
public sealed class ClientShots(Func<ShotWorld?> world) : ITempEntityReceiver
{
    /// <summary>`tf_use_fixed_weaponspreads`.</summary>
    public const string FixedSpreadConVar = "tf_use_fixed_weaponspreads";

    private readonly EffectLog<ShotTracer> _tracers = new();
    private readonly EffectLog<ShotImpact> _impacts = new();
    private readonly EffectLog<StuckArrow> _arrows = new();
    private int _tracerCount;
    private int _shots;
    private int _dispatches;

    /// <summary>Every tracer drawn so far, in fire order.</summary>
    public IReadOnlyList<ShotTracer> Tracers => _tracers;

    /// <summary>Every bullet the world stopped so far — the client's, the server's and the bolts' — in fire order.</summary>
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
            index, shot, (from, to) => at.Level.Trace(from, to, 0f, doors.Standing), fixedSpread, _tracerCount, stopped, drawn);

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
