using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Content.Assets;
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

    private static readonly ConditionalWeakTable<DemoTimeline, byte[]> BuiltFrom = [];

    /// <summary>The demo's timeline, with a host that played the same bytes kept beside it.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <returns>The timeline.</returns>
    public static DemoTimeline Build(byte[] demo)
    {
        DemoTimeline timeline = DemoTimeline.Build(demo);
        PlayedBy.Add(timeline, SyntheticEffects.Played(demo));
        BuiltFrom.Add(timeline, demo);
        return timeline;
    }

    /// <summary>
    /// A host that has played <paramref name="demo"/> up to <paramref name="tick"/>, or to its end where that comes first: one
    /// frame at least, so the signon is read.
    /// </summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="tick">The playback tick to stop at.</param>
    /// <returns>The host.</returns>
    public static DemoHost At(byte[] demo, int tick) => new Walk(demo).To(tick);

    /// <summary>The bytes <paramref name="timeline"/> was built from by <see cref="Build"/>; null for one built elsewhere.</summary>
    /// <param name="timeline">The timeline.</param>
    /// <returns>The bytes.</returns>
    public static byte[]? DemoOf(DemoTimeline timeline) => BuiltFrom.TryGetValue(timeline, out byte[]? demo) ? demo : null;

    /// <summary>The host that played the bytes <paramref name="timeline"/> was built from; null for one built elsewhere.</summary>
    /// <param name="timeline">A timeline from <see cref="Build"/>.</param>
    /// <returns>The host.</returns>
    public static DemoHost? Host(DemoTimeline timeline) => PlayedBy.TryGetValue(timeline, out DemoHost? host) ? host : null;

    /// <summary>The temp entities <see cref="Host"/> fired; null for a timeline built elsewhere.</summary>
    /// <param name="timeline">A timeline from <see cref="Build"/>.</param>
    /// <returns>The host's feeds.</returns>
    public static EffectFeeds? Fired(DemoTimeline timeline) => Host(timeline)?.Effects;

    /// <summary>
    /// One host played forward over a demo, one interval a frame, as far as each ask reaches and never back. The demo gets
    /// the `dem_synctick` a real recording carries (<see cref="SyntheticDemo.Synced"/>): without one the host reads every
    /// packet in its first frame.
    /// </summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="items">The item schema the HUD's carry walks; none by default.</param>
    public sealed class Walk(byte[] demo, ItemSchema? items = null)
    {
        /// <summary>The host.</summary>
        public DemoHost Played { get; } = SyntheticFog.Host(SyntheticDemo.Synced(demo), new HudCarry(() => items));

        private bool _started;

        /// <summary>Plays on to <paramref name="tick"/>, or to the end where that comes first; one frame at least on the first ask.</summary>
        /// <param name="tick">The playback tick.</param>
        /// <returns>The host.</returns>
        public DemoHost To(int tick)
        {
            while (!Played.Stopped && (!_started || Played.PlaybackTick < tick))
            {
                Played.RunFrame(Played.IntervalPerTick);
                _started = true;
            }

            return Played;
        }
    }
}
