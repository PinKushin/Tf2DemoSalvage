using System;
using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene;

/// <summary>
/// Append-only storage behind a published list, handed out as views of a fixed count (B933 round 8): a copy of the
/// whole list per append made 1,390 late model loads quadratic, 2.8 GB of the opening's allocation per 20 s.
/// </summary>
/// <remarks>
/// **Safe for a reader on another thread without a lock**: a view reads only below its own count, and an append writes
/// only at or past the newest view's count, into the same array or a larger copy. One writer at a time (the caller's lock).
/// </remarks>
/// <typeparam name="T">The entry.</typeparam>
internal sealed class Appended<T>
{
    private T[] _items;

    private int _count;

    private Appended(IReadOnlyList<T> published)
    {
        _items = [.. published];
        _count = _items.Length;
        View = published;
    }

    /// <summary>The newest view handed out.</summary>
    public IReadOnlyList<T> View { get; private set; }

    /// <summary>The published list with the table's entries past it appended; the same list when the table has none.</summary>
    /// <param name="store">The storage, made on the first append and remade when the list was published by anything else.</param>
    /// <param name="published">The list as published now.</param>
    /// <param name="table">The source, which only grows, whose first entries are the published list's.</param>
    /// <returns>The list to publish.</returns>
    public static IReadOnlyList<T> Grow(ref Appended<T>? store, IReadOnlyList<T> published, IReadOnlyList<T> table)
    {
        if (table.Count <= published.Count)
        {
            return published;
        }

        if (store is null || !ReferenceEquals(store.View, published))
        {
            store = new Appended<T>(published);
        }

        return store.Append(table);
    }

    private IReadOnlyList<T> Append(IReadOnlyList<T> table)
    {
        if (table.Count > _items.Length)
        {
            T[] larger = new T[Math.Max(table.Count, _items.Length * 2)];
            Array.Copy(_items, larger, _count);
            _items = larger;
        }

        for (int index = _count; index < table.Count; index++)
        {
            _items[index] = table[index];
        }

        _count = table.Count;
        View = new ArraySegment<T>(_items, 0, _count);

        return View;
    }
}
