using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <content>What a corpse throws up as it falls into water: `FX_GunshotSplash` and `FX_WaterRipple` (`fx_water.cpp:83-249`; B1074).</content>
public static partial class ImpactEffects
{
    /// <summary>The drops and the gouts of a splash.</summary>
    public const string SplashDrops = "effects/splash2";

    /// <summary>A ripple.</summary>
    public const string Ripple = "effects/splashwake1";

    /// <summary>What each splash sounds as, from the world.</summary>
    public const string SplashSound = "Physics.WaterSplash";

    /// <summary>`FX_WATER_IN_SLIME` (`shareddefs.h:608`), of a sent splash's `m_fFlags`.</summary>
    public const int InSlime = 0x1;

    /// <summary>`FX_GunshotSlimeSplash`'s systems, by its scale: under 2, under 4 and the rest, as every one of a corpse is (`fx_water.cpp:384-395`).</summary>
    /// <param name="scale">The scale.</param>
    /// <returns>The system.</returns>
    public static string SlimeSplash(float scale) => scale switch
    {
        < 2f => SlimeSplashes[0],
        < 4f => SlimeSplashes[1],
        _ => SlimeSplashes[2],
    };

    /// <summary>All of them.</summary>
    public static IReadOnlyList<string> SlimeSplashes { get; } = ["slime_splash_01", "slime_splash_02", "slime_splash_03"];

    /// <summary>Whether an effect the server sends is `SplashCallback` or `GunshotSplashCallback` (`fx_water.cpp:415-450`), which are one.</summary>
    /// <param name="effect">Its name.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsSplash(string? effect) => effect is "watersplash" or "gunshotsplash";

    /// <summary>Whether it is `RippleCallback`.</summary>
    /// <param name="effect">Its name.</param>
    /// <returns>Whether it is.</returns>
    public static bool IsRipple(string? effect) => effect is "waterripple";

