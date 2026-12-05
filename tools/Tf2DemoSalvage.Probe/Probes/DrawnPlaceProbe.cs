using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Why a prop is drawn where it is at a tick: the client clock, the delay, the target, the pruned floor and the pair
/// bracketed, with each entry's write and latch offsets (B880 review 12c, item 4 — fix-11's item 6).
/// </summary>
/// <remarks>
/// **Production's values, carried** (B243): the drawn place is <c>DemoTimeline.PropsAt</c>'s; lag, delay, target, floor and
/// pair are <c>ScenePropTrack.OriginSampleAt</c>, the calls <c>Sample</c> makes with the same inputs; the entries' change
/// times and arrivals are the history's own. The control is on every line: <c>same</c> says whether
/// <c>ScenePropTrack.At(double)</c>, whose schedule <c>OriginSampleAt</c> uses, draws what <c>PropsAt</c> drew — where it
/// does not, the line's sample is not the one drawn and must not be read.
///
/// Per place: <c>lag</c> at the frame; <c>step</c>, the last clock change at or before it and whether the entity latched
/// at that tick; <c>born</c>, the track's first tick and how many packets the demo wrote at it (a burst is more than
/// one); the target and the oldest entry pruning left; the generation the pair's walk stopped at (entries below it a
/// `Reset` cleared, as a creation's `ResetLatched` does); and each bracketing entry as change time, arrival, write offset
/// (arrival − the packet's server tick; <c>first..last</c> when several packets were written at that demo tick, since the
/// history keeps the demo tick alone) and latch offset (change time − arrival).
///
/// <code>
///   drawn-place &lt;demo&gt; &lt;tick&gt; &lt;entity&gt; [&lt;tick&gt; &lt;entity&gt;...]
///   drawn-place &lt;demo&gt; --file &lt;list of "tick entity" lines&gt;
/// </code>
/// </remarks>
public sealed class DrawnPlaceProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "drawn-place";

    /// <inheritdoc/>
    public string Summary => "why a prop is drawn where it is (clock, target, floor, pair, offsets), B880 review 12c: drawn-place <demo> <tick> <entity>... | --file <list>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("drawn-place <demo> <tick> <entity>... | --file <list>");
            return;
        }

        IEnumerable<string> pairs = arguments[1] == "--file"
            ? File.ReadLines(arguments[2]).SelectMany(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
            : arguments.Skip(1);
        int[] numbers = [.. pairs.Select(word => int.Parse(word, CultureInfo.InvariantCulture))];

        byte[] bytes = File.ReadAllBytes(path);
        DemoTimeline timeline = DemoTimeline.Build(bytes);
        (Dictionary<int, (int First, int Last)> serverAt, Dictionary<int, int> packetsAt) = PacketsByTick(bytes);
        List<SceneProp> drawn = [];

        for (int index = 0; index + 1 < numbers.Length; index += 2)
        {
            int tick = numbers[index];
            int entity = numbers[index + 1];

            drawn.Clear();
            timeline.PropsAt(tick, drawn);

            if (drawn.FirstOrDefault(prop => prop.EntityIndex == entity) is not { } prop
                || timeline.Props.LastOrDefault(track => track.EntityIndex == entity && track.FirstTick <= tick) is not { } track)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"P {tick} {entity} not drawn"));
                continue;
            }

            (int lag, int delay, double target, int? floor, Bracketing? pair) = track.OriginSampleAt(tick);
            // Bit for bit: the same sample or not, never "close".
            bool same = track.At(tick) is { } own
                && (BitConverter.SingleToInt32Bits(own.X), BitConverter.SingleToInt32Bits(own.Y), BitConverter.SingleToInt32Bits(own.Z))
                == (BitConverter.SingleToInt32Bits(prop.Pose.X), BitConverter.SingleToInt32Bits(prop.Pose.Y), BitConverter.SingleToInt32Bits(prop.Pose.Z));
            int step = LastChangeAtOrBefore(track.Clock, tick);
            bool latchedAtStep = Enumerable.Range(0, track.Simulation.Count).Any(entry => track.Simulation.ArrivalAt(entry).Received == step);

            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"P {tick} {entity} at ({prop.Pose.X:R} {prop.Pose.Y:R} {prop.Pose.Z:R}) same {same} lag {lag} delay {delay} step {step} latched {latchedAtStep} born {track.FirstTick} burst {packetsAt.GetValueOrDefault(track.FirstTick)} target {target:R} floor {floor?.ToString(CultureInfo.InvariantCulture) ?? "-"} entries {track.Simulation.Count}{Entries(track.Simulation, pair, serverAt)}"));
        }
    }

    /// <summary>The bracketing entries: change time, arrival, write and latch offsets, and the origin they hold.</summary>
    private static string Entries(InterpolatedHistory history, Bracketing? pair, Dictionary<int, (int First, int Last)> serverAt)
    {
        if (pair is not { } found)
        {
            return " pair none";
        }

        // The generation the walk stopped at: entries below it were cleared by a `Reset` (B880 review 12d, item 1).
        int generation = history.GenerationStartAt(found.Newer);
        string reset = string.Create(CultureInfo.InvariantCulture,
            $" generation [{generation}] arrived {history.ArrivalAt(generation).Received}");

        return reset + string.Concat(new[] { ("oldest", found.Oldest), ("older", found.Older), ("newer", found.Newer) }.Select(entry =>
        {
            double changed = history.ChangeTimeAt(entry.Item2);
            int arrived = history.ArrivalAt(entry.Item2).Received;
            ReadOnlySpan<float> values = history.ValuesAt(entry.Item2);
            // **Every packet's offset at that demo tick, not the last one's** (B880 review 12d, item 2): a burst writes several
            // packets at one demo tick, each with its own net_Tick, and the history keeps the demo tick alone — so which packet
            // carried the entry is not known here, and one number would be a guess (it made 136 places look unexplained).
            string write = serverAt.TryGetValue(arrived, out (int First, int Last) server) ? WriteOffsets(arrived, server) : "-";

            return string.Create(CultureInfo.InvariantCulture,
                $" {entry.Item1} [{entry.Item2}] t {changed} arrived {arrived} write {write} latch {changed - arrived} x {values[0]:R} y {values[1]:R} z {values[2]:R}");
        }));
    }

    /// <summary>The write offset of the packets at a demo tick: one number, or <c>first..last</c> for a burst.</summary>
    private static string WriteOffsets(int arrived, (int First, int Last) server) =>
        server.First == server.Last
            ? (arrived - server.Last).ToString(CultureInfo.InvariantCulture)
            : string.Create(CultureInfo.InvariantCulture, $"{arrived - server.First}..{arrived - server.Last}");

    /// <summary>The last tick at or before a frame at which the clock's lag changed; <see cref="int.MinValue"/> for none.</summary>
    private static int LastChangeAtOrBefore(ClientClock clock, int tick)
    {
        int last = int.MinValue;
        double at = int.MinValue;

        while (clock.NextChangeAfter(at) is { } change && change <= tick)
        {
            last = change;
            at = change;
        }

        return last;
    }

    /// <summary>Each demo tick's first and last packet <c>net_Tick</c>, and how many packets the demo wrote at it.</summary>
    private static (Dictionary<int, (int First, int Last)> ServerAt, Dictionary<int, int> PacketsAt) PacketsByTick(byte[] bytes)
    {
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol };
        Dictionary<int, (int First, int Last)> serverAt = [];
        Dictionary<int, int> packetsAt = [];

        foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type == DemoCommandType.Packet)
            {
                packetsAt[command.Tick] = packetsAt.GetValueOrDefault(command.Tick) + 1;
            }

            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (message is NetTickMessage netTick && command.Type == DemoCommandType.Packet)
                {
                    serverAt[command.Tick] = serverAt.TryGetValue(command.Tick, out (int First, int Last) seen)
                        ? (seen.First, netTick.Tick)
                        : (netTick.Tick, netTick.Tick);
                }
            }
        }

        return (serverAt, packetsAt);
    }
}
