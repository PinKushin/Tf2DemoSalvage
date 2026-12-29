using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The engine's occlusion system (B1229), read in disassembly: <see cref="ViewOccluders"/> and <see cref="OccluderEdges"/> name the functions.
/// </summary>
/// <remarks>
/// The eye is at the origin and looks along x, 90 degrees each way, so a slope of -1 to 1 is in view. A wall is a face a hundred units on, unless
/// said, given by the slopes it spans; a box is ten units deep and begins two hundred on, given the same way.
/// </remarks>
public sealed class MapOccludersConformanceTests
{
    private const float Wall = 100f, Behind = 200f;
    private const int Here = 3;

    private static readonly OcclusionSettings Shipped = new(Enabled: true);

    private static readonly FreeCamera Eye = new() { Origin = (0f, 0f, 0f), Angles = (0f, 0f, 0f), FieldOfView = 90f, Aspect = 1f };

    /// <summary>A wall across half the view hides what is all behind it.</summary>
    [TestCase(-0.1f, 0.1f, -0.1f, 0.1f, true)]
    [TestCase(-0.3f, -0.1f, 0.2f, 0.4f, true)]
    [TestCase(0.4f, 0.6f, 0f, 0.1f, false, Description = "past its side")]
    [TestCase(0f, 0.1f, 0.4f, 0.6f, false, Description = "over its top")]
    [TestCase(0f, 0.1f, -0.6f, -0.4f, false, Description = "under it")]
    [TestCase(0.6f, 0.7f, 0f, 0.1f, false, Description = "beside it")]
    public void Hides_ABoxBeyondAWall_IsWhetherAllOfItIsBehind(float left, float right, float bottom, float top, bool hidden) =>
        Hidden(Box(left, right, bottom, top), WallAt(-0.5f, 0.5f, -0.5f, 0.5f)).ShouldBe(hidden);

    /// <summary>A box before the wall is seen, and one that begins before it.</summary>
    [TestCase(80f, 90f)]
    [TestCase(80f, 200f)]
    public void Hides_ABoxThatBeginsBeforeTheWall_IsFalse(float from, float to) =>
        Hidden((new Vector3(from, -5f, -5f), new Vector3(to, 5f, 5f)), WallAt(-0.5f, 0.5f, -0.5f, 0.5f)).ShouldBeFalse();

    /// <summary>What two walls hide together: with a seam between them, whichever is the nearer, and not with a gap.</summary>
    [TestCase(0f, 100f, true)]
    [TestCase(0f, 150f, true)]
    [TestCase(-0.1f, 150f, true, Description = "one over the other")]
    [TestCase(0.02f, 100f, false)]
    public void Hides_ABoxBehindTwoWalls_IsWhetherTheyMeet(float from, float distance, bool hidden) =>
        Hidden(Box(-0.1f, 0.1f, -0.1f, 0.1f), WallAt(-0.5f, 0f, -0.5f, 0.5f), WallAt(from, 0.5f, -0.5f, 0.5f, distance)).ShouldBe(hidden);

    /// <summary>
    /// The cut keeps an edge where the nearest face changes and there alone: of two faces side by side the one between them, of a face before another
    /// none of what it covers.
    /// </summary>
    [Test]
    public void Reduce_TwoFacesSideBySide_KeepsOneEdgeBetween()
    {
        OccluderEdges all = new();
        int left = Add(all, -0.5f, 0f, 0.5f), right = Add(all, 0f, 0.5f, 0.5f);

        Written(all.Reduce()).ShouldBe([(-0.5f, OccluderEdges.None, left), (0f, left, right), (0.5f, right, OccluderEdges.None)]);
    }

    /// <inheritdoc cref="Reduce_TwoFacesSideBySide_KeepsOneEdgeBetween"/>
    [Test]
    public void Reduce_AFaceBeforeAnother_KeepsNoneOfWhatItCovers()
    {
        OccluderEdges all = new();
        int far = Add(all, -0.5f, 0.2f, 0.6f), near = Add(all, 0f, 0.5f, 0.5f);

        Written(all.Reduce()).ShouldBe([(-0.5f, OccluderEdges.None, far), (0f, far, near), (0.5f, near, OccluderEdges.None)]);
    }

