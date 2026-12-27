using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// `GetPointContents` over a brush entity with `FSOLID_VOLUME_CONTENTS` (B1033): a `func_water_analog` (`func_movelinear.cpp:98-101`) is water where its
/// model stands, and dry around it. Whoever asks gets the answer of the client's own entities: a flame, a bullet, the prediction, and a copy of the client.
/// </summary>
public sealed class BrushWaterConformanceTests
{
    private const int Water = 0x20, Volume = 0x20, NotSolid = 4, Solid = 1, Slime = 0x10, Current = 0x40000, Subject = 60, Train = 61;

    private static readonly SceneCollision Holding = new(6, Volume, 0) { Maxs = (8f, 8f, 8f) };

    /// <summary>The model is water below its own z of 0, and stands at z 100, so the world has it below 100.</summary>
    [TestCase(Volume, 50f, Water)]
    [TestCase(Volume, 150f, 0)]
    [TestCase(0, 50f, 0)]
    [TestCase(Volume | NotSolid, 50f, 0)]
    public void Now_ABrushEntity_IsItsContentsWhereItStands(int flags, float z, int expected)
    {
        ClientEntityList list = new(static _ => false);
        Pool(list, 100f).Collision = Holding with { SolidFlags = flags };

        At(list, z).ShouldBe(expected);
    }

    /// <summary>Rock stays rock whatever stands in it; a current is water in place of the world's own; and either gives way to the entity's, slime here.</summary>
    [TestCase(Solid, 50f, Solid)]
    [TestCase(Slime | Current, 150f, Water)]
    [TestCase(Slime | Current, 50f, Slime)]
    [TestCase(Water, 50f, Slime)]
    [TestCase(Water, 150f, Water)]
    public void Now_AWorldWithContents_IsAskedFirst(int world, float z, int expected)
    {
        ClientEntityList list = new(static _ => false);
        Pool(list, 100f);

        At(list, z, Level(world, held: Slime)).ShouldBe(expected);
    }

    /// <summary>A dormant entity is on no list of the partition (`c_baseentity.cpp:2116-2127`).</summary>
    [TestCase(false, Water)]
    [TestCase(true, 0)]
    public void Now_ADormantEntity_HoldsNothing(bool dormant, int expected)
    {
        ClientEntityList list = new(static _ => false);
        Pool(list, 100f).IsDormant = dormant;

        At(list, 50f).ShouldBe(expected);
    }

    /// <summary>Hung 100 above a train that has rolled over, at z 0: its water is upside down, above z -100.</summary>
    [TestCase(-50f, Water)]
    [TestCase(-150f, 0)]
    public void Now_AnEntityOnATurnedTrain_IsTurnedWithIt(float z, int expected)
    {
        ClientEntityList list = new(static _ => false);
        ClientEntity train = list.Create(Train);
        train.IsDormant = false;
        train.Angles[2] = 180f;
        Pool(list, 100f).MoveParent = train;

        At(list, z).ShouldBe(expected);
    }

    /// <summary>A checkpoint's copy shares what asks and has entities of its own, so its water stays where it was when the client's has risen.</summary>
    [Test]
    public void PointContents_OfACopy_AsksTheCopysOwnEntities()
    {
        MapLevel level = Level(0, Water);
        ClientEntityList list = new(static _ => false) { PointContents = entities => BrushWater.Now(level, entities) };
        Pool(list, 100f);
        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>(), null, out _);

        list.Get(Subject)!.Origin[2] = 200f;

        (list.Water()(new(0f, 0f, 150f)), copy.Water()(new(0f, 0f, 150f)), copy.Water()(new(0f, 0f, 50f))).ShouldBe((true, false, true));
    }

    [Test]
    public void Now_WithNoMap_IsNothing() => BrushWater.Now(null, new ClientEntityList(static _ => false)).ShouldBeNull();

    /// <summary>`FireBullet` (`tf_player_shared.cpp:10513`): a shot along x at z 40 enters the water that begins at x 150, a pool on its side.</summary>
    [TestCase(Volume, 150f)]
    [TestCase(0, null)]
    public void ABullet_IntoABrushsWater_SplashesWhereItBegins(int flags, float? entered)
    {
        ShotImpact impact = ClientShotsPlayerConformanceTests.FiredIn(Level(0, Water), list =>
        {
            ClientEntity pool = Pool(list, 0f);
            pool.Origin[0] = 150f;
            pool.Angles[0] = -90f;
            pool.Collision = Holding with { SolidFlags = flags };
        }).ShouldHaveSingleItem();

        impact.End.X.ShouldBeGreaterThan(150f, "the control: the man stands in it");

        if (entered is { } x)
        {
            impact.WaterEntry.ShouldNotBeNull().X.ShouldBe(x, 0.01f);
        }
        else
        {
            impact.WaterEntry.ShouldBeNull();
        }
    }

    /// <summary>
    /// `CheckWater`: two commands with no input. In the air he falls 800 × 0.015 a tick, 24; under a brush's water he sinks (`WaterMove`): wished 60 × 0.8,
    /// 48 × 10 × 0.015 a tick, 7.2, then 7.2 less its friction of 4 × 0.015 and 7.2 more.
    /// </summary>
    [TestCase(Volume, -13.968f)]
    [TestCase(0, -24f)]
    public void FrameThrough_InABrushsWater_Sinks(int flags, float expected)
    {
        CommandBuffer input = new();
        input.ReadPacket(100, 5);
        input.ReadUserCmd(Command(101, 6));
        input.ReadUserCmd(Command(102, 7));
        ClientEntityList list = new(static _ => false) { Input = input, LocalPlayer = 1 };
        ClientEntity recorder = list.Create(1);
        recorder.IsPlayer = true;
        recorder.NetworkOrigin[2] = 1000f;
        recorder.Team = 2;
        recorder.PlayerClass = 1;
        recorder.MaxSpeed = 400f;
        recorder.ViewOffsetZ = 65f;
        Pool(list, 5000f).Collision = Holding with { SolidFlags = flags };
        MapLevel level = Level(0, Water);

        PredictedFrame frame = new RecorderPrediction(() => level).FrameThrough(102, input, list).ShouldNotBeNull();

        frame.Commands[^1].Velocity.Z.ShouldBe(expected, 0.001f);
    }

    private static RecordedUserCommand Command(int tick, int sequence) =>
        new(tick, sequence, new UserCommand(sequence, tick, 0f, 0f, 0f, 0f, 0f, 0f, 0, 0, 0, 0, 0, 0, 0));

    private static int At(ClientEntityList list, float z, MapLevel? level = null) =>
        BrushWater.Now(level ?? Level(0, Water), list).ShouldNotBeNull()(0f, 0f, z);

    /// <summary>A `func_water_analog` of the map's model 1.</summary>
    private static ClientEntity Pool(ClientEntityList list, float z)
    {
        ClientEntity entity = list.Create(Subject);
        entity.IsDormant = false;
        entity.ClassName = "CBaseEntity";
        entity.ModelPath = "*1";
        entity.LoadedModelPath = "*1";
        entity.Collision = Holding;
        entity.Origin[2] = z;
        return entity;
    }

    private static MapLevel Level(int world, int held)
    {
        BspModel[] models = [new(default, default, default, 0, 0, 0), new(default, default, default, 1, 0, 0)];
        return new MapLevel(null, null, models, new Dictionary<int, string>(), Tree(world, held), null, null, [], [], [], [], null, new([], []));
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
}
