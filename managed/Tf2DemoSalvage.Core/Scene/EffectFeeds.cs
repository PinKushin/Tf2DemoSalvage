using System;

using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>Every feed a demo's one-shot temp entities are offered to, in the order they are asked (B415).</summary>
/// <remarks>
/// **One place to add a feed.** Each says for itself whether an effect is its business; the first that takes it ends
/// the offer. A new temp entity class is a new feed here, not a new parameter threaded through the packet read.
/// </remarks>
public sealed class EffectFeeds
{
    /// <summary>`CTETFExplosion`.</summary>
    public ExplosionFeed Explosions { get; } = new();

    /// <summary>`CTEFireBullets`.</summary>
    public ShotFeed Shots { get; } = new();

    /// <summary>`CTEWorldDecal`, `CTEDecal`, `CTEPlayerDecal` and the <c>decalprecache</c> table.</summary>
    public DecalFeed Decals { get; } = new();

    /// <summary>`CTETFBlood`.</summary>
    public BloodFeed Blood { get; } = new();

    /// <summary>`CTEEffectDispatch` and the <c>EffectDispatch</c> table.</summary>
    public EffectDispatchFeed Dispatches { get; } = new();

    /// <summary>`CTETFParticleEffect`, as the `"ParticleEffect"` dispatches the client turns them into.</summary>
    public TfParticleEffectFeed TfParticleEffects { get; } = new();

    /// <summary>`CTESparks`, `CTEMetalSparks` and `CTEArmorRicochet`.</summary>
    public SparkFeed Sparks { get; } = new();

    /// <summary>`CTEExplosion`, a map's `env_explosion`.</summary>
    public BlastFeed Blasts { get; } = new();

    /// <summary>Offers one decoded temp entity to each feed until one takes it.</summary>
    /// <param name="className">The class the effect's id resolved to.</param>
    /// <param name="effect">The decoded effect.</param>
    /// <param name="tick">The tick it fires on (`FireTick`): its packet's plus the interpolation window.</param>
    /// <param name="isPlayer">Whether an entity index names a player right now.</param>
    /// <param name="shooter">A shot's shooter as the client sees them right now.</param>
    /// <param name="localTeam">The local player's team as it fires, or null (<see cref="SceneExplosion.LocalTeam"/>).</param>
    /// <param name="frameTick">The firing frame's playback tick (<see cref="SceneExplosion.FrameTick"/>), or null for the stamp's.</param>
    /// <param name="entity">The host's client entity at an index (<see cref="SceneEffectDispatch.Struck"/>), or null off the host.</param>
    /// <param name="inWater">Whether a place is in water right now (<see cref="SceneExplosion.InWater"/>, <see cref="SceneBlast.Water"/>), or null off a map.</param>
    /// <param name="frame">When the firing frame began and is drawn (<see cref="SceneBlast.Frame"/>), or null off the host.</param>
    /// <returns>Whether a feed took it.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    /// <remarks>
    /// **Each is numbered by its place among ALL the demo's temp entities**, taken or not: `CL_FireEvents` (engine.dll
    /// FUN_1800905d0) fires the queue in the order it was filled, so that place is the order the client makes their sounds
    /// in on one frame (B505).
    /// </remarks>
    public bool Record(
        string className,
        DecodedTempEntity effect,
        int tick,
        Func<int, bool> isPlayer,
        Func<int, ShotShooter?> shooter,
        int? localTeam = null,
        int? frameTick = null,
        Func<int, ClientEntity?>? entity = null,
        Func<float, float, float, bool>? inWater = null,
        (double From, double Drawn)? frame = null)
    {
        int place = ++_offered;

        return Explosions.Record(className, effect, tick, isPlayer, place, localTeam, frameTick, inWater) ||
            Shots.Record(className, effect, tick, shooter, place) ||
            Decals.Record(className, effect, tick, place) ||
            Blood.Record(className, effect, tick, isPlayer) ||
            Dispatches.Record(className, effect, tick, place, frameTick, entity) ||
            TfParticleEffects.Record(className, effect, tick) ||
            Sparks.Record(className, effect, tick) ||
            Blasts.Record(className, effect, tick, place, inWater, frame);
    }

    /// <summary>How many temp entities have been offered: the place of the last among them (B505).</summary>
    public int Offered => _offered;

    private int _offered;
}
