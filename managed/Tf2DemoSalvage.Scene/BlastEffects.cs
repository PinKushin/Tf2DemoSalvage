using System;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What an `env_explosion` throws up: `C_BaseExplosionEffect` and, in water, `C_WaterExplosionEffect` (`fx_explosion.cpp`; B1074).</summary>
/// <remarks>
/// <code>
/// GetForceDirection: six probes as long as the magnitude, each pushing back by what it struck; nothing struck is up
/// dry:    core    4 + 8 + 32 puffs of smoke, 16 embers, 32 fireballs        unless NOFIREBALL or a scale of 0
///         debris  8 to 16 sparks, 16 to 32 flecks of cement                 unless NOPARTICLES
/// water:  core    a ring on the surface and two columns over it             likewise
///         debris  16 bubbles, more than 128 deep only
///         misc    36 drops and a gout of 16, always
/// </code>
/// `EXPLOSION_FORCE_MIN` and `_MAX` are both 2 (`fx_explosion.h:19-20`), so the force it works out is never used. Its flash is
/// <see cref="BlastFlashes"/>'s and its sounds the client's own. *Not carried*: a light, which its caller has commented out.
/// </remarks>
public static class BlastEffects
{
    private const string FireCloud = "effects/fire_cloud2";
    internal const string Drop = "effects/splash2";
    private const string Bubble = "effects/splash1";
    private const string Column = "effects/splash3";
    internal const string Ring = "effects/splashwake1";
    private static readonly string[] Embers = ["effects/fire_embers1", "effects/fire_embers2"];

    /// <summary>What it draws with beside the impacts' own, for loading with the map.</summary>
    public static readonly string[] Materials = [FireCloud, .. Embers, Drop, Bubble, Column, Ring];

    /// <summary>`EXPLOSION_FORCE_MIN`, `EXPLOSION_FORCE_MAX`.</summary>
    private const float Force = 2f;

    /// <summary>`1.0f - (0.15f*force)`.</summary>
    private const float Spread = 1f - (0.15f * Force);

    /// <summary>`BaseExplosionEffect().Create` or `WaterExplosionEffect().Create`, as the blast fired in water or not.</summary>
    /// <param name="blast">The blast.</param>
    /// <param name="trace">What the chunks bounce off: the world's brushes only (`particle_collision.cpp:92`).</param>
    /// <param name="light">`GetLightForPoint( at, true )`.</param>
    /// <param name="random">`random->RandomFloat`.</param>
    /// <returns>The effect.</returns>
    /// <exception cref="ArgumentNullException">A delegate is null.</exception>
    public static ImpactEffect Create(
        SceneBlast blast, Func<Vector3, Vector3, BspTrace> trace, Func<Vector3, Vector3> light, Func<float, float, float> random)
    {
        ArgumentNullException.ThrowIfNull(trace);
        ArgumentNullException.ThrowIfNull(light);
        ArgumentNullException.ThrowIfNull(random);

        ImpactEffect effect = new();
        EffectDraw draw = new(random);
        Vector3 origin = new(blast.Position.X, blast.Position.Y, blast.Position.Z);
        Vector3 away = blast.Away is { } way ? new Vector3(way.X, way.Y, way.Z) : Vector3.UnitZ;
        bool core = blast.Scale != 0f && (blast.Flags & BlastLimits.NoFireball) == 0;
        bool debris = (blast.Flags & BlastLimits.NoParticles) == 0;

        if (blast.Water is { } water)
        {
            Vector3 surface = new(water.Surface.X, water.Surface.Y, water.Surface.Z);
            (Vector3 color, float luminosity) = SplashLighting(light(origin + new Vector3(0f, 0f, 32f)));

            if (core)
            {
                Columns(effect, surface, SplashLighting(light(surface + new Vector3(0f, 0f, 8f))), draw);
            }

            // "Must be in deep enough water".
            if (debris && water.Depth > 128f)
            {
                effect.Emitters.Add(Bubbles(origin, away, color, draw));
            }

            effect.Emitters.Add(Drops(surface, color, luminosity, draw));
            effect.Emitters.Add(Gout(surface, Vector3.UnitZ, (color, luminosity), WaterScale, 16, 32f * WaterScale, draw));

            return effect;
        }

        if (core)
        {
            effect.Emitters.Add(Core(origin, away, light(origin + (away * 32f)), (blast.Flags & BlastLimits.NoFireballSmoke) == 0, draw));
        }

        if (debris)
        {
            effect.Emitters.Add(Sparks(origin, away, draw));
            effect.Emitters.Add(Flecks(origin, away, trace, draw));
        }

        return effect;
    }

