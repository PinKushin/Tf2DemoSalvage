using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How a demo's precache tables fill (D283 group D, D286): per table, the entries that arrive at signon and the ones that
/// arrive mid-match in a game packet, and how many carry <c>RES_PRELOAD</c> (user data flag 2), which the engine's
/// <c>SetModel</c> (<c>0x1800a3d10</c>) and <c>SetSound</c> (<c>0x1800a4290</c>) load at once.
/// </summary>
/// <remarks>
/// Walks with <c>NetMessageReader</c>, the production reader, over signon and packet commands. An arrival is what the
/// engine's <c>DataChanged</c> fires on: a new index, or an existing one whose user data changed. The control is
/// <c>modelprecache</c> entry 1, which must be the level itself (<c>maps/…bsp</c>), and a brush entry (<c>*N</c>): a
/// reader that dropped the table would name neither.
/// </remarks>
public sealed class PrecacheArrivalsProbe : IProbe
{
    private static readonly string[] Tables =
    [
        "modelprecache", "soundprecache", "genericprecache", "decalprecache", "DynamicModels", "ParticleEffectNames", "Materials",

        // The control for a mid-match absence: players join and leave during a match, so `userinfo` must change in a
        // game packet. A probe that reports no late `userinfo` either cannot see updates or read a solo recording.
        "userinfo",
    ];

    /// <inheritdoc/>
    public string Name => "precache-arrivals";

    /// <inheritdoc/>
    public string Summary =>
        "per precache table, entries arriving at signon vs mid-match and how many carry RES_PRELOAD: precache-arrivals <demo> [<demo> ...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0)
        {
            output.WriteLine("precache-arrivals <demo> [<demo> ...]");
            return;
        }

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
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol };
        List<string> created = [];
        Dictionary<string, Table> tables = [];

        foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type is not (DemoCommandType.Signon or DemoCommandType.Packet))
            {
                continue;
            }

            bool late = command.Type == DemoCommandType.Packet;

            foreach (INetMessage message in NetMessageReader.Read(command.Payload.Span, state).Messages)
            {
                string? name = null;
                IReadOnlyList<StringTableEntry>? entries = null;

                if (message is CreateStringTableMessage create)
                {
                    created.Add(create.Name);
                    (name, entries) = (create.Name, create.Entries);
                }
                else if (message is UpdateStringTableMessage update && update.TableId >= 0 && update.TableId < created.Count)
                {
                    (name, entries) = (created[update.TableId], update.Entries);
                }

                if (name is null || !Tables.Contains(name, StringComparer.Ordinal))
                {
                    continue;
                }

                if (!tables.TryGetValue(name, out Table? table))
                {
                    table = new Table();
                    tables[name] = table;
                }

                foreach (StringTableEntry entry in entries!)
                {
                    table.Read(entry, late, command.Tick);
                }
            }
        }

        output.WriteLine(Path.GetFileName(path));

        if (tables.GetValueOrDefault("modelprecache") is { } models)
        {
            string world = models.TextOf(1) ?? "(absent)";
            bool brush = models.Any(text => text.StartsWith('*'));
            output.WriteLine($"  control: modelprecache[1] = {world}; a brush entry (*N) {(brush ? "present" : "ABSENT")}");
        }
        else
        {
            output.WriteLine("  control FAILED: no modelprecache read");
        }

        foreach (string name in Tables)
        {
            if (tables.GetValueOrDefault(name) is not { } table)
            {
                output.WriteLine($"  {name}: not created");
                continue;
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {name}: signon {table.Signon} ({table.SignonPreload} preload), mid-match {table.Late} ({table.LatePreload} preload, {table.LateNew} new index){table.LateTicks()}"));

            foreach (string sample in table.LateSamples)
            {
                output.WriteLine($"    late: {sample}");
            }
        }
    }

    private sealed class Table
    {
        private const int Samples = 8;
        private readonly Dictionary<int, (string? Text, byte[] Data)> _entries = [];
        private int? _firstLate;
        private int? _lastLate;

        public int Signon { get; private set; }

        public int SignonPreload { get; private set; }

        public int Late { get; private set; }

        public int LatePreload { get; private set; }

        public int LateNew { get; private set; }

        public List<string> LateSamples { get; } = [];

        public string? TextOf(int index) => _entries.TryGetValue(index, out (string? Text, byte[] Data) held) ? held.Text : null;

        public bool Any(Func<string, bool> predicate) => _entries.Values.Any(held => held.Text is { } text && predicate(text));

        public string LateTicks() =>
            _firstLate is { } first ? string.Create(CultureInfo.InvariantCulture, $", ticks {first}..{_lastLate}") : string.Empty;

        public void Read(StringTableEntry entry, bool late, int tick)
        {
            byte[] data = [.. entry.UserData];
            bool known = _entries.TryGetValue(entry.Index, out (string? Text, byte[] Data) held);
            string? text = entry.Text ?? held.Text;

            // `AddString` (0x1801e61a0) fires for a new string, or an existing one whose user data changed.
            if (known && held.Text == text && held.Data.AsSpan().SequenceEqual(data))
            {
                return;
            }

            _entries[entry.Index] = (text, data);

            // `CL_GetPrecacheUserData` (0x18008c530): flag 2 is RES_PRELOAD.
            bool preload = data.Length > 0 && (data[0] & 2) != 0;

            if (!late)
            {
                Signon++;
                SignonPreload += preload ? 1 : 0;

                // The few without the flag are the ones the engine loads on first ask (`GetModel`, `GetSound`).
                if (!preload && LateSamples.Count < Samples)
                {
                    LateSamples.Add(string.Create(CultureInfo.InvariantCulture, $"signon, no preload: [{entry.Index}] \"{text}\""));
                }

                return;
            }

            Late++;
            LatePreload += preload ? 1 : 0;
            LateNew += known ? 0 : 1;
            _firstLate ??= tick;
            _lastLate = tick;

            if (LateSamples.Count < Samples)
            {
                LateSamples.Add(string.Create(
                    CultureInfo.InvariantCulture, $"tick {tick} [{entry.Index}] {text}{(preload ? " preload" : string.Empty)}{(known ? " (data changed)" : string.Empty)}"));
            }
        }
    }
}
