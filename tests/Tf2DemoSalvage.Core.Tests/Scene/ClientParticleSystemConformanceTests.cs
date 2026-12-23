using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_ParticleSystem` (`c_particle_system.cpp:75-176`): when a map's `info_particle_system` starts its effect, and when it stops (B986).</summary>
public sealed class ClientParticleSystemConformanceTests
{
    private const int System = 40;
    private const int Target = 41;
    private const int Effect = 5;
    private static readonly ClientFrameClock Clock = new(10f, 0.1f, 10f);

    /// <summary>Created active, it starts at its next think and not before, on itself, once (`:91-98`, `:124-137`).</summary>
    [Test]
    public void Think_CreatedActive_CreatesItsEffectOnceFollowingItself()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(packets, table, Enter(active: 1, start: 10f));
        list.Particles.Created.ShouldBeEmpty("a think is what makes it");
        list.FrameTick = 660;
        list.PerformThinkFunctions(10f);
        list.PerformThinkFunctions(10.1f);

        SceneEffectDispatch made = list.Particles.Created.ShouldHaveSingleItem();
        (made.Entity, made.System, made.DamageType, made.Tick, made.Skip, made.Points).ShouldBe((System, "boom", 1, 660, 0f, null));
    }

    /// <summary>Inactive it makes nothing; turned on it does, and turned off it stops every effect it owns (`:99-113`).</summary>
    [Test]
    public void PostDataUpdate_TurnedOnThenOff_CreatesThenStops()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(packets, table, Enter(active: 0, start: 0f));
        list.PerformThinkFunctions(10f);
        list.Particles.Created.ShouldBeEmpty();

        Send(packets, table, Delta(Property(1, "m_bActive", PropertyValue.FromInt(1))));
        list.PerformThinkFunctions(10f);
        list.Particles.CreatedStops.ShouldBe([null]);

        // An update that leaves it on starts nothing more.
        Send(packets, table, Delta(Property(2, "m_flStartTime", PropertyValue.FromFloat(10f), SendPropType.Float)));
        list.PerformThinkFunctions(10f);
        list.Particles.Created.Count.ShouldBe(1);

        list.FrameTick = 700;
        Send(packets, table, Delta(Property(1, "m_bActive", PropertyValue.FromInt(0))));
        list.Particles.CreatedStops.ShouldBe([700]);
    }

    /// <summary>One whose start is more than a hundredth of a second gone is skipped on to now (`:165-172`).</summary>
    [TestCase(4f, 6f)]
    [TestCase(9.995f, 0f)]
    [TestCase(12f, 0f)]
    public void Think_ItsStartInThePast_SkipsToNow(float start, float skip)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();

        Send(packets, table, Enter(active: 1, start));
        list.PerformThinkFunctions(10f);

        list.Particles.Created.Single().Skip.ShouldBe(skip);
    }

    /// <summary>Each control point entity there is becomes the point after its place in the array (`:141-146`).</summary>
    [Test]
    public void Think_AControlPointEntity_IsThePointAfterItsPlace()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        DecodedProperty second = new(
            9,
            new FlatProperty(new SendProperty(SendPropType.Int, "001", 0, string.Empty, 0f, 0f, 32, 0), "m_hControlPointEnts", null),
            PropertyValue.FromInt(Target | (3 << 11)));

        // The entity comes in a later packet of the same frame: a handle is read when it thinks.
        Send(packets, table, Enter(1, 10f, second));
        Send(packets, table, new DecodedEntity(Target, 2, 3, EntityUpdateType.Enter, []));
        list.PerformThinkFunctions(10f, resolve: table.Resolve);

        list.Particles.Created.Single().Points.ShouldBe([(2, Target)]);
    }

    /// <summary>
    /// `AllowMapParticleEffect` and `AllowWeatherParticles` (`tf_gamerules.cpp:17448`, `:17539`): with weather disabled neither one its map
    /// calls weather nor one of Valve's own list is made; any other is.
    /// </summary>
    [TestCase("boom", 0, "1", 1)]
    [TestCase("boom", 1, "1", 0)]
    [TestCase("env_rain_001", 0, "1", 0)]
    [TestCase("env_rain_001", 1, "0", 1)]
    public void Think_WeatherDisabled_MakesNoWeather(string named, int weather, string disabled, int made)
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture(named, disabled);

        Send(packets, table, Enter(1, 10f, Property(3, "m_bWeatherEffect", PropertyValue.FromInt(weather))));
        list.PerformThinkFunctions(10f);

        list.Particles.Created.Count.ShouldBe(made);
    }

    /// <summary>Its table inherits nothing, so its parent is its own table's (`:51`): it stands where the parent carries it.</summary>
    [Test]
    public void AbsOrigin_ParentedByItsOwnTable_IsCarried()
    {
        (ClientEntityList list, ClientEntityPackets packets, EntityStateTable table) = Fixture();
        DecodedProperty at = new(
            0,
            new FlatProperty(new SendProperty(SendPropType.Vector, "m_vecOrigin", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null),
            PropertyValue.FromVector(100f, 0f, 0f));

        Send(
            packets,
            table,
            new DecodedEntity(Target, 2, 3, EntityUpdateType.Enter, [at]),
            Enter(
                1,
                10f,
                Property(4, "m_vecOrigin", PropertyValue.FromVector(1f, 2f, 3f), SendPropType.Vector),
                Property(5, "moveparent", PropertyValue.FromInt(Target | (3 << 11)))));

        list.Get(System)!.AbsOrigin.ShouldBe((101f, 2f, 3f));
    }

    private static (ClientEntityList List, ClientEntityPackets Packets, EntityStateTable Table) Fixture(string named = "boom", string? disabled = null)
    {
        ClientEntityList list = new(_ => true)
        {
            ClientConVars = name => name == ClientParticleSystem.DisableWeatherConVar ? disabled : null,
        };
        list.Particles.ParticleNames.Replace([new StringTableEntry(Effect, named, [])]);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientParticleSystem.ClassName);

        return (list, new ClientEntityPackets(list, _ => false), table);
    }

    private static void Send(ClientEntityPackets packets, EntityStateTable table, params DecodedEntity[] entities)
    {
        foreach (DecodedEntity entity in entities)
        {
            table.Apply(entity);
        }

        packets.Apply(entities, table, Clock);
    }

    private static DecodedEntity Enter(int active, float start, params DecodedProperty[] more) => new(
        System,
        ClassId: 1,
        SerialNumber: 3,
        EntityUpdateType.Enter,
        [
            Property(0, "m_iEffectIndex", PropertyValue.FromInt(Effect)),
            Property(1, "m_bActive", PropertyValue.FromInt(active)),
            Property(2, "m_flStartTime", PropertyValue.FromFloat(start), SendPropType.Float),
            .. more,
        ]);

    private static DecodedEntity Delta(params DecodedProperty[] properties) =>
        new(System, ClassId: 1, SerialNumber: 0, EntityUpdateType.Delta, properties);

    private static DecodedProperty Property(int index, string name, PropertyValue value, SendPropType type = SendPropType.Int) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_ParticleSystem", null), value);
}
