using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>One tracer a shot draws: which effect, from where, to where.</summary>
/// <param name="Shot">The shot's index in the host's feed.</param>
/// <param name="Bullet">Which of its bullets.</param>
/// <param name="Tick">The tick it fired on.</param>
/// <param name="Shooter">The shooter's entity index.</param>
/// <param name="Weapon">Their active weapon's entity index when the shot arrived, whose `muzzle` the drawn tracer starts from.</param>
/// <param name="Effect">The particle system, <c>GetTracerType()</c> plus <c>_crit</c>.</param>
/// <param name="Start">Where the bullet started, `m_vecOrigin` — the fallback when there is no muzzle.</param>
/// <param name="End">`trace.endpos`: where the world or a player stopped the bullet.</param>
/// <param name="Reach">`vecEnd`, the origin plus the whole range, which the player pass extends.</param>
public readonly record struct ShotTracer(
    int Shot,
    int Bullet,
    int Tick,
    int Shooter,
    int Weapon,
    string Effect,
    (float X, float Y, float Z) Start,
    (float X, float Y, float Z) End,
    (float X, float Y, float Z) Reach)
{
    /// <summary>Its shot's place among every temp entity fired, the order its sounds fall in on a frame (B505); 0 unknown.</summary>
    public int Place { get; init; }

    /// <summary>For the local player's own predicted shot, the right of his view (<see cref="OwnShotWeapon.ViewRight"/>); null otherwise.</summary>
    public Vector3? OwnRight { get; init; }

    /// <summary>
    /// Whether it is a sniper rifle's beam rather than a tracer (`MaybeDrawRailgunBeam`, `tf_player_shared.cpp:10094-10140`): drawn from
    /// <see cref="Start"/> as it stands, with no muzzle to find and no whiz.
    /// </summary>
    public bool IsBeam { get; init; }
}

