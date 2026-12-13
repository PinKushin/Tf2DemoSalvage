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
/// **Every field made at creation, the facing and the gear included**: both describe a corpse once, the host at its
/// frame's data-change event and the timeline at its creating packet, which a tick a frame makes the same moment
/// (`C_TFRagdoll::OnDataChanged`, `c_tf_player.cpp:1157-1274`). A corpse the host saw released ends where the timeline's
/// ends; one still held at the end is open, and the timeline ends it at its last tick.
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
            $"player {corpse.PlayerIndex} gib {corpse.Gib} model {corpse.CustomModel} yaw {corpse.Yaw} " +
            $"at {corpse.X} {corpse.Y} {corpse.Z} " +
            $"revalidated {corpse.GearRevalidated} " +
            $"worn [{string.Join(",", (corpse.Worn ?? []).Select(item => $"{item.Model}#{item.ItemDefinitionIndex} open {item.ParachuteActive} {item.Vision}"))}] " +
            $"carried [{string.Join(",", (corpse.Carried ?? []).Select(item => $"{item.ItemDefinitionIndex}"))}]";

        // An open corpse is one still held at the file's last tick, where the timeline ends it.
        int Ended(SceneRagdoll corpse) => corpse.LastTick == CorpseFeed.Open ? timeline.LastTick : corpse.LastTick;

        // A placeholder is a corpse released before its frame's events ran, never built; the timeline describes each packet.
        List<int> built = [.. Enumerable.Range(0, host.Corpses.All.Count).Where(at => host.Corpses.All[at].LastTick >= host.Corpses.All[at].FirstTick)];

        timeline.Corpses.Count.ShouldBeGreaterThan(10, "the control: a real match leaves corpses");
        host.Corpses.All.Count.ShouldBe(timeline.Corpses.Count);
        (timeline.Corpses.Count - built.Count).ShouldBe(0, "a corpse made and released inside one frame of a tick a frame");
        List<string> described = [.. built
            .Where(at => Made(host.Corpses.All[at]) != Made(timeline.Corpses[at]))
            .Select(at => $"host {Made(host.Corpses.All[at])}\ntimeline {Made(timeline.Corpses[at])}")];
        string.Join("\n", described.Take(6)).ShouldBe(string.Empty, $"{described.Count} of {built.Count} described otherwise");

        // The control on the last ticks: as many corpses end before the file does in the host as in the timeline.
        int closed = timeline.Corpses.Count(corpse => corpse.LastTick != timeline.LastTick);
        closed.ShouldBeGreaterThan(10, "the control: a real match deletes corpses");
        built.Count(at => host.Corpses.All[at].LastTick != CorpseFeed.Open && host.Corpses.All[at].LastTick != timeline.LastTick).ShouldBe(closed);

        List<string> differ = [.. built
            .Where(at => Ended(host.Corpses.All[at]) != timeline.Corpses[at].LastTick)
            .Select(at => $"{Made(timeline.Corpses[at])}: host {host.Corpses.All[at].LastTick} timeline {timeline.Corpses[at].LastTick}")];
        string.Join("\n", differ.Take(20)).ShouldBe(string.Empty, $"{differ.Count} of {timeline.Corpses.Count} end elsewhere");
    }
}
