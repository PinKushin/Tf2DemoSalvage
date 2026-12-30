using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One puff, `SmokeStackParticle` (`c_smokestack.cpp:35-44`). Its sort depth is the drawing view's.</summary>
/// <param name="Position">`m_Pos`.</param>
/// <param name="Velocity">`m_Velocity`.</param>
/// <param name="Wind">`m_vAccel`, the stack's wind as it left.</param>
/// <param name="Lifetime">`m_Lifetime`.</param>
/// <param name="Angle">`m_flAngle`, in degrees.</param>
/// <param name="Roll">`m_flRollDelta`, degrees a second.</param>
public readonly record struct SmokePuff(Vector3 Position, Vector3 Velocity, Vector3 Wind, float Lifetime, float Angle, float Roll);

/// <summary>`CParticleLightInfo` (`particlemgr.h:600-606`): an `env_particlelight` as the server handed it to a smoke stack (`smokestack.cpp:127-160`).</summary>
/// <param name="Position">`m_vPos`.</param>
/// <param name="Color">`m_vColor`, 0 to 1.</param>
/// <param name="Intensity">`m_flIntensity`, by the distance squared; 0 for none, which is every stack TF2's own maps place.</param>
public readonly record struct ParticleLight(Vector3 Position, Vector3 Color, float Intensity)
{
    /// <summary>`CParticleSphereRenderer::AddLightColor` (`particlesphererenderer.h:90-108`): what it adds at a place.</summary>
    /// <param name="at">The place.</param>
    /// <returns>The light; none from a light of no intensity.</returns>
    public Vector3 At(Vector3 at)
    {
        if (Intensity is 0f)
        {
            return Vector3.Zero;
        }

        float distance = Vector3.DistanceSquared(at, Position);

        return Color * (distance > 0.0001f ? Intensity / distance : 1000f);
    }
}

/// <summary>`C_SmokeStack` (`c_smokestack.cpp`): a map's `env_smokestack`, a jet of puffs, which its maps use for torches as much as for smoke (B990).</summary>
/// <remarks>
/// <code>
/// OnDataChanged:      created: Start: m_ParticleSpawn.Init( m_Rate ), once;   always: m_InvLifetime = m_Speed / m_JetLength
/// Update:             m_bEmit: a puff for each NextEvent of the step: on a ring of m_flBaseSpread, m_Speed up, ±m_SpreadSpeed right and forward
/// SimulateParticles:  lifetime += dt, gone at a whole life;  else turned about the stack by m_flTwist, moved, blown by its wind, rolled
/// </code>
/// `HL2_EPISODIC` is not defined for TF2 (`client_tf.vpc:26`), so it has one material, no first angle, and the wind's half step.
///
/// **Above Valve: it goes on out of view** (`docs/ABOVE-VALVE.md`). The engine stops one that was not drawn the frame before, from five seconds after it was made (`:288-296`,
/// `:325`, `:449`), and it goes on from there when seen again. What a view drew is not the demo's, and a stack that stood still looks like
/// one that did not.
/// </remarks>
/// <param name="index">The entity's index, which seeds its rolls.</param>
public sealed class ClientSmokeStackEntity(int index)
{
    /// <summary>The server class.</summary>
    public const string ClassName = "CSmokeStack";

    /// <summary>`env_smokestack`, as a map names it.</summary>
    public const string MapClassName = "env_smokestack";

    internal const string Table = "DT_SmokeStack";

    /// <summary>`SetRenderColor( 0, 0, 0, 255 )`, its constructor's.</summary>
    private const int Black = unchecked((int)0xFF000000);

    private readonly List<SmokePuff> _puffs = [];
    private UniformRandomStream? _random;
    private TimedEvent _spawner;
    private bool _firstFrame = true;
    private float _spreadSpeed;
    private float _speed;
    private float _rate;
    private float _jetLength;
    private bool _emits;
    private float _baseSpread;
    private float _twist;
    private float _rollSpeed;
    private Vector3 _wind;
    private Vector3 _place;

    /// <summary>The puffs there now, oldest first.</summary>
    public IReadOnlyList<SmokePuff> Puffs => _puffs;

    /// <summary>`m_StartSize` and `m_EndSize`.</summary>
    public (float Start, float End) Size { get; private set; }

    /// <summary>`m_InvLifetime`: how much of a puff's life a second is.</summary>
    public float InverseLifetime { get; private set; }

    /// <summary>`m_clrRender`, sent as the bytes lie, red lowest (`baseentity.cpp:279`).</summary>
    public (byte Red, byte Green, byte Blue, byte Alpha) Color { get; private set; } = (0, 0, 0, 255);

    /// <summary>`m_AmbientLight`.</summary>
    public ParticleLight AmbientLight { get; private set; }

    /// <summary>`m_DirLight`.</summary>
    public ParticleLight DirectionalLight { get; private set; }

    /// <summary>The material `m_iMaterialModel` named as it was made, without its `.vmt`; null for none.</summary>
    public string? Material { get; private set; }

    /// <summary>`GetSortOrigin`: where its topmost parent is (`baseparticleentity.cpp:96-101`).</summary>
    public Vector3 SortOrigin { get; private set; }

    /// <summary>A material as `Start` names it to the material system (`c_smokestack.cpp:237-245`).</summary>
    /// <param name="named">As the map or the precache has it, with a `.vmt` or without.</param>
    /// <returns>It without.</returns>
    public static string MaterialOf(string named)
    {
        ArgumentNullException.ThrowIfNull(named);

        int extension = named.IndexOf(".vmt", StringComparison.OrdinalIgnoreCase);

        return extension < 0 ? named : named[..extension];
    }

