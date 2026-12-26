using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Tf2DemoSalvage.Presentation;

/// <summary>A movie in one file: an AVI of uncompressed pictures and 16-bit stereo sound, written as it is recorded (D300 step 1).</summary>
/// <remarks>
/// **Above Valve.** TF2's `avi` is refused now; what it wrote is left in `public/avi/iavi.h`: a rate over a scale, `BGR888_t`, PCM.
///
/// The file is OpenDML's (the "AVI Extensions" of 1996), which has no 2 GB or 4 GB end:
/// <code>
/// RIFF AVI     hdrl: avih; a strl for each stream: strh, strf, indx (where each part's index is); odml: dmlh
///              movi: 00db a picture, 01wb its sound, ... ; ix00 and ix01, a part's index; ...
///              idx1  the first piece's index again, as readers older than OpenDML want it
/// RIFF AVIX    movi, the same, each piece at most <see cref="PieceBytes"/>
/// </code>
/// **A recording cut off is still a movie.** After every second of video the part's index so far is written, and the sizes, the counts and
/// that part's entry in front are brought up to it, so what a crash leaves behind lacks at most the last second, and the first piece's `idx1`,
/// which only old readers need. A part longer than a second leaves its shorter indexes behind, which nothing points to. Only what changed is
/// written over: the rest of the front is the one the file began with. The file is not forced to the disk each second, so a power cut may cost more.
///
/// Pictures come from the drawing thread and sound from the frame's, so both take the lock; a picture's sound follows it.
/// </remarks>
public sealed class AviWriter : IDisposable
{
    /// <summary>A piece's most bytes, as the format's makers advise for readers that know nothing past it.</summary>
    internal const long PieceBytes = 1L << 30;

    /// <summary>How many parts the file can hold: 1,024 of a second, then as many of two, four and eight.</summary>
    /// <remarks>
    /// A piece ends the part it is in, so big pictures fill the index sooner. By arithmetic: 2.3 hours at 1080p and 3.5 at 720p, both at 60 a
    /// second, which are 3 TB and 2 TB.
    /// </remarks>
    internal const int MostParts = 4096;

    private const int Channels = 2;
    private const int SoundFrameBytes = Channels * sizeof(short);
    private const int ChunkHeader = 8;
    private const int PieceHeader = 24;
    private const int KeyFrame = 0x10;

    /// <summary>`AVIF_HASINDEX | AVIF_ISINTERLEAVED | AVIF_TRUSTCKTYPE`.</summary>
    private const int Flags = 0x910;

    private readonly string _path;
    private readonly FileStream _file;
    private readonly int _soundRate;
    private readonly (int Rate, int Scale) _rate;
    private readonly double _frameRate;
    private readonly long _pieceBytes;
    private readonly int _mostParts;
    private readonly System.Threading.Lock _writing = new();
    private readonly Queue<short[]> _sounds = [];
    private readonly Track _pictures = new("00db", "ix00");
    private readonly Track _sound = new("01wb", "ix01");
    private readonly List<(string Id, long At, int Bytes)> _firstPiece = [];

    private int _width;
    private int _height;
    private long _piece;
    private int _pieces = 1;
    private int _parts;
    private int _partPictures;

    /// <summary>The pictures no index has yet.</summary>
    private int _unindexed;

    /// <summary>Where in front the counts of pictures are: the first piece's, and all of them.</summary>
    private long _firstPicturesAt;
    private long _totalAt;
    private long _soundsWritten;

    /// <summary>The end of what a reader can use, whatever comes after it.</summary>
    private long _whole;

    /// <summary>Whether the front says there are pictures.</summary>
    private bool _holdsPictures;

    /// <summary>Why a write failed, which every later one says again; null while all is well.</summary>
    private string? _failure;
    private bool _disposed;

    /// <summary>One stream's chunks: this part's, and where every part's index is.</summary>
    private sealed class Track(string id, string index)
    {
        public string Id => id;

        public string IndexId => index;

        /// <summary>This part's chunks: where their bytes begin, and how many.</summary>
        public List<(long At, int Bytes)> Part { get; } = [];

        /// <summary>Each part's index, the open one's as far as it goes: where, its whole size, and how much of the stream it is.</summary>
        public List<(long At, int Bytes, int Length)> Parts { get; } = [];

