using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>What an engineer builds was numbered otherwise before July 2010 (`ObjectType_t`, tf_shareddefs.h:1366-1376; B1299).</summary>
public sealed class ObjectNumbersConformanceTests
{
    /// <summary>The numbers of demos of 2008 and 2009 by the class that has them: a teleporter 1 or 2, a sentry 3, a sapper 4. A builder's that builds nothing stays.</summary>
    [TestCase(0, SceneBuilding.Dispenser, 0)]
    [TestCase(1, SceneBuilding.Teleporter, SceneBuilding.TeleporterEntrance)]
    [TestCase(2, SceneBuilding.Teleporter, SceneBuilding.TeleporterExit)]
    [TestCase(3, SceneBuilding.Sentrygun, 0)]
    [TestCase(4, SceneBuilding.Sapper, 0)]
    [TestCase(255, 255, 0)]
    public void Now_AnOldNumber_IsTodaysObjectAndMode(int old, int type, int mode) => ObjectNumbers.Now(old).ShouldBe((type, mode));

    /// <summary>A sentry of a demo whose objects have no mode is one, as it stands and in the event of its end; with a mode its number is today's and is left alone.</summary>
    [TestCase(true)]
    [TestCase(false)]
    public void Building_OfADemoWithoutObjectModes_IsTheSentryItWas(bool old)
    {
        PlayedDemo played = PlayedDemo.Build(SyntheticPlayer.DemoWithBuilding(old: old));

        SceneBuilding sentry = played.BuildingsAt(100).ShouldHaveSingleItem();
        (sentry.ObjectType, sentry.ObjectMode).ShouldBe((SceneBuilding.Sentrygun, old ? 0 : 1));

        // Said to be 3 in both: a sentry then, a sapper now.
        played.AtTheEnd().HudHeard.Events.Single(static heard => heard.Name == "object_destroyed").GetInt("objecttype")
            .ShouldBe(old ? SceneBuilding.Sentrygun : SceneBuilding.Sapper);
    }

    /// <summary>What an engineer's builder holds, which its owner alone is sent.</summary>
    [TestCase(true, SceneBuilding.Sentrygun)]
    [TestCase(false, SceneBuilding.Sapper)]
    public void ObjectType_OfABuilder_IsTodays(bool old, int expected)
    {
        EntityStateTable table = new(EntityBaselines.None) { HasOldObjectNumbers = old };
        FlatProperty kind = new(new SendProperty(SendPropType.Int, "m_iObjectType", 0, string.Empty, 0f, 0f, 8, 0), "DT_BuilderLocalData", null);
        table.Apply(new DecodedEntity(9, 4, 1, EntityUpdateType.Enter, [new DecodedProperty(0, kind, PropertyValue.FromInt(3))]));

        table.All.ShouldHaveSingleItem().ObjectType().ShouldBe(expected);
    }
}
