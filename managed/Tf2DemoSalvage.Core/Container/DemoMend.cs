using System;
using System.Buffers.Binary;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Net;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A repair of a demo whose load data two servers wrote into one file (B1294, D309).</summary>
/// <remarks>
/// **Two writers, a block of 65,536 bytes at a time.** Each server flushed its own recording to the same name, so up to some
/// multiple of that size the bytes are one's and from there the other's. Their load data is nearly the same, and one had a few
/// bytes more or less before that place, so the string tables run over their stated end and every command after them is missed.
/// *Measured* on the i46 LAN's archive: four files, 1 byte short, 1 short, 2 too many and 462 too many, each at 458,752.
///
/// **Told from the file alone.** The commands after the tables are looked for near where they should be, by whether they run on
/// to `dem_synctick` and a packet; how far off they are is how many bytes are missing or too many, and the last multiple of the
/// block before the break is where. The repair stands only if the tables then read through.
///
/// **The player list goes** (D309), all but SourceTV: it was the first writer's, and the packets are the second's. Those who join
/// later are named by the updates in the packets; nobody is given another match's name.
///
/// The file itself is never written to.
/// </remarks>
public sealed class DemoMend
{
    /// <summary>What the server writes at a time.</summary>
    internal const int WriteBlock = 1 << 16;

    /// <summary>How far from their stated end the commands after the tables are looked for.</summary>
    private const int Reach = 4096;

    /// <summary>What of the load data after the tables is read to follow its commands.</summary>
    private const int Following = 1 << 18;

    /// <summary>A signon's bytes before its payload: the type, the tick, `democmdinfo_t`, two sequence numbers and the length.</summary>
    private const int SignonHead = 1 + 4 + 76 + 8 + 4;

    /// <summary>`dem_stringtables`' bytes before its payload: the type, the tick and the length.</summary>
    private const int TablesHead = 1 + 4 + 4;

    /// <summary>The header's last field.</summary>
    private const int SignonLengthOffset = DemoHeader.SizeBytes - 4;

    /// <summary>What stands for a byte that is lost: it can end no string and begin none.</summary>
    private const byte Lost = (byte)'?';

    private readonly byte[] _start;
    private readonly long _resume;

    private DemoMend(byte[] start, long resume, int missing)
    {
        _start = start;
        _resume = resume;
        Missing = missing;
    }

    /// <summary>How many bytes were missing where the writers meet; below zero, how many were too many.</summary>
    public int Missing { get; }

    /// <summary>What was done, for a user.</summary>
    public string Said
    {
        get
        {
            string bytes = Math.Abs(Missing) == 1 ? "1 byte" : $"{Math.Abs(Missing)} bytes";

            return Missing > 0
                ? $"mended: {bytes} of its load data lost and stood in for, its player list left out"
                : $"mended: {bytes} too many in its load data left out, its player list too";
        }
    }

    /// <summary>Looks for the damage and its repair.</summary>
    /// <param name="file">The demo; its position is not kept.</param>
    /// <returns>The repair; null for a demo that needs none or has none.</returns>
    public static DemoMend? Find(Stream file)
    {
        ArgumentNullException.ThrowIfNull(file);

        long at = DemoHeader.SizeBytes;
        long tablesAt = 0, payloadAt = 0;
        DemoCommandType last = default;

        while (Step(file, at) is { } step)
        {
            if (step.Type is not (DemoCommandType.Signon or DemoCommandType.DataTables or DemoCommandType.StringTables))
            {
                // The load data runs through to what follows it.
                return null;
            }

            (tablesAt, payloadAt, last) = (at, step.PayloadAt, step.Type);
            at = step.Next;
        }

        if (last != DemoCommandType.StringTables)
        {
            return null;
        }

        long seam = at / WriteBlock * WriteBlock;
        return seam > payloadAt && Off(file, at) is { } off ? Splice(file, tablesAt, payloadAt, seam, at + off, -off) : null;
    }

    /// <summary>The repaired demo, read through the file.</summary>
    /// <param name="file">The damaged file, seekable; closed with the answer.</param>
    /// <returns>A read-only stream that can be sought.</returns>
    public Stream Over(Stream file) => new Joined(_start, file, _resume);

    /// <summary>One command's kind and extent; null where none stands whole.</summary>
    private static (DemoCommandType Type, long PayloadAt, long Next)? Step(Stream file, long at)
    {
        byte[] head = BytesAt(file, at, SignonHead);

        if (head.Length < TablesHead)
        {
            return null;
        }

        DemoCommandType type = (DemoCommandType)head[0];

        if (type is not (DemoCommandType.Signon or DemoCommandType.DataTables or DemoCommandType.StringTables))
        {
            return Enum.IsDefined(type) ? (type, at, at) : null;
        }

        int before = type == DemoCommandType.Signon ? SignonHead : TablesHead;

        if (head.Length < before)
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(before - 4));
        long next = at + before + length;

