using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <content>What a corpse throws up as it falls into water: `FX_GunshotSplash` and `FX_WaterRipple` (`fx_water.cpp:83-249`; B1074).</content>
public static partial class ImpactEffects
{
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

    /// <summary>`cl_show_splashes`: without it neither `FX_GunshotSplash` nor its slime twin does anything, and rings are made all the same.</summary>
    /// <param name="entities">The client's, which hold the watcher's cvars.</param>
    /// <returns>Whether it is set.</returns>
    public static bool ShowSplashes(ClientEntityList? entities) => MapClientProps.Number("cl_show_splashes", entities?.ClientConVars) != 0f;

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

        EffectDraw draw = new(random);
        ImpactEffect effect = new();
        Vector3 at = new(sent.Origin.X, sent.Origin.Y, sent.Origin.Z);

        if (ripple)
        {
            (Vector3 color, float luminosity) = BlastEffects.SplashLighting(light(at + new Vector3(0f, 0f, 4f)));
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

        EffectDraw draw = new(random);
        ImpactEffect effect = new();

        if (splash.Hard)
        {
            for (int index = 0; index < Scene.BodySplash.HardSplashes; index++)
            {
                GunshotSplash(effect, splash.Center, splash.Normal, index == 0 ? draw.Float(8f, 10f) : draw.Float(4f, 6f), light, water, draw);
            }

            return effect;
        }

        (Vector3 color, float luminosity) = BlastEffects.SplashLighting(light(splash.Center + (splash.Normal * 8f)));
        WaterRipple(effect, splash.Center, 1.5f, color, 1.5f, luminosity, water, draw);

        for (int index = 0; index < Scene.BodySplash.HardSplashes - 1; index++)
        {
            Vector3 at = splash.Corner(index) + new Vector3(draw.Float(-32f, 32f), draw.Float(-32f, 32f), 0f);
            WaterRipple(effect, at, draw.Float(0.25f, 0.5f), color, luminosity, draw.Float(0.5f, 1f), water, draw);
        }

        return effect;
    }

    /// <summary>`FX_GunshotSplash`: sixteen drops, a gout of eight (<see cref="BlastEffects.Gout"/>) and a ripple.</summary>
    private static void GunshotSplash(
        ImpactEffect effect, Vector3 origin, Vector3 normal, float size, Func<Vector3, Vector3> light, Func<Vector3, Vector3, BspTrace> water, EffectDraw draw)
    {
        (Vector3 color, float luminosity) = BlastEffects.SplashLighting(light(origin + (normal * size)));
        float scale = MathF.Min(size / 8f, 4f);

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

            drops.Particles.Add(new ImpactParticle(BlastEffects.Drop, at, velocity, die)
            {
                Width = draw.Float(1f, 3f),
                Length = draw.Float(0.025f, 0.05f),
                Colour = Ramp(color, draw.Float(0.75f, 1.25f)),
                TrailAlpha = (byte)(luminosity * 255f),
            });
        }

        effect.Emitters.Add(drops);
        effect.Emitters.Add(BlastEffects.Gout(origin, normal, (color, luminosity), scale, 8, 32f, draw));
        WaterRipple(effect, origin, scale, color, 1.5f, luminosity, water, draw);
    }

    /// <summary>`FX_WaterRipple`: a ring on the water between eight inches over a place and 64 under it, if there is any.</summary>
    private static void WaterRipple(
        ImpactEffect effect, Vector3 origin, float scale, Vector3 color, float life, float alpha, Func<Vector3, Vector3, BspTrace> water, EffectDraw draw)
    {
        BspTrace hit = water(origin + new Vector3(0f, 0f, 8f), origin - new Vector3(0f, 0f, 64f));

        if (hit.Fraction >= 1f)
        {
            return;
        }

        Vector3 normal = new(hit.Normal.X, hit.Normal.Y, hit.Normal.Z);
        Vector3 at = origin + new Vector3(0f, 0f, 8f - (72f * hit.Fraction)) + (normal * 0.5f);
        float yaw = draw.Float(0f, 360f);

        effect.Quads.Add(new ImpactQuad(BlastEffects.Ring, at, normal, (16f * scale, 128f * scale), (alpha, 0f), life, yaw)
        {
            YawDelta = draw.Float(-16f, 16f),
            Color = color,
            ScaleBias = 0.7f,
            AlphaBias = 0.25f,
        });
    }
}
