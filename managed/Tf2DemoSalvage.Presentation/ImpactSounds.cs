using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>One bullet's landing as `ImpactCallback` hears it.</summary>
/// <param name="Tick">When the impact fires.</param>
/// <param name="At">Where the sound plays: the decal trace's end, or the server's origin when it met nothing.</param>
/// <param name="ImpactSound">The struck surface's `bulletimpact` script name, or null when it declares none.</param>
/// <param name="Ricochets">Whether its damage is exactly `DMG_BULLET`, which offers the shrapnel ricochet; every landing `Impact`
/// accepted draws the ricochet's number either way (B786).</param>
public readonly record struct BulletLanding(int Tick, (float X, float Y, float Z) At, string? ImpactSound, bool Ricochets)
{
    /// <summary>Where on its tick's frame its temp entity fires (B505); its sounds carry it.</summary>
    public ClientSoundOrder Order { get; init; }

    /// <summary>
    /// Whether `Impact` answered false, for a corpse in the way (<see cref="ShotImpact.MetRagdoll"/>) or an entity that takes no mark
    /// (<see cref="ClientDecals.Marks"/>, B795): no ricochet, nor a draw for one.
    /// </summary>
    public bool Refused { get; init; }

    /// <summary>Whose sound the landing is: the world's, but for every fourth on a robot or a tank (`tf_fx_impacts.cpp:97-131`, B1338).</summary>
    public int Source { get; init; }

    /// <summary>Whether it plays however far the camera is, which a robot's does alone (`bPlaySound`, `:69-78`).</summary>
    public bool AtAnyDistance { get; init; }

    /// <summary>Whether its shot's other pellets do not silence it: a robot's and a tank's are emitted past `PlayImpactSound`, whose group that is.</summary>
    public bool Ungrouped { get; init; }
}

/// <summary>The sounds a bullet makes where it lands — `ImpactCallback`'s (`tf_fx_impacts.cpp:51-134`), which no demo carries (B415).</summary>
/// <remarks>
/// <code>
/// bPlaySound = ( MainViewOrigin() − vecOrigin ).LengthSqr() &lt; 1024²
/// if ( Impact( … ) )  … if ( bPlaySound &amp;&amp; RandomInt( 1, 10 ) ≤ 3 &amp;&amp; iDamageType == DMG_BULLET )  "Bounce.Shrapnel" at vecOrigin
/// if ( bPlaySound )  PlayImpactSound( … )   // the surface's bulletimpact, CLocalPlayerFilter, at the trace's end
/// </code>
/// **The camera gate is the view's**, so each sound carries it as <see cref="SceneSound.AudibleWithin"/>, undealt, and the sound
/// presenter asks it and only then deals the wave (B783). **`PlayImpactSound` IS routed in TF, for bullets**: `FX_FireBullets` sets the route to
/// `ImpactSoundGroup` around every shot (`tf_fx_shared.cpp:226`), which drops a repeat of the same sound within 300 units
/// in that shot — `ShotSoundGroup`, applied where a client bullet lands. This said the route was never set until a
/// comparison with TF2 heard 26 impact sounds from us against its 16. *Interpolated:* the draws, as for explosions — each
/// landing is its own stream of Valve's generator.
/// </remarks>
public static class ImpactSounds
{
    /// <summary>`ImpactCallback`'s camera gate — 1024 units.</summary>
    public const float AudibleWithin = 1024f;

    /// <summary>The ricochet's script name.</summary>
    public const string Shrapnel = "Bounce.Shrapnel";

    /// <summary>Where each landing's draws start, clear of the explosions' seeds.</summary>
    private const int FirstSeed = 1 << 20;

    /// <summary>One landing's sounds, drawn from its own seed — for a bullet the client decides at play time.</summary>
    /// <param name="landing">The bullet.</param>
    /// <param name="seed">Its generator's seed.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <returns>Its sounds, each gated to the camera.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="scripts"/> is null.</exception>
    public static IReadOnlyList<SceneSound> For(BulletLanding landing, int seed, IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        ArgumentNullException.ThrowIfNull(scripts);

        List<SceneSound> sounds = [];
        UniformRandomStream random = new();

        random.SetSeed(seed);

        // The impact's script, resolved first (no draw) so the shrapnel knows whether a draw follows it on this stream.
        SoundScriptEntry? impact = landing.ImpactSound is { } name && scripts.TryGetValue(name, out SoundScriptEntry found) &&
            found.Waves.Count > 0
                ? found
                : null;

        // `random->RandomInt( 1, 10 ) <= 3 && ( iDamageType == DMG_BULLET )`, left to right: every hit `Impact` accepted
        // takes the number, and only then is the damage type tested (B786).
        if (!landing.Refused && random.RandomInt(1, 10) <= 3 && landing.Ricochets &&
            scripts.TryGetValue(Shrapnel, out SoundScriptEntry bounce) && bounce.Waves.Count > 0)
        {
            sounds.Add(ExplosionSounds.FromWorldAt(bounce, random, landing.Tick, landing.At, emitted: true, leads: impact is not null) with
            {
                AudibleWithin = landing.AtAnyDistance ? 0f : AudibleWithin,
                Order = landing.Order,
            });
        }

        if (impact is { } struck)
        {
            // On the shrapnel's stream after it, so its draws start where the shrapnel's wave and soundlevel left it (B782).
            ScriptWaveDraw? after = sounds.Count > 0 ? sounds[^1].WaveDraw : null;

            sounds.Add(ExplosionSounds.FromWorldAt(struck, random, landing.Tick, landing.At, emitted: true, after) with
            {
                EntityIndex = landing.Source,
                AudibleWithin = landing.AtAnyDistance ? 0f : AudibleWithin,
                Order = landing.Order,
            });
        }

        return sounds;
    }

