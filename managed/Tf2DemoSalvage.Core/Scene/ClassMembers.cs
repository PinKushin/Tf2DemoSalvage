using System.Collections;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Core.Scene;

/// <summary>The live entities of one class, as <see cref="EntityStateTable.OfClass"/> answers.</summary>
/// <remarks>
/// **A struct walked by a struct, and its own <see cref="FirstOrDefault"/>**: the host asks dozens of times a packet for an
/// entity there is one of, and the query it was cost several objects each. The client reads a pointer (`g_TF_PR`,
/// `TFGameRules()`).
/// </remarks>
public readonly record struct ClassMembers : IEnumerable<EntityState>
{
    private readonly List<int>? _ids;
    private readonly Dictionary<int, Dictionary<int, EntityState>> _byClass;

    /// <summary>The members of the classes of one name.</summary>
    /// <param name="ids">The class ids of that name, or null for none.</param>
    /// <param name="byClass">Each class id's live entities by index.</param>
    internal ClassMembers(List<int>? ids, Dictionary<int, Dictionary<int, EntityState>> byClass)
    {
        _ids = ids;
        _byClass = byClass;
    }

    /// <summary>The first entity, or null for none.</summary>
    /// <returns>The entity.</returns>
    public EntityState? FirstOrDefault()
    {
        Enumerator members = GetEnumerator();
        return members.MoveNext() ? members.Current : null;
    }

    /// <summary>Whether there is one.</summary>
    /// <returns>Whether there is one.</returns>
    public bool Any() => FirstOrDefault() is not null;

    /// <summary>How many there are.</summary>
    /// <returns>The number.</returns>
    public int Count()
    {
        int count = 0;
        for (int at = 0; at < _ids?.Count; at++)
        {
            count += _byClass.TryGetValue(_ids[at], out Dictionary<int, EntityState>? members) ? members.Count : 0;
        }

        return count;
    }

    /// <summary>Walks them.</summary>
    /// <returns>The walk.</returns>
    public Enumerator GetEnumerator() => new(this);

    /// <inheritdoc/>
    IEnumerator<EntityState> IEnumerable<EntityState>.GetEnumerator() => GetEnumerator();

    /// <inheritdoc/>
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>A walk over each class id's entities in turn.</summary>
    public struct Enumerator : IEnumerator<EntityState>
    {
        private readonly ClassMembers _of;
        private int _next;
        private Dictionary<int, EntityState>.ValueCollection.Enumerator _members;
        private bool _started;

        internal Enumerator(ClassMembers of) => _of = of;

        /// <inheritdoc/>
        public readonly EntityState Current => _members.Current;

        /// <inheritdoc/>
        readonly object IEnumerator.Current => Current;

        /// <inheritdoc/>
        public bool MoveNext()
        {
            while (true)
            {
                if (_started && _members.MoveNext())
                {
                    return true;
                }

                if (_of._ids is not { } ids || _next >= ids.Count)
                {
                    return false;
                }

                _started = _of._byClass.TryGetValue(ids[_next++], out Dictionary<int, EntityState>? members);
                if (_started)
                {
                    _members = members!.Values.GetEnumerator();
                }
            }
        }

        /// <inheritdoc/>
        public void Reset()
        {
            _next = 0;
            _started = false;
        }

        /// <inheritdoc/>
        public readonly void Dispose()
        {
            // Nothing is held: the dictionary's own enumerator holds nothing either.
        }
    }
}
