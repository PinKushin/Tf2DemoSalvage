using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The doors a trace meets, read off the client's entities as they stand (D283 group G): a `CBaseDoor` whose model is a
/// brush submodel `*N`, at its networked origin, walked from that submodel's head node (`CM_TransformedBoxTrace`).
/// </summary>
public sealed class SolidBrushEntitiesConformanceTests
{
    private const int Door = 60;
    private const int StudioDoor = 61;
    private const int Prop = 62;

    /// <remarks>The controls: a door drawn with a studio model and a dynamic prop on a brush model, neither of them in.</remarks>
    [Test]
    public void From_TheClientsEntities_IsEachBrushDoorAtItsOriginWithItsModelsHeadNode()
    {
        SolidBrushEntities doors = SolidBrushEntities.From(Table(), Models, Submodels());

        doors.Standing.ShouldBe([new SolidBrush(7, new Vector3(10f, 20f, 30f), Door)]);
    }

    [Test]
    public void Of_AnEntityThatIsNotADoorStanding_IsNull()
    {
        SolidBrushEntities doors = SolidBrushEntities.From(Table(), Models, Submodels());

        (doors.Of(Door)?.HeadNode, doors.Of(StudioDoor), doors.Of(Prop)).ShouldBe((7, null, null));
    }

    private static string? Models(int entity) => entity == StudioDoor ? "models/props/door.mdl" : "*1";

    private static List<BspModel> Submodels() =>
        [new(default, default, default, 0, 0, 0), new(default, default, default, 7, 0, 0)];

    private static EntityStateTable Table()
    {
        EntityStateTable table = new(EntityBaselines.None);
        table.SetClassName(1, SolidBrushEntities.DoorClass);
        table.SetClassName(2, "CDynamicProp");
        table.Apply(Placed(Door, 1, 10f, 20f, 30f));
        table.Apply(Placed(StudioDoor, 1, 40f, 50f, 60f));
        table.Apply(Placed(Prop, 2, 70f, 80f, 90f));
        return table;
    }

    private static DecodedEntity Placed(int index, int classId, float x, float y, float z) =>
        new(
            index,
            classId,
            index,
            EntityUpdateType.Enter,
            [
                new DecodedProperty(
                    0,
                    new FlatProperty(new SendProperty(SendPropType.Vector, "m_vecOrigin", 0, string.Empty, 0f, 0f, 32, 0), "DT_BaseEntity", null),
                    PropertyValue.FromVector(x, y, z)),
            ]);
}
