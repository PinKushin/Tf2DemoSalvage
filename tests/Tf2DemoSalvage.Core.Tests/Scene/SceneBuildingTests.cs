using System.Collections.Generic;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`C_BaseObject`/`CObjectSentrygun` (tf_obj.cpp, tf_obj_sentrygun.cpp), per frame.</summary>
public sealed class SceneBuildingTests
{
    [Test]
    public void BuildingsAt_ASentrygun_ReadsEveryField()
    {
        SceneBuilding building = PlayedDemo.Build(SyntheticPlayer.DemoWithBuilding()).BuildingsAt(100).ShouldHaveSingleItem();

        building.ShouldBe(new SceneBuilding(55)
        {
            Health = 111,
            MaxHealth = 150,
            ObjectType = SceneBuilding.Sentrygun,
            ObjectMode = SceneBuilding.TeleporterExit,
            Team = null,
            BuilderEntityIndex = 1,
            Sapped = true,
            Disabled = true,
            Building = true,
            Placing = false,
            Carried = true,
            MiniBuilding = false,
            DisposableBuilding = true,
            UpgradeLevel = 3,
            UpgradeMetal = 197,
            UpgradeMetalRequired = 200,
            PercentageConstructed = 0.75f,
            SentryAmmoShells = 140,
            SentryAmmoRockets = 6,
            DispenserAmmoMetal = null,
            TeleporterState = null,
            Position = (128.5f, -64.25f, 32.75f),
            Mins = (-20f, -20f, 0f),
            Maxs = (20f, 20f, 66f),
            SolidType = 2,
            SolidFlags = 4,
        });
    }

    /// <summary>`IBaseObjectAutoList` (c_baseobject.h:35) holds a sapper, whose place is from the building it hangs from (B1228).</summary>
    [Test]
    public void ReadFrame_ASapperOnASentry_IsABuildingThatHangs()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(table, 55, 1, "CObjectSentrygun", Int("DT_BaseObject", "m_iObjectType", 2));
        Put(
            table, 56, 2, SceneBuilding.SapperClass, Int("DT_BaseObject", "m_iObjectType", 3), Int("DT_BaseObject", "m_iHealth", 60),
            Int("DT_BaseEntity", "moveparent", 55 | (1 << EntityState.EdictBitCount)));

        IReadOnlyList<SceneBuilding> buildings =
            ClientReads.ReadFrame(1, table, null, null, static _ => false, static _ => null, new NameTable(), 0f, new MannVsMachineTally(), 0).Buildings.ShouldNotBeNull();

        buildings.Select(static building => (building.EntityIndex, building.ObjectType, building.Health, building.Hangs, building.Parent))
            .ShouldBe([(55, 2, 0, false, null), (56, 3, 60, true, 55)]);
    }

    /// <summary>What the owner alone is sent of his sentry (tf_obj_sentrygun.cpp:112-114), and how often a teleporter was used (tf_obj_teleporter.cpp:53), B1309.</summary>
    [Test]
    public void ReadFrame_KillsAndUses_AreRead()
    {
        EntityStateTable table = new(EntityBaselines.None);
        Put(
            table, 55, 1, "CObjectSentrygun", Int("DT_BaseObject", "m_iObjectType", 2), Int("DT_SentrygunLocalData", "m_iKills", 5),
            Int("DT_SentrygunLocalData", "m_iAssists", 2));
        Put(table, 56, 2, "CObjectTeleporter", Int("DT_BaseObject", "m_iObjectType", 1), Int("DT_ObjectTeleporter", "m_iTimesUsed", 7));

        ClientReads.ReadFrame(1, table, null, null, static _ => false, static _ => null, new NameTable(), 0f, new MannVsMachineTally(), 0).Buildings.ShouldNotBeNull()
            .Select(static building => (building.Kills, building.Assists, building.TimesUsed)).ShouldBe([(5, 2, 0), (0, 0, 7)]);
    }

    private static DecodedProperty Int(string table, string name, int value) =>
        new(0, new FlatProperty(new SendProperty(SendPropType.Int, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), PropertyValue.FromInt(value));

    private static void Put(EntityStateTable table, int index, int classId, string className, params DecodedProperty[] properties)
    {
        table.SetClassName(classId, className);
        table.Apply(new DecodedEntity(index, classId, 1, EntityUpdateType.Enter, properties));
    }
}
