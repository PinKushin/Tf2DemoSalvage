using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The engine's decal system on the world, read out of <c>engine.dll</c> (B415).</summary>
/// <remarks>
/// **One node and one wall, so every answer is exact.** The world is a node whose plane is x = 0 carrying one face on
/// it, a 512-unit square in the y-z plane facing +x, with 1:1 texture rows (s = y, t = −z) and nothing else. A bullet
/// hole is 64 by 64 at `$decalScale` 0.16: 10.24 units across.
/// </remarks>
public sealed class WorldDecalsConformanceTests
{
    private static readonly DecalMaterial Hole = new("decals/concrete/shot1_subrect", 64, 64, 0.16f);

    /// <remarks>
    /// `R_DecalComputeBasis`, no axis: a wall (|n.z| ≤ 0.7071) takes t = (0 0 −1), then s = n × t and t = s × n; a
    /// floor takes s = (1 0 0), then t = s × n and s = n × t.
    /// </remarks>
    [Test]
    public void Basis_OnAWallAndOnAFloor_IsTheEnginesAxes()
    {
        (Vector3 s, Vector3 t) = WorldDecals.Basis(Vector3.UnitX);

        s.Y.ShouldBe(1f, 1e-5f);
        t.Z.ShouldBe(-1f, 1e-5f);

        (Vector3 fs, Vector3 ft) = WorldDecals.Basis(Vector3.UnitZ);

        fs.X.ShouldBe(1f, 1e-5f);
        ft.Y.ShouldBe(-1f, 1e-5f);
    }

    /// <remarks>
    /// A decal in the middle of the wall is the whole square: four corners 10.24 apart, centred on the shot, pushed
    /// 0.1 off the face, with coordinates spanning 0..1.
    /// </remarks>
    [Test]
    public void Shoot_TheMiddleOfAWall_PlacesTheWholeSquarePushedOffIt()
    {
        WorldDecals decals = new(Wall());

        decals.Shoot(Hole, new Vector3(0f, 100f, 100f));

        PlacedDecal placed = Placed(decals).ShouldHaveSingleItem();
        IReadOnlyList<DecalVertex> polygon = placed.Polygon;

        polygon.Count.ShouldBe(4);
        polygon.Min(v => v.Position.Y).ShouldBe(100f - 5.12f, 0.01f);
        polygon.Max(v => v.Position.Y).ShouldBe(100f + 5.12f, 0.01f);
        polygon.All(v => MathF.Abs(v.Position.X - 0.1f) < 1e-4f).ShouldBeTrue("0.1 along the plane's normal");
        polygon.Min(v => v.U).ShouldBe(0f, 1e-4f);
        polygon.Max(v => v.U).ShouldBe(1f, 1e-4f);
    }

    /// <remarks>A decal hanging over the face's edge keeps only the part on the face: half of it, cut at y = 0.</remarks>
    [Test]
    public void Shoot_AtTheEdgeOfAFace_KeepsOnlyThePartOnTheFace()
    {
        WorldDecals decals = new(Wall());

        decals.Shoot(Hole, new Vector3(0f, 0f, 100f));

        IReadOnlyList<DecalVertex> polygon = Placed(decals).ShouldHaveSingleItem().Polygon;

        polygon.Min(v => v.Position.Y).ShouldBe(0f, 0.01f);
        polygon.Max(v => v.Position.Y).ShouldBe(5.12f, 0.01f);
        polygon.Min(v => v.U).ShouldBe(0.5f, 1e-3f);
    }

    /// <remarks>The node pass tries a node's faces only within ±4 units of its plane, strictly.</remarks>
    [Test]
    public void Shoot_FiveUnitsOffTheWall_PlacesNothing()
    {
        WorldDecals decals = new(Wall());

        decals.Shoot(Hole, new Vector3(5f, 100f, 100f));

        decals.Count.ShouldBe(0);
    }