    /// <summary>
    /// What the server saw fall into water, a dropped weapon or an ammo box (`PhysicsSplash`, `game/server/physics_fx.cpp`), as it is sent: `SplashCallback`
    /// and `RippleCallback` (`fx_water.cpp:415-469`), straight up whatever it says.
    /// </summary>
    /// <param name="sent">The dispatch.</param>
    /// <param name="ripple">Whether it is a `waterripple`.</param>
    /// <param name="light">`engine->GetLightForPoint( at, true )`.</param>
    /// <param name="water">A line traced to water, `MASK_WATER`.</param>
    /// <param name="random">`random->RandomFloat`.</param>
    /// <returns>The effect; null for a splash in slime.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static ImpactEffect? SentSplash(
        SceneEffectDispatch sent, bool ripple, Func<Vector3, Vector3> light, Func<Vector3, Vector3, BspTrace> water, Func<float, float, float> random)
    {
        ArgumentNullException.ThrowIfNull(light);
        ArgumentNullException.ThrowIfNull(water);
        ArgumentNullException.ThrowIfNull(random);

        Draw draw = new(random);
        ImpactEffect effect = new();
        Vector3 at = new(sent.Origin.X, sent.Origin.Y, sent.Origin.Z);

        if (ripple)
        {
            (Vector3 color, float luminosity) = SplashLight(light(at + new Vector3(0f, 0f, 4f)));
            WaterRipple(effect, at, sent.Scale / 8f, color, 1.5f, luminosity, water, draw);
            return effect;
        }

        if ((sent.Flags & InSlime) != 0)
        {
            return null;
        }

        GunshotSplash(effect, at, Vector3.UnitZ, sent.Scale, light, water, draw);
        return effect;
    }

    /// <summary>What `PhysicsSplash` draws (`game/client/physics.cpp:846-898`) but for slime, whose splashes are particle systems.</summary>
    /// <param name="splash">The splash.</param>
    /// <param name="light">`engine->GetLightForPoint( at, true )`.</param>
    /// <param name="water">A line traced to water, `MASK_WATER`.</param>
    /// <param name="random">`random->RandomFloat`.</param>
    /// <returns>The effect; null for slime.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// <code>
    /// speed over 150   FX_GunshotSplash( center, 8..10 ), and four of 4..6, all in the middle: `point`, a corner thrown about, is made and not used
    /// else             FX_WaterRipple( center, 1.5, life 1.5, alpha luminosity ), and four of 0.25..0.5 at the corners,
    ///                  thrown about by 32: these are handed the luminosity for a life and 0.5..1 for an alpha
    /// </code>
    /// </remarks>
    public static ImpactEffect? BodySplash(
        BodySplash splash, Func<Vector3, Vector3> light, Func<Vector3, Vector3, BspTrace> water, Func<float, float, float> random)
    {
        ArgumentNullException.ThrowIfNull(splash);
        ArgumentNullException.ThrowIfNull(light);
        ArgumentNullException.ThrowIfNull(water);
        ArgumentNullException.ThrowIfNull(random);

        if (splash.Slime)
        {
            return null;
        }

        Draw draw = new(random);
        ImpactEffect effect = new();

        if (splash.Hard)
        {
            for (int index = 0; index < Scene.BodySplash.HardSplashes; index++)
            {
                GunshotSplash(effect, splash.Center, splash.Normal, index == 0 ? draw.Float(8f, 10f) : draw.Float(4f, 6f), light, water, draw);
            }

            return effect;
        }

        (Vector3 color, float luminosity) = SplashLight(light(splash.Center + (splash.Normal * 8f)));
        WaterRipple(effect, splash.Center, 1.5f, color, 1.5f, luminosity, water, draw);

        for (int index = 0; index < Scene.BodySplash.HardSplashes - 1; index++)
        {
            Vector3 at = splash.Corner(index) + new Vector3(draw.Float(-32f, 32f), draw.Float(-32f, 32f), 0f);
            WaterRipple(effect, at, draw.Float(0.25f, 0.5f), color, luminosity, draw.Float(0.5f, 1f), water, draw);
        }

        return effect;
    }

    /// <summary>`FX_GetSplashLighting` (`fx_water.h`): a quarter of the light's tint in white, and how bright it is, by four and at least 0.25.</summary>
    /// <param name="light">The light there.</param>
    /// <returns>Both.</returns>
    internal static (Vector3 Color, float Luminosity) SplashLight(Vector3 light)
    {
        float luminosity = Math.Clamp(((light.X * 0.30f) + (light.Y * 0.59f) + (light.Z * 0.11f)) * 4f, 0.25f, 1f);
        Vector3 tint = light == Vector3.Zero ? Vector3.Zero : light / MathF.Max(light.X, MathF.Max(light.Y, light.Z));

        return ((tint * 0.25f) + new Vector3(0.75f), luminosity);
    }

    /// <summary>`FX_GunshotSplash`: sixteen drops, eight gouts that end as they fall under again, and a ripple.</summary>
    private static void GunshotSplash(
        ImpactEffect effect, Vector3 origin, Vector3 normal, float size, Func<Vector3, Vector3> light, Func<Vector3, Vector3, BspTrace> water, Draw draw)
    {
        (Vector3 color, float luminosity) = SplashLight(light(origin + (normal * size)));
        float scale = MathF.Min(size / 8f, 4f);
        byte seen = (byte)(luminosity * 255f);

        ImpactEmitter drops = new(ImpactEmitterKind.Trail)
        {
            VelocityDampen = 2f, SortOrigin = origin, FixedBox = true, Mins = origin - new Vector3(32f), Maxs = origin + new Vector3(32f),
        };
        drops.Collision.Gravity = 800f;

        for (int index = 0; index < 16; index++)
        {
            Vector3 at = origin + new Vector3(draw.Float(-8f, 8f) * scale, draw.Float(-8f, 8f) * scale, 0f);
            float die = draw.Float(0.25f, 0.5f);
            Vector3 way = normal + draw.Spread(0.8f);
            Vector3 velocity = way * draw.Float(50f * scale * 3f, 100f * scale * 3f);
            velocity.Z += draw.Float(32f, 64f) * scale;

            drops.Particles.Add(new ImpactParticle(SplashDrops, at, velocity, die)
            {
                Width = draw.Float(1f, 3f),
                Length = draw.Float(0.025f, 0.05f),
                Colour = Ramp(color, draw.Float(0.75f, 1.25f)),
                StartAlpha = seen,
            });
        }

        effect.Emitters.Add(drops);

        ImpactEmitter gouts = new(ImpactEmitterKind.Splash)
        {
            ClipHeight = origin.Z, SortOrigin = origin, FixedBox = true, Mins = origin - new Vector3(32f), Maxs = origin + new Vector3(32f),
        };

        for (int index = 0; index < 8; index++)
        {
            // `RemapValClamped( i, 7, 0, 1, 0.5 )`, and the same from 255 to 32: the first is the fastest, the smallest and the faintest.
            float slowness = index / 7f;
            Vector3 way = Normalized(draw.Spread(0.2f) + (normal * draw.Float(4f, 6f)));
            (byte R, byte G, byte B) tinted = Ramp(color, draw.Float(0.75f, 1.25f));
            byte start = (byte)(24f * scale * (0.5f + (0.5f * slowness)));

            gouts.Particles.Add(new ImpactParticle(SplashDrops, origin, way * (50f * scale * (8 - index)), 2f)
            {
                Colour = tinted,
                StartSize = start,
                EndSize = (byte)Math.Min(255, start * 2),
                StartAlpha = (byte)((32f + (223f * slowness)) * luminosity),
                EndAlpha = 0,
                Roll = draw.Int(0, 360),
                RollDelta = draw.Float(-4f, 4f),
            });
        }

        effect.Emitters.Add(gouts);
        WaterRipple(effect, origin, scale, color, 1.5f, luminosity, water, draw);
    }

    /// <summary>`FX_WaterRipple`: a ring on the water between eight inches over a place and 64 under it, if there is any.</summary>
    private static void WaterRipple(
        ImpactEffect effect, Vector3 origin, float scale, Vector3 color, float life, float alpha, Func<Vector3, Vector3, BspTrace> water, Draw draw)
    {
        BspTrace hit = water(origin + new Vector3(0f, 0f, 8f), origin - new Vector3(0f, 0f, 64f));

        if (hit.Fraction >= 1f)
        {
            return;
        }

        Vector3 normal = new(hit.Normal.X, hit.Normal.Y, hit.Normal.Z);
        Vector3 at = origin + new Vector3(0f, 0f, 8f - (72f * hit.Fraction)) + (normal * 0.5f);
        float yaw = draw.Float(0f, 360f);

        effect.Quads.Add(new ImpactQuad(Ripple, at, normal, (16f * scale, 128f * scale), (alpha, 0f), life, yaw)
        {
            Turn = draw.Float(-16f, 16f),
            Color = color,
            ScaleBias = 0.7f,
            AlphaBias = 0.25f,
        });
    }
}