    /// <summary>`GetForceDirection` and `Probe` (`fx_explosion.cpp:741-815`).</summary>
    internal static Vector3 ForceDirection(Vector3 origin, float magnitude, Func<Vector3, Vector3, BspTrace> trace)
    {
        ArgumentNullException.ThrowIfNull(trace);

        Vector3 sum = Vector3.Zero;

        foreach (Vector3 way in (ReadOnlySpan<Vector3>)[Vector3.UnitX, -Vector3.UnitX, Vector3.UnitY, -Vector3.UnitY, Vector3.UnitZ, -Vector3.UnitZ])
        {
            sum -= way * (1f - trace(origin, origin + (way * magnitude)).Fraction);
        }

        // "If we've hit nothing, then point up".
        return sum == Vector3.Zero ? Vector3.UnitZ : Vector3.Normalize(sum);
    }

    /// <summary>`ScaleForceByDeviation`: how far a way agrees with the main one, by the spread; 1 where either is none.</summary>
    private static float Deviation(Vector3 way, Vector3 away, float spread) =>
        way == Vector3.Zero || away == Vector3.Zero ? 1f : spread * MathF.Abs(Vector3.Dot(away, way));

    /// <summary>`CreateCore` (`fx_explosion.cpp:203-556`): smoke, embers and fire in one emitter.</summary>
    private static ImpactEmitter Core(Vector3 origin, Vector3 away, Vector3 light, bool smokes, EffectDraw draw)
    {
        ImpactEmitter core = new(ImpactEmitterKind.Fire)
        {
            SortOrigin = origin,
            NearClip = (64f, 128f),
            FixedBox = true,
            Mins = origin - new Vector3(128f),
            Maxs = origin + new Vector3(128f),
        };

        if (smokes)
        {
            Smoke(core, origin, away, light, draw);
        }

        for (int i = 0; i < 16; i++)
        {
            Vector3 at = origin + draw.Spread(32f);
            string material = Embers[draw.Int(0, 1)];
            float die = draw.Float(2f, 3f);
            Vector3 way = SunGlow.Normalize(draw.Spread(Spread * 2f) + away);
            float force = draw.Float(1f, 400f);
            float deviation = Deviation(way, away, Spread);
            byte color = (byte)draw.Int(192, 255);

            // `clamp( m_uchStartSize, 4, 32 )` of a byte already cut.
            byte size = Math.Clamp((byte)(draw.Int(8, 16) * deviation), (byte)4, (byte)32);

            core.Particles.Add(Puff(material, at, way * (force * (16f * (deviation * deviation * 0.5f))), die, (color, color, color), size, size, 255, draw, 8f));
        }

        for (int i = 0; i < 32; i++)
        {
            Vector3 at = origin + draw.Spread(48f);
            float die = draw.Float(0.2f, 0.4f);
            Vector3 way = SunGlow.Normalize(draw.Spread(Spread * 0.75f) + away);
            float force = draw.Float(400f, 800f);
            float deviation = Deviation(way, away, Spread);
            byte color = (byte)draw.Int(128, 255);
            byte size = Math.Clamp((byte)(draw.Int(32, 85) * deviation), (byte)32, (byte)85);

            core.Particles.Add(
                Puff(FireCloud, at, way * (force * (16f * (deviation * deviation * 0.5f))), die, (color, color, color), size, (byte)(size * 1.5f), 255, draw, 16f));
        }

        return core;
    }

