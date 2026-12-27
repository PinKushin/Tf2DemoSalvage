using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

using Row = Tf2DemoSalvage.Content.Tests.Assets.SyntheticLocalHierarchy.Row;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>
/// A bone under another parent for part of an animation (B1077) against <c>CalcLocalHierarchyAnimation</c>
/// (<c>bone_setup.cpp:664-767</c>) and the two loops that call it (<c>:990-1022</c>, <c>:1134-1157</c>).
/// </summary>
/// <remarks>
/// In the fixture the weapon is at (1, 0, 0) in the right hand. In the left hand, at frame f, it is at (0, 10, f) in the model, which is
/// (-10, 10, f) seen from the right hand, turned 90 degrees.
/// </remarks>
public sealed class LocalHierarchyConformanceTests
{
    private const float Tolerance = 0.0001f;

    private static readonly Row ToTheLeftHand = new(SyntheticLocalHierarchy.Weapon, SyntheticLocalHierarchy.LeftHand, 0.25f, 0.5f, 0.75f, 1f);

    /// <summary>
    /// Before, on the ramp up, full, on the ramp down, and after. The rotation goes from the old to the new by the splined weight; the
    /// position is <c>Lerp( weight, p1, pos )</c> (<c>:765</c>), which starts at the NEW place and goes back towards the old: Valve's.
    /// </summary>
    [TestCase(0.125f, 1f, 0f, 0f, 0f, TestName = "Apply_BeforeTheStart_LeavesTheBone")]
    [TestCase(0.25f, -10f, 10f, 2f, 0f, TestName = "Apply_AtTheStart_PutsItAtTheNewPlaceUnturned")]
    [TestCase(0.3125f, -8.28125f, 8.4375f, 2.109375f, 14.0625f, TestName = "Apply_AQuarterUpTheRamp_IsByTheSplineOfAQuarter")]
    [TestCase(0.375f, -4.5f, 5f, 1.5f, 45f, TestName = "Apply_HalfUpTheRamp_IsHalfWay")]
    [TestCase(0.5f, -10f, 10f, 4f, 90f, TestName = "Apply_AtThePeak_IsInTheOtherHand")]
    [TestCase(0.625f, -10f, 10f, 5f, 90f, TestName = "Apply_BetweenPeakAndTail_IsInTheOtherHand")]
    [TestCase(0.75f, -10f, 10f, 6f, 90f, TestName = "Apply_AtTheTail_IsInTheOtherHand")]
    [TestCase(0.875f, -4.5f, 5f, 3.5f, 45f, TestName = "Apply_HalfDownTheRamp_IsHalfWay")]
    [TestCase(1f, 1f, 0f, 0f, 0f, TestName = "Apply_AtTheEnd_LeavesTheBone")]
    public void Apply_AlongTheCycle_FollowsTheRamp(float cycle, float x, float y, float z, float yaw)
    {
        StudioBonePose weapon = Sampled(cycle, ToTheLeftHand)[SyntheticLocalHierarchy.Weapon];

        ShouldBeAt(weapon, x, y, z);
        Yaw(weapon).ShouldBe(yaw, 0.01f);
    }

    /// <summary>The control: the same animation without the row never leaves the right hand.</summary>
    [Test]
    public void Apply_NoRow_LeavesThePoseAsSampled() =>
        ShouldBeAt(Sampled(0.5f)[SyntheticLocalHierarchy.Weapon], 1f, 0f, 0f);

    /// <summary>`if ( tail - peak &lt; 1.0f )` (<c>:692</c>): a row full for the whole cycle has no ramp and no end, at a cycle of one too.</summary>
    [TestCase(0f, 0f)]
    [TestCase(1f, 8f)]
    public void Apply_FullForTheWholeCycle_NeverEnds(float cycle, float z) =>
        ShouldBeAt(Sampled(cycle, ToTheLeftHand with { Start = 0f, Peak = 0f, Tail = 1f })[SyntheticLocalHierarchy.Weapon], -10f, 10f, z);

