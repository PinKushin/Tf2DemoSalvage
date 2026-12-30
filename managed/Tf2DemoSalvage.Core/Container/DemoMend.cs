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
/// to `dem_synctick` and a packet; how far off they are is how many bytes are missing or too many. The seam is the last multiple of
/// the block before the break from which the tables then read through and end where those commands begin.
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
    private const int ReadAhead = 1 << 18;

    /// <summary>More commands than any load data has: a file made of empty ones is not walked to its end.</summary>
    private const int MostCommands = 4096;

    /// <summary>More than any tables take, which are some 320 KB in the files at hand, or than comes before them: a longer one is a stranger's number.</summary>
    private const int MostTables = 1 << 23;

    /// <summary>A payload's length, before it.</summary>
    private const int LengthBytes = 4;

    /// <summary>The header's last field.</summary>
    private const int SignonLengthOffset = DemoHeader.SizeBytes - LengthBytes;

    /// <summary>What stands for a byte that is lost. The tables are a bit stream, so it can fall across two characters of a name.</summary>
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
        long payloadAt = 0;
        DemoCommandType last = default;

        for (int commands = 0; commands < MostCommands && LoadData(file, at) is { } step; commands++)
        {
            (payloadAt, last) = (step.PayloadAt, step.Type);
            at = step.Next;
        }

        // Behind whole tables stand more signons, so load data that runs through does not end with them.
        if (last != DemoCommandType.StringTables || Math.Max(payloadAt, at - payloadAt) > MostTables || FollowingAt(file, at) is not { } following)
        {
            return null;
        }

        for (long seam = at / WriteBlock * WriteBlock; seam > payloadAt; seam -= WriteBlock)
        {
            if (Splice(file, payloadAt, seam, following.At, (int)(at - following.At), following.SyncTickAt) is { } mend)
            {
                return mend;
            }
        }

        return null;
    }

    /// <summary>The repaired demo, read through the file.</summary>
    /// <param name="file">The damaged file, seekable; closed with the answer.</param>
    /// <returns>A read-only stream that can be sought.</returns>
    public Stream Over(Stream file) => new Joined(_start, file, _resume);

    /// <summary>The bytes before a command's payload.</summary>
    private static int HeadBytes(DemoCommandType type) =>
        DemoCommandReader.CommandHeaderBytes + DemoCommandReader.PrologueBytes(type) + LengthBytes;

    /// <summary>A command of the load data: its kind and extent. Null where another kind stands, or none whole.</summary>
    private static (DemoCommandType Type, long PayloadAt, long Next)? LoadData(Stream file, long at)
    {
        byte[] head = BytesAt(file, at, HeadBytes(DemoCommandType.Signon));
        DemoCommandType type = head.Length > 0 ? (DemoCommandType)head[0] : default;

        if (type is not (DemoCommandType.Signon or DemoCommandType.DataTables or DemoCommandType.StringTables) || head.Length < HeadBytes(type))
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(HeadBytes(type) - LengthBytes));
        long payload = at + HeadBytes(type);

        return length < 0 || payload + length > file.Length ? null : (type, payload, payload + length);
    }

    /// <summary>
    /// Where the commands after the tables stand, near <paramref name="stated"/>, and where their `dem_synctick`; null where none do.
    /// </summary>
    private static (long At, long SyncTickAt)? FollowingAt(Stream file, long stated)
    {
        long from = Math.Max(DemoHeader.SizeBytes, stated - Reach);
        byte[] around = BytesAt(file, from, Reach + ReadAhead);
        int middle = (int)(stated - from);

        for (int distance = 1; distance <= Reach; distance++)
        {
            foreach (int at in (ReadOnlySpan<int>)[middle - distance, middle + distance])
            {
                if (SyncTickAfter(around, at) is { } sync)
                {
                    return (from + at, from + sync);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The `dem_synctick` that signon commands from here run on to, one behind the other, with a packet after it; null where they do not.
    /// </summary>
    private static int? SyncTickAfter(byte[] bytes, int from)
    {
        int head = HeadBytes(DemoCommandType.Signon);
        int at = from;

        while (at >= 0 && at + head <= bytes.Length && bytes[at] == (byte)DemoCommandType.Signon)
        {
            int length = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(at + head - LengthBytes));

            if (length < 0 || length > bytes.Length - at - head)
            {
                return null;
            }

            at += head + length;
        }

        int packet = at + DemoCommandReader.CommandHeaderBytes;

        return at > from && packet < bytes.Length &&
            bytes[at] == (byte)DemoCommandType.SyncTick && bytes[packet] == (byte)DemoCommandType.Packet
                ? at
                : null;
    }

    /// <summary>
    /// The start of the file with its tables read across the seam; null where they do not read, or end elsewhere than at <paramref name="resume"/>.
    /// </summary>
    private static DemoMend? Splice(Stream file, long payloadAt, long seam, long resume, int missing, long syncTickAt)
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

        byte[]? tables;

        try
        {
            tables = DemoStringTables.WithoutData(across, IsPlayer);
        }
        catch (Exception unread) when (unread is EndOfStreamException or InvalidDataException)
        {
            // The bytes that are lost held a count or a length: the tables after it are not to be had (B1294).
            return null;
        }

        if (tables is null)
        {
            return null;
        }

        byte[] start = [.. BytesAt(file, 0, (int)payloadAt), .. tables];
        BinaryPrimitives.WriteInt32LittleEndian(start.AsSpan((int)payloadAt - LengthBytes), tables.Length);

        // The header's own count of the load data, up to `dem_synctick`. Told anew: which of the two servers wrote the header last is not known.
        BinaryPrimitives.WriteInt32LittleEndian(
            start.AsSpan(SignonLengthOffset), (int)(start.Length + (syncTickAt - resume) - DemoHeader.SizeBytes));

        return new DemoMend(start, resume, missing);
    }

    /// <summary>Whether an entry's data is a player's: all of the player list but SourceTV, which is the recorder itself.</summary>
    private static bool IsPlayer(string table, int index, byte[] data) =>
        table == RosterBuilder.TableName && !(data.Length >= PlayerInfo.RecordBytes && PlayerInfo.Parse(data, index + 1).IsSourceTv);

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

        /// <summary>One byte without the array the base class makes for each, which is once a command.</summary>
        public override int ReadByte()
        {
            Span<byte> one = stackalloc byte[1];
            return Read(one) == 0 ? -1 : one[0];
        }

        public override long Seek(long offset, SeekOrigin origin)
        {
            long to = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => Position + offset,
                _ => Length + offset,
            };

            if (to < 0)
            {
                throw new IOException("A place before the start of the demo was sought.");
            }

            Position = to;
            return to;
        }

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
