using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A flame manager's networked fields (`DT_TFFlameManager`, `DT_TFPointManager`).</summary>
/// <param name="Weapon">`m_hWeapon`, resolved.</param>
/// <param name="Attacker">`m_hAttacker`, resolved.</param>
/// <param name="Firing">`m_bIsFiring`.</param>
/// <param name="Seed">`m_nRandomSeed`.</param>
/// <param name="Next">`m_unNextPointIndex`.</param>
/// <param name="Spread">`m_flSpreadDegree`.</param>
/// <param name="RedirectedSize">`m_flRedirectedFlameSizeMult`.</param>
/// <param name="StartSize">`m_flFlameStartSizeMult`.</param>
/// <param name="EndSize">`m_flFlameEndSizeMult`.</param>
/// <param name="IgnorePlayerVelocity">`m_flFlameIgnorePlayerVelocity`.</param>
/// <param name="ReflectionLife">`m_flFlameReflectionAdditionalLifeTime`.</param>
/// <param name="MaxReflections">`m_iMaxFlameReflectionCount`.</param>
/// <param name="Reflects">`m_nShouldReflect`.</param>
/// <param name="Speed">`m_flFlameSpeed`.</param>
/// <param name="Life">`m_flFlameLifeTime`.</param>
/// <param name="LifeOffset">`m_flRandomLifeTimeOffset`.</param>
/// <param name="Gravity">`m_flFlameGravity`.</param>
/// <param name="Drag">`m_flFlameDrag`.</param>
/// <param name="Up">`m_flFlameUp`.</param>
public readonly record struct FlameSent(
    int? Weapon,
    int? Attacker,
    bool Firing,
    int Seed,
    int Next,
    float Spread,
    float RedirectedSize,
    float StartSize,
    float EndSize,
    float IgnorePlayerVelocity,
    float ReflectionLife,
    int MaxReflections,
    int Reflects,
    float Speed,
    float Life,
    float LifeOffset,
    float Gravity,
    float Drag,
    float Up);

/// <summary>One point of a flame as a frame left it, which the effect has as control point <see cref="Point"/> + 1.</summary>
/// <param name="Point">`m_nPointIndex`.</param>
/// <param name="At">`m_vecPosition`.</param>
/// <param name="Velocity">`m_vecAttackerVelocity + m_vecVelocity`.</param>
/// <param name="Radius">`GetRadius`.</param>
/// <param name="Density">1 as it is made, down to 0.01 as it ends (`tf_flame.cpp:46`, `:927-953`).</param>
/// <param name="Life">`m_flLifeTime`.</param>
public readonly record struct FlamePoint(int Point, Vector3 At, Vector3 Velocity, float Radius, float Density, float Life);

/// <summary>What a box swept through the world met; null for nothing.</summary>
/// <param name="Fraction">How far it went.</param>
/// <param name="StartSolid">Whether it began inside something.</param>
/// <param name="Normal">The face it met.</param>
public readonly record struct FlameHit(float Fraction, bool StartSolid, Vector3 Normal);

/// <summary>What one frame's or packet's flames fly through, built by the first point that asks: every other shares it.</summary>
/// <param name="build">The trace from a place to another with half a box's size (<see cref="ClientEntityList.FlameTrace"/>), or null with no map.</param>
internal sealed class FlameWorld(Func<Func<Vector3, Vector3, float, FlameHit?>?>? build)
{
    private Func<Vector3, Vector3, float, FlameHit?>? _trace;
    private Func<Vector3, bool>? _water;
    private bool _built;

    public Func<Vector3, bool> Water(ClientEntityList list) => _water ??= list.Water();

    public FlameHit? Trace(Vector3 from, Vector3 to, float half)
    {
        if (!_built)
        {
            _built = true;
            _trace = build?.Invoke();
        }

        return _trace?.Invoke(from, to, half);
    }
}