    /// <summary>An end past one goes round (<c>:696-697</c>): an eighth into the next turn is 1.125, half down the ramp; half way is 1.5, after it.</summary>
    [TestCase(0.75f, -10f, 10f, 6f)]
    [TestCase(0.125f, -4.5f, 5f, 0.5f)]
    [TestCase(0.5f, 1f, 0f, 0f)]
    public void Apply_AnEndPastOne_GoesRoundTheCycle(float cycle, float x, float y, float z) =>
        ShouldBeAt(
            Sampled(cycle, ToTheLeftHand with { Start = 0.75f, Peak = 0.75f, Tail = 1f, End = 1.25f })[SyntheticLocalHierarchy.Weapon], x, y, z);

    /// <summary>-1 is the model's own space (<c>:723-731</c>): (0, 0, 4) there is ten behind the right hand.</summary>
    [Test]
    public void Apply_ANewParentOfMinusOne_IsTheModel() =>
        ShouldBeAt(Sampled(0.5f, ToTheLeftHand with { NewParent = -1 })[SyntheticLocalHierarchy.Weapon], -10f, 0f, 4f);

    /// <summary>The track is read at `iFrame - iStart` (<c>:716</c>): frame 4 of a track that begins at 3 is its second.</summary>
    [Test]
    public void Apply_ATrackThatStartsLater_IsReadFromItsOwnFirstFrame() =>
        ShouldBeAt(Sampled(0.5f, ToTheLeftHand with { FirstFrame = 3 })[SyntheticLocalHierarchy.Weapon], -10f, 10f, 1f);

    /// <summary>
    /// One <c>boneToWorld</c> serves every row, and a row leaves its bone there at the new place in full, whatever its weight (<c>:718-731</c>).
    /// Half up the ramp the weapon stands at (0, 10, 3) in it, so the tip under the weapon is headed for (0, 10, 6), and half way there from
    /// (0, 0, 1). Built again from the weapon's blended place it would be elsewhere.
    /// </summary>
    [Test]
    public void Apply_ASecondRowUnderTheFirstsBone_StandsOnItsFullPlace() =>
        ShouldBeAt(
            Sampled(0.375f, ToTheLeftHand, new Row(SyntheticLocalHierarchy.Tip, SyntheticLocalHierarchy.Weapon, 0.25f, 0.5f, 0.75f, 1f))[SyntheticLocalHierarchy.Tip],
            0f,
            5f,
            3.5f);

    /// <summary>
    /// An included model's rows are numbered in it, and the chains are built through the POSED skeleton's parents (<c>:1002-1009</c>,
    /// <c>:3483</c>). The skeleton here has a bone the animation's model lacks where that model's right hand is numbered.
    /// </summary>
    [Test]
    public void Apply_OntoASkeletonOfAnotherOrder_IsTheSamePlace()
    {
        List<StudioBone> skeleton =
        [
            SyntheticLocalHierarchy.Bone("root", -1, (0f, 0f, 0f)),
            SyntheticLocalHierarchy.Bone("extra", 0, (50f, 0f, 0f)),
            SyntheticLocalHierarchy.Bone("hand_R", 0, (10f, 0f, 0f)),
            SyntheticLocalHierarchy.Bone("hand_L", 0, (0f, 10f, 0f)),
            SyntheticLocalHierarchy.Bone("weapon", 2, (0f, 0f, 0f)),
        ];

        ShouldBeAt(Sampled(0.5f, StudioRemap.Onto(skeleton, SyntheticLocalHierarchy.Skeleton()), ToTheLeftHand)[4], -10f, 10f, 4f);
    }

    /// <summary>`if (iNewParent >= 0 …)` (<c>:1009</c>): a skeleton without the new parent keeps the bone where its own track has it.</summary>
    [Test]
    public void Apply_ANewParentTheSkeletonLacks_LeavesTheBone()
    {
        List<StudioBone> skeleton =
        [
            SyntheticLocalHierarchy.Bone("root", -1, (0f, 0f, 0f)),
            SyntheticLocalHierarchy.Bone("hand_R", 0, (10f, 0f, 0f)),
            SyntheticLocalHierarchy.Bone("weapon", 1, (0f, 0f, 0f)),
        ];

        ShouldBeAt(Sampled(0.5f, StudioRemap.Onto(skeleton, SyntheticLocalHierarchy.Skeleton()), ToTheLeftHand)[2], 1f, 0f, 0f);
    }

