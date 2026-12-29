using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// <see cref="BoxCollation"/> asks <c>BuildRenderablesList</c>'s two questions of one box (`clientleafsystem.cpp:1574-1716`):
/// a listed leaf, then the frustum; the sky view as a second chance. A map with no tree files everything in leaf 0.
/// </summary>
public sealed class BoxCollationConformanceTests
{
    private static readonly Vector3 Low = new(-1f);
    private static readonly Vector3 High = new(1f);

    /// <summary>An unbuilt frustum culls nothing; <see cref="ViewFrustum.Nothing"/> culls everything.</summary>
    private static CollationView View(int[]? main, ViewFrustum frustum, int[]? sky = null, ViewFrustum sky3D = default) =>
        new(frustum, new RenderableViews(main, sky, sky3D), Tree: null);

    [Test]
    public void Sees_ABoxInAListedLeafInsideTheFrustum_IsTrue() =>
        new BoxCollation().Sees(View([0], default), Low, High).ShouldBeTrue();

    [Test]
    public void Sees_ABoxInNoListedLeaf_IsFalse() =>
        new BoxCollation().Sees(View([], default), Low, High).ShouldBeFalse();

    [Test]
    public void Sees_ABoxOutsideTheFrustum_IsFalse() =>
        new BoxCollation().Sees(View([0], ViewFrustum.Nothing), Low, High).ShouldBeFalse();

    [Test]
    public void Sees_WithNoViewWalk_LetsTheFrustumAloneDecide() =>
        new BoxCollation().Sees(View(null, default), Low, High).ShouldBeTrue();

    /// <remarks>
    /// **The 3D skybox view collates and draws its own** (`CSkyboxView::DrawInternal`, `viewrender.cpp:4869-5030`): a box only
    /// the sky view lists is the sky view's, inside its frustum, and not the main view's.
    /// </remarks>
    [Test]
    public void SeesInSky_ABoxOnlyTheSkyViewLists_IsTrueInsideTheSkyFrustumAndFalseOutside()
    {
        new BoxCollation().SeesInSky(View([], default, sky: [0]), Low, High).ShouldBeTrue();
        new BoxCollation().SeesInSky(View([], default, sky: [0], sky3D: ViewFrustum.Nothing), Low, High).ShouldBeFalse();
        new BoxCollation().Sees(View([], default, sky: [0]), Low, High).ShouldBeFalse("the main view lists no leaf of it");
    }

    /// <remarks>
    /// **Each monitor collates its own** (B711, B715): a box only a monitor's list holds is that monitor's, inside its frustum,
    /// and not the main view's nor another monitor's; with no monitor, nothing is.
    /// </remarks>
    [Test]
    public void SeesInMonitor_ABoxOnlyOneMonitorLists_IsTrueForItInsideItsFrustumAndFalseOtherwise()
    {
        CollationView seen = new(
            default,
            new RenderableViews(
                [], null, default,
                Monitors: [new MonitorRenderableView(new RenderableView([], default), 0), new MonitorRenderableView(new RenderableView([0], default), 0)]),
            Tree: null);
        CollationView culled = new(
            default,
            new RenderableViews([], null, default, Monitors: [new MonitorRenderableView(new RenderableView([0], ViewFrustum.Nothing), 0)]),
            Tree: null);

        new BoxCollation().SeesInMonitor(seen, 1, Low, High).ShouldBeTrue();
        new BoxCollation().SeesInMonitor(seen, 0, Low, High).ShouldBeFalse("the first camera lists no leaf of it");
        new BoxCollation().SeesInMonitor(seen, 2, Low, High).ShouldBeFalse("no third camera");
        new BoxCollation().SeesInMonitor(culled, 0, Low, High).ShouldBeFalse();
        new BoxCollation().SeesInMonitor(View([0], default), 0, Low, High).ShouldBeFalse("no monitor this frame");
        new BoxCollation().Sees(seen, Low, High).ShouldBeFalse("the main view lists no leaf of it");
    }

