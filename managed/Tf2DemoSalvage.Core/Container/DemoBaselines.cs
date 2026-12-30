using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Diagnostics;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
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

        List<KeyValuePair<int, IReadOnlyList<DecodedProperty>>> made = MadeFor(demo);
        long at = DemoHeader.SizeBytes;
        (long PayloadAt, long End)? tables = null;

        // The first block: a mended demo's second has the players alone.
        while (made.Count > 0 && DemoMend.Command(demo, at) is { } step && DemoMend.IsLoadData(step.Type))
        {
            if (step.Type == DemoCommandType.StringTables)
            {
                tables = (step.PayloadAt, step.Next);
                break;
            }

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

    /// <summary>What the decoder had to make, over the walk that opens a demo in the viewer.</summary>
    /// <returns>It, in the classes' order; nothing for a demo that does not decode, which is then mended in what else it needs.</returns>
    private static List<KeyValuePair<int, IReadOnlyList<DecodedProperty>>> MadeFor(Stream demo)
    {
        demo.Seek(0, SeekOrigin.Begin);
        byte[] head = new byte[DemoHeader.SizeBytes];
        demo.ReadExactly(head);

        try
        {
            return [.. ItemLookAhead.Collect(DemoCommandReader.Read(demo), (ushort)DemoHeader.Parse(head).NetworkProtocol).MadeBaselines.OrderBy(static one => one.Key)];
        }
        catch (Exception failure) when (failure is ArgumentException or InvalidDataException or EndOfStreamException)
        {
            DecodeLog.Lost("entities", $"no baseline is looked for in a demo that does not decode: {failure.Message}");
            return [];
        }
    }
}
