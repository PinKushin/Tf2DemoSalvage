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
internal sealed class FileLevels(int count, Func<IReadOnlyList<ReadOnlyMemory<byte>>> read) : IReadOnlyList<ReadOnlyMemory<byte>>
{
    private readonly WeakReference<IReadOnlyList<ReadOnlyMemory<byte>>?> _last = new(null);

    /// <inheritdoc/>
    public int Count => count;

    /// <inheritdoc/>
    public ReadOnlyMemory<byte> this[int index] => Read()[index];

    /// <summary>The levels, held by whoever holds the answer.</summary>
    /// <returns>Them, largest first.</returns>
    public IReadOnlyList<ReadOnlyMemory<byte>> Read()
    {
        if (_last.TryGetTarget(out IReadOnlyList<ReadOnlyMemory<byte>>? held))
        {
            return held;
        }

        IReadOnlyList<ReadOnlyMemory<byte>> levels = read();
        _last.SetTarget(levels);

        return levels;
    }

    /// <inheritdoc/>
    public IEnumerator<ReadOnlyMemory<byte>> GetEnumerator() => Read().GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