    /// <summary>`FX_RicochetSound`'s script (`fx.cpp:101-106`), heard from anywhere, as no camera gate stands before it.</summary>
    public const string RicochetScript = "FX_RicochetSound.Ricochet";

    /// <summary>The sound of every ricochet a frame made (`CEffectsClient::Ricochet`, `EffectsClient.cpp:204-216`).</summary>
    /// <param name="sparks">The client's sparks.</param>
    /// <param name="from">The first not yet sounded.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <returns>The sounds.</returns>
    internal static IEnumerable<SceneSound> OfRicochets(
        IReadOnlyList<SceneSpark> sparks, int from, IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        for (int index = from; index < sparks.Count; index++)
        {
            SceneSpark spark = sparks[index];

            if (spark.Kind == SparkKind.Ricochet && scripts.TryGetValue(RicochetScript, out SoundScriptEntry entry) && entry.Waves.Count > 0)
            {
                UniformRandomStream random = new();
                random.SetSeed(RicochetSeed + index);
                yield return ExplosionSounds.FromWorldAt(entry, random, spark.Tick, spark.Position, emitted: true) with
                {
                    Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, int.MaxValue, index),
                };
            }
        }
    }

    /// <summary>Where the ricochets' draws start, clear of the landings' seeds.</summary>
    private const int RicochetSeed = 1 << 28;

    /// <summary>And the blasts'.</summary>
    private const int BlastSeed = 1 << 29;

    /// <summary>What water makes as something comes through it (`fx_explosion.cpp:1318`).</summary>
    public const string WaterSplash = "Physics.WaterSplash";

    /// <summary>A blast more than 128 under water (`fx_explosion.cpp:1322`).</summary>
    public const string UnderWater = "WaterExplosionEffect.Sound";

    /// <summary>
    /// The sounds of every `env_explosion` a frame fired: `C_BaseExplosionEffect::PlaySound` (`fx_explosion.cpp:722-729`), and in water
    /// `C_WaterExplosionEffect`'s (`:1312-1328`), a splash at the surface and then the blast, muffled where it is deep (B1074).
    /// </summary>
    /// <param name="blasts">The client's blasts.</param>
    /// <param name="from">The first not yet sounded.</param>
    /// <param name="scripts">Every soundscript entry the game loaded, by name.</param>
    /// <returns>The sounds.</returns>
    internal static IEnumerable<SceneSound> OfBlasts(
        IReadOnlyList<SceneBlast> blasts, int from, IReadOnlyDictionary<string, SoundScriptEntry> scripts)
    {
        for (int index = from; index < blasts.Count; index++)
        {
            SceneBlast blast = blasts[index];

            if ((blast.Flags & BlastLimits.NoSound) != 0)
            {
                continue;
            }

            UniformRandomStream random = new();
            random.SetSeed(BlastSeed + index);

            if (blast.Water is { } water && Sound(WaterSplash, water.Surface, 0) is { } splash)
            {
                yield return splash;
            }

            if (Sound(blast.Water is { Depth: > 128f } ? UnderWater : ExplosionEffects.DefaultSound, blast.Position, 1) is { } bang)
            {
                yield return bang;
            }

            SceneSound? Sound(string name, (float X, float Y, float Z) at, int within) =>
                scripts.TryGetValue(name, out SoundScriptEntry entry) && entry.Waves.Count > 0
                    ? ExplosionSounds.FromWorldAt(entry, random, blast.Tick, at, emitted: true) with
                    {
                        Order = new ClientSoundOrder(ClientSoundPhase.TempEntities, blast.TempEntity, within),
                    }
                    : null;
        }
    }

    /// <summary>A bullet's landing on the world, or null where `UTIL_ImpactTrace` refuses it (sky, nodraw).</summary>
    /// <param name="impact">The bullet.</param>
    /// <param name="decals">The map's surfaces.</param>
    /// <param name="surfaces">The game's surface properties.</param>
    /// <returns>The landing, or null.</returns>
    internal static BulletLanding? OnWorld(ShotImpact impact, ImpactDecals decals, VphysicsSurfaceProps surfaces)
    {
        // Terrain's `surface.flags` is 0 (engine.dll `FUN_18016f290`): never sky, never nodraw.
        // Stryker disable once all : a mutated guard leaves its pattern variables unassigned (CS0165) and Safe Mode drops the method - B410
        if (impact.DisplacementTexdata < 0 &&
            (decals.Surface(impact) is not { } surface ||
             (surface.Flags & (Content.Bsp.SurfaceProperties.Sky | Content.Bsp.SurfaceProperties.NoDraw)) != 0))
        {
            return null;
        }

        return new BulletLanding(
            impact.Tick,
            impact.End,
            surfaces.GetSurfaceData(decals.SoundSurfacePropOf(impact))?.BulletImpactSound,
            impact.DamageType == DamageBullet);
    }

    /// <summary>`DMG_BULLET` — the only damage type `ImpactCallback` offers the ricochet, a sniper rifle's out of its scope alone (`ClientShots.DamageOf`, B799).</summary>
    internal const int DamageBullet = 1 << 1;

    /// <summary>The seed of the landing numbered <paramref name="index"/>.</summary>
    /// <param name="index">Any number unique to the landing.</param>
    /// <returns>The generator's seed.</returns>
    public static int SeedFor(int index) => FirstSeed + index;
}