/// <summary>One bullet the world or a player stopped — `UTIL_ImpactTrace`'s trace (B415).</summary>
/// <param name="Shot">The shot's index in the host's feed.</param>
/// <param name="Bullet">Which of its bullets.</param>
/// <param name="Tick">The tick it fired on.</param>
/// <param name="Shooter">The shooter's entity index.</param>
/// <param name="Team">The shooter's team: `FireBullet` decals nothing on the shooter's own team.</param>
/// <param name="Start">`trace.startpos`, the bullet's origin.</param>
/// <param name="End">`trace.endpos`.</param>
/// <param name="Reach">The origin plus the whole range, for the player pass.</param>
/// <param name="Texinfo">The struck brush side's texinfo — `trace.surface` — or −1 for terrain, whose surface is not traced.</param>
/// <param name="Normal">`trace.plane.normal`; zero for terrain.</param>
/// <param name="SurfaceProp">
/// A server `Impact` dispatch's `m_nSurfaceProp`, which names the game material directly; −1 for a client bullet, whose
/// material is its struck texinfo's.
/// </param>
/// <param name="DamageType">The dispatch's `m_nDamageType`, which `DamageDecal` reads; for a client bullet <see cref="ClientShots.DamageOf"/>'s.</param>
/// <param name="BrushOnly">
/// A client trace against brushes alone — a crossbow bolt's (<see cref="BoltImpacts"/>): its surface is the texinfo's and
/// no player is judged.
/// </param>
/// <remarks>
/// **A negative <see cref="Shot"/> is a server dispatch**, `−1 − index` into the dispatch feed: no player judgement is
/// asked of it. A bolt's is negative too, from −1,000,000, and <see cref="BrushOnly"/> says it is not the server's.
/// </remarks>
public readonly record struct ShotImpact(
    int Shot,
    int Bullet,
    int Tick,
    int Shooter,
    int Team,
    (float X, float Y, float Z) Start,
    (float X, float Y, float Z) End,
    (float X, float Y, float Z) Reach,
    int Texinfo,
    (float X, float Y, float Z) Normal = default,
    int SurfaceProp = -1,
    int DamageType = 0,
    bool BrushOnly = false)
{
    /// <summary>
    /// The player who stopped a client bullet, judged as it fired against the bones he stood in then; null when the world
    /// did. His impact carries no world surface.
    /// </summary>
    public int? Struck { get; init; }

    /// <summary>The solid entity, a building or a projectile, that stopped a client bullet (B964); null when none did.</summary>
    public StruckSolid? Solid { get; init; }

    /// <summary>Whether the server sent this impact rather than the client tracing it.</summary>
    public bool FromServer => Shot < 0 && !BrushOnly;

    /// <summary>For a client bullet stopped by terrain, the displacement's texdata; −1 otherwise (<see cref="Content.Bsp.BspTrace"/>).</summary>
    public int DisplacementTexdata { get; init; } = -1;

    /// <summary>The struck terrain triangle takes its material's second surfaceprop.</summary>
    public bool SurfaceProp2 { get; init; }

    /// <summary>For a client bullet stopped by a static prop, the model's `$surfaceprop` index; −1 otherwise.</summary>
    public int StudioSurfaceProp { get; init; } = -1;

    /// <summary>For a client bullet stopped by a brush entity's own model, such as a door, its entity index; −1 otherwise.</summary>
    public int BrushEntity { get; init; } = -1;

    /// <summary>That brush entity as it stood when the bullet fired, which its decal is shot into; null otherwise.</summary>
    public SolidBrush? Brush { get; init; }

    /// <summary>For a client bullet stopped by a static prop, its index in the map's lump; −1 otherwise.</summary>
    public int StaticProp { get; init; } = -1;

    /// <summary>
    /// For a client bullet that began out of water and stopped in it, where it entered the water; null otherwise. Such a
    /// bullet takes no impact effects — no decal, no impact sound — and splashes instead (<see cref="BulletWater"/>).
    /// </summary>
    public (float X, float Y, float Z)? WaterEntry { get; init; }

    /// <summary>The splash's particle system when <see cref="WaterEntry"/> is set.</summary>
    public string? Splash { get; init; }

    /// <summary>Its temp entity's place among every one fired, the order its sounds fall in on a frame (B505); 0 unknown.</summary>
    public int Place { get; init; }

    /// <summary>
    /// The playback tick of the host frame whose `CL_FireEvents` fired it (<see cref="SceneEffectDispatch.FrameTick"/>): the
    /// frame it lands in, a tick after <see cref="Tick"/> when it was due inside the tick before. Null off the host.
    /// </summary>
    public int? FrameTick { get; init; }

    /// <summary>
    /// Whether a corpse, a piece or a loose prop lay in its way: then `Impact` marks the surface and answers false (`fx_impact.cpp:181-184`), and
    /// the surface throws off nothing and nothing ricochets. Its sound plays (`tf_fx_impacts.cpp:73-90`).
    /// </summary>
    public bool MetRagdoll { get; init; }
}

