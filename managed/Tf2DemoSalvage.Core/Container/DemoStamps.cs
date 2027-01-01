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
/// plays by the stamps: eight ticks in one frame, and then nothing for an eighth of a second. *Measured* on nine recordings a player gave as laggy; in
/// one that plays well every packet's stamp is its `net_Tick` less one and the same number.
///
/// **So each is stamped by its own `net_Tick` again**, from the first on. Where the two part by more than <see cref="MostApart"/>, a pause,
/// in which the recording's clock goes on and the game's does not, or another beginning, the count starts anew from the stamp.
///
/// A player's own recording is left alone: its stamps are when the packets reached the recorder (`demo_retimeview`, D238).
/// </remarks>
internal static class DemoStamps
{
    /// <summary>More ticks than are ever written at once: 16 is the most measured.</summary>
    private const int MostApart = 64;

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
        int together = 0;

        for (long at = DemoHeader.SizeBytes; DemoMend.Command(demo, at) is { } command && command.Type != DemoCommandType.Stop; at = command.Next)
        {
            if (command.Type != DemoCommandType.Packet)
            {
                continue;
            }

            if (packets.Count > 0)
            {
                int step = command.Tick - packets[^1].Tick;
                together += step == 0 ? 1 : 0;
                steps[step] = steps.GetValueOrDefault(step) + 1;
            }

            packets.Add((at + 1, command.Tick, command.PayloadAt, command.Next));
        }

        if (packets.Count < Fewest || together < packets.Count / 4)
        {
            return null;
        }

        NetDecodeState state = DemoFullPackets.LoadedOf(demo);

        if (state.ServerInfo is not { IsSourceTv: true })
        {
            return null;
        }

        List<Stamp> stamps = [];
        int? apart = null;
        int last = int.MinValue;

        foreach ((long at, int tick, long payloadAt, long next) in packets)
        {
            int told = tick;

            if (ServerTick(demo, payloadAt, next, state) is { } server)
            {
                if (apart is not { } before || Math.Abs(server - (long)before - tick) > MostApart)
                {
                    apart = server - tick;
                }

                told = server - apart.Value;
            }

            last = Math.Max(last, told);

            if (last != tick)
            {
                stamps.Add(new Stamp(at, last));
            }
        }

        return (stamps, steps.Where(static step => step.Key > 0).MaxBy(static step => step.Value).Key);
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

        return NetMessageReader.Read(DemoMend.BytesAt(demo, payloadAt, (int)(next - payloadAt)), state).Messages.OfType<NetTickMessage>().LastOrDefault()?.Tick;
    }
}
