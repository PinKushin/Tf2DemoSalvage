using System;

namespace Tf2DemoSalvage.Content.Assets;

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