    /// <remarks>
    /// **The same spot twice is one decal**: the new one covers the old one entirely, and an overlap of 0.9 or more
    /// removes the older decal whatever `r_decal_overlap_count` says.
    /// </remarks>
    [Test]
    public void Shoot_TheSameSpotTwice_ReplacesTheOlderDecal()
    {
        WorldDecals decals = new(Wall());

        decals.Shoot(Hole, new Vector3(0f, 100f, 100f));
        decals.Shoot(Hole, new Vector3(0f, 100f, 100f));

        decals.Count.ShouldBe(1);
        Placed(decals)[0].Slot.ShouldBe(0, "the overlap is removed BEFORE a slot is sought, so the new decal reuses it");
    }

    /// <remarks>
    /// **`r_decals` caps the dynamic decals and the oldest go round a ring**: with the pool at its minimum of 64, the
    /// 65th decal takes slot 0 and the first decal is gone.
    /// </remarks>
    [Test]
    public void Shoot_OnePastTheCap_EvictsTheOldest()
    {
        WorldDecals decals = new(Wall(), maximum: 64);

        for (int index = 0; index < 65; index++)
        {
            decals.Shoot(Hole, new Vector3(0f, 20f + ((index % 16) * 20f), 20f + ((index / 16) * 20f)));
        }

        decals.Count.ShouldBe(64);
        Placed(decals).Single(one => one.Slot == 0).Polygon.Min(v => v.Position.Z)
            .ShouldBeGreaterThan(90f, "slot 0 now holds the 65th decal, in the fifth row");
    }

    private static readonly DecalMaterial Logo = new("decals/playerlogo01/f924c822", 256, 128, 1f);

    /// <remarks>
    /// `0x1800bd1c0` under the flag `0x1000`: the larger side comes down to 64 units by whole steps of 64 texels, so 256 by 128 is 64 by
    /// 32, and 64 by 64 stays; `$decalScale` is not asked (`0x1801168b0` writes 1 over it).
    /// </remarks>
    [TestCase(256, 128, 1f, 64f, 32f)]
    [TestCase(64, 64, 1f, 64f, 64f)]
    [TestCase(100, 32, 1f, 100f, 32f)]
    [TestCase(64, 64, 0.5f, 64f, 64f)]
    public void Spray_ByItsSize_SpansSixtyFourUnits(int width, int height, float scale, float across, float up)
    {
        WorldDecals decals = new(Wall());

        decals.Spray(Logo with { Width = width, Height = height, DecalScale = scale }, new Vector3(0f, 200f, 200f), 3, (0, -1));

        IReadOnlyList<DecalVertex> polygon = Placed(decals).ShouldHaveSingleItem().Polygon;
        (polygon.Max(v => v.Position.Y) - polygon.Min(v => v.Position.Y)).ShouldBe(across, 0.01f);
        (polygon.Max(v => v.Position.Z) - polygon.Min(v => v.Position.Z)).ShouldBe(up, 0.01f);
    }

    /// <remarks>`R_PlayerDecalShoot` (`0x18011d320`): his older spray goes wherever the new one lands, on no wall at all too; another's stays.</remarks>
    [Test]
    public void Spray_ASecondByTheSamePlayer_TakesHisFirstAway()
    {
        WorldDecals decals = new(Wall());
        decals.Spray(Logo, new Vector3(0f, 100f, 100f), 3, (0, -1));
        decals.Spray(Logo, new Vector3(0f, 200f, 100f), 4, (0, -1));

        decals.Spray(Logo, new Vector3(0f, 300f, 100f), 3, (0, -1));
        Middles(decals).ShouldBe([200f, 300f]);

        decals.Spray(Logo, new Vector3(0f, 300f, 100f), 3, brush: null);
        Middles(decals).ShouldBe([200f]);

        static float[] Middles(WorldDecals decals) =>
            [.. Placed(decals).Select(static one => MathF.Round(one.Polygon.Average(static at => at.Position.Y))).Order()];
    }

