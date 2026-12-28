using System.Collections.Generic;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Content.Tests.Assets;

using Row = Tf2DemoSalvage.Content.Tests.Assets.SyntheticLocalHierarchy.Row;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>
/// The skeleton a model is drawn with has the bone in the other hand (B1077): <c>SkinnedModel.NewSkeleton</c>, built into the matrices the
/// drawing reads, and not the function alone, which <c>LocalHierarchyConformanceTests</c> holds.
/// </summary>
public sealed class LocalHierarchyWiringTests
{
    /// <summary>`STUDIO_LOOPING` and `STUDIO_DELTA` (`studio.h:3078`, `:3080`).</summary>
    private const int Looping = 0x0001, Delta = 0x0004;

    /// <summary>
    /// As the main sequence: at (11, 0, 0) in the right hand before the row starts, at (0, 10, 4) in the left at its peak; and the same through a
    /// blend grid, each corner's own pose having the row applied before the corners are blended (`CalcPoseSingle`, `bone_setup.cpp:1990-2105`).
    /// </summary>
    [TestCase(0.125f, false, 11f, 0f, 0f)]
    [TestCase(0.5f, false, 0f, 10f, 4f)]
    [TestCase(0.5f, true, 0f, 10f, 4f)]
    public void Build_AMainSequenceWithALocalHierarchy_HangsTheWeaponFromTheOtherHand(float cycle, bool grid, float x, float y, float z)
    {
        SkeletonPose skeleton = Model(Sequence(0, grid)).NewSkeleton();
        skeleton.Sequence = 0;
        skeleton.Cycle = cycle;
        skeleton.PoseValues = [0.5f];

        ShouldBeAt(Weapon(skeleton), x, y, z);
    }

    /// <summary>
    /// As a layer over another sequence, half in: the row is part of the layer's own pose (`CalcPoseSingle` into `pos2`, `:2436`), which `SlerpBones` then lays
    /// over the main one's (`:2440`). Half way in the right hand's space from (1, 0, 0) to (-10, 10, 4).
    /// </summary>
    [Test]
    public void Build_ALayerWithALocalHierarchy_IsBlendedFromItsOwnPlace()
    {
        SkeletonPose skeleton = Model(Sequence(0, grid: false)).NewSkeleton();
        skeleton.Sequence = 0;
        skeleton.Cycle = 0.125f;
        skeleton.Layers = [new PoseLayer(0, 0.5f, 0.5f, [1f, 1f, 1f, 1f, 1f])];

        ShouldBeAt(Weapon(skeleton), 10f - 4.5f, 5f, 2f);
    }

    /// <summary>A layer that adds (`STUDIO_DELTA`, `:1434-1468`) adds what the row made of it: (1, 0, 0) and (-10, 10, 4), in the right hand.</summary>
    [Test]
    public void Build_AnAddedLayerWithALocalHierarchy_AddsItsOwnPlace()
    {
        SkeletonPose skeleton = Model(Sequence(0, grid: false), Sequence(Delta, grid: false)).NewSkeleton();
        skeleton.Sequence = 0;
        skeleton.Cycle = 0.125f;
        skeleton.Layers = [new PoseLayer(1, 0.5f, 1f, [0f, 0f, 0f, 1f, 0f], Delta: true)];

        ShouldBeAt(Weapon(skeleton), 10f - 9f, 10f, 4f);
    }

    /// <summary>
    /// The cycle comes to the row in range, as `CalcPoseSingle` brings it there (`:1977-1988`): one and a half is a half for a loop, at the peak, and one
    /// for a one-shot, after the end.
    /// </summary>
    [TestCase(Looping, 0f, 10f, 4f)]
    [TestCase(0, 11f, 0f, 0f)]
    public void Build_ACyclePastOne_IsBroughtIntoRangeFirst(int flags, float x, float y, float z)
    {
        SkeletonPose skeleton = Model(Sequence(flags, grid: false)).NewSkeleton();
        skeleton.Sequence = 0;
        skeleton.Cycle = 1.5f;

        ShouldBeAt(Weapon(skeleton), x, y, z);
    }

    private static float[] Weapon(SkeletonPose skeleton)
    {
        int bones = SyntheticLocalHierarchy.Skeleton().Count;
        BoneAccessor into = new(bones);
        skeleton.Build(SyntheticLocalHierarchy.Used, currentTime: 0d, into, new BoneBitList(bones));

        return into.BoneForWrite(SyntheticLocalHierarchy.Weapon);
    }

    private static void ShouldBeAt(float[] matrix, float x, float y, float z)
    {
        matrix[3].ShouldBe(x, 0.0001f);
        matrix[7].ShouldBe(y, 0.0001f);
        matrix[11].ShouldBe(z, 0.0001f);
    }

    private static StudioSequence Sequence(int flags, bool grid) =>
        new(
            Animation: 0,
            Flags: flags,
            Label: $"swap {flags} {grid}",
            Blend: grid
                ? new StudioBlendGrid(
                    groupX: 2,
                    groupY: 1,
                    animations: [0, 0],
                    parameterX: 0,
                    parameterY: -1,
                    startX: 0f,
                    endX: 1f,
                    startY: 0f,
                    endY: 0f)
                : null,
            Activity: "idle",
            ActivityWeight: 1);

    private static PropModels.SkinnedModel Model(params StudioSequence[] sequences)
    {
        List<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups = [(0, sequences)];
        Row row = new(SyntheticLocalHierarchy.Weapon, SyntheticLocalHierarchy.LeftHand, 0.25f, 0.5f, 0.75f, 1f);

        return new PropModels.SkinnedModel(
            Bones: SyntheticLocalHierarchy.Skeleton(),
            Models: [SyntheticLocalHierarchy.Model(row)],
            Sequences: StudioSequenceTable.Merge(groups),
            Groups: groups,
            PoseParameters: [new StudioPoseParameter("move_x", 0f, 1f, 0f)],
            MasterPose: [[0]]);
    }
}
