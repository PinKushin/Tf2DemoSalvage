using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene;

/// <summary>One legacy emitter's particles and the rules they move by — `CSimpleEmitter` and its subclasses (B415).</summary>
/// <param name="kind">Which class it is.</param>
public sealed class ImpactEmitter(ImpactEmitterKind kind)
{
    /// <summary>`WIND_ACCEL`'s neighbour: `CDustParticle`'s speed floor, 32 units a second on the PC.</summary>
    private const float DustSpeedFloor = 32f;

    /// <summary>`CDustParticle`'s roll floor on the PC.</summary>
    private const float DustRollFloor = 0.5f;

    /// <summary>`CWaterExplosionParticle`'s speed floor (`fx_explosion.cpp:883`).</summary>
    private const float BubbleSpeedFloor = 8f;

    /// <summary>`CWaterExplosionParticle`'s roll floor (`fx_explosion.cpp:857`).</summary>
    private const float BubbleRollFloor = 0.25f;

    /// <summary>`SetNearClip`: the depths a sprite fades in between, 16 and 64 unless it is told others (`particles_simple.cpp:224-251`).</summary>
    public (float From, float To) NearClip { get; init; } = (16f, 64f);

    /// <summary>`CSplashParticle::SetClipHeight`: the water its drops are gone under; null for none.</summary>
    public float? ClipHeight { get; init; }

    /// <summary>Which class it is.</summary>
    public ImpactEmitterKind Kind { get; } = kind;

    /// <summary>The particles.</summary>
    public IList<ImpactParticle> Particles { get; } = new List<ImpactParticle>();

    /// <summary>`m_ParticleCollision`, for flecks and trails; a merged fleck emitter takes the newest burst's (<see cref="FleckMerge"/>).</summary>
    public ImpactParticleCollision Collision { get; internal set; } = new();

    /// <summary>A fleck emitter's bounding box's low corner — the binding's box, grown by every burst merged into it.</summary>
    public Vector3 Mins { get; set; }

    /// <summary>Its high corner.</summary>
    public Vector3 Maxs { get; set; }

    /// <summary>
    /// `SetSortOrigin`: the binding's render origin, which its sort key and render box are taken about (B734); a merged fleck
    /// emitter moves it to its new box's centre (`fx_fleck.cpp:105-126`).
    /// </summary>
    public Vector3 SortOrigin { get; set; }

    /// <summary>
    /// Whether `SetBBox` fixed the binding's box at <see cref="Mins"/> and <see cref="Maxs"/>, turning its auto-update off
    /// (`particlemgr.cpp:538-545`); otherwise the box is grown from the particles' positions (`:638-651`, B734).
    /// </summary>
    public bool FixedBox { get; set; }

    /// <summary>
    /// Whether the particles went to the simple singleton through `AddSimpleParticle` rather than an emitter of their own:
    /// `FX_DebrisFlecks`' dust and capper (`c_impact_effects.cpp:395-463`), which `DrawParticleSingletons` draws at the start
    /// of each view's translucent pass, outside the leaf walk (`viewrender.cpp:4570`, `particles_ez.cpp:138-159`; B734).
    /// </summary>
    public bool Singleton { get; set; }

    /// <summary>
    /// The binding's world render box (B734): the fixed box, else the particles' positions, else the sort origin alone
    /// (`BBoxCalcEnd`, `particlemgr.cpp:264-293`). The cull radius is zero for every emitter here (`:150`).
    /// </summary>
    /// <returns>The box.</returns>
    /// <remarks>
    /// ***Interpolated cadence:*** the engine regrows an auto-updating box only on a frame its client `random` picks, every 8
    /// to 16 frames (`BBOX_UPDATE_EVERY_N`, `particlemgr.cpp:657-715`), so between those frames its box lags the particles.
    /// That stream cannot be reproduced here; the box is the particles' every frame.
    /// </remarks>
    public (Vector3 Min, Vector3 Max) RenderBox()
    {
        if (FixedBox)
        {
            return (Mins, Maxs);
        }

        if (Particles.Count == 0)
        {
            return (SortOrigin, SortOrigin);
        }

        Vector3 min = Particles[0].Position;
        Vector3 max = min;

        for (int p = 1; p < Particles.Count; p++)
        {
            min = Vector3.Min(min, Particles[p].Position);
            max = Vector3.Max(max, Particles[p].Position);
        }

        return (min, max);
    }

    /// <summary>`bitsPARTICLE_TRAIL_COLLIDE`: a trail keeps its planes only with it.</summary>
    public bool Collides { get; set; }

    /// <summary>`bitsPARTICLE_TRAIL_VELOCITY_DAMPEN` with `m_flVelocityDampen`, or null.</summary>
    public float? VelocityDampen { get; set; }

    /// <summary>`CSimpleGlowEmitter`'s `m_flDeathTime` as an age: every particle goes when the emitter is this old.</summary>
    public float? Death { get; set; }

    /// <summary>How long the emitter has run.</summary>
    public float Age { get; private set; }

