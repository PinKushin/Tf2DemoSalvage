using System.Linq;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>A model's corners kept as its vertices and an index a corner, read as the corners themselves (B968).</summary>
public sealed class SharedCornersTests
{
    /// <summary>
    /// Two triangles of a quad: six corners, four vertices. Read in order, by index and by count they are the six as added,
    /// and only the four are asked for.
    /// </summary>
    [Test]
    public void TryAdd_CornersNamingAVertexAlreadyMade_KeepOneAndReadAsAdded()
    {
        SharedCorners corners = new(6);
        int made = 0;

        foreach (int vertex in new[] { 10, 11, 12, 10, 12, 13 })
        {
            if (!corners.TryAdd(0, vertex))
            {
                made++;
                corners.Add(0, vertex, new PropVertex(vertex, 0f, 0f, 0f, 0f, MaterialIndex: 7));
            }
        }

        (made, corners.Kept, corners.Count).ShouldBe((4, 4, 6));
        corners.Select(corner => corner.X).ShouldBe([10f, 11f, 12f, 10f, 12f, 13f]);
        (corners[3].X, corners[5].X).ShouldBe((10f, 13f));
    }

    /// <summary>
    /// The next strip group numbers its vertices from nought again and paints them its own way, so its vertex 10 is another.
    /// The control: within one group it was the same.
    /// </summary>
    [Test]
    public void TryAdd_TheSameNumberInTheNextGroup_IsAnotherVertex()
    {
        SharedCorners corners = new(3);
        corners.Add(0, 10, new PropVertex(1f, 0f, 0f, 0f, 0f, MaterialIndex: 7));

        corners.TryAdd(1, 10).ShouldBeFalse();
        corners.Count.ShouldBe(1, "refused, so nothing was added");
        corners.Add(1, 10, new PropVertex(1f, 0f, 0f, 0f, 0f, MaterialIndex: 8));
        corners.TryAdd(0, 10).ShouldBeTrue("the control");

        corners.Select(corner => corner.MaterialIndex).ShouldBe([7, 8, 7]);
    }
}
