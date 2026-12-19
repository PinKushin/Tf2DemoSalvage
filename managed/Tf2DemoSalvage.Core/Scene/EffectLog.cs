using System;
using System.Collections;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// What a host's temp entities made, in fire order, kept whole so a seek back still finds it (D283 group G): appended as
/// the host fires, read by index.
/// </summary>
/// <typeparam name="T">What is kept.</typeparam>
/// <remarks>
/// **A checkpoint copies only the last part.** Every full chunk is a <see cref="ReadOnlyMemory{T}"/>, which
/// <c>StateCopy</c> shares rather than copies, so a host checkpointed late in a match holds a list of references and
/// at most one chunk of its own, rather than a copy of every bullet before it. The cost of that: a host's digest does
/// not read the full chunks' contents.
/// </remarks>
public sealed class EffectLog<T> : IReadOnlyList<T>
{
    private const int ChunkSize = 64;

    private readonly List<ReadOnlyMemory<T>> _full = [];
    private readonly List<T> _tail = [];

    /// <inheritdoc />
    public int Count => (_full.Count * ChunkSize) + _tail.Count;

    /// <inheritdoc />
    public T this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);
            int chunk = index / ChunkSize;
            return chunk < _full.Count ? _full[chunk].Span[index % ChunkSize] : _tail[index % ChunkSize];
        }
    }

    /// <summary>Appends one.</summary>
    /// <param name="item">What was made.</param>
    public void Add(T item)
    {
        _tail.Add(item);
        if (_tail.Count == ChunkSize)
        {
            _full.Add(_tail.ToArray());
            _tail.Clear();
        }
    }

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator()
    {
        for (int at = 0; at < Count; at++)
        {
            yield return this[at];
        }
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
