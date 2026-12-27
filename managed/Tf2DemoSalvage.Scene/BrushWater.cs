using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene;

/// <summary>`enginetrace->GetPointContents`: the world's contents, then those of the brush entities that hold some, a `func_water_analog` above all (B1033).</summary>
/// <remarks>
/// <code>
/// the world's: solid → that;  a current → CONTENTS_WATER in its place
/// the first entity there with FSOLID_VOLUME_CONTENTS and a brush model that is not empty at the point, the point in its frame → that
/// else the world's
/// </code>
/// *Disassembled* (engine.dll of 2026-10-05, PE stamp `0x6AC41507`): `0x18018fd80`, the current at `0x18018fdb7` and `0x18018fdbe`, and the entity's half at
/// `0x1801925c0`. The flag is `func_movelinear.cpp:98-101`, `doors.cpp:434`, `const.h:256`. A `func_water_analog` is a `CFuncMoveLinear`, which has no network
/// class of its own, so it is a `CBaseEntity` on the wire. An entity stands where a trace finds it (<see cref="SolidBrushEntities.Placed"/>), and a dormant
/// or a not solid one is on no list of the partition the engine asks.
/// *Not carried*: a static prop's inside, which the engine answers as solid first.
/// </remarks>
public static class BrushWater
{
    /// <summary>`FSOLID_VOLUME_CONTENTS` (`const.h:256`), `CONTENTS_SOLID` and `MASK_CURRENT` (`bspflags.h`).</summary>
    private const int VolumeContents = 0x20, Solid = 1, Currents = 0xFC0000;

    /// <summary>What a client finds at a point, its brush entities where they stand as this is called.</summary>
    /// <param name="level">The map, null before one is loaded.</param>
    /// <param name="entities">The client's entities.</param>
    /// <returns>The contents at a place; null with no map. For one frame's use: it does not follow what moves later.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="entities"/> is null.</exception>
    public static Func<float, float, float, int>? Now(MapLevel? level, ClientEntityList entities)
    {
        ArgumentNullException.ThrowIfNull(entities);

        if (level?.Leaves is not { } tree)
        {
            return null;
        }

        List<SolidBrush> volumes = Volumes(entities, level.BrushModels ?? []);
        return (x, y, z) => At(tree, volumes, x, y, z);
    }

    private static List<SolidBrush> Volumes(ClientEntityList entities, IReadOnlyList<BspModel> models)
    {
        List<SolidBrush> volumes = [];

        foreach (ClientEntity entity in entities.All)
        {
            if (!entity.IsDormant && entity.Collision is { IsMet: true } collision && (collision.SolidFlags & VolumeContents) != 0 &&
                SolidBrushEntities.Placed(entity, models) is { } volume)
            {
                volumes.Add(volume);
            }
        }

        return volumes;
    }

    private static int At(BspLeafTree tree, List<SolidBrush> volumes, float x, float y, float z)
    {
        int world = tree.ContentsAt(x, y, z);

        if (world == Solid)
        {
            return world;
        }

        foreach (SolidBrush volume in volumes)
        {
            System.Numerics.Vector3 inside = volume.ToModel(new System.Numerics.Vector3(x, y, z));

            if (tree.Contents(tree.LeafUnder(volume.HeadNode, inside.X, inside.Y, inside.Z)) is not 0 and int held)
            {
                return held;
            }
        }

        return (world & Currents) != 0 ? BspLeafTree.ContentsWater : world;
    }
}