    private static int Add(OccluderEdges into, float from, float to, float depth)
    {
        int own = into.AddSurface(new OccluderEdges.Surface { Depth = depth, Area = 1f });
        into.AddSorted(new Vector3(from, -0.5f, depth), new Vector3(from, 0.5f, depth), own, own);
        into.AddSorted(new Vector3(to, -0.5f, depth), new Vector3(to, 0.5f, depth), own, own);
        return own;
    }

    private static (float X, int Left, int Right)[] Written(OccluderEdges edges) =>
        [.. Enumerable.Range(OccluderEdges.End + 1, edges.Count).Select(at => (edges[at].X, edges[at].Left, edges[at].Right))];

    /// <summary>A face hides from the eye before it alone.</summary>
    [Test]
    public void Hides_BehindAWallThatFacesAway_IsFalse()
    {
        BspOccluderPolygon wall = WallAt(-0.5f, 0.5f, -0.5f, 0.5f).Polygons[0];
        BspOccluder away = new(false, Here, [new BspOccluderPolygon(-wall.Normal, -wall.Distance, [.. wall.Corners.Reverse()])]);

        Hidden(Box(-0.1f, 0.1f, -0.1f, 0.1f), away).ShouldBeFalse();
    }

    /// <summary>A wall that begins behind the eye is cut at the near plane, and hides what the rest covers.</summary>
    [TestCase(-0.3f, -0.2f, true)]
    [TestCase(0.2f, 0.3f, false)]
    public void Hides_BehindAWallThatRunsPastTheEye_IsByWhatIsBeforeIt(float left, float right, bool hidden)
    {
        // Ten units to the right of the eye, along its look: a slope of 10 over how far on it is, from beyond the screen's side to 0.05.
        BspOccluder along = new(
            false, Here,
            [new BspOccluderPolygon(new Vector3(0f, 1f, 0f), -10f, [new(-200f, -10f, -190f), new(200f, -10f, -190f), new(200f, -10f, 190f), new(-200f, -10f, 190f)])]);

        Hidden(Box(left, right, -0.1f, 0.1f), along).ShouldBe(hidden);
    }

    /// <summary>
    /// Which occluders count: one the map has on unless its entity says otherwise, in an area whose bit the local player has; none before he has bits;
    /// none with `r_occlusion 0`.
    /// </summary>
    [TestCase(false, null, true, true, true, true)]
    [TestCase(true, null, true, true, true, false)]
    [TestCase(false, false, true, true, true, false)]
    [TestCase(true, true, true, true, true, true)]
    [TestCase(false, null, false, true, true, false)]
    [TestCase(false, null, true, false, true, false)]
    [TestCase(false, null, true, true, false, false)]
    public void In_AnOccluderThatDoesNotCount_HidesNothing(bool inactive, bool? switched, bool area, bool bits, bool enabled, bool hidden)
    {
        Dictionary<int, bool> said = switched is { } on ? new Dictionary<int, bool> { [0] = on } : [];
        AreaState areas = AreaState.Of(at => at == 0 && area ? 1 << Here : 0, static _ => 0);
        BspOccluder wall = WallAt(-0.5f, 0.5f, -0.5f, 0.5f) with { Inactive = inactive };

        ViewFrustum view = new MapOccluders([wall]).In(
            Eye.Frustum(), Eye, new Occlusion(new OccluderState(bits ? areas : null, said), Shipped with { Enabled = enabled }));

        view.Hides((Behind, -1f, -1f), (Behind + 1f, 1f, 1f)).ShouldBe(hidden);
    }

    /// <summary>
    /// A thing that takes 5 percent of the screen or more is not asked about: half its diagonal squared, by the lens and how far it is. The map's word goes
    /// before that, the console variable before both. Here a cube of 40 at 220 units: 1,200 over 227 squared, 2.3 percent.
    /// </summary>
    [TestCase(0f, 0f, true)]
    [TestCase(2f, 0f, false)]
    [TestCase(2f, 3f, true)]
    [TestCase(0f, 2f, false)]
    public void Hides_ByHowMuchOfTheScreenTheBoxTakes_AsksOnlyTheSmall(float map, float console, bool hidden) =>
        View(new OccluderState(Areas, None, MaxOccludeeArea: map), Shipped with { MaxOccludeeArea = console }, WallAt(-0.9f, 0.9f, -0.9f, 0.9f))
            .Hides((200f, -20f, -20f), (240f, 20f, 20f)).ShouldBe(hidden);

