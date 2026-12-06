using System;
using System.Collections.Generic;
using System.IO;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// Packet commands after the first entity snapshot that carry no <c>svc_PacketEntities</c> (B891 round 12, Fable).
/// </summary>
/// <remarks>
/// **Why**: the timeline's read grid notes every packet command, and `LocalVisionHistory.NextReadAfter` takes the next
/// one after a leave as the read that relinks a move child. Only a packet holding `svc_PacketEntities` runs
/// `CL_ReadPreserveEnt` or `PostDataUpdate`, so a packet without one relinks nothing. **Control**: the packets that
/// DO carry one, counted on the same walk with the same reader; an empty body counts as carrying one, since the
/// engine still preserves every entity a delta leaves unchanged.
///
/// <code>
///   packets-without-entities                     (every corpus demo)
///   packets-without-entities z1800
/// </code>
/// </remarks>
public sealed class PacketsWithoutEntitiesProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "packets-without-entities";

    /// <inheritdoc/>
    public string Summary =>
        "packet commands after the first snapshot carrying no svc_PacketEntities (B891): " +
        "packets-without-entities [demo...]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        IEnumerable<string> paths = arguments.Count == 0 ? DemoCorpus.Files(output) : Named(output, arguments);

        foreach (string path in paths)
        {
            Report(output, Path.GetFileNameWithoutExtension(path), File.ReadAllBytes(path));
        }
    }

    /// <summary>The paths of the named demos, each missing one said.</summary>
    private static IEnumerable<string> Named(TextWriter output, IReadOnlyList<string> names)
    {
        foreach (string name in names)
        {
            if (DemoCorpus.Find(name, output) is { } path)
            {
                yield return path;
            }
            else
            {
                output.WriteLine($"No demo named '{name}'.");
            }
        }
    }

    /// <summary>One demo's counts.</summary>
    private static void Report(TextWriter output, string name, byte[] bytes)
    {
        NetDecodeState state = new() { NetworkProtocol = (ushort)DemoHeader.Parse(bytes).NetworkProtocol };
        int with = 0;
        int without = 0;
        int? firstWithout = null;

        foreach (DemoCommand command in DemoCommandReader.Read(bytes.AsMemory(DemoHeader.SizeBytes)))
        {
            if (command.Type is not (DemoCommandType.Signon or DemoCommandType.Packet))
            {
                continue;
            }

            // Read every command, a signon included, so the decode state is production's.
            NetMessageReadResult read = NetMessageReader.Read(command.Payload.Span, state);
            bool carries = false;

            foreach (object message in read.Messages)
            {
                carries |= message is PacketEntitiesMessage;
            }

            if (command.Type != DemoCommandType.Packet)
            {
                continue;
            }

            if (carries)
            {
                with++;
            }
            else if (with > 0)
            {
                without++;
                firstWithout ??= command.Tick;
            }
        }

        string first = firstWithout?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "-";
        output.WriteLine(
            $"{name}: {with} packets carry entities, {without} after the first do not (first at tick {first})");
    }
}
