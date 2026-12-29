using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_SmokeStack` (`c_smokestack.cpp:207-501`), from the packet to its puffs a frame on (B990); the engine is quoted in <see cref="ClientSmokeStackEntity"/>.</summary>
public sealed class ClientSmokeStackEntityConformanceTests
{
    private const int Stack = 41;
    private static readonly ClientFrameClock Clock = new(10f, 0.1f, 10f);

    /// <summary>
    /// On its first frame one puff, not yet moved: on the ring of 20, 32 up and up to 8 aside, by `rand()` in the order angle, right, forward
    /// (`:343-363`; `particlemgr.cpp:1975-1980`).
    /// </summary>
    [Test]
    public void Update_TheFirstFrame_MakesOnePuffOnTheRing()
    {
        ClientEntityList list = Made();
        ClientEntityList stream = new(_ => true);

        list.SimulateMapParticles(0.0625f);

        float angle = stream.Rand(0f, 2f * MathF.PI);
        SmokePuff puff = Smoke(list).Puffs.ShouldHaveSingleItem();

        // Unturned: forward is +X, right −Y.
        puff.Position.X.ShouldBe(100f + (MathF.Sin(angle) * 20f), 0.001f);
        puff.Position.Y.ShouldBe(200f - (MathF.Cos(angle) * 20f), 0.001f);
        puff.Position.Z.ShouldBe(300f);
        puff.Velocity.Y.ShouldBe(-stream.Rand(-8f, 8f), 0.0001f);
        puff.Velocity.X.ShouldBe(stream.Rand(-8f, 8f), 0.0001f);
        puff.Velocity.Z.ShouldBe(32f);
        puff.Roll.ShouldBeInRange(-90f, 90f);
        (puff.Lifetime, puff.Angle).ShouldBe((0f, 0f));
        list.RandState.ShouldBe(stream.RandState, "the roll is the other stream's");
    }

    /// <summary>A rate of 0 is the one puff due at once (`timedevent.h:25-69`); one that would never end the engine's loop ends (above Valve).</summary>
    [TestCase(0f, 1)]
    [TestCase(-10f, 1)]
    [TestCase(float.PositiveInfinity, 2048)]
    public void Update_ARateWithNoEnd_Ends(float rate, int puffs)
    {
        ClientEntityList list = Made(rate);

        list.SimulateMapParticles(0.0625f);

        Smoke(list).Puffs.Count.ShouldBe(puffs);
    }

    /// <summary>`pos += v·dt + a·dt²/2`, `v += a·dt`, `angle += roll·dt` (`:478-487`), a puff made this frame too.</summary>
    [Test]
    public void Update_TheNextFrame_MovesBlowsAndRolls()
    {
        ClientEntityList list = Made(rate: 1f);

        list.SimulateMapParticles(0.0625f);
        SmokePuff made = Smoke(list).Puffs[0];
        list.SimulateMapParticles(0.0625f);
        SmokePuff moved = Smoke(list).Puffs.ShouldHaveSingleItem();

        moved.Lifetime.ShouldBe(0.0625f);
        Vector3.Distance(moved.Position, made.Position + (made.Velocity * 0.0625f) + new Vector3(16f * 0.5f * 0.0625f * 0.0625f, 0f, 0f)).ShouldBe(0f, 0.0001f);
        moved.Velocity.ShouldBe(made.Velocity + new Vector3(1f, 0f, 0f));
        moved.Angle.ShouldBe(made.Roll * 0.0625f);
    }

    /// <summary>A quarter turn a frame about the stack, x toward −y (`:368-375`, `:466-475`).</summary>
    [Test]
    public void Update_Twisting_TurnsAboutTheStack()
    {
        ClientEntityList list = Made(rate: 1f, twist: 1440f);

        list.SimulateMapParticles(0.0625f);
        SmokePuff made = Smoke(list).Puffs[0];
        list.SimulateMapParticles(0.0625f);
        Vector3 moved = Smoke(list).Puffs[0].Position - (made.Velocity * 0.0625f);

        moved.X.ShouldBe(100f + (made.Position.Y - 200f), 0.05f);
        moved.Y.ShouldBe(200f - (made.Position.X - 100f), 0.05f);
    }

    /// <summary>A life is the jet's length over its speed, 2 seconds here (`:217`, `:458-462`), and turned off it makes no more (`:325`).</summary>
    [Test]
    public void Update_TurnedOff_EmptiesInALifetime()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter(10f, 0f));
        list.SimulateMapParticles(0.0625f);
        list.SimulateMapParticles(0.0625f);

        Send(list, packets, table, new DecodedEntity(Stack, 1, 0, EntityUpdateType.Delta, [Int(6, "m_bEmit", 0)]));
        Run(list, 29);
        Smoke(list).Puffs.Count.ShouldBeGreaterThan(0, "1.875 seconds old");
        Run(list, 3);
        Smoke(list).Puffs.ShouldBeEmpty();
    }

    /// <summary>A stack on something that moves smokes where it is itself, and is sorted by its topmost parent's place (`baseparticleentity.cpp:96-101`).</summary>
    [Test]
    public void SortOrigin_OfAStackOnATrain_IsTheTrains()
    {
        const int train = 12;
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        table.SetClassName(2, "CFuncTrackTrain");
        Send(list, packets, table, new DecodedEntity(
            train, ClassId: 2, SerialNumber: 5, EntityUpdateType.Enter,
            [Of(0, "m_vecOrigin", PropertyValue.FromVector(1000f, 0f, 0f), SendPropType.Vector, "DT_BaseEntity")]));
        DecodedEntity stack = Enter(10f, 0f);
        Send(list, packets, table, stack with
        {
            Properties = [.. stack.Properties, Of(14, "moveparent", PropertyValue.FromInt((5 << 11) | train), SendPropType.Int, "DT_BaseEntity")],
        });

        list.SimulateMapParticles(0.0625f);

        Smoke(list).SortOrigin.ShouldBe(new Vector3(1000f, 0f, 0f));
        Smoke(list).Puffs[0].Position.X.ShouldBeInRange(1080f, 1120f);
    }

    /// <summary>`m_ParticleSpawn.Init( m_Rate )` is `Start`'s (`:270`), so a rate that changes later changes nothing.</summary>
    [Test]
    public void DataChanged_AnotherRate_KeepsTheOneItWasMadeWith()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter(1f, 0f));
        list.SimulateMapParticles(0.0625f);

        Send(list, packets, table, new DecodedEntity(Stack, 1, 0, EntityUpdateType.Delta, [Float(4, "m_Rate", 1000f)]));
        list.SimulateMapParticles(0.0625f);

        Smoke(list).Puffs.Count.ShouldBe(1);
    }

    /// <summary>The wire's material is the index plus one (`smokestack.cpp:41`), its `.vmt` taken off; the color's bytes as they lie.</summary>
    [Test]
    public void Receive_ItsFields_AreItsMaterialAndColor()
    {
        ClientSmokeStackEntity smoke = Smoke(Made());

        smoke.Material.ShouldBe("particle/smokesprites_0001");
        smoke.Color.ShouldBe(((byte)0xFA, (byte)0xC8, (byte)0x85, (byte)0xFF));
        smoke.Size.ShouldBe((9f, 4f));
        smoke.InverseLifetime.ShouldBe(0.5f);
    }

    [TestCase("particle/SmokeStack.vmt", "particle/SmokeStack")]
    [TestCase("particle/smokesprites_0001", "particle/smokesprites_0001")]
    public void MaterialOf_AName_IsWithoutItsExtension(string named, string material) => ClientSmokeStackEntity.MaterialOf(named).ShouldBe(material);

    /// <summary>A stack of no speed and no length: 0 / 0 is no age, not one that is not a number (above Valve).</summary>
    [Test]
    public void DataChanged_NoSpeedAndNoLength_HasNoAge()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, new DecodedEntity(Stack, 1, 3, EntityUpdateType.Enter, [Float(0, "m_Speed", 0f), Float(1, "m_JetLength", 0f)]));

        Smoke(list).InverseLifetime.ShouldBe(0f);
    }

    /// <summary>A paused frame has no time: no puff is made or moved.</summary>
    [Test]
    public void Update_APausedFrame_MakesAndMovesNothing()
    {
        ClientEntityList list = Made();
        Run(list, 20);
        List<SmokePuff> stood = [.. Smoke(list).Puffs];

        for (int frame = 0; frame < 5; frame++)
        {
            list.SimulateMapParticles(0f);
        }

        Smoke(list).Puffs.ShouldBe(stood);
        Run(list, 1);
        Smoke(list).Puffs.ShouldNotBe(stood, "the control");
    }

    /// <summary>A stack that leaves gives its puffs back to the 2,048 (`~CParticleEffectBinding`), as those that end do.</summary>
    [Test]
    public void Update_AStackThatLeft_LeavesRoomForAnother()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter(float.PositiveInfinity, 0f));
        list.SimulateMapParticles(0.0625f);
        list.ParticleRoom().ShouldBe(0);

        list.Remove(Stack);
        list.ParticleRoom().ShouldBe(2048);

        Send(list, packets, table, Enter(10f, 0f));
        Run(list, 100);
        list.ParticleRoom().ShouldBe(2048 - Smoke(list).Puffs.Count);
        Smoke(list).Puffs.Count.ShouldBeInRange(15, 25, "the control: ten a second that live two");
    }

    /// <summary>A checkpoint's copy goes on as the original does, its rolls too (D270).</summary>
    [Test]
    public void Copy_OfAListWithAStack_GoesOnAsTheOriginal()
    {
        ClientEntityList list = Made();
        Run(list, 20);

        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>());
        List<SmokePuff> then = [.. Smoke(list).Puffs];
        Run(list, 20);

        Smoke(copy).Puffs.ShouldBe(then, "the original's frames are not the copy's");
        Run(copy, 20);
        Smoke(copy).Puffs.ShouldBe(Smoke(list).Puffs);
        Smoke(copy).Puffs.ShouldNotBe(then, "the control: it moved");
    }

    private static void Run(ClientEntityList list, int frames)
    {
        for (int frame = 0; frame < frames; frame++)
        {
            list.SimulateMapParticles(0.0625f);
        }
    }

    private static ClientSmokeStackEntity Smoke(ClientEntityList list) => list.Get(Stack)!.SmokeStack.ShouldNotBeNull();

    private static ClientEntityList Made(float rate = 10f, float twist = 0f)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(list, packets, table, Enter(rate, twist));
        return list;
    }

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture()
    {
        ClientEntityList list = new(_ => true);
        ModelPrecache models = new();
        models.Replace([new StringTableEntry(9, "particle/smokesprites_0001.vmt", [])]);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientSmokeStackEntity.ClassName);

        return (list, new ClientEntityPackets(list, _ => false, models: models, protocol: 24), table);
    }

    private static void Send(ClientEntityList list, ClientEntityPackets packets, EntityStateTable table, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, Clock);
        list.ProcessOnDataChangedEvents(10f);
    }

    /// <summary>At (100, 200, 300), unturned: 64 units at 32 a second, a wind of 16 along X.</summary>
    private static DecodedEntity Enter(float rate, float twist) => new(
        Stack,
        ClassId: 1,
        SerialNumber: 3,
        EntityUpdateType.Enter,
        [
            Float(0, "m_SpreadSpeed", 8f),
            Float(1, "m_Speed", 32f),
            Float(2, "m_StartSize", 9f),
            Float(3, "m_EndSize", 4f),
            Float(4, "m_Rate", rate),
            Float(5, "m_JetLength", 64f),
            Int(6, "m_bEmit", 1),
            Float(7, "m_flBaseSpread", 20f),
            Float(8, "m_flTwist", twist),
            Float(9, "m_flRollSpeed", 90f),
            Int(10, "m_iMaterialModel", 10),
            Of(11, "m_vWind", PropertyValue.FromVector(16f, 0f, 0f), SendPropType.Vector),
            Of(12, "m_clrRender", PropertyValue.FromInt(unchecked((int)0xFF85C8FA)), SendPropType.Int, "DT_BaseEntity"),
            Of(13, "m_vecOrigin", PropertyValue.FromVector(100f, 200f, 300f), SendPropType.Vector, "DT_BaseEntity"),
        ]);

    private static DecodedProperty Int(int index, string name, int value) => Of(index, name, PropertyValue.FromInt(value), SendPropType.Int);

    private static DecodedProperty Float(int index, string name, float value) => Of(index, name, PropertyValue.FromFloat(value), SendPropType.Float);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientSmokeStackEntity.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
