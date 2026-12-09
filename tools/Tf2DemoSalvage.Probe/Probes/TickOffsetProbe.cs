using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The demo tick minus the server tick (<c>net_Tick</c>) of every command carrying an entity snapshot, and how often it
/// changes (B880 review 10, item 1).
/// </summary>
/// <remarks>
/// **Why**: the engine's playback clock is the server's — each packet's <c>net_Tick</c> sets the client tick
/// (<c>CClockDriftMgr::SetServerTick</c>, engine.dll <c>0x180165fa0</c>, B876 session 5d) — while this project's is the
/// demo's. Where the two differ by a constant, any placement agrees; where the difference moves, a stamp placed at one
/// packet's offset and read at another's is off by the change. **Control**: a SourceTV recording, whose offset the
/// SourceTV writer keeps constant (finding 106), must report one value. The ticks are the decoded ones the timeline reads
/// (<c>DemoCommand.Tick</c>, <see cref="NetTickMessage.Tick"/>), through the timeline's message route.
///
/// <code>
///   tick-offset &lt;demo...&gt;
/// </code>
/// </remarks>
public sealed class TickOffsetProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "tick-offset";

    /// <inheritdoc/>
    public string Summary => "demo tick minus net_Tick per snapshot, and its changes (B880 review 10): tick-offset <demo...>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        // `--range from to` lists every snapshot's demo tick, server tick and offset in that demo-tick range.
        int rangeAt = arguments.ToList().IndexOf("--range");
        (int From, int To)? range = rangeAt >= 0
            ? (int.Parse(arguments[rangeAt + 1], CultureInfo.InvariantCulture), int.Parse(arguments[rangeAt + 2], CultureInfo.InvariantCulture))
            : null;

        foreach (string name in rangeAt >= 0 ? arguments.Take(rangeAt) : arguments)
        {
            if (DemoCorpus.Find(name, output) is not { } path)
            {
                output.WriteLine($"No demo named '{name}'.");
                continue;
            }

            byte[] bytes = File.ReadAllBytes(path);
            NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol };
            Dictionary<int, int> offsets = [];
            Dictionary<int, int> steps = [];
            Dictionary<DemoCommandType, int> kinds = [];
            int? previous = null;
            int? serverTick = null;
            int snapshots = 0;

            // Production's clock, run at every `net_Tick` through the table's own placement of a signon (B880 reviews 11,
            // 12): the value the viewer uses, not a recomputation.
            EntityStateTable table = new(EntityBaselines.None);
            ClientClock clock = table.Clock;

            // The last signon's `net_Tick` and the first packet's (B880 review 12, item 4): the server ticks the client
            // clock runs between, one per host frame, while the watcher's client loads.
            int? signonServer = null;
            int? firstPacketServer = null;
            string? firstEntities = null;
            string? firstFull = null;

            foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
            {
                foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
                {
                    // The first entity snapshots as read (B880 review 12c, item 3): the engine reaches signon state 6 on
                    // the first FULL one, which `EntityStateTable.ReadAt` takes to be the first packet's.
                    if (message is PacketEntitiesMessage entities && (firstEntities is null || (firstFull is null && !entities.IsDelta)))
                    {
                        string seen = string.Create(CultureInfo.InvariantCulture,
                            $"{command.Type} demo {command.Tick} server {serverTick} {(entities.IsDelta ? $"delta from {entities.DeltaFromTick}" : "full")}, {entities.UpdatedEntries} entries, {entities.LengthBits} bits; ReadAt {table.ReadAt(command.Type, command.Tick)}");
                        firstEntities ??= seen;
                        firstFull ??= entities.IsDelta ? null : seen;
                    }

                    // Production's one clock route (B880 review 12c item 1), which also latches signon state 6 on the first
                    // full snapshot; without it every command read at 0 and the clock showed one change (B880 review 13c).
                    table.NoteClock(message, command.Type, command.Tick);

                    if (message is ServerInfoMessage info && DemoHost.AcceptsTickInterval(info.IntervalPerTick))
                    {
                        clock.IntervalPerTick = info.IntervalPerTick;
                    }
                    else if (message is NetTickMessage tick)
                    {
                        serverTick = tick.Tick;

                        if (command.Type == DemoCommandType.Signon)
                        {
                            signonServer = tick.Tick;
                        }
                        else
                        {
                            firstPacketServer ??= tick.Tick;
                        }
                    }
                    else if (message is SetPauseMessage pause)
                    {
                        // Noted above through production's route (B880 review 12b item 3): the client tick holds while paused.
                        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                            $"  svc_SetPause {pause.Paused} at demo {command.Tick} ({command.Type}), server {serverTick}, lag then {clock.LagAt(command.Tick)}"));
                    }
                    else if (message is PacketEntitiesMessage { LengthBits: > 0 } && serverTick is { } server)
                    {
                        int offset = command.Tick - server;

                        if (range is { } listed && command.Tick >= listed.From && command.Tick <= listed.To)
                        {
                            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  demo {command.Tick} server {server} offset {offset}"));
                        }

                        snapshots++;
                        offsets[offset] = offsets.GetValueOrDefault(offset) + 1;
                        kinds[command.Type] = kinds.GetValueOrDefault(command.Type) + 1;

                        if (previous is { } last && last != offset)
                        {
                            steps[offset - last] = steps.GetValueOrDefault(offset - last) + 1;
                        }

                        previous = offset;
                    }
                }
            }

            // The clock's slams: a back-step sets the client behind where it was (the lag rises, the target falls), B897.
            int slams = 0;
            int backSteps = 0;
            int previousLag = clock.LagAt(int.MinValue);
            double at = int.MinValue;

            while (clock.NextChangeAfter(at) is { } change)
            {
                int lag = clock.LagAt(change);

                slams++;
                backSteps += lag > previousLag ? 1 : 0;

                if (range is { } shown && change >= shown.From && change <= shown.To)
                {
                    output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  clock at demo {change}: lag {previousLag} -> {lag}"));
                }

                previousLag = lag;
                at = change;
            }

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  production clock: first offset {clock.FirstOffset}, {slams} lag changes, {backSteps} back-steps (lag rises)"));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  signon net_Tick {signonServer?.ToString(CultureInfo.InvariantCulture) ?? "none"}, first packet net_Tick {firstPacketServer}, gap {firstPacketServer - signonServer}"));

            output.WriteLine($"  first entities: {firstEntities ?? "none"}; first full: {firstFull ?? "none"}");

            string byCommand =string.Join(' ', kinds.Select(kind => $"{kind.Key}={kind.Value}"));

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{name}: {snapshots} snapshots, {offsets.Count} offsets, {steps.Values.Sum()} changes; by command {byCommand}"));
            output.WriteLine("  offset (demo - server): " + string.Join(' ',
                offsets.OrderByDescending(pair => pair.Value).Take(12).Select(pair => $"{pair.Key}x{pair.Value}")));
            output.WriteLine("  step: " + string.Join(' ',
                steps.OrderByDescending(pair => pair.Value).Take(12).Select(pair => $"{pair.Key:+0;-0}x{pair.Value}")));
        }
    }
}
