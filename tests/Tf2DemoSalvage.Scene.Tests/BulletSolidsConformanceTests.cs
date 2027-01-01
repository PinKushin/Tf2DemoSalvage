using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// Which solid entities a client's bullet meets and where (B964): `CTraceFilterSimple` (`util_shared.cpp:288-314`) and
/// `ClipRayToCollideable` (engine.dll `0x18018f510`).
/// </summary>
/// <remarks>The bullet flies from the origin along +x for 1000 units; an entity stands at 300, its box 30 about it.</remarks>
public sealed class BulletSolidsConformanceTests
{
    private const int Shooter = 1;
    private const int Red = 2;
    private const int Thing = 50;

    private static readonly Vector3 End = new(1000f, 0f, 0f);

    private static SceneProp Entity(int type = 2, string className = "CObjectDispenser", float yaw = 0f, float width = 30f) =>
        new(Thing, "models/solid.mdl", SceneModelKind.Studio, new ScenePose { X = 300f, Yaw = yaw }, ClassName: className)
        {
            Collision = new SceneCollision(type, 0, 0) { Mins = (-30f, -width, -30f), Maxs = (30f, width, 30f) },
            TeamNumber = Red,
        };

    private static SolidStrike? Struck(
        SceneProp prop, (float Fraction, Vector3 Normal, string? SurfaceProp)? hitboxes, (float Fraction, Vector3 Normal)? collide = null) =>
        BulletSolids.First(
            BulletSolids.Of([prop], Shooter, spared: null), Vector3.Zero, End, 1f, (_, _, _) => hitboxes, (_, _, _) => collide);

    [Test]
    public void First_AHitbox_IsWhereItStopped() =>
        Struck(Entity(), (0.29f, -Vector3.UnitX, "metal")).ShouldBe(new SolidStrike(Entity(), 0.29f, -Vector3.UnitX, "metal"));

    /// <remarks>`ClipRayToHitboxes` answers for a line that misses them, so the box is never asked.</remarks>
    [Test]
    public void First_AMissedHitboxInsideTheBox_IsAMiss() => Struck(Entity(), (1f, default, null)).ShouldBeNull();

    /// <remarks>`ClipRayToBBox` stands in only for one whose hitboxes could not be tested.</remarks>
    [Test]
    public void First_NoHitboxesToTest_IsTheBox() => Struck(Entity(), null).ShouldNotBeNull().Fraction.ShouldBe(0.27f, 0.0001f);

    /// <remarks>On `SOLID_VPHYSICS` the vcollide's trace stands and takes the hitbox's surface; through its gaps the bullet flies on.</remarks>
    [Test]
    public void First_AVphysicsEntity_IsWhereItsCollideStoppedWithTheHitboxsSurface()
    {
        Struck(Entity(type: 6), (0.29f, -Vector3.UnitX, "metal"), (0.31f, Vector3.UnitY)).ShouldNotBeNull()
            .ShouldBe(new SolidStrike(Entity(type: 6), 0.31f, Vector3.UnitY, "metal"));
        Struck(Entity(type: 6), (0.29f, -Vector3.UnitX, "metal"), collide: null).ShouldBeNull();
    }

    /// <remarks>
    /// The partition box is the bounds turned with an entity whose bounds are its own, and a unit wider all round
    /// (`collisionproperty.cpp:1424-1431`): 100 wide in y and 30 in x, a quarter turn leaves 30 in y. A `SOLID_BBOX` entity's
    /// never turns. The bullet passes the entity's middle by y.
    /// </remarks>
    [TestCase(6, 60f, false)]
    [TestCase(6, 31.5f, false)]
    [TestCase(6, 30.5f, true)]
    [TestCase(2, 60f, true)]
    [TestCase(2, 101.5f, false)]
    [TestCase(2, 100.5f, true)]
    public void First_ATurnedEntity_IsReachedByItsTurnedBounds(int type, float aside, bool reached)
    {
        Vector3 off = new(0f, aside, 0f);

        SolidStrike? struck = BulletSolids.First(
            BulletSolids.Of([Entity(type, yaw: 90f, width: 100f)], Shooter, spared: null), off, End + off, 1f,
            static (_, _, _) => (0.29f, default, "metal"), static (_, _, _) => (0.29f, default));

        (struck is not null).ShouldBe(reached);
    }