    /// <summary>The smoke of `CreateCore` (`:252-421`): a filler, an inner core and a ring along the ground.</summary>
    /// <remarks>
    /// Its color is the light there by a number up to that light's own brightness, so where it is dim the smoke is all but black. The tint it
    /// works out as well is never used.
    /// </remarks>
    private static void Smoke(ImpactEmitter core, Vector3 origin, Vector3 away, Vector3 light, EffectDraw draw)
    {
        string smoke = ImpactEffects.DustPuff[1];
        float luminosity = Luminosity(light) * 255f;

        (byte R, byte G, byte B) Lit()
        {
            // `RandomInt( luminosity*0.5f, luminosity )`: both cut to whole numbers.
            int by = draw.Int((int)(luminosity * 0.5f), (int)luminosity);

            return ((byte)(light.X * by), (byte)(light.Y * by), (byte)(light.Z * by));
        }

        Vector3 Thrown(float most)
        {
            Vector3 way = SunGlow.Normalize(draw.Spread(Spread) + (away * draw.Float(1f, 6f)));

            return way * (draw.Float(1f, most) * Force * Deviation(way, away, Spread));
        }

        for (int i = 0; i < 4; i++)
        {
            float die = draw.Float(2f, 3f);

            core.Particles.Add(Puff(smoke, origin, Thrown(750f), die, Lit(), 72, 144, 255, draw, 2f));
        }

        for (int i = 0; i < 8; i++)
        {
            Vector3 at = origin + draw.Spread(16f);
            float die = draw.Float(0.5f, 1f);
            Vector3 velocity = Thrown(2000f);
            (byte, byte, byte) color = Lit();
            byte size = (byte)draw.Int(32, 64);

            core.Particles.Add(Puff(smoke, at, velocity, die, color, size, (byte)(size * 2), (byte)draw.Float(128f, 255f), draw, 8f));
        }

        const int ring = 32;

        for (int i = 1; i <= ring; i++)
        {
            (float sin, float cos) = MathF.SinCos(MathF.Tau / ring * i);
            Vector3 way = new(cos, sin, 0f);
            Vector3 at = origin + draw.Spread(4f) + (way * draw.Float(8f, 16f));
            float die = draw.Float(0.5f, 1.5f);

            // `ScaleForceByDeviation( v, v, spread )`: of a way with itself, the spread.
            Vector3 velocity = way * (draw.Float(500f, 2000f) * Force * Spread);
            (byte, byte, byte) color = Lit();
            byte size = (byte)draw.Int(16, 32);

            core.Particles.Add(Puff(smoke, at, velocity, die, color, size, (byte)(size * 4), (byte)draw.Float(16f, 32f), draw, 8f));
        }
    }

    /// <summary>`CreateDebris`' sparks (`:570-626`).</summary>
    private static ImpactEmitter Sparks(Vector3 origin, Vector3 away, EffectDraw draw)
    {
        ImpactEmitter sparks = new(ImpactEmitterKind.Trail)
        {
            VelocityDampen = 8f,
            SortOrigin = origin,
            FixedBox = true,
            Mins = origin - new Vector3(128f),
            Maxs = origin + new Vector3(128f),
        };

        sparks.Collision.Gravity = 200f;

        int count = draw.Int(8, 16);

        for (int i = 0; i < count; i++)
        {
            float die = draw.Float(0.1f, 0.15f);
            Vector3 way = SunGlow.Normalize(draw.Spread(1f) + away);
            float width = draw.Float(2f, 16f);
            float length = draw.Float(0.05f, 0.1f);

            sparks.Particles.Add(new ImpactParticle(FireCloud, origin, way * draw.Float(1500f, 2500f), die)
            {
                Width = width,
                Length = length,
                Colour = (255, 255, 255),
            });
        }

        return sparks;
    }

    /// <summary>`CreateDebris`' chunks (`:628-697`). They join no other burst: their box is 256 across, past the 120 to which two are joined (<see cref="FleckMerge"/>).</summary>
    private static ImpactEmitter Flecks(Vector3 origin, Vector3 away, Func<Vector3, Vector3, BspTrace> trace, EffectDraw draw)
    {
        ImpactEmitter flecks = new(ImpactEmitterKind.Fleck)
        {
            SortOrigin = origin,
            FixedBox = true,
            Mins = origin - new Vector3(128f),
            Maxs = origin + new Vector3(128f),
        };

        flecks.Collision.Setup(origin, away, 512f, 1024f, 800f, 0.5f, trace);

        int count = draw.Int(16, 32);

        for (int i = 0; i < count; i++)
        {
            Vector3 at = origin + (away * 16f) + draw.Spread(8f);
            string material = ImpactEffects.FleckCement[draw.Int(0, 1)];
            Vector3 way = away + draw.Spread(1f);
            byte size = (byte)draw.Int(1, 3);

            way = SunGlow.Normalize(way);

            float force = draw.Float(64f, 256f) * (4 - size);
            float deviation = Deviation(way, away, 0.8f);
            ImpactParticle fleck = new(material, at, way * (force * (16f * (deviation * deviation * 0.5f))), 3f)
            {
                Size = size,
                Roll = draw.Float(0f, 360f),
                RollDelta = draw.Float(0f, 360f),
            };
            byte color = (byte)(MathF.Min(1f, 0.25f * draw.Float(0.5f, 1.5f)) * 255f);

            fleck.Colour = (color, color, color);
            flecks.Particles.Add(fleck);
        }

        return flecks;
    }

