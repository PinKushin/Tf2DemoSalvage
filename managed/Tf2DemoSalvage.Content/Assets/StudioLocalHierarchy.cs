using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Content.Assets.StudioLayout;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// An animation's local hierarchy: the bones that hang from another parent while it plays, such as a weapon that moves to the
/// other hand (B1077). <c>mstudiolocalhierarchy_t</c> (<c>studio.h</c>) and <c>CalcLocalHierarchyAnimation</c>
/// (<c>bone_setup.cpp:664-767</c>).
/// </summary>
/// <remarks>
/// **The last thing <c>CalcAnimation</c> and <c>CalcVirtualAnimation</c> do** (<c>:1134-1157</c>, <c>:990-1022</c>), so it
/// is part of each animation's own pose: before a grid blends its corners, before <c>AddLocalLayers</c>, before
/// <c>SlerpBones</c> lays the sequence on the others whichever way it does (over, added, or in world space), and before
/// any IK. An animation with no data to read has returned by then.
///
/// **The space is the model's**: both chains are built from a fake identity root (<c>:686</c>), so where the entity stands
/// does not enter.
/// </remarks>
internal static class StudioLocalHierarchy
{
    /// <summary>Bytes of <c>mstudiolocalhierarchy_t</c>: two bones, four cycles, a frame, an offset and four unused.</summary>
    internal const int Stride = 48;

