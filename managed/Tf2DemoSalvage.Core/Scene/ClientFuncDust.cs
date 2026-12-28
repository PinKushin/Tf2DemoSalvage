using System;
using System.Collections.Generic;
using System.Numerics;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One mote, `CFuncDustParticle` (`c_func_dust.h:28-36`). Its `m_Color` is written and never read, so it is not kept.</summary>
/// <param name="Position">`m_Pos`.</param>
/// <param name="Velocity">`m_vVelocity`.</param>
/// <param name="Lifetime">`m_flLifetime`, from 0 up.</param>
/// <param name="DieTime">`m_flDieTime`.</param>
/// <param name="Size">`m_flSize`, by its depth where the volume scales its motes.</param>
public readonly record struct DustMote(Vector3 Position, Vector3 Velocity, float Lifetime, float DieTime, float Size);

/// <summary>`C_Func_Dust` (`c_func_dust.cpp`): a map's `func_dustmotes` or `func_dustcloud`, a brush that fills itself with motes (B990).</summary>
/// <remarks>
/// <code>
/// OnDataChanged:      created: sort origin = WorldSpaceCenter();  FROZEN → AttemptSpawnNewParticle, m_SpawnRate times
///                     always:  m_Spawner.Init( m_SpawnRate )
/// ClientThink:        FROZEN → nothing;  ON → a mote for each m_Spawner.NextEvent of min( frametime, 0.1 );  the box, grown by m_flSizeMax
/// SimulateParticles:  not FROZEN: lifetime += dt, gone at m_flDieTime;  else x and y of the velocity by 50 a second to the wind's;  moved
/// AttemptSpawn…:      up to 10 tries at a random place in the box until one is CONTENTS_SOLID in the brush model
/// </code>
/// **Neither the view nor dormancy stops it**: it thinks always (`client_thinklist.cpp:186-200` asks nothing of dormancy), and its effect's
/// `ShouldSimulate` is always true. So its motes are the demo's, kept on the entity and copied with it, and a seek lands on the playthrough's (D270).
///
/// **Its place is the map's origin**: the table is `NOBASE` and sends no origin or angles (`func_dust.cpp:85-99`), and `WorldAlignMins` is
/// the collision bounds as they are. A volume with an origin brush therefore fills the room round the map's origin, in TF2 too.
///
/// Every draw is `rand()` (`Vector::Random`, `vector.h:556-562`; `RemapVal( rand(), … )`), the client's one stream (<see cref="ClientEntityList.Rand"/>).
/// </remarks>
public sealed class ClientFuncDust
{
    /// <summary>The server class of both.</summary>
    public const string ClassName = "CFunc_Dust";

    /// <summary>What it draws with, whatever the map says (`c_func_dust.cpp:159`).</summary>
    public const string Material = "particle/sparkles";

    internal const string Table = "DT_Func_Dust";

    /// <summary>`DUSTFLAGS_ON`, `DUSTFLAGS_SCALEMOTES` and `DUSTFLAGS_FROZEN` (`func_dust_shared.h:16-18`).</summary>
    private const int On = 1, ScaleMotes = 2, FrozenFlag = 4;

    /// <summary>`DUST_ACCEL`.</summary>
    private const float Acceleration = 50f;

    /// <summary>`nTests`.</summary>
    private const int Tries = 10;

    /// <summary>The longest step `UpdateAllEffects` and `ClientThink` take of a frame (`particlemgr.cpp:1947-1948`, `c_func_dust.cpp:189`).</summary>
    internal const float LongestStep = 0.1f;

    private readonly List<DustMote> _motes = [];
    private int _flags;
    private int _spawnRate;
    private int _speedMax;
    private (int Min, int Max) _lifetime;
    private (float Min, float Max) _size;

    /// <summary>Above Valve: the most a frozen volume asks for at once. Its rate is 12 bits as TF2 sends it, and as wide as a demo says it is.</summary>
    private const int MostFrozen = 1 << 12;

    private float _fallSpeed;
    private string? _model;
    private Vector3 _mins;
    private Vector3 _maxs;

    /// <summary>`m_Spawner`; its creation's `OnDataChanged` sets it before any think.</summary>
    private TimedEvent _spawner;

    /// <summary>`FLAGS_FIRST_FRAME`: the manager's first pass over an effect simulates nothing (`particlemgr.cpp:1977-1980`).</summary>
    private bool _firstFrame = true;

    /// <summary>The motes alive, oldest first.</summary>
    public IReadOnlyList<DustMote> Motes => _motes;

    /// <summary>`m_Color`: sent as the bytes lie, red lowest, with no proxy (`func_dust.cpp:86`), unlike a light glow's.</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) Color { get; private set; }

    /// <summary>`m_DistMax`: none is drawn deeper in the view.</summary>
    public int DistMax { get; private set; }

    /// <summary>`DUSTFLAGS_SCALEMOTES`, a `func_dustmotes`': each mote as large on the screen at any depth.</summary>
    public bool ScalesMotes => (_flags & ScaleMotes) != 0;

    /// <summary>`DUSTFLAGS_FROZEN`: made once, never moved, never faded by age.</summary>
    public bool Frozen => (_flags & FrozenFlag) != 0;

    /// <summary>`SetSortOrigin`, from its creation.</summary>
    public Vector3 SortOrigin { get; private set; }

