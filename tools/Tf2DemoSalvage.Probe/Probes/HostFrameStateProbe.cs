using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The frame state the HUD reads (D283 group B, <see cref="DemoHost.Frame"/>), the host's against the timeline's at each tick
/// the host lands on: game rules, round, timers, teams, buildings, scoreboard, ID targets, objectives, flags, Pass Time and
/// robot destruction; and what its messages left: the convars, the spectator GUI, the touched point and the escort panels.
/// </summary>
/// <remarks>
/// **One tick a frame and nothing else**, so a run is minutes, not the half hour `playback-players` takes. The host alone,
/// without the scene: the frame state reads only the entity table. Lists and the objectives are compared by content; the
/// first few objective differences are printed point by point. It asserts nothing (D38).
/// </remarks>
public sealed class HostFrameStateProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "host-frame-state";

    /// <inheritdoc/>
    public string Summary => "the host's HUD frame state against the timeline's at each landed tick: host-frame-state <demo> [shown, default 4]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("host-frame-state <demo> [shown]");
            return;
        }

        int shown = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 4;
        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoHost host = new(
            DemoCommandReader.ReadFile(path), (ushort)header.NetworkProtocol, ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf));

        int frames = 0;
        int printed = 0;
        int fogShown = 0;
        Dictionary<string, int> off = [];
        Dictionary<string, int> exercised = [];
        int last = int.MinValue;

        while (!host.Stopped && host.PlaybackTick < timeline.LastTick)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            int at = host.PlaybackTick;
            if (host.Frame is not { } hostFrame || at == last)
            {
                continue;
            }

            last = at;
            frames++;
            foreach ((string name, bool same) in Compare(host, hostFrame, timeline, at))
            {
                off[name] = off.GetValueOrDefault(name) + (same ? 0 : 1);
                if (!same && off[name] == 1)
                {
                    output.WriteLine($"  {name} first off at {at}");
                }

            }

            // The control: a value that never leaves its default is 0 apart whatever the host does.
            foreach ((string name, bool set) in (ReadOnlySpan<(string, bool)>)[
                ("convars", host.ConVars.Changed.Count > 0),
                ("soundscape", host.Soundscape is not null),
                ("spectator gui", host.SpectatorGuiShown),
                ("touched point", host.TouchedPoint >= 0),
                ("escort red", host.EscortFor(SceneTeams.Red) != default),
                ("escort blue", host.EscortFor(EscortPanels.TeamBlue) != default),
                ("tonemap", host.Tonemap.At(at) != default),
                ("shadow control", host.ShadowControl.At(at) is not null),
                ("suns", host.Suns.At(at).Count > 0),
                ("point cameras", host.PointCameras.At(at).Count > 0),
                ("buildings", hostFrame.Buildings is { Count: > 0 }),
                ("world fog", host.WorldFog is not null),
                ("sky fog", host.SkyFog is not null)])
            {
                exercised[name] = exercised.GetValueOrDefault(name) + (set ? 1 : 0);
            }

            // The fog's differences are the transition and the lerp the timeline does not run: each is printed.
            if (fogShown < shown && (host.WorldFog != timeline.FogAt(at) || host.SkyFog != timeline.SkyFogAt(at)))
            {
                fogShown++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  fog differs at {at} (curtime {host.CurTime:0.000}): host {host.WorldFog} / {host.SkyFog}; tl {timeline.FogAt(at)} / {timeline.SkyFogAt(at)}"));
            }

            if (printed < shown && hostFrame.Objectives is { } hosted && timeline.ObjectivesAt(at) is { } recorded &&
                !SameObjectives(hosted, recorded))
            {
                printed++;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  objectives off at {at}: HUD curtime {timeline.CurTickAt(at) * timeline.IntervalPerTick:0.000}"));
                for (int point = 0; point < Math.Min(hosted.Points.Count, recorded.Points.Count); point++)
                {
                    if (hosted.Points[point] != recorded.Points[point])
                    {
                        output.WriteLine($"    point {point}: host {hosted.Points[point].Pulse} owner {hosted.Points[point].Owner} capping {hosted.Points[point].CappingTeam}");
                        output.WriteLine($"    point {point}: tl   {recorded.Points[point].Pulse} owner {recorded.Points[point].Owner} capping {recorded.Points[point].CappingTeam}");
                    }
                }
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"  frame state: {frames} landed ticks to {host.PlaybackTick} (last {timeline.LastTick}), off the timeline: {string.Join(", ", off.Select(pair => $"{pair.Key} {pair.Value}"))}"));
        output.WriteLine($"  ticks set on the host (the control): {string.Join(", ", exercised.Select(pair => $"{pair.Key} {pair.Value}"))}");
    }

    /// <summary>Each field, host against timeline at <paramref name="at"/>.</summary>
    private static (string, bool)[] Compare(DemoHost host, TimelineFrame hostFrame, DemoTimeline timeline, int at) =>
    [
        ("convars", SameConVars(host.ConVars, timeline.ServerConVarsAt(at))),
        ("soundscape", Equals(host.Soundscape, timeline.SoundscapeAt(at))),
        ("spectator gui", host.SpectatorGuiShown == timeline.SpectatorGuiShownAt(at)),
        ("touched point", host.TouchedPoint == timeline.TouchedPointAt(at)),
        ("escort red", host.EscortFor(SceneTeams.Red) == timeline.EscortAt(at, SceneTeams.Red)),
        ("escort blue", host.EscortFor(EscortPanels.TeamBlue) == timeline.EscortAt(at, EscortPanels.TeamBlue)),
        ("tonemap", host.Tonemap.At(at) == timeline.Tonemap.At(at)),
        ("shadow control", host.ShadowControl.At(at) == timeline.ShadowControl.At(at)),
        ("suns", host.Suns.At(at).SequenceEqual(timeline.Suns.At(at))),
        ("point cameras", host.PointCameras.At(at).SequenceEqual(timeline.PointCameras.At(at))),
        ("round state", hostFrame.RoundState == timeline.RoundStateAt(at)),
        ("rules", hostFrame.Rules == timeline.RulesAt(at)),
        ("server tick", hostFrame.ServerTick == timeline.ServerTickAt(at)),
        ("recorder team", hostFrame.RecorderTeam == timeline.RecorderTeamAt(at)),
        ("round timers", (hostFrame.RoundTimers ?? []).SequenceEqual(timeline.RoundTimersAt(at))),
        ("buildings", (hostFrame.Buildings ?? []).SequenceEqual(timeline.BuildingsAt(at))),
        ("teams", (hostFrame.Teams ?? []).SequenceEqual(timeline.TeamsAt(at))),
        ("scoreboard", (hostFrame.ScoreboardPlayers ?? []).SequenceEqual(timeline.ScoreboardPlayersAt(at))),
        ("id entities", (hostFrame.IdEntities ?? []).SequenceEqual(timeline.IdEntitiesAt(at))),
        ("objectives", SameObjectives(hostFrame.Objectives, timeline.ObjectivesAt(at))),
        ("flags", Equals(hostFrame.Flags, timeline.FlagsAt(at))),
        ("passtime", Equals(hostFrame.Passtime, timeline.PasstimeAt(at))),
        ("robot destruction", Equals(hostFrame.RobotDestruction, timeline.RobotDestructionAt(at))),
        ("building origins", SameBuildingOrigins(host, hostFrame, timeline, at)),
        ("world fog", host.WorldFog == timeline.FogAt(at)),
        ("sky fog", host.SkyFog == timeline.SkyFogAt(at)),
    ];

    /// <summary>Each building's interpolated origin on the host against the timeline's drawn pose (`ObserverRagdolls.BuildingOf`).</summary>
    private static bool SameBuildingOrigins(DemoHost host, TimelineFrame hostFrame, DemoTimeline timeline, int at) =>
        (hostFrame.Buildings ?? []).All(building =>
            host.Entities?.Get(building.EntityIndex) is not { } entity
                ? ObserverRagdolls.BuildingOf(timeline, building.EntityIndex, at) is null
                : ObserverRagdolls.BuildingOf(timeline, building.EntityIndex, at) is { } drawn &&
                  MathF.Abs(entity.Origin[0] - drawn.Origin.X) <= 0.01f &&
                  MathF.Abs(entity.Origin[1] - drawn.Origin.Y) <= 0.01f &&
                  MathF.Abs(entity.Origin[2] - drawn.Origin.Z) <= 0.01f);

    /// <summary>The convars by value: every name either side's server changed, read on both.</summary>
    private static bool SameConVars(Core.Net.ServerConVars host, Core.Net.ServerConVars timeline) =>
        host.Changed.Union(timeline.Changed).All(name => host.Value(name) == timeline.Value(name));

    /// <summary>The objectives by value: the points and icon names by content, the rest by the record's own equality.</summary>
    private static bool SameObjectives(SceneObjectives? host, SceneObjectives? timeline) =>
        host is null || timeline is null
            ? host is null && timeline is null
            : host.Points.SequenceEqual(timeline.Points) &&
              host.IconNames.Count == timeline.IconNames.Count &&
              host.IconNames.All(pair => timeline.IconNames.TryGetValue(pair.Key, out string? name) && name == pair.Value) &&
              host with { Points = timeline.Points, IconNames = timeline.IconNames } == timeline;
}
