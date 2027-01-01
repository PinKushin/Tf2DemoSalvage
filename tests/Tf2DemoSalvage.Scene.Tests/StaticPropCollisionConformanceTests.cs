using System.Collections.Generic;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// A line against a solid static prop — engine.dll `ClipRayToCollideable` (`0x18018f510`): a `SOLID_VPHYSICS` collideable is
/// traced against its vcollide's first solid, placed at the prop's origin and angles, and a studio model's hit takes the
/// MDL's own `$surfaceprop`.
/// </summary>
/// <remarks>
/// The box is one ledge whose IVP half-extents are 1, 0.1 and 0.25 metres. IVP's axes are Source's (x, −z, y), so in Source
/// inches it runs ±39.37 along x, ±9.8425 along y and ±3.937 along z.
/// </remarks>
public sealed class StaticPropCollisionConformanceTests
{
    private static readonly (float X, float Y, float Z) From = (0f, 0f, 0f);
    private static readonly (float X, float Y, float Z) To = (200f, 0f, 0f);

    [Test]
    public void Trace_ALineIntoAnUnturnedProp_StopsOnItsNearFaceWithThePropsSurface()
    {
        StaticPropCollision props = Props(yaw: 0f);

        StaticPropHit hit = props.Trace(From, To).ShouldNotBeNull();

        // Enters at x = 100 − 39.37, and stops the epsilon before it.
        hit.Fraction.ShouldBe((100f - 39.370079f - Epsilon) / 200f, 1e-5f);
        hit.Normal.X.ShouldBe(-1f, 1e-5f);
        hit.SurfaceProp.ShouldBe(7);
        hit.StartSolid.ShouldBeFalse();
    }

    /// <summary>`TraceBox`'s 1/32 (`vphysics.dll` `0x18002d25d`), B1390.</summary>
    private const float Epsilon = 0.03125f;

    /// <remarks>
    /// From inside, whether it leaves or not: the fraction 0, no normal, `allsolid` and `startsolid` (`vphysics.dll` `0x18002eb96-0x18002eb9f`, B1390).
    /// </remarks>
    [TestCase(101f)]
    [TestCase(200f)]
    public void Trace_ALineFromInsideAProp_StartsSolid(float to)
    {
        StaticPropHit hit = Props(yaw: 0f).Trace((100f, 0f, 0f), (to, 0f, 0f)).ShouldNotBeNull();

        hit.ShouldBe(new StaticPropHit(0f, Vector3.Zero, 7, 0, StartSolid: true));
    }

    /// <remarks>Nearer than the epsilon it is a hit at 0 with its normal, and no start inside: `maxss` after the epsilon is taken.</remarks>
    [Test]
    public void Trace_ALineFromLessThanTheEpsilonAway_IsAHitAtZero()
    {
        StaticPropHit hit = Props(yaw: 0f).Trace((100f - 39.38f, 0f, 0f), To).ShouldNotBeNull();

        hit.Fraction.ShouldBe(0f);
        hit.Normal.X.ShouldBe(-1f, 1e-5f);
        hit.StartSolid.ShouldBeFalse();
    }

    /// <remarks>The level's trace carries it, as `CEngineTrace::TraceRay` merges the collideable's (B681).</remarks>
    [Test]
    public void Trace_OfALevelFromInsideAProp_StartsSolid()
    {
        MapLevel level = new(null, null, null, new Dictionary<int, string>(), null, null, null, [], [], [], [], null, new VertexNormals([], []))
        {
            StaticProps = Props(yaw: 0f),
        };

        BspTrace trace = level.Trace((100f, 0f, 0f), (200f, 0f, 0f), (0f, 0f, 0f), BspLeafTree.MaskSolid, []);

        (trace.Fraction, trace.StartSolid, trace.AllSolid, trace.StaticProp).ShouldBe((0f, true, true, 0));
    }

