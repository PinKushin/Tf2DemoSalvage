using System;
using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>What a flame's point meets beside the level (B1023): `UTIL_TraceRay( …, COLLISION_GROUP_DEBRIS )` (`tf_point_manager.cpp:323-328`).</summary>
/// <remarks>
/// `CGameRules::ShouldCollide` (`gamerules.cpp:676-717`): debris meets `COLLISION_GROUP_NONE` and `COLLISION_GROUP_PUSHAWAY` alone. The entity
/// stands at 300 in no level at all, its box 30 about it and a unit's bloat; the point flies from 0 to 1000 with 12 about it.
/// </remarks>
public sealed class FlameTracesConformanceTests
{
    private static readonly MapLevel Empty = new(
        null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []));

    private static SceneProp Entity(int group, int type = 2) =>
        new(50, "models/solid.mdl", SceneModelKind.Studio, new ScenePose { X = 300f }, ClassName: "CDynamicProp")
        {
            Collision = new SceneCollision(type, 0, group) { Mins = (-30f, -30f, -30f), Maxs = (30f, 30f, 30f) },
        };

    private static FlameHit? Met(SceneProp prop, Vector3 from, Vector3 to) =>
        FlameTraces.Through(new ShotWorld(Empty, new HitscanTracers(static _ => null), []), [], [prop])(from, to, 12f);

    /// <remarks>A player is in group 5, a building 21, a rocket 24, debris 1: none stops a flame, as TF2's burns through them.</remarks>
    [TestCase(0, true)]
    [TestCase(17, true)]
    [TestCase(1, false)]
    [TestCase(5, false)]
    [TestCase(21, false)]
    [TestCase(24, false)]
    public void Through_AnEntityOfAGroup_IsMetByDebrisRule(int group, bool met) =>
        (Met(Entity(group), Vector3.Zero, new Vector3(1000f, 0f, 0f)) is not null).ShouldBe(met);

    /// <remarks>
    /// The whole way, from a door a demo holds: a flame and the taunt camera's own trace pass one of a group of its own, `PositionCamera`'s does not.
    /// </remarks>
    [TestCase(0, true)]
    [TestCase(4, false)]
    public void ThroughAndForCamera_AHostsDoorOfAGroup_AreEachOfTheirGroup(int group, bool metByDebris)
    {
        MapLevel level = RotatedBrushTraceConformanceTests.Level() with
        {
            BrushModels = [new BspModel(default, default, default, 0, 0, 0), new BspModel(default, default, default, 1, 0, 0)],
        };
        Dictionary<string, PropertyValue> door = new(StringComparer.Ordinal)
        {
            ["m_nModelIndex"] = PropertyValue.FromInt(1),
            ["m_vecOrigin"] = PropertyValue.FromVector(100f, 0f, 0f),
            ["m_vecMaxs"] = PropertyValue.FromVector(8f, 8f, 8f),
            ["m_nSolidType"] = PropertyValue.FromInt(6),
            ["m_CollisionGroup"] = PropertyValue.FromInt(group),
        };
        using DemoHost host = SyntheticEffects.Played(
            SyntheticEffects.Demo([new SyntheticEffects.Placed(60, SyntheticEffects.DoorClass, door)], [], [], []), list: () => new ClientEntityList(_ => false));
        Vector3 to = new(200f, 0f, 0f);

        (FlameTraces.Through(new ShotWorld(level, new HitscanTracers(static _ => null), []), host)(Vector3.Zero, to, 12f) is not null).ShouldBe(metByDebris);
        TauntCameraTrace camera = FlameTraces.ForCamera(level, host);
        (camera(Vector3.Zero, to, 9f, debris: true) < 1f, camera(Vector3.Zero, to, 14f, debris: false) < 1f).ShouldBe((metByDebris, true));
    }

    /// <remarks>
    /// A building of its own collide, 39.37 before its middle: from less than the trace's 1/32 before it the hit is at 0 with the face's normal, and
    /// the flame is turned by it; only from inside is it `startsolid`, which ends a flame (B1390).
    /// </remarks>
    [TestCase(300f - 39.37f - 12.01f, false)]
    [TestCase(300f, true)]
    public void Through_ACollideFromItsFaceOrFromInside_StartsSolidFromInsideAlone(float from, bool inside)
    {
        SceneProp building = Entity(0, type: 6) with
        {
            Collision = new SceneCollision(6, 0, 0) { Mins = (-40f, -40f, -40f), Maxs = (40f, 40f, 40f) },
        };
        ShotWorld at = new(Empty, new HitscanTracers(static _ => null), []) { Collide = static _ => StaticPropCollisionConformanceTests.Collide() };

        FlameHit hit = FlameTraces.Through(at, [], [building])(new Vector3(from, 0f, 0f), new Vector3(1000f, 0f, 0f), 12f).ShouldNotBeNull();

        (hit.Fraction, hit.StartSolid).ShouldBe((0f, inside));
        hit.Normal.X.ShouldBe(inside ? 0f : -1f, 1e-5f);
    }

    [Test]
    public void Through_ABox_IsMetAtTheFaceFlownInto()
    {
        FlameHit ahead = Met(Entity(0), Vector3.Zero, new Vector3(1000f, 0f, 0f)).ShouldNotBeNull();
        ahead.Fraction.ShouldBe(0.257f, 0.002f, "300 less 30, less 12, less the box's own bloat");
        ahead.Normal.ShouldBe(-Vector3.UnitX);

        Met(Entity(0), new Vector3(300f, 0f, 500f), new Vector3(300f, 0f, -500f)).ShouldNotBeNull().Normal.ShouldBe(Vector3.UnitZ);
        Met(Entity(0), new Vector3(300f, 0f, 0f), new Vector3(400f, 0f, 0f)).ShouldNotBeNull().StartSolid.ShouldBeTrue();
        Met(Entity(0), new Vector3(0f, 60f, 0f), new Vector3(1000f, 60f, 0f)).ShouldBeNull("past it");
    }
}
