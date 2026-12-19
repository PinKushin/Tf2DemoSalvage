using System;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>One hitscan shot as `CTEFireBullets` carried it (B415).</summary>
/// <param name="Tick">The demo tick it fires on: its packet's, plus `CL_QueueEvent`'s interpolation window (`FireTick`).</param>
/// <param name="Shooter">The shooter's entity index: `m_iPlayer + 1`.</param>
/// <param name="Origin">`m_vecOrigin`, where the bullets start.</param>
/// <param name="Pitch">`m_vecAngles[0]`, in degrees. There is no roll on the wire, and the client zeroes it.</param>
/// <param name="Yaw">`m_vecAngles[1]`.</param>
/// <param name="WeaponId">`m_iWeaponID`, the `TF_WEAPON_*` index.</param>
/// <param name="Mode">`m_iMode`: 0 primary, 1 secondary.</param>
/// <param name="Seed">`m_iSeed`, the first bullet's.</param>
/// <param name="Spread">`m_flSpread`.</param>
/// <param name="Critical">`m_bCritical`.</param>
/// <param name="By">
/// The shooter as the client's entity list had them when the shot arrived, or null when there was no such player —
/// and then `FX_FireBullets` returns before doing anything.
/// </param>
/// <remarks>
/// **No bullet paths**: the client rebuilds every pellet from the seed and traces it itself —
/// `docs/findings/57-the-shot-is-a-seed.md`.
/// </remarks>
public readonly record struct SceneShot(
    int Tick,
    int Shooter,
    (float X, float Y, float Z) Origin,
    float Pitch,
    float Yaw,
    int WeaponId,
    int Mode,
    int Seed,
    float Spread,
    bool Critical,
    ShotShooter? By)
{
    /// <summary>Its 1-based place among every temp entity the demo carried — `CL_FireEvents`' order (B505); 0 when unknown.</summary>
    public int TempEntity { get; init; }

    /// <summary>Whether it came reliably (a zero count), which a demo skip still queues (B504).</summary>
    public bool Reliable { get; init; }
}

/// <summary>What the client knew about a shooter when their shot fired.</summary>
/// <param name="Team">`GetTeamNumber()`, which picks a tracer's `_red` or `_blue`.</param>
/// <param name="Weapon">The active weapon's entity index, or null when they held none.</param>
/// <param name="Item">That weapon's `m_iItemDefinitionIndex`, or null when unknown.</param>
public readonly record struct ShotShooter(int Team, int? Weapon, int? Item)
{
    private const string PlayerClass = "CTFPlayer";

    /// <summary>
    /// `ToTFPlayer( GetBaseEntity( iPlayer ) )` for a shot, with what the tracer asks of it, or null where no player stands
    /// at <paramref name="index"/>: one reader for the timeline's feed and the host's fire (D293).
    /// </summary>
    /// <param name="entities">The client's entities as they stand.</param>
    /// <param name="index">The shooter's entity index, `m_iPlayer + 1`.</param>
    /// <returns>The shooter, or null.</returns>
    /// <remarks>
    /// Existence in the table and not visibility: the client's list keeps a dormant entity, and so does this.
    /// </remarks>
    public static ShotShooter? Of(EntityStateTable entities, int index)
    {
        ArgumentNullException.ThrowIfNull(entities);
        if (!entities.TryGet(index, out EntityState? player) ||
            !PlayerClass.Equals(player.ClassName, StringComparison.Ordinal))
        {
            return null;
        }

        int? weapon = entities.Resolve(player.ActiveWeaponHandle());
        int? item = weapon is { } held && entities.TryGet(held, out EntityState? holding)
            ? holding.ItemDefinitionIndex()
            : null;

        return new ShotShooter(player.Team() ?? 0, weapon, item);
    }
}
