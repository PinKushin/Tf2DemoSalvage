using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Net;

/// <summary>The last 32 names of a string table message, which a later name may begin with; one for the reader and the writer.</summary>
/// <param name="names">The table's names by index before the message; those it adds are appended.</param>
/// <remarks>
/// **Every entry's name goes in, sent or not** (B1087). `CNetworkStringTable::ParseUpdate` (`engine.dll`, build of 23 December 2026, disassembled):
/// an entry below `GetNumStrings()` keeps its name, and the reader takes it from the table (`0x1801e98c3` to `0x1801e98e6`); a new one is
/// added under the text sent, or "" for none (`0x1801e98eb` to `0x1801e9926`). Both then reach the append (`0x1801e9929` to
/// `0x1801e9962`). The writer, `0x1801eb653`, appends the table's name for each entry it sends too. The engine cuts a name to 31 characters
/// there; a copy is at most 31 long, so that shows nowhere.
/// </remarks>
internal sealed class StringTableHistory(List<string> names)
{
    /// <summary>Names remembered.</summary>
    private const int Size = 32;

    private readonly List<string> _recent = new(Size);

    /// <summary>What a back-reference copies: as much of the name as there is, and nothing from a slot not filled.</summary>
    /// <param name="slot">The name's place, the oldest first.</param>
    /// <param name="length">How many characters it asks for.</param>
    /// <returns>The copied front.</returns>
    public string Front(int slot, int length)
    {
        string source = slot < _recent.Count ? _recent[slot] : string.Empty;

        // Stryker disable once Equality: at length == source.Length both branches yield the same string.
        return length <= source.Length ? source[..length] : source;
    }

    /// <summary>Notes an entry, as read or written.</summary>
    /// <param name="index">Its index.</param>
    /// <param name="text">The text the message carries for it, or null for none.</param>
    public void Add(int index, string? text)
    {
        if (index >= names.Count)
        {
            names.Add(text ?? string.Empty);
            index = names.Count - 1;
        }

        if (_recent.Count == Size)
        {
            _recent.RemoveAt(0);
        }

        _recent.Add(names[index]);
    }
}
