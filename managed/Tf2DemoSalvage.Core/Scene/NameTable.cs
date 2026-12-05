using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>A string table read as names by index — what every precache table is to the client.</summary>
/// <remarks>
/// **One copy of the rule every precache shares**, which three tables had each written for themselves (models, dynamic
/// models, scenes) before decals made a fourth:
///
/// - **By the entry's own index, not its position in the message.** An update carries only the entries that changed,
///   each stating where it belongs, so numbering them from zero would rewrite the front of the table.
/// - **An entry with no text is skipped.** It is a payload-only update to one already named, and the name does not
///   change; an empty name at index zero is that table's placeholder for "none".
/// </remarks>
public sealed class NameTable
{
    private readonly Dictionary<int, string> _names = [];

    /// <summary>How many entries have a name.</summary>
    public int Count => _names.Count;

    /// <summary>Records a create or update message's entries; later ones replace earlier ones.</summary>
    /// <param name="entries">Entries from the message, or null for none.</param>
    public void Apply(IReadOnlyList<StringTableEntry>? entries)
    {
        if (entries is null)
        {
            return;
        }

        foreach (StringTableEntry entry in entries)
        {
            if (entry.Index < 0 || string.IsNullOrEmpty(entry.Text))
            {
                continue;
            }

            _names[entry.Index] = entry.Text;
            _held = null;
        }
    }

    /// <summary>Starts the table again from a create's entries: what it held before is gone.</summary>
    /// <param name="entries">The create's entries.</param>
    /// <remarks>
    /// A created table is empty before its entries, and the <c>dem_stringtables</c> block is read as a create
    /// because the engine's reader empties each table first (<c>DeleteAllStrings</c>, engine.dll
    /// <c>0x1801e6880</c>, called at the top of <c>ReadStringTable</c>, <c>0x1801e82f0</c>) — B452.
    /// </remarks>
    public void Replace(IReadOnlyList<StringTableEntry>? entries)
    {
        _names.Clear();
        _held = null;
        Apply(entries);
    }

    /// <summary>The name at an index, or null when the table has none there.</summary>
    /// <param name="index">The index the demo sent.</param>
    /// <returns>The name.</returns>
    public string? Name(int index) => _names.TryGetValue(index, out string? name) ? name : null;

    /// <summary>Every name the table holds, in no particular order.</summary>
    /// <remarks>A live view: enumerate it only once the timeline is built, never while messages still apply.</remarks>
    public IEnumerable<string> Names => _names.Values;

    /// <summary>Whether any index holds this name, compared without case.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when the table holds it.</returns>
    /// <remarks>
    /// A set built on the first ask after a change (B873 review 2): the Caber asks every update, and a walk over a
    /// thousand-entry precache per update was the cost.
    /// </remarks>
    public bool Contains(string name) =>
        (_held ??= new HashSet<string>(_names.Values, StringComparer.OrdinalIgnoreCase)).Contains(name);

    /// <summary>Every name held, without case; null until asked after a change.</summary>
    private HashSet<string>? _held;
}
