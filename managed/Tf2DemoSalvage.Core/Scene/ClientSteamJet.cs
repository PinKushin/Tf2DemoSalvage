using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One puff, `SteamJetParticle` (`c_steamjet.cpp:37-48`). Its sort depth is the drawing view's.</summary>
/// <param name="Position">`m_Pos`.</param>
/// <param name="Velocity">`m_Velocity`.</param>
/// <param name="Lifetime">`m_Lifetime`, seconds.</param>
/// <param name="DieTime">`m_DieTime`, the jet's as it left.</param>
/// <param name="StartSize">`m_uchStartSize`: a byte, so a jet of 700 makes puffs of 188.</param>
/// <param name="EndSize">`m_uchEndSize`.</param>
/// <param name="Roll">`m_flRoll`, 0 to 360 and drawn as radians.</param>
/// <param name="RollDelta">`m_flRollDelta`, a second.</param>
public readonly record struct SteamPuff(
    Vector3 Position, Vector3 Velocity, float Lifetime, float DieTime, byte StartSize, byte EndSize, float Roll, float RollDelta);

/// <summary>What `UpdateLightingRamp` last sampled the map's light with (`c_steamjet.cpp:457-528`): five places from one end to the other.</summary>
/// <param name="From">The jet.</param>
/// <param name="To">Where its puffs end.</param>
/// <param name="Color">`m_clrRender`, 0 to 1.</param>
/// <param name="Emissive">`SF_EMISSIVE`: the color is added to the light, not multiplied.</param>
public readonly record struct SteamRamp(Vector3 From, Vector3 To, Vector3 Color, bool Emissive);