    /// <remarks>The groups a trace of `COLLISION_GROUP_NONE` passes, and their neighbours it does not (`gamerules.cpp:676`, `tf_gamerules.cpp:18061`).</remarks>
    [TestCase(1, 0)]
    [TestCase(10, 0)]
    [TestCase(12, 0)]
    [TestCase(14, 0)]
    [TestCase(25, 0)]
    [TestCase(2, 1)]
    [TestCase(11, 1)]
    [TestCase(13, 1)]
    [TestCase(24, 1)]
    [TestCase(26, 1)]
    public void Of_ACollisionGroup_IsMetByATraceOfNone(int group, int met) =>
        BulletSolids.Of([Entity() with { Collision = new SceneCollision(2, 0, group) { Maxs = (1f, 1f, 1f) } }], Shooter, spared: null)
            .Count.ShouldBe(met);

    /// <remarks>`USE_SPECIFIED_BOUNDS` (`collisionproperty.cpp:1155-1158`): the box it is found by, not the one it collides by, and never turned.</remarks>
    [TestCase(80f, true)]
    [TestCase(82f, false)]
    public void First_AnEntityOfSpecifiedBounds_IsReachedByThem(float aside, bool reached)
    {
        SceneProp boss = Entity(yaw: 90f) with
        {
            Collision = new SceneCollision(6, 1, 0) { Maxs = (1f, 1f, 1f), Surrounding = ((-10f, -80f, -10f), (10f, 80f, 10f)) },
        };
        Vector3 off = new(0f, aside, 0f);

        (BulletSolids.First(
            BulletSolids.Of([boss], Shooter, spared: null), off, End + off, 1f,
            static (_, _, _) => (0.3f, default, null), static (_, _, _) => null) is not null).ShouldBe(reached);
    }

    /// <remarks>Found by the box it specifies, met by the one it collides by: `ClipRayToBBox` reads `OBBMins`, 30 short of 300.</remarks>
    [Test]
    public void First_AnEntityOfSpecifiedBoundsWithNoHitboxes_StopsTheBulletAtItsCollisionBox()
    {
        SceneProp boss = Entity();
        boss = boss with { Collision = boss.Collision!.Value with { Surrounding = ((-100f, -100f, -100f), (100f, 100f, 100f)) } };

        Struck(boss, null).ShouldNotBeNull().Fraction.ShouldBe(0.27f, 0.0001f);
    }

    /// <remarks>`IsPointSized()` (`c_baseentity.cpp:3592-3596`): a rocket is sent with no size, so nothing meets it.</remarks>
    [Test]
    public void Of_AnEntityOfNoSize_IsNotMet() =>
        BulletSolids.Of([Entity() with { Collision = new SceneCollision(2, 0, 24) }], Shooter, spared: null).ShouldBeEmpty();

