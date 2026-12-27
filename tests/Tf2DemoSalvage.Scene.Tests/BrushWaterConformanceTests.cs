using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `GetPointContents` over a brush entity with `FSOLID_VOLUME_CONTENTS` (B1033): a `func_water_analog` (`func_movelinear.cpp:98-101`) is water where its
/// model stands, and dry around it.
/// </summary>
public sealed class BrushWaterConformanceTests
{
    private const int Water = 0x20, Volume = 0x20, Solid = 1, Slime = 0x10, Current = 0x40000;

    private int _tick;

    /// <summary>The model is water below its own z of 0, and stands at z 100, so the world has it below 100.</summary>
    [TestCase("CBaseEntity", Volume, 50f, Water)]
    [TestCase("CBaseEntity", Volume, 150f, 0)]
    [TestCase("CBaseDoor", Volume, 50f, Water)]
    [TestCase("CBaseEntity", 0, 50f, 0)]
    public void At_ABrushEntity_IsItsContentsWhereItStands(string className, int flags, float z, int expected) =>
        Contents(0, Table(className, flags, 100)).At(0f, 0f, z).ShouldBe(expected);

    /// <summary>Rock stays rock whatever stands in it; a current is water; and either gives way to the entity's own, slime here.</summary>
    [TestCase(Solid, 50f, Solid)]
    [TestCase(Slime | Current, 150f, Water)]
    [TestCase(Slime | Current, 50f, Slime)]
    [TestCase(Water, 50f, Slime)]
    [TestCase(Water, 150f, Water)]
    public void At_AWorldWithContents_IsAskedFirst(int world, float z, int expected) =>
        Contents(world, Table("CBaseEntity", Volume, 100), held: Slime).At(0f, 0f, z).ShouldBe(expected);

    /// <summary>It moves, and a later tick finds it where it went.</summary>
    [Test]
    public void At_AfterItRose_IsWaterHigher()
    {
        EntityStateTable table = Table("CBaseEntity", Volume, 100);
        BrushWater water = Contents(0, table);
        water.At(0f, 0f, 150f).ShouldBe(0, "the control");

        table.Apply(Entity(EntityUpdateType.Delta, Origin(200)));
        _tick++;

        water.At(0f, 0f, 150f).ShouldBe(Water);
    }

    [Test]
    public void At_WithNoMap_IsNothing() =>
        new BrushWater(static () => null, static () => null, static _ => null, static () => 0).At(0f, 0f, 0f).ShouldBe(0);

    private BrushWater Contents(int world, EntityStateTable table, int held = Water)
    {
        BspModel[] models = [new(default, default, default, 0, 0, 0), new(default, default, default, 1, 0, 0)];
        MapLevel level = new(null, null, models, new Dictionary<int, string>(), Tree(world, held), null, null, [], [], [], [], null, default);
        return new BrushWater(() => level, () => table, static _ => "*1", () => _tick);
    }

    /// <summary>Node 0, the world's: one leaf of its contents. Node 1, the model's: nothing above z 0 and its own below.</summary>
    private static BspLeafTree Tree(int world, int held)
    {
        byte[] plane = new byte[20];
        BinaryPrimitives.WriteSingleLittleEndian(plane.AsSpan(8), 1f);

        byte[] nodes = new byte[64];
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(4), -2);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(8), -2);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(36), -3);
        BinaryPrimitives.WriteInt32LittleEndian(nodes.AsSpan(40), -4);

        byte[] leaves = new byte[128];
        BinaryPrimitives.WriteInt32LittleEndian(leaves.AsSpan(32), world);
        BinaryPrimitives.WriteInt32LittleEndian(leaves.AsSpan(96), held);

        return BspLeafTree.FromLumps(nodes, plane, leaves);
    }

    private static EntityStateTable Table(string className, int flags, int z)
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, className);
        table.Apply(Entity(
            EntityUpdateType.Enter, [.. Origin(z), Property("DT_CollisionProperty", "m_usSolidFlags", SendPropType.Int, PropertyValue.FromInt(flags))]));
        return table;
    }

    private static DecodedEntity Entity(EntityUpdateType type, IEnumerable<DecodedProperty> properties) => new(60, 1, 60, type, [.. properties]);

    private static DecodedProperty[] Origin(int z) => [Property("DT_BaseEntity", "m_vecOrigin", SendPropType.Vector, PropertyValue.FromVector(0f, 0f, z))];

    private static DecodedProperty Property(string table, string name, SendPropType type, PropertyValue value) =>
        new(0, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
