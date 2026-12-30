using System;
using System.Buffers.Binary;

using static Tf2DemoSalvage.Content.Assets.StudioLayout;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>The part of a model's animation that lies in a file of its own, the <c>.ani</c> (B1243).</summary>
/// <remarks>
/// <code>
/// mstudioanimdesc_t::pAnimBlock (studio.cpp:43-63)   block -1: none; block 0: this + index; else GetAnimBlock( block ) + index
/// studiohdr_t (studio.h:2341-2347)                   szanimblocknameindex, numanimblocks, animblockindex: { datastart, dataend } a block, block 0 none
/// </code>
///
/// **The two files are read as one**, the <c>.ani</c> behind the model, so every reader of an animation goes on taking one file. The engine streams
/// a block in when it is first asked for and holds the last frame it has until then (<c>mod_load_showstall</c>); here a block is there or it is not.
/// </remarks>
public static class StudioAnimationBlocks
{
    /// <summary>The <c>.ani</c> a model names.</summary>
    /// <param name="model">The <c>.mdl</c>'s bytes.</param>
    /// <returns>Its path; null for a model whose animations are all its own.</returns>
    public static string? FileOf(ReadOnlySpan<byte> model) =>
        model.Length >= HeaderAnimationBlockIndexOffset + sizeof(int) && Int(model, HeaderAnimationBlockCountOffset) > 0 &&
        StudioStrings.At(model, Int(model, HeaderAnimationBlockNameOffset)) is { Length: > 0 } name
            ? name.Replace('\\', '/')
            : null;

    /// <summary>A model with its blocks behind it.</summary>
    /// <param name="model">The <c>.mdl</c>'s bytes.</param>
    /// <param name="blocks">The <c>.ani</c>'s.</param>
    /// <returns>Both, the header's <c>length</c> saying where the second begins.</returns>
    /// <exception cref="ArgumentNullException">An argument is null.</exception>
    public static byte[] Joined(byte[] model, byte[] blocks)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(blocks);

        byte[] both = [.. model, .. blocks];
        BinaryPrimitives.WriteInt32LittleEndian(both.AsSpan(HeaderLengthOffset), model.Length);
        return both;
    }

    /// <summary><c>pAnimBlock( block, index )</c>.</summary>
    /// <param name="bytes">The model, <see cref="Joined"/> with its blocks or not.</param>
    /// <param name="description">Where the animation's description is, which block 0 counts from.</param>
    /// <param name="block">The block.</param>
    /// <param name="index">The offset in it.</param>
    /// <returns>Where that is; null for a block that is not there.</returns>
    internal static int? At(ReadOnlySpan<byte> bytes, int description, int block, int index)
    {
        if (block == 0)
        {
            return index == 0 ? null : description + index;
        }

        if (block < 0 || bytes.Length < HeaderAnimationBlockIndexOffset + sizeof(int) || block >= Int(bytes, HeaderAnimationBlockCountOffset))
        {
            return null;
        }

        long entry = Int(bytes, HeaderAnimationBlockIndexOffset) + ((long)block * AnimationBlockStride);
        int file = Int(bytes, HeaderLengthOffset);

        if (entry < 0 || entry + AnimationBlockStride > bytes.Length || file <= 0)
        {
            return null;
        }

        long at = (long)file + Int(bytes, (int)entry) + index;
        return at >= file && at < bytes.Length ? (int)at : null;
    }

    private static int Int(ReadOnlySpan<byte> bytes, int at) => BinaryPrimitives.ReadInt32LittleEndian(bytes[at..]);
}
