using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Primitives;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A SourceTV recording whose packets are stamped several at once, and the ticks they are of (B1405, D309).</summary>
/// <remarks>
/// Some servers let SourceTV write only every eighth or sixteenth tick, all it had by then, and each packet has the stamp of that moment. TF2
/// plays by the stamps: eight ticks in one frame, and then nothing for an eighth of a second. *Measured* on seven of ten recordings a player gave as laggy;
/// in two that play well every packet's stamp is its `net_Tick` less one and the same number.
///
/// **So each is stamped by its own `net_Tick` again**, and never later than it was written, so what stands behind stays behind. Where the two part by more
/// than <see cref="MostApart"/>, a pause, in which the recording's clock goes on and the game's does not, or where the stamps step back, another beginning,
/// each side goes by itself.
///
/// A player's own recording is left alone: its stamps are when the packets reached the recorder (`demo_retimeview`, D238).
/// </remarks>
internal static class DemoStamps
{
    /// <summary>More ticks than are ever written at once: 16 is the most measured.</summary>
    private const int MostApart = 24;

    /// <summary>Fewer packets than say how a recording is stamped.</summary>
    private const int Fewest = 100;

    /// <summary>A packet to be stamped anew, and with what.</summary>
    /// <param name="At">Where its stamp stands.</param>
    /// <param name="Tick">Its tick.</param>
    public readonly record struct Stamp(long At, int Tick);

    /// <summary>The stamps to tell anew.</summary>
    /// <param name="demo">The demo, seekable.</param>
    /// <returns>Them, in order, and how many ticks were written at once; null for a demo whose stamps are its ticks, or a player's own.</returns>
    public static (List<Stamp> Stamps, int AtOnce)? Of(Stream demo)
    {
        List<(long At, int Tick, long PayloadAt, long Next)> packets = [];
        Dictionary<int, int> steps = [];

        for (long at = DemoHeader.SizeBytes; DemoMend.Command(demo, at) is { } command && command.Type != DemoCommandType.Stop; at = command.Next)
        {
            if (command.Type != DemoCommandType.Packet)
            {
                continue;
            }

            if (packets.Count > 0)
            {
                int step = command.Tick - packets[^1].Tick;
                steps[step] = steps.GetValueOrDefault(step) + 1;
            }

            packets.Add((at + 1, command.Tick, command.PayloadAt, command.Next));
        }

        KeyValuePair<int, int>[] onward = [.. steps.Where(static step => step.Key > 0)];

        if (packets.Count < Fewest || onward.Length == 0 || steps.GetValueOrDefault(0) < packets.Count / 4)
        {
            return null;
        }

        NetDecodeState state = DemoFullPackets.LoadedOf(demo);

        if (state.ServerInfo is not { IsSourceTv: true })
        {
            return null;
        }

        int?[] server = [.. packets.Select(packet => ServerTick(demo, packet.PayloadAt, packet.Next, state))];
        List<Stamp> stamps = [];

        for (int start = 0; start < packets.Count;)
        {
            int end = start + 1;
            long? most = server[start] - (long)packets[start].Tick;

            while (end < packets.Count && packets[end].Tick >= packets[end - 1].Tick)
            {
                if (server[end] - (long)packets[end].Tick is { } here)
                {
                    if (Math.Abs(here - (most ?? here)) > MostApart)
                    {
                        break;
                    }

                    most = Math.Max(here, most ?? here);
                }

                end++;
            }

            int last = packets[start].Tick;

            for (int index = start; index < end; index++)
            {
                last = Math.Max(last, server[index] is { } tick && most is { } ahead ? (int)(tick - ahead) : packets[index].Tick);

                if (last != packets[index].Tick)
                {
                    stamps.Add(new Stamp(packets[index].At, last));
                }
            }

            start = end;
        }

        return stamps.Count == 0 ? null : (stamps, onward.MaxBy(static step => step.Value).Key);
    }

    /// <summary>A packet's `net_Tick`; null for none.</summary>
    private static int? ServerTick(Stream demo, long payloadAt, long next, NetDecodeState state)
    {
        // The first message of most, which spares reading the rest.
        byte[] start = DemoMend.BytesAt(demo, payloadAt, (int)Math.Min(8, next - payloadAt));
        BitReader reader = new(start);

        if (start.Length == 8 && reader.ReadUInt32(state.MessageTypeBits) == (uint)NetMessageType.NetTick)
        {
            return (int)reader.ReadUInt32(32);
        }

        return NetMessageReader.Read(DemoMend.BytesAt(demo, payloadAt, (int)(next - payloadAt)), state).Messages.OfType<NetTickMessage>().FirstOrDefault()?.Tick;
    }
}
