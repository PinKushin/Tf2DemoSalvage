using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The packed vertex list's growth (B933 round 8).</summary>
public sealed class EntityModelSetPackingTests
{
    /// <summary>
    /// A model packed after another fits the headroom the first reserved, so the list is not reallocated: reserved to the
    /// vertex, the first pack after z1800's precache reallocated 11 million vertices for 480 (B933 round 8).
    /// </summary>
    [Test]
    public void LoadMdl_ASecondSmallModel_KeepsTheReservedList()
    {
        PropModels.ModelFrames frames = new(
            [[new PropVertex(0f, 0f, 0f, 0f, 0f, MaterialIndex: 1) { Weights = (1f, 0f, 0f), Bones = (0, 0, 0) }]],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("root"));
        EntityModelSet models = new() { Geometry = _ => frames };

        models.LoadMdl("models/first.mdl").ShouldNotBeNull();
        long reserved = models.VertexBytes;
        models.LoadMdl("models/second.mdl").ShouldNotBeNull();

        // The control: the second model was packed, so the list did grow by its vertex.
        models.Vertices.Count.ShouldBe(2);
        models.VertexBytes.ShouldBe(reserved);
    }
}
