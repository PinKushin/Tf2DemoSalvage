using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>`UTIL_TraceRay` of a flame's point through a level (`tf_point_manager.cpp:323-328`, B1023).</summary>
public static class FlameTraces
{
    /// <summary>`MASK_SOLID`.</summary>
    private const int MaskSolid = 0x200400B;

    /// <summary>The trace, against the level and the brush entities as a client has them now.</summary>
    /// <param name="level">The level.</param>
    /// <param name="list">The client's entities.</param>
    /// <returns>From, to and half extent, to what was met, or null for nothing.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static Func<Vector3, Vector3, float, FlameHit?> Through(MapLevel level, ClientEntityList list)
    {
        ArgumentNullException.ThrowIfNull(level);
        ArgumentNullException.ThrowIfNull(list);

        IReadOnlyList<SolidBrush> doors = list.Table is { } table && level.BrushModels is { } models
            ? SolidBrushEntities.From(table, entity => list.Get(entity)?.ModelPath, models).Standing
            : [];

        return (from, to, half) =>
            level.TraceHull((from.X, from.Y, from.Z), (to.X, to.Y, to.Z), (-half, -half, -half), (half, half, half), MaskSolid, doors) is { } hit &&
            (hit.StartSolid || hit.Fraction < 1f)
                ? new FlameHit(hit.Fraction, hit.StartSolid, new Vector3(hit.Normal.X, hit.Normal.Y, hit.Normal.Z))
                : null;
    }
}
