using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_Func_Dust` (`c_func_dust.cpp:88-244`), from the packet to its motes a frame on (B990); the engine is quoted in <see cref="ClientFuncDust"/>.</summary>
public sealed class ClientFuncDustConformanceTests
{
    private const int Volume = 40;
    private const int On = 1, ScaleMotes = 2, Frozen = 4;
    private static readonly ClientFrameClock Clock = new(10f, 0.1f, 10f);

    /// <summary>
    /// The first mote is due at once and the next a tenth of a second later (`TimedEvent`, `timedevent.h:32-63`); a frame counts for a tenth at most
    /// (`c_func_dust.cpp:189`).
    /// </summary>
    [Test]
    public void Think_TenASecond_MakesOneAtOnceThenOneEachTenth()
    {
        ClientEntityList list = Made(rate: 10);

        list.PerformThinkFunctions(10f, 0.0625f);
        Dust(list).Motes.Count.ShouldBe(1);
        list.PerformThinkFunctions(10f, 0.03125f);
        Dust(list).Motes.Count.ShouldBe(1, "0.09375 of a tenth gone");
        list.PerformThinkFunctions(10f, 0.03125f);
        Dust(list).Motes.Count.ShouldBe(2);
        list.PerformThinkFunctions(10f, 5f);
        Dust(list).Motes.Count.ShouldBe(3, "a long frame is a tenth of a second");
    }

    /// <summary>`rand()` in its order: the place's x, y and z, the velocity's, the life, the size (`:218-236`); the fall comes off the velocity.</summary>
    [Test]
    public void Think_AMote_DrawsPlaceVelocityLifeAndSizeInOrder()
    {
        ClientEntityList list = Made(rate: 1);
        ClientEntityList stream = new(_ => true);

        list.PerformThinkFunctions(10f, 0.015f);

        Vector3 place = new(stream.Rand(0f, 1f), stream.Rand(0f, 1f), stream.Rand(0f, 1f));
        Vector3 velocity = new(stream.Rand(-8f, 8f), stream.Rand(-8f, 8f), stream.Rand(-8f, 8f));
        DustMote mote = Dust(list).Motes.ShouldHaveSingleItem();

        mote.Position.ShouldBe(new Vector3(100f, 200f, 300f) + (place * new Vector3(10f, 20f, 40f)));
        mote.Velocity.ShouldBe(velocity - new Vector3(0f, 0f, 3f));
        mote.DieTime.ShouldBe(stream.Rand(2f, 4f));
        mote.Size.ShouldBe(stream.Rand(5f, 15f));
        list.RandState.ShouldBe(stream.RandState, "and nothing more");
    }

    /// <summary>A `func_dustmotes`' sizes are ten thousandths, by the depth as it draws (`:233-234`).</summary>
    [Test]
    public void Think_ScaledMotes_AreTenThousandthsInSize()
    {
        ClientEntityList list = Made(rate: 1, flags: On | ScaleMotes);

        list.PerformThinkFunctions(10f, 0.015f);

        Dust(list).ScalesMotes.ShouldBeTrue();
        Dust(list).Motes.ShouldHaveSingleItem().Size.ShouldBeInRange(0.0005f, 0.0015f);
    }

    /// <summary>Ten places, three draws each, and given up (`:214-243`).</summary>
    [Test]
    public void Think_NowhereSolid_TriesTenPlacesAndMakesNone()
    {
        int asked = 0;
        ClientEntityList list = Made(rate: 1, solid: (_, _) =>
        {
            asked++;
            return false;
        });
        ClientEntityList stream = new(_ => true);

        list.PerformThinkFunctions(10f, 0.015f);

        for (int draw = 0; draw < 30; draw++)
        {
            _ = stream.Rand(0f, 1f);
        }

        Dust(list).Motes.ShouldBeEmpty();
        asked.ShouldBe(10);
        list.RandState.ShouldBe(stream.RandState);
    }

    /// <summary>
    /// The manager's first pass simulates nothing (`particlemgr.cpp:1977-1980`). Then x and y go toward no wind by 50 a second and not past it, z
    /// keeps falling (`c_func_dust.cpp:108-129`), and it moves by what they are after.
    /// </summary>
    [Test]
    public void Simulate_AfterTheFirstFrame_SlowsSidewaysAndMoves()
    {
        ClientEntityList list = Made(rate: 1);

        list.PerformThinkFunctions(10f, 0.015f);
        DustMote made = Dust(list).Motes[0];
        list.SimulateMapParticles(0.0625f);
        Dust(list).Motes[0].ShouldBe(made, "the first frame");

        list.SimulateMapParticles(0.0625f);
        DustMote moved = Dust(list).Motes[0];

        moved.Lifetime.ShouldBe(0.0625f);
        moved.Velocity.X.ShouldBe(Slowed(made.Velocity.X), 0.0001f);
        moved.Velocity.Y.ShouldBe(Slowed(made.Velocity.Y), 0.0001f);
        moved.Velocity.Z.ShouldBe(made.Velocity.Z);
        moved.Position.ShouldBe(made.Position + (moved.Velocity * 0.0625f));

        // 0.0625 · 50 = 3.125.
        static float Slowed(float speed) => speed < 0f ? float.Min(speed + 3.125f, 0f) : float.Max(speed - 3.125f, 0f);
    }

    /// <summary>Turned off it makes none, and those there live on to their end (`:187`, `:101-105`).</summary>
    [Test]
    public void Think_TurnedOff_KeepsItsMotesUntilTheyDie()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(static (_, _) => true);
        Send(list, packets, table, Enter(rate: 1, flags: On));
        list.PerformThinkFunctions(10f, 0.015f);
        list.SimulateMapParticles(0.015f);

        Send(list, packets, table, new DecodedEntity(Volume, 1, 0, EntityUpdateType.Delta, [Int(4, "m_DustFlags", 0)]));
        list.PerformThinkFunctions(10f, 0.1f);
        list.SimulateMapParticles(0.1f);
        Dust(list).Motes.Count.ShouldBe(1);

        for (int frame = 0; frame < 41; frame++)
        {
            list.PerformThinkFunctions(10f, 0.1f);
            list.SimulateMapParticles(0.1f);
        }

        Dust(list).Motes.ShouldBeEmpty("4 seconds at most");
    }

    /// <summary>A frozen volume makes `m_SpawnRate` of them as it is created, and never another, a move or a box (`:167-173`, `:183-184`, `:98`).</summary>
    [Test]
    public void DataChanged_Frozen_MakesThemAllAtOnceAndKeepsThem()
    {
        ClientEntityList list = Made(rate: 7, flags: On | Frozen);
        List<DustMote> made = [.. Dust(list).Motes];

        made.Count.ShouldBe(7);

        for (int frame = 0; frame < 100; frame++)
        {
            list.PerformThinkFunctions(10f, 0.1f);
            list.SimulateMapParticles(0.1f);
        }

        Dust(list).Motes.ShouldBe(made);
        Dust(list).Box.ShouldBeNull();
    }

    /// <summary>The bytes as they lie, with no proxy (`func_dust.cpp:86`), and the box grown by the largest mote (`c_func_dust.cpp:196-201`).</summary>
    [Test]
    public void Receive_ItsFields_AreItsColorAndBox()
    {
        ClientEntityList list = Made(rate: 1);

        Dust(list).Color.ShouldBe(((byte)0x11, (byte)0x22, (byte)0x33, (byte)0x44));
        Dust(list).SortOrigin.ShouldBe(new Vector3(105f, 210f, 320f));
        Dust(list).Box.ShouldBeNull("not before it thinks");
        list.PerformThinkFunctions(10f, 0.015f);
        Dust(list).Box.ShouldBe((new Vector3(85f, 185f, 285f), new Vector3(125f, 235f, 355f)));
    }

    /// <summary>`MAX_TOTAL_PARTICLES` over every volume (`particlemgr.cpp:1173-1184`).</summary>
    [Test]
    public void DataChanged_MoreThanTheManagerHolds_StopsAtItsLimit() =>
        Dust(Made(rate: 2100, flags: On | Frozen)).Motes.Count.ShouldBe(2048);

    /// <summary>A frozen volume asks no more than TF2's own field holds, 12 bits (`func_dust.cpp:87`), whatever a demo's says (above Valve).</summary>
    [Test]
    public void DataChanged_AFrozenRateNoTf2Sends_AsksAsManyAsItsFieldHolds()
    {
        int asked = 0;

        Made(rate: int.MaxValue, flags: On | Frozen, solid: (_, _) => ++asked < 0);

        asked.ShouldBe(4096 * 10, "ten places each");
    }

    /// <summary>A paused frame has no time: no mote is made, moved or older.</summary>
    [Test]
    public void Think_APausedFrame_MakesAndMovesNothing()
    {
        ClientEntityList list = Made(rate: 40);
        Frames(0.015f, 300);
        List<DustMote> stood = [.. Dust(list).Motes];

        Frames(0f, 5);

        Dust(list).Motes.ShouldBe(stood);
        list.ParticleRoom().ShouldBe(2048 - stood.Count, "those that died gave their places back");
        Frames(0.015f, 1);
        Dust(list).Motes.ShouldNotBe(stood, "the control");

        void Frames(float time, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                list.PerformThinkFunctions(10f, time);
                list.SimulateMapParticles(time);
            }
        }
    }

    /// <summary>A checkpoint's copy goes on as the original does, and apart from it (D270).</summary>
    [Test]
    public void Copy_OfAListWithDust_GoesOnAsTheOriginal()
    {
        ClientEntityList list = Made(rate: 40);
        Run(list, 60);

        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>());
        List<DustMote> then = [.. Dust(list).Motes];
        Run(list, 60);

        Dust(copy).Motes.ShouldBe(then, "the original's frames are not the copy's");
        Run(copy, 60);
        Dust(copy).Motes.ShouldBe(Dust(list).Motes);
        Dust(copy).Motes.ShouldNotBe(then, "the control: it moved");

        static void Run(ClientEntityList on, int frames)
        {
            for (int frame = 0; frame < frames; frame++)
            {
                on.PerformThinkFunctions(10f, 0.015f);
                on.SimulateMapParticles(0.015f);
            }
        }
    }

    private static ClientFuncDust Dust(ClientEntityList list) => list.Get(Volume)!.Dust.ShouldNotBeNull();

    private static ClientEntityList Made(int rate, int flags = On, System.Func<string, Vector3, bool>? solid = null)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) =
            Fixture(solid ?? (static (model, _) => string.Equals(model, "*3", System.StringComparison.Ordinal)));

        Send(list, packets, table, Enter(rate, flags));
        return list;
    }

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture(System.Func<string, Vector3, bool> solid)
    {
        ClientEntityList list = new(_ => true) { SolidInModel = solid };
        ModelPrecache models = new();
        models.Replace([new StringTableEntry(9, "*3", [])]);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientFuncDust.ClassName);

        return (list, new ClientEntityPackets(list, _ => false, models: models, protocol: 24), table);
    }

    private static void Send(ClientEntityList list, ClientEntityPackets packets, EntityStateTable table, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, Clock);
        list.ProcessOnDataChangedEvents(10f);
    }

    /// <summary>10 by 20 by 40 units at (100, 200, 300), its motes 5 to 15 in size, 2 to 4 seconds old at their end, falling 3 a second faster.</summary>
    private static DecodedEntity Enter(int rate, int flags) => new(
        Volume,
        ClassId: 1,
        SerialNumber: 3,
        EntityUpdateType.Enter,
        [
            Int(0, "m_Color", 0x44332211),
            Int(1, "m_SpawnRate", rate),
            Int(2, "m_SpeedMax", 8),
            Int(3, "m_DistMax", 1024),
            Int(4, "m_DustFlags", flags),
            Int(5, "m_LifetimeMin", 2),
            Int(6, "m_LifetimeMax", 4),
            Int(7, "m_nModelIndex", 9),
            Of(8, "m_flSizeMin", PropertyValue.FromFloat(5f), SendPropType.Float),
            Of(9, "m_flSizeMax", PropertyValue.FromFloat(15f), SendPropType.Float),
            Of(10, "m_FallSpeed", PropertyValue.FromFloat(3f), SendPropType.Float),
            Of(11, "m_vecMins", PropertyValue.FromVector(100f, 200f, 300f), SendPropType.Vector, "DT_CollisionProperty"),
            Of(12, "m_vecMaxs", PropertyValue.FromVector(110f, 220f, 340f), SendPropType.Vector, "DT_CollisionProperty"),
        ]);

    private static DecodedProperty Int(int index, string name, int value) => Of(index, name, PropertyValue.FromInt(value), SendPropType.Int);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientFuncDust.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