    /// <summary>`C_WaterExplosionEffect::CreateCore` (`:973-1080`): a ring that spreads on the surface, and two columns that shoot up from it.</summary>
    private static void Columns(ImpactEffect effect, Vector3 surface, (Vector3 Color, float Luminosity) light, EffectDraw draw)
    {
        float life = draw.Float(0.8f, 1f);

        effect.Quads.Add(new ImpactQuad(
            Ring, surface + new Vector3(0f, 0f, 2f), Vector3.UnitZ, (64f, 64f * 4f), (light.Luminosity, 0f), 2f, draw.Int(0, 360))
        {
            YawDelta = draw.Float(-4f, 4f),
            Color = light.Color,
            ScaleBias = 0.85f,
            AlphaBias = 0.25f,
        });

        const float radius = 50f;

        // Each column draws for a flip that `CFXLine` never looks at.
        Vector3 end = surface + new Vector3(0f, 0f, draw.Float(radius, radius * 1.5f));
        _ = draw.Int(0, 1);
        effect.Lines.Add(new ImpactLine(
            Column, surface, end, new Vector3(0f, 0f, draw.Float(650f, 750f)), (radius * 0.5f, radius * 2f), light.Luminosity, life * 0.5f));

        end = surface + new Vector3(0f, 0f, draw.Float(32f, 64f));
        _ = draw.Int(0, 1);
        effect.Lines.Add(new ImpactLine(
            Column, surface, end, new Vector3(0f, 0f, draw.Float(64f, 128f)), (radius, radius * 2f), light.Luminosity, life * 0.5f));
    }

    /// <summary>`C_WaterExplosionEffect::CreateDebris` (`:1085-1181`).</summary>
    private static ImpactEmitter Bubbles(Vector3 origin, Vector3 away, Vector3 color, EffectDraw draw)
    {
        ImpactEmitter bubbles = new(ImpactEmitterKind.Bubble) { SortOrigin = origin, NearClip = (64f, 128f) };

        for (int i = 0; i < 16; i++)
        {
            Vector3 at = origin + draw.Spread(32f);
            string material = draw.Int(0, 1) == 0 ? Bubble : Drop;
            float die = draw.Float(2f, 3f);
            Vector3 way = SunGlow.Normalize(draw.Spread(Spread) + (away * draw.Float(1f, 6f)));
            byte size = (byte)draw.Int(32, 64);

            // Its start alpha is a luminosity of 0 to 1 cut to a byte, which this kind never reads.
            bubbles.Particles.Add(Puff(
                material, at, way * (1500f * Force * Deviation(way, away, Spread)), die, Bytes(color), size, (byte)(size * 2), 0, draw, 8f));
        }

        return bubbles;
    }

    /// <summary>`CreateMisc`'s 32 drops and 4 longer ones (`:1186-1272`).</summary>
    private static ImpactEmitter Drops(Vector3 surface, Vector3 color, float luminosity, EffectDraw draw)
    {
        ImpactEmitter drops = new(ImpactEmitterKind.Trail) { VelocityDampen = 2f, SortOrigin = surface };

        drops.Collision.Gravity = 800f;

        for (int i = 0; i < 36; i++)
        {
            bool few = i >= 32;
            Vector3 at = surface + new Vector3(draw.Float(-16f, 16f) * WaterScale, draw.Float(-16f, 16f) * WaterScale, 0f);
            float die = draw.Float(0.5f, 1f);
            Vector3 way = Vector3.UnitZ + draw.Spread(few ? 0.2f : 1f);
            float speed = few ? WaterScale * 3f : WaterScale * 2f;
            Vector3 velocity = way * draw.Float(50f * speed, 100f * speed);

            velocity.Z += draw.Float(32f, 128f) * WaterScale;

            float width = Math.Clamp(draw.Float(few ? 2f : 1f, 3f) * WaterScale, 0.1f, 4f);
            float length = draw.Float(0.025f, 0.1f);

            drops.Particles.Add(new ImpactParticle(Drop, at, velocity, die)
            {
                Width = width,
                Length = length,
                Colour = Bytes(color * draw.Float(1.5f, 2f)),
                TrailAlpha = (byte)(luminosity * 255f),
            });
        }

        return drops;
    }

