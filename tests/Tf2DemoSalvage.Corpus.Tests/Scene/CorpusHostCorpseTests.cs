using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Net;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Probe;

// Namespaced away from `Tf2DemoSalvage.Corpus.Tests.*`, where `Corpus` binds to the namespace.
namespace Tf2DemoSalvage.Core.Tests.Scene;

/// <summary>
/// The corpses the played path draws, on a real match (D283 group F, finding 118): the host's list, played through the
/// whole of `z1800`, is the timeline's corpse for corpse, in the same places, which is what lets each be drawn under the
/// same index by both.
/// </summary>
/// <remarks>
/// **The fields compared are the ones made at creation.** The timeline describes a corpse again on each later update (its
/// yaw follows the respawned player), and the engine does not (`C_TFRagdoll::OnDataChanged`, `c_tf_player.cpp:1157-1274`),
/// so the facing and the gear are the synthetic tests' to hold. A corpse the host saw deleted ends where the timeline's
/// ends; one still held at the end is open.
/// </remarks>
public sealed class CorpusHostCorpseTests
{
    private static readonly ClientInterp Default = new(Interp: 0.1f, Ratio: 2f, UpdateRate: 66f);

    [Test]
    public void RunFrame_OnARealMatch_CreatesTheTimelinesCorpsesInItsOrder()
    {
        if (Corpus.Demo("z1800") is not { } path)
        {
            Assert.Ignore("z1800.dem is not available");
            return;
        }

        byte[] bytes = File.ReadAllBytes(path);
        DemoTimeline timeline = TimelineCache.For(path);
        ReadOnlyMemory<byte> file = bytes;
        using DemoHost host = new(
            [.. DemoCommandReader.Read(file[DemoHeader.SizeBytes..])],
            (ushort)DemoHeader.Parse(bytes).NetworkProtocol,
            Default,
            _ => new ClientEntityList(_ => false));

        while (!host.Stopped)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        static string Made(SceneRagdoll corpse) =>
            $"{corpse.EntityIndex}/{corpse.Serial} {corpse.FirstTick} class {corpse.PlayerClass} team {corpse.Team} " +
            $"player {corpse.PlayerIndex} gib {corpse.Gib} model {corpse.CustomModel}";

        timeline.Corpses.Count.ShouldBeGreaterThan(10, "the control: a real match leaves corpses");
        host.Corpses.All.Select(Made).ShouldBe(timeline.Corpses.Select(Made));
        List<string> differ = [];
        for (int at = 0; at < timeline.Corpses.Count; at++)
        {
            int hosted = host.Corpses.All[at].LastTick;
            if (hosted != CorpseFeed.Open && hosted != timeline.Corpses[at].LastTick)
            {
                differ.Add($"{Made(timeline.Corpses[at])}: host {hosted} timeline {timeline.Corpses[at].LastTick}");
            }
        }

        string.Join("\n", differ.Take(20)).ShouldBe(string.Empty, $"{differ.Count} of {timeline.Corpses.Count} end elsewhere");
    }
}