    /// <remarks>The sky view never collates an unplaced box (`includeUnplaced: false`), which the main view collates unculled.</remarks>
    [Test]
    public void SeesInSky_ABoxWithNoExtent_IsFalse() =>
        new BoxCollation().SeesInSky(View([], default, sky: [0]), Vector3.Zero, Vector3.Zero).ShouldBeFalse();

    /// <remarks>
    /// **A water view collates its own** (B711): `DrawSetup` builds each view's renderable lists over its own pruned leaves
    /// under its own frustum (`viewrender.cpp:5411-5440`), and the view draws them. So a box only a water view lists is that
    /// view's, inside its frustum and not outside it, and the main and sky views do not draw it.
    /// </remarks>
    [Test]
    public void SeesInWater_ABoxOnlyAWaterViewLists_IsTrueInsideItsFrustumAndFalseOutside()
    {
        CollationView seen = new(default, new RenderableViews([], null, default, [new RenderableView([0], default)]), Tree: null);
        CollationView culled = new(
            default, new RenderableViews([], null, default, [new RenderableView([0], ViewFrustum.Nothing)]), Tree: null);

        new BoxCollation().SeesInWater(seen, 0, Low, High).ShouldBeTrue();
        new BoxCollation().SeesInWater(culled, 0, Low, High).ShouldBeFalse();
        new BoxCollation().Sees(seen, Low, High).ShouldBeFalse("the main and sky views list no leaf of it");
    }

    /// <remarks>A water view never collates an unplaced box (`includeUnplaced: false`), which the main view collates unculled.</remarks>
    [Test]
    public void SeesInWater_ABoxWithNoExtent_IsFalse()
    {
        CollationView view = new(default, new RenderableViews([], null, default, [new RenderableView([0], default)]), Tree: null);

        new BoxCollation().SeesInWater(view, 0, Vector3.Zero, Vector3.Zero).ShouldBeFalse();
        new BoxCollation().SeesInWater(view, 1, Low, High).ShouldBeFalse("no second water view");
    }

    [Test]
    public void Sees_ABoxTheMainFrustumCullsButTheSkyViewSees_IsFalse() =>
        new BoxCollation().Sees(View([0], ViewFrustum.Nothing, sky: [0]), Low, High).ShouldBeFalse("the sky view draws it");

    /// <remarks>
    /// **A box with no extent is unplaced** (`WorldSpaceBounds.IsPlaced`): linked to no leaf and collated by the main view
    /// without a cull, so even a view that lists nothing and a frustum that culls everything collate it. The control is the
    /// same view with a box that has extent.
    /// </remarks>
    [Test]
    public void Sees_ABoxWithNoExtent_IsCollatedUnculled()
    {
        new BoxCollation().Sees(View([], ViewFrustum.Nothing), Vector3.Zero, Vector3.Zero).ShouldBeTrue();
        new BoxCollation().Sees(View([], ViewFrustum.Nothing), Low, High).ShouldBeFalse();
    }

    /// <remarks>
    /// **A translucent renderable's place is the FIRST listed leaf it is in** (B734): `ComputeTranslucentRenderLeaf` sets
    /// <c>m_RenderLeaf</c> at its first encounter walking the view's list (`clientleafsystem.cpp:1444-1455`). With no tree
    /// every box is in leaf 0, which this list holds third.
    /// </remarks>
    [Test]
    public void Place_ABoxInTheThirdListedLeaf_IsTwo() =>
        new BoxCollation().Place(View([3, 7, 0, 0], default), Low, High).ShouldBe(2);

    /// <remarks>The unplaced join the main view at place 0 (`ClientLeafSystem.BuildRenderablesList`), as does a frame with no walk.</remarks>
    [Test]
    public void Place_ABoxWithNoExtentOrNoViewWalk_IsZero()
    {
        new BoxCollation().Place(View([3, 7, 0], default), Vector3.Zero, Vector3.Zero).ShouldBe(0);
        new BoxCollation().Place(View(null, default), Low, High).ShouldBe(0);
    }

