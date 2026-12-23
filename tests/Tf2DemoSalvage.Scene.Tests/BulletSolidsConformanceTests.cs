using System;
using System.Collections.Generic;
using System.Numerics;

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
    /// The partition box is the bounds turned with an entity whose bounds are its own: 100 wide in y, a quarter turn puts that
    /// width along the bullet, which then meets it 100 sooner. A `SOLID_BBOX` entity's never turns.
    /// </remarks>
    [TestCase(6, 0.2f)]
    [TestCase(2, 0.27f)]
    public void First_ATurnedEntity_IsReachedByItsTurnedBounds(int type, float fraction) =>
        Struck(Entity(type, yaw: 90f, width: 100f), null, (0.2f, default)).ShouldNotBeNull().Fraction.ShouldBe(fraction, 0.0001f);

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
