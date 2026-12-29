using System;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A two-leaf map split at z = 0 whose PVS sees one way: leaf 1 (above) in cluster 0, which sees only itself; leaf 2 (below)
/// in cluster 1, which sees both — so a camera above cannot see an entity below however it points, and one below sees both.
/// </summary>
/// <remarks>The lumps written field by field (`dnode_t`, `dplane_t`, `dleaf_t`, `dvis_t`), as `TwoFaceMap` (Rendering.Tests) writes them.</remarks>
internal static class OneWayLeaves
{
    /// <summary>The leaf above the split, which sees only itself.</summary>
    public const int Above = 1;

    /// <summary>The leaf below it, which sees both.</summary>
    public const int Below = 2;

    /// <summary>The map's tree.</summary>
    /// <param name="below">The cluster below the split; -1 for none, as inside a wall.</param>
    public static BspLeafTree Tree(int below = 1)
    {
        // Leaf 0 is the solid leaf every tree carries; the two real ones follow it.
        byte[] leaves = new byte[32 * 3];

        Leaf(leaves, Above, cluster: 0);
        Leaf(leaves, Below, below);

        // One node splitting on z (the plane's normal at 0, its distance 0), its front child leaf 1 and its back leaf 2, each
        // written `-leaf - 1`.
        byte[] plane = new byte[20];

        BitConverter.TryWriteBytes(plane.AsSpan(8), 1f);

        byte[] node = new byte[32];

        BitConverter.TryWriteBytes(node.AsSpan(4), -2);
        BitConverter.TryWriteBytes(node.AsSpan(8), -3);

        return BspLeafTree.FromLumps(node, plane, leaves);
    }

    /// <summary>Two clusters, one byte a row, uncompressed: cluster 0's row <c>01</c>, cluster 1's <c>03</c>.</summary>
    public static BspVisibility Pvs()
    {
        byte[] lump = new byte[4 + (2 * 8) + 2];

        BitConverter.TryWriteBytes(lump.AsSpan(0), 2);
        BitConverter.TryWriteBytes(lump.AsSpan(4), 20);
        BitConverter.TryWriteBytes(lump.AsSpan(8), 20);
        BitConverter.TryWriteBytes(lump.AsSpan(12), 21);
        BitConverter.TryWriteBytes(lump.AsSpan(16), 21);
        lump[20] = 0x01;
        lump[21] = 0x03;

        return BspVisibility.FromLump(lump);
    }

    /// <summary>A camera at a height, looking straight down at the split from above or straight up at it from below.</summary>
    /// <param name="z">The camera's height.</param>
    /// <returns>The camera.</returns>
    public static FreeCamera Camera(float z) => new() { Origin = (0f, 0f, z), Angles = (z > 0f ? 89f : -89f, 0f, 0f), Aspect = 16f / 9f };

    /// <summary>Writes one <c>dleaf_t</c>'s cluster, at 4, and an empty box at the origin.</summary>
    private static void Leaf(byte[] lump, int leaf, int cluster) =>
        BitConverter.TryWriteBytes(lump.AsSpan((leaf * 32) + 4), (short)cluster);
}
