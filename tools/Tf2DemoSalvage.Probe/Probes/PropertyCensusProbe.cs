using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// For named properties of named classes: how many instances ever hold a non-zero value, how many times the value
/// CHANGES, and its commonest values — over a whole demo, by the timeline's own route.
/// </summary>
/// <remarks>
/// **What <c>entity-census</c> cannot say**: it tallies a property at an entity's ENTRY, so a field that is zero at
/// entry and changes later (a condition, a meter) reads as unused. This follows the live entity after every snapshot.
///
/// <code>
///   property-census cp_process_f12 CTFPlayer _condition_bits,m_nNumHealers,m_iCritMult
/// </code>
/// </remarks>
public sealed class PropertyCensusProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "property-census";

    /// <inheritdoc/>
    public string Summary =>
        "per property of a class: instances ever non-zero, value changes, commonest values over a whole demo: " +
        "property-census <demo> <class substring> <property suffixes, comma separated>";

    /// <summary>The first condition a bitfield holds, or null when the key is not one.</summary>
    private static int? CondBase(string key) => key switch
    {
        _ when key.EndsWith("m_nPlayerCondEx4", StringComparison.Ordinal) => 128,
        _ when key.EndsWith("m_nPlayerCondEx3", StringComparison.Ordinal) => 96,
        _ when key.EndsWith("m_nPlayerCondEx2", StringComparison.Ordinal) => 64,
        _ when key.EndsWith("m_nPlayerCondEx", StringComparison.Ordinal) => 32,
        _ when key.EndsWith("m_nPlayerCond", StringComparison.Ordinal) => 0,
        _ when key.EndsWith("_condition_bits", StringComparison.Ordinal) => 0,
        _ => null,
    };

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3)
        {
            output.WriteLine("property-census <demo> <class substring> <property suffixes>");
            return;
        }

        if (DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine($"No demo named '{arguments[0]}'.");
            return;
        }

        string classFilter = arguments[1];
        string[] suffixes = arguments[2].Split(',', StringSplitOptions.RemoveEmptyEntries);

        byte[] bytes = File.ReadAllBytes(path);
        ushort protocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol;
        List<DemoCommand> commands = [.. DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes))];
        DemoCommand tables = commands.FirstOrDefault(command => command.Type == DemoCommandType.DataTables);

        if (tables.Type != DemoCommandType.DataTables)
        {
            output.WriteLine("The demo carries no dem_datatables.");
            return;
        }

        DemoSchema schema = SendTableParser.Parse(tables.Payload.Span, protocol);
        EntityDecoder decoder = new(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
        EntityStateTable entities = new(decoder);

        foreach (ServerClass serverClass in schema.ServerClasses)
        {
            entities.SetClassName(serverClass.Id, serverClass.ClassName);
        }

        NetDecodeState state = new() { NetworkProtocol = protocol };
        Dictionary<(int Index, int Serial, string Key), string> last = [];
        Dictionary<string, int> changes = new(StringComparer.Ordinal);
        Dictionary<string, HashSet<(int, int)>> everNonZero = new(StringComparer.Ordinal);
        Dictionary<string, Dictionary<string, int>> values = new(StringComparer.Ordinal);
        HashSet<(int, int)> instances = [];
        Dictionary<int, int> episodes = [];
        Dictionary<int, HashSet<(int, int)>> condPlayers = [];

        foreach (DemoCommand command in commands)
        {
            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (BaselineBuilder.Route(message, state, decoder))
                {
                    continue;
                }

                switch (message)
                {
                    case NetTickMessage or SetPauseMessage:
                        entities.NoteClock(message, command.Type, command.Tick);
                        break;

                    case PacketEntitiesMessage snapshot when snapshot.LengthBits > 0:
                        foreach (int entityIndex in EntityWalk.ApplySnapshot(snapshot, decoder, entities)
                            .Select(applied => applied.EntityIndex))
                        {
                            if (!entities.TryGet(entityIndex, out EntityState? live) ||
                                live.ClassName is null ||
                                !live.ClassName.Contains(classFilter, StringComparison.OrdinalIgnoreCase))
                            {
                                continue;
                            }

                            instances.Add((entityIndex, live.SerialNumber));

                            foreach ((string key, PropertyValue value) in live.Properties)
                            {
                                if (!suffixes.Any(suffix => key.EndsWith(suffix, StringComparison.Ordinal)))
                                {
                                    continue;
                                }

                                string text = value.ToString() ?? string.Empty;
                                (int, int, string) slot = (entityIndex, live.SerialNumber, key);
                                bool known = last.TryGetValue(slot, out string? before);

                                if (known && before == text)
                                {
                                    continue;
                                }

                                last[slot] = text;

                                // **A condition field is a bitfield**: count each bit's rising edges and the players who
                                // ever had it, by the condition number `CONDITION_VARS` gives it (tf_player_shared.cpp:1041).
                                if (CondBase(key) is { } condBase && long.TryParse(text, CultureInfo.InvariantCulture, out long now))
                                {
                                    long was = known && long.TryParse(before, CultureInfo.InvariantCulture, out long parsed) ? parsed : 0;

                                    for (int bit = 0; bit < 32; bit++)
                                    {
                                        if (((now & ~was) >> bit & 1) == 0)
                                        {
                                            continue;
                                        }

                                        int cond = condBase + bit;
                                        episodes[cond] = episodes.GetValueOrDefault(cond) + 1;

                                        if (!condPlayers.TryGetValue(cond, out HashSet<(int, int)>? who))
                                        {
                                            condPlayers[cond] = who = [];
                                        }

                                        who.Add((entityIndex, live.SerialNumber));
                                    }
                                }

                                if (known)
                                {
                                    changes[key] = changes.GetValueOrDefault(key) + 1;
                                }

                                if (!values.TryGetValue(key, out Dictionary<string, int>? histogram))
                                {
                                    values[key] = histogram = new Dictionary<string, int>(StringComparer.Ordinal);
                                }

                                histogram[text] = histogram.GetValueOrDefault(text) + 1;

                                if (text is not ("0" or "False" or "0.0" or "(0, 0, 0)"))
                                {
                                    if (!everNonZero.TryGetValue(key, out HashSet<(int, int)>? set))
                                    {
                                        everNonZero[key] = set = [];
                                    }

                                    set.Add((entityIndex, live.SerialNumber));
                                }
                            }
                        }

                        break;

                    default:
                        break;
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)} {classFilter}: {instances.Count} instances"));

        foreach (int cond in episodes.Keys.Order())
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  COND {cond,3}: {episodes[cond],5} rising edges, {condPlayers[cond].Count} players"));
        }

        foreach (string key in values.Keys.Order(StringComparer.Ordinal))
        {
            string top = string.Join(" ", values[key].OrderByDescending(pair => pair.Value).Take(6)
                .Select(pair => $"{pair.Key}x{pair.Value}"));

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {key}: changes {changes.GetValueOrDefault(key)}, instances ever non-zero " +
                $"{(everNonZero.TryGetValue(key, out HashSet<(int, int)>? set) ? set.Count : 0)}, values {values[key].Count}, top {top}"));
        }
    }
}
