using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// What a decode-only pass over a whole demo costs, and whether it finds every item the timeline finds (D287's
/// look-ahead, finding 118 "Group D, the plan"). The pass runs the host's own decode steps (<c>DemoHost</c>:
/// <c>SendTableParser</c>, <c>EntityDecoder</c>, <c>EntityStateTable</c>, <c>BaselineBuilder.Route</c>,
/// <c>ApplySnapshot</c>) with no host frames, and collects each entity's <c>(class name, m_iItemDefinitionIndex)</c>.
/// </summary>
/// <remarks>
/// Control: the timeline's own item set (each prop track's class and item). The pass is believed only when it holds
/// every pair the timeline holds; a pass that missed packets would miss items.
/// </remarks>
public sealed class ItemPassProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "item-pass";

    /// <inheritdoc/>
    public string Summary => "cost of a decode-only pass collecting (class, item) pairs, against the timeline's: item-pass <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        byte[] file = File.ReadAllBytes(path);

        // Twice, so the second is not the first-call JIT.
        _ = Pass(file);
        Stopwatch watch = Stopwatch.StartNew();
        HashSet<(string Class, int Item)> passed = Pass(file);
        double passMs = watch.Elapsed.TotalMilliseconds;

        watch.Restart();
        DemoTimeline timeline = ProbeInstall.Timeline(file, output);
        double timelineMs = watch.Elapsed.TotalMilliseconds;
        HashSet<(string Class, int Item)> tracked =
        [
            .. timeline.Props
                .Where(track => track.ItemDefinitionIndex is not null)
                .Select(track => (track.ClassName, track.ItemDefinitionIndex!.Value)),
        ];

        int missed = tracked.Count(pair => !passed.Contains(pair));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: pass {passMs:F0} ms, {passed.Count} pairs; timeline build {timelineMs:F0} ms, {tracked.Count} pairs; timeline pairs the pass missed {missed}"));

        if (tracked.Count == 0 || missed > 0)
        {
            output.WriteLine("  control FAILED: the timeline holds no item, or the pass missed some");
            foreach ((string name, int item) in tracked.Where(pair => !passed.Contains(pair)).Take(10))
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    missed {name} {item}"));
            }

            Environment.ExitCode = 1;
        }
    }

    private static HashSet<(string Class, int Item)> Pass(byte[] file)
    {
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(file).NetworkProtocol };
        EntityDecoder? decoder = null;
        EntityStateTable? table = null;
        List<INetMessage> early = [];
        HashSet<(string Class, int Item)> pairs = [];

        foreach (DemoCommand command in DemoCommandReader.Read(file.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.DataTables)
            {
                DemoSchema schema = SendTableParser.Parse(command.Payload.Span, state.NetworkProtocol);
                decoder = new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
                table = new EntityStateTable(decoder);
                foreach (ServerClass serverClass in schema.ServerClasses)
                {
                    table.SetClassName(serverClass.Id, serverClass.ClassName);
                }

                foreach (INetMessage baseline in early)
                {
                    BaselineBuilder.Route(baseline, state, decoder);
                }

                early.Clear();
                continue;
            }

            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (decoder is null || table is null)
                {
                    if (message is CreateStringTableMessage or UpdateStringTableMessage)
                    {
                        early.Add(message);
                    }

                    continue;
                }

                if (BaselineBuilder.Route(message, state, decoder))
                {
                    continue;
                }

                table.NoteClock(message, command.Type, command.Tick);
                if (message is not PacketEntitiesMessage { LengthBits: > 0 } snapshot || table.Drops(snapshot))
                {
                    continue;
                }

                IReadOnlyList<DecodedEntity> wire = decoder.Decode(snapshot.Body.Span, snapshot, snapshot.LengthBits);
                foreach (DecodedEntity applied in table.ApplySnapshot(wire, snapshot.IsDelta))
                {
                    if (table.TryGet(applied.EntityIndex, out EntityState? entity) &&
                        entity.ItemDefinitionIndex() is { } item &&
                        entity.ClassName is { } name)
                    {
                        pairs.Add((name, item));
                    }
                }
            }
        }

        return pairs;
    }
}
