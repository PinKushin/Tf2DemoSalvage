using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Schema;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A demo's load data with the baselines in it that it lacks (B1320), as <see cref="LostBaseline"/> makes them for playing it.</summary>
/// <param name="Start">The demo up to the end of its string tables, as it should be.</param>
/// <param name="Resume">Where its own bytes go on.</param>
/// <param name="Count">How many baselines were put in.</param>
internal sealed record DemoBaselines(byte[] Start, long Resume, int Count)
{
    /// <summary>The header's last field, the length of the load data.</summary>
    private const int SignonLengthOffset = DemoHeader.SizeBytes - DemoMend.LengthBytes;

    /// <summary>Looks a whole demo through for entities whose class has no baseline.</summary>
    /// <param name="demo">The demo, seekable; left at its start.</param>
    /// <returns>What to write; null for a demo that lacks none, and for one with no string tables of its own to put them in.</returns>
    public static DemoBaselines? Of(Stream demo)
    {
        ArgumentNullException.ThrowIfNull(demo);

        IReadOnlyList<KeyValuePair<int, IReadOnlyList<DecodedProperty>>> made = MadeFor(demo);
        long at = DemoHeader.SizeBytes;
        (long PayloadAt, long End)? tables = null;

        while (made.Count > 0 && DemoMend.Command(demo, at) is { } step && DemoMend.IsLoadData(step.Type))
        {
            tables = step.Type == DemoCommandType.StringTables ? (step.PayloadAt, step.Next) : tables;
            at = step.Next;
        }

        DemoBaselines? found = null;

        if (tables is { } block)
        {
            byte[] payload = DemoMend.BytesAt(demo, block.PayloadAt, (int)(block.End - block.PayloadAt));

            if (DemoStringTables.WithEntries(payload, BaselineBuilder.TableName, [.. made.Select(static one => (Name(one.Key), EntityDecoder.EncodeProperties(one.Value)))]) is { } whole)
            {
                byte[] start = [.. DemoMend.BytesAt(demo, 0, (int)block.PayloadAt), .. whole];
                BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan((int)block.PayloadAt - DemoMend.LengthBytes), whole.Length);
                Span<byte> length = start.AsSpan(SignonLengthOffset, DemoMend.LengthBytes);
                BinaryPrimitives.WriteInt32LittleEndian(length, BinaryPrimitives.ReadInt32LittleEndian(length) + whole.Length - payload.Length);
                found = new DemoBaselines(start, block.End, made.Count);
            }
        }

        demo.Seek(0, SeekOrigin.Begin);
        return found;

        static string Name(int classId) => classId.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Writes the demo with them in it.</summary>
    /// <param name="demo">The demo.</param>
    /// <param name="target">Where to.</param>
    public void Write(Stream demo, Stream target)
    {
        ArgumentNullException.ThrowIfNull(demo);
        ArgumentNullException.ThrowIfNull(target);

        target.Write(Start);
        demo.Seek(Resume, SeekOrigin.Begin);
        demo.CopyTo(target);
    }

    /// <summary>What the decoder had to make, playing the demo through as a host does.</summary>
    private static IReadOnlyList<KeyValuePair<int, IReadOnlyList<DecodedProperty>>> MadeFor(Stream demo)
    {
        demo.Seek(0, SeekOrigin.Begin);
        byte[] head = new byte[DemoHeader.SizeBytes];
        demo.ReadExactly(head);
        ushort protocol = (ushort)DemoHeader.Parse(head).NetworkProtocol;
        NetDecodeState state = new() { NetworkProtocol = protocol };
        EntityDecoder? decoder = null;
        List<INetMessage> early = [];

        foreach (DemoCommand command in DemoCommandReader.Read(demo))
        {
            if (command.Type == DemoCommandType.DataTables)
            {
                DemoSchema schema = SendTableParser.Parse(command.Payload.Span, protocol);
                decoder = new EntityDecoder(schema, EntityDecoder.ClassIdBits(schema.ServerClasses.Count));
                early.ForEach(message => BaselineBuilder.Route(message, state, decoder));
                continue;
            }

            foreach (INetMessage message in DemoStringTables.MessagesOf(command, state) ?? [])
            {
                if (decoder is null)
                {
                    early.Add(message);
                }
                else if (!BaselineBuilder.Route(message, state, decoder) && message is PacketEntitiesMessage { LengthBits: > 0 } snapshot)
                {
                    decoder.DecodePlayed(snapshot);
                }
            }
        }

        return decoder?.MadeBaselines ?? [];
    }
}
