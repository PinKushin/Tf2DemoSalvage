using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>What of an animation lies in the <c>.ani</c> (B1243) against <c>mstudioanimdesc_t::pAnimBlock</c>, <c>pAnim</c>, <c>pIKRule</c> and <c>pHierarchy</c> (`studio.cpp:43-226`).</summary>
/// <remarks>
/// A model here is put in block 1 whole: its <c>.ani</c> is a copy of it with some bytes before, <c>datastart</c> is where the animation's description is in
/// that copy, and what the animation says lies at an index from its description lies at the same index in the block. The model's own is wiped.
/// </remarks>
public sealed class StudioAnimationBlocksConformanceTests
{
    private const int Descriptions = 256, Before = 40;

    /// <summary>Animations of <see cref="SyntheticStudioAnimation"/>: whole in block 1; sections in the model and the last frame's in block 1.</summary>
    private const int Whole = 5, Sectioned = 9;

    [Test]
    public void Pose_AnAnimationInABlock_IsTheOneInTheFile()
    {
        byte[] model = SyntheticStudioAnimation.Synthetic();
        List<StudioBone> bones = SyntheticStudioAnimation.Skeleton();
        int description = Descriptions + (Whole * StudioLayout.AnimationStride);

        byte[] own = [.. model];
        Write(own, description + StudioLayout.AnimationBlockOffset, 0);
        IReadOnlyList<StudioBonePose> expected = StudioAnimation.Pose(own, bones, Whole, 3);
        expected.Count.ShouldBeGreaterThan(0, "the control: it has a pose");

        StudioAnimation.Pose(model, bones, Whole, 3).ShouldBeEmpty("with no .ani there is none");
        StudioAnimation.Pose(Blocked(model, description, wipe: Descriptions + (10 * StudioLayout.AnimationStride)), bones, Whole, 3).ShouldBe(expected);
    }

    /// <summary>A section in a block that is not there is the last frame of the last that is (`studio.cpp:135-149`).</summary>
    [Test]
    public void Pose_ASectionInABlock_IsThereOrTheOneBeforesLastFrame()
    {
        byte[] model = SyntheticStudioAnimation.Synthetic();
        List<StudioBone> bones = SyntheticStudioAnimation.Skeleton();
        int description = Descriptions + (Sectioned * StudioLayout.AnimationStride);
        int table = description + Read(model, description + StudioLayout.AnimationSectionIndexOffset);

        byte[] own = [.. model];
        Write(own, table + (3 * StudioLayout.AnimationSectionStride), 0);
        IReadOnlyList<StudioBonePose> last = StudioAnimation.Pose(own, bones, Sectioned, 9);

        StudioAnimation.Pose(Blocked(model, description), bones, Sectioned, 9).ShouldBe(last);

        // Frames 8 and up are the third section's; its fourth frame is past the animation's end and is still in the section.
        byte[] longer = [.. own];
        Write(longer, description + StudioLayout.AnimationFrameCountOffset, 13);
        StudioAnimation.Pose(model, bones, Sectioned, 9).ShouldBe(StudioAnimation.Pose(longer, bones, Sectioned, 11));
        last.ShouldNotBe(StudioAnimation.Pose(longer, bones, Sectioned, 11), "the control");

        // "model needs to be recompiled": one that says -1 is no animation, and nothing before it is taken (`studio.cpp:122-126`).
        Write(model, table + (3 * StudioLayout.AnimationSectionStride), -1);
        StudioAnimation.Pose(model, bones, Sectioned, 9).ShouldBeEmpty();
    }

    /// <summary>`GetAnimBlock` of one past the count, of -1, or of one whose start is out of the file has nothing.</summary>
    [TestCase(2, 0)]
    [TestCase(-1, 0)]
    [TestCase(1, int.MaxValue)]
    [TestCase(1, int.MinValue)]
    public void Pose_ABlockThatIsNotThere_IsNone(int block, int start)
    {
        byte[] model = SyntheticStudioAnimation.Synthetic();
        int description = Descriptions + (Whole * StudioLayout.AnimationStride);
        Write(model, description + StudioLayout.AnimationBlockOffset, block);
        byte[] joined = Blocked(model, description);

        if (start != 0)
        {
            Write(joined, Read(joined, StudioLayout.HeaderAnimationBlockIndexOffset) + StudioLayout.AnimationBlockStride, start);
        }

        StudioAnimation.Pose(joined, SyntheticStudioAnimation.Skeleton(), Whole, 3).ShouldBeEmpty();
    }