/// <summary>Which bullets of a demo's shots draw a tracer, and where each ends (B415).</summary>
/// <remarks>
/// **The client rebuilds every bullet and traces it itself**, `FX_FireBullets` into `CTFPlayer::FireBullet`
/// (`tf_fx_shared.cpp:158`, `tf_player_shared.cpp:10276`), because `CTEFireBullets` carries a seed and no paths —
/// `docs/findings/57-the-shot-is-a-seed.md`. Per bullet, in the engine's order:
///
/// <code>
/// UTIL_PlayerBulletTrace from m_vecOrigin along the rebuilt direction for the mode's m_flRange
/// if ( trace.fraction &lt; 1.0 ) and ( tracerCount++ % m_iTracerFreq ) == 0:
///     UTIL_ParticleTracer( GetTracerType() [+ "_crit"], muzzle, trace.endpos, … )
/// </code>
///
/// **`tracerCount` is one static for the whole client**, so which bullet of a pair draws depends on every bullet
/// before it in the demo, from every player. That is why this answers for ALL shots at once, in fire order, rather
/// than for one. It starts at zero here, as a freshly started client's does; a client that played something first
/// would be at another phase, and nothing in a demo says which.
///
/// **What this does NOT decide:** where the tracer is DRAWN from. `FireBullet` moves the start to the active weapon's
/// `muzzle` attachment, which needs the posed world model and lives with the renderer; <see cref="ShotTracer.Start"/>
/// is the bullet's own origin, which is what the engine keeps when there is no attachment.
///
/// **Players are judged here too, by the caller's `players`**: `UTIL_PlayerBulletTrace` traces `CONTENTS_HITBOX` with every
/// player as he stands when the shot fires (<see cref="HostBodies"/>), and a bullet only a player stopped counts for
/// `tracerCount` like any other with a fraction below 1.
/// </remarks>
public sealed class HitscanTracers
{
    /// <summary>`m_iTracerFreq` as `FX_FireBullets` sets it for everything but the minigun.</summary>
    private const int TracerFrequency = 2;

    /// <summary>`FireBulletsInfo_t`'s own default, which the minigun keeps.</summary>
    private const int DefaultTracerFrequency = 4;

    /// <summary>`TF_WEAPON_MINIGUN`.</summary>
    private const int MinigunId = BulletWater.MinigunId;

    /// <summary>`TF_TEAM_RED`.</summary>
    private const int RedTeam = 2;

    /// <summary>`CTFWeaponInfo`'s default range, `GetFloat( "Range", 8192.0f )`.</summary>
    private const float DefaultRange = 8192f;

    /// <summary>`TF_WEAPON_SECONDARY_MODE`.</summary>
    private const int SecondaryMode = 1;

    /// <summary>
    /// Every `TF_WEAPON_*` whose `g_aWeaponDamageTypes` entry carries `DMG_BUCKSHOT` (`tf_shareddefs.cpp:715`): the
    /// four shotguns, the scattergun, the Frontier Justice, the Shortstop, the Soda Popper, the Baby Face's Blaster and
    /// the Rescue Ranger. No `GetDamageType` override adds it.
    /// </summary>
    private static readonly HashSet<int> Buckshot = [12, 13, 14, 15, 16, 69, 71, 76, 85, 90];

    private readonly Func<string, byte[]?> _readFile;

    private readonly ConcurrentDictionary<string, WeaponScript?> _scripts = new(StringComparer.Ordinal);

    /// <summary>Reads tracers out of the game's own weapon scripts.</summary>
    /// <param name="readFile">Opens a path out of the game's content, or answers null.</param>
    /// <exception cref="ArgumentNullException"><paramref name="readFile"/> is null.</exception>
    public HitscanTracers(Func<string, byte[]?> readFile)
    {
        ArgumentNullException.ThrowIfNull(readFile);

        _readFile = readFile;
    }

