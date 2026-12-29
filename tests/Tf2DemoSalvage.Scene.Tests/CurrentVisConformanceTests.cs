using System.Numerics;

using Tf2DemoSalvage.Content.Bsp;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>`engine->IsBoxVisible` with the eye somewhere, nowhere, and nowhere after somewhere (B1210): the engine is described in <see cref="CurrentVis"/>.</summary>
public sealed class CurrentVisConformanceTests
{
    private static readonly Vector3 Above = new(0f, 0f, 10f), Below = new(0f, 0f, -10f);

    /// <summary>The cluster above sees itself alone, the one below both.</summary>
    [Test]
    public void Sees_FromACluster_IsWhatItSees()
    {
        CurrentVis vis = new();

        vis.Stand(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), Above);
        (vis.Sees(Above), vis.Sees(Below)).ShouldBe((true, false));

        vis.Stand(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), Below);
        (vis.Sees(Above), vis.Sees(Below)).ShouldBe((true, true));
    }

    /// <summary>Below is a wall here. In it from the start nothing is seen; in it after above, what was seen from there; and nothing again in another map.</summary>
    [Test]
    public void Sees_FromInsideAWall_IsWhatTheLastPlaceSaw()
    {
        (BspLeafTree walled, BspVisibility pvs) = (OneWayLeaves.Tree(below: -1), OneWayLeaves.Pvs());
        CurrentVis vis = new();

        vis.Stand(walled, pvs, Below);
        vis.Sees(Above).ShouldBeFalse("never anywhere");
        vis.Stand(walled, pvs, Above);
        vis.Stand(walled, pvs, Below);
        vis.Sees(Above).ShouldBeTrue("the last place it stood in");
        vis.Stand(OneWayLeaves.Tree(below: -1), pvs, Below);
        vis.Sees(Above).ShouldBeFalse("another map");
    }

    /// <summary>
    /// A frame sets up the monitors, the 3D sky and the main view in that order (`viewrender.cpp:2074-2122`, `:4901`), so with the main eye in a wall it is the
    /// sky's room that is asked by, else a monitor's place, else where the eye last was. Below is the wall; only what stands above sees above.
    /// </summary>
    [TestCase(false, false, false)]
    [TestCase(true, false, true, Description = "the sky's room is above")]
    [TestCase(false, true, true, Description = "a monitor's camera is above")]
    public void Stand_WithTheMainEyeInAWall_IsWhereTheLastOtherViewStood(bool sky, bool monitor, bool sees)
    {
        CurrentVis vis = new();
        RenderableView above = new([], default, (Above.X, Above.Y, Above.Z));
        RenderableViews views = new(
            null, null, default,
            Monitors: monitor ? [new MonitorRenderableView(above, 0)] : null,
            SkyCamera: sky ? new FreeCamera() : null);

        vis.Stand(OneWayLeaves.Tree(below: -1), OneWayLeaves.Pvs(), views, skyRoom: Above, Below);

        vis.Sees(Above).ShouldBe(sees);
    }

    /// <summary>The main eye goes last: what the sky's room and a monitor see is nothing to it where it stands somewhere.</summary>
    [Test]
    public void Stand_WithTheMainEyeSomewhere_IsThere()
    {
        CurrentVis vis = new();
        RenderableViews views = new(null, null, default, SkyCamera: new FreeCamera());

        vis.Stand(OneWayLeaves.Tree(), OneWayLeaves.Pvs(), views, skyRoom: Below, Above);

        vis.Sees(Below).ShouldBeFalse("from the sky's room it is seen");
    }

    /// <summary>A map without visibility hides nothing, and neither does no map.</summary>
    [Test]
    public void Sees_WithNoVisibility_IsTrue()
    {
        CurrentVis vis = new();
        vis.Sees(Above).ShouldBeTrue();

        vis.Stand(OneWayLeaves.Tree(), BspVisibility.None, Above);
        vis.Sees(Below).ShouldBeTrue();
    }
}