    /// <summary>
    /// A small face does not count, but so many always do. Its size with the screen 2 by 2, twice, against 0.02 for each percent the map says, or the
    /// console variable, or 5: so a "percent" is a quarter of one. Here 0.2 by 0.2: 0.08, which is 4.
    /// </summary>
    [TestCase(0f, 0f, 0, false)]
    [TestCase(3f, 0f, 0, true)]
    [TestCase(3f, 5f, 0, false)]
    [TestCase(0f, 3f, 0, true)]
    [TestCase(0f, 0f, 1, true)]
    public void Hides_ByHowMuchOfTheScreenTheWallTakes_CountsTheLarge(float map, float console, int least, bool hidden) =>
        View(
            new OccluderState(Areas, None, MinOccluderArea: map), Shipped with { MinOccluderArea = console, MinOccluders = least },
            WallAt(-0.1f, 0.1f, -0.1f, 0.1f)).Hides((Behind, -1f, -1f), (Behind + 1f, 1f, 1f)).ShouldBe(hidden);

    /// <summary>
    /// Many faces at every turn, one over another: a box that is hidden has no point that a line from the eye reaches, and one of which a
    /// little more is out of reach is hidden. The second counts what the scan must find, so that it cannot pass by never hiding. A point over the last row
    /// TF2 asks about is not held to the first.
    /// </summary>
    [TestCase(1)]
    [TestCase(2)]
    [TestCase(3)]
    [TestCase(4)]
    public void Hides_BehindManyFaces_AgreesWithLinesFromTheEye(int seed)
    {
        Rolls random = new(seed);
        BspOccluder[] faces = [.. Enumerable.Range(0, 24).Select(number => Face(random, number))];
        ViewFrustum view = View(new OccluderState(Areas, None, MinOccluderArea: 0.1f), Shipped, faces);
        int hidden = 0, found = 0;

        for (int at = 0; at < 2000; at++)
        {
            Vector3 middle = new(300f + (300f * random.NextSingle()), 0f, 0f);
            middle += middle.X * 0.8f * new Vector3(0f, (2f * random.NextSingle()) - 1f, (2f * random.NextSingle()) - 1f);
            Vector3 half = new Vector3(2f) + (12f * new Vector3(random.NextSingle(), random.NextSingle(), random.NextSingle()));
            bool said = view.Hides(Tuple(middle - half), Tuple(middle + half));

            if (said)
            {
                hidden++;
                Reaches(faces, middle, half * 0.98f, LastRowAsked(middle, half)).ShouldBeFalse($"box {at} at {middle}, half {half}");
            }

            if (!Reaches(faces, middle, half * 1.15f))
            {
                found++;
                said.ShouldBeTrue($"box {at} at {middle}, half {half}");
            }
        }

        hidden.ShouldBeGreaterThan(200, "the control");
        found.ShouldBeGreaterThan(200, "the control");
    }

    /// <summary>
    /// TF2's scan ends as the box's last edge does and never asks about that row (<c>0x18010b36c</c>: no edge left is "hidden"), so a box whose top pokes
    /// over a slant is hidden while the row before it was. Here the slant falls from 0.5 to 0 and the box's top is at 0.29 before its foot at -0.1.
    /// </summary>
    [Test]
    public void Hides_ABoxWhoseTopAlonePokesOverASlant_IsTrue()
    {
        BspOccluder slant = new(false, Here, [Facing(new(Wall, -50f, -50f), new(Wall, 50f, -50f), new(Wall, 50f, 0f), new(Wall, -50f, 50f))]);

        Hidden(Box(0f, 0.05f, -0.1f, 0.29f), slant).ShouldBeTrue();
        Hidden(Box(0f, 0.05f, 0.29f, 0.35f), slant).ShouldBeFalse("the control: what pokes over at its foot is seen");
    }

