using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>What a frame's decals and impacts read of the shots: what the host made as they fired, and its doors.</summary>
/// <param name="Host">The host drawn; null with none.</param>
public readonly record struct BulletScene(DemoHost? Host)
{
    /// <summary>What the host's shots made as they fired (D283 group G); null with no host.</summary>
    public ClientShots? Shots => DemoMoments.ShotsOf(Host);

    /// <summary>The doors as the host's entities stand (<see cref="DemoMoments.DoorsOn"/>).</summary>
    /// <param name="models">The map's models, or null.</param>
    /// <returns>The doors; none without a host or a map.</returns>
    public SolidBrushEntities DoorsOn(IReadOnlyList<BspModel>? models) => DemoMoments.DoorsOf(Host, models);
}

/// <summary>What the traces against posed players share, and the order a shot's sounds fall in (B415, B505).</summary>
public static class BulletStrikes
{
    /// <summary>`MASK_SOLID | CONTENTS_HITBOX`, what `FireBullet` traces with.</summary>
    internal const int BulletMask = 0x0200400B | 0x40000000;

    /// <summary>
    /// Where a bullet's sounds fall on its tick's frame: its temp entity's place in the stream — a client shot's
    /// `CTEFireBullets`, or the server's `CTEEffectDispatch` — then the pellet (B505).
    /// </summary>
    /// <param name="place">The temp entity's place among every one fired (<see cref="ShotImpact.Place"/>).</param>
    /// <param name="bullet">The pellet.</param>
    /// <returns>The order.</returns>
    /// <remarks>Place 0 is no temp entity's: the recorder's own shot, fired as his command was predicted (B945).</remarks>
    public static ClientSoundOrder ShotOrder(int place, int bullet) =>
        new(place == 0 ? ClientSoundPhase.Prediction : ClientSoundPhase.TempEntities, place, bullet);

    /// <summary>A player's hitboxes against a ray, as <see cref="PlayerBulletTrace.ClipRayToEntity"/> asks for them.</summary>
    /// <param name="models">The posed entities.</param>
    /// <param name="entity">The player.</param>
    /// <param name="from">The ray's start.</param>
    /// <param name="delta">Its extent.</param>
    /// <returns>The fraction; 1 for a miss; null for a player not posed.</returns>
    /// <remarks>
    /// **A miss is a full-length trace, 1, not "untested"**: `ClipRayToHitboxes` (engine.dll `0x180190a40`) returns true for
    /// any line against a model with hitboxes, so the engine never falls to the collision box after missing them. Only a
    /// player not posed — whose hitboxes this viewer cannot test — answers null, for the box to stand in.
    /// </remarks>
    public static float? HitboxesOrUntested(this IPosedEntities models, int entity, Vector3 from, Vector3 delta)
    {
        ArgumentNullException.ThrowIfNull(models);

        return models.TraceHitboxes(entity, from, delta, BulletMask) ?? (models.IsPosed(entity) ? 1f : null);
    }
}
