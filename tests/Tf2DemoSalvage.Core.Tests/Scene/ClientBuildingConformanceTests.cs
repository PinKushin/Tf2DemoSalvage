using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What a building's client does as its health falls (B1043).</summary>
/// <remarks>
/// <code>
/// c_baseobject.cpp:153-165   PreDataUpdate: m_iOldHealth = m_iHealth
/// :225-236   OnDataChanged   if ( !IsBuilding() &amp;&amp; m_iHealth != m_iOldHealth ) { level = CalculateDamageLevel(); if it differs: UpdateDamageEffects( level ), kept }
/// :238-247                   m_bCarryDeploy fell since last kept: UpdateDamageEffects( CalculateDamageLevel() ), and the level is not kept
/// :624-655                   health over the most, below: 0.25 critical, 0.45 heavy, 0.65 medium, 0.85 light, else none
/// c_obj_dispenser.cpp:286    the one before stopped; "dispenserdamage_1" to "_4", PATTACH_ABSORIGIN
/// c_obj_teleporter.cpp:368   the same with "tpdamage_"
/// c_obj_sentrygun.cpp:630    "sentrydamage_1" to "_4", PATTACH_POINT_FOLLOW "build_point_0" at levels 1 and 2, "sentrydamage" at 3, none at another
/// :609-613   OnNewModel      after its base's, which stops every effect of the entity: UpdateDamageEffects( m_damageLevel )
/// </code>
/// </remarks>
public sealed class ClientBuildingConformanceTests
{
    private const int Thing = 5;
    private const int AbsOrigin = 0, PointFollow = 4;

    private static readonly ClientFrameClock Clock = new(1f, 0.1f, 1f);

    private static ClientEntityList List(bool attachments = true) => new(static _ => true, _ => new ModelFacts([], StaticProp: false, SequenceLoops: null)
    {
        LookupAttachment = name => !attachments ? 0 : name switch { "build_point_0" => 2, "sentrydamage" => 3, _ => 0 },
        AttachmentCount = 3,
    });

    /// <summary>One packet and the frame that reads it.</summary>
    private static void Send(
        ClientEntityList list, int tick, BuildingSent sent, string className = "CObjectSentrygun", string model = "models/sentry1.mdl", bool frame = true)
    {
        ClientEntity? held = list.Get(Thing);
        ClientEntity entity = held ?? list.Create(Thing, animating: true);
        entity.ClassName = className;
        entity.Building ??= new ClientBuilding();
        list.FrameTick = tick;
        ClientEntityList.PreDataUpdate(entity, created: held is null);
        entity.Building.Sent = sent;
        entity.ModelPath = model;
        list.PostDataUpdate(entity, created: held is null, Clock);
        ClientEntityList.NotifyShouldTransmit(entity, transmit: true);
        if (frame)
        {
            list.ProcessOnDataChangedEvents(1f);
            list.Simulate(Clock, 0.01f);
        }
    }

    private static BuildingSent Health(int health, int most = 100, int level = 1, bool building = false, bool redeploying = false) =>
        new(health, most, level, building, redeploying);

    private static IEnumerable<(string?, int, int?)> Made(ClientEntityList list) =>
        list.Particles.Created.Zip(list.Particles.CreatedStops, static (made, stop) => (made.System, made.Tick, stop));

    /// <summary>
    /// The share is a float and the literals are doubles: 45 of 100 and 65 of 100, whose floats fall short of 0.45 and 0.65, are the worse level, and
    /// 85, whose float is past 0.85, is none.
    /// </summary>
    [TestCase(86, 0)]
    [TestCase(85, 0)]
    [TestCase(84, 1)]
    [TestCase(66, 1)]
    [TestCase(65, 2)]
    [TestCase(46, 2)]
    [TestCase(45, 3)]
    [TestCase(25, 3)]
    [TestCase(24, 4)]
    [TestCase(1, 4)]
    public void DataChanged_ABuildingsHealth_IsItsLevel(int health, int level)
    {
        ClientEntityList list = List();
        Send(list, 100, Health(100));

        Send(list, 110, Health(health));

        Made(list).ShouldBe(level == 0 ? [] : [("sentrydamage_" + level, 110, null)]);
    }

    [TestCase("CObjectDispenser", 1, "dispenserdamage_4", AbsOrigin, -1)]
    [TestCase("CObjectTeleporter", 1, "tpdamage_4", AbsOrigin, -1)]
    [TestCase("CObjectSentrygun", 1, "sentrydamage_4", PointFollow, 2)]
    [TestCase("CObjectSentrygun", 2, "sentrydamage_4", PointFollow, 2)]
    [TestCase("CObjectSentrygun", 3, "sentrydamage_4", PointFollow, 3)]
    public void DataChanged_ABuildingCreatedNearlyBroken_BurnsWhereItsClassSays(string className, int level, string system, int attach, int attachment)
    {
        ClientEntityList list = List();

        Send(list, 100, Health(10, level: level), className);

        SceneEffectDispatch made = list.Particles.Created.ShouldHaveSingleItem();
        (made.System, made.Entity, made.DamageType, made.Attachment).ShouldBe((system, Thing, attach, attachment));
    }

