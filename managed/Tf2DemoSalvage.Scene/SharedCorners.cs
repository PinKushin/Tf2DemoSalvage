using System;
using System.Collections;
using System.Collections.Generic;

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
    private readonly Dictionary<int, int> _made = [];

    /// <inheritdoc/>
    public int Count => _indices.Count;

    /// <summary>How many vertices are kept.</summary>
    public int Kept => _vertices.Count;

    /// <inheritdoc/>
    public PropVertex this[int index] => _vertices[_indices[index]];

    /// <summary>Adds a corner, making its vertex only where this mesh has not made it.</summary>
    /// <param name="vertex">The vertex, by its number in the mesh.</param>
    /// <param name="make">Makes it.</param>
    public void Add(int vertex, Func<PropVertex> make)
    {
        ArgumentNullException.ThrowIfNull(make);

        if (!_made.TryGetValue(vertex, out int at))
        {
            _made[vertex] = at = _vertices.Count;
            _vertices.Add(make());
        }

        _indices.Add(at);
    }

    /// <summary>Ends a mesh: the next one's vertices are its own, whatever their numbers.</summary>
    public void NextMesh() => _made.Clear();

    /// <summary>Ends the last mesh and lets go of what only adding needed.</summary>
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
