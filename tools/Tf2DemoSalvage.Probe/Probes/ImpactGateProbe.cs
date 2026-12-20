using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The server's `Impact` dispatches on entities as the host fires them, each stamped with the struck entity it read
/// (<see cref="SceneEffectDispatch.Struck"/>, D283), against the timeline's, which `ImpactCallback`'s gate read from its
/// frames and tracks before: how many each side has, how many the host found no entity for, and where the two gates differ.
/// </summary>
/// <remarks>
/// **The control is the timeline's count**: a demo with no impact on an entity exits 1, since agreement over nothing proves
/// nothing. The host's gate is the production one (<see cref="ServerImpacts.Impacts(SceneEffectDispatch)"/>); the
/// timeline's is the route it replaced, kept here only to compare against.
/// </remarks>
public sealed class ImpactGateProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "impact-gate";

    /// <inheritdoc/>
    public string Summary => "the host's stamped impacts on entities and their gate against the timeline's: impact-gate <demo>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || ProbeInstall.Game(output) is not { } game)
        {
            output.WriteLine("usage: impact-gate <demo>, with TF2 installed");
            return;
        }

        byte[] file = File.ReadAllBytes(arguments[0]);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);

        EffectDispatchFeed? fired = null;
        foreach ((DemoHost host, TimelineFrame _) in HostTicks.Frames(file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp()))
        {
            fired = host.Effects.Dispatches;
        }

        IReadOnlyList<(int Index, SceneEffectDispatch Dispatch)> before = ServerImpacts.OnEntities(timeline.Dispatches.All, timeline.Dispatches.Names.Name);
        IReadOnlyList<(int Index, SceneEffectDispatch Dispatch)> hosted = fired is null ? [] : ServerImpacts.OnEntities(fired.All, fired.Names.Name);
        Dictionary<(int, int, (float, float, float)), bool> timelineGate = [];

        foreach ((int _, SceneEffectDispatch impact) in before)
        {
            timelineGate[(impact.Tick, impact.Entity, impact.Origin)] = TimelineGate(impact, timeline);
        }

        int unmatched = 0;
        int differ = 0;
        int sounds = 0;
        Dictionary<int, int> offsets = [];

        foreach ((int _, SceneEffectDispatch impact) in hosted)
        {
            bool gate = ServerImpacts.Impacts(impact);
            sounds += gate ? 1 : 0;

            if (impact.FrameTick is { } frame)
            {
                offsets[frame - impact.Tick] = offsets.GetValueOrDefault(frame - impact.Tick) + 1;
            }

            if (!timelineGate.TryGetValue((impact.Tick, impact.Entity, impact.Origin), out bool old))
            {
                unmatched++;
            }
            else if (old != gate)
            {
                differ++;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"  differ: tick {impact.Tick} entity {impact.Entity} bits {impact.DamageType}: host {gate} ({impact.Struck}), timeline {old}"));
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(arguments[0])}: impacts on entities, timeline {before.Count} ({timelineGate.Values.Count(static g => g)} sound), " +
            $"host {hosted.Count} ({sounds} sound, {hosted.Count(static h => h.Dispatch.Struck is null)} with no entity); " +
            $"{unmatched} host impacts with no timeline twin; {differ} gates differ"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"frame tick minus fire tick: {string.Join(", ", offsets.OrderBy(static o => o.Key).Select(static o => $"{o.Key}: {o.Value}"))}"));

        if (before.Count == 0)
        {
            output.WriteLine("error: control failed: the timeline holds no impact on an entity, so agreement proves nothing.");
            Environment.ExitCode = 1;
        }
    }

    /// <summary>The gate the timeline's path read: a player from the frame at the tick, anything else from its track then.</summary>
    private static bool TimelineGate(SceneEffectDispatch impact, DemoTimeline timeline)
    {
        foreach (ScenePlayer player in timeline.PlayersAt(impact.Tick))
        {
            if (player.EntityIndex == impact.Entity)
            {
                return ServerImpacts.Impacts(impact.DamageType, player);
            }
        }

        return ServerImpacts.Impacts(impact.DamageType, timeline.TrackFor(impact.Entity, impact.Tick)?.TeamNumber, null);
    }
}