    /// <summary>Steps every particle — the kind's `SimulateParticles`.</summary>
    /// <param name="seconds">`timeDelta`.</param>
    /// <param name="trace">The world trace, for flecks and trails.</param>
    /// <param name="random">`random->RandomFloat`, for a bounce's damping.</param>
    public void Step(float seconds, Func<Vector3, Vector3, BspTrace> trace, Func<float, float, float> random)
    {
        Age += seconds;

        if (Death is { } death && Age > death)
        {
            Particles.Clear();
            return;
        }

        if (Kind == ImpactEmitterKind.Trail && !Collides)
        {
            Collision.ClearPlanes();
        }

        for (int each = Particles.Count - 1; each >= 0; each--)
        {
            ImpactParticle particle = Particles[each];

            bool alive = Kind switch
            {
                ImpactEmitterKind.Fleck => StepFleck(ref particle, seconds, trace, random),
                ImpactEmitterKind.Trail => StepTrail(ref particle, seconds, trace, random),
                _ => StepSimple(ref particle, seconds),
            };

            if (alive)
            {
                Particles[each] = particle;
            }
            else
            {
                Particles.RemoveAt(each);
            }
        }
    }

    /// <summary>`CSimpleEmitter::SimulateParticles`, with the overrides of the kinds that have them.</summary>
    private bool StepSimple(ref ImpactParticle particle, float seconds)
    {
        if (Kind == ImpactEmitterKind.Splash)
        {
            // `decay = exp( log( 0.0001 ) * dtime / 3 )`, then 800 of gravity.
            particle.Velocity = (particle.Velocity * Decay(seconds, 3f)) - new Vector3(0f, 0f, 800f * seconds);
        }
        else if (Kind != ImpactEmitterKind.Simple)
        {
            // `decay = exp( log( 0.0001 ) * dtime / 0.5 )`, and a speed below the floor is raised to it along the old heading.
            float floor = Kind == ImpactEmitterKind.Bubble ? BubbleSpeedFloor : DustSpeedFloor;
            Vector3 before = particle.Velocity;
            Vector3 after = before * Decay(seconds, 0.5f);

            particle.Velocity = after.LengthSquared() < floor * floor ? Normalized(before) * floor : after;
        }

        particle.Position += particle.Velocity * seconds;

        // Below its clip height by its size as it was (`fx_water.cpp:583-592`).
        if (ClipHeight is { } height &&
            particle.Position.Z + particle.StartSize + ((particle.EndSize - particle.StartSize) * (particle.Lifetime / particle.DieTime)) < height)
        {
            return false;
        }

        particle.Lifetime += seconds;
        particle.Roll += particle.RollDelta * seconds;

        if (Kind != ImpactEmitterKind.Simple)
        {
            float floor = Kind == ImpactEmitterKind.Bubble ? BubbleRollFloor : DustRollFloor;
            float delta = particle.RollDelta + (particle.RollDelta * (seconds * (Kind == ImpactEmitterKind.Splash ? -4f : -8f)));

            if (MathF.Abs(delta) < floor)
            {
                delta = delta > 0f ? floor : -floor;
            }

            particle.RollDelta = delta;
        }

        return particle.Lifetime < particle.DieTime;
    }

    private static float Decay(float seconds, float expected) => MathF.Exp(MathF.Log(0.0001f) * seconds / expected);

    /// <summary>`CFleckParticles::SimulateParticles`.</summary>
    private bool StepFleck(
        ref ImpactParticle particle, float seconds, Func<Vector3, Vector3, BspTrace> trace, Func<float, float, float> random)
    {
        particle.Lifetime += seconds;

        if (particle.Lifetime >= particle.DieTime)
        {
            return false;
        }

        particle.Roll += particle.RollDelta * seconds;

        Vector3 position = particle.Position;
        Vector3 velocity = particle.Velocity;
        float rollDelta = particle.RollDelta;

        if (Collision.Move(ref position, ref velocity, ref rollDelta, seconds, trace, random))
        {
            velocity = Vector3.Zero;
            rollDelta = 0f;
        }

        particle.Position = position;
        particle.Velocity = velocity;
        particle.RollDelta = rollDelta;

        return true;
    }

    /// <summary>`CTrailParticles::SimulateParticles`: no roll, so the collision is handed none.</summary>
    private bool StepTrail(
        ref ImpactParticle particle, float seconds, Func<Vector3, Vector3, BspTrace> trace, Func<float, float, float> random)
    {
        Vector3 position = particle.Position;
        Vector3 velocity = particle.Velocity;
        float noRoll = 0f;

        Collision.Move(ref position, ref velocity, ref noRoll, seconds, trace, random);

        if (VelocityDampen is { } dampen)
        {
            velocity *= MathF.Max(0f, 1f - (seconds * dampen));
        }

        particle.Position = position;
        particle.Velocity = velocity;
        particle.Lifetime += seconds;

        return particle.Lifetime < particle.DieTime;
    }

    private static Vector3 Normalized(Vector3 value) =>
        value == Vector3.Zero ? Vector3.Zero : Vector3.Normalize(value);
}