        return length < 0 || next > file.Length ? null : (type, at + before, next);
    }

    /// <summary>How far from <paramref name="stated"/> the commands after the tables stand; null where none do.</summary>
    private static int? Off(Stream file, long stated)
    {
        long from = Math.Max(DemoHeader.SizeBytes, stated - Reach);
        byte[] around = BytesAt(file, from, Reach + Following);
        int middle = (int)(stated - from);

        for (int distance = 1; distance <= Reach; distance++)
        {
            if (RunsOn(around, middle - distance))
            {
                return -distance;
            }

            if (RunsOn(around, middle + distance))
            {
                return distance;
            }
        }

        return null;
    }

    /// <summary>Whether signon commands stand here, one behind the other, up to `dem_synctick` and a packet.</summary>
    private static bool RunsOn(byte[] bytes, int at)
    {
        int signons = 0;

        while (at >= 0 && at + SignonHead <= bytes.Length && bytes[at] == (byte)DemoCommandType.Signon)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + SignonHead - 4));

            if (length < 0 || length > bytes.Length - at - SignonHead)
            {
                return false;
            }

            at += SignonHead + length;
            signons++;
        }

        return signons > 0 && at + 5 < bytes.Length &&
            bytes[at] == (byte)DemoCommandType.SyncTick && bytes[at + 5] == (byte)DemoCommandType.Packet;
    }

    /// <summary>The start of the file with its tables read across the seam and written again; null where they do not read.</summary>
    private static DemoMend? Splice(Stream file, long tablesAt, long payloadAt, long seam, long resume, int missing)
    {
        long second = seam + Math.Max(0, -missing);

        if (second > resume)
        {
            return null;
        }

        byte[] across =
        [
            .. BytesAt(file, payloadAt, (int)(seam - payloadAt)),
            .. Enumerable.Repeat(Lost, Math.Max(0, missing)),
            .. BytesAt(file, second, (int)(resume - second)),
        ];

        byte[] tables;

        try
        {
            tables = DemoStringTables.Write([.. DemoStringTables.Read(across).Select(WithoutPlayers)]);
        }
        catch (Exception unread) when (unread is EndOfStreamException or InvalidDataException)
        {
            // The bytes that are lost held a count or a length: the tables after it are not to be had (B1294).
            return null;
        }

        byte[] start = [.. BytesAt(file, 0, (int)payloadAt), .. tables];
        BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan((int)tablesAt + TablesHead - 4), tables.Length);

        // The header's own count of the load data, which the last writer closed the file with.
        int signon = BinaryPrimitives.ReadInt32LittleEndian(start.AsSpan(SignonLengthOffset));
        BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan(SignonLengthOffset), (int)(signon + (start.Length - resume)));

        return new DemoMend(start, resume, missing);
    }

    /// <summary>The player list with nobody in it but SourceTV, which is the recorder itself; any other table as it is.</summary>
    private static DemoStringTable WithoutPlayers(DemoStringTable table) => table.Name != RosterBuilder.TableName
        ? table
        : table with
        {
            Entries =
            [
                .. table.Entries.Select(static entry =>
                    entry.UserData.Count >= PlayerInfo.RecordBytes && PlayerInfo.Parse([.. entry.UserData], entry.Index + 1).IsSourceTv
                        ? entry
                        : entry with { UserData = [] }),
            ],
        };

    private static byte[] BytesAt(Stream file, long at, int count)
    {
        byte[] bytes = new byte[count];
        file.Seek(at, SeekOrigin.Begin);
        return bytes[..file.ReadAtLeast(bytes, count, throwOnEndOfStream: false)];
    }

    /// <summary>The new start, then the file from where its own bytes go on.</summary>
    private sealed class Joined(byte[] start, Stream file, long resume) : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => start.Length + (file.Length - resume);

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            int read;

            if (Position < start.Length)
            {
                read = (int)Math.Min(buffer.Length, start.Length - Position);
                start.AsSpan((int)Position, read).CopyTo(buffer);
            }
            else
            {
                long at = resume + (Position - start.Length);

                if (file.Position != at)
                {
                    file.Seek(at, SeekOrigin.Begin);
                }

                read = file.Read(buffer);
            }

            Position += read;
            return read;
        }

        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => Position + offset,
            _ => Length + offset,
        };

        public override void Flush()
        {
            // Nothing is written.
        }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                file.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
