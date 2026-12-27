using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// What the host remembers of a prop and a player between two drawn frames, against a copy of it that remembers nothing:
/// a copied host starts with none of it, so the two agree only while the memory is right.
/// </summary>
/// <remarks>
/// A SourceTV match (z1800: every player, worn items, overhead icons) and a point-of-view recording (predicted velocity,
/// the recorder's view angles and screen overlay). Every 100th frame the host is replaced by one resumed from its own
/// checkpoint, as a seek lands, and plays on from there.
/// </remarks>
public sealed class CorpusDrawnFrameTests
{
    /// <summary>Frames two to a tick, so half of them read no packet; the copy is a whole host, so one frame in seven.</summary>
    /// <param name="demo">The gcor demo.</param>
    /// <param name="tick">Where to start.</param>
    /// <param name="least">The fewest players and props compared, and handed back unchanged: the control.</param>
    [TestCase("z1800", 2000, 5000)]
    [TestCase("tf2-live-build11138802-spec-pov-cp_granary", 1500, 300)]
    public void PropsIntoAndPlayersNow_OnFramesOfARecording_AreWhatAHostWithNoMemoryBuilds(string demo, int tick, int least)
    {
        DemoHost host = CorpusPlay.Of(Corpus.Demo(demo)).At(tick);
        List<SceneProp> props = [];
        List<SceneProp> fresh = [];
        int compared = 0;
        int same = 0;
        HashSet<SceneProp> before = new(ReferenceEqualityComparer.Instance);

        for (int frame = 1; frame <= 700; frame++)
        {
            if (frame % 100 == 0)
            {
                using DemoHost checkpoint = host.Checkpoint();
                using DemoHost played = host;
                host = DemoHost.FromCheckpoint(checkpoint);
            }

            host.RunFrame(host.IntervalPerTick / 2f);
            host.PropsInto(props);
            foreach (SceneProp prop in props)
            {
                same += before.Contains(prop) ? 1 : 0;
            }

            before.Clear();
            before.UnionWith(props);
            if (frame % 7 != 0)
            {
                _ = host.PlayersNow();
                continue;
            }

            // Resumed and not read as it lies: a snapshot's own fields may lead into an earlier one's (B1064).
            using DemoHost kept = host.Checkpoint();
            using DemoHost copy = DemoHost.FromCheckpoint(kept);
            copy.PropsInto(fresh);
            AssertSame(props, fresh, frame);
            AssertSame(host.PlayersNow(), copy.PlayersNow(), frame);
            compared += props.Count + host.PlayersNow().Count;
        }

        host.Dispose();
        (compared >= least, same >= least).ShouldBe((true, true), $"compared {compared}, handed back {same}: the control");
    }

    private static void AssertSame<T>(IReadOnlyList<T> held, IReadOnlyList<T> fresh, int frame)
        where T : notnull
    {
        held.Count.ShouldBe(fresh.Count, $"frame {frame}");
        for (int at = 0; at < held.Count; at++)
        {
            if (StateCopy.Digest(held[at], ImmutableHashSet<object>.Empty) != StateCopy.Digest(fresh[at], ImmutableHashSet<object>.Empty))
            {
                held[at].ToString().ShouldBe(fresh[at].ToString(), $"frame {frame}, item {at}");
                Assert.Fail($"frame {frame}, item {at} differs in a list: {held[at]}");
            }
        }
    }
}