    [Test]
    public void Trace_ALineIntoAPropYawedNinety_MeetsItsNarrowSide()
    {
        // Yawed 90°, the prop's local y lies along world x, so the near face is 9.8425 short of its origin.
        Props(yaw: 90f).Trace(From, To).ShouldNotBeNull().Fraction.ShouldBe((100f - 9.8425197f - Epsilon) / 200f, 1e-5f);
    }

    [Test]
    public void Trace_ABoxSweptInto_StopsItsHalfWidthSooner()
    {
        // A 16-wide box's leading face touches the prop 8 units before its centre would.
        Props(yaw: 0f).Trace(From, To, halfExtent: 8f).ShouldNotBeNull().Fraction.ShouldBe((100f - 39.370079f - 8f - Epsilon) / 200f, 1e-5f);
    }

    [Test]
    public void Trace_ABoxPassingAboveByLessThanItsHalfWidth_IsStopped()
    {
        // The prop's top is at z = 3.937; a box centred 10 up with half-width 8 reaches down to 2.
        Props(yaw: 0f).Trace((0f, 0f, 10f), (200f, 0f, 10f), halfExtent: 8f).ShouldNotBeNull();
    }

    [Test]
    public void Trace_ABoxAboveWithAShortZExtent_MissesWhereAWideOneIsStopped()
    {
        // `Ray_t::m_Extents` is per axis (`cmodel.h:66`). The prop's top is 3.937: a box 10 up reaching 5 down clears it,
        // one reaching 7 down does not — and a cube of the wide box's x extent, 8, would have stopped both.
        Props(yaw: 0f).Trace((0f, 0f, 10f), (200f, 0f, 10f), (8f, 8f, 5f), BspLeafTree.MaskSolid).ShouldBeNull();
        Props(yaw: 0f).Trace((0f, 0f, 10f), (200f, 0f, 10f), (8f, 8f, 7f), BspLeafTree.MaskSolid).ShouldNotBeNull();
    }

    [Test]
    public void Trace_ABoxAlongXWithThreeExtents_StopsByItsXExtent() =>
        Props(yaw: 0f).Trace(From, To, (8f, 2f, 1f), BspLeafTree.MaskSolid).ShouldNotBeNull()
            .Fraction.ShouldBe((100f - 39.370079f - 8f - Epsilon) / 200f, 1e-5f);

    [Test]
    public void Trace_ABoxNarrowInYPastAYawedPropsCorner_IsBoundedByTheYBevel()
    {
        // Yawed 45°, the diamond reaches y = 34.80. A box 8 deep in y centred at 43.5 clears it by 0.7 on the y bevel; the
        // face planes alone meet at y = 62.8 for this box, and a cube of its 20 x extent would reach down to 23.5. For a
        // one-hull prop the prop's own grown bounds reject it first, so this holds those bounds, not the hull's y bevel.
        Props(yaw: 45f).Trace((0f, 43.5f, 0f), (200f, 43.5f, 0f), (20f, 8f, 8f), BspLeafTree.MaskSolid).ShouldBeNull();
    }

    [Test]
    public void Trace_AMaskWithoutSolid_PassesThroughAProp() =>
        Props(yaw: 0f).Trace(From, To, (0f, 0f, 0f), BspLeafTree.ContentsWater).ShouldBeNull();

    [Test]
    public void Trace_ABoxClearOfThePropByMoreThanItsHalfWidth_MissesIt()
    {
        // The prop reaches y = 9.84; a box centred at y = 19 with half-width 8 reaches down to 11.
        Props(yaw: 0f).Trace((0f, 19f, 0f), (200f, 19f, 0f), halfExtent: 8f).ShouldBeNull();
    }

