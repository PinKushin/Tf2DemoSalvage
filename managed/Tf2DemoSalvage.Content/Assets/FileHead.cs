using System;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>Reads a file's bytes again (B968).</summary>
/// <param name="into">
/// Gives an array of at least this many bytes to read into, the caller's to use again once it is done with the answer; null
/// for a new one. A file that is unpacked rather than read has its own.
/// </param>
/// <returns>The bytes.</returns>
public delegate ReadOnlyMemory<byte> FileReader(Func<int, byte[]>? into);

/// <summary>The start of a file, and how long the whole of it is (B968).</summary>
/// <param name="Bytes">Its first bytes: all of them, for a file no longer than was asked for.</param>
/// <param name="Length">The file's own length.</param>
public readonly record struct FileHead(ReadOnlyMemory<byte> Bytes, long Length)
{
    /// <summary>A file read whole.</summary>
    /// <param name="file">Its bytes.</param>
    /// <returns>The head, which is all of it.</returns>
    public static FileHead Whole(ReadOnlyMemory<byte> file) => new(file, file.Length);
}
