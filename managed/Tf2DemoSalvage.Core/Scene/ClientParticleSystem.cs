using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_ParticleSystem` (`c_particle_system.cpp`): a map's `info_particle_system`, which starts and stops one effect on itself (B986).</summary>
/// <remarks>
/// <code>
/// PreDataUpdate:   m_bOldActive = m_bActive
/// PostDataUpdate:  created: active → think at curtime
///                  else, changed: active → think at curtime;  not → ParticleProp()->StopEmission()
/// ClientThink:     not active → nothing;  no name → nothing;  AllowMapParticleEffect, AllowWeatherParticles refuse → nothing
///                  Create( name, PATTACH_ABSORIGIN_FOLLOW );  each control point entity i → AddControlPoint( i + 1, …_FOLLOW )
///                  curtime − m_flStartTime > 0.01 → SkipToTime( that )
/// </code>
/// *Not built*: `m_iControlPointParents`, which one function of the library reads, the curved cylinder's initializer.
/// </remarks>
public sealed class ClientParticleSystem
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CParticleSystem";

    private const string Table = "DT_ParticleSystem";

    /// <summary>`kMAXCONTROLPOINTS`: one short of 64, since point 0 is the entity itself.</summary>
    private const int MaximumControlPoints = 63;

    /// <summary>`PATTACH_ABSORIGIN_FOLLOW`.</summary>
    private const int AttachAbsOriginFollow = 1;

    /// <summary>The watcher's switch over rain and snow, `CTFGameRules::AllowWeatherParticles` (`tf_gamerules.cpp:866`, `:17448`).</summary>
    public const string DisableWeatherConVar = "tf_particles_disable_weather";

    /// <summary>`s_WeatherEffects` (`tf_gamerules.cpp:17541-17551`): weather whatever its map says of it.</summary>
    private static readonly HashSet<string> WeatherEffects = new(StringComparer.OrdinalIgnoreCase)
    {
        "tf_gamerules", "env_rain_001", "env_rain_002_256", "env_rain_ripples", "env_snow_light_001", "env_rain_gutterdrip",
        "env_rain_guttersplash",
    };

    private static readonly ElementKeys PointKeys = new("m_hControlPointEnts", MaximumControlPoints);

    /// <summary>`m_hControlPointEnts` as sent, beside the point each is; those never named left out.</summary>
    private readonly List<(int Point, int Handle)> _points = [];
    private int _effect;
    private bool _active;
    private bool _oldActive;
    private float _startTime;
    private bool _weather;
    private bool _thinks;

    /// <summary>`PreDataUpdate` and the receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        _oldActive = _active;
        _effect = state.Integer($"{Table}.m_iEffectIndex") ?? 0;
        _active = state.Integer($"{Table}.m_bActive") is { } active && active != 0;
        _startTime = state.Number($"{Table}.m_flStartTime") ?? 0f;
        _weather = state.Integer($"{Table}.m_bWeatherEffect") is { } weather && weather != 0;
        _points.Clear();

        for (int index = 0; index < MaximumControlPoints; index++)
        {
            if (state.Integer(PointKeys[index]) is { } handle && handle != EntityState.NoHandle)
            {
                _points.Add((index + 1, handle));
            }
        }
    }

    /// <summary>`PostDataUpdate`, after the base.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="entity">The entity this is.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void PostDataUpdate(ClientEntityList list, ClientEntity entity, bool created)
    {
        if (_active && (created || !_oldActive))
        {
            _thinks = true;
        }
        else if (!_active && _oldActive && !created)
        {
            list.Particles.StopEmission(entity.Index, list.FrameTick);
        }
    }

    /// <summary>`ClientThink`, once for each time it was asked for.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="entity">The entity this is.</param>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    /// <param name="resolve">`CHandle::Get`: a handle's entity, serial checked, or null.</param>
    internal void Think(ClientEntityList list, ClientEntity entity, float curtime, Func<int?, int?> resolve)
    {
        if (!_thinks)
        {
            return;
        }

        _thinks = false;

        if (!_active || list.Particles.ParticleNames.Name(_effect) is not { Length: > 0 } name ||
            ((_weather || WeatherEffects.Contains(name)) && LocalVisionFlags.IsTrue(list.ClientConVars?.Invoke(DisableWeatherConVar))))
        {
            return;
        }

        float late = curtime - _startTime;
        List<(int Point, int Entity)> points = [];

        foreach ((int point, int handle) in _points)
        {
            if (resolve(handle) is { } target)
            {
                points.Add((point, target));
            }
        }

        list.Particles.Create(
            entity.Index, name, AttachAbsOriginFollow, -1, list.FrameTick, skip: late > 0.01f ? late : 0f,
            points: points.Count > 0 ? points : null);
    }
}
