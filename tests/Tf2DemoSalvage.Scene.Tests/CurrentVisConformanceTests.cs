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