    /// <remarks>Flag `0x1000` is passed over by the overlap test (`0x180116b90`) and the pool's ring (`0x1801168b0`): a hole on a spray leaves it, and so does a full pool.</remarks>
    [Test]
    public void Shoot_OverASprayAndPastTheCap_NeverTakesTheSpray()
    {
        WorldDecals decals = new(Wall(), maximum: 64);
        decals.Spray(Logo with { Width = 64, Height = 64 }, new Vector3(0f, 40f, 40f), 3, (0, -1));
        decals.Shoot(Logo with { Width = 64, Height = 64 }, new Vector3(0f, 40f, 40f));
        decals.Count.ShouldBe(2, "the same spot, wholly covered");

        for (int index = 0; index < 130; index++)
        {
            decals.Shoot(Hole, new Vector3(0f, 120f + ((index % 16) * 20f), 20f + ((index / 16) * 20f)));
        }

        Placed(decals).ShouldContain(static one => one.Slot == 0 && one.Material.Width == 64 && MathF.Abs(one.Polygon.Average(static at => at.Position.Y) - 40f) < 0.1f);
        decals.Count.ShouldBe(64);
    }

    /// <remarks>
    /// Flag `0x1`, `FDECAL_PERMANENT` (engine.dll of 2026-12-23, `0x1801198b0`, `0x180119b60`): passed over as a spray is, and not among those `r_decals` counts, so a cap of 10
    /// leaves 5 of these and 10 others (B1263).
    /// </remarks>
    [Test]
    public void Shoot_PermanentAndPastTheCap_NeverGoesAndIsNotCounted()
    {
        WorldDecals decals = new(Wall(), maximum: 10);

        for (int index = 0; index < 5; index++)
        {
            decals.Shoot(Hole, new Vector3(0f, 40f + (index * 20f), 40f), 0, -1, permanent: true);
            decals.Shoot(Hole, new Vector3(0f, 40f + (index * 20f), 40f));
        }

        decals.Count.ShouldBe(10, "each under another at the same spot");

        for (int index = 0; index < 30; index++)
        {
            decals.Shoot(Hole, new Vector3(0f, 40f + ((index % 15) * 20f), 120f + ((index / 15) * 20f)));
        }

        decals.Count.ShouldBe(15);
        Placed(decals).Count(static one => one.Polygon.Max(static at => at.Position.Z) < 100f).ShouldBe(5);
    }

    /// <remarks>
    /// A Subrect's coordinates are remapped into its page. *Interpolated:* that `GetMaterialOffset`/`Scale` are the
    /// window's position and size over the atlas; the material system is closed and that pair was not read.
    /// </remarks>
    [Test]
    public void Shoot_APagedMaterial_RemapsCoordinatesIntoItsPage()
    {
        DecalMaterial paged = Hole with { Paged = true, PageOffset = (0.5f, 0.25f), PageScale = (0.125f, 0.125f) };
        WorldDecals decals = new(Wall());

        decals.Shoot(paged, new Vector3(0f, 100f, 100f));

        IReadOnlyList<DecalVertex> polygon = Placed(decals).Single().Polygon;

        polygon.Min(v => v.U).ShouldBe(0.5f, 1e-4f);
        polygon.Max(v => v.U).ShouldBe(0.625f, 1e-4f);
    }

    /// <remarks>`CalcSurfaceExtents` truncates the minimum toward zero and takes the ceiling of the maximum.</remarks>
    [Test]
    public void ExtentsOf_NegativeAndFractionalCoordinates_TruncateAndCeil()
    {
        ((int s, int t), (int es, int et)) = DecalFace.ExtentsOf(
            [new Vector3(0f, -1.5f, 2.2f), new Vector3(0f, 10.2f, 7.5f)],
            new Vector4(0f, 1f, 0f, 0f),
            new Vector4(0f, 0f, 1f, 0f));

        s.ShouldBe(-1);
        es.ShouldBe(11 - -1);
        t.ShouldBe(2);
        et.ShouldBe(8 - 2);
    }

