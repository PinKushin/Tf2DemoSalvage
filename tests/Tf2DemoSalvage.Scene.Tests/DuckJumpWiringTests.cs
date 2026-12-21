using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The duck-jump correction the host computed reaches the skeleton (B314, B768).
/// </summary>
/// <remarks>
/// Whether he is ducking with no ground entity, and how far the ramp has run, is the player's own state
/// (`c_tf_player.cpp:8764`), which `ClientEntity` keeps and Core's tests hold. Here: the share he carries lowers the drawn
/// skeleton by that share of the hull difference, twenty units.
/// </remarks>
public sealed class DuckJumpWiringTests
{
    [TestCase(1f, 20f)]
    [TestCase(0.5f, 10f)]
    [TestCase(0f, 0f)]
    public void Instances_APlayersDuckJumpShare_LowersTheSkeletonByThatShareOfTheHullDifference(float share, float offset)
    {
        EntityModelSet models = Posed(Cabinet(new PlayerBoneState([], share)));

        models.DuckJumpOffsetOf(9).ShouldNotBeNull().ShouldBe(offset, 1e-3d);
    }

    /// <summary>The control: an entity with no player state is never lowered.</summary>
    [Test]
    public void Instances_APropWithNoPlayerState_IsNotLowered()
    {
        Posed(Cabinet(null)).DuckJumpOffsetOf(9).ShouldNotBeNull().ShouldBe(0f);
    }

    /// <summary>Builds a scene with the one prop and poses it.</summary>
    private static EntityModelSet Posed(SceneProp prop)
    {
        EntityModelSet models = new() { Geometry = _ => Frames() };

        List<SceneProp> drawn = [prop];

        models.Add(drawn, _ => Frames());
        models.Instances(drawn, [], seconds: 0d);

        return models;
    }

    /// <summary>A prop carrying the given player bone state.</summary>
    private static SceneProp Cabinet(PlayerBoneState? bones) =>
        new(
            9,
            "models/props_gameplay/resupply_locker.mdl",
            SceneMath.Classify("models/props_gameplay/resupply_locker.mdl"),
            new ScenePose { Sequence = 0, Cycle = 0f, HostBones = bones },
            null);

    private static PropModels.ModelFrames Frames()
    {
        PropModels.SkinnedModel model = SyntheticSkinnedModel.WithBones("root");

        return new PropModels.ModelFrames(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)>
            {
                [0] = (0, 1, 0f),
            },
            [0],
            [true],
            Skinned: model);
    }
}
