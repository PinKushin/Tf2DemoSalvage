using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The cloud a Gas Passer's can leaves where it bursts: `C_TFGasManager` over `C_TFPointManager` (`tf_weapon_jar_gas.cpp`, `tf_point_manager.cpp`, B1396).</summary>
/// <remarks>
/// <code>
/// PostDataUpdate, created   each of the server's points, all made in one tick, at the manager's place and up to 25 units aside, from the stream
///                           seeded by its tick + the seed + its index; no later packet makes any      (tf_point_manager.cpp:181-219, tf_weapon_jar_gas.cpp:636-646)
/// ClientThink → Update      a point past its 5 seconds or in water goes, and its effect stops, unless it was the last
///                           while any moves: each falls, 5 times 25 units a second, where 25 under it nothing solid is within a fifth of that; then each
///                           in turn goes 10 units from the middle of those nearer than 47.5              (:397-533)
///                           gas_can_blue or gas_can_red at each, made once and moved with it              (:548-600)
/// </code>
/// </remarks>
public sealed class ClientGas
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CTFGasManager";

    private const string Blue = "gas_can_blue", Red = "gas_can_red";

    /// <summary>`TF_GAS_LIFETIME`, `TF_GAS_POINT_RADIUS`, `TF_GAS_FALLRATE` and `TF_GAS_MOVE_DISTANCE`.</summary>
    private const float Life = 5f, Radius = 25f, FallRate = 5f, Apart = 10f;

    /// <summary>`PATTACH_CUSTOMORIGIN`.</summary>
    private const int CustomOrigin = 2;

    private readonly List<Point> _points = [];

    /// <summary>Those no longer in the list whose effects are in `m_hGasParticleEffects` still.</summary>
    private readonly List<Point> _gone = [];

    private readonly bool _blue;
    private float? _moved;
    private bool _moving = true;

    /// <summary>One whose first packet has been read.</summary>
    /// <param name="blue">`GetTeamNumber() == TF_TEAM_BLUE`.</param>
    /// <param name="at">`GetNetworkOrigin()`.</param>
    /// <param name="seed">`m_nRandomSeed`.</param>
    /// <param name="next">`m_unNextPointIndex`.</param>
    /// <param name="spawned">`m_nSpawnTime`.</param>
    /// <param name="curtime">`gpGlobals->curtime`, the packet's.</param>
    /// <param name="interval">Seconds a tick.</param>
    internal ClientGas(bool blue, Vector3 at, int seed, int next, IReadOnlyList<int> spawned, float curtime, float interval)
    {
        _blue = blue;
        int now = (int)(0.5f + (curtime / interval));
        UniformRandomStream random = new();

        for (int index = 0; index < spawned.Count && index != next; index++)
        {
            int tick = spawned[index];

            if (tick == 0)
            {
                continue;
            }

            // "wait until we can spawn", which no later packet does.
            if (now < tick)
            {
                break;
            }

            random.SetSeed(unchecked(tick + seed + index));

            // `Vector( RandomFloat( … ), RandomFloat( … ), 0 )`: the compiler evaluates the last argument first, so y is drawn before x
            // (measured: a server's cloud flown from its own seeds, the `gas` probe).
            float y = random.RandomFloat(-Radius, Radius);
            _points.Add(new Point { At = at + new Vector3(random.RandomFloat(-Radius, Radius), y, 0f), Ends = curtime + Life });
        }
    }

    /// <summary>The systems it makes, which a map loads whether or not the demo's table lists them.</summary>
    public static IReadOnlyList<string> Systems { get; } = [Blue, Red];

    /// <summary>Where its points are.</summary>
    internal IEnumerable<Vector3> Points
    {
        get
        {
            foreach (Point point in _points)
            {
                yield return point.At;
            }
        }
    }

    /// <summary>`ClientThink` → `Update`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="manager">The manager.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="trace">`UTIL_TraceLine( …, MASK_SOLID_BRUSHONLY, …, COLLISION_GROUP_NONE )`; null with no map.</param>
    internal void Think(ClientEntityList list, ClientEntity manager, float curtime, TauntCameraTrace? trace)
    {
        if (_points.Count == 0)
        {
            return;
        }

        Func<Vector3, bool> water = list.Water();

        for (int index = _points.Count - 1; index >= 0; index--)
        {
            Point point = _points[index];

            if (curtime > point.Ends || water(point.At))
            {
                _gone.Add(point);
                _points.RemoveAt(index);
            }
        }

        // With none left it returns before "clean up gas that has gone away", so their effects run on until the server takes the manager.
        if (_points.Count == 0)
        {
            return;
        }

        foreach (Point point in _gone)
        {
            Stop(list, manager, point);
        }

        _gone.Clear();

        // Its first has no time behind it (`m_flLastMoveUpdate`, −1 as it is made).
        float seconds = curtime - (_moved ?? curtime);
        _moved = curtime;

        if (_moving)
        {
            bool fell = Fall(seconds, trace), parted = Part(trace);
            _moving = fell || parted;
        }

        foreach (Point point in _points)
        {
            point.Track.Put(list.FrameTick, point.At);
            point.Effect ??= list.Particles.Create(
                manager.Index, _blue ? Blue : Red, CustomOrigin, -1, list.FrameTick, at: ((point.At.X, point.At.Y, point.At.Z), default), whoeverWatches: true,
                track: point.Track);
        }
    }

    /// <summary>`UpdateOnRemove`, whose every effect stops (`gas_particle_t`'s destructor).</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="manager">The manager.</param>
    internal void Removed(ClientEntityList list, ClientEntity manager)
    {
        foreach (Point point in _points)
        {
            Stop(list, manager, point);
        }

        foreach (Point point in _gone)
        {
            Stop(list, manager, point);
        }

        _points.Clear();
        _gone.Clear();
    }

    /// <summary>"move them down": the way asked is a fifth of the way taken.</summary>
    private bool Fall(float seconds, TauntCameraTrace? trace)
    {
        bool any = false;
        Vector3 down = new(0f, 0f, -Radius * seconds);

        foreach (Point point in _points)
        {
            Vector3 bottom = point.At - new Vector3(0f, 0f, Radius);

            if (Clear(trace, bottom, bottom + down))
            {
                point.At += down * FallRate;
                any = true;
            }
        }

        return any;
    }

    /// <summary>"now have them separate", each from where those before it have gone.</summary>
    private bool Part(TauntCameraTrace? trace)
    {
        bool any = false;

        foreach (Point point in _points)
        {
            Vector3 toward = Vector3.Zero;
            int near = 0;

            foreach (Point other in _points)
            {
                Vector3 between = other.At - point.At;

                if (!ReferenceEquals(other, point) && between.Length() < Radius * 1.9f)
                {
                    toward += between;
                    near++;
                }
            }

            if (near == 0)
            {
                continue;
            }

            // `Normalized()`, which leaves zero.
            Vector3 away = toward == Vector3.Zero ? Vector3.Zero : Vector3.Normalize(toward / near) * -Apart;

            if (Clear(trace, point.At, point.At + away))
            {
                point.At += away;
                any = true;
            }
        }

        return any;
    }

#pragma warning disable S1244 // `tr.fraction != 1.f`, the engine's own.
    private static bool Clear(TauntCameraTrace? trace, Vector3 from, Vector3 to) => trace is null || trace(from, to, 0f, false) == 1f;
#pragma warning restore S1244

    private static void Stop(ClientEntityList list, ClientEntity manager, Point point)
    {
        if (point.Effect is { } effect)
        {
            list.Particles.StopCreated(manager.Index, effect, list.FrameTick);
        }
    }

    /// <summary>`tf_point_t`, and `gas_particle_t` of it.</summary>
    private sealed class Point
    {
        public Vector3 At { get; set; }

        /// <summary>`m_flSpawnTime + m_flLifeTime`.</summary>
        public float Ends { get; init; }

        public int? Effect { get; set; }

        public EffectTrack Track { get; } = new();
    }
}