    /// <remarks>
    /// `R_DecalShoot` into a brush model walks `model->nodes + headnode`, in the model's own frame. Here node 0 is the world,
    /// with no faces, and node 1 is a door's model holding the wall: a shot down the world's tree finds nothing, and one
    /// down the door's lands on its face and rides the door's entity.
    /// </remarks>
    [Test]
    public void Shoot_IntoABrushModelsHeadNode_LandsOnItsFaceAndRidesTheEntity()
    {
        DecalWorld wall = Wall();
        DecalWorld world = new(
            [new DecalNode(-1, -2, Vector3.UnitZ, -10000f, 0, 0), wall.Nodes[0]],
            wall.LeafFaces,
            wall.Faces);

        WorldDecals decals = new(world);

        decals.Shoot(Hole, new Vector3(0f, 100f, 100f));
        Placed(decals).ShouldBeEmpty();

        decals.Shoot(Hole, new Vector3(0f, 100f, 100f), headNode: 1, entity: 42);
        Placed(decals).ShouldHaveSingleItem().Entity.ShouldBe(42);
    }

    /// <remarks>
    /// A displacement takes its own path (`CDispInfo`, slot 8 `0x1800c6c50`, fragments at draw in `0x1800c2490`): each of its
    /// triangles is clipped to the decal's square and pushed 0.1 along the TRIANGLE's normal, and its lightmap coordinate
    /// is the displacement's own, carried through the clip. The shot lands on the diagonal of the two triangles, so the
    /// square comes back as two fragments.
    /// </remarks>
    [Test]
    public void Shoot_OntoADisplacement_ClipsItsTrianglesToTheSquare()
    {
        WorldDecals decals = new(Ground());

        decals.Shoot(Hole, new Vector3(256f, 256f, 1f));

        List<PlacedDecal> placed = Placed(decals);

        placed.Count.ShouldBe(2);
        placed.ShouldAllBe(fragment => fragment.Face == 1 && fragment.Slot == placed[0].Slot);

        List<DecalVertex> corners = [.. placed.SelectMany(static fragment => fragment.Polygon)];

        corners.ShouldAllBe(corner => MathF.Abs(corner.Position.Z - 0.1f) < 1e-4f);
        corners.Min(static corner => corner.Position.X).ShouldBe(256f - 5.12f, 0.01f);
        corners.Max(static corner => corner.Position.X).ShouldBe(256f + 5.12f, 0.01f);
        corners.Min(static corner => corner.U).ShouldBe(0f, 1e-4f);
        corners.Max(static corner => corner.U).ShouldBe(1f, 1e-4f);

        // The lightmap coordinate is the displacement's own, x / 512, carried through the clip.
        corners.ShouldAllBe(corner => MathF.Abs(corner.LightU - (corner.Position.X / 512f)) < 1e-4f);
    }

    /// <remarks>
    /// The decal pass culls back faces, so a fragment must be wound clockwise seen from above, as a map's own faces and so a
    /// brush face's decal are, whichever way the displacement's triangles are wound. **Not as <see cref="Wall"/> is**, whose
    /// corners go the other way about: this test once asked for that, and no decal on terrain was ever drawn (B969).
    /// </remarks>
    [TestCase(true)]
    [TestCase(false)]
    public void Shoot_OntoADisplacement_WindsItsFragmentsClockwiseFromAbove(bool downward)
    {
        WorldDecals decals = new(Ground(downward));

        decals.Shoot(Hole, new Vector3(256f, 256f, 1f));

        List<PlacedDecal> placed = Placed(decals);

        placed.ShouldNotBeEmpty();

        foreach (PlacedDecal fragment in placed)
        {
            // The polygon's signed area about +z, summed over every edge: a clip can leave three corners in a line.
            IReadOnlyList<DecalVertex> polygon = fragment.Polygon;
            float area = 0f;

            for (int corner = 0; corner < polygon.Count; corner++)
            {
                Vector3 from = polygon[corner].Position;
                Vector3 to = polygon[(corner + 1) % polygon.Count].Position;

                area += (from.X * to.Y) - (to.X * from.Y);
            }

            area.ShouldBeLessThan(0f);
        }
    }

