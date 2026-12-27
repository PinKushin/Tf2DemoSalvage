using System;
using System.Collections.Generic;
using System.Text;

namespace Tf2DemoSalvage.Core.Net;

/// <summary>A string table's names by index, added as `CNetworkStringTable::AddString` adds them (B1087).</summary>
/// <remarks>
/// `engine.dll`, the build in the Ghidra project (before the update of 12 December 2026), disassembled, `0x1801e7ae0`: a name the table has
/// already adds nothing (`Find`, `0x1801e8740`, whose hash folds the case), and neither does any name once the table is full
/// (`GetMaxStrings`, "Table %s is full, can't add %s"). *Not read*: the lookup of the tables of file names (`0x1801e87f0`), which goes through the file
/// system and may fold slashes too.
/// </remarks>
internal sealed class StringTableNames
{
    private readonly int _capacity;

    private readonly List<string> _names;

    private readonly HashSet<string> _known;

    /// <summary>An empty table.</summary>
    /// <param name="capacity">How many names it takes.</param>
    public StringTableNames(int capacity)
    {
        _capacity = capacity;
        _names = [];
        _known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A copy, for a writer whose message may yet be refused.</summary>
    /// <param name="other">The table to copy.</param>
    public StringTableNames(StringTableNames other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _capacity = other._capacity;
        _names = [.. other._names];
        _known = new HashSet<string>(other._known, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>A table as a whole message or block gives it.</summary>
    /// <param name="capacity">How many names it takes.</param>
    /// <param name="entries">Its entries, in order.</param>
    /// <returns>The names.</returns>
    public static StringTableNames Of(int capacity, IEnumerable<StringTableEntry> entries)
    {
        StringTableNames names = new(capacity);

        foreach (StringTableEntry entry in entries)
        {
            names.Take(entry.Index, entry.Text);
        }

        return names;
    }

    /// <summary>The name an entry of a message goes by: the table's own for one it has, else the text sent, which is added.</summary>
    /// <param name="index">The entry's index.</param>
    /// <param name="text">The text sent, or null for none.</param>
    /// <returns>The name.</returns>
    public string Take(int index, string? text)
    {
        // Below zero only in a text edited by hand.
        if (index >= 0 && index < _names.Count)
        {
            return _names[index];
        }

        string name = text ?? string.Empty;

        // A name with a letter outside ASCII is never taken for a repeat: how the engine folds one was not read, and bytes that are no UTF-8 all read alike here.
        if (_names.Count < _capacity && (!Ascii.IsValid(name) || _known.Add(name)))
        {
            _names.Add(name);
        }

        return name;
    }
}
