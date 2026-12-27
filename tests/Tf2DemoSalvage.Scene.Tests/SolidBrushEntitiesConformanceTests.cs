using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The brush entities a trace meets (B1068): `StandardFilterRules` (`util_shared.cpp:241-275`) lets it meet any solid entity of a brush model,
/// `SOLID_BSP` or `SOLID_VPHYSICS`, and `CTraceFilterSimple` (`:288-314`) then asks the entity's own `ShouldCollide` and the game rules'.
/// </summary>
public sealed class SolidBrushEntitiesConformanceTests
{
    private const int Subject = 60;
    private const int Train = 40;

    private static readonly BspModel[] Models = [new(default, default, default, 0, 0, 0), new(default, default, default, 7, 0, 0)];

    /// <remarks>By what it sends and never by its class: the first case is the control, the rest each differ from it by one thing.</remarks>
    [TestCase("CBaseDoor", "*1", 1, 0, 0, true)]
    [TestCase("CBaseEntity", "*1", 1, 0, 0, true, TestName = "From_AFuncBrush_StopsATrace")]
    [TestCase("CFuncTrackTrain", "*1", 1, 0, 0, true)]
    [TestCase("CPhysBox", "*1", 6, 0, 0, true)]
    [TestCase("CBaseDoor", "models/props/door.mdl", 1, 0, 0, false, TestName = "From_AStudioModel_IsNoBrush")]
    [TestCase("CBaseDoor", "*2", 1, 0, 0, false, TestName = "From_AModelTheMapHasNot_IsNoBrush")]
    [TestCase("CBaseDoor", "*1", 0, 0, 0, false, TestName = "From_SolidNone_StopsNothing")]
    [TestCase("CBaseDoor", "*1", 1, 4, 0, false, TestName = "From_FsolidNotSolid_StopsNothing")]
    [TestCase("CBaseDoor", "*1", 1, 0, 25, false, TestName = "From_ARespawnRoomsGroup_StopsNothing")]
    [TestCase("CFuncRespawnRoomVisualizer", "*1", 1, 0, 0, false)]
    [TestCase("CFuncForceField", "*1", 1, 0, 0, false)]
    public void From_AnEntityOfAModel_StopsATraceWhenItIsASolidBrush(string className, string model, int solid, int flags, int group, bool stops)
    {
        ClientEntityList list = new(_ => false);
        ClientEntity entity = Placed(list, Subject);
        entity.ClassName = className;
        entity.ModelPath = model;
        entity.Collision = new SceneCollision(solid, flags, group) { Maxs = (8f, 8f, 8f) };

        SolidBrushEntities.From(list, Models).Standing.Select(static brush => (brush.Entity, brush.HeadNode))
            .ShouldBe(stops ? [(Subject, 7)] : []);
    }

    /// <summary>`COLLISION_GROUP_DEBRIS` meets NONE and PUSHAWAY alone (`gamerules.cpp:692-717`): a flame passes a door of group 4 or 15.</summary>
    [TestCase(0, true)]
    [TestCase(17, true)]
    [TestCase(4, false)]
    [TestCase(15, false)]
    public void MetByDebris_ASolidPieceOfAGroup_IsByTheRule(int group, bool met)
    {
        ClientEntityList list = new(_ => false);
        Placed(list, Subject).Collision = new SceneCollision(1, 0, group) { Maxs = (8f, 8f, 8f) };

        SolidBrushEntities brushes = SolidBrushEntities.From(list, Models);

        (brushes.Standing.Count, brushes.MetByDebris.Count).ShouldBe((1, met ? 1 : 0));
    }

    /// <summary>
    /// Out of the partition: "so we won't collide against it" (`c_baseentity.cpp:2116-2127`), and not drawn. A decal sent for it still goes into its model.
    /// </summary>
    [TestCase(false)]
    [TestCase(true)]
    public void From_ADormantEntity_StopsNothingAndIsNotDrawn(bool dormant)
    {
        ClientEntityList list = new(_ => false);
        Placed(list, Subject).IsDormant = dormant;

        SolidBrushEntities brushes = SolidBrushEntities.From(list, Models);

        (brushes.Standing.Count, brushes.Of(Subject)?.Drawn).ShouldBe((dormant ? 0 : 1, !dormant));
    }

    /// <summary>A door that opened to `FSOLID_NOT_SOLID` stops nothing and still carries its decals.</summary>
    [Test]
    public void Of_AnEntityThatIsNotSolid_IsWhereItStands()
    {
        ClientEntityList list = new(_ => false);
        Placed(list, Subject).Collision = new SceneCollision(1, 4, 0) { Maxs = (8f, 8f, 8f) };

        SolidBrushEntities brushes = SolidBrushEntities.From(list, Models);

        (brushes.Standing.Count, brushes.Of(Subject)?.Origin, brushes.Of(Train)).ShouldBe((0, new Vector3(10f, 20f, 30f), null));
    }

    /// <summary>
    /// `GetAbsOrigin()` and `GetAbsAngles()`: a brush hung from a train that has turned a quarter to the left stands to the train's left
    /// and turned with it.
    /// </summary>
    [Test]
    public void From_ABrushOnATrain_StandsWhereTheTrainCarriesIt()
    {
        ClientEntityList list = new(_ => false);
        ClientEntity train = list.Create(Train);
        train.IsDormant = false;
        train.Origin[0] = 100f;
        train.Angles[1] = 90f;
        Placed(list, Subject).MoveParent = train;

        SolidBrush brush = SolidBrushEntities.From(list, Models).Standing.ShouldHaveSingleItem();

        Vector3.Distance(brush.Origin, new Vector3(80f, 10f, 30f)).ShouldBeLessThan(0.001f);
        Vector3.Distance(brush.Angles, new Vector3(0f, 90f, 0f)).ShouldBeLessThan(0.001f);
    }

    [Test]
    public void Standing_SeveralEntities_AreInEntityOrder()
    {
        ClientEntityList list = new(_ => false);
        Placed(list, Subject);
        Placed(list, Train);

        SolidBrushEntities.From(list, Models).Standing.Select(static brush => brush.Entity).ShouldBe([Train, Subject]);
    }

    /// <summary>A solid door of the map's model 1, at (10, 20, 30).</summary>
    private static ClientEntity Placed(ClientEntityList list, int index)
    {
        ClientEntity entity = list.Create(index);
        entity.IsDormant = false;
        entity.ClassName = "CBaseDoor";
        entity.ModelPath = "*1";
        entity.LoadedModelPath = "*1";
        entity.Collision = new SceneCollision(1, 0, 0) { Maxs = (8f, 8f, 8f) };
        (entity.Origin[0], entity.Origin[1], entity.Origin[2]) = (10f, 20f, 30f);
        return entity;
    }
}