    /// <summary>Every tracer a demo's shots draw, in fire order.</summary>
    /// <param name="shots">Every shot, in fire order — the counter needs all of them.</param>
    /// <param name="sweep">The world trace along a segment: how far a bullet gets, and what it struck.</param>
    /// <param name="fixedSpread">`IsFixedWeaponSpreadEnabled`: the server's `tf_use_fixed_weaponspreads`.</param>
    /// <param name="impacts">When given, every bullet the world stopped, in fire order.</param>
    /// <returns>The tracers.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<ShotTracer> Trace(
        IReadOnlyList<SceneShot> shots,
        Func<(float X, float Y, float Z), (float X, float Y, float Z), BspTrace> sweep,
        bool fixedSpread,
        ICollection<ShotImpact>? impacts = null)
    {
        ArgumentNullException.ThrowIfNull(sweep);

        return Trace(shots, (_, from, to) => sweep(from, to), _ => fixedSpread, impacts);
    }

    /// <summary>As <see cref="Trace(IReadOnlyList{SceneShot}, Func{ValueTuple{float, float, float}, ValueTuple{float, float, float}, BspTrace}, bool, ICollection{ShotImpact}?)"/>, the sweep told each shot's tick — for what moves, such as a door.</summary>
    /// <param name="shots">Every shot, in fire order.</param>
    /// <param name="sweep">The world trace at a tick along a segment.</param>
    /// <param name="fixedSpreadAt">
    /// `IsFixedWeaponSpreadEnabled` at a shot's tick (B848): `FX_FireBullets` reads it as the shot fires, one interpolation
    /// window after its packet, under every `net_SetConVar` read by then.
    /// </param>
    /// <param name="impacts">When given, every bullet the world stopped, in fire order.</param>
    /// <returns>The tracers.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public IReadOnlyList<ShotTracer> Trace(
        IReadOnlyList<SceneShot> shots,
        Func<int, (float X, float Y, float Z), (float X, float Y, float Z), BspTrace> sweep,
        Func<int, bool> fixedSpreadAt,
        ICollection<ShotImpact>? impacts = null)
    {
        ArgumentNullException.ThrowIfNull(shots);
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentNullException.ThrowIfNull(fixedSpreadAt);

        List<ShotTracer> tracers = [];
        int count = 0;

        for (int index = 0; index < shots.Count; index++)
        {
            SceneShot shot = shots[index];
            count = TraceShot(index, shot, (from, to) => sweep(shot.Tick, from, to), fixedSpreadAt(shot.Tick), count, impacts, tracers);
        }

        return tracers;
    }

    /// <summary>
    /// One shot's bullets as `FX_FireBullets` fires them (`tf_fx_shared.cpp:158-405`): every bullet the world stops, and
    /// every <c>tracerCount</c>-th of those a tracer.
    /// </summary>
    /// <param name="index">The shot's number among every shot fired, which seeds its decals.</param>
    /// <param name="shot">The shot, its shooter as the client stood when it fired.</param>
    /// <param name="sweep">The world trace along a segment, as the world stands now.</param>
    /// <param name="fixedSpread">`IsFixedWeaponSpreadEnabled()` now.</param>
    /// <param name="count">The client's `tracerCount` before this shot.</param>
    /// <param name="impacts">When given, added to: every bullet the world or a player stopped.</param>
    /// <param name="tracers">Added to: every tracer drawn.</param>
    /// <param name="entities">
    /// A bullet's start, its whole range and the world's trace of it, answered with the entity that stopped it before the world
    /// did, or null (<see cref="PlayerBulletTrace.Clip"/>, <see cref="BulletSolids.First"/>); null with nothing to strike.
    /// </param>
    /// <returns>The `tracerCount` after this shot.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public int TraceShot(
        int index,
        SceneShot shot,
        Func<(float X, float Y, float Z), (float X, float Y, float Z), BspTrace> sweep,
        bool fixedSpread,
        int count,
        ICollection<ShotImpact>? impacts,
        ICollection<ShotTracer> tracers,
        Func<Vector3, Vector3, BspTrace, BulletStop?>? entities = null)
    {
        ArgumentNullException.ThrowIfNull(sweep);
        ArgumentNullException.ThrowIfNull(tracers);

        // `if ( !pPlayer ) return;`, and a weapon id with no script returns too.
        if (shot.By is not { } by ||
            TfWeaponAliases.Of(shot.WeaponId) is not { } alias ||
            Script(alias) is not { } script)
        {
            return count;
        }

        bool secondary = shot.Mode == SecondaryMode;
        int bullets = shot.Own?.Bullets ?? Whole(script, secondary, "BulletsPerShot", 0);
        float range = Real(script, secondary, "Range", DefaultRange);

        // `pPlayer->GetActiveTFWeapon()` decides the damage type and whether the crit flag is read at all.
        // *Interpolated:* its weapon id is taken to be the shot's; a player fires the weapon they hold.
        bool holding = by.Weapon is not null;
        int weapon = by.Weapon ?? 0;
        bool buckshot = holding && Buckshot.Contains(shot.WeaponId);
        bool critical = holding && shot.Critical;

        // The pattern asks the script's own count, before `mult_bullets_per_shot` (`tf_fx_shared.cpp:301-306`).
        bool pattern = buckshot && Whole(script, secondary, "BulletsPerShot", 0) > 1 && (fixedSpread || shot.Own?.FixedPattern is true);
        (float X, float Y, float Z)[] directions = FireBulletsSpread.Directions(
            shot.Pitch, shot.Yaw, shot.Spread, shot.Seed, bullets, pattern,
            shot.Own?.Roll ?? 0f, shot.Own?.FirstVariance ?? FireBulletsSpread.Variance);

        int frequency = shot.WeaponId == MinigunId ? DefaultTracerFrequency : TracerFrequency;
        string? effect = holding ? TracerType(script, shot.WeaponId, by.Team, critical) : null;

        for (int bullet = 0; bullet < directions.Length; bullet++)
        {
            (float X, float Y, float Z) direction = directions[bullet];
            (float X, float Y, float Z) end = (
                shot.Origin.X + (direction.X * range),
                shot.Origin.Y + (direction.Y * range),
                shot.Origin.Z + (direction.Z * range));

            BspTrace hit = sweep(shot.Origin, end);
            float fraction = hit.Fraction;
            BulletStop? met = entities?.Invoke(
                new Vector3(shot.Origin.X, shot.Origin.Y, shot.Origin.Z), new Vector3(end.X, end.Y, end.Z), hit);

            if (met is null && fraction >= 1f)
            {
                continue;
            }

            (float X, float Y, float Z) stopped = met is { } by1
                ? (by1.End.X, by1.End.Y, by1.End.Z)
                : (shot.Origin.X + ((end.X - shot.Origin.X) * fraction),
                   shot.Origin.Y + ((end.Y - shot.Origin.Y) * fraction),
                   shot.Origin.Z + ((end.Z - shot.Origin.Z) * fraction));

            // An entity's impact is on it, so nothing of the world's surface goes with it.
            impacts?.Add(met is { } entity
                ? new ShotImpact(
                    index, bullet, shot.Tick, shot.Shooter, by.Team, shot.Origin, stopped, end, -1,
                    (entity.Normal.X, entity.Normal.Y, entity.Normal.Z))
                {
                    Struck = entity.Player,
                    Solid = entity.Solid,
                    Place = shot.TempEntity,
                }
                : new ShotImpact(index, bullet, shot.Tick, shot.Shooter, by.Team, shot.Origin, stopped, end, hit.Texinfo, hit.Normal)
                {
                    DisplacementTexdata = hit.DisplacementTexdata,
                    SurfaceProp2 = hit.SurfaceProp2,
                    StudioSurfaceProp = hit.StudioSurfaceProp,
                    BrushEntity = hit.BrushEntity,
                    StaticProp = hit.StaticProp,
                    Place = shot.TempEntity,
                });

            if (shot.Own?.Beam is { } beam)
            {
                tracers.Add(new ShotTracer(
                    index, bullet, shot.Tick, shot.Shooter, weapon, beam.System, (beam.From.X, beam.From.Y, beam.From.Z), stopped, end)
                {
                    Place = shot.TempEntity,
                    IsBeam = true,
                });
            }

            if ((count++ % frequency) != 0 || effect is null)
            {
                continue;
            }

            tracers.Add(new ShotTracer(index, bullet, shot.Tick, shot.Shooter, weapon, effect, shot.Origin, stopped, end)
            {
                Place = shot.TempEntity,
                OwnRight = shot.Own?.ViewRight,
            });
        }

        return count;
    }

    /// <summary>`CTFWeaponBase::GetTracerType`, plus `FireBullet`'s `_crit`.</summary>
    /// <remarks>
    /// <code>
    /// if ( m_szTracerEffect[0] ) return "%s_%s", effect, owner team == TF_TEAM_RED ? "red" : "blue";
    /// if ( GetWeaponID() == TF_WEAPON_MINIGUN ) return "BrightTracer";
    /// return BaseClass::GetTracerType();                  // CBaseEntity's: NULL
    /// </code>
    ///
    /// **Not established:** the item's own `tracer_effect` override (`GetStaticData()->GetTracerEffect( team )`),
    /// which replaces the script's effect for items such as the Machina. Filed in B415.
    /// </remarks>
    private static string? TracerType(WeaponScript script, int weaponId, int team, bool critical)
    {
        string? name = null;

        if (script.Value("TracerEffect") is { Length: > 0 } effect)
        {
            name = effect + (team == RedTeam ? "_red" : "_blue");
        }
        else if (weaponId == MinigunId)
        {
            name = MinigunTracer;
        }

        return name is not null && critical ? name + Critical : name;
    }

    /// <summary>A mode's integer: <c>Secondary_</c> falls back to the primary's value, as the parser does.</summary>
    private static int Whole(WeaponScript script, bool secondary, string key, int otherwise)
    {
        int primary = int.TryParse(script.Value(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int read)
            ? read
            : otherwise;

        return secondary &&
               int.TryParse(script.Value("Secondary_" + key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int second)
            ? second
            : primary;
    }

    /// <summary>A mode's real number, with the same fallback.</summary>
    private static float Real(WeaponScript script, bool secondary, string key, float otherwise)
    {
        float primary = float.TryParse(script.Value(key), NumberStyles.Float, CultureInfo.InvariantCulture, out float read)
            ? read
            : otherwise;

        return secondary &&
               float.TryParse(script.Value("Secondary_" + key), NumberStyles.Float, CultureInfo.InvariantCulture, out float second)
            ? second
            : primary;
    }

    /// <summary>
    /// Every tracer system a weapon can draw, as each weapon's `Precache` names its own: the script's `TracerEffect` for
    /// both teams, plain and critical (`tf_weaponbase.cpp:495-520`), and the minigun's `BrightTracer`.
    /// </summary>
    /// <returns>The systems, each once.</returns>
    /// <remarks>*Not established:* an item's own `tracer_effect`, which `Precache` takes over the script's (B415).</remarks>
    public IReadOnlyList<string> Systems()
    {
        HashSet<string> systems = new(StringComparer.OrdinalIgnoreCase);
        foreach (string alias in TfWeaponAliases.All)
        {
            if (Script(alias)?.Value("TracerEffect") is { Length: > 0 } effect)
            {
                systems.UnionWith([effect + "_red", effect + "_red" + Critical, effect + "_blue", effect + "_blue" + Critical]);
            }
        }

        // `CTFSniperRifle::Precache`'s beams and the fizzle of one that would not fire.
        systems.UnionWith([MinigunTracer, MinigunTracer + Critical, RailgunBeam + "_red", RailgunBeam + "_blue", SniperFizzle]);
        return [.. systems];
    }

    /// <summary>`MaybeDrawRailgunBeam`'s system, before its team's suffix.</summary>
    internal const string RailgunBeam = "dxhr_sniper_rail";

    /// <summary>`HandleNoScopeFireDeny`'s (`tf_weapon_sniperrifle.cpp:718-731`).</summary>
    internal const string SniperFizzle = "dxhr_sniper_fizzle";

    /// <summary>`GetTracerType`'s minigun answer.</summary>
    private const string MinigunTracer = "BrightTracer";

    /// <summary>`FireBullet`'s suffix for a critical shot's tracer.</summary>
    private const string Critical = "_crit";

    /// <summary>One weapon script, read once whether or not it exists.</summary>
    private WeaponScript? Script(string alias)
    {
        // Concurrent: the walk ahead's host and the drawn one fire shots on two threads through one map's tracers.
        return _scripts.GetOrAdd(alias, static (name, read) => WeaponScript.Read(read, name), _readFile);
    }
}