    /// <summary>The four console variables with the engine's defaults, none a cheat, and as a config says them.</summary>
    [Test]
    public void Parse_TheOcclusionVariables_AreTheEnginesAndAConfigs()
    {
        ViewerSettings.Parse(string.Empty).Occlusion.ShouldBe(new OcclusionSettings(true, 0f, 0f, 0));
        ViewerSettings.Parse("r_occlusion 0\nr_occludeemaxarea 12.5\nr_occluderminarea 3\nr_occludermincount 2").Occlusion
            .ShouldBe(new OcclusionSettings(false, 12.5f, 3f, 2));
    }

    /// <summary>A seek's pre-roll asks as the drawn view does (D271).</summary>
    [Test]
    public void From_OfAMapWithOccluders_HidesBehindThem()
    {
        ViewLeaves leaves = new(OneWayLeaves.Tree(), BspVisibility.None, skyArea: -1, occluders: new MapOccluders([WallAt(-0.5f, 0.5f, -0.5f, 0.5f)]));

        leaves.From(Eye, areas: null, new Occlusion(new OccluderState(Areas, None), Shipped)).Frustum.Hides((Behind, -1f, -1f), (Behind + 1f, 1f, 1f)).ShouldBeTrue();
        leaves.From(Eye).Frustum.Hides((Behind, -1f, -1f), (Behind + 1f, 1f, 1f)).ShouldBeFalse("the control: nothing said of them");
    }

    /// <summary>Only a studio model is asked about (`clientleafsystem.cpp:1652`), after the frustum.</summary>
    [TestCase(true, 0, 1)]
    [TestCase(false, 1, 0)]
    public void BuildRenderablesList_BehindAWall_LeavesOutAStudioModelAlone(bool studio, int drawn, int occluded)
    {
        ClientLeafSystem system = new(1, static (_, _, into) => into.Add(0));
        system.AddRenderable((Behind, -1f, -1f, Behind + 1f, 1f, 1f), studio);
        system.PreRender();
        CollatedRenderables into = new();

        system.BuildRenderablesList(
            [0], View(new OccluderState(Areas, None), Shipped, WallAt(-0.5f, 0.5f, -0.5f, 0.5f)), static _ => LeafRenderGroup.Opaque, into);

        (into.Collated.Count, into.Occluded, into.FrustumRejected).ShouldBe((drawn, occluded, 0));
    }

    /// <summary>
    /// A camera turned both ways, on a wide screen: a wall and small boxes behind it are given by where they are on that screen, from -1 to 1 each way. In
    /// the last five the wall ends at the screen's edge and the box lies over that. What is over the top or past the left is not asked, so where the screen
    /// ends decides, and with it the scale each way; past the right TF2 goes on asking (<c>0x18010b4e0</c> holds only a row's first edge against 1).
    /// </summary>
    [TestCase(0f, 0f, true)]
    [TestCase(0.57f, -0.2f, true)]
    [TestCase(0.63f, -0.2f, false, Description = "past its right")]
    [TestCase(-0.17f, -0.2f, true)]
    [TestCase(-0.23f, -0.2f, false, Description = "past its left")]
    [TestCase(0.2f, 0.06f, true)]
    [TestCase(0.2f, 0.14f, false, Description = "over it")]
    [TestCase(0.2f, -0.46f, true)]
    [TestCase(0.2f, -0.54f, false, Description = "under it")]
    [TestCase(0.2f, 1f, true, 0.6f, 1.004f)]
    [TestCase(0.2f, 1f, false, 0.6f, 0.99f)]
    [TestCase(-1f, 0f, true, 0.6f, 0.1f, -1.002f)]
    [TestCase(-1f, 0f, false, 0.6f, 0.1f, -0.994f)]
    [TestCase(1f, 0f, false, 1.002f, 0.1f)]
    public void Hides_FromATurnedCameraOnAWideScreen_IsByWhereItIsOnTheScreen(
        float across, float up, bool hidden, float wallRight = 0.6f, float wallTop = 0.1f, float wallLeft = -0.2f)
    {
        FreeCamera camera = new() { Origin = (500f, -300f, 200f), Angles = (20f, 35f, 0f), FieldOfView = 75f, Aspect = 16f / 9f };
        Vector3 eye = new(500f, -300f, 200f), right, over, ahead;
        ((float X, float Y, float Z) f, (float X, float Y, float Z) r, (float X, float Y, float Z) u) = camera.Basis();
        (ahead, right, over) = (new(f.X, f.Y, f.Z), new(r.X, r.Y, r.Z), new(u.X, u.Y, u.Z));
        float tan = MathF.Tan(75f * MathF.PI / 360f);
        Vector3 At(float x, float y, float away) => away * (ahead + (x * tan * right) + (y * tan / camera.Aspect * over));
        BspOccluderPolygon wall = Facing(At(wallLeft, -0.5f, Wall), At(wallRight, -0.5f, Wall), At(wallRight, wallTop, Wall), At(wallLeft, wallTop, Wall));
        BspOccluder there = new(
            false, Here, [new BspOccluderPolygon(wall.Normal, wall.Distance + Vector3.Dot(wall.Normal, eye), [.. wall.Corners.Select(corner => corner + eye)])]);
        Vector3 middle = eye + At(across, up, Behind);

        new MapOccluders([there]).In(camera.Frustum(), camera, new Occlusion(new OccluderState(Areas, None), Shipped))
            .Hides(Tuple(middle - Vector3.One), Tuple(middle + Vector3.One)).ShouldBe(hidden);
    }

