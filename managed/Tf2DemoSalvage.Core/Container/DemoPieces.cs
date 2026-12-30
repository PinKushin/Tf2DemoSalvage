using System;
using System.Buffers.Binary;
using System.IO;

namespace Tf2DemoSalvage.Core.Container;

/// <summary>A stretch of a mended demo: bytes of its own, or the file's.</summary>
internal readonly struct DemoPiece
{
    /// <summary>Bytes that are not the file's.</summary>
    /// <param name="bytes">Them.</param>
    public DemoPiece(byte[] bytes)
    {
        Bytes = bytes;
        From = 0;
        Length = bytes.Length;
    }

    /// <summary>A stretch of the file.</summary>
    /// <param name="from">Its first byte.</param>
    /// <param name="to">The one behind its last.</param>
    public DemoPiece(long from, long to)
    {
        Bytes = null;
        From = from;
        Length = to - from;
    }

    /// <summary>Its own bytes; null for the file's.</summary>
    public byte[]? Bytes { get; }

    /// <summary>Where in the file it begins.</summary>
    public long From { get; }

    /// <summary>How long it is.</summary>
    public long Length { get; }
}

/// <summary>A mended demo as stretches one behind the other, with some ticks told anew (B1294).</summary>
/// <param name="pieces">The stretches.</param>
/// <param name="tickAt">Where, in the mended demo, each tick to tell anew stands, in order.</param>
/// <param name="ticks">Each one's.</param>
internal sealed class DemoPieces(DemoPiece[] pieces, long[] tickAt, int[] ticks)
{
    /// <summary>The demo, read through the file.</summary>
    /// <param name="file">The damaged file, seekable; closed with the answer.</param>
    /// <returns>A read-only stream that can be sought.</returns>
    public Stream Over(Stream file) => new Joined(pieces, tickAt, ticks, file);

    private sealed class Joined(DemoPiece[] pieces, long[] tickAt, int[] ticks, Stream file) : Stream
    {
        private long? _length;

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => _length ??= Sum(pieces);

        public override long Position { get; set; }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            long into = Position;

            foreach (DemoPiece piece in pieces)
            {
                if (into >= piece.Length)
                {
                    into -= piece.Length;
                    continue;
                }

                Span<byte> part = buffer[..(int)Math.Min(buffer.Length, piece.Length - into)];
                int read = part.Length;

                if (piece.Bytes is { } own)
                {
                    own.AsSpan((int)into, read).CopyTo(part);
                }
                else
                {
                    if (file.Position != piece.From + into)
                    {
                        file.Seek(piece.From + into, SeekOrigin.Begin);
                    }

                    read = file.Read(part);
                }

                TellTicks(part[..read]);
                Position += read;
                return read;
            }

            return 0;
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

        private static long Sum(DemoPiece[] pieces)
        {
            long length = 0;

            foreach (DemoPiece piece in pieces)
            {
                length += piece.Length;
            }

            return length;
        }

        /// <summary>Puts the ticks told anew over what was read from <see cref="Position"/> on, a cut one's part too.</summary>
        private void TellTicks(Span<byte> read)
        {
            // The first that reaches past the place this begins at.
            int index = Array.BinarySearch(tickAt, Position - sizeof(int) + 1);
            Span<byte> tick = stackalloc byte[sizeof(int)];

            for (index = index < 0 ? ~index : index; index < tickAt.Length && tickAt[index] < Position + read.Length; index++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(tick, ticks[index]);
                int from = (int)Math.Max(0, Position - tickAt[index]), at = (int)Math.Max(0, tickAt[index] - Position);
                int count = Math.Min(sizeof(int) - from, read.Length - at);
                tick.Slice(from, count).CopyTo(read[at..]);
            }
        }
    }
}
