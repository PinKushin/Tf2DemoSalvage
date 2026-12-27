using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>`enginetrace->GetPointContents`: the world's contents, then those of the brush entities that hold some, a `func_water_analog` above all (B1033).</summary>
/// <remarks>
/// <code>
/// the world's: solid → that;  a current → CONTENTS_WATER from here on
/// the first entity there with FSOLID_VOLUME_CONTENTS and a brush model that is not empty at the point, the point in its frame → that
/// else the world's
/// </code>
/// *Disassembled* (engine.dll of 2026-10-05, PE stamp `0x6AC41507`): `0x18018fd80`, and the entity's half at `0x1801925c0`. The flag is `func_movelinear.cpp:98-101`,
/// `doors.cpp:434`, `const.h:256`. A `func_water_analog` is a `CFuncMoveLinear`, which has no network class of its own, so it is a `CBaseEntity` on the wire.
/// *Not carried*: a static prop's inside, which the engine answers as solid first; and a turned brush's angles, since neither class turns.
/// </remarks>
/// <param name="level">The map, which can come after the demo.</param>
/// <param name="entities">The entities as the packets left them.</param>
/// <param name="modelOf">An entity's model path.</param>
/// <param name="tick">The playback's tick, on which the brush entities are read once.</param>
public sealed class BrushWater(Func<MapLevel?> level, Func<EntityStateTable?> entities, Func<int, string?> modelOf, Func<int> tick)
{
    /// <summary>`FSOLID_VOLUME_CONTENTS` (`const.h:256`), `CONTENTS_SOLID` and `MASK_CURRENT` (`bspflags.h`).</summary>
    private const int VolumeContents = 0x20, Solid = 1, Currents = 0xFC0000;

    private readonly List<(int HeadNode, Vector3 Origin)> _brushes = [];
    private MapLevel? _level;
    private int? _at;

    /// <summary>What a host's client finds at a point.</summary>
    /// <param name="host">The host.</param>
    /// <param name="level">The map, which can come after the demo.</param>
    /// <returns>The contents at a place.</returns>
    public static Func<float, float, float, int> Of(DemoHost host, Func<MapLevel?> level) =>
        new BrushWater(level, () => host.Table, entity => host.Entities?.Get(entity)?.ModelPath, () => host.PlaybackTick).At;

    /// <summary>The contents at a point.</summary>
    /// <param name="x">World position.</param>
    /// <param name="y">World position.</param>
    /// <param name="z">World position.</param>
    /// <returns>The bits, 0 for nothing or no map.</returns>
    public int At(float x, float y, float z)
    {
        if (level() is not { Leaves: { } tree } map)
        {
            return 0;
        }

        int world = tree.ContentsAt(x, y, z);

        if (world == Solid)
        {
            return world;
        }

        if ((world & Currents) != 0)
        {
            world = BspLeafTree.ContentsWater;
        }

        foreach ((int head, Vector3 origin) in Standing(map))
        {
            if (tree.Contents(tree.LeafUnder(head, x - origin.X, y - origin.Y, z - origin.Z)) is not 0 and int held)
            {
                return held;
            }
        }

        return world;
    }

    /// <summary>The brush entities that hold contents, read once a tick: a flame asks for each of its points.</summary>
    private List<(int HeadNode, Vector3 Origin)> Standing(MapLevel map)
    {
        int now = tick();

        if (_at == now && ReferenceEquals(_level, map))
        {
            return _brushes;
        }

        (_at, _level) = (now, map);
        _brushes.Clear();

        if (entities() is { } table && map.BrushModels is { } models)
        {
            Add(table.OfClass("CBaseEntity"), models);
            Add(table.OfClass(SolidBrushEntities.DoorClass), models);
        }

        return _brushes;
    }

    private void Add(ClassMembers entitiesOfOne, IReadOnlyList<BspModel> models)
    {
        foreach (EntityState entity in entitiesOfOne)
        {
            if (((entity.Integer("DT_CollisionProperty.m_usSolidFlags") ?? 0) & VolumeContents) != 0 &&
                modelOf(entity.EntityIndex) is { } path && SolidBrushEntities.HeadNode(path, models) is { } head && entity.Origin() is { } at)
            {
                _brushes.Add((head, new Vector3(at.X, at.Y, at.Z)));
            }
        }
    }
}
