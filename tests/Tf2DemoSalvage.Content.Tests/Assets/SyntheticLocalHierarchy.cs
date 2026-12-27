using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Tf2DemoSalvage.Content.Assets;

namespace Tf2DemoSalvage.Content.Tests.Assets;

/// <summary>A hand-built <c>.mdl</c> with one animation whose weapon bone changes hands for part of the cycle (B1077).</summary>
/// <remarks>
/// Nine frames, so an eighth of the cycle is a frame. The weapon's ordinary track holds it at (1, 0, 0) in the right hand, unturned. Every
/// row's own track is the same: at (0, 0, its frame) in the new parent's space, turned 90 degrees about Z. Its own file so the Scene
/// tests can link it, as <see cref="SyntheticStudioAnimation"/> is.
/// </remarks>
internal static class SyntheticLocalHierarchy
{
    internal const int Root = 0, RightHand = 1, LeftHand = 2, Weapon = 3, Tip = 4;

    /// <summary>The animation's frame count.</summary>
    internal const int Frames = 9;

    /// <summary>`BONE_USED_BY_HITBOX` (`studio.h`): a use, so a build asked for it sets every bone up.</summary>
    internal const int Used = 0x100;

    /// <summary>Where the animation's description, its bone tracks and its rows are in the file.</summary>
    internal const int Description = 512, Chain = 640, Rows = 672;

    private const int Track = 960;

    /// <summary>One <c>mstudiolocalhierarchy_t</c>.</summary>
    internal readonly record struct Row(int Moved, int NewParent, float Start, float Peak, float Tail, float End, int FirstFrame = 0);

    /// <summary>Two hands ten units out along X and Y, the weapon in the right one, and a tip that hangs from the root.</summary>
    internal static List<StudioBone> Skeleton() =>
    [
        Bone("root", -1, (0f, 0f, 0f)),
        Bone("hand_R", Root, (10f, 0f, 0f)),
        Bone("hand_L", Root, (0f, 10f, 0f)),
        Bone("weapon", RightHand, (0f, 0f, 0f)),
        Bone("tip", Root, (0f, 0f, 1f)),
    ];

    internal static StudioBone Bone(string name, int parent, (float X, float Y, float Z) position) =>
        new(name, parent, position, (0f, 0f, 0f, 1f), default, Flags: Used);

    /// <summary>The model.</summary>
    /// <param name="rows">The animation's local hierarchy; none makes the control.</param>
    internal static byte[] Model(params Row[] rows)
    {
        byte[] file = new byte[1100];

        Write(file, StudioLayout.HeaderAnimationCountOffset, 1);
        Write(file, StudioLayout.HeaderAnimationIndexOffset, Description);
        Write(file, Description + StudioLayout.AnimationFrameCountOffset, Frames);
        Write(file, Description + StudioLayout.AnimationDataOffset, Chain - Description);
        Write(file, Description + StudioLayout.AnimationLocalHierarchyCountOffset, rows.Length);
        Write(file, Description + StudioLayout.AnimationLocalHierarchyIndexOffset, Rows - Description);

        // `mstudioanim_t`: the bone, `STUDIO_ANIM_RAWPOS`, no next, and a `Vector48` of (1, 0, 0).
        file[Chain] = Weapon;
        file[Chain + 1] = StudioFlags.AnimationRawPosition;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(Chain + 4), BitConverter.HalfToUInt16Bits((Half)1f));

        for (int index = 0; index < rows.Length; index++)
        {
            Row row = rows[index];
            int at = Rows + (index * StudioLocalHierarchy.Stride);

            Write(file, at, row.Moved);
            Write(file, at + 4, row.NewParent);
            Write(file, at + 8, row.Start);
            Write(file, at + 12, row.Peak);
            Write(file, at + 16, row.Tail);
            Write(file, at + 20, row.End);
            Write(file, at + 24, row.FirstFrame);
            Write(file, at + 28, Track - at);
        }

        // `mstudiocompressedikerror_t`: six scales, six offsets, then Z's nine values and the yaw's one, held.
        for (int channel = 0; channel < 6; channel++)
        {
            Write(file, Track + (channel * 4), channel == 5 ? MathF.PI / 2f : 1f);
        }

        Short(file, Track + 24 + (2 * 2), 36);
        Short(file, Track + 24 + (5 * 2), 56);

        file[Track + 36] = Frames;
        file[Track + 37] = Frames;

        for (int frame = 0; frame < Frames; frame++)
        {
            Short(file, Track + 38 + (frame * 2), (short)frame);
        }

        file[Track + 56] = 1;
        file[Track + 57] = Frames;
        Short(file, Track + 58, 1);

        return file;
    }

    private static void Write(byte[] file, int at, int value) => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(at), value);

    private static void Write(byte[] file, int at, float value) => BinaryPrimitives.WriteSingleLittleEndian(file.AsSpan(at), value);

    private static void Short(byte[] file, int at, short value) => BinaryPrimitives.WriteInt16LittleEndian(file.AsSpan(at), value);
}
