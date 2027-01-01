using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Primitives;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A Gas Passer's cloud (`tf_weapon_jar_gas.cpp:397-646`, `tf_point_manager.cpp:181-219`), B1396.</summary>
public sealed class ClientGasConformanceTests
{
    private const int Manager = 60, Made = 1000, Seed = 77;
    private const float Interval = 0.015f;

    private static readonly Vector3 _burst = new(10f, 20f, 300f);

    /// <summary>Each point is where the stream of its own seed puts it, y before x as TF2's compiler has it, up to 25 aside; one of no tick is skipped, and none is made after one ahead.</summary>
    [Test]
    public void Points_OfAFirstPacket_AreFromEachOnesOwnStream()
    {
        int[] spawned = new int[30];
        (spawned[0], spawned[2], spawned[3], spawned[4]) = (Made, Made, Made + 50, Made);

        ClientGas gas = new(blue: true, _burst, Seed, next: 5, spawned, Made * Interval, Interval);

        gas.Points.ShouldBe([Rolled(0), Rolled(2)]);

        static Vector3 Rolled(int index)
        {
            UniformRandomStream stream = new();
            stream.SetSeed(Made + Seed + index);
            float y = stream.RandomFloat(-25f, 25f);
            return _burst + new Vector3(stream.RandomFloat(-25f, 25f), y, 0f);
        }
    }

    /// <summary>
    /// A cloud TF2's server flew, tick by tick: where it sent the middle of its points, 3, 6 and 10 ticks after the first (a can thrown on `koth_king`,
    /// recorded for this). The server seeds a point before it stores the point's tick (`CTFPointManager::AddPoint`), so its seeds are 7210 and the index.
    /// </summary>
    [Test]
    public void Think_TheSeedsOfAServersCloud_MovesItsMiddleAsTheServerDid()
    {
        ClientEntityList list = new(static _ => false);
        int[] spawned = new int[30];
        Array.Fill(spawned, 1, 0, 20);
        ClientGas gas = new(blue: false, _burst, seed: 7210 - 1, next: 20, spawned, Made * Interval, Interval);
        ClientEntity manager = new(Manager);
        List<Vector3> middles = [];

        for (int tick = 0; tick <= 10; tick++)
        {
            list.FrameTick = Made + tick;
            gas.Think(list, manager, (Made + tick) * Interval, static (_, _, _, _) => 1f);
            middles.Add((gas.Points.Aggregate(Vector3.Min) + gas.Points.Aggregate(Vector3.Max)) / 2f);
        }

        Vector3 first = new(-35.688f, 712.25f, -167.969f);
        (int Tick, Vector3 Sent)[] server = [(3, new(-34.5f, 713.906f, -173.594f)), (6, new(-32.344f, 719.781f, -179.219f)), (10, new(-24.813f, 712.25f, -186.719f))];

        foreach ((int tick, Vector3 sent) in server)
        {
            Vector3.Distance(middles[tick] - middles[0], sent - first).ShouldBeLessThan(0.1f, $"{tick} ticks on, the wire's steps being 1/32");
        }
    }

    /// <summary>One alone falls 125 units a second from its second think on, and stops where 25 under it the ground is nearer than a fifth of the next step.</summary>
    [Test]
    public void Think_OnePoint_FallsToTheGroundAndRests()
    {
        ClientEntityList list = new(static _ => false);
        ClientGas gas = One(list, out ClientEntity manager);
        float high = gas.Points.Single().Z;

        Think(0);
        gas.Points.Single().Z.ShouldBe(high, "no time is behind its first");
        Think(1);
        gas.Points.Single().Z.ShouldBe(high - (125f * Interval), 1e-3f);

        for (int tick = 2; tick < 300; tick++)
        {
            Think(tick);
        }

        // The floor is at 0, and a step of 1.875 is taken while 0.375 under its bottom is clear.
        gas.Points.Single().Z.ShouldBeInRange(25f - 1.875f, 25f + 0.375f);
        list.Particles.Created.Select(static made => (made.System, made.Entity)).ShouldBe([("gas_can_blue", Manager)]);
        list.Particles.Created[0].Track!.At(Made + 1).Z.ShouldBe(high - (125f * Interval), 1e-3f);
        list.Particles.Created[0].Track!.At(Made + 299).ShouldBe(gas.Points.Single());
        list.Particles.CreatedStops.ShouldBe([null]);

        Vector3 rest = gas.Points.Single();
        list.FrameTick = Made + 300;
        gas.Think(list, manager, (Made + 300) * Interval, static (_, _, _, _) => 1f);
        gas.Points.Single().ShouldBe(rest, "once nothing moved, nothing does again: m_bKeepMovingPoints");

        Think(334);
        gas.Points.ShouldBeEmpty("five seconds");
        list.Particles.CreatedStops.ShouldBe([null], "with none left it does not come to its effects");
        list.FrameTick = Made + 340;
        gas.Removed(list, manager);
        list.Particles.CreatedStops.ShouldBe([Made + 340]);

        void Think(int tick)
        {
            list.FrameTick = Made + tick;
            gas.Think(list, manager, (Made + tick) * Interval, static (from, to, _, _) => to.Z < 0f ? 0.5f : 1f);
        }
    }

