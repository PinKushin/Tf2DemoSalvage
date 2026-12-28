using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>The names string table updates add, judged by the recording's own <c>dem_stringtables</c> block where it has one after them (B1087).</summary>
/// <remarks>
/// The block holds each name in full, with no back-reference, so it is an answer the update reader had no part in. The control is the
/// count of names judged: none judged is no verdict. A recording whose block comes first has none, and then only the list tells: run this before
/// and after a change and compare. <c>REFERS PAST</c> counts the updates the fault can touch, a back-reference after an entry
/// whose name was not sent.
/// </remarks>
public sealed class TableNamesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "table-names";

    /// <inheritdoc/>
    public string Summary => "names that string table updates add, against the recording's own block: table-names <demo> [<demo> ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        foreach (string argument in arguments)
        {
            if (DemoCorpus.Find(argument, output) is { } path)
            {
                Report(output, path);
            }
        }
    }

    private static void Report(TextWriter output, string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        int protocol = DemoHeader.Parse(bytes).NetworkProtocol;
        NetDecodeState state = new() { NetworkProtocol = (ushort)protocol };
        SortedDictionary<(string Table, int Index), string> added = [];
        (int Updates, int RefersPast, int Judged, int Wrong) count = default;

        foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (command.Type == DemoCommandType.StringTables && message is CreateStringTableMessage block)
                {
                    foreach (StringTableEntry entry in block.Entries)
                    {
                        if (!added.TryGetValue((block.Name, entry.Index), out string? read))
                        {
                            continue;
                        }

                        count.Judged++;

                        if (!string.Equals(read, entry.Text, StringComparison.Ordinal))
                        {
                            count.Wrong++;
                            output.WriteLine($"  WRONG {block.Name}[{entry.Index.ToString(CultureInfo.InvariantCulture)}] read \"{read}\", is \"{entry.Text}\"");
                        }
                    }
                }
                else if (message is UpdateStringTableMessage update && state.StringTableName(update.TableId) is { } table)
                {
                    count.Updates++;
                    count.RefersPast += update.Entries.SkipWhile(static entry => entry.Text is not null).Any(static entry => entry.HistoryIndex >= 0) ? 1 : 0;

                    foreach (StringTableEntry entry in update.Entries.Where(static entry => entry.Text is not null))
                    {
                        added.TryAdd((table, entry.Index), entry.Text!);
                    }
                }
            }
        }

        foreach (((string table, int index), string name) in added)
        {
            output.WriteLine($"  NAME {Path.GetFileNameWithoutExtension(path)} {table}[{index.ToString(CultureInfo.InvariantCulture)}] {name}");
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: protocol {protocol}, {count.Updates} updates added {added.Count} names; REFERS PAST {count.RefersPast}; block judged {count.Judged}, wrong {count.Wrong}"));
    }
}
