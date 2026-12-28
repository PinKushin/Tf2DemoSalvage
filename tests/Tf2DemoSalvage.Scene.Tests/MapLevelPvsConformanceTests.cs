using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`IsRenderableInPVS` (`clientleafsystem.cpp:843-853`) over a map of two rooms, one above the other (B990).</summary>
public sealed class MapLevelPvsConformanceTests
{
    private static readonly Vector3 Above = new(0f, 0f, 50f), Below = new(0f, 0f, -50f);

    /// <summary>The upper room, cluster 0, sees itself alone; the lower, cluster 1, sees both.</summary>
    [TestCase(50f, 10f, 20f, true)]
    [TestCase(50f, -20f, -10f, false)]
    [TestCase(50f, -20f, 20f, true, Description = "a box in both rooms")]
    [TestCase(-50f, 10f, 20f, true)]
    [TestCase(-50f, 200f, 220f, false, Description = "a box in no leaf")]
    public void BoxInPvs_FromARoom_IsWhatItsClusterSees(float eye, float bottom, float top, bool seen) =>
        TwoRooms(clusters: 2).BoxInPvs(new Vector3(0f, 0f, eye), new Vector3(-10f, -10f, bottom), new Vector3(10f, 10f, top)).ShouldBe(seen);

    /// <summary>No visibility in the map, or an eye in no cluster: everything may be seen.</summary>
    [Test]
    public void BoxInPvs_WithNoVisibilityOrFromOutside_IsAlwaysSeen()
    {
        TwoRooms(clusters: 0).BoxInPvs(Above, Below - Vector3.One, Below + Vector3.One).ShouldBeTrue();
        TwoRooms(clusters: 2, upper: -1).BoxInPvs(Above, Below - Vector3.One, Below + Vector3.One).ShouldBeTrue();
    }

    private static MapLevel TwoRooms(int clusters, int upper = 0)
    {
        byte[] leaves = new byte[32 * 3];

        Leaf(leaves.AsSpan(32), upper, 0, 100);
        Leaf(leaves.AsSpan(64), 1, -100, 0);

        byte[] plane = new byte[20];
        BitConverter.TryWriteBytes(plane.AsSpan(8), 1f);

        // `-leaf - 1` names a leaf.
        byte[] node = new byte[32];
        BitConverter.TryWriteBytes(node.AsSpan(4), -2);
        BitConverter.TryWriteBytes(node.AsSpan(8), -3);
        Box(node.AsSpan(12), -100, 100);

        return new MapLevel(
            null, null, null, new Dictionary<int, string>(), BspLeafTree.FromLumps(node, plane, leaves), clusters == 0 ? BspVisibility.None : UpperSeesItselfAlone(),
            null, [], [], [], [], null, new VertexNormals([], []));
    }

    private static void Leaf(Span<byte> leaf, int cluster, short bottom, short top)
    {
        BitConverter.TryWriteBytes(leaf[4..], (short)cluster);
        Box(leaf[8..], bottom, top);
    }

    private static void Box(Span<byte> at, short bottom, short top)
    {
        ReadOnlySpan<short> box = [-100, -100, bottom, 100, 100, top];

        for (int each = 0; each < box.Length; each++)
        {
            BitConverter.TryWriteBytes(at[(each * 2)..], box[each]);
        }
    }

    /// <summary>`dvis_t`: how many clusters, each one's two offsets, and a byte a row: 1 for the first, 3 for the second.</summary>
    private static BspVisibility UpperSeesItselfAlone()
    {
        byte[] lump = new byte[22];
        ReadOnlySpan<int> head = [2, 20, 20, 21, 21];

        for (int each = 0; each < head.Length; each++)
        {
            BitConverter.TryWriteBytes(lump.AsSpan(each * 4), head[each]);
        }

        (lump[20], lump[21]) = (1, 3);
        return BspVisibility.FromLump(lump);
    }
}