    /// <summary>A whole can's twenty part until none is nearer another than 47.5, or its time is up; the control, where nobody is clear to go, stays.</summary>
    [TestCase(1f)]
    [TestCase(0.5f)]
    public void Think_TwentyPoints_Part(float clear)
    {
        ClientEntityList list = new(static _ => false);
        int[] spawned = new int[30];
        Array.Fill(spawned, Made, 0, 20);
        ClientGas gas = new(blue: false, _burst, Seed, next: 20, spawned, Made * Interval, Interval);
        ClientEntity manager = new(Manager);
        List<Vector3> before = [.. gas.Points];
        before.Count.ShouldBe(20);
        Nearest(before).ShouldBeLessThan(10f, "the control");

        for (int tick = 0; tick < 200; tick++)
        {
            list.FrameTick = Made + tick;
            gas.Think(list, manager, (Made + tick) * Interval, (_, _, _, _) => clear);
        }

        List<Vector3> after = [.. gas.Points];
        list.Particles.Created.Count.ShouldBe(20);
        list.Particles.Created.ShouldAllBe(static made => made.System == "gas_can_red");

        if (clear < 1f)
        {
            after.ShouldBe(before);
        }
        else
        {
            Nearest(after).ShouldBeGreaterThan(25f);
        }

        static float Nearest(List<Vector3> of) => of.SelectMany((one, at) => of.Skip(at + 1).Select(other => Vector3.Distance(one, other))).Min();
    }

    /// <summary>A manager's first packet makes its points from what it says, and the client's thinks run it; the control is another class.</summary>
    [TestCase("CTFGasManager", 2)]
    [TestCase("CTFFlameManager", 0)]
    public void Apply_AManagersFirstPacket_MakesItsCloud(string className, int effects)
    {
        ClientEntityList list = new(static _ => false) { FrameTick = Made };
        EntityStateTable table = new(EntityBaselines.None);
        ClientEntityPackets packets = new(list, static _ => false);
        table.SetClassName(7, className);
        DecodedEntity[] sent =
        [
            new(Manager, 7, 5, EntityUpdateType.Enter,
            [
                Sent(0, "DT_BaseEntity", "m_iTeamNum", 3), Sent(1, "DT_TFPointManager", "m_nRandomSeed", Seed), Sent(2, "DT_TFPointManager", "m_unNextPointIndex", 2),
                Sent(3, "m_nSpawnTime", "000", Made), Sent(4, "m_nSpawnTime", "001", Made),
            ]),
        ];
        table.Apply(sent[0]);

        packets.Apply(sent, table, new ClientFrameClock(Made * Interval, 0f, Made * Interval));
        list.PerformThinkFunctions(Made * Interval);

        list.Particles.Created.Select(static made => made.System).ShouldBe(Enumerable.Repeat("gas_can_blue", effects));

        static DecodedProperty Sent(int index, string table, string name, int value) =>
            new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));
    }

    /// <summary>A manager removed stops them all.</summary>
    [Test]
    public void Removed_ACloud_StopsItsEffects()
    {
        ClientEntityList list = new(static _ => false);
        ClientGas gas = One(list, out ClientEntity manager);
        list.FrameTick = Made;
        gas.Think(list, manager, Made * Interval, null);

        list.FrameTick = Made + 9;
        gas.Removed(list, manager);

        list.Particles.CreatedStops.ShouldBe([Made + 9]);
    }

    private static ClientGas One(ClientEntityList list, out ClientEntity manager)
    {
        list.FrameTick = Made;
        manager = new ClientEntity(Manager);
        int[] spawned = new int[30];
        spawned[0] = Made;
        return new ClientGas(blue: true, _burst, Seed, next: 1, spawned, Made * Interval, Interval);
    }
}
