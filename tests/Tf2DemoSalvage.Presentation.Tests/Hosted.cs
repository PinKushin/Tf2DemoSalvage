using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Presentation.Tests;

/// <summary>A synthetic demo opened as the viewer opens one: a playback, walked to its end, behind a moment source.</summary>
internal static class Hosted
{
    private static readonly ConditionalWeakTable<DemoMoments, byte[]> BuiltFrom = [];

    private static readonly ConditionalWeakTable<DemoMoments, DemoHost> PlayedBy = [];

    /// <summary>The demo's moments over a playback of its own, its walk run to the end so no jump waits on it.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="entities">Makes the client's entity list; a bare one by default.</param>
    /// <returns>The moments.</returns>
    public static DemoMoments Build(byte[] demo, Func<ClientEntityList>? entities = null)
    {
        DemoPlayback playback = new(
            SyntheticDemo.Synced(demo), SyntheticDemo.DefaultProtocol, new ClientInterp(), _ => entities?.Invoke() ?? new ClientEntityList(_ => false), 0);

        while (playback.WalkFrame())
        {
            // One frame of the walk a call.
        }

        DemoMoments moments = On(demo, playback);
        BuiltFrom.Add(moments, demo);
        return moments;
    }

    /// <summary><see cref="Build"/>, its client played to the demo's end, so its clock has read every pause and slam.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <returns>The moments.</returns>
    public static DemoMoments Drawn(byte[] demo)
    {
        DemoMoments moments = Build(demo);
        moments.Run(moments.StopTick, playing: true);
        return moments;
    }

    /// <summary>The demo's moments over a playback of the test's own.</summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="playback">The playback.</param>
    /// <returns>The moments.</returns>
    public static DemoMoments On(byte[] demo, DemoPlayback playback) => new(playback, DemoPreRead.Read(demo));

    /// <summary>A SourceTV demo of one standing player and a blood effect at 200.</summary>
    /// <returns>Its moments.</returns>
    public static DemoMoments OnePlayer() => Build(SyntheticEffects.Demo(
        [new(1, SyntheticEffects.PlayerClass, SyntheticEffects.Standing(0f, 0f, 0f, 2))],
        [],
        [],
        [],
        new SyntheticEffects.Effect(200, "CTETFBlood", new Dictionary<string, Core.Schema.PropertyValue>(StringComparer.Ordinal))));

    /// <summary>
    /// A host that has played <paramref name="demo"/> up to <paramref name="tick"/>, or to its end where that comes first: one
    /// frame at least, so the signon is read.
    /// </summary>
    /// <param name="demo">The demo's bytes.</param>
    /// <param name="tick">The playback tick to stop at.</param>
    /// <returns>The host.</returns>
    public static DemoHost At(byte[] demo, int tick) => new Walk(demo).To(tick);

    /// <summary>The bytes <paramref name="moments"/> were built from by <see cref="Build"/>; null for ones built elsewhere.</summary>
    /// <param name="moments">The moments.</param>
    /// <returns>The bytes.</returns>
    public static byte[]? DemoOf(DemoMoments moments) => BuiltFrom.TryGetValue(moments, out byte[]? demo) ? demo : null;

    /// <summary>A second host that has played the bytes <paramref name="moments"/> were built from to their end.</summary>
    /// <param name="moments">Moments from <see cref="Build"/>.</param>
    /// <returns>The host; null for moments built elsewhere.</returns>
    public static DemoHost? Host(DemoMoments moments) =>
        DemoOf(moments) is { } demo ? PlayedBy.GetValue(moments, _ => SyntheticEffects.Played(demo)) : null;

    /// <summary>The temp entities <see cref="Host"/> fired; null for moments built elsewhere.</summary>
    /// <param name="moments">Moments from <see cref="Build"/>.</param>
    /// <returns>The host's feeds.</returns>
    public static EffectFeeds? Fired(DemoMoments moments) => Host(moments)?.Effects;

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