/// <summary>`C_SteamJet` (`c_steamjet.cpp`): a map's `env_steam`, a jet of steam or of hot air (B990).</summary>
/// <remarks>
/// <code>
/// OnDataChanged:      created: Start: the material by m_nType, m_ParticleSpawn.Init( m_Rate ), the light;   always: life = m_JetLength / m_Speed
/// Update:             m_bEmit and an event due: a puff each, m_Speed along the jet, ±m_SpreadSpeed right and up;   then the light, if the jet moved
/// SimulateParticles:  lifetime += dt, gone past its life;  else rolled and moved
/// </code>
/// **Interpolated: it goes on out of view.** The engine makes and moves none while it was not drawn the frame before (`:276`, `:426`), and goes on
/// from there. What a view drew is not the demo's, as with <see cref="ClientSmokeStackEntity"/>.
/// </remarks>
/// <param name="index">The entity's index, which seeds its rolls.</param>
public sealed class ClientSteamJet(int index)
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CSteamJet";

    /// <summary>`env_steam`, as a map names it.</summary>
    public const string MapClassName = "env_steam";

    /// <summary>`env_steamjet`, its older name (`steamjet.cpp:31`).</summary>
    public const string OldMapClassName = "env_steamjet";

    /// <summary>`g_Mat_DustPuff[0]`, what steam draws with.</summary>
    public const string Steam = "particle/particle_smokegrenade";

    /// <summary>What a heat wave draws with (`c_steamjet.cpp:201`).</summary>
    public const string Heat = "sprites/heatwave";

    /// <summary>`STEAM_HEATWAVE` (`steamjet.h`).</summary>
    public const int HeatWaveType = 1;

    internal const string Table = "DT_SteamJet";

    /// <summary>`SF_EMISSIVE`.</summary>
    private const int EmissiveFlag = 1;

    /// <summary>How far a jet moves, or turns on an axis, before its light is sampled again.</summary>
    private const float RampTolerance = 0.1f;

    private readonly List<SteamPuff> _puffs = [];
    private UniformRandomStream? _random;
    private TimedEvent _spawner;
    private bool _firstFrame = true;
    private float _spreadSpeed;
    private float _speed;
    private float _rate;
    private float _jetLength;
    private bool _facesLeft;
    private int _flags;
    private float _rollSpeed;
    private float _lifetime;
    private (Vector3 At, Vector3 Angles)? _rampFrom;

    /// <summary>The puffs there now, oldest first.</summary>
    public IReadOnlyList<SteamPuff> Puffs => _puffs;

    /// <summary>`m_bEmit`.</summary>
    public bool Emits { get; private set; }

    /// <summary>`m_StartSize` and `m_EndSize`, which a heat wave draws by and the box grows by.</summary>
    public (float Start, float End) Size { get; private set; }

    /// <summary>`m_nType` is `STEAM_HEATWAVE`.</summary>
    public bool HeatWave { get; private set; }

    /// <summary>`m_clrRender`.</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) Color { get; private set; } = (255, 255, 255, 255);

    /// <summary>`m_MaterialHandle`, by its type as it was made.</summary>
    public string Material { get; private set; } = Steam;

    /// <summary>Where its light was last sampled.</summary>
    public SteamRamp Ramp { get; private set; }

    /// <summary>`GetSortOrigin`: where its topmost parent is (`baseparticleentity.cpp:96-101`).</summary>
    public Vector3 SortOrigin { get; private set; }

    /// <summary>
    /// `GetRenderBounds` (`particlemgr.cpp:202-212`): while it steams, from the jet to a second's way along it (`c_steamjet.cpp:271-274`), and after
    /// that its puffs, either one wider by its larger size.
    /// </summary>
    public (Vector3 Min, Vector3 Max) Box { get; private set; }

    /// <summary>The receive. What never came is as the constructor left it (`c_steamjet.cpp:131-151`).</summary>
    /// <param name="state">The entity as the packet left it.</param>
    internal void Receive(EntityState state)
    {
        (byte red, byte green, byte blue) = state.RenderRgb();

        Color = (red, green, blue, state.RenderAlpha());
        _spreadSpeed = Number(state, "m_SpreadSpeed", 15f);
        _speed = Number(state, "m_Speed", 120f);
        Size = (Number(state, "m_StartSize", 10f), Number(state, "m_EndSize", 25f));
        _rate = Number(state, "m_Rate", 26f);
        _jetLength = Number(state, "m_JetLength", 80f);
        Emits = Integer(state, "m_bEmit", 1) != 0;
        _facesLeft = Integer(state, "m_bFaceLeft", 0) != 0;
        HeatWave = Integer(state, "m_nType", 0) == HeatWaveType;
        _flags = Integer(state, "m_spawnflags", 0);
        _rollSpeed = Number(state, "m_flRollSpeed", 0f);
    }

    /// <summary>`OnDataChanged`, and `Start` on its creation.</summary>
    /// <param name="entity">The entity this is.</param>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(ClientEntity entity, bool created)
    {
        // Above Valve: one of no speed and no length ends its puffs at once, where the engine would keep them for good.
        float lifetime = _jetLength / _speed;

        _lifetime = float.IsNaN(lifetime) ? 0f : lifetime;

        if (created)
        {
            // Not again when the type or the rate changes (`:193-206`).
            Material = HeatWave ? Heat : Steam;
            _spawner = new TimedEvent(_rate);
            UpdateRamp(entity, entity.AbsPlace, AxesOf(entity).Forward);
        }
    }

    /// <summary>`CParticleMgr::UpdateAllEffects`' pass over it: `Update`, then but on its first frame `SimulateParticles`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="entity">The entity this is.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    internal void Update(ClientEntityList list, ClientEntity entity, float frameTime)
    {
        float step = MathF.Min(frameTime, ClientFuncDust.LongestStep);
        Vector3 at = entity.AbsPlace;

        SortOrigin = entity.RootMoveParent.AbsPlace;

        if (Emits)
        {
            Emit(list, entity, at, step);
        }

        if (_firstFrame)
        {
            _firstFrame = false;
        }
        else
        {
            int before = _puffs.Count;

            Simulate(step);
            list.ParticlesMade(_puffs.Count - before);
        }

        Bound(entity, at);
    }

    private void Emit(ClientEntityList list, ClientEntity entity, Vector3 at, float step)
    {
        (Vector3 forward, Vector3 right, Vector3 up) = AxesOf(entity);
        float left = step;
        bool any = false;

        while (_spawner.Next(ref left))
        {
            any = true;

            if (list.ParticleRoom() == 0)
            {
                continue;
            }

            // `FRand` is `rand()` (`particle_util.h:30-33`), the rolls `random`.
            Vector3 aside = list.Rand(-_spreadSpeed, _spreadSpeed) * right;
            Vector3 velocity = aside + (list.Rand(-_spreadSpeed, _spreadSpeed) * up) + (_speed * forward);
            float roll = Rolls().RandomFloat(0f, 360f);

            _puffs.Add(new SteamPuff(
                at, velocity, 0f, _lifetime, unchecked((byte)(int)Size.Start), unchecked((byte)(int)Size.End), roll,
                Rolls().RandomFloat(-_rollSpeed, _rollSpeed)));
            list.ParticlesMade(1);
        }

        if (any)
        {
            UpdateRamp(entity, at, forward);
        }
    }

    private void Simulate(float step)
    {
        int kept = 0;

        for (int each = 0; each < _puffs.Count; each++)
        {
            SteamPuff puff = _puffs[each];
            float lifetime = puff.Lifetime + step;

            if (lifetime > puff.DieTime)
            {
                continue;
            }

            _puffs[kept++] = puff with
            {
                Lifetime = lifetime,
                Roll = puff.Roll + (puff.RollDelta * step),
                Position = puff.Position + (puff.Velocity * step),
            };
        }

        _puffs.RemoveRange(kept, _puffs.Count - kept);
    }

    private void Bound(ClientEntity entity, Vector3 at)
    {
        Vector3 min = at;
        Vector3 max = at;

        if (Emits)
        {
            Vector3 end = at + (AxesOf(entity).Forward * _speed);

            (min, max) = (Vector3.Min(at, end), Vector3.Max(at, end));
        }
        else if (_puffs.Count > 0)
        {
            (min, max) = (_puffs[0].Position, _puffs[0].Position);

            foreach (SteamPuff puff in _puffs)
            {
                min = Vector3.Min(min, puff.Position);
                max = Vector3.Max(max, puff.Position);
            }
        }

        Vector3 radius = new(MathF.Max(Size.Start, Size.End));

        Box = (min - radius, max + radius);
    }

    private void UpdateRamp(ClientEntity entity, Vector3 at, Vector3 forward)
    {
        (float pitch, float yaw, float roll) = entity.AbsAngles;
        Vector3 angles = new(pitch, yaw, roll);

        if (_rampFrom is { } last && Near(last.At, at) && Near(last.Angles, angles))
        {
            return;
        }

        _rampFrom = (at, angles);
        Ramp = new SteamRamp(
            at, at + (forward * (_speed * _lifetime)), new Vector3(Color.Red, Color.Green, Color.Blue) / 255f, (_flags & EmissiveFlag) != 0);

        static bool Near(Vector3 one, Vector3 other)
        {
            Vector3 apart = Vector3.Abs(one - other);

            return apart is { X: <= RampTolerance, Y: <= RampTolerance, Z: <= RampTolerance };
        }
    }

    /// <summary>`AngleVectors( GetAbsAngles(), … )`, the matrix's second column its left; an old `env_steamjet` faces its left (`:263-268`).</summary>
    private (Vector3 Forward, Vector3 Right, Vector3 Up) AxesOf(ClientEntity entity)
    {
        Span<float> frame = stackalloc float[ValveMatrix.Length];
        entity.EntityToWorld(frame);
        Vector3 forward = new(frame[0], frame[4], frame[8]);
        Vector3 right = new(-frame[1], -frame[5], -frame[9]);
        Vector3 up = new(frame[2], frame[6], frame[10]);

        return _facesLeft ? (-right, forward, up) : (forward, right, up);
    }

    /// <summary>`random`, the client's shared stream. *Interpolated*: one of its own here, as nothing records what else drew from the engine's.</summary>
    private UniformRandomStream Rolls()
    {
        if (_random is null)
        {
            _random = new UniformRandomStream();
            _random.SetSeed(index);
        }

        return _random;
    }

    private static float Number(EntityState state, string name, float made) => state.Number($"{Table}.{name}") ?? made;

    private static int Integer(EntityState state, string name, int made) => state.Integer($"{Table}.{name}") ?? made;
}