    /// <remarks>
    /// **Each view places a renderable in its OWN list** (B734): the sky, a water view and a monitor each build their renderable
    /// lists over their own leaves (`viewrender.cpp:4869-5030`, `:5411-5440`, `:3168-3238`), so the same box in leaf 0 is at
    /// the index leaf 0 has in each — 1 in the sky's, 3 in the water view's, 0 in the second monitor's — and a view the frame
    /// does not have answers 0.
    /// </remarks>
    [Test]
    public void PlaceInEachSubView_TheSameBox_IsItsFirstLeafsIndexInThatViewsOwnList()
    {
        CollationView view = new(
            default,
            new RenderableViews(
                [0], [6, 0], default,
                [new RenderableView([5, 6, 7, 0], default)],
                Monitors: [new MonitorRenderableView(new RenderableView([4, 0], default), 0), new MonitorRenderableView(new RenderableView([0, 2], default), 0)]),
            Tree: null);
        BoxCollation collation = new();

        collation.PlaceInSky(view, Low, High).ShouldBe(1);
        collation.PlaceInWater(view, 0, Low, High).ShouldBe(3);
        collation.PlaceInMonitor(view, 0, Low, High).ShouldBe(1);
        collation.PlaceInMonitor(view, 1, Low, High).ShouldBe(0);
        collation.Place(view, Low, High).ShouldBe(0);
        collation.PlaceInWater(view, 1, Low, High).ShouldBe(0, "no second water view");
    }

    /// <remarks>The leaf sets are cached by view: a second view must be answered by its own leaves, not the first's.</remarks>
    [Test]
    public void Sees_ANewView_IsAnsweredByItsOwnLeaves()
    {
        BoxCollation collation = new();

        collation.Sees(View([0], default), Low, High).ShouldBeTrue();
        collation.Sees(View([], default), Low, High).ShouldBeFalse();
    }

    /// <summary>
    /// A renderable is put through the tree when its box changed, not for each view and frame that asks (`RenderableChanged`, `PreRender`,
    /// `clientleafsystem.cpp:1274`, `:528`; B1217). Its answer is its own leaf's all the same: when it moves, when the index is another entity's after a
    /// frame without it, and on another map.
    /// </summary>
    [Test]
    public void Sees_ARenderable_IsLinkedAnewOnlyWhenItsBoxChanges()
    {
        BoxCollation collation = new();
        BspLeafTree tree = OneWayLeaves.Tree();
        CollatedBox up = new(new(-1f, -1f, 0f), new(1f, 1f, 1f), Renderable: 5);
        CollatedBox down = new(new(-1f, -1f, -1f), new(1f, 1f, 0f), Renderable: 6);

        Frame(tree, up, down).ShouldBe((true, false, 2));
        Frame(tree, up, down).ShouldBe((true, false, 2), "the same boxes, another frame");
        Frame(tree, down with { Renderable = 5 }, down).ShouldBe((false, false, 3), "one moved below");
        Frame(tree, up, down).ShouldBe((true, false, 4), "and back");
        Frame(tree, down, down).ShouldBe((false, false, 4), "a frame without it");
        Frame(tree, up, down).ShouldBe((true, false, 5), "its handle went with it");
        Frame(OneWayLeaves.Tree(), up, down).ShouldBe((true, false, 7), "another map");
        Frame(tree, up with { Renderable = -1 }, down with { Renderable = -1 }).ShouldBe((true, false, 10), "a box of nobody's at each of three asks");

        (bool First, bool Second, long Walked) Frame(BspLeafTree on, CollatedBox first, CollatedBox second)
        {
            CollationView view = new(default, new RenderableViews([OneWayLeaves.Above], [OneWayLeaves.Above], default), on);
            bool seen = collation.Sees(view, first.Min, first.Max, first.Renderable);
            bool other = collation.Sees(view, second.Min, second.Max, second.Renderable);

            collation.SeesInSky(view, first.Min, first.Max, first.Renderable).ShouldBe(seen, "the sky view lists the same leaf");

            return (seen, other, collation.Walked);
        }
    }
}