    /// <summary>`SetBBox`'s, from its first think; null before it, and always for a frozen one, whose box is its motes' (`particlemgr.cpp:638-651`).</summary>
    public (Vector3 Min, Vector3 Max)? Box { get; private set; }

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    /// <param name="model">The brush model `m_nModelIndex` names, `*N`; null for none.</param>
    internal void Receive(EntityState state, string? model)
    {
        uint color = unchecked((uint)(state.Integer($"{Table}.m_Color") ?? 0));

        Color = ((byte)(color & 0xFF), (byte)((color >> 8) & 0xFF), (byte)((color >> 16) & 0xFF), (byte)(color >> 24));
        _spawnRate = state.Integer($"{Table}.m_SpawnRate") ?? 0;
        _speedMax = state.Integer($"{Table}.m_SpeedMax") ?? 0;
        _size = (state.Number($"{Table}.m_flSizeMin") ?? 0f, state.Number($"{Table}.m_flSizeMax") ?? 0f);
        DistMax = state.Integer($"{Table}.m_DistMax") ?? 0;
        _lifetime = (state.Integer($"{Table}.m_LifetimeMin") ?? 0, state.Integer($"{Table}.m_LifetimeMax") ?? 0);
        _flags = state.Integer($"{Table}.m_DustFlags") ?? 0;
        _fallSpeed = state.Number($"{Table}.m_FallSpeed") ?? 0f;
        _model = model;

        (float x, float y, float z) = state.Vector("DT_CollisionProperty.m_vecMins") ?? default;
        _mins = new Vector3(x, y, z);
        (x, y, z) = state.Vector("DT_CollisionProperty.m_vecMaxs") ?? default;
        _maxs = new Vector3(x, y, z);
    }

    /// <summary>`OnDataChanged`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(ClientEntityList list, bool created)
    {
        if (created)
        {
            SortOrigin = (_mins + _maxs) * 0.5f;

            for (int each = 0; Frozen && each < Math.Min(_spawnRate, MostFrozen); each++)
            {
                AttemptSpawn(list);
            }
        }

        // Any packet that names it makes the next mote due at once.
        _spawner = new TimedEvent(_spawnRate);
    }

    /// <summary>`ClientThink`, every frame from its creation.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    internal void Think(ClientEntityList list, float frameTime)
    {
        if (Frozen)
        {
            return;
        }

        if ((_flags & On) != 0)
        {
            float left = MathF.Min(frameTime, LongestStep);

            while (_spawner.Next(ref left))
            {
                AttemptSpawn(list);
            }
        }

        Vector3 grown = new(_size.Max);
        Box = (_mins - grown, _maxs + grown);
    }

    /// <summary>`CParticleMgr::UpdateAllEffects`' pass over it, with `CDustEffect::SimulateParticles`.</summary>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    /// <param name="wind">`GetWindspeedAtTime` (<see cref="ClientEntityList.Windspeed"/>).</param>
    internal void Simulate(float frameTime, Vector3 wind)
    {
        if (_firstFrame)
        {
            _firstFrame = false;
            return;
        }

        if (Frozen)
        {
            return;
        }

        float step = MathF.Min(frameTime, LongestStep);

        // The velocity by the frame's own time, not the step's (`c_func_dust.cpp:112`).
        float change = frameTime * Acceleration;
        int kept = 0;

        for (int each = 0; each < _motes.Count; each++)
        {
            DustMote mote = _motes[each];
            float lifetime = mote.Lifetime + step;

            if (lifetime >= mote.DieTime)
            {
                continue;
            }

            Vector3 velocity = new(Toward(mote.Velocity.X, wind.X, change), Toward(mote.Velocity.Y, wind.Y, change), mote.Velocity.Z);
            _motes[kept++] = mote with { Lifetime = lifetime, Velocity = velocity, Position = mote.Position + (velocity * step) };
        }

        _motes.RemoveRange(kept, _motes.Count - kept);
    }

    /// <summary>A speed taken toward the wind's and not past it.</summary>
    private static float Toward(float speed, float wind, float change) =>
        speed < wind ? MathF.Min(speed + change, wind) : MathF.Max(speed - change, wind);

    /// <summary>`AttemptSpawnNewParticle`.</summary>
    private void AttemptSpawn(ClientEntityList list)
    {
        if (_model is not { } model || list.SolidInModel is not { } solid)
        {
            return;
        }

        for (int test = 0; test < Tries; test++)
        {
            Vector3 at = _mins + ((_maxs - _mins) * RandomVector(list, 0f, 1f));

            if (!solid(model, at))
            {
                continue;
            }

            // `AllocParticle` answers none at the limit, and nothing more is drawn for it.
            if (list.ParticleRoom() > 0)
            {
                Vector3 velocity = RandomVector(list, -_speedMax, _speedMax) - new Vector3(0f, 0f, _fallSpeed);
                float die = list.Rand(_lifetime.Min, _lifetime.Max);
                float size = ScalesMotes ? list.Rand(_size.Min / 10000f, _size.Max / 10000f) : list.Rand(_size.Min, _size.Max);

                _motes.Add(new DustMote(at, velocity, 0f, die, size));
                list.ParticlesMade(1);
            }

            return;
        }
    }

    /// <summary>`RandomVector`: x, y, then z.</summary>
    private static Vector3 RandomVector(ClientEntityList list, float minimum, float maximum)
    {
        float x = list.Rand(minimum, maximum);
        float y = list.Rand(minimum, maximum);

        return new Vector3(x, y, list.Rand(minimum, maximum));
    }
}
