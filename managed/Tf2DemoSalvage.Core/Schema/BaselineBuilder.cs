using System;
using System.Collections.Generic;
using System.Globalization;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Schema;

/// <summary>
/// Routes <c>instancebaseline</c> string table entries into a decoder.
/// </summary>
/// <remarks>
/// **The class id is the entry's text, not its index** — and that is the reverse of
/// <c>userinfo</c>, where the entity index *is* the entry index (RISKS B22). Verified across the
/// corpus: here the two differ on essentially every entry, with index 0 carrying class 353 and
/// index 1 carrying class 318. Reusing the `userinfo` rule would file every baseline under the
/// wrong class, and a baseline attached to the wrong class still decodes — into the wrong
/// fields, with plausible values.
///
/// Unlike `userinfo`, entries here carry their text on *updates* too, so a baseline written
/// mid-match names its own class and no index-to-class map is needed.
/// </remarks>
public static class BaselineBuilder
{
    /// <summary>The table this reads. Updates name their table only by id, not by name.</summary>
    public const string TableName = "instancebaseline";

    /// <summary>Hands a message to the decoder's class baselines when it is this table's create or update.</summary>
    /// <param name="message">Any decoded message.</param>
    /// <param name="state">The decode state, which names an update's table by id.</param>
    /// <param name="decoder">Decoder whose class baselines it feeds.</param>
    /// <returns>Whether the message was this table's.</returns>
    /// <remarks>
    /// The timeline's route, shared with every instrument that restates it (B880 review 8), so the two cannot hold
    /// different baselines: a create replaces (B452), an update merges.
    /// </remarks>
    public static bool Route(INetMessage message, NetDecodeState state, EntityDecoder decoder)
    {
        ArgumentNullException.ThrowIfNull(state);

        switch (message)
        {
            case CreateStringTableMessage { Name: TableName } create:
                Replace(create.Entries, decoder);
                return true;

            case UpdateStringTableMessage update when state.StringTableName(update.TableId) == TableName:
                Apply(update.Entries, decoder);
                return true;

            default:
                return false;
        }
    }

    /// <summary>Starts the baselines again from a create's entries: a class it leaves out has none.</summary>
    /// <param name="entries">The create's entries.</param>
    /// <param name="decoder">Decoder whose class baselines are replaced.</param>
    /// <remarks>See <c>NameTable.Replace</c> for the engine's reader this follows (B452).</remarks>
    public static void Replace(IReadOnlyList<StringTableEntry> entries, EntityDecoder decoder)
    {
        if (decoder is null)
        {
            return;
        }

        decoder.ClearBaselines();
        Apply(entries, decoder);
    }

    /// <summary>Records every usable baseline in a table's entries.</summary>
    /// <param name="entries">Entries from a create or update message.</param>
    /// <param name="decoder">Decoder to record them in. Later entries replace earlier ones.</param>
    /// <remarks>
    /// Entries without a numeric class id, or without a payload, are skipped rather than
    /// recorded. A cleared entry carries no bits, and storing an empty baseline for its class
    /// would seed entities with nothing while making them look seeded — the difference between
    /// "no baseline" and "an empty baseline" is exactly what
    /// <see cref="EntityDecoder.Baseline"/> returns null to preserve.
    /// </remarks>
    public static void Apply(IReadOnlyList<StringTableEntry> entries, EntityDecoder decoder)
    {
        if (entries is null || decoder is null)
        {
            return;
        }

        foreach (StringTableEntry entry in entries)
        {
            // Stryker disable all : the guard condition spans several lines, so a mutant that
            // empties the guard body leaves 'classId' unassigned at its use below (CS0165), and
            // Safe Mode then drops every mutation in this method — B410.
            if (entry.UserData.Count == 0 ||
                !int.TryParse(
                    entry.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int classId))
            {
                continue;
            }

            // Stryker restore all

            decoder.SetBaseline(classId, [.. entry.UserData]);
        }
    }
}
