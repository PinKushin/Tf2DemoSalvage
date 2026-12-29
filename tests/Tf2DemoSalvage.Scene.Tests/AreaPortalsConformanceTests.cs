using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The engine's walk through area portals (B1214), read in disassembly: <see cref="AreaPortals"/> names the functions.
/// </summary>
/// <remarks>
/// Three rooms in a row along x, each an area: 1 to x = 0, 2 to x = 1000, 3 past it. A doorway a hundred units square joins 1 and 2 (portal 1), one of
/// two hundred joins 2 and 3 (portal 2), and a slit in the first wall joins 1 and 2 again (portal 4). The eye is a hundred units before the first
/// doorway, looking along x, 90 degrees each way: slopes of -1 to 1 are in view, and of the second room those to 0.5 are seen through the doorway.
/// </remarks>
public sealed class AreaPortalsConformanceTests
{
    private const int First = 1 << 1;
    private const int Second = 1 << 2;
    private const int Slit = 1 << 4;
    private const int AllAreas = 0b1110;

    private static readonly FreeCamera Eye = At(-100f, 0f);

    private static FreeCamera At(float x, float z) => new() { Origin = (x, 0f, z), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f };

    private static AreaState State(int areas, int portals) => AreaState.Of(at => at == 0 ? areas : 0, at => at == 0 ? portals : 0);

    /// <summary>A small box in the second room at a slope from the eye: 600 units on.</summary>
    [TestCase(0f, false)]
    [TestCase(0.45f, false)]
    [TestCase(-0.45f, false)]
    [TestCase(0.55f, true)]
    [TestCase(-0.55f, true)]
    public void Clip_ABoxBehindADoorway_IsSeenByTheDoorwaysPartOfTheScreen(float slope, bool culled)
    {
        ViewFrustum view = Rooms().Clip(Eye, State(AllAreas, First | Second));

        CullsAt(view, 2, 500f, slope, 0f).ShouldBe(culled, "across");
        CullsAt(view, 2, 500f, 0f, slope).ShouldBe(culled, "up");
        CullsAt(view, 1, 500f, slope, slope).ShouldBeFalse("the control: the eye's own room has the whole screen");
        CullsAt(view, -1, 500f, slope, slope).ShouldBeFalse("a box in two rooms goes by the whole view");
    }

    /// <summary>The third room is seen through both doorways: the second's sides are at 100 over 1,100.</summary>
    [TestCase(0.08f, false)]
    [TestCase(0.11f, true)]
    public void Clip_ARoomBehindTwoDoorways_HasWhatIsLeftOfBoth(float slope, bool culled) =>
        CullsAt(Rooms().Clip(Eye, State(AllAreas, First | Second)), 3, 1500f, slope, 0f).ShouldBe(culled);

