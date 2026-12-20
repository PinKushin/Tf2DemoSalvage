using System;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What a prop's client stamps at its data updates, on its own clock: the chamber's start, the sprite's ramps, the item's
/// receive and the `m_fEffects` receive. One rule for the timeline's tracks and the host's entities both (D283, D293).
/// </summary>
internal static class ClientStamps
{
    /// <summary>
    /// **The chamber's clock, stamped the frame the two tubes first differ** (B348), as `OnDataChanged` does
    /// (`tf_weapon_grenadelauncher.cpp:626`): the begin time is stamped when the tubes were equal and now differ, and the
    /// equality is then kept for the next update.
    /// The settled half is the whole guard: stamping whenever they differ would restart the turn on every packet.
    /// </summary>
    /// <param name="state">The entity as received.</param>
    /// <param name="started">The clock as held.</param>
    /// <param name="settled">Whether the tubes were equal at the last update.</param>
    /// <param name="seconds">`gpGlobals->curtime` at the update.</param>
    /// <returns>The clock and the settled flag after the update.</returns>
    internal static (double Started, bool Settled) Chamber(EntityState state, double started, bool settled, double seconds)
    {
        if (state.ChamberTubes() is not { } chamber)
        {
            return (started, settled);
        }

        bool equal = chamber.Current == chamber.Goal;
        return (settled && !equal ? seconds : started, equal);
    }

    /// <summary>A sprite's ramp after an update: thought towards a stated value, created at the first (B378).</summary>
    /// <param name="ramp">The ramp as held, or null.</param>
    /// <param name="value">The value the update holds, or null when the entity sends none.</param>
    /// <param name="seconds">`gpGlobals->curtime` at the update.</param>
    /// <returns>The ramp.</returns>
    internal static SpriteRamp? Ramp(SpriteRamp? ramp, float? value, double seconds)
    {
        if (value is not { } stated)
        {
            return ramp;
        }

        return ramp is { } held ? held.Think(stated, seconds) : SpriteRamp.Created(stated);
    }

    /// <summary>Whether an update carried <c>DT_BaseEntity.m_fEffects</c> — a receive, whatever its value (B69 h).</summary>
    /// <param name="entity">The update.</param>
    /// <returns>Whether it named the property.</returns>
    internal static bool CarriesEffects(DecodedEntity entity)
    {
        foreach (DecodedProperty carried in entity.Properties)
        {
            if (string.Equals(carried.Definition.Property.Name, "m_fEffects", StringComparison.Ordinal) &&
                string.Equals(carried.Definition.OwnerTable, "DT_BaseEntity", StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
