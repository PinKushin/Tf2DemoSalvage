using System;
using System.Collections;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene;

/// <summary>Every packed model's vertices as the device takes them, made as they are read (B968).</summary>
/// <remarks>
/// A packed vertex is a corner of a model the set already keeps, beside the corner it blends toward. Written out, f12's
/// models were 1.3 GB of them from the precache to the first frame, read once by the upload. This keeps which corner each
/// one is.
/// </remarks>
internal sealed class PackedVertices : IReadOnlyList<WorldVertex>
{
    private readonly List<Run> _runs = [];

    /// <summary>The run read last: an upload reads in order.</summary>
    private int _last;

    /// <inheritdoc/>
    public int Count { get; private set; }

    /// <summary>One baked frame of one model.</summary>
    private readonly record struct Run(
        int Start, IReadOnlyList<PropVertex> Corners, IReadOnlyList<PropVertex> Onward, IReadOnlyList<int> Order, int From, int Count);

    /// <summary>Adds one baked frame of a model.</summary>
    /// <param name="corners">The frame's corners.</param>
    /// <param name="onward">The frame it blends toward; a corner it has not blends to itself.</param>
    /// <param name="order">Which corner each packed vertex is.</param>
    /// <param name="from">Where in <paramref name="order"/> this frame starts.</param>
    /// <param name="count">How many vertices it packs.</param>
    public void Add(IReadOnlyList<PropVertex> corners, IReadOnlyList<PropVertex> onward, IReadOnlyList<int> order, int from, int count)
    {
        if (count > 0)
        {
            _runs.Add(new Run(Count, corners, onward, order, from, count));
            Count += count;
        }
    }

    /// <summary>Lets go of every vertex.</summary>
    public void Clear()
    {
        _runs.Clear();
        _last = 0;
        Count = 0;
    }

    /// <inheritdoc/>
    public WorldVertex this[int index]
    {
        get
        {
            ArgumentOutOfRangeException.ThrowIfNegative(index);
            ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(index, Count);

            // Its own copy, so a reader on another thread can only cost a search.
            int at = _last;

            if (at >= _runs.Count || index < _runs[at].Start || index >= _runs[at].Start + _runs[at].Count)
            {
                _last = at = Holding(index);
            }

            return Vertex(_runs[at], index - _runs[at].Start);
        }
    }

    /// <summary>The run holding a vertex: the last that starts at or before it.</summary>
    private int Holding(int index)
    {
        int low = 0;
        int high = _runs.Count - 1;

        while (low < high)
        {
            int middle = (low + high + 1) / 2;

            (low, high) = _runs[middle].Start <= index ? (middle, high) : (low, middle - 1);
        }

        return low;
    }

    private static WorldVertex Vertex(Run run, int at)
    {
        int index = run.Order[run.From + at];
        PropVertex corner = run.Corners[index];

        return EntityModelSet.Packed(corner, index < run.Onward.Count ? run.Onward[index] : corner);
    }

    /// <inheritdoc/>
    public IEnumerator<WorldVertex> GetEnumerator()
    {
        foreach (Run run in _runs)
        {
            for (int at = 0; at < run.Count; at++)
            {
                yield return Vertex(run, at);
            }
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