    /// <summary>
    /// A corpse behind an occluder is not drawn, yet its fade takes it for seen: `IsRagdollVisible` asks the cluster and `CullBox` alone
    /// (`c_tf_player.cpp:1350-1366`). One beside the view is neither.
    /// </summary>
    [TestCase(200f, 0f, false, true)]
    [TestCase(200f, 150f, true, true, Description = "beside the wall")]
    [TestCase(-200f, 0f, false, false, Description = "behind the eye")]
    public void Instances_BehindAWall_IsNotDrawnButInTheCluster(float x, float y, bool drawn, bool inCluster)
    {
        const string Model = "models/items/medkit_medium.mdl";
        SceneProp corpse = new(2, Model, SceneModelKind.Studio, new ScenePose { X = x, Y = y }, null);
        EntityModelSet models = new();
        models.Add([corpse], static path => ModelFramesFixture.OneSecondLoop(path) with { HeaderBounds = new Content.Assets.StudioBox(-5f, -5f, -5f, 5f, 5f, 5f) });

        models.Instances([corpse], new List<ModelInstance>(), frustum: View(new OccluderState(Areas, None), Shipped, WallAt(-0.5f, 0.5f, -0.5f, 0.5f)));

        (models.InView.Contains(2), models.InCluster.Contains(2)).ShouldBe((drawn, inCluster));
    }

    private static readonly AreaState Areas = AreaState.Of(static at => at == 0 ? 1 << Here : 0, static _ => 0);

    private static readonly Dictionary<int, bool> None = [];

    private static bool Hidden((Vector3 Min, Vector3 Max) box, params BspOccluder[] walls) =>
        View(new OccluderState(Areas, None), Shipped, walls).Hides(Tuple(box.Min), Tuple(box.Max));

    private static ViewFrustum View(OccluderState state, OcclusionSettings settings, params BspOccluder[] walls) =>
        new MapOccluders(walls).In(Eye.Frustum(), Eye, new Occlusion(state, settings));

    private static (float, float, float) Tuple(Vector3 at) => (at.X, at.Y, at.Z);

    /// <summary>A box by the slopes its near side spans.</summary>
    private static (Vector3 Min, Vector3 Max) Box(float left, float right, float bottom, float top) =>
        (new Vector3(Behind, Behind * left, Behind * bottom), new Vector3(Behind + 10f, Behind * right, Behind * top));

    private static BspOccluder WallAt(float left, float right, float bottom, float top, float distance = Wall) =>
        new(false, Here, [Facing(
            new Vector3(distance, distance * left, distance * bottom), new Vector3(distance, distance * right, distance * bottom),
            new Vector3(distance, distance * right, distance * top), new Vector3(distance, distance * left, distance * top))]);

