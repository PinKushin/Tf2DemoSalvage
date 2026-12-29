using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// **A seek's pre-roll collates over the draw's world list** (B876, D271): <see cref="ViewLeaves"/> is the main view's PVS and
/// frustum walk from a camera, with no device, so a leaf the camera's cluster cannot see is not listed however the camera points.
/// </summary>
public sealed class ViewLeavesTests
{
    [Test]
    public void From_ACameraWhoseClusterCannotSeeTheOtherLeaf_ListsOnlyItsOwn()
    {
        ViewLeaves leaves = new(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), skyArea: -1);

        leaves.From(OneWayLeaves.Camera(300f)).Views.MainLeaves.ShouldBe([OneWayLeaves.Above]);
    }

    /// <summary>The control: from below, whose cluster sees both, both leaves are listed — the walk reaches the other leaf.</summary>
    [Test]
    public void From_ACameraWhoseClusterSeesBoth_ListsBoth()
    {
        ViewLeaves leaves = new(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), skyArea: -1);

        leaves.From(OneWayLeaves.Camera(-300f)).Views.MainLeaves.ShouldBe([OneWayLeaves.Below, OneWayLeaves.Above], ignoreOrder: true);
    }

    /// <summary>With no vis data every leaf is one cluster: the camera above lists the leaf below, so the PVS is what hid it.</summary>
    [Test]
    public void From_AMapWithNoVisData_ListsTheLeafTheClusterHid()
    {
        ViewLeaves leaves = new(OneWayLeaves.Tree(), BspVisibility.None, skyArea: -1);

        leaves.From(OneWayLeaves.Camera(300f)).Views.MainLeaves.ShouldBe([OneWayLeaves.Above, OneWayLeaves.Below], ignoreOrder: true);
    }
}
