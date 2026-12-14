using System.Collections.Generic;

namespace Tf2DemoSalvage.Scene.Tests;

/// <summary>The late model load's published material lists, appended rather than copied (B933 round 8).</summary>
public sealed class AppendedTests
{
    /// <summary>A view handed out stays the list it was, its count included, through appends past it and a resize.</summary>
    [Test]
    public void Grow_PastAnEarlierView_LeavesThatViewAsItWas()
    {
        Appended<int>? store = null;
        List<int> table = [1, 2];
        IReadOnlyList<int> published = [1, 2];

        table.Add(3);
        IReadOnlyList<int> first = Appended<int>.Grow(ref store, published, table);
        table.AddRange([4, 5, 6, 7, 8, 9]);
        IReadOnlyList<int> second = Appended<int>.Grow(ref store, first, table);

        first.ShouldBe([1, 2, 3]);
        second.ShouldBe([1, 2, 3, 4, 5, 6, 7, 8, 9]);
    }

    /// <summary>A table with nothing past the published list hands the same list back, with nothing made.</summary>
    [Test]
    public void Grow_WithNothingNew_ReturnsThePublishedList()
    {
        Appended<int>? store = null;
        IReadOnlyList<int> published = [1, 2];

        Appended<int>.Grow(ref store, published, [1, 2]).ShouldBeSameAs(published);
        store.ShouldBeNull();
    }

    /// <summary>A list published by anything else since is the one appended to, not the storage's older one.</summary>
    [Test]
    public void Grow_AfterTheListWasPublishedElsewhere_AppendsToThatList()
    {
        Appended<int>? store = null;
        Appended<int>.Grow(ref store, [1], [1, 2]);
        IReadOnlyList<int> elsewhere = [7, 8];

        Appended<int>.Grow(ref store, elsewhere, [1, 2, 3]).ShouldBe([7, 8, 3]);
    }
}