    /// <summary>`Create` by a name the model has no attachment for makes none (`particle_property.cpp:102-107`), and a level but 1 to 3 asks for none.</summary>
    [TestCase(false, 1)]
    [TestCase(true, 0)]
    public void DataChanged_ASentryWithNowhereToBurn_HasNoEffect(bool attachments, int level)
    {
        ClientEntityList list = List(attachments);

        Send(list, 100, Health(10, level: level));

        Made(list).ShouldBeEmpty();
    }

    [Test]
    public void DataChanged_FallingAndMended_StopsEachLevelAsTheNextStarts()
    {
        ClientEntityList list = List();
        Send(list, 100, Health(100));

        Send(list, 110, Health(80));
        Send(list, 120, Health(70));
        Send(list, 130, Health(50));
        Send(list, 140, Health(100));

        Made(list).ShouldBe([("sentrydamage_1", 110, 130), ("sentrydamage_2", 130, 140)]);
    }

    /// <summary>While it is being built nothing is asked, and once built only the next change of health asks.</summary>
    [Test]
    public void DataChanged_WhileItIsBuilt_IsNotAsked()
    {
        ClientEntityList list = List();
        Send(list, 100, Health(10, building: true));
        Send(list, 110, Health(20, building: true));
        Send(list, 120, Health(20));
        Made(list).ShouldBeEmpty();

        Send(list, 130, Health(19));

        Made(list).ShouldBe([("sentrydamage_4", 130, null)]);
    }

    /// <summary>`m_iOldHealth` is the last packet's: two in one frame, the second changing nothing, leave the first's change unasked.</summary>
    [Test]
    public void DataChanged_TwoPacketsInOneFrame_ComparesTheLastTwo()
    {
        ClientEntityList list = List();
        Send(list, 100, Health(100));

        Send(list, 110, Health(20), frame: false);
        Send(list, 110, Health(20));

        Made(list).ShouldBeEmpty();
    }

    /// <summary>Set down again: made anew as the redeploying ends, whatever the level kept says.</summary>
    [Test]
    public void DataChanged_ARedeployEnding_MakesItAgain()
    {
        ClientEntityList list = List();
        Send(list, 100, Health(50));
        Send(list, 110, Health(50, building: true, redeploying: true));

        Send(list, 120, Health(50));

        Made(list).ShouldBe([("sentrydamage_2", 100, 120), ("sentrydamage_2", 120, null)]);
    }

    /// <summary>A sentry's new model stops the old effect and starts it again where the new level has it; a dispenser's only stops it.</summary>
    [TestCase("CObjectSentrygun", true)]
    [TestCase("CObjectDispenser", false)]
    public void OnNewModel_ADamagedBuildingUpgraded_StartsItAgainOnASentryAlone(string className, bool again)
    {
        ClientEntityList list = List();
        Send(list, 100, Health(50), className);

        Send(list, 120, Health(50, level: 3), className, model: "models/sentry3.mdl");

        list.Particles.CreatedStops[0].ShouldBe(120);
        list.Particles.Created.Skip(1).Select(static made => (made.System, made.Attachment, made.Tick))
            .ShouldBe(again ? [("sentrydamage_2", 3, 120)] : []);
    }

    /// <summary>`DT_BaseObject`'s own five, by their wire names (`c_baseobject.cpp:66-92`), each a value none of the others has.</summary>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void Apply_ABuildingsPacket_IsWhatItsClientHolds(bool building, bool redeploying)
    {
        ClientEntityList list = new(static _ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, "CObjectDispenser");
        DecodedEntity sent = new(Thing, ClassId: 1, SerialNumber: 3, EntityUpdateType.Enter,
        [
            Sent(0, "m_iHealth", 40), Sent(1, "m_iMaxHealth", 150), Sent(2, "m_iUpgradeLevel", 2),
            Sent(3, "m_bBuilding", building ? 1 : 0), Sent(4, "m_bCarryDeploy", redeploying ? 1 : 0),
            Sent(5, "m_bPlacing", building ? 1 : 0), Sent(6, "m_iDesiredBuildRotations", 3), Sent(7, "m_bServerOverridePlacement", building ? 1 : 0),
            Sent(8, "m_bMiniBuilding", 1), Sent(9, "m_fObjectFlags", 1),
        ]);
        table.Apply(sent);

        new ClientEntityPackets(list, static _ => false).Apply([sent], table, Clock);

        list.Get(Thing).ShouldNotBeNull().Building.ShouldNotBeNull().Sent.ShouldBe(
            new BuildingSent(40, 150, 2, building, redeploying) { Placing = building, Turns = 3, Allowed = building, Mini = true });
    }

    private static DecodedProperty Sent(int index, string name, int value) =>
        new(index, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseObject", null), PropertyValue.FromInt(value));

    [Test]
    public void Systems_EveryLevelOfEachBuilding_IsListed() => ClientBuilding.Systems.ShouldBe(
    [
        "dispenserdamage_1", "dispenserdamage_2", "dispenserdamage_3", "dispenserdamage_4",
        "tpdamage_1", "tpdamage_2", "tpdamage_3", "tpdamage_4",
        "sentrydamage_1", "sentrydamage_2", "sentrydamage_3", "sentrydamage_4",
    ]);
}
