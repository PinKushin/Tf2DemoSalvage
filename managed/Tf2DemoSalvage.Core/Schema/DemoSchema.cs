using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Schema;

/// <summary>
/// The entity schema a demo carries in its <c>dem_datatables</c> command.
/// </summary>
/// <param name="Tables">Every SendTable, in wire order.</param>
/// <param name="ServerClasses">Class ids paired with the table that describes them.</param>
/// <remarks>
/// This is the project premise made concrete: the file describes its own entity layout, so a
/// parser never has to agree with any particular TF2 build. It is also why the live client
/// rejects old demos and a standalone parser does not — the client validates these tables
/// against its own compiled-in definitions and gives up on a mismatch.
///
/// Deliberately *not* flattened. Entity deltas index into a flattened property list, built by
/// merging nested tables, applying exclusions, then sorting <c>SPROP_CHANGES_OFTEN</c>
/// properties forward. That is a separate step, and the place silent wrongness will live — see
/// <c>RISKS.md</c> B4.
/// </remarks>
public sealed record DemoSchema(
    IReadOnlyList<SendTable> Tables,
    IReadOnlyList<ServerClass> ServerClasses)
{
    /// <summary>Finds a table by name, or <c>null</c> if the schema has no such table.</summary>
    /// <param name="name">Table name, e.g. <c>DT_TFPlayer</c>.</param>
    /// <returns>The table, or <c>null</c>.</returns>
    /// <remarks>
    /// By a name index built once per table list, the first of a name in wire order as the scan it replaced answered
    /// (B933 part 2: `SchemaClasses.Inherits` asks this once per table it visits, for every class, at every
    /// <c>dem_datatables</c> a rewind replays). Keyed on the list rather than held in a field, so a record's equality
    /// and a <c>with</c> that replaces the tables are both untouched.
    /// </remarks>
    public SendTable? FindTable(string name) =>
        ByName.GetValue(Tables, Index).GetValueOrDefault(name);

    private static readonly ConditionalWeakTable<IReadOnlyList<SendTable>, Dictionary<string, SendTable>> ByName = new();

    private static Dictionary<string, SendTable> Index(IReadOnlyList<SendTable> tables)
    {
        Dictionary<string, SendTable> index = new(tables.Count, StringComparer.Ordinal);

        foreach (SendTable table in tables)
        {
            index.TryAdd(table.Name, table);
        }

        return index;
    }
}
