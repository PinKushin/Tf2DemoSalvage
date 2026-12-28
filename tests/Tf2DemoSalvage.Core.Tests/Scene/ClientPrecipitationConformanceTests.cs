using System.Numerics;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>`CClient_Precipitation::OnDataChanged` (`c_effects.cpp:266-282`), from the packet (B990).</summary>
public sealed class ClientPrecipitationConformanceTests
{
    private static readonly ClientFrameClock Clock = new(10f, 0.1f, 10f);

    /// <summary>Type 3 is a snowfall and no other is (`const.h`'s `PRECIPITATION_TYPE_*`); its box is the collision's, sent and not moved.</summary>
    [TestCase(3, true)]
    [TestCase(1, false)]
    [TestCase(0, false)]
    public void Apply_APrecipitation_IsSnowOnlyAtTypeThree(int type, bool snows)
    {
        ClientEntityList list = new(_ => true);
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, ClientPrecipitation.ClassName);

        DecodedEntity entity = new(
            40,
            ClassId: 1,
            SerialNumber: 3,
            EntityUpdateType.Enter,
            [
                Of(0, "m_nPrecipType", PropertyValue.FromInt(type), SendPropType.Int, ClientPrecipitation.Table),
                Of(1, "m_vecMins", PropertyValue.FromVector(100f, 200f, 300f), SendPropType.Vector, "DT_CollisionProperty"),
                Of(2, "m_vecMaxs", PropertyValue.FromVector(110f, 220f, 340f), SendPropType.Vector, "DT_CollisionProperty"),
            ]);

        table.Apply(entity);
        new ClientEntityPackets(list, _ => false, protocol: 24).Apply([entity], table, Clock);

        ClientPrecipitation made = list.Get(40)!.Precipitation.ShouldNotBeNull();

        made.IsSnowfall.ShouldBe(snows);
        made.Min.ShouldBe(new Vector3(100f, 200f, 300f));
        made.Max.ShouldBe(new Vector3(110f, 220f, 340f));
    }

    private static DecodedProperty Of(int index, string name, PropertyValue value, SendPropType type, string table) =>
        new(index, new FlatProperty(new SendProperty(type, name, 0, string.Empty, 0f, 0f, 32, 0), table, null), value);
}
