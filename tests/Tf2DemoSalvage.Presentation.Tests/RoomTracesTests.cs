using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>What the room's walk is told of a level (B1020), over a wall whose face is the plane x = 0 and which has no end behind.</summary>
[TestFixture]
public sealed class RoomTracesTests
{
    private const int Solid = 0x1;
    private const int Window = 0x2;
    private const int WaterContents = 0x20;
    private const int Slime = 0x10;

    /// <summary>The first cast meets solid brushes alone; the second windows too.</summary>
    [TestCase(Solid, false, true)]
    [TestCase(Solid, true, true)]
    [TestCase(Window, false, false)]
    [TestCase(Window, true, true)]
    public void Of_AWall_StopsWhatItsContentsStop(int contents, bool props, bool stops)
    {
        RoomHit met = Trace(Level(contents), props);

        met.Hit.ShouldBe(stops);
        met.Fraction.ShouldBe(stops ? 0.5f : 1f, 0.001f);
        met.Solid.ShouldBeFalse();
    }

    [TestCase(SurfaceProperties.None, false)]
    [TestCase(SurfaceProperties.Sky, true)]
    public void Of_ASkyFace_SaysSky(SurfaceProperties flags, bool sky) => Trace(Level(Solid, flags), props: false).Sky.ShouldBe(sky);

    /// <summary>A surface that says nothing gives half back.</summary>
    [Test]
    public void Of_AWallOfNoSurface_GivesHalfBack() => Trace(Level(Solid), props: false).Reflectivity.ShouldBe(0.5f);

    /// <summary>No one's own eyes, so what the view stands in: `MASK_WATER`, which slime is of too.</summary>
    [TestCase(-10f, WaterContents, true)]
    [TestCase(-10f, Slime, true)]
    [TestCase(-10f, Solid, false)]
    [TestCase(10f, WaterContents, false)]
    public void Underwater_AFreeCamera_IsWhatItStandsIn(float x, int contents, bool under) =>
        RoomTraces.Underwater(new Vector3(x, 0f, 0f), null, Level(contents), new ClientEntityList(static _ => false)).ShouldBe(under);

    [Test]
    public void Underwater_WithNoLevel_IsNot() => RoomTraces.Underwater(default, null, null, new ClientEntityList(static _ => false)).ShouldBeFalse();

    /// <summary>A brush entity's water is water to the ears too (B1033): here the map's model 1 is the world's own tree, moved 100 along x.</summary>
    [TestCase(90f, true)]
    [TestCase(110f, false)]
    public void Underwater_AFreeCameraInABrushsWater_Is(float x, bool under)
    {
        MapLevel level = Level(WaterContents);
        ClientEntityList list = new(static _ => false);
        ClientEntity pool = list.Create(60);
        pool.IsDormant = false;
        pool.ModelPath = "*1";
        pool.LoadedModelPath = "*1";
        pool.Origin[0] = 100f;
        pool.Collision = new SceneCollision(6, 0x20, 0) { Maxs = (8f, 8f, 8f) };

        RoomTraces.Underwater(new Vector3(x, 0f, 0f), null, level with { BrushModels = [new(default, default, default, 0, 0, 0), new(default, default, default, 0, 0, 0)] }, list)
            .ShouldBe(under);
    }

    private static RoomHit Trace(MapLevel level, bool props) =>
        RoomTraces.Of(level, null, new VphysicsSurfaceProps([]))(new Vector3(100f, 0f, 0f), new Vector3(-100f, 0f, 0f), props);

    /// <summary>Everything at x ≥ 0 is an empty leaf; behind it a leaf and a brush of these contents.</summary>
    internal static MapLevel Level(int contents, SurfaceProperties flags = SurfaceProperties.None)
    {
        byte[] planes = new byte[40];
        BinaryPrimitives.WriteSingleLittleEndian(planes, 1f);
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan(20), -1f);
        BinaryPrimitives.WriteSingleLittleEndian(planes.AsSpan(32), 5000f);

        byte[] nodes = new byte[32];
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(4), -1);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(8), -2);

        byte[] leaves = new byte[64];
        BinaryPrimitives.WriteInt32LittleEndian(leaves.AsSpan(32), contents);
        BinaryPrimitives.WriteUInt16LittleEndian(leaves.AsSpan(32 + 26), 1);

        byte[] brushes = new byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(4), 2);
        BinaryPrimitives.WriteInt32LittleEndian(brushes.AsSpan(8), contents);

        byte[] sides = new byte[16];
        BinaryPrimitives.WriteUInt16LittleEndian(sides.AsSpan(8), 1);

        // Both sides' one texinfo.
        byte[] texinfo = new byte[72];
        BinaryPrimitives.WriteInt32LittleEndian(texinfo.AsSpan(64), (int)flags);

        return new MapLevel(
            null, null, null, new Dictionary<int, string>(),
            BspLeafTree.FromCollisionLumps(nodes, planes, leaves, new byte[2], brushes, sides, texinfo),
            null, null, [], [], [], [], null, new VertexNormals([], []))
        {
            Texinfo = [new BspTexinfo(flags, 0)],
        };
    }
}
