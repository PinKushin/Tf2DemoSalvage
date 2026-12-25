using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;

namespace Tf2DemoSalvage.Render;

/// <summary>Writes a TGA as `startmovie` does: uncompressed, 24 bits a pixel, blue first, the top row first.</summary>
/// <remarks>
/// The engine's header (`engine.dll` x64 build 1007, FUN_180248640; finding 122): 18 bytes, image type 2, no name, no palette, and 0x20,
/// which says the first row is the top one. Most writers put the bottom row first, so an editor that ignores that byte shows it
/// upside down, TF2's own as much as this.
/// </remarks>
public static class TgaWriter
{
    private const int HeaderBytes = 18;

    /// <summary>Writes a picture.</summary>
    /// <param name="file">Where to.</param>
    /// <param name="width">Width in pixels, at most 65,535.</param>
    /// <param name="height">Height in pixels, at most 65,535.</param>
    /// <param name="bgra">Four bytes a pixel, blue first, the top row first; the fourth is dropped.</param>
    /// <param name="stride">Bytes from one row to the next, which a graphics driver pads.</param>
    public static void Write(Stream file, int width, int height, ReadOnlySpan<byte> bgra, int stride)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(width, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(height, ushort.MaxValue);
        ArgumentOutOfRangeException.ThrowIfLessThan(stride, width * 4);
        ArgumentOutOfRangeException.ThrowIfLessThan(bgra.Length, ((long)stride * (height - 1)) + (width * 4));

        // Rented: a movie writes sixty of these a second, 6 MB each at 1080p.
        int size = HeaderBytes + (width * height * 3);
        byte[] picture = ArrayPool<byte>.Shared.Rent(size);
        picture.AsSpan(0, HeaderBytes).Clear();
        picture[2] = 2;
        BinaryPrimitives.WriteUInt16LittleEndian(picture.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(picture.AsSpan(14), (ushort)height);
        picture[16] = 24;
        picture[17] = 0x20;

        int to = HeaderBytes;

        for (int y = 0; y < height; y++)
        {
            ReadOnlySpan<byte> row = bgra.Slice(y * stride, width * 4);

            for (int x = 0; x < row.Length; x += 4)
            {
                picture[to++] = row[x];
                picture[to++] = row[x + 1];
                picture[to++] = row[x + 2];
            }
        }

        try
        {
            file.Write(picture, 0, size);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(picture);
        }
    }
}
