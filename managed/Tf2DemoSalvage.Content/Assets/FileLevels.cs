using System;
using System.Collections;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Content.Assets;

/// <summary>A texture's levels as its file has them: read when something asks for them, and not kept (B968).</summary>
/// <remarks>
/// A map names thousands of textures and the device takes them one at a time, so holding every file from its read to its
/// upload was the peak of a load. What a load decides by — size, flags, format — is the header's and stays in the
/// <see cref="VtfTexture"/>. What was read last is reached weakly, so asking level by level reads the file once.
/// </remarks>
/// <param name="count">How many levels there are, known from the header.</param>
/// <param name="read">Reads the file again and gives its levels.</param>
internal sealed class FileLevels(int count, Func<Func<int, byte[]>?, IReadOnlyList<ReadOnlyMemory<byte>>> read)
    : IReadOnlyList<ReadOnlyMemory<byte>>
{
    private readonly WeakReference<IReadOnlyList<ReadOnlyMemory<byte>>?> _last = new(null);

    /// <summary>The same levels with nothing read, to take the place of these once the device has them (B1262).</summary>
    /// <returns>A new one.</returns>
    public FileLevels Unread() => new(count, read);

    /// <inheritdoc/>
    public int Count => count;

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> this[int index] => Read(null)[index];

    /// <summary>The levels, held by whoever holds the answer.</summary>
    /// <param name="into">Gives the array the file is read into, as <see cref="FileReader"/>; null for a new one.</param>
    /// <returns>Them, largest first.</returns>
    public IReadOnlyList<ReadOnlyMemory<byte>> Read(Func<int, byte[]>? into)
    {
        // Into the caller's own array, so never remembered: the caller writes over it.
        if (into is not null)
        {
            return read(into);
        }

        if (_last.TryGetTarget(out IReadOnlyList<ReadOnlyMemory<byte>>? held))
        {
            return held;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> levels = read(null);
        _last.SetTarget(levels);

        return levels;
    }

    /// <inheritdoc/>
    public IEnumerator<ReadOnlyMemory<byte>> GetEnumerator() => Read(null).GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