    /// <summary>A face turned to the eye, its corners in the order the compiler gives them.</summary>
    private static BspOccluderPolygon Facing(params Vector3[] corners)
    {
        Vector3 normal = Vector3.Normalize(Vector3.Cross(corners[2] - corners[0], corners[1] - corners[0]));
        if (Vector3.Dot(normal, corners[0]) > 0f)
        {
            Array.Reverse(corners);
            normal = -normal;
        }

        return new BspOccluderPolygon(normal, Vector3.Dot(normal, corners[0]), corners);
    }

    /// <summary>The same numbers for a seed on every machine.</summary>
    private sealed class Rolls(int seed)
    {
        private uint _at = (uint)seed;

        public float NextSingle()
        {
            _at = unchecked((_at * 1_664_525u) + 1_013_904_223u);
            return (_at >> 8) / (float)(1 << 24);
        }
    }

    /// <summary>A face at any turn round the look, a little aslant to it, and in none of the others: where two run into one another TF2's cut keeps no edge.</summary>
    private static BspOccluder Face(Rolls random, int number)
    {
        float far = 60f + (10f * number);
        Vector3 middle = far * new Vector3(1f, (1.6f * random.NextSingle()) - 0.8f, (1.6f * random.NextSingle()) - 0.8f);
        (float sin, float cos) = MathF.SinCos(MathF.PI * random.NextSingle());
        Vector3 across = far * (0.1f + (0.3f * random.NextSingle())) * new Vector3(0f, cos, sin);
        Vector3 up = far * (0.1f + (0.3f * random.NextSingle())) * new Vector3(0f, -sin, cos);
        (across.X, up.X) = ((4f * random.NextSingle()) - 2f, (4f * random.NextSingle()) - 2f);
        return new BspOccluder(false, Here, [Facing(middle - across - up, middle + across - up, middle + across + up, middle - across + up)]);
    }

    /// <summary>Whether a line from the eye reaches a point of the box's near sides, no face before it. What is off the screen is not asked.</summary>
    private static bool Reaches(BspOccluder[] faces, Vector3 middle, Vector3 half, float below = 1f)
    {
        const int steps = 14;

        for (int axis = 0; axis < 3; axis++)
        {
            float side = -MathF.Sign(middle[axis]);
            if (MathF.Abs(middle[axis]) <= half[axis])
            {
                continue;
            }

            for (int at = 0; at <= steps; at++)
            {
                for (int over = 0; over <= steps; over++)
                {
                    Vector3 from = Vector3.Zero;
                    from[axis] = side;
                    from[(axis + 1) % 3] = (2f * at / steps) - 1f;
                    from[(axis + 2) % 3] = (2f * over / steps) - 1f;
                    Vector3 point = middle + (from * half);
                    bool seen = MathF.Abs(point.Y) < point.X && MathF.Abs(point.Z) < point.X && point.Z < below * point.X;
                    if (seen && !Array.Exists(faces, face => Stops(face.Polygons[0], point)))
                    {
                        return true;
                    }
                }
            }
        }

        return false;
    }

    /// <summary>The highest row but one where an edge of a box's near sides begins or ends.</summary>
    private static float LastRowAsked(Vector3 middle, Vector3 half)
    {
        List<float> rows = [];
        for (int corner = 0; corner < 8; corner++)
        {
            Vector3 to = new((corner & 1) == 0 ? -1f : 1f, (corner & 2) == 0 ? -1f : 1f, (corner & 4) == 0 ? -1f : 1f);
            bool near = Enumerable.Range(0, 3).Any(axis => to[axis] * middle[axis] < -half[axis]);
            Vector3 at = middle + (to * half);
            if (near)
            {
                rows.Add(at.Z / at.X);
            }
        }

        float top = rows.Max();
        return rows.Where(row => row < top - 1e-5f).Max() - 1e-5f;
    }

    private static bool Stops(BspOccluderPolygon face, Vector3 point)
    {
        float along = face.Distance / Vector3.Dot(face.Normal, point);
        if (!(along > 0f && along < 1f))
        {
            return false;
        }

        Vector3 met = point * along;
        for (int at = 0; at < face.Corners.Count; at++)
        {
            Vector3 corner = face.Corners[at], next = face.Corners[(at + 1) % face.Corners.Count];
            if (Vector3.Dot(Vector3.Cross(next - corner, met - corner), face.Normal) > 0f)
            {
                return false;
            }
        }

        return true;
    }
}