    /// <summary>Applies every row of one animation to its sampled pose, in the file's order.</summary>
    /// <param name="file">The bytes of the <c>.mdl</c> holding the animation.</param>
    /// <param name="group">How that model's bones land on the posed skeleton.</param>
    /// <param name="animation">Which local animation.</param>
    /// <param name="cycle">The cycle <c>CalcPoseSingle</c> hands it, in range.</param>
    /// <param name="at">The frame that cycle lands on and how far past it, the engine's <c>iFrame</c> and <c>s</c>.</param>
    /// <param name="pose">Its sample, one entry a bone, changed in place; an empty one is left empty.</param>
    /// <param name="workspace">The skeleton's pose storage.</param>
    /// <returns><paramref name="pose"/>.</returns>
    internal static List<StudioBonePose> Apply(
        ReadOnlyMemory<byte> file,
        StudioRemap group,
        int animation,
        float cycle,
        (int Frame, float Fraction) at,
        List<StudioBonePose> pose,
        StudioPoseWorkspace workspace)
    {
        ReadOnlySpan<byte> bytes = file.Span;

        if (pose.Count == 0 || animation < 0 || animation >= StudioAnimation.Count(file))
        {
            return pose;
        }

        long description = BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderAnimationIndexOffset..]) + ((long)animation * AnimationStride);

        if (description < 0 || description + AnimationStride > bytes.Length)
        {
            return pose;
        }

        int count = Int(bytes, description + AnimationLocalHierarchyCountOffset);
        int index = Int(bytes, description + AnimationLocalHierarchyIndexOffset);

        // `pHierarchy( i )` (`studio.cpp:206-226`) is null with no index, and with a block that is not there.
        if (count <= 0 || index == 0 ||
            StudioAnimationBlocks.At(bytes, (int)description, Int(bytes, description + AnimationBlockOffset), index) is not { } rows)
        {
            return pose;
        }

        if (rows < 0 || rows + ((long)count * Stride) > bytes.Length)
        {
            return pose;
        }

        workspace.StartChains(pose.Count);

        for (int row = 0; row < count; row++)
        {
            ApplyRow(bytes, rows + ((long)row * Stride), group, cycle, at, pose, workspace);
        }

        return pose;
    }

    /// <summary>One row: <c>CalcVirtualAnimation</c>'s two bone maps (<c>:1002-1017</c>), then <c>CalcLocalHierarchyAnimation</c>.</summary>
    /// <remarks>
    /// **-1 is the model itself**, in a virtual model as written (<c>:1014-1017</c>). A model with no includes looks that -1 up in its bone flags
    /// (<c>:1149</c>), before the array's start; taken here as the virtual model takes it. Such a model also hands on a <c>pbone</c> its own loop has walked
    /// to the end (<c>:1095</c>, <c>:1151</c>), so its back solve reads a parent past the bones; the bone's own is taken here. A row whose bone or new
    /// parent is outside <c>boneMask</c> is skipped (<c>:1006</c>, <c>:1011</c>): the mask is "used by anything", which every build here asks for.
    /// </remarks>
    private static void ApplyRow(
        ReadOnlySpan<byte> bytes,
        long row,
        StudioRemap group,
        float cycle,
        (int Frame, float Fraction) at,
        List<StudioBonePose> pose,
        StudioPoseWorkspace workspace)
    {
        int bone = Posed(Int(bytes, row), group, pose.Count);
        int stated = Int(bytes, row + 4);
        int parent = stated == -1 ? -1 : Posed(stated, group, pose.Count);
        long track = row + Int(bytes, row + 28);

        if (bone < 0 || (parent < 0 && stated != -1) || track <= row || track + StudioIkRules.CompressedErrorStride > bytes.Length ||
            Weight(cycle, (Float(bytes, row + 8), Float(bytes, row + 12), Float(bytes, row + 16), Float(bytes, row + 20))) is not { } weight)
        {
            return;
        }

        StudioIkRules.Decompressed(
            bytes[(int)track..],
            at.Frame - Int(bytes, row + 24),
            at.Fraction,
            out (float X, float Y, float Z) position,
            out (float X, float Y, float Z, float W) rotation);

        // `BuildBoneChain` for the bone and then for its new parent (`:718-731`). What is built is kept for the rows after this
        // one, and the bone's own entry is its new place at full strength, whatever the weight: Valve's.
        BuildChain(bone, group.Skeleton, pose, workspace);

        Span<float> local = stackalloc float[12];
        StudioBones.FromQuaternion(rotation, position, local);

        if (parent >= 0)
        {
            BuildChain(parent, group.Skeleton, pose, workspace);
            StudioBones.Concatenate(workspace.BoneToWorld[parent], local, workspace.BoneToWorld[bone]);
        }
        else
        {
            local.CopyTo(workspace.BoneToWorld[bone]);
        }

        // "back solve" (`:733-767`): out of the model's space into its ordinary parent's.
        int owner = group.Skeleton[bone].Parent;

        if (owner >= 0 && owner < pose.Count)
        {
            Span<float> inverse = stackalloc float[12];
            StudioBones.Invert(workspace.BoneToWorld[owner], inverse);
            StudioBones.Concatenate(inverse, workspace.BoneToWorld[bone], local);
        }
        else
        {
            workspace.BoneToWorld[bone].CopyTo(local);
        }

        rotation = StudioBones.ToQuaternion(local);
        position = (local[3], local[7], local[11]);

#pragma warning disable S1244 // Valve's own test: `if (weight == 1.0f)`.
        if (weight != 1f)
#pragma warning restore S1244
        {
            // **`Lerp( weight, p1, pos[iBone] )` runs from the NEW place to the old one** (`:747`, `:765`; `Lerp( percent, A, B )`,
            // `mathlib.h:632`), where the rotation runs from the old to the new. Valve's own, kept.
            StudioBonePose held = pose[bone];
            rotation = ValveQuaternion.Slerp(held.Rotation, rotation, weight);
            position = (
                position.X + ((held.Position.X - position.X) * weight),
                position.Y + ((held.Position.Y - position.Y) * weight),
                position.Z + ((held.Position.Z - position.Z) * weight));
        }

        pose[bone] = new StudioBonePose(bone, position, rotation);
    }

    /// <summary>A row's influence at a cycle, or null where it has none and the bone is left alone (<c>:688-714</c>).</summary>
    /// <param name="cycle">The cycle.</param>
    /// <param name="ramp">Where the influence begins, is full, is full no more, and ends.</param>
    /// <returns>The weight. 0 exactly at the start is a weight, and still moves the bone.</returns>
    internal static float? Weight(float cycle, (float Start, float Peak, float Tail, float End) ramp)
    {
        // "check to see if there's a ramp on the influence"
        if (!(ramp.Tail - ramp.Peak < 1f))
        {
            return 1f;
        }

        float index = ramp.End > 1f && cycle < ramp.Start ? cycle + 1f : cycle;

        if (index < ramp.Start || index >= ramp.End)
        {
            return null;
        }

        float weight = 1f;

#pragma warning disable S1244 // Valve's own guards against a ramp of no length.
        if (index < ramp.Peak && ramp.Start != ramp.Peak)
        {
            weight = (index - ramp.Start) / (ramp.Peak - ramp.Start);
        }
        else if (index > ramp.Tail && ramp.End != ramp.Tail)
        {
            weight = (ramp.End - index) / (ramp.End - ramp.Tail);
        }
#pragma warning restore S1244

        // `SimpleSpline` (`mathlib.h:1146-1152`).
        float squared = weight * weight;

        return (3f * squared) - (2f * squared * weight);
    }

    /// <summary><c>BuildBoneChain</c> from an identity root (<c>:3468-3495</c>), kept in the workspace until the next animation.</summary>
    /// <remarks>
    /// Recursive as Valve's ("evil recursive!!!"), and marked before its parent is asked for, so a file whose parents go round ends instead
    /// of overflowing the stack. The skeleton has at most <see cref="StudioReaderLimits.Bones"/>. <c>Animation.BoneChain</c> is the lock brackets' own, in an
    /// assembly this one cannot see.
    /// </remarks>
    private static void BuildChain(int bone, IReadOnlyList<StudioBone> skeleton, List<StudioBonePose> pose, StudioPoseWorkspace workspace)
    {
        if (workspace.Built[bone])
        {
            return;
        }

        workspace.Built[bone] = true;

        int parent = skeleton[bone].Parent;

        if (parent < 0 || parent >= pose.Count)
        {
            StudioBones.FromQuaternion(pose[bone].Rotation, pose[bone].Position, workspace.BoneToWorld[bone]);
            return;
        }

        BuildChain(parent, skeleton, pose, workspace);

        Span<float> local = stackalloc float[12];
        StudioBones.FromQuaternion(pose[bone].Rotation, pose[bone].Position, local);
        StudioBones.Concatenate(workspace.BoneToWorld[parent], local, workspace.BoneToWorld[bone]);
    }

    /// <summary><c>masterBone[ bone ]</c>: a bone of the animation's model as one of the posed skeleton's, or -1 where it has none or nothing uses it.</summary>
    private static int Posed(int bone, StudioRemap group, int count)
    {
        if (group.Tracks is { } tracks)
        {
            bone = bone >= 0 && bone < tracks.Length ? tracks[bone] : -1;
        }

        return bone >= 0 && bone < count && (group.Skeleton[bone].Flags & StudioBoneFlags.UsedByAnything) != 0 ? bone : -1;
    }

    private static int Int(ReadOnlySpan<byte> bytes, long at) => BinaryPrimitives.ReadInt32LittleEndian(bytes[(int)at..]);

    private static float Float(ReadOnlySpan<byte> bytes, long at) => BinaryPrimitives.ReadSingleLittleEndian(bytes[(int)at..]);
}