    [Test]
    public void Apply_RowsInABlock_AreTheOnesInTheFile()
    {
        byte[] model = SyntheticLocalHierarchy.Model(
            new SyntheticLocalHierarchy.Row(SyntheticLocalHierarchy.Weapon, SyntheticLocalHierarchy.LeftHand, 0.25f, 0.5f, 0.75f, 1f));
        Write(model, SyntheticLocalHierarchy.Description + StudioLayout.AnimationBlockOffset, 1);
        byte[] joined = Blocked(model, SyntheticLocalHierarchy.Description, wipe: SyntheticLocalHierarchy.Chain);

        StudioPoseWorkspace workspace = new();
        StudioRemap group = StudioRemap.Own(SyntheticLocalHierarchy.Skeleton());
        List<StudioBonePose> pose = StudioLocalHierarchy.Apply(
            joined, group, 0, 0.5f, (4, 0f), StudioAnimation.PoseBetweenInto(joined, group, 0, 4, 0f, workspace, 0), workspace);

        // `LocalHierarchyConformanceTests`: at the peak, in the other hand.
        pose[SyntheticLocalHierarchy.Weapon].Position.X.ShouldBe(-10f, 0.0001f);
        pose[SyntheticLocalHierarchy.Weapon].Position.Y.ShouldBe(10f, 0.0001f);
    }

    /// <summary>`pIKRule`: by `ikruleindex` in the model whatever the block, else by `animblockikruleindex` in the block, or in the model for block 0.</summary>
    [TestCase(0, 1, 7)]
    [TestCase(0, 0, 9)]
    [TestCase(1, 1, 9)]
    public void Read_RulesOfAnAnimationInABlock_AreWhereItSays(int index, int block, int type)
    {
        const int description = SyntheticLocalHierarchy.Description, inModel = 700, inBlock = 860;
        byte[] model = SyntheticLocalHierarchy.Model();
        Write(model, description + StudioLayout.AnimationBlockOffset, block);
        Write(model, description + StudioLayout.AnimationIkRuleCountOffset, 1);
        Write(model, description + StudioLayout.AnimationIkRuleIndexOffset, index == 0 ? 0 : inModel - description);
        Write(model, description + StudioLayout.AnimationBlockIkRuleIndexOffset, inBlock - description);
        Write(model, inBlock + 4, 7);
        byte[] joined = Blocked(model, description);
        Write(joined, inModel + 4, 9);
        Write(joined, inBlock + 4, 9);

        StudioIkRules.Read(joined, 0).ShouldHaveSingleItem().Type.ShouldBe(type);
    }

    [Test]
    public void FileOf_AModel_IsWhatItNames()
    {
        StudioAnimationBlocks.FileOf(SyntheticStudioAnimation.Synthetic()).ShouldBeNull();
        StudioAnimationBlocks.FileOf(new byte[100]).ShouldBeNull();
        StudioAnimationBlocks.FileOf(Blocked(SyntheticStudioAnimation.Synthetic(), Descriptions)).ShouldBe("models/some/boards.ani");
    }

    /// <summary>The boards a tank breaks on `mvm_decoy`: 11 blocks, a movement of 292 frames, and nothing of it past the first 30 without them.</summary>
    [Test]
    public void Pose_TheBoardsOfDecoy_FallTillTheLastFrame()
    {
        GameArchives archives = GameArchives.Open(GameInstall.Require());
        byte[] model = archives.Read("models/props_mvm/wood_boards_2bridges.mdl")!;
        string blocks = StudioAnimationBlocks.FileOf(model)!;
        blocks.ShouldBe("models/props_mvm/wood_boards_2bridges.ani");
        byte[] joined = StudioAnimationBlocks.Joined(model, archives.Read(blocks)!);
        IReadOnlyList<StudioBone> bones = StudioBones.Read(joined);

        StudioAnimation.Pose(joined, bones, 1, 0).Count.ShouldBe(bones.Count);
        StudioAnimation.Pose(joined, bones, 1, 291).Count.ShouldBe(bones.Count);
        float Lowest(int frame) => StudioAnimation.Pose(joined, bones, 1, frame).Min(static bone => bone.Position.Z);
        float Farthest(int frame) => StudioAnimation.Pose(joined, bones, 1, frame).Max(static bone => MathF.Abs(bone.Position.Y));
        Lowest(291).ShouldBeLessThan(Lowest(0));
        Farthest(291).ShouldBeGreaterThan(Farthest(0) + 500f);
    }

    /// <summary>A model with everything its animation says in block 1.</summary>
    /// <param name="model">The model.</param>
    /// <param name="description">Where the animation's description is.</param>
    /// <param name="wipe">From where on the model's own bytes are gone; 0 to keep them.</param>
    private static byte[] Blocked(byte[] model, int description, int wipe = 0)
    {
        byte[] name = [.. Encoding.ASCII.GetBytes("models/some\\boards.ani"), 0];
        byte[] own = [.. model, .. name, .. new byte[2 * StudioLayout.AnimationBlockStride]];
        int table = model.Length + name.Length;

        if (wipe != 0)
        {
            own.AsSpan(wipe, model.Length - wipe).Clear();
        }

        Write(own, StudioLayout.HeaderAnimationBlockNameOffset, model.Length);
        Write(own, StudioLayout.HeaderAnimationBlockCountOffset, 2);
        Write(own, StudioLayout.HeaderAnimationBlockIndexOffset, table);
        Write(own, table + StudioLayout.AnimationBlockStride, Before + description);

        return StudioAnimationBlocks.Joined(own, [.. new byte[Before], .. model]);
    }

    private static void Write(byte[] file, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);

    private static int Read(byte[] file, int at) => BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(at));
}