    /// <summary>The receive.</summary>
    /// <param name="state">The entity as the packet left it.</param>
    /// <param name="material">What `m_iMaterialModel` names in the model precache; null for none.</param>
    internal void Receive(EntityState state, string? material)
    {
        uint color = unchecked((uint)(state.Integer("DT_BaseEntity.m_clrRender") ?? Black));

        Color = ((byte)(color & 0xFF), (byte)((color >> 8) & 0xFF), (byte)((color >> 16) & 0xFF), (byte)(color >> 24));
        _spreadSpeed = Number(state, "m_SpreadSpeed");
        _speed = Number(state, "m_Speed");
        Size = (Number(state, "m_StartSize"), Number(state, "m_EndSize"));
        _rate = Number(state, "m_Rate");
        _jetLength = Number(state, "m_JetLength");
        _emits = (state.Integer($"{Table}.m_bEmit") ?? 0) != 0;
        _baseSpread = Number(state, "m_flBaseSpread");
        _twist = Number(state, "m_flTwist");
        _rollSpeed = Number(state, "m_flRollSpeed");
        _wind = Place(state, "m_vWind");
        AmbientLight = new ParticleLight(
            Place(state, "m_AmbientLight.m_vPos"), Place(state, "m_AmbientLight.m_vColor"), Number(state, "m_AmbientLight.m_flIntensity"));
        DirectionalLight = new ParticleLight(
            Place(state, "m_DirLight.m_vPos"), Place(state, "m_DirLight.m_vColor"), Number(state, "m_DirLight.m_flIntensity"));
        Material ??= material is null ? null : MaterialOf(material);
    }

    /// <summary>`OnDataChanged`, and `Start` on its creation.</summary>
    /// <param name="created">`DATA_UPDATE_CREATED`.</param>
    internal void DataChanged(bool created)
    {
        if (created)
        {
            // Not again when the rate changes (`:270`).
            _spawner = new TimedEvent(_rate);
        }

        // Above Valve: a stack of no speed and no length is of no age, where the engine draws from what is not a number.
        float inverse = _speed / _jetLength;

        InverseLifetime = float.IsNaN(inverse) ? 0f : inverse;
    }

    /// <summary>`CParticleMgr::UpdateAllEffects`' pass over it: `Update`, then but on its first frame `SimulateParticles`.</summary>
    /// <param name="list">The client's entities.</param>
    /// <param name="entity">The entity this is.</param>
    /// <param name="frameTime">`gpGlobals->frametime`.</param>
    internal void Update(ClientEntityList list, ClientEntity entity, float frameTime)
    {
        float step = MathF.Min(frameTime, ClientFuncDust.LongestStep);

        _place = entity.AbsPlace;
        SortOrigin = entity.RootMoveParent.AbsPlace;

        if (_emits)
        {
            Emit(list, entity, step);
        }

        if (_firstFrame)
        {
            _firstFrame = false;
            return;
        }

        int before = _puffs.Count;

        Simulate(step, frameTime);
        list.ParticlesMade(_puffs.Count - before);
    }

    private void Emit(ClientEntityList list, ClientEntity entity, float step)
    {
        // `AngleVectors( GetAbsAngles(), … )`; the matrix's second column is its left.
        Span<float> frame = stackalloc float[ValveMatrix.Length];
        entity.EntityToWorld(frame);
        Vector3 forward = new(frame[0], frame[4], frame[8]);
        Vector3 right = new(-frame[1], -frame[5], -frame[9]);
        Vector3 up = new(frame[2], frame[6], frame[10]);
        float left = step;

        while (_spawner.Next(ref left))
        {
            if (list.ParticleRoom() == 0)
            {
                continue;
            }

            // `FRand` is `rand()` (`particle_util.h:30-33`).
            (float sine, float cosine) = MathF.SinCos(list.Rand(0f, 2f * MathF.PI));
            Vector3 at = _place + (right * (cosine * _baseSpread)) + (forward * (sine * _baseSpread));
            Vector3 aside = list.Rand(-_spreadSpeed, _spreadSpeed) * right;
            Vector3 velocity = aside + (list.Rand(-_spreadSpeed, _spreadSpeed) * forward) + (_speed * up);

            _puffs.Add(new SmokePuff(at, velocity, _wind, 0f, 0f, Rolls().RandomFloat(-_rollSpeed, _rollSpeed)));
            list.ParticlesMade(1);
        }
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

    private void Simulate(float step, float frameTime)
    {
        // By the frame's own time, not the step's (`:368`).
        float twist = _twist * (MathF.PI * 2f) / 360f * frameTime;
        (float sine, float cosine) = MathF.SinCos(twist);
        int kept = 0;

        for (int each = 0; each < _puffs.Count; each++)
        {
            SmokePuff puff = _puffs[each];
            float lifetime = puff.Lifetime + step;

            if (lifetime * InverseLifetime >= 1f)
            {
                continue;
            }

            Vector3 at = puff.Position;

            if (twist != 0f)
            {
                float x = at.X - _place.X;
                float y = at.Y - _place.Y;

                at.X = (x * cosine) + (y * sine) + _place.X;
                at.Y = (y * cosine) - (x * sine) + _place.Y;
            }

            _puffs[kept++] = puff with
            {
                Lifetime = lifetime,
                Position = at + (puff.Velocity * step) + (puff.Wind * (0.5f * step * step)),
                Velocity = puff.Velocity + (puff.Wind * step),
                Angle = puff.Angle + (puff.Roll * step),
            };
        }

        _puffs.RemoveRange(kept, _puffs.Count - kept);
    }

    private static float Number(EntityState state, string name) => state.Number($"{Table}.{name}") ?? 0f;

    private static Vector3 Place(EntityState state, string name)
    {
        (float x, float y, float z) = state.Vector($"{Table}.{name}") ?? default;

        return new Vector3(x, y, z);
    }
}
