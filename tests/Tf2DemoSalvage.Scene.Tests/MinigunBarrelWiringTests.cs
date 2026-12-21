using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The barrel's angle the demo player keeps reaches the `barrel` bone, and no other (B347, D283 group G):
/// `CTFMinigun::StandardBlendingRules` writes `m_flBarrelAngle` over the bone `LookupBone( "barrel" )` found, inside
/// `if ( m_iBarrelBone != -1 )` (`tf_weapon_minigun.cpp:1048`, `:1076-1090`). What turns the angle is
/// `MinigunBarrelConformanceTests`'.
/// </summary>
public sealed class MinigunBarrelWiringTests
{
    [TestCase(1.5f, true, 1, 1.5f)]
    [TestCase(1.5f, false, 0, 0f)]
    [TestCase(null, true, 0, 0f)]
    public void Instances_APropsBarrelAngle_IsWrittenOnABoneCalledBarrelOnly(float? angle, bool barrel, int written, float furthest)
    {
        PropModels.ModelFrames model = Frames(barrel);
        EntityModelSet models = new() { Geometry = _ => model };
        List<SceneProp> drawn =
        [
            new(
                9,
                "models/weapons/c_models/c_minigun/c_minigun.mdl",
                SceneModelKind.Studio,
                new ScenePose { Sequence = 0, Cycle = 0f, BarrelAngle = angle },
                null),
        ];

        models.Add(drawn, _ => model);
        models.Instances(drawn, [], seconds: 0d);

        (models.SpunBarrels, models.FurthestBarrelAngle).ShouldBe((written, furthest));
    }

    private static PropModels.ModelFrames Frames(bool barrel) =>
        new(
            [
                new PropVertex[]
                {
                    new(1f, 0f, 0f, 0f, 0f, MaterialIndex: 3),
                    new(0f, 1f, 0f, 1f, 0f, MaterialIndex: 3),
                    new(0f, 0f, 1f, 0f, 1f, MaterialIndex: 3),
                },
            ],
            new Dictionary<int, (int Start, int Frames, float CyclesPerSecond)> { [0] = (0, 1, 0f) },
            [0],
            [true],
            Skinned: SyntheticSkinnedModel.WithBones("weapon_bone", barrel ? "barrel" : "grip"));
}
