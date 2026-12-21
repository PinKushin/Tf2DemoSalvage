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
public sealed class CorpusDrawnFrameTests
{
    /// <summary>
    /// A match's frames, two to a tick, so half of them read no packet; the copy is a whole host, so one frame in seven.
    /// </summary>
    [Test]
    public void PropsIntoAndPlayersNow_OnFramesOfAMatch_AreWhatAHostWithNoMemoryBuilds()
    {
        DemoHost host = CorpusPlay.Of(Corpus.Demo("z1800")).At(2000);
        List<SceneProp> props = [];
        List<SceneProp> fresh = [];
        int compared = 0;
        int same = 0;
        HashSet<SceneProp> before = new(ReferenceEqualityComparer.Instance);

        for (int frame = 0; frame < 700; frame++)
        {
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

            using DemoHost copy = host.Checkpoint();
            copy.PropsInto(fresh);
            AssertSame(props, fresh, frame);
            AssertSame(host.PlayersNow(), copy.PlayersNow(), frame);
            compared += props.Count + host.PlayersNow().Count;
        }

        (compared > 5000, same > 5000).ShouldBe((true, true), $"compared {compared}, handed back {same}: the control");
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
