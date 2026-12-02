using System;
using System.Buffers.Binary;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Content.Tests.Bsp;

/// <summary>
/// Walking the BSP tree to find the leaf a point is in.
/// </summary>
/// <remarks>
/// **Transcribed from <c>PointLeafnum</c>**, and the encoding is the part worth testing: a node's
/// child is either another node index or a leaf, and a leaf is stored as <c>-(leaf + 1)</c>. Read
/// as an index it walks off into the node array and answers with confidence.
///
/// Built by hand rather than from a map, because a real BSP cannot say which answer is right
/// without already trusting this code.
/// </remarks>
public sealed class BspLeafTreeTests
{
    [Test]
    public void LeafAt_APointInFrontOfThePlane_TakesTheFirstChild()
    {
        // One node splitting on z = 0, with leaf 3 above and leaf 7 below. Valve's comparison sends
        // "in front" - dot product greater than the distance - to child zero.
        BspLeafTree tree = OneSplit(above: 3, below: 7);

        tree.LeafAt(0f, 0f, 100f).ShouldBe(3);
    }

    [Test]
    public void LeafAt_APointBehindThePlane_TakesTheSecondChild()
    {
        BspLeafTree tree = OneSplit(above: 3, below: 7);

        tree.LeafAt(0f, 0f, -100f).ShouldBe(7);
    }

    [Test]
    public void LeafAt_APointExactlyOnThePlane_GoesBehindIt()
    {
        // **Valve's boundary, kept deliberately.** The comparison is "<= dist", so a point on the
        // plane takes the same side as one behind it. A model standing exactly on a floor plane is
        // not a rare case, and disagreeing here would light it from the wrong leaf.
        BspLeafTree tree = OneSplit(above: 3, below: 7);

        tree.LeafAt(0f, 0f, 0f).ShouldBe(7);
    }

    [Test]
    public void FromLumps_AMapWithNoTree_HasNoLeaves()
    {
        // Answering leaf zero would be worse than answering nothing: leaf zero is a real leaf with
        // real light, so a map with no tree would silently light everything from it.
        BspLeafTree tree = BspLeafTree.FromLumps(default, default);

        tree.IsEmpty.ShouldBeTrue();
        tree.LeafAt(0f, 0f, 0f).ShouldBe(-1);
    }

    /// <remarks>
    /// **The engine puts a renderable in EVERY leaf its bounds touch**, which is what
    /// `CClientLeafSystem::InsertIntoTree` walks the tree to do, and why
    /// `BuildRenderablesList` can iterate visible leaves and reach an entity that straddles two of
    /// them. A viewer testing only the entity's origin would cull anything whose middle sits in a
    /// leaf the camera cannot see while an end of it is in plain view (B254).
    ///
    /// So the straddling case below is the whole point; the two single-sided cases exist to prove
    /// the walk is not simply answering true.
    /// </remarks>
    [Test]
    public void TouchesAny_WithABoxOnOneSideOnly_ReachesThatLeafAlone()
    {
        BspLeafTree tree = OneSplit(above: 2, below: 0);

        bool[] wanted = [false, false, true];

        tree.TouchesAny(-8f, -8f, 10f, 8f, 8f, 20f, wanted).ShouldBeTrue("wholly above, leaf 2");
        tree.TouchesAny(-8f, -8f, -20f, 8f, 8f, -10f, wanted).ShouldBeFalse("wholly below, leaf 0");
    }

    [Test]
    public void TouchesAny_WithABoxAcrossThePlane_ReachesBothLeaves()
    {
        BspLeafTree tree = OneSplit(above: 2, below: 0);

        // Wanting ONLY the far-side leaf. A walk that descended one side would answer false for
        // whichever side it picked, and this box is in both.
        tree.TouchesAny(-8f, -8f, -10f, 8f, 8f, 10f, [false, false, true]).ShouldBeTrue();
        tree.TouchesAny(-8f, -8f, -10f, 8f, 8f, 10f, [true, false, false]).ShouldBeTrue();
    }

    /// <remarks>
    /// The control. Without it, an implementation that answered true unconditionally would pass
    /// every case above — "affected everything" and "affected the target" being indistinguishable
    /// with no bystander (`docs/memory/instrument-bugs-outnumber-decoder-bugs.md`).
    /// </remarks>
    [Test]
    public void TouchesAny_WithNoLeafWanted_IsFalse()
    {
        BspLeafTree tree = OneSplit(above: 2, below: 0);

        tree.TouchesAny(-8f, -8f, -10f, 8f, 8f, 10f, [false, false, false]).ShouldBeFalse();
    }

    /// <remarks>
    /// **The translucent render leaf is the NEAREST visible leaf the box touches** —
    /// <c>ComputeTranslucentRenderLeaf</c> (<c>clientleafsystem.cpp:1400</c>, *"choose the leaf that is closest to
    /// the camera"*). A rank is a leaf's place in the front-to-back list, so the answer is the smallest rank reached
    /// (B426).
    /// </remarks>
    [Test]
    public void NearestRank_WithABoxAcrossThePlane_IsTheSmallerRankOfTheTwo()
    {
        BspLeafTree tree = OneSplit(above: 2, below: 0);

        tree.NearestRank(-8f, -8f, -10f, 8f, 8f, 10f, [4, -1, 1]).ShouldBe(1);
        tree.NearestRank(-8f, -8f, -10f, 8f, 8f, 10f, [0, -1, 1]).ShouldBe(0);
    }

    [Test]
    public void NearestRank_WithABoxOnOneSideOnly_IsThatLeafsRank()
    {
        BspLeafTree tree = OneSplit(above: 2, below: 0);

        tree.NearestRank(-8f, -8f, 10f, 8f, 8f, 20f, [0, -1, 3]).ShouldBe(3, "wholly above, leaf 2");
        tree.NearestRank(-8f, -8f, 10f, 8f, 8f, 20f, [0, -1, -1]).ShouldBe(-1, "leaf 2 is not in the list");
    }

    /// <summary>A tree of one node splitting on the z = 0 plane.</summary>
    private static BspLeafTree OneSplit(int above, int below, int solidLeaf = -1)
    {
        byte[] plane = new byte[20];

        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(8), 1f);
        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(12), 0f);

        byte[] node = new byte[32];

        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(0), 0);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(4), -above - 1);
        BinaryPrimitives.WriteInt32LittleEndian(node.AsSpan(8), -below - 1);

        if (solidLeaf < 0)
        {
            return BspLeafTree.FromLumps(node, plane);
        }

        // Two leaves, thirty-two bytes each, with CONTENTS_SOLID on the one named.
        byte[] leaves = new byte[128];

        BinaryPrimitives.WriteInt32LittleEndian(leaves.AsSpan(solidLeaf * 32), 1);

        return BspLeafTree.FromLumps(node, plane, leaves);
    }
}
