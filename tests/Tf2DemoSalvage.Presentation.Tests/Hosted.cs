using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>
/// A synthetic demo built as a timeline AND played on a host (D283 group G): the presenters read the host's fired temp
/// entities, and the frame still names the timeline for what has not moved yet.
/// </summary>
internal static class Hosted
{
    private static readonly ConditionalWeakTable<DemoTimeline, EffectFeeds> FiredBy = [];

    /// <summary>The demo's timeline, with what a host fires playing the same bytes kept beside it.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <returns>The timeline.</returns>
    public static DemoTimeline Build(byte[] demo)
    {
        DemoTimeline timeline = DemoTimeline.Build(demo);
        FiredBy.Add(timeline, SyntheticEffects.Fired(demo));
        return timeline;
    }

    /// <summary>What a host fired playing the bytes <paramref name="timeline"/> was built from; null for one built elsewhere.</summary>
    /// <param name="timeline">A timeline from <see cref="Build"/>.</param>
    /// <returns>The host's feeds.</returns>
    public static EffectFeeds? Fired(DemoTimeline timeline) => FiredBy.TryGetValue(timeline, out EffectFeeds? fired) ? fired : null;
}