        /// <summary>The stream's length, pictures or frames of sound: all of it, and what the indexes reach.</summary>
        public long Length { get; set; }

        public long Indexed { get; set; }

        public int PartLength { get; set; }

        /// <summary>Where in front this stream's length is, and the count of its parts, whose entries follow.</summary>
        public long LengthAt { get; set; }

        public long CountAt { get; set; }
    }

    /// <summary>Opens the file. Nothing is in it until the first picture says how big they are.</summary>
    /// <param name="path">Where; not there yet.</param>
    /// <param name="frameRate">Pictures a second.</param>
    /// <param name="soundRate">Frames of sound a second.</param>
    /// <exception cref="IOException">It cannot be made, or is there.</exception>
    public AviWriter(string path, double frameRate, int soundRate)
        : this(path, frameRate, soundRate, PieceBytes, MostParts)
    {
    }

    /// <summary>For tests: pieces and an index small enough to fill.</summary>
    internal AviWriter(string path, double frameRate, int soundRate, long pieceBytes, int mostParts)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(frameRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(soundRate);

        _frameRate = frameRate;
        _rate = Ratio(frameRate);
        _soundRate = soundRate;
        _pieceBytes = pieceBytes;
        _mostParts = mostParts;

        _path = path;

        // Shared, so the movie can be looked at while it is made. No buffer: what could not be written would be tried again as the file closes.
        _file = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0);
    }

    /// <summary>Whether the movie has to end: the index in front has room for the parts its end writes and no more.</summary>
    public bool Full => _parts >= _mostParts - 2;

    /// <summary>A picture's bytes in the file: three a pixel, each row filled out to four.</summary>
    /// <param name="width">Width in pixels.</param>
    /// <param name="height">Height in pixels.</param>
    /// <returns>The bytes.</returns>
    public static long PictureBytes(int width, int height) => (((width * 3L) + 3) & ~3L) * height;

    /// <summary>Adds a picture.</summary>
    /// <param name="width">Width in pixels: the first's is the movie's.</param>
    /// <param name="height">Height in pixels.</param>
    /// <param name="bgra">Four bytes a pixel, blue first, the top row first; the fourth is dropped.</param>
    /// <param name="stride">Bytes from one row to the next.</param>
    /// <exception cref="IOException">It could not be written, or is another size.</exception>
    public void Picture(int width, int height, ReadOnlySpan<byte> bgra, int stride)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(bgra.Length, ((long)stride * (height - 1)) + (width * 4));

        // Before anything is written, so the movie is whole up to here. The size is this thread's own to read.
        if (_width != 0 && (_width, _height) != (width, height))
        {
            throw new IOException($"a picture of {width}x{height} in a movie of {_width}x{_height}");
        }

        // Rented: a movie writes sixty of these a second, 6 MB each at 1080p.
        int row = (int)PictureBytes(width, 1);
        int bytes = checked((int)PictureBytes(width, height));
        byte[] picture = ArrayPool<byte>.Shared.Rent(bytes);

        try
        {
            for (int y = 0; y < height; y++)
            {
                // The bottom row first, which is what a height above 0 says; one below 0 is not read alike everywhere.
                ReadOnlySpan<byte> from = bgra.Slice((height - 1 - y) * stride, width * 4);
                Span<byte> to = picture.AsSpan(y * row, row);
                int at = 0;

                for (int x = 0; x < from.Length; x += 4)
                {
                    to[at++] = from[x];
                    to[at++] = from[x + 1];
                    to[at++] = from[x + 2];
                }

                to[at..].Clear();
            }

            Write(() =>
            {
                if (_width == 0)
                {
                    (_width, _height) = (width, height);
                    WriteFront(HeaderBytes);
                    _whole = HeaderBytes;
                }

                if (_file.Position - _piece + bytes + PieceRoom > _pieceBytes)
                {
                    Index(ends: true);
                    EndPiece();
                    BeginPiece();
                }

                Chunk(_pictures, picture.AsSpan(0, bytes), 1);
                _partPictures++;
                _unindexed++;
                WriteSounds();
            });
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(picture);
        }
    }

    /// <summary>Adds a picture's sound, written after the picture whichever comes first.</summary>
    /// <param name="samples">Interleaved stereo.</param>
    /// <exception cref="IOException">It could not be written.</exception>
    public void Sound(ReadOnlySpan<short> samples)
    {
        short[] kept = samples.ToArray();

        Write(() =>
        {
            _sounds.Enqueue(kept);
            WriteSounds();
        });
    }

    /// <summary>
    /// Completes the file. After a write that failed, it is cut back to the last second that is whole; one no picture got into is deleted, since
    /// it would only keep its name from the next.
    /// </summary>
    public void Dispose()
    {
        lock (_writing)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            try
            {
                if (_failure is not null)
                {
                    _file.SetLength(_whole);
                }
                else if (_width > 0)
                {
                    Index(ends: true);
                    EndPiece();
                }
            }
            finally
            {
                _file.Dispose();

                if (!_holdsPictures)
                {
                    File.Delete(_path);
                }
            }
        }
    }

    private void Write(Action write)
    {
        lock (_writing)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            // The other thread can be told this before the one that failed has said why.
            if (_failure is not null)
            {
                throw new IOException(_failure);
            }

            try
            {
                write();
            }
            catch (Exception failed)
            {
                _failure = failed.Message;
                throw;
            }
        }
    }

    /// <summary>The sound of each picture written: after a second of both, the front is brought up to them.</summary>
    private void WriteSounds()
    {
        while (_sounds.Count > 0 && _soundsWritten < _pictures.Length)
        {
            short[] samples = _sounds.Dequeue();
            Chunk(_sound, MemoryMarshal.AsBytes(samples.AsSpan()), samples.Length / Channels);
            _soundsWritten++;

            double second = Math.Max(1d, _frameRate);

            if (_unindexed >= second)
            {
                // A part is a second of pictures, and as a long movie fills its index, two, four and eight.
                Index(ends: _partPictures >= second * (1 << (_parts * 4 / _mostParts)));
            }
        }
    }

    private void Chunk(Track track, ReadOnlySpan<byte> bytes, int length)
    {
        long at = _file.Position + ChunkHeader;

        if (_pieces == 1)
        {
            _firstPiece.Add((track.Id, at - ChunkHeader, bytes.Length));
        }

        Span<byte> header = stackalloc byte[ChunkHeader];
        Encoding.ASCII.GetBytes(track.Id, header);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(header[4..], bytes.Length);
        _file.Write(header);
        _file.Write(bytes);
        track.Part.Add((at, bytes.Length));
        track.PartLength += length;
        track.Length += length;
    }

    /// <summary>What a piece still has to hold after its last picture: its sound, two indexes, and the first's `idx1`.</summary>
    private long PieceRoom =>
        (long)(_soundRate * SoundFrameBytes / Math.Min(1d, _frameRate)) + ((_pictures.Part.Count + _sound.Part.Count + 4) * 8L) + 256 + ((_firstPiece.Count + 2) * 16L);

    /// <summary>Indexes the part as far as it goes, and brings the front of the file up to here.</summary>
    /// <param name="ends">Whether the next chunk begins another part, or this one goes on and is indexed again.</param>
    private void Index(bool ends)
    {
        // By the file and not by its pictures: the last sound can come after the index its picture is in.
        if (_file.Position > _whole)
        {
            // `Full` ends the movie long before; one entry more would be written over the next stream's header.
            if (_parts >= _mostParts)
            {
                throw new IOException("the movie's index is full");
            }

            foreach (Track track in (Track[])[_pictures, _sound])
            {
                IndexTrack(track);
            }

            _unindexed = 0;
            Settle();
        }

        if (!ends || _pictures.Part.Count + _sound.Part.Count == 0)
        {
            return;
        }

        foreach (Track track in (Track[])[_pictures, _sound])
        {
            track.Part.Clear();
            track.PartLength = 0;
        }

        _parts++;
        _partPictures = 0;
    }

    private void IndexTrack(Track track)
    {
        long at = _file.Position;

        WriteBlock(block =>
        {
            Name(block, track.IndexId);
            block.Write(24 + (track.Part.Count * 8));
            block.Write((short)2);
            block.Write((byte)0);
            block.Write((byte)1);
            block.Write(track.Part.Count);
            Name(block, track.Id);
            block.Write(_piece);
            block.Write(0);

            foreach ((long chunk, int bytes) in track.Part)
            {
                block.Write((uint)(chunk - _piece));
                block.Write(bytes);
            }
        });

        (long, int, int) part = (at, (int)(_file.Position - at), track.PartLength);

        if (track.Parts.Count > _parts)
        {
            track.Parts[_parts] = part;
        }
        else
        {
            track.Parts.Add(part);
        }

        track.Indexed = track.Length;
    }

    /// <summary>Makes everything up to here readable: the piece's sizes, the open part's entry in front, and then the counts that reach it.</summary>
    private void Settle()
    {
        // First, so a failure in what follows never cuts the file shorter than a size that was written: longer is harmless.
        long end = _whole = _file.Position;

        WriteAt(_piece + 4, (uint)(end - _piece - ChunkHeader));

        if (_pieces == 1)
        {
            WriteAt(HeaderBytes - 8, (uint)(end - (HeaderBytes - 4)));
        }
        else
        {
            WriteAt(_piece + 16, (uint)(end - _piece - PieceHeader + 4));
        }

        foreach (Track track in (Track[])[_pictures, _sound])
        {
            (long at, int bytes, int length) = track.Parts[_parts];
            _file.Position = track.CountAt + 20 + (_parts * 16L);

            WriteBlock(block =>
            {
                block.Write(at);
                block.Write(bytes);
                block.Write(length);
            });

            WriteAt(track.CountAt, (uint)track.Parts.Count);
            WriteAt(track.LengthAt, (uint)track.Indexed);

            // The pictures come first, and are readable from here.
            _holdsPictures = _pictures.Indexed > 0;
        }

        if (_pieces == 1)
        {
            WriteAt(_firstPicturesAt, (uint)_pictures.Indexed);
        }

        WriteAt(_totalAt, (uint)_pictures.Indexed);
        _file.Position = end;
    }

    /// <summary>Ends the piece: the first has an index of its own, for old readers.</summary>
    private void EndPiece()
    {
        if (_pieces > 1)
        {
            return;
        }

        long movie = HeaderBytes - 4;

        WriteBlock(block =>
        {
            Name(block, "idx1");
            block.Write(_firstPiece.Count * 16);

            foreach ((string id, long at, int bytes) in _firstPiece)
            {
                Name(block, id);
                block.Write(KeyFrame);
                block.Write((uint)(at - movie));
                block.Write(bytes);
            }
        });

        long end = _file.Position;
        WriteAt(4, (uint)(end - ChunkHeader));
        _file.Position = end;
        _whole = end;
    }

    private void BeginPiece()
    {
        _pieces++;
        _piece = _file.Position;

        WriteBlock(static block =>
        {
            Name(block, "RIFF");
            block.Write(PieceHeader - ChunkHeader);
            Name(block, "AVIX");
            Name(block, "LIST");
            block.Write(4);
            Name(block, "movi");
        });
    }

    /// <summary>The first piece up to its first chunk: avih, two strl, odml, and the head of movi.</summary>
    private int HeaderBytes => 12 + 12 + 64 + StreamBytes(40) + StreamBytes(16) + 12 + 256 + 12;

    private int StreamBytes(int format) => 12 + 64 + ChunkHeader + format + ChunkHeader + 24 + (_mostParts * 16);

    /// <summary>Writes it for a movie of nothing yet, and keeps where its counts are.</summary>
    private void WriteFront(int size)
    {
        int bytes = (int)PictureBytes(_width, _height);
        int perSecond = (int)Math.Min(int.MaxValue, (bytes * _frameRate) + (_soundRate * SoundFrameBytes));

        WriteBlock(
            block =>
            {
                Name(block, "RIFF");
                block.Write(size - ChunkHeader);
                Name(block, "AVI ");
                Name(block, "LIST");
                block.Write(size - 12 - 12 - ChunkHeader);
                Name(block, "hdrl");

                Name(block, "avih");
                block.Write(56);
                block.Write((int)Math.Round(1_000_000d / _frameRate));
                block.Write(perSecond);
                block.Write(0);
                block.Write(Flags);
                _firstPicturesAt = block.BaseStream.Position;
                block.Write(0);
                block.Write(0);
                block.Write(2);
                block.Write(bytes);
                block.Write(_width);
                block.Write(_height);
                block.Write(0L);
                block.Write(0L);

                // `BITMAPINFOHEADER`: 24 bits, `BI_RGB`.
                Stream(block, "vids", "DIB ", _rate.Rate, _rate.Scale, _pictures, bytes, sampleBytes: 0, 40, format =>
                {
                    format.Write(40);
                    format.Write(_width);
                    format.Write(_height);
                    format.Write((short)1);
                    format.Write((short)24);
                    format.Write(0);
                    format.Write(bytes);
                    format.Write(0L);
                    format.Write(0L);
                });

                // `PCMWAVEFORMAT`.
                Stream(block, "auds", "\0\0\0\0", _soundRate * SoundFrameBytes, SoundFrameBytes, _sound, _soundRate * SoundFrameBytes, SoundFrameBytes, 16, format =>
                {
                    format.Write((short)1);
                    format.Write((short)Channels);
                    format.Write(_soundRate);
                    format.Write(_soundRate * SoundFrameBytes);
                    format.Write((short)SoundFrameBytes);
                    format.Write((short)16);
                });

                Name(block, "LIST");
                block.Write(4 + 256);
                Name(block, "odml");
                Name(block, "dmlh");
                block.Write(248);
                _totalAt = block.BaseStream.Position;
                block.Write(new byte[248]);

                Name(block, "LIST");
                block.Write(4);
                Name(block, "movi");
            });
    }

    private void Stream(
        BinaryWriter block, string type, string handler, int rate, int scale, Track track, int largest, int sampleBytes, int formatBytes, Action<BinaryWriter> format)
    {
        Name(block, "LIST");
        block.Write(StreamBytes(formatBytes) - ChunkHeader);
        Name(block, "strl");

        Name(block, "strh");
        block.Write(56);
        Name(block, type);
        Name(block, handler);
        block.Write(0);
        block.Write(0);
        block.Write(0);
        block.Write(scale);
        block.Write(rate);
        block.Write(0);
        track.LengthAt = block.BaseStream.Position;
        block.Write(0);
        block.Write(largest);
        block.Write(-1);
        block.Write(sampleBytes);
        block.Write(0);
        block.Write((short)(sampleBytes == 0 ? _width : 0));
        block.Write((short)(sampleBytes == 0 ? _height : 0));

        Name(block, "strf");
        block.Write(formatBytes);
        format(block);

        Name(block, "indx");
        block.Write(24 + (_mostParts * 16));
        block.Write((short)4);
        block.Write((short)0);
        track.CountAt = block.BaseStream.Position;
        block.Write(0);
        Name(block, track.Id);
        block.Write(0L);
        block.Write(0);
        block.Write(new byte[_mostParts * 16]);
    }

    private void WriteBlock(Action<BinaryWriter> write)
    {
        using MemoryStream made = new();
        using BinaryWriter block = new(made);
        write(block);
        block.Flush();
        _file.Write(made.GetBuffer(), 0, (int)made.Length);
    }

    private void WriteAt(long at, uint value)
    {
        _file.Position = at;
        _file.Write(BitConverter.GetBytes(value));
    }

    private static void Name(BinaryWriter block, string four) => block.Write(Encoding.ASCII.GetBytes(four));

    /// <summary>A rate as the whole numbers the file holds: 60 is 60 over 1, and 59.94 is NTSC's 60,000 over 1,001, which it is a millionth from.</summary>
    /// <remarks>A millionth is 8 ms over the longest movie there is here, so the sound, which goes by the rate asked for, stays with its picture.</remarks>
    private static (int Rate, int Scale) Ratio(double frameRate)
    {
        const int Thousand = 1000, Ntsc = 1001;
        double whole = Math.Round(frameRate * Ntsc / Thousand);

        if (whole is > 0d and < int.MaxValue / Thousand && !double.IsInteger(frameRate) && Math.Abs((whole * Thousand / Ntsc / frameRate) - 1d) < 0.0000015)
        {
            return ((int)whole * Thousand, Ntsc);
        }

        const int Parts = 1_000_000;
        long rate = (long)Math.Round(frameRate * Parts), by = Parts;
        long shared = (long)System.Numerics.BigInteger.GreatestCommonDivisor(rate, by);
        (rate, by) = (rate / shared, by / shared);

        // A rate too fine to say in millionths, past 2,147 a second: to the nearest whole one.
        return rate > int.MaxValue ? ((int)Math.Round(frameRate), 1) : ((int)rate, (int)by);
    }
}
