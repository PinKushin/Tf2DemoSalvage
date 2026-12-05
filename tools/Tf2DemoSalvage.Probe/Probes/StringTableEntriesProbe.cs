using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The entries of one string table, as a demo's <c>dem_stringtables</c> block holds them (B909).
/// </summary>
/// <remarks>
/// Reads with <c>DemoStringTables.Read</c>, the production reader, from the first <c>dem_stringtables</c> block only: the
/// tables as recording began, server-side entries only, no later <c>svc_UpdateStringTable</c>. An absence needs a control:
/// pass a name that must be present among the filters, and believe a miss only when that one is listed.
/// </remarks>
public sealed class StringTableEntriesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "stringtable-entries";

    /// <inheritdoc/>
    public string Summary =>
        "a table's entries from the dem_stringtables block, filtered by substrings: stringtable-entries <demo> <table> [substring,...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("stringtable-entries <demo> <table> [substring,...]");
            return;
        }

        string[] filters = arguments.Count > 2 ? arguments[2].Split(',', StringSplitOptions.RemoveEmptyEntries) : [];
        byte[] bytes = File.ReadAllBytes(path);

        foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type != DemoCommandType.StringTables)
            {
                continue;
            }

            IReadOnlyList<DemoStringTable> tables = DemoStringTables.Read(command.Payload.Span);
            DemoStringTable? table = tables.FirstOrDefault(t => string.Equals(t.Name, arguments[1], StringComparison.Ordinal));

            if (table is null)
            {
                output.WriteLine(
                    $"{Path.GetFileName(path)}: no table '{arguments[1]}' in the first block, at tick {command.Tick}; it holds "
                    + string.Join(", ", tables.Select(t => t.Name)));
                return;
            }

            output.WriteLine(
                $"{Path.GetFileName(path)}: '{table.Name}' in the first block, at tick {command.Tick}, {table.Entries.Count} server-side entries");

            foreach (StringTableEntry entry in table.Entries)
            {
                // A precache name can be spelled with either separator, so both sides are compared with '/'.
                string text = (entry.Text ?? string.Empty).Replace('\\', '/');

                if (filters.Length == 0
                    || filters.Any(f => text.Contains(f.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase)))
                {
                    output.WriteLine($"  [{entry.Index}] {entry.Text}");
                }
            }

            return;
        }

        output.WriteLine($"{Path.GetFileName(path)}: no dem_stringtables block");
    }
}
