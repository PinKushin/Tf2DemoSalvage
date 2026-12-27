using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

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

    /// <summary>
    /// `GetParentToWorldTransform` (`c_baseentity.cpp:4330-4342`, B942): a brush hung from a prop's attachment is carried by the
    /// attachment's own bone, not by where the prop stands. The attachment is one unit along the prop's X and turned a quarter to the
    /// left, so a brush ten along its X stands one along and ten to the left of the prop, turned with it. The host plays a real frame,
    /// and the bones are posed as the viewer's bullets pose them. The controls each differ by one thing: a number the model has no
    /// attachment for, no attachment named, and no map's models to ask, all of which stand by the prop's own place.
    /// </summary>
    /// <param name="attachment">`m_iParentAttachment`.</param>
    /// <param name="models">Whether the map's models are there to be asked.</param>
    /// <param name="carried">Whether the attachment carries it.</param>
    [TestCase(1, true, true)]
    [TestCase(2, true, false)]
    [TestCase(0, true, false)]
    [TestCase(1, false, false)]
    public void From_ABrushHungFromAnAttachment_StandsWhereTheAttachmentCarriesIt(int attachment, bool models, bool carried)
    {
        const int Prop = SyntheticProp.PropEntityIndex;
        HostBodies bodies = new(path => path == SyntheticProp.ModelPath ? Hinged() : null);
        DemoMoments moments = OpenedDemo.Moments(
            SyntheticProp.DemoWithMotion([.. Enumerable.Range(0, 20).Select(tick => (tick, 1000 + tick, (int?)(1000 + tick), (float?)(tick * 20f), true))]),
            () => new ClientEntityList(_ => false) { AttachmentToWorld = models ? (host, entity, number) => Doubled(bodies.AttachmentToWorld(host, entity, number)) : null });
        using DemoPlayback playback = moments.Playback;
        moments.Run(8d, playing: true);
        ClientEntityList list = moments.Host.ShouldNotBeNull().Entities.ShouldNotBeNull();
        ClientEntity brush = Placed(list, Subject);
        (brush.Origin[0], brush.Origin[1], brush.Origin[2]) = (10f, 0f, 0f);
        brush.MoveParent = list.Get(Prop);
        brush.ParentAttachment = attachment;

        // Half a tick on, so no packet is read: one that does not name the brush would make it dormant.
        moments.Run(8.5, playing: true);

        (float x, float y, float z) = list.Get(Prop).ShouldNotBeNull().LocalOrigin;
        SolidBrush standing = SolidBrushEntities.From(list, Models).Standing.ShouldHaveSingleItem();
        Vector3.Distance(standing.Origin, new Vector3(x, y, z) + (carried ? new Vector3(1f, 10f, 0f) : new Vector3(10f, 0f, 0f))).ShouldBeLessThan(0.001f);
        Vector3.Distance(standing.Angles, new Vector3(0f, carried ? 90f : 0f, 0f)).ShouldBeLessThan(0.001f);
    }

    /// <summary>As a prop of twice the size sets its bones up: TF2 takes the attachment's origin and angles alone, so its size does not carry (`:4337`).</summary>
    private static float[]? Doubled(float[]? placed) =>
        placed is null ? null : [.. placed.Select(static (value, at) => at % 4 == 3 ? value : value * 2f)];

    /// <summary>A model of one bone with one attachment, a unit along X and turned a quarter to the left.</summary>
    private static PropModels.ModelFrames Hinged() =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Attachments: [new StudioAttachment("hinge", 0, 0, [0f, -1f, 0f, 1f, 1f, 0f, 0f, 0f, 0f, 0f, 1f, 0f])]);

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
