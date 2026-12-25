using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace Tf2DemoSalvage.Audio;

/// <summary>A 16-bit PCM WAV written as it is recorded, as `startmovie` writes its sound (finding 122).</summary>
/// <remarks>
/// The header goes out first with its two sizes 0 (`FUN_180055e20`) and they are filled in at the end, so a recording cut off
/// keeps its samples behind a header that says none, which TF2's `movie_fixwave` repairs.
/// </remarks>
public sealed class WaveWriter : IDisposable
{
    private const int HeaderBytes = 44;

    private readonly Stream _file;
    private readonly bool _leaveOpen;
    private long _samples;
    private bool _disposed;

    /// <summary>Writes the header.</summary>
    /// <param name="file">Where to, at its start; it must seek, for the sizes.</param>
    /// <param name="sampleRate">Frames a second; the engine's is 44,100.</param>
    /// <param name="channels">Samples a frame.</param>
    /// <param name="leaveOpen">Whether the caller closes <paramref name="file"/>.</param>
    public WaveWriter(Stream file, int sampleRate, int channels, bool leaveOpen = false)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        _file = file;
        _leaveOpen = leaveOpen;

        Span<byte> header = stackalloc byte[HeaderBytes];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header[4..], 0);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(header[20..], (short)WaveFormat.Pcm);
        BinaryPrimitives.WriteInt16LittleEndian(header[22..], (short)channels);
        BinaryPrimitives.WriteInt32LittleEndian(header[24..], sampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header[28..], sampleRate * channels * sizeof(short));
        BinaryPrimitives.WriteInt16LittleEndian(header[32..], (short)(channels * sizeof(short)));
        BinaryPrimitives.WriteInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(header[40..], 0);
        _file.Write(header);
    }

    /// <summary>Adds samples, the channels of each frame in turn.</summary>
    /// <param name="samples">The samples.</param>
    public void Write(ReadOnlySpan<short> samples)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        // The file is little-endian, and so is every machine this runs on.
        _file.Write(MemoryMarshal.AsBytes(samples));
        _samples += samples.Length;
    }

    /// <summary>Fills in the sizes and closes the file.</summary>
    /// <remarks>Past 4 GB, about six hours of stereo, the sizes cannot be said in a WAV and stay at the most they can say.</remarks>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        uint data = (uint)Math.Min(_samples * sizeof(short), uint.MaxValue - HeaderBytes);
        Span<byte> size = stackalloc byte[sizeof(uint)];
        BinaryPrimitives.WriteUInt32LittleEndian(size, data + HeaderBytes - 8);
        _file.Position = 4;
        _file.Write(size);
        BinaryPrimitives.WriteUInt32LittleEndian(size, data);
        _file.Position = 40;
        _file.Write(size);
        _file.Seek(0, SeekOrigin.End);

        if (_leaveOpen)
        {
            _file.Flush();
        }
        else
        {
            _file.Dispose();
        }
    }
}
