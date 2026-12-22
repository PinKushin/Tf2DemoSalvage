using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace Tf2DemoSalvage.Scene;

/// <summary>A triangle list that keeps each vertex once and an index a corner, and reads as the corners (B968).</summary>
/// <remarks>
/// **As the file and the engine have it**: a `.vvd` holds each vertex once and the `.vtx` indexes it
/// (<c>OptimizedModel::StripGroupHeader_t</c>, <c>optimize.h</c>). Written out a corner at a time, f12's 1,231 models were
/// 10.35 million vertices of 128 bytes, 1.3 GB kept for the life of the map.
/// </remarks>
/// <param name="corners">How many corners will be added, at most.</param>
internal sealed class SharedCorners(int corners) : IReadOnlyList<PropVertex>
{
    private readonly List<PropVertex> _vertices = [];
    private readonly List<int> _indices = new(corners);
    private readonly Dictionary<(int Group, int Vertex), int> _made = [];

    /// <inheritdoc/>
    public int Count => _indices.Count;

    /// <summary>How many vertices are kept.</summary>
    public int Kept => _vertices.Count;

    /// <inheritdoc/>
    public PropVertex this[int index] => _vertices[_indices[index]];

    /// <summary>Which vertex a corner is.</summary>
    /// <param name="corner">The corner.</param>
    /// <returns>Its number, below <see cref="Kept"/>.</returns>
    public int VertexOf(int corner) => _indices[corner];

    /// <summary>Whether another list's corners are the same vertices, number for number, as every frame's of a model are.</summary>
    /// <param name="other">The other.</param>
    /// <returns>True when they are.</returns>
    public bool SharesAlike(SharedCorners other)
    {
        ArgumentNullException.ThrowIfNull(other);

        return ReferenceEquals(this, other) || _indices.SequenceEqual(other._indices);
    }

    /// <summary>Adds a corner, making its vertex only where its strip group has not made it.</summary>
    /// <param name="group">The strip group, whose vertices are its own: a baked colour is one of these's (<see cref="Content.Assets.StudioCorner"/>).</param>
    /// <param name="vertex">The vertex, by its number in the group.</param>
    /// <param name="make">Makes it.</param>
    public void Add(int group, int vertex, Func<PropVertex> make)
    {
        ArgumentNullException.ThrowIfNull(make);

        if (!_made.TryGetValue((group, vertex), out int at))
        {
            _made[(group, vertex)] = at = _vertices.Count;
            _vertices.Add(make());
        }

        _indices.Add(at);
    }

    /// <summary>Lets go of what only adding needed.</summary>
    public void Finish()
    {
        _made.Clear();
        _made.TrimExcess();
        _vertices.TrimExcess();
        _indices.TrimExcess();
    }

    /// <inheritdoc/>
    public IEnumerator<PropVertex> GetEnumerator()
    {
        foreach (int index in _indices)
        {
            yield return _vertices[index];
        }
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