    /// <remarks>
    /// `TraceToStudio` tests a scaled model unscaled (`bone_setup.cpp:5348-5385`): ten about its bone, half size, the hitbox
    /// stops a bullet five short of its middle and lets one six aside by.
    /// </remarks>
    [TestCase(0f, 0.295f)]
    [TestCase(6f, 1f)]
    public void Strike_AModelAtHalfScale_IsStruckOnItsHalfSizedHitbox(float aside, float fraction)
    {
        PropModels.ModelFrames model = new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"),
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-10f), new Vector3(10f), 0x1)]]);
        HostBodies bodies = new(_ => model);
        SceneProp half = Entity() with { Pose = new ScenePose { X = 300f, Scale = 0.5f } };

        bodies.Strike(
                new ShotPoses([], new StubAppearance(), 0d) { Entity = _ => half }, Thing, new Vector3(0f, aside, 0f), new Vector3(1000f, 0f, 0f))
            .ShouldNotBeNull().Fraction.ShouldBe(fraction, 0.0001f);
    }

    /// <summary>An entity's boneless model carries its decals by its matrix; a skinned one's go by its bones, a static prop's stay put.</summary>
    [TestCase(Thing, false, true)]
    [TestCase(Thing, true, false)]
    [TestCase(PropModels.FirstStaticPropEntityIndex + 4, false, false)]
    public void PlacementFor_AnInstance_IsItsMatrixOnlyWithoutBones(int entity, bool bones, bool placed)
    {
        float[] matrix = [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f, 5f, 6f, 7f, 1f];
        ModelInstance instance = new("models/solid.mdl", matrix, null, null, Bones: bones ? [new float[12]] : null) { EntityIndex = entity };

        ModelDecals.PlacementFor(instance).ShouldBe(placed ? matrix : null);
    }

    /// <remarks>
    /// A model of one pose is baked with no skeleton kept, and the engine poses it like any other: its hitbox rides its bone,
    /// ten up the model's own +x, and that turns a quarter with the entity to ten along the world's +y. A decal's one bone is
    /// where it stands.
    /// </remarks>
    [Test]
    public void Strike_AModelBakedInItsOnePose_IsItsHitboxOnItsBoneWhereItStands()
    {
        PropModels.ModelFrames baked = new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Hitboxes: [[new StudioHitbox(0, 0, new Vector3(-2f), new Vector3(2f), 0x1) { SurfaceProp = "metal" }]])
        {
            BakedBones = [[1f, 0f, 0f, 10f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 0f]],
        };
        HostBodies bodies = new(_ => baked);
        ShotPoses shot = new([], new StubAppearance(), 0d) { Entity = static _ => Entity(yaw: 90f) };

        (float fraction, Vector3 normal, string? surface) =
            bodies.Strike(shot, Thing, new Vector3(0f, 10f, 0f), new Vector3(1000f, 0f, 0f)).ShouldNotBeNull();
        fraction.ShouldBe(0.298f, 0.0001f);
        normal.X.ShouldBe(-1f, 0.0001f);
        surface.ShouldBe("metal");
        bodies.Strike(shot, Thing, Vector3.Zero, new Vector3(1000f, 0f, 0f)).ShouldNotBeNull().Fraction.ShouldBe(1f, "through where the bone is not");

        DecalSkin skin = bodies.Skin(shot, Thing).ShouldNotBeNull();
        (skin.Bones.ShouldHaveSingleItem()[3], skin.Vertices[0].WeightA).ShouldBe((300f, 1f));
    }

    /// <summary>A player no view draws has his bones yet (`C_BaseAnimating::GetAttachment`, B1374): his head's attachment, 75 up, where he stands.</summary>
    [TestCase(1, true)]
    [TestCase(2, false)]
    public void UndrawnPlayerPoint_OfOneJustKilled_IsHisAttachmentWhereHeStands(int number, bool there)
    {
        PropModels.ModelFrames model = new(
            [new PropVertex[] { new(1f, 0f, 0f, 0f, 0f, 3), new(0f, 1f, 0f, 1f, 0f, 3), new(0f, 0f, 1f, 0f, 1f, 3) }],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"))
        {
            Attachments = [new StudioAttachment("head", 0u, 0, [1f, 0f, 0f, 0f, 0f, 1f, 0f, 0f, 0f, 0f, 1f, 75f])],
        };
        ScenePlayer killed = new(5, 300f, 40f, 10f, Red, Health: 0, PlayerClass: 3, LifeState: 2, Drawn: false);

        ParticleControlPoint? point = new HostBodies(_ => model).UndrawnPlayerPoint(killed, new StubAppearance(), 1d, number);

        point?.At.ShouldBe(new Vector3(300f, 40f, 85f));
        point.HasValue.ShouldBe(there);
    }

    [Test]
    public void First_BehindTheWorld_IsNothing() =>
        BulletSolids.First(
            BulletSolids.Of([Entity()], Shooter, spared: null), Vector3.Zero, End, 0.2f,
            static (_, _, _) => (0.29f, default, null), static (_, _, _) => null).ShouldBeNull();

    /// <remarks>`CTraceFilterIgnoreFriendlyCombatItems` passes his team's `IsCombatItem()`s: a revive marker and a shield, no building.</remarks>
    [TestCase("CTFReviveMarker", Red, 0)]
    [TestCase("CTFMedigunShield", Red, 0)]
    [TestCase("CTFMedigunShield", 3, 1)]
    [TestCase("CObjectDispenser", Red, 1)]
    public void Of_InMannVsMachine_PassesHisTeamsCombatItemsAlone(string className, int spared, int met) =>
        BulletSolids.Of([Entity(className: className)], Shooter, spared).Count.ShouldBe(met);
}
