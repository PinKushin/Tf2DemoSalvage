using System;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>`C_EnvWind` and its `CEnvWindShared` (`c_effects.cpp:1175-1242`, `env_wind_shared.cpp:101-308`): a map's wind, worked out from what the server sent once (B990).</summary>
/// <remarks>
/// <code>
/// OnDataChanged:  Init( seed, start time, yaw, speed ) → everything starts again from the start time;  think at once
/// ClientThink:    WindThink( curtime ), again in 0.01 s
/// WindThink:      each 0.1 s since the start:  angle ±10, speed ±0.2, from the second stream
///                 up to the next switch: the speed goes to its average, up by 150 a second, down by 15
///                 at a switch: gusting → a normal wind and a delay;  else → a gust, a turn, m_flGustDuration
/// </code>
/// **The same wind on the server and every client**: both streams have the sent seed, and every number is drawn by the time and not by the
/// frame. An entity met in the middle of a match catches up from the map's start at its first think, so a seek needs nothing of it.
///
/// Its first controller is the wind of the whole map: `GetWindspeedAtTime` asks no other (`:363-375`), and neither the radius nor the place is sent.
///
/// *Not built*: the tree sway (`UpdateTreeSway`), which `$treesway` materials read: six of TF2's, all `props_island`.
/// </remarks>
public sealed class ClientWind
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CEnvWind";

    /// <summary>The table its fields are in, embedded in `DT_EnvWind`.</summary>
    internal const string Table = "DT_EnvWindShared";

    /// <summary>`WIND_VARIATION_UPDATE_TIME`.</summary>
    private const float VariationInterval = 0.1f;

    /// <summary>`WIND_ACCELERATION` and `WIND_DECELERATION`.</summary>
    private const float Acceleration = 150f, Deceleration = 15f;

    /// <summary>
    /// Above Valve: the most switches one think takes. A demo that says a gust lasts no time and comes at once would hold the engine's loop, and
    /// this viewer, for good. An hour of a gust a second is 7,200.
    /// </summary>
    private const int MostSwitches = 100_000;

    private readonly UniformRandomStream _stream = new();
    private readonly UniformRandomStream _variations = new();
    private (int Min, int Max) _wind;
    private (int Min, int Max) _gust;
    private (float Min, float Max) _gustDelay;
    private float _gustDuration;
    private int _gustDirectionChange;
    private int _seed;
    private int _initialDirection;
    private float _initialSpeed;
    private float _startTime;
    private int _direction;
    private float _speed;
    private float _averageSpeed;
    private float _angleVariation;
    private float _speedVariation;
    private float _variationTime;
    private float _simulatedTime;
    private float _switchTime;
    private bool _gusting;
    private float _nextThink;

    /// <summary>`m_currentWindVector`, units a second; none before its first think.</summary>
    public Vector3 Current { get; private set; }

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        int Whole(string name) => state.Integer($"{Table}.{name}") ?? 0;
        float Number(string name) => state.Number($"{Table}.{name}") ?? 0f;

        _wind = (Whole("m_iMinWind"), Whole("m_iMaxWind"));
        _gust = (Whole("m_iMinGust"), Whole("m_iMaxGust"));
        _gustDelay = (Number("m_flMinGustDelay"), Number("m_flMaxGustDelay"));
        _gustDirectionChange = Whole("m_iGustDirChange");
        _seed = Whole("m_iWindSeed");
        _initialDirection = Whole("m_iInitialWindDir");
        _initialSpeed = Number("m_flInitialWindSpeed");
        _startTime = Number("m_flStartTime");
        _gustDuration = Number("m_flGustDuration");
    }

    /// <summary>`OnDataChanged`: "Whenever we get an update, reset the entire state", `CEnvWindShared::Init`.</summary>
    internal void DataChanged()
    {
        _angleVariation = _speedVariation = 1f;
        _simulatedTime = _switchTime = _variationTime = _startTime;
        _stream.SetSeed(_seed);
        _variations.SetSeed(_seed);
        _direction = _initialDirection;
        _averageSpeed = _speed = _initialSpeed;

        // "Next time a change happens (which will happen immediately), it'll stop gusting."
        _gusting = true;
        _nextThink = 0f;
    }

    /// <summary>`ClientThink`.</summary>
    /// <param name="curtime">`gpGlobals->curtime`.</param>
    internal void Think(float curtime)
    {
        if (_nextThink > curtime)
        {
            return;
        }

        Vary(curtime);

        for (int switches = 0; switches < MostSwitches; switches++)
        {
            float toSwitch = _switchTime - _simulatedTime;
            float most = curtime - _simulatedTime;
            bool switched = most > toSwitch;
            float step = switched ? toSwitch : most;

            if (_averageSpeed > _speed)
            {
                _speed = MathF.Min(_speed + (Acceleration * step), _averageSpeed);
            }
            else if (_averageSpeed < _speed)
            {
                _speed = MathF.Max(_speed - (Deceleration * step), _averageSpeed);
            }

            if (!switched)
            {
                _simulatedTime = curtime;
                break;
            }

            _simulatedTime = _switchTime;
            Switch();
        }

        (float sine, float cosine) = MathF.SinCos(float.DegreesToRadians(_direction + _angleVariation));

        Current = new Vector3(cosine, sine, 0f) * (_speed * _speedVariation);
        _nextThink = curtime + 0.01f;
    }

    /// <summary>`ComputeWindVariation`.</summary>
    private void Vary(float curtime)
    {
        while (curtime >= _variationTime)
        {
            float before = _variationTime;

            _angleVariation = _variations.RandomFloat(-10f, 10f);
            _speedVariation = 1f + _variations.RandomFloat(-0.2f, 0.2f);
            _variationTime += VariationInterval;

            // Above Valve: a start time so large, or so far below, that a tenth of a second is lost in it would never end.
            if (!(_variationTime > before))
            {
                break;
            }
        }
    }

    /// <summary>"Switch gusting state.."</summary>
    private void Switch()
    {
        if (_gusting)
        {
            _averageSpeed = _stream.RandomInt(_wind.Min, _wind.Max);
            _gusting = false;
            _switchTime += _gustDelay.Min + _stream.RandomFloat(0f, _gustDelay.Max);
            return;
        }

        _averageSpeed = _stream.RandomInt(_gust.Min, _gust.Max);
        _direction = (int)AngleMod(_direction + _stream.RandomInt(-_gustDirectionChange, _gustDirectionChange));
        _gusting = true;
        _switchTime += _gustDuration;
    }

    /// <summary>`anglemod` (`mathlib_base.cpp`): 0 up to 360, in 65,536ths of a turn.</summary>
    private static float AngleMod(float angle) => 360f / 65536f * ((int)(angle * (65536f / 360f)) & 65535);
}