    /// <summary>`boneFlags( … ) &amp; boneMask` (<c>:1006</c>, <c>:1011</c>): a row whose bone or new parent nothing uses is skipped.</summary>
    [TestCase(SyntheticLocalHierarchy.Weapon)]
    [TestCase(SyntheticLocalHierarchy.LeftHand)]
    public void Apply_ABoneNothingUses_LeavesTheBone(int unused)
    {
        List<StudioBone> skeleton = SyntheticLocalHierarchy.Skeleton();
        skeleton[unused] = skeleton[unused] with { Flags = 0 };

        ShouldBeAt(Sampled(0.5f, StudioRemap.Own(skeleton), ToTheLeftHand)[SyntheticLocalHierarchy.Weapon], 1f, 0f, 0f);
    }

    /// <summary>
    /// An animation with rows and no track, as twelve shipped ones are, stays without a pose: each has `STUDIO_ALLZEROS`, for which
    /// `CalcPoseSingle` samples nothing (<c>:1816-1829</c>, <c>:1994</c>), so nothing is laid on the pose under it.
    /// </summary>
    [Test]
    public void Apply_AnAnimationWithNoTrack_StaysWithoutAPose()
    {
        byte[] model = SyntheticLocalHierarchy.Model(ToTheLeftHand);
        model[SyntheticLocalHierarchy.Chain] = byte.MaxValue;
        model[SyntheticLocalHierarchy.Description + StudioLayout.AnimationFlagsOffset] = 0x20;

        Sampled(model, 0.5f, StudioRemap.Own(SyntheticLocalHierarchy.Skeleton())).ShouldBeEmpty();
    }

    /// <summary>A model is a file from anywhere: rows past its end, a track out of it or a bone it has not are left alone, and nothing throws.</summary>
    [TestCase(SyntheticLocalHierarchy.Description + StudioLayout.AnimationLocalHierarchyCountOffset, int.MaxValue)]
    [TestCase(SyntheticLocalHierarchy.Description + StudioLayout.AnimationLocalHierarchyIndexOffset, int.MaxValue)]
    [TestCase(SyntheticLocalHierarchy.Description + StudioLayout.AnimationLocalHierarchyIndexOffset, int.MinValue)]
    [TestCase(SyntheticLocalHierarchy.Rows + 28, int.MaxValue)]
    [TestCase(SyntheticLocalHierarchy.Rows + 28, int.MinValue)]
    [TestCase(SyntheticLocalHierarchy.Rows, 200)]
    public void Apply_ARowOutOfTheFile_LeavesTheBone(int at, int value)
    {
        byte[] model = SyntheticLocalHierarchy.Model(ToTheLeftHand);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(model.AsSpan(at), value);

        ShouldBeAt(Sampled(model, 0.5f, StudioRemap.Own(SyntheticLocalHierarchy.Skeleton()))[SyntheticLocalHierarchy.Weapon], 1f, 0f, 0f);
    }

    private static List<StudioBonePose> Sampled(float cycle, params Row[] rows) =>
        Sampled(cycle, StudioRemap.Own(SyntheticLocalHierarchy.Skeleton()), rows);

    private static List<StudioBonePose> Sampled(float cycle, StudioRemap group, params Row[] rows) =>
        Sampled(SyntheticLocalHierarchy.Model(rows), cycle, group);

    /// <summary>One animation sampled as <c>PropModels.SkinnedModel.PoseAt</c> samples it.</summary>
    private static List<StudioBonePose> Sampled(byte[] model, float cycle, StudioRemap group)
    {
        StudioPoseWorkspace workspace = new();
        (int frame, float fraction) = StudioSequences.FrameAt(cycle, SyntheticLocalHierarchy.Frames, loops: false);
        List<StudioBonePose> pose = StudioAnimation.PoseBetweenInto(model, group, 0, frame, fraction, workspace, 0);

        return StudioLocalHierarchy.Apply(model, group, 0, cycle, (frame, fraction), pose, workspace);
    }

    private static void ShouldBeAt(StudioBonePose bone, float x, float y, float z)
    {
        bone.Position.X.ShouldBe(x, Tolerance);
        bone.Position.Y.ShouldBe(y, Tolerance);
        bone.Position.Z.ShouldBe(z, Tolerance);
    }

    private static float Yaw(StudioBonePose bone) =>
        float.RadiansToDegrees(2f * MathF.Atan2(bone.Rotation.Z, bone.Rotation.W));
}