/// <summary>`CFXQuad`: a flat quad on a surface, scaling and fading over its life.</summary>
/// <param name="Material">`m_pMaterial`.</param>
/// <param name="Origin">`m_vecOrigin`.</param>
/// <param name="Normal">`m_vecNormal`.</param>
/// <param name="Scale">`m_flStartScale`, `m_flEndScale`.</param>
/// <param name="Alpha">`m_flStartAlpha`, `m_flEndAlpha`.</param>
/// <param name="DieTime">`m_flDieTime`.</param>
/// <param name="Yaw">`m_flYaw`, in degrees.</param>
public sealed record ImpactQuad(
    string Material, Vector3 Origin, Vector3 Normal, (float Start, float End) Scale, (float Start, float End) Alpha,
    float DieTime, float Yaw)
{
    /// <summary>`m_flLifeTime`.</summary>
    public float Lifetime { get; set; }

    /// <summary>`m_flDeltaYaw`, in degrees a second.</summary>
    public float YawDelta { get; init; }

    /// <summary>`m_Color`.</summary>
    public Vector3 Color { get; init; } = Vector3.One;

    /// <summary>`m_flScaleBias` under `FXQUAD_BIAS_SCALE`; null without it.</summary>
    public float? ScaleBias { get; init; }

    /// <summary>`m_flAlphaBias` under `FXQUAD_BIAS_ALPHA`; null without it.</summary>
    public float? AlphaBias { get; init; }
}

/// <summary>`CFXLine` (`fx_line.cpp`): a strip between two moving ends that turns to the viewer, widening and fading over its life (B1074).</summary>
/// <param name="Material">`m_pMaterial`.</param>
/// <param name="Start">`m_vecStart`, which never moves here: every line made has no `m_vecStartVelocity`.</param>
/// <param name="End">`m_vecEnd` as it was made.</param>
/// <param name="EndVelocity">`m_vecEndVelocity`.</param>
/// <param name="Scale">`m_flStartScale`, `m_flEndScale`: how far it reaches to either side.</param>
/// <param name="StartAlpha">`m_flStartAlpha`; it fades to nothing.</param>
/// <param name="DieTime">`m_flDieTime`.</param>
public sealed record ImpactLine(
    string Material, Vector3 Start, Vector3 End, Vector3 EndVelocity, (float Start, float End) Scale, float StartAlpha, float DieTime)
{
    /// <summary>`m_flLifeTime`.</summary>
    public float Lifetime { get; set; }
}

/// <summary>Everything one bullet impact put into the world as particles: its emitters and its quads (B415).</summary>
public sealed class ImpactEffect
{
    /// <summary>The lines, client-side effects as the quads are.</summary>
    public IList<ImpactLine> Lines { get; } = new List<ImpactLine>();

    /// <summary>The emitters.</summary>
    public IList<ImpactEmitter> Emitters { get; } = new List<ImpactEmitter>();

    /// <summary>The quads.</summary>
    public IList<ImpactQuad> Quads { get; } = new List<ImpactQuad>();

    /// <summary>Whether nothing is left to draw.</summary>
    public bool Finished
    {
        get
        {
            foreach (ImpactEmitter emitter in Emitters)
            {
                if (emitter.Particles.Count > 0)
                {
                    return false;
                }
            }

            foreach (ImpactQuad quad in Quads)
            {
                if (quad.Lifetime < quad.DieTime)
                {
                    return false;
                }
            }

            foreach (ImpactLine line in Lines)
            {
                if (line.Lifetime < line.DieTime)
                {
                    return false;
                }
            }

            return true;
        }
    }

    /// <summary>Steps every emitter by one interval and every quad by what the views' <c>DrawEffects</c> added (B736).</summary>
    /// <param name="seconds">The interval, which the particle manager simulates once.</param>
    /// <param name="quadSeconds">
    /// The quads' step: a <c>CFXQuad</c> is a client-side effect, which runs <c>Update( frametime )</c> in its own
    /// <c>Draw</c> (`fx_quad.cpp:42-47`, `:185-188`) — once for each view that runs <c>DrawEffects</c>.
    /// </param>
    /// <param name="trace">The world trace.</param>
    /// <param name="random">The effect's draws.</param>
    public void Step(float seconds, float quadSeconds, Func<Vector3, Vector3, BspTrace> trace, Func<float, float, float> random)
    {
        foreach (ImpactEmitter emitter in Emitters)
        {
            emitter.Step(seconds, trace, random);
        }

        AgeQuads(quadSeconds);
    }

    /// <summary>Ages every quad and line: what its <c>Draw</c>'s own <c>Update( frametime )</c> does (`fx_quad.cpp:185-188`, `fx_line.cpp`).</summary>
    /// <param name="seconds">The time the views' <c>DrawEffects</c> added.</param>
    public void AgeQuads(float seconds)
    {
        foreach (ImpactQuad quad in Quads)
        {
            quad.Lifetime += seconds;
        }

        foreach (ImpactLine line in Lines)
        {
            line.Lifetime += seconds;
        }
    }
}
