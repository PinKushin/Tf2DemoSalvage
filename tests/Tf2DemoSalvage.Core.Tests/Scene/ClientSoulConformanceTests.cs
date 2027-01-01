using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>A Halloween soul's flight (`tf_halloween_souls_pickup.cpp:90-113`, `:172-217`), B1395.</summary>
/// <remarks>The target stands at (100, 0, 0), looks along x and has his middle 40 up; the soul starts at (0, 0, 0) with the point before it at (0, -50, 0).</remarks>
public sealed class ClientSoulConformanceTests
{
    private const int Soul = 50, Target = 3, Serial = 6, ClassId = 9;
    private const float Interval = 0.015f;

    [TestCase(2, "halloween_pickup_active_red")]
    [TestCase(3, "halloween_pickup_active")]
    [TestCase(1, "halloween_pickup_active_green")]
    public void DataChanged_ASoulMade_HasItsTeamsGlowARingAndATrail(int team, string glow)
    {
        ClientEntityList list = Flying(team, ticks: [100, 101]);

        list.Particles.Created.Select(static made => (made.System, made.DamageType, made.Entity)).ShouldBe([(glow, 1, Soul), ("eb_beam_angry_ring01", 1, Soul), ("soul_trail", 1, Soul)]);
    }

    /// <summary>At its start, halfway through its second by `Bias( 0.5, 0.2 )` = 0.2, and at his chest from its end on.</summary>
    [TestCase(0f, 0f)]
    [TestCase(0.495f, 0.1954f)]
    [TestCase(1.005f, 1f)]
    [TestCase(1.5f, 1f)]
    public void Think_ASoulWithATarget_FliesAlongItsCurveToHisMiddle(float age, float along)
    {
        int made = 100;
        ClientEntityList list = Flying(3, [made, made + (int)MathF.Round(age / Interval)]);

        (float x, float y, float z) = list.Get(Soul)!.AbsOrigin;
        Vector3 chest = new(100f, 0f, 40f);
        Vector3 expected = ClientSoul.CatmullRom(new Vector3(0f, -50f, 0f), Vector3.Zero, chest, chest - new Vector3(2000f, 0f, 0f), along);

        (new Vector3(x, y, z) - expected).Length().ShouldBeLessThan(0.5f);
    }

    /// <summary>With nobody to fly to it is where the server has it.</summary>
    [Test]
    public void Think_ASoulWithoutATarget_StaysWhereItIsSent()
    {
        ClientEntityList list = Flying(3, [100, 130], target: 0x1FFFFF);

        list.Get(Soul)!.AbsOrigin.ShouldBe((7f, 8f, 9f));
    }

    /// <summary>Through the second point at 0 and the third at 1, and by the published matrix between.</summary>
    [Test]
    public void CatmullRom_AtItsEndsAndMiddle_IsValves()
    {
        Vector3 a = new(1f, 0f, 0f), b = new(2f, 4f, 0f), c = new(6f, 0f, 8f), d = new(0f, 9f, 0f);

        ClientSoul.CatmullRom(a, b, c, d, 0f).ShouldBe(b);
        ClientSoul.CatmullRom(a, b, c, d, 1f).ShouldBe(c);
        ClientSoul.CatmullRom(a, b, c, d, 0.5f).ShouldBe(((-1f * a) + (9f * b) + (9f * c) - d) / 16f);
    }

    private static ClientEntityList Flying(int team, int[] ticks, int target = Target | (Serial << 11))
    {
        ClientEntityList list = new(static _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        ClientEntityPackets packets = new(list, static _ => false, player: static state => state.EntityIndex == Target);
        table.SetClassName(ClassId, ClientSoul.ClassName);

        DecodedEntity[] sent =
        [
            new(Target, 1, Serial, EntityUpdateType.Enter,
            [
                Of(0, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(100f, 0f, 0f), SendPropType.Vector),
                Of(1, "DT_CollisionProperty", "m_vecMins", PropertyValue.FromVector(-24f, -24f, 0f), SendPropType.Vector),
                Of(2, "DT_CollisionProperty", "m_vecMaxs", PropertyValue.FromVector(24f, 24f, 80f), SendPropType.Vector),
                Of(3, "DT_CollisionProperty", "m_nSolidType", PropertyValue.FromInt(2), SendPropType.Int),
            ]),
            new(Soul, ClassId, Serial, EntityUpdateType.Enter,
            [
                Of(0, "DT_BaseEntity", "m_iTeamNum", PropertyValue.FromInt(team), SendPropType.Int),
                Of(1, "DT_BaseEntity", "m_vecOrigin", PropertyValue.FromVector(7f, 8f, 9f), SendPropType.Vector),
                Of(2, "DT_HalloweenSoulPack", "m_hTarget", PropertyValue.FromInt(target), SendPropType.Int),
                Of(3, "DT_HalloweenSoulPack", "m_vecPreCurvePos", PropertyValue.FromVector(0f, -50f, 0f), SendPropType.Vector),
                Of(4, "DT_HalloweenSoulPack", "m_vecStartCurvePos", PropertyValue.FromVector(0f, 0f, 0f), SendPropType.Vector),
                Of(5, "DT_HalloweenSoulPack", "m_flDuration", PropertyValue.FromFloat(1f), SendPropType.Float),
            ]),
        ];

        foreach (DecodedEntity entity in sent)
        {
            table.Apply(entity);
        }

        foreach (int tick in ticks)
        {
            float curtime = tick * Interval;
            ClientFrameClock clock = new(curtime, 0f, curtime);
            list.FrameTick = tick;

            if (tick == ticks[0])
            {
                packets.Apply(sent, table, clock);
            }

            list.ProcessOnDataChangedEvents(curtime);
            list.InterpolateServerEntities(clock, interpolate: true, extrapolate: false);
            list.PerformThinkFunctions(curtime, Interval, tick, table.Resolve);
        }

        return list;
    }

    private static DecodedProperty Of(int index, string table, string name, PropertyValue value, SendPropType type) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