/// <summary>
/// `C_TFFlameManager` over `C_TFPointManager` (`tf_flame.cpp`, `tf_point_manager.cpp`, B1023): the points a flamethrower's flame is drawn
/// along, which each client flies itself from the ticks the server made them on, and the effect they drive.
/// </summary>
/// <remarks>
/// <code>
/// PostDataUpdate  every index up to the server's next not yet made: none on tick 0, wait for one ahead; else made at the holder's eyes,
///                 its spread and life from the stream seeded by tick + seed + index; made late, moved on  (tf_point_manager.cpp:181-219)
/// OnDataChanged   m_bIsFiring moved → the effect stopped, and one begun while it fires                     (tf_flame.cpp:232-240, :956-985)
/// ClientThink     each frame: a point past its life or in water goes; the rest fly, slide along what they meet, and slow
///                 (tf_point_manager.cpp:233-380, tf_flame.cpp:1064-1097)
///                 no point left and not firing → every particle destroyed                                  (tf_flame.cpp:1030-1038)
/// </code>
/// A point's position is its muzzle by the eye angles (`GetFlameOriginPos`, 40 ahead and 5 right of the eye), not the model's; the effect's
/// point 0 is the model's, which only the drawing side knows.
/// </remarks>
public sealed class ClientFlameManager
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CTFFlameManager";

    /// <summary>`MAX_POINT_MANAGER_POINTS`.</summary>
    internal const int MaxPoints = 30;

    /// <summary>`tf_flamethrower_boxsize`.</summary>
    private const float BoxSize = 12f;

    /// <summary>`tf_flamethrower_new_flame_offset`, "40 5 0".</summary>
    private const float Ahead = 40f, Aside = 5f;

    /// <summary>`PATTACH_CUSTOMORIGIN`.</summary>
    private const int CustomOrigin = 2;

    private readonly List<Point> _points = [];
    private readonly UniformRandomStream _random = new();
    private FlameSent _sent;

    /// <summary>`m_unClientNextPointIndex`.</summary>
    private int _next;

    /// <summary>`m_flLastUpdateTime`, curtime from the constructor.</summary>
    private float _updated;

    private bool _wasFiring;

    /// <summary>`m_hParticleEffect`, by its place in the feed.</summary>
    private int? _effect;

    /// <summary>A manager just made.</summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal ClientFlameManager(float curtime) => _updated = curtime;

    /// <summary>Its effect's place in <see cref="EffectDispatchFeed.Created"/>, stopped or not, until another is made or it is destroyed; null for none.</summary>
    public int? Effect => _effect;

    /// <summary>`m_hWeapon`, whose `muzzle` is the effect's point 0.</summary>
    public int? Weapon => _sent.Weapon;

    /// <summary>`SetControlPointIndex` as the effect last heard it: the newest point's control point, 0 until one is made after it.</summary>
    public int Target { get; private set; }

    /// <summary>
    /// The points as they stand, oldest first, with what `UpdateFlameParticleControlPoint` gives the effect of each (`tf_flame.cpp:927-953`).
    /// </summary>
    /// <returns>A list of the caller's own.</returns>
    public IReadOnlyList<FlamePoint> Points()
    {
        if (_points.Count == 0)
        {
            return [];
        }

        FlamePoint[] points = new FlamePoint[_points.Count];

        for (int index = 0; index < points.Length; index++)
        {
            Point point = _points[index];
            points[index] = new FlamePoint(
                point.Index, point.At, point.Carried + point.Velocity, RadiusOf(point, _shown),
                Remapped(_shown - point.Made, point.Life, 1f, 0.01f), point.Life);
        }

        return points;
    }

    /// <summary>`curtime` as the points last moved, or one was last made.</summary>
    private float _shown;

    /// <summary>`PostDataUpdate` (`tf_point_manager.cpp:181-219`), as the packet is read.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="sent">The fields.</param>
    /// <param name="spawned">`m_nSpawnTime`.</param>
    /// <param name="curtime">`gpGlobals->curtime`, the packet's.</param>
    /// <param name="world">What a point made late flies through.</param>
    internal void PostDataUpdate(ClientEntityList list, FlameSent sent, int[] spawned, float curtime, FlameWorld? world = null)
    {
        _sent = sent;
        _shown = curtime;
        int now = (int)(0.5f + (curtime / list.IntervalPerTick));

        while (_next != sent.Next && _next is >= 0 and < MaxPoints)
        {
            int tick = spawned[_next];

            if (tick != 0)
            {
                if (now < tick)
                {
                    break;
                }

                Point made = Make(list, _next, tick, curtime);
                _points.Add(made);

                if (now > tick)
                {
                    // "need to update new point to catch up to current time".
                    _ = Fly(made, _updated - (tick * list.IntervalPerTick), curtime, world);
                }

                if (_effect is not null)
                {
                    Target = made.Index + 1;
                }
            }

            _next = (_next + 1) % MaxPoints;
        }
    }

    /// <summary>`OnDataChanged` (`tf_flame.cpp:232-240`).</summary>
    internal void DataChanged(ClientEntityList list, ClientEntity manager)
    {
        if (_wasFiring == _sent.Firing)
        {
            return;
        }

        _wasFiring = _sent.Firing;

        // `OnFiringStateChange` (`:956-985`): stopped, the old one is still the manager's until another is made.
        if (_effect is { } old)
        {
            list.Particles.StopCreated(manager.Index, old, list.FrameTick);
        }

        if (_sent.Firing)
        {
            // A flamethrower in nobody's hands names none, and `Create( NULL, … )` makes none.
            string? name = list.Get(_sent.Weapon ?? ClientEntity.NoParent) is { Flamethrower: not null } gun
                ? ClientFlamethrower.FlameName(list, gun)
                : "new_flame";
            _effect = name is null
                ? null
                : list.Particles.Create(manager.Index, name, CustomOrigin, -1, list.FrameTick, bearer: _sent.Attacker, flame: true);
            Target = 0;
        }
    }

    /// <summary>`ClientThink` → `Update` (`tf_point_manager.cpp:223-306`, `tf_flame.cpp:1003-1062`).</summary>
    internal void Think(ClientEntityList list, ClientEntity manager, float curtime, FlameWorld? world = null)
    {
        float seconds = curtime - _updated;
        if (seconds > 0f)
        {
            _updated = curtime;
            Move(list, seconds, curtime, world);
        }

        // `RemoveAllParticles`, asked whether time passed or not: the one it holds, every particle at once; those it let go of before live out
        // theirs.
        if (_points.Count == 0 && !_sent.Firing)
        {
            Removed(list, manager);
        }

        _shown = curtime;
    }

    /// <summary>`RemoveAllParticles` (`tf_flame.cpp:991-999`), `UpdateOnRemove`'s too (`:169-173`).</summary>
    internal void Removed(ClientEntityList list, ClientEntity manager)
    {
        if (_effect is { } effect)
        {
            list.Particles.DestroyCreated(manager.Index, effect, list.FrameTick);
            _effect = null;
        }
    }

    private void Move(ClientEntityList list, float seconds, float curtime, FlameWorld? world)
    {
        if (_points.Count == 0)
        {
            return;
        }

        Func<Vector3, bool> water = world?.Water(list) ?? list.Water();

        for (int index = _points.Count - 1; index >= 0; index--)
        {
            Point point = _points[index];

            if (curtime > point.Made + point.Life || water(point.At) || !Fly(point, seconds, curtime, world))
            {
                _points.RemoveAt(index);
            }
        }
    }

    /// <summary>`InitializePoint` (`tf_point_manager.cpp:70-86`, `tf_flame.cpp:250-260`).</summary>
    private Point Make(ClientEntityList list, int index, int tick, float curtime)
    {
        _random.SetSeed(unchecked(tick + _sent.Seed + index));

        Vector3 at = Vector3.Zero, velocity = Vector3.Zero, carried = Vector3.Zero;
        ClientEntity? holder = list.PlayerAt(list.Get(_sent.Weapon ?? ClientEntity.NoParent)?.WeaponOwner);

        if (holder is not null)
        {
            // `GetNetworkEyeAngles()` for the place, `EyeAngles()` for the way: the recorder's own are not rounded for the network.
            (Vector3 forward, Vector3 right, _) = Axes((holder.EyeAngles[0], holder.EyeAngles[1]));
            at = Eye(holder) + (((forward * Ahead) + (right * Aside)) * holder.ModelScale);
        }

        if (list.PlayerAt(_sent.Attacker) is { } attacker)
        {
            (Vector3 forward, _, _) = Axes(list.EyeAnglesOf(attacker));
            velocity = Spread(forward) * _sent.Speed;
            carried = new Vector3(attacker.Velocity[0], attacker.Velocity[1], attacker.Velocity[2]);
        }

        return new Point(index)
        {
            At = at,
            Velocity = velocity,
            Carried = carried,
            Made = curtime,
            Life = _sent.Life + _random.RandomFloat(-_sent.LifeOffset, _sent.LifeOffset),
        };
    }

    /// <summary>`CShotManipulator::ApplySpread( spread, 1, stream )` (`shot_manipulator.h:56-94`).</summary>
    private Vector3 Spread(Vector3 forward)
    {
        if (!(_sent.Spread > 0f))
        {
            return forward;
        }

        const float Flatness = 0.5f;
        float x, y;

        do
        {
            x = (_random.RandomFloat(-1f, 1f) * Flatness) + (_random.RandomFloat(-1f, 1f) * (1f - Flatness));
            y = (_random.RandomFloat(-1f, 1f) * Flatness) + (_random.RandomFloat(-1f, 1f) * (1f - Flatness));
        }
        while ((x * x) + (y * y) > 1f);

        // `VectorVectors`, straight up or down included.
        Vector3 right = forward is { X: 0f, Y: 0f } ? new Vector3(0f, -1f, 0f) : Vector3.Normalize(Vector3.Cross(forward, Vector3.UnitZ));
        Vector3 up = forward is { X: 0f, Y: 0f } ? new Vector3(-forward.Z, 0f, 0f) : Vector3.Normalize(Vector3.Cross(right, forward));
        float wide = _sent.Spread * (MathF.PI / 180f);

        return forward + (right * (x * wide)) + (up * (y * wide));
    }

    /// <summary>`UpdatePoint` (`tf_point_manager.cpp:309-380`); false for one to be removed.</summary>
    private bool Fly(Point point, float seconds, float curtime, FlameWorld? world)
    {
        if (seconds <= 0f)
        {
            return true;
        }

        float radius = RadiusOf(point, curtime);
        Vector3 falls = new(0f, 0f, _sent.Gravity * seconds);
        Vector3 way = Unit(point.Velocity);

        // "only add attacker vel in the direction of base vel" (`tf_flame.cpp:1185-1199`).
        Vector3 moves = point.Velocity + falls + new Vector3(0f, 0f, _sent.Up) + (way * Vector3.Dot(point.Carried, way));
        Vector3 to = point.At + (moves * seconds);
        Vector3 leaves = point.Velocity;

        if (world?.Trace(point.At, to, radius) is { } hit)
        {
            if (hit.StartSolid)
            {
                return false;
            }

            point.Hits++;
            if (_sent.MaxReflections > 0 && point.Hits > _sent.MaxReflections)
            {
                return false;
            }

            // `OnPointHitWall` (`tf_flame.cpp:1064-1097`): on along the wall, the attacker's speed forgotten.
            point.Life += _sent.ReflectionLife;
            leaves = moves - (hit.Normal * Vector3.Dot(hit.Normal, moves));
            if (_sent.Reflects > 0)
            {
                leaves = (leaves * 2f) - moves;
            }

            point.Carried = Vector3.Zero;
            to = Vector3.Lerp(point.At, to, hit.Fraction) + (hit.Normal * RadiusOf(point, curtime)) + (leaves * ((1f - hit.Fraction) * seconds));
        }

        point.Velocity = Slowed(leaves, seconds) + falls;

        if (_sent.IgnorePlayerVelocity is not 0f)
        {
            point.Carried = Slowed(point.Carried, seconds);
        }

        point.At = to;
        return true;
    }

    private Vector3 Slowed(Vector3 velocity, float seconds)
    {
        float speed = velocity.Length();

        return Unit(velocity) * Math.Clamp(speed - (seconds * _sent.Drag * speed), 0f, speed);
    }

    /// <summary>`GetRadius` with `GetFlameSizeMult` (`tf_flame.cpp:816-838`, `:1201`).</summary>
    private float RadiusOf(Point point, float curtime)
    {
        float size = Remapped(curtime - point.Made, point.Life, _sent.StartSize, _sent.EndSize);

        return BoxSize * (point.Hits > 0 ? size * _sent.RedirectedSize : size);
    }

    /// <summary>`RemapValClamped( age, 0, life, from, to )`.</summary>
    private static float Remapped(float age, float life, float from, float to)
    {
        if (life is 0f)
        {
            return age >= life ? to : from;
        }

        return from + ((to - from) * Math.Clamp(age / life, 0f, 1f));
    }

    /// <summary>`EyePosition`: his view offset, which only the local player is sent, else his class's (`GetClassEyeHeight`).</summary>
    private static Vector3 Eye(ClientEntity player)
    {
        const int Ducking = 1 << 1;
        float height = player.ShownEyeHeight ??
            ((player.Flags & Ducking) != 0 ? PlayerEye.Ducking(player.PlayerClass) : PlayerEye.Standing(player.PlayerClass));

        return new Vector3(player.Origin[0], player.Origin[1], player.Origin[2] + height);
    }

    private static (Vector3 Forward, Vector3 Right, Vector3 Up) Axes((float Pitch, float Yaw) angles)
    {
        (float sp, float cp) = MathF.SinCos(angles.Pitch * (MathF.PI / 180f));
        (float sy, float cy) = MathF.SinCos(angles.Yaw * (MathF.PI / 180f));

        return (new Vector3(cp * cy, cp * sy, -sp), new Vector3(sy, -cy, 0f), new Vector3(sp * cy, sp * sy, cp));
    }

    private static Vector3 Unit(Vector3 of) => of == Vector3.Zero ? of : Vector3.Normalize(of);

    /// <summary>`flame_point_t`.</summary>
    private sealed class Point(int index)
    {
        public int Index => index;

        public Vector3 At { get; set; }

        public Vector3 Velocity { get; set; }

        /// <summary>`m_vecAttackerVelocity`.</summary>
        public Vector3 Carried { get; set; }

        public float Made { get; init; }

        public float Life { get; set; }

        /// <summary>`m_nHitWall`.</summary>
        public int Hits { get; set; }
    }
}