    /// <summary>
    /// The "main gout" of `CreateMisc` (`:1274-1307`) and `FX_GunshotSplash` (`fx_water.cpp:191-232`): thrown up slower one after another, the ninth
    /// not at all and the rest down, each gone once it has sunk its own size.
    /// </summary>
    /// <param name="surface">Where on the water.</param>
    /// <param name="up">Its normal.</param>
    /// <param name="light"><see cref="SplashLighting"/> there.</param>
    /// <param name="scale">`flScale`.</param>
    /// <param name="count">How many: a blast's is 16, a splash's 8.</param>
    /// <param name="half">Half its fixed box.</param>
    /// <param name="draw">The effect's draws.</param>
    /// <returns>It.</returns>
    internal static ImpactEmitter Gout(
        Vector3 surface, Vector3 up, (Vector3 Color, float Luminosity) light, float scale, int count, float half, EffectDraw draw)
    {
        (Vector3 color, float luminosity) = light;
        ImpactEmitter gout = new(ImpactEmitterKind.Splash)
        {
            SortOrigin = surface,
            ClipHeight = surface.Z,
            FixedBox = true,
            Mins = surface - new Vector3(half),
            Maxs = surface + new Vector3(half),
        };

        for (int i = 0; i < count; i++)
        {
            Vector3 way = SunGlow.Normalize(draw.Spread(0.2f) + (up * draw.Float(4f, 6f)));
            (byte, byte, byte) lit = Bytes(color * draw.Float(0.75f, 1.25f));

            // `RemapValClamped( i, 7, 0, … )`: from the first to the eighth.
            float later = Math.Min(i, 7) / 7f;
            byte size = (byte)(24f * scale * (0.5f + (0.5f * later)));

            gout.Particles.Add(Puff(
                Drop, surface, way * (50f * scale * (8 - i)), 2f, lit, size, (byte)Math.Min(255, size * 2),
                (byte)((32f + ((255f - 32f) * later)) * luminosity), draw, 4f));
        }

        return gout;
    }

    /// <summary>`flScale`.</summary>
    private const float WaterScale = 2f;

    /// <summary>`FX_GetSplashLighting` (`fx_water.h:74-99`): mostly white, and four times as bright as it is, a quarter at least.</summary>
    internal static (Vector3 Color, float Luminosity) SplashLighting(Vector3 light)
    {
        float most = MathF.Max(light.X, MathF.Max(light.Y, light.Z));
        Vector3 tint = most == 0f ? Vector3.Zero : light / most;

        return ((tint * 0.25f) + new Vector3(0.75f), Math.Clamp(Luminosity(light) * 4f, 0.25f, 1f));
    }

    /// <summary>`UTIL_GetNormalizedColorTintAndLuminosity`'s brightness (`fx_water.cpp:36-73`).</summary>
    private static float Luminosity(Vector3 color) => (color.X * 0.3f) + (color.Y * 0.59f) + (color.Z * 0.11f);

    private static (byte R, byte G, byte B) Bytes(Vector3 color) =>
        ((byte)(MathF.Min(1f, color.X) * 255f), (byte)(MathF.Min(1f, color.Y) * 255f), (byte)(MathF.Min(1f, color.Z) * 255f));

    /// <summary>A sprite that fades to nothing, turned by whole degrees taken for radians as every one of these is.</summary>
    private static ImpactParticle Puff(
        string material, Vector3 at, Vector3 velocity, float die, (byte R, byte G, byte B) color, byte startSize, byte endSize, byte alpha,
        EffectDraw draw, float roll) =>
        new(material, at, velocity, die)
        {
            Colour = color,
            StartSize = startSize,
            EndSize = endSize,
            StartAlpha = alpha,
            Roll = draw.Int(0, 360),
            RollDelta = draw.Float(-roll, roll),
        };
}