    [Test]
    public void Trace_ABoxPastAYawedPropsCorner_MissesWhereTheFacePlanesAloneWouldStopIt()
    {
        // Yawed 45°, the prop is a diamond in x-y. A box whose corner comes near the diamond's side corner but not onto
        // it is cut by the pushed-out face planes' intersection unless the axis bevels bound it: the diamond's y reach is
        // (39.37 + 9.84)·sin 45° = 34.80, so a box centred at y = 43.5 with half-width 8 clears it by 0.7.
        Props(yaw: 45f).Trace((0f, 43.5f, 0f), (200f, 43.5f, 0f), halfExtent: 8f).ShouldBeNull();
    }

    /// <remarks>
    /// **A ledge's point array can be shared with its siblings** (`ladder001`'s ten ledges index one array), so points the
    /// ledge's own triangles never name must not decide which way is outward or how far it reaches. Here the box's array
    /// carries a far point at x = +50 m that no triangle uses: taken into the middle, it turned every face normal inward
    /// on its side and a box far from the prop started "inside" it — 189 of 267 footsteps on f12.
    /// </remarks>
    [Test]
    public void Trace_ALedgeWithUnusedSharedPoints_IsBoundedByItsOwnTriangles()
    {
        StaticPropCollision props = StaticPropCollision.From([Prop(0f)], _ => Collide(unused: new Vector3(50f, 0f, 0f)), _ => 7);

        props.Trace((1000f, 0f, 0f), (1000f, 0f, -100f), halfExtent: 24f).ShouldBeNull();
        props.Trace(From, To).ShouldNotBeNull().Fraction.ShouldBe((100f - 39.370079f - Epsilon) / 200f, 1e-5f);
    }

    /// <remarks>`trace.hitbox` is the prop's lump index plus one, so the non-solid props before it still count.</remarks>
    [Test]
    public void Trace_APropAfterNonSolidOnes_ReportsItsLumpIndex() =>
        StaticPropCollision.From([Prop(0f) with { Solid = 0 }, Prop(0f) with { Solid = 0 }, Prop(0f)], _ => Collide(), _ => 7)
            .Trace(From, To).ShouldNotBeNull().Prop.ShouldBe(2);

    [Test]
    public void Trace_ALinePassingAbove_MissesIt() =>
        Props(yaw: 0f).Trace((0f, 0f, 10f), (200f, 0f, 10f)).ShouldBeNull();

    [Test]
    public void Trace_ANonSolidProp_IsNotThere() =>
        StaticPropCollision.From([Prop(0f) with { Solid = 0 }], _ => Collide(), _ => 7).Trace(From, To).ShouldBeNull();

    private static StaticPropCollision Props(float yaw) => StaticPropCollision.From([Prop(yaw)], _ => Collide(), _ => 7);

    private static BspStaticProp Prop(float yaw) =>
        new("models/props/box.mdl", 100f, 0f, 0f, 0f, yaw, 0f, 1f, Solid: 6);

    /// <summary>The fixture's one-ledge box: ±39.37 by ±9.84 by ±3.94 inches in Source.</summary>
    internal static IvpStaticPropCollide Collide(Vector3? unused = null)
    {
        List<Vector3> points = [];

        foreach (float x in new[] { -1f, 1f })
        {
            foreach (float y in new[] { -0.1f, 0.1f })
            {
                foreach (float z in new[] { -0.25f, 0.25f })
                {
                    points.Add(new Vector3(x, y, z));
                }
            }
        }

        // Point index = 4·x + 2·y + z over the ± bits; two triangles per face, wound either way.
        (int, int, int)[] triangles =
        [
            (0, 1, 3), (0, 3, 2), (4, 5, 7), (4, 7, 6),
            (0, 1, 5), (0, 5, 4), (2, 3, 7), (2, 7, 6),
            (0, 2, 6), (0, 6, 4), (1, 3, 7), (1, 7, 5),
        ];

        if (unused is { } far)
        {
            points.Add(far);
        }

        PhysicsLedge ledge = new(points, triangles, [], [], [], Vector3.Zero, 1.1f);

        return new IvpStaticPropCollide(PhysicsLedgeTree.ForLedge(ledge), "metal");
    }
}
