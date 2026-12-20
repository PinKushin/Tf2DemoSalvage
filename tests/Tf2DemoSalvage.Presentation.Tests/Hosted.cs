using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A synthetic demo built as a timeline AND played on a host (D283 group G): the presenters read what the host recorded,
/// and the frame still names the timeline for what has not moved yet.
/// </summary>
internal static class Hosted
{
    private static readonly ConditionalWeakTable<DemoTimeline, DemoHost> PlayedBy = [];

    /// <summary>The demo's timeline, with a host that played the same bytes kept beside it.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <returns>The timeline.</returns>
    public static DemoTimeline Build(byte[] demo)
    {
        DemoTimeline timeline = DemoTimeline.Build(demo);
        PlayedBy.Add(timeline, SyntheticEffects.Played(demo));
        return timeline;
    }

    /// <summary>The host that played the bytes <paramref name="timeline"/> was built from; null for one built elsewhere.</summary>
    /// <param name="timeline">A timeline from <see cref="Build"/>.</param>
    /// <returns>The host.</returns>
    public static DemoHost? Host(DemoTimeline timeline) => PlayedBy.TryGetValue(timeline, out DemoHost? host) ? host : null;

    /// <summary>The temp entities <see cref="Host"/> fired; null for a timeline built elsewhere.</summary>
    /// <param name="timeline">A timeline from <see cref="Build"/>.</param>
    /// <returns>The host's feeds.</returns>
    public static EffectFeeds? Fired(DemoTimeline timeline) => Host(timeline)?.Effects;
}
