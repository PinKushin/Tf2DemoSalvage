using System;
using System.Buffers.Binary;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

using static Tf2DemoSalvage.Content.Assets.StudioLayout;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>
/// How long a sequence takes to cross-fade in and out — <c>fadeintime</c> and <c>fadeouttime</c>.
/// </summary>
/// <remarks>
/// **These are the whole of `MaintainSequenceTransitions`' timing.** When an entity's sequence
/// changes, `CSequenceTransitioner::CheckForSequenceChange` (`sequence_Transitioner.cpp:46`) keeps
/// the OUTGOING one alive and fading:
///
/// <code>
///   currentblend->m_flLayerFadeOuttime = MIN( prevseqdesc.fadeouttime, seqdesc.fadeintime );
/// </code>
///
/// so it takes one field from the sequence being left and one from the sequence being entered, and
/// neither alone is the answer. Without them every sequence change is a cut: a player who stops
/// running snaps from the run pose to the idle in one frame.
///
/// **Valve's default for both is 0.2 seconds** (`studio.h:854`), but the value is per sequence and
/// authored, so it is read rather than assumed — a sequence that says zero is asking not to be
/// faded, and `GetFadeout` returns zero weight for it immediately.
/// </remarks>
public static class StudioSequenceFade
{
    /// <summary>How long this sequence takes to blend in, in seconds.</summary>
    /// <param name="file">The <c>.mdl</c>'s bytes.</param>
    /// <param name="sequence">Which local sequence.</param>
    /// <returns>Its <c>fadeintime</c>, or zero when it cannot be read.</returns>
    public static float In(ReadOnlyMemory<byte> file, int sequence) =>
        Read(file, sequence, SequenceFadeInOffset);

    /// <summary>How long this sequence takes to blend out, in seconds.</summary>
    /// <param name="file">The <c>.mdl</c>'s bytes.</param>
    /// <param name="sequence">Which local sequence.</param>
    /// <returns>Its <c>fadeouttime</c>, or zero when it cannot be read.</returns>
    public static float Out(ReadOnlyMemory<byte> file, int sequence) =>
        Read(file, sequence, SequenceFadeOutOffset);

    /// <summary>A merged sequence's fade times, and whether entering it cuts (`STUDIO_SNAP`).</summary>
    /// <param name="files">The merged model's files, root first.</param>
    /// <param name="table">Its merged sequences.</param>
    /// <param name="groups">Each file's sequences.</param>
    /// <param name="sequence">The merged sequence number.</param>
    /// <returns>Its fade; no times and no cut for a sequence the model lacks.</returns>
    public static SequenceFade Of(
        IReadOnlyList<byte[]> files,
        StudioSequenceTable table,
        IReadOnlyList<(int Group, IReadOnlyList<StudioSequence> Sequences)> groups,
        int sequence)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(table);
        ArgumentNullException.ThrowIfNull(groups);

        return table.At(sequence) is { } where &&
            where.Group < files.Count &&
            where.Group < groups.Count &&
            where.Local < groups[where.Group].Sequences.Count
                ? new SequenceFade(
                    In(files[where.Group], where.Local),
                    Out(files[where.Group], where.Local),
                    groups[where.Group].Sequences[where.Local].Snaps)
                : default;
    }

    /// <summary>Reads one float out of a sequence descriptor.</summary>
    /// <param name="file">The <c>.mdl</c>'s bytes.</param>
    /// <param name="sequence">Which local sequence.</param>
    /// <param name="offset">The field's byte offset within the descriptor.</param>
    /// <returns>The value, or zero when the sequence cannot be reached.</returns>
    private static float Read(ReadOnlyMemory<byte> file, int sequence, int offset)
    {
        ReadOnlySpan<byte> bytes = file.Span;

        if (sequence < 0 || bytes.Length < HeaderSequenceIndexOffset + 4)
        {
            return 0f;
        }

        if (sequence >= BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderSequenceCountOffset..]))
        {
            return 0f;
        }

        int start = BinaryPrimitives.ReadInt32LittleEndian(bytes[HeaderSequenceIndexOffset..]) +
            (sequence * SequenceStride);

        return start < 0 || start + SequenceStride > bytes.Length
            ? 0f
            : BinaryPrimitives.ReadSingleLittleEndian(bytes[(start + offset)..]);
    }
}
