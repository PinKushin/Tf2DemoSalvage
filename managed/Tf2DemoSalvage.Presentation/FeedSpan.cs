using System;
using System.Collections.Generic;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Presentation;

/// <summary>Where a frame's new entries begin in a list a host only adds to.</summary>
/// <remarks>
/// **By tick alone a second frame of one tick was lost**: above the tick rate the host runs several frames at one tick, each
/// stamping what it makes with that tick, and the frame before had already heard "through" it. So the entries heard are
/// counted too.
/// </remarks>
internal static class FeedSpan
{
    /// <summary>The first entry neither at or before <paramref name="after"/> nor among the first <paramref name="known"/>.</summary>
    /// <param name="feed">The list, in tick order.</param>
    /// <param name="after">The last tick heard.</param>
    /// <param name="known">How many entries were heard, or <see cref="int.MaxValue"/> to go by the tick alone.</param>
    /// <param name="tickOf">An entry's tick; one without counts as heard.</param>
    /// <typeparam name="T">What the list holds.</typeparam>
    /// <returns>Its index, or the count with none.</returns>
    public static int Start<T>(IReadOnlyList<T> feed, int after, int known, Func<T, int?> tickOf)
    {
        // From the end: a played frame's entries are the list's last.
        int start = feed.Count;
        while (start > 0 && tickOf(feed[start - 1]) > after)
        {
            start--;
        }

        return Math.Min(start, known);
    }
}

/// <summary>How many of a host's made sounds were heard, list by list (<see cref="FeedSpan"/>).</summary>
/// <param name="Blasts">Of <see cref="HostReads.Blasts"/>.</param>
/// <param name="Mediguns">Of <see cref="HostReads.Mediguns"/>.</param>
/// <param name="Corpses">Of <see cref="HostReads.Corpses"/>.</param>
/// <param name="Made">Of <see cref="HostReads.Made"/>.</param>
internal readonly record struct HeardCounts(int Blasts, int Mediguns, int Corpses, int Made)
{
    /// <summary>None counted: the ticks alone say what was heard.</summary>
    public static HeardCounts ByTick { get; } = new(int.MaxValue, int.MaxValue, int.MaxValue, int.MaxValue);

    /// <summary>What a host has made through a tick.</summary>
    /// <param name="host">Its reads.</param>
    /// <param name="through">The last tick heard.</param>
    /// <returns>The counts.</returns>
    public static HeardCounts Of(HostReads host, int through) => new(
        FeedSpan.Start(host.Blasts, through, int.MaxValue, static blast => blast.FrameTick),
        FeedSpan.Start(host.Mediguns ?? [], through, int.MaxValue, static act => act.Tick),
        FeedSpan.Start(host.Corpses ?? [], through, int.MaxValue, static corpse => corpse.BuiltTick),
        FeedSpan.Start(host.Made ?? [], through, int.MaxValue, static sound => sound.Tick));
}
