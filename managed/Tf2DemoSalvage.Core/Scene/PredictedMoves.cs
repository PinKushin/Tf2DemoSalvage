using System;
using System.Collections;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>
/// The outstanding commands' moves, each made as it is asked for and once: `RunCommand` runs a command's move and then his weapons
/// (`prediction.cpp:925-961`), so the next move starts from what they left (B947).
/// </summary>
/// <param name="next">Makes the move of the command at an index, in order from 0; null past the last, or where it declines one.</param>
public sealed class PredictedMoves(Func<int, PredictedCommand?> next) : IReadOnlyList<PredictedCommand>
{
    private readonly List<PredictedCommand> _made = [];
    private bool _ended;

    /// <summary>How many there are, which makes the rest of them.</summary>
    public int Count
    {
        get
        {
            _ = Reaches(int.MaxValue);
            return _made.Count;
        }
    }

    /// <inheritdoc/>
    public PredictedCommand this[int index] => Reaches(index) ? _made[index] : throw new ArgumentOutOfRangeException(nameof(index));

    /// <summary>Whether there is a move at an index, made now where it was not.</summary>
    /// <param name="index">The index.</param>
    /// <returns>Whether there is.</returns>
    public bool Reaches(int index)
    {
        while (!_ended && _made.Count <= index)
        {
            if (next(_made.Count) is { } made)
            {
                _made.Add(made);
            }
            else
            {
                _ended = true;
            }
        }

        return index < _made.Count;
    }

    /// <inheritdoc/>
    public IEnumerator<PredictedCommand> GetEnumerator()
    {
        for (int index = 0; Reaches(index); index++)
        {
            yield return _made[index];
        }
    }

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
