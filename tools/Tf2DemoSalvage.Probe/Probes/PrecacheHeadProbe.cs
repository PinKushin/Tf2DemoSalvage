using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The model precache's first entries as a demo creates the table, and which index holds the empty name (B873 review 3,
/// item 6): `modelinfo->GetModelIndex( "" )` is `FindStringIndex` in this table (`engine.dll`, read 2026-11-27).
/// </summary>
/// <remarks>
/// Walks with <c>NetMessageReader</c>, the production reader. The control is entry 1, which must be the level itself
/// (<c>maps/&lt;map&gt;.bsp</c>, the world's model): a reader that lost the table's order would not name it there.
/// </remarks>
public sealed class PrecacheHeadProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "precache-head";

    /// <inheritdoc/>
    public string Summary => "the model precache's first entries and the index of \"\": precache-head <demo> [<demo> ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            output.WriteLine("precache-head <demo> [<demo> ...]");
            return;
        }

        foreach (string argument in arguments)
        {
            if (DemoCorpus.Find(argument, output) is not { } path)
            {
                continue;
            }

            Report(output, path);
        }
    }

    private static void Report(TextWriter output, string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol };
        bool created = false;
        int? tableId = null;
        int tables = 0;

        // **How the precache spells a name the client looks up with backslashes** (B873 review 4, item 4): every entry,
        // created or updated, naming the Gunslinger's arms. The control is the count of entries seen at all.
        SortedSet<string> gunslinger = new(StringComparer.Ordinal);
        int seen = 0;

        foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type is not (DemoCommandType.Signon or DemoCommandType.Packet))
            {
                continue;
            }

            foreach (INetMessage message in NetMessageReader.Read(command.Payload.Span, state).Messages)
            {
                IReadOnlyList<StringTableEntry>? entries = null;

                if (message is CreateStringTableMessage create)
                {
                    if (create.Name == ModelPrecache.TableName)
                    {
                        tableId = tables;
                        entries = create.Entries;

                        if (!created)
                        {
                            created = true;
                            string head = string.Join(", ", create.Entries.Take(3).Select(entry => $"[{entry.Index}] \"{entry.Text}\""));
                            int? empty = create.Entries.FirstOrDefault(entry => entry.Text is { Length: 0 })?.Index;

                            output.WriteLine(
                                $"{Path.GetFileName(path)}: {create.Entries.Count} entries; {head}; \"\" at {(empty is { } at ? at.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none")}");
                        }
                    }

                    tables++;
                }
                else if (message is UpdateStringTableMessage update && update.TableId == tableId)
                {
                    entries = update.Entries;
                }

                foreach (StringTableEntry entry in entries ?? [])
                {
                    seen++;

                    if (entry.Text is { } text && text.Contains("c_engineer_gunslinger", StringComparison.OrdinalIgnoreCase))
                    {
                        gunslinger.Add(text);
                    }
                }
            }
        }

        if (!created)
        {
            output.WriteLine($"{Path.GetFileName(path)}: no {ModelPrecache.TableName} table created");
            return;
        }

        output.WriteLine(
            $"  {seen} entries read; the Gunslinger's arms spelt: {(gunslinger.Count == 0 ? "(absent)" : string.Join(" | ", gunslinger))}");
    }
}