    /// <remarks>
    /// `CDispInfo`'s method 8 (`0x1800c9590` of 2026-12-23): where more than `0x1f` are there already the oldest goes, whatever its flags, so a displacement holds 32
    /// (31 here until B1263). The shots are 20 units apart, too far for the overlap pass to replace one with another.
    /// </remarks>
    [TestCase(32, 0)]
    [TestCase(33, 1)]
    public void Shoot_OntoOneDisplacementPastThirtyTwo_DropsItsOldestEvenAPermanentOne(int shots, int oldest)
    {
        WorldDecals decals = new(Ground());

        for (int shot = 0; shot < shots; shot++)
        {
            decals.Shoot(Hole, new Vector3(20f + (20f * (shot % 16)), 20f + (40f * (shot / 16)), 1f), 0, -1, permanent: true);
        }

        int[] held = [.. Placed(decals).Select(static fragment => fragment.Slot).Distinct().Order()];
        (held.Length, held[0]).ShouldBe((32, oldest));
    }

    /// <remarks>A pool of permanent decals alone has none for the ring to take, and the engine then takes slot 0 (`0x1801198b0`: "no free slot", once, and on).</remarks>
    [Test]
    public void Shoot_IntoAPoolOfPermanentOnesAlone_TakesTheFirstSlot()
    {
        WorldDecals decals = new(Wall(), maximum: 64);

        for (int index = 0; index < 65; index++)
        {
            decals.Shoot(Hole, new Vector3(0f, 20f + ((index % 16) * 20f), 20f + ((index / 16) * 20f)), 0, -1, permanent: index < 64);
        }

        decals.Count.ShouldBe(64);
        Placed(decals).Single(static one => one.Slot == 0).Polygon.Min(static at => at.Position.Z).ShouldBeGreaterThan(90f, "the last one's, in the fifth row");
    }

    private static List<PlacedDecal> Placed(WorldDecals decals)
    {
        List<PlacedDecal> placed = [];

        decals.Placed(placed);

        return placed;
    }

    /// <summary>
    /// <see cref="Wall"/> and a flat 512-unit displacement floor at z = 0 on face 1, two triangles split along x = y, its
    /// lightmap coordinates x / 512 and y / 512.
    /// </summary>
    private static DecalWorld Ground(bool downward = false)
    {
        DecalWorld wall = Wall();
        Vector3[] corners = [new(0f, 0f, 0f), new(512f, 0f, 0f), new(512f, 512f, 0f), new(0f, 512f, 0f)];
        Vector4 s = new(1f, 0f, 0f, 0f);
        Vector4 t = new(0f, -1f, 0f, 0f);
        ((int, int) mins, (int, int) extents) = DecalFace.ExtentsOf(corners, s, t);
        DecalFace floor = new(1, corners, Vector3.UnitZ, 0f, s, t, mins, extents, false, true, false, default);

        static DisplacementCorner At(float x, float y) => new(new Vector3(x, y, 0f), x / 512f, y / 512f);

        return wall with
        {
            Faces = [wall.Faces[0], floor],
            Displacements =
            [
                new DecalDisplacement(
                    1,
                    Vector3.Zero,
                    new Vector3(512f, 512f, 0f),
                    downward
                        ? [At(0f, 0f), At(512f, 512f), At(512f, 0f), At(0f, 0f), At(0f, 512f), At(512f, 512f)]
                        : [At(0f, 0f), At(512f, 0f), At(512f, 512f), At(0f, 0f), At(512f, 512f), At(0f, 512f)]),
            ],
        };
    }

    /// <summary>One node on the plane x = 0, holding one 512-unit wall face; both children are empty leaves.</summary>
    internal static DecalWorld Wall() => DecalWall.World();
}