    /// <summary>
    /// What stops the walk: the portal's bit, the bit of the area behind. The world of a room that is not reached is not walked; a box in it goes by
    /// the whole view, as `DoesBoxTouchAreaFrustum` has it, and is not drawn since no leaf of its is listed.
    /// </summary>
    [TestCase(AllAreas, First | Second, false)]
    [TestCase(AllAreas, First, true)]
    [TestCase(AllAreas, Second, true)]
    [TestCase(0b0110, First | Second, true)]
    [TestCase(0b1010, First | Second, true)]
    [TestCase(0b1100, First | Second, false, Description = "his own area's bit is not asked")]
    public void Clip_AShutPortalOrAnAreaNotJoined_IsWhereTheWalkEnds(int areas, int portals, bool ends)
    {
        ViewFrustum view = Rooms().Clip(Eye, State(areas, portals));

        view.CullWorld(3, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBe(ends);
        view.CullRenderable(3, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBeFalse();
        view.CullWorld(-1, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBeFalse("a node of several areas goes by the whole view");
        view.CullWorld(0, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBeFalse("and so does area 0");
    }

    /// <summary>
    /// Within a tenth of a unit of a doorway's plane it is the whole screen and the opening is not asked: here three hundred units beside it.
    /// </summary>
    [TestCase(-0.05f, false)]
    [TestCase(-0.5f, true)]
    public void Clip_AnEyeAtADoorwaysPlane_HasTheWholeScreen(float x, bool culled)
    {
        FreeCamera beside = new() { Origin = (x, 300f, 0f), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f };

        Rooms().Clip(beside, State(AllAreas, First)).CullWorld(2, (500f, 290f, -10f), (510f, 310f, 10f)).ShouldBe(culled);
    }

    /// <summary>Two ways into a room are one rectangle round both, what is between them too.</summary>
    [TestCase(First, 0.55f, true)]
    [TestCase(First | Slit, 0.55f, false)]
    [TestCase(First | Slit, 0.75f, false)]
    [TestCase(First | Slit, 0.85f, true)]
    public void Clip_ARoomWithTwoDoorways_HasOneRectangleRoundThem(int portals, float slope, bool culled) =>
        CullsAt(Rooms().Clip(Eye, State(AllAreas, portals)), 2, 500f, slope, 0f).ShouldBe(culled);

    /// <summary>The whole view, areas not asked: no bits (a SourceTV demo, a free camera, none yet), an eye in the solid leaf, a map without areas.</summary>
    [Test]
    public void Clip_WithNothingToGoBy_IsTheWholeView()
    {
        AreaState shut = State(0, 0);

        Rooms().Clip(Eye, null).CullWorld(3, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBeFalse("no bits");
        Rooms().Clip(At(2500f, 0f), shut).CullWorld(1, (2600f, -10f, -10f), (2700f, 10f, 10f)).ShouldBeFalse("in the solid");
        Rooms(BspLeafTree.ContentsSolid | 0x20).Clip(At(2500f, 0f), shut).CullWorld(1, (2600f, -10f, -10f), (2700f, 10f, 10f))
            .ShouldBeFalse("solid is a bit (`0x180116ff9`)");
        new AreaPortals(BspAreas.None, Tree()).Clip(Eye, shut).CullWorld(3, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBeFalse("no areas");
        Rooms().Clip(Eye, shut).CullWorld(3, (1400f, -10f, -10f), (1500f, 10f, 10f)).ShouldBeTrue("the control");
    }

    /// <summary>
    /// Sixteen areas that all join each other have more ways through them than can be walked: the view is the whole one, where five are walked. A map
    /// is a stranger's file; ours, not the engine's.
    /// </summary>
    [TestCase(5, true)]
    [TestCase(16, false)]
    [CancelAfter(20_000)]
    public void Clip_AreasThatAllJoinEachOther_EndsAndIsTheWholeView(int count, bool walked)
    {
        BspAreas areas = new(
        [
            .. Enumerable.Range(0, count).Select(area => (IReadOnlyList<BspAreaPortal>)
            [
                .. Enumerable.Range(0, count).Where(other => other != area).Select(static other => new BspAreaPortal(1, other, (1f, 0f, 0f), -100f, [], 0)),
            ]),
            [],
        ]);

        new AreaPortals(areas, Tree()).Clip(Eye, AreaState.Of(static _ => 0xFF, static _ => 0xFF))
            .CullWorld(count, (500f, -10f, -10f), (510f, 10f, 10f)).ShouldBe(walked);
    }

    /// <summary>A reflection's eye is under the water, and the doorway is there mirrored in it: `m_pReflectionWaterHeight` (`viewrender.cpp:5427`).</summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Clip_AMirroredCamera_SeesTheMirroredDoorway(bool mirrored, bool culled) =>
        Rooms().Clip(At(-100f, -200f), State(AllAreas, First), mirrored ? -100f : null)
            .CullWorld(2, (500f, -10f, -210f), (510f, 10f, -190f)).ShouldBe(culled);

    /// <summary>
    /// A reflection's walk starts in the water's leaf (`viewrender.cpp:6009`), as the mirrored eye is under the ground: here the eye is in the solid,
    /// where the view is whole without it, and the walk from the third room does not reach the first.
    /// </summary>
    [TestCase(-1, false)]
    [TestCase(3, true)]
    public void Clip_FromALeafThatIsNamed_StartsInItsArea(int leaf, bool culled) =>
        Rooms().Clip(At(2500f, 0f), State(AllAreas, 0), waterHeight: null, leaf)
            .CullWorld(1, (2600f, -10f, -10f), (2700f, 10f, 10f)).ShouldBe(culled);

    /// <summary>A doorway seen from behind its plane, by more than a tenth of a unit, is no way: the walk is from the first room, the eye past its wall.</summary>
    [TestCase(0.05f, false)]
    [TestCase(0.5f, true)]
    public void Clip_AnEyeBehindADoorwaysPlane_DoesNotPassIt(float x, bool culled) =>
        Rooms().Clip(At(x, 0f), State(AllAreas, First), waterHeight: null, fromLeaf: 1)
            .CullWorld(2, (500f, -10f, -10f), (510f, 10f, 10f)).ShouldBe(culled);

    /// <summary>
    /// A doorway half behind the eye is cut by the view's side before it is put on the screen: from 20 before it, turned 60 degrees to the left, it
    /// runs from 0.14 left of the middle to the right edge.
    /// </summary>
    [TestCase(0.5f, false)]
    [TestCase(-0.3f, true)]
    public void Clip_ADoorwayPartlyBehindTheEye_IsCutByTheViewsSide(float slope, bool culled)
    {
        FreeCamera turned = new() { Origin = (-20f, 0f, 0f), Angles = (0f, 60f, 0f), FieldOfView = 90f, Aspect = 1f };
        float x = -20f + (200f * (0.5f + (slope * 0.8660254f)));
        float y = 200f * (0.8660254f - (slope * 0.5f));

        Rooms().Clip(turned, State(AllAreas, First)).CullWorld(2, (x - 2f, y - 2f, -2f), (x + 2f, y + 2f, 2f)).ShouldBe(culled);
    }

    /// <summary>
    /// The mirrored opening is given as many corners as the clipped one had (`0x180115da7`, `0x1801164d2`). Rolled 45 degrees, the eye sees one
    /// corner of the doorway, a triangle; so the mirrored one is its first three corners, and the one that would be in view is the fourth.
    /// </summary>
    [TestCase(-0.1f, false)]
    [TestCase(0.1f, true)]
    public void Clip_AMirroredDoorway_HasAsManyCornersAsTheClippedOne(float up, bool culled)
    {
        FreeCamera rolled = new() { Origin = (-100f, -160f, 60f), Angles = (0f, 0f, 45f), FieldOfView = 90f, Aspect = 1f };
        float z = 60f + (600f * up);

        Rooms().Clip(rolled, State(AllAreas, First), waterHeight: 60f).CullWorld(2, (500f, 559f, z - 1f), (501f, 561f, z + 1f)).ShouldBe(culled);
    }

    /// <summary>The world's walk: a room is listed while a way leads to it.</summary>
    [TestCase(First | Second, new[] { 1, 2, 3 })]
    [TestCase(First, new[] { 1, 2 })]
    [TestCase(0, new[] { 1 })]
    public void From_ThroughOpenAndShutPortals_ListsTheRoomsReached(int portals, int[] rooms) =>
        new ViewLeaves(Tree(), BspVisibility.None, skyArea: -1, Rooms())
            .From(Eye, State(AllAreas, portals)).Views.MainLeaves.ShouldBe(rooms);

    /// <summary>What draws in the leaves asks by the one area it is in, and by the whole view where it reaches into two.</summary>
    [TestCase(500f, 0)]
    [TestCase(-10f, 1)]
    public void BuildRenderablesList_ABoxBesideTheDoorway_IsLeftOutOfItsRoomAlone(float fromX, int drawn)
    {
        BspLeafTree tree = Tree();
        ClientLeafSystem system = new(tree.LeafCount, tree.EnumerateLeavesInBox, tree.AreaOf);
        system.AddRenderable((fromX, 340f, 0f, 520f, 360f, 10f));
        system.PreRender();
        CollatedRenderables into = new();

        system.BuildRenderablesList([1, 2, 3], Rooms().Clip(Eye, State(AllAreas, First | Second)), static _ => LeafRenderGroup.Opaque, into);

        into.Collated.Count.ShouldBe(drawn);
    }

    /// <summary>A map is a stranger's file: what names a portal, a corner, a plane or an area that is not there is refused.</summary>
    [TestCase(0, 8, 9, Description = "an area's portals")]
    [TestCase(1, 2, 4, Description = "the area behind")]
    [TestCase(1, 6, 99, Description = "corners")]
    [TestCase(1, 8, 99, Description = "a plane")]
    public void FromLumps_ANumberPastWhatThereIs_IsRefused(int lump, int offset, int value)
    {
        byte[][] lumps = Lumps();
        lumps[lump][offset] = (byte)value;

        Should.Throw<InvalidDataException>(() => BspAreas.FromLumps(lumps[0], lumps[1], lumps[2], lumps[3]));
    }

    /// <summary>`MAX_MAP_AREAS` and `MAX_MAP_AREAPORTALS` (`bspfile.h:70`, `:72`): a small file cannot ask for more than those hold.</summary>
    [TestCase(256, 1024, false)]
    [TestCase(257, 0, true)]
    [TestCase(1, 1025, true)]
    public void FromLumps_MoreThanAMapMayHave_IsRefused(int areas, int portals, bool refused)
    {
        void Read() => BspAreas.FromLumps(new byte[8 * areas], new byte[12 * portals], new byte[12], new byte[20]);

        if (refused)
        {
            Should.Throw<InvalidDataException>(Read);
            return;
        }

        Should.NotThrow(Read);
    }

    /// <summary>An opening of more corners than the engine takes is its first 32 (`0x180115d99`).</summary>
    [Test]
    public void FromLumps_AnOpeningOfFortyCorners_IsItsFirst32()
    {
        byte[] portal = new byte[12];
        portal[6] = 40;

        BspAreaPortal read = BspAreas.FromLumps(new byte[] { 1, 0, 0, 0, 0, 0, 0, 0 }, portal, new byte[12 * 40], new byte[20]).Portals[0][0];

        (read.CornerCount, read.Corners.Count).ShouldBe((32, 32));
    }

    private static bool CullsAt(ViewFrustum view, int area, float x, float across, float up)
    {
        float depth = x + 100f;

        return view.CullRenderable(
            area, (x, (across * depth) - 1f, (up * depth) - 1f), (x + 1f, (across * depth) + 1f, (up * depth) + 1f));
    }

    private static AreaPortals Rooms(int solid = BspLeafTree.ContentsSolid)
    {
        byte[][] lumps = Lumps();

        return new(BspAreas.FromLumps(lumps[0], lumps[1], lumps[2], lumps[3]), Tree(solid));
    }

    /// <summary>`LUMP_AREAS`, `LUMP_AREAPORTALS`, `LUMP_CLIPPORTALVERTS`, `LUMP_PLANES`.</summary>
    private static byte[][] Lumps()
    {
        MemoryStream areas = new(), portals = new(), corners = new(), planes = new();
        BinaryWriter writer = new(areas);

        foreach (int number in (int[])[0, 0, 2, 0, 3, 2, 1, 5])
        {
            writer.Write(number);
        }

        // Each side's plane faces the room it is in: 0 and 1 the first wall's, 2 and 3 the second's.
        Plane(-1f, 0f);
        Plane(1f, 0f);
        Plane(-1f, -1000f);
        Plane(1f, 1000f);
        Square(0f, -50f, 50f, 50f);
        Square(0f, 60f, 80f, 50f);
        Square(1000f, -100f, 100f, 100f);

        Portal(1, 2, 0, 0);
        Portal(4, 2, 4, 0);
        Portal(1, 1, 0, 1);
        Portal(4, 1, 4, 1);
        Portal(2, 3, 8, 2);
        Portal(2, 2, 8, 3);

        return [areas.ToArray(), portals.ToArray(), corners.ToArray(), planes.ToArray()];

        void Plane(float x, float distance)
        {
            foreach (float number in (float[])[x, 0f, 0f, distance, 0f])
            {
                planes.Write(BitConverter.GetBytes(number));
            }
        }

        void Square(float x, float left, float right, float half)
        {
            foreach ((float y, float z) in ((float, float)[])[(left, -half), (right, -half), (right, half), (left, half)])
            {
                corners.Write(BitConverter.GetBytes(x));
                corners.Write(BitConverter.GetBytes(y));
                corners.Write(BitConverter.GetBytes(z));
            }
        }

        void Portal(ushort key, ushort other, ushort first, int plane)
        {
            foreach (ushort number in (ushort[])[key, other, first, 4])
            {
                portals.Write(BitConverter.GetBytes(number));
            }

            portals.Write(BitConverter.GetBytes(plane));
        }
    }

    /// <summary>The three rooms' leaves, 1 to 3, and leaf 0, the solid past x = 2000.</summary>
    private static BspLeafTree Tree(int solid = BspLeafTree.ContentsSolid)
    {
        byte[] leaves = new byte[32 * 4];
        BitConverter.TryWriteBytes(leaves.AsSpan(0), solid);
        BitConverter.TryWriteBytes(leaves.AsSpan(4), (short)-1);

        for (int room = 1; room <= 3; room++)
        {
            Span<byte> leaf = leaves.AsSpan(32 * room);
            BitConverter.TryWriteBytes(leaf[4..], (short)(room - 1));
            BitConverter.TryWriteBytes(leaf[6..], (short)room);
            Box(leaf[8..], (short)((room - 2) * 1000), (short)((room - 1) * 1000));
        }

        byte[] planes = new byte[20 * 3];
        byte[] nodes = new byte[32 * 3];

        for (int at = 0; at < 3; at++)
        {
            BitConverter.TryWriteBytes(planes.AsSpan(20 * at), 1f);
            BitConverter.TryWriteBytes(planes.AsSpan((20 * at) + 12), at * 1000f);

            Span<byte> node = nodes.AsSpan(32 * at);
            BitConverter.TryWriteBytes(node, at);
            BitConverter.TryWriteBytes(node[4..], at < 2 ? at + 1 : -1);
            BitConverter.TryWriteBytes(node[8..], -(at + 1) - 1);
            Box(node[12..], -1000, 3000);
            BitConverter.TryWriteBytes(node[28..], (short)-1);
        }

        return BspLeafTree.FromLumps(nodes, planes, leaves);

        static void Box(Span<byte> into, short fromX, short toX)
        {
            foreach ((int at, short value) in ((int, short)[])[(0, fromX), (2, -500), (4, -500), (6, toX), (8, 500), (10, 500)])
            {
                BitConverter.TryWriteBytes(into[at..], value);
            }
        }
    }
}
