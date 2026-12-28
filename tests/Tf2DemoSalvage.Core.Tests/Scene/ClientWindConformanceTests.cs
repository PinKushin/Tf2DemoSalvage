using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CEnvWindShared` on the client (`env_wind_shared.cpp:101-308`), from the packet to the wind at a time (B990); the engine is quoted in <see cref="ClientWind"/>.</summary>
public sealed class ClientWindConformanceTests
{
    private const int Seed = 7;

    /// <summary>
    /// A wind of 20 with gusts of 100 from 10 seconds on, 5 long: the first switch is at the start; a gust climbs by 150 a second, the wind after
    /// it falls by 15.
    /// </summary>
    [TestCase(1f, 20f)]
    [TestCase(9.9f, 20f)]
    [TestCase(10.3f, 65f)]
    [TestCase(12f, 100f)]
    [TestCase(16f, 85f)]
    public void Think_AtATime_IsTheWindOrTheGustOfIt(float curtime, float speed)
    {
        ClientEntityList list = Made();

        list.PerformThinkFunctions(curtime);

        (float angle, float scale) = VariationAt(curtime);
        list.Windspeed().Length().ShouldBe(speed * scale, 0.01f);
        Yaw(list.Windspeed()).ShouldBe(90f + angle, 0.01f);
        list.Windspeed().Z.ShouldBe(0f);
    }

    /// <summary>Asked every frame or once, the same (`:138-147`: "The wind variation is updated every 10th of a second").</summary>
    [Test]
    public void Think_EveryFrameOrOnce_IsTheSameWind()
    {
        ClientEntityList often = Made(directionChange: 20);
        ClientEntityList once = Made(directionChange: 20);
        float curtime = 0f;

        for (int frame = 0; frame < 2000; frame++)
        {
            curtime += 0.02f;
            often.PerformThinkFunctions(curtime);
        }

        once.PerformThinkFunctions(curtime);

        Vector3.Distance(once.Windspeed(), often.Windspeed()).ShouldBe(0f, 0.05f);
        MathF.Abs(Yaw(once.Windspeed()) - 90f - VariationAt(curtime).Angle).ShouldBeGreaterThan(0.5f, "the control: its gusts turned it");
    }

    /// <summary>A gust turns the wind by a whole draw of its stream, the fourth (`:281-299`): the wind's speed and delay come first, then the gust's.</summary>
    [Test]
    public void Think_AtTheFirstGust_TurnsByTheStreamsDraw()
    {
        ClientEntityList list = Made(directionChange: 20);
        UniformRandomStream stream = new();
        stream.SetSeed(Seed);
        _ = stream.RandomInt(20, 20);
        _ = stream.RandomFloat(0f, 0f);
        _ = stream.RandomInt(100, 100);
        int turn = stream.RandomInt(-20, 20);

        list.PerformThinkFunctions(12f);

        turn.ShouldNotBe(0, "the control");

        // `anglemod` (`mathlib_base.cpp`) cuts to a 65,536th of a turn, and `m_iWindDir` to a whole degree.
        int direction = (int)(360f / 65536f * (int)((90 + turn) * (65536f / 360f)));
        Yaw(list.Windspeed()).ShouldBe(direction + VariationAt(12f).Angle, 0.01f);
    }

    /// <summary>It thinks again a hundredth of a second later, not before (`:269-270`).</summary>
    [Test]
    public void Think_BeforeAHundredth_KeepsItsWind()
    {
        ClientEntityList list = Made();

        list.PerformThinkFunctions(1.095f);
        Vector3 wind = list.Windspeed();
        list.PerformThinkFunctions(1.1005f);
        list.Windspeed().ShouldBe(wind);
        list.PerformThinkFunctions(1.11f);
        list.Windspeed().ShouldNotBe(wind, "a new variation at 1.1");
    }

    /// <summary>"Whenever we get an update, reset the entire state" (`c_effects.cpp:1225`): it works itself out again and is the same.</summary>
    [Test]
    public void DataChanged_AnotherPacket_StartsAgainAndEndsTheSame()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        Send(list, packets, table, Enter());
        list.PerformThinkFunctions(30f);
        Vector3 wind = list.Windspeed();

        Send(list, packets, table, new DecodedEntity(50, 1, 0, EntityUpdateType.Delta, [Whole(7, "m_iWindSeed", Seed)]));
        list.PerformThinkFunctions(30f);
        list.Windspeed().ShouldBe(wind);
    }

    /// <summary>No `env_wind`, no wind.</summary>
    [Test]
    public void Windspeed_WithoutAnEntity_IsNone() => new ClientEntityList(_ => true).Windspeed().ShouldBe(Vector3.Zero);

    /// <summary>Gusts of no time, one after another at the start, end their think (above Valve: the engine's loop would not), an even number of switches on: a gust.</summary>
    [Test]
    public void Think_GustsOfNoTime_Ends()
    {
        ClientEntityList list = Made(delay: 0f, duration: 0f);

        list.PerformThinkFunctions(5f);

        // The speed never had a time to change in.
        list.Windspeed().ShouldBe(Vector3.Zero);
    }

    /// <summary>
    /// `GetWindspeedAtTime` asks the head of the list a wind is put on the tail of as it is made (`env_wind_shared.cpp:89`, `:373`): the first made,
    /// also where the second took the place of an entity that had left; and the second once the first has.
    /// </summary>
    [Test]
    public void Windspeed_OfTwo_IsTheFirstMades()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        list.Create(20);
        Send(list, packets, table, Enter());
        list.Remove(20);
        Send(list, packets, table, Enter(direction: 270, index: 60));

        list.PerformThinkFunctions(1f);

        list.Windspeed().Y.ShouldBeGreaterThan(10f, "toward 90");
        list.Remove(50);
        list.Windspeed().Y.ShouldBeLessThan(-10f, "toward 270");
    }

    /// <summary>A checkpoint's copy goes on as the original does, both its streams its own (D270).</summary>
    [Test]
    public void Copy_OfAListWithAWind_GoesOnAsTheOriginal()
    {
        ClientEntityList list = Made(directionChange: 20);
        list.PerformThinkFunctions(5f);

        ClientEntityList copy = StateCopy.Of(list, new HashSet<object>());
        Vector3 then = list.Windspeed();
        list.PerformThinkFunctions(40f);

        copy.Windspeed().ShouldBe(then, "the original's frames are not the copy's");
        copy.PerformThinkFunctions(40f);
        copy.Windspeed().ShouldBe(list.Windspeed());
        copy.Windspeed().ShouldNotBe(then, "the control: it changed");
    }

    /// <summary>A mote goes the way of the wind by 50 a second (`c_func_dust.cpp:108-126`).</summary>
    [Test]
    public void Simulate_DustInAWind_GoesWithIt()
    {
        ClientFuncDust dust = new();
        ClientEntityList list = new(_ => true) { SolidInModel = static (_, _) => true };
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(2, ClientFuncDust.ClassName);
        table.Apply(new DecodedEntity(60, 2, 1, EntityUpdateType.Enter,
        [
            Of(0, "m_SpawnRate", PropertyValue.FromInt(1), SendPropType.Int, ClientFuncDust.Table),
            Of(1, "m_DustFlags", PropertyValue.FromInt(1), SendPropType.Int, ClientFuncDust.Table),
            Of(2, "m_LifetimeMin", PropertyValue.FromInt(9), SendPropType.Int, ClientFuncDust.Table),
            Of(3, "m_LifetimeMax", PropertyValue.FromInt(9), SendPropType.Int, ClientFuncDust.Table),
        ]));
        table.TryGet(60, out EntityState? state).ShouldBeTrue();
        dust.Receive(state, "*1");
        dust.DataChanged(list, created: true);
        dust.Think(list, 0.015f);
        dust.Simulate(0.0625f, new Vector3(20f, -2f, 0f));

        dust.Simulate(0.0625f, new Vector3(20f, -2f, 0f));

        dust.Motes.ShouldHaveSingleItem().Velocity.ShouldBe(new Vector3(3.125f, -2f, 0f));
    }

    /// <summary>What `ComputeWindVariation` has drawn by a time, on a stream of its own.</summary>
    private static (float Angle, float Speed) VariationAt(float curtime)
    {
        UniformRandomStream stream = new();
        stream.SetSeed(Seed);
        float at = 0f, angle = 1f, speed = 1f;

        while (curtime >= at)
        {
            angle = stream.RandomFloat(-10f, 10f);
            speed = 1f + stream.RandomFloat(-0.2f, 0.2f);
            at += 0.1f;
        }

        return (angle, speed);
    }

    private static float Yaw(Vector3 wind) => float.RadiansToDegrees(MathF.Atan2(wind.Y, wind.X));

    private static ClientEntityList Made(int directionChange = 0, float delay = 10f, float duration = 5f)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(list, packets, table, Enter(directionChange, delay, duration));
        return list;
    }

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture()
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientWind.ClassName);

        return (list, new ClientEntityPackets(list, _ => false), table);
    }

    private static void Send(ClientEntityList list, ClientEntityPackets packets, EntityStateTable table, DecodedEntity entity)
    {
        table.Apply(entity);
        packets.Apply([entity], table, new ClientFrameClock(0f, 0.1f, 0f));
        list.ProcessOnDataChangedEvents(0f);
    }

    private static DecodedEntity Enter(int directionChange = 0, float delay = 10f, float duration = 5f, int direction = 90, int index = 50) => new(index, 1, 3, EntityUpdateType.Enter,
    [
        Whole(0, "m_iMinWind", 20),
        Whole(1, "m_iMaxWind", 20),
        Whole(2, "m_iMinGust", 100),
        Whole(3, "m_iMaxGust", 100),
        Of(4, "m_flMinGustDelay", PropertyValue.FromFloat(delay), SendPropType.Float),
        Of(5, "m_flMaxGustDelay", PropertyValue.FromFloat(0f), SendPropType.Float),
        Whole(6, "m_iGustDirChange", directionChange),
        Whole(7, "m_iWindSeed", Seed),
        Whole(8, "m_iInitialWindDir", direction),
        Of(9, "m_flGustDuration", PropertyValue.FromFloat(duration), SendPropType.Float),
    ]);

    private static DecodedProperty Whole(int index, string name, int value) => Of(index, name, PropertyValue.FromInt(value), SendPropType.Int);

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table = ClientWind.Table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
