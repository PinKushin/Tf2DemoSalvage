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
/// The host's drawn props (<see cref="DemoHost.PropsInto"/>) against the timeline's (<see cref="DemoTimeline.PropsAt"/>) at
/// each tick the host lands on, one tick a frame (D283 group G): which entities each draws, and per field how often the two
/// disagree on an entity both draw. It asserts nothing (D38).
/// </summary>
/// <remarks>
/// The control is the count of fields compared and the count that agree: a field that disagrees everywhere is a wrong
/// reading, one that agrees everywhere with nothing compared is no reading. Positions are interpolated by two different
/// machines, so they are reported as a count past a tolerance, not as a defect by themselves.
/// </remarks>
public sealed class HostPropsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "host-props";

    /// <inheritdoc/>
    public string Summary => "the host's drawn props against the timeline's at each landed tick: host-props <demo> [every, default 1] [shown, default 3]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("host-props <demo> [every] [shown]");
            return;
        }

        int every = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : 1;
        int shown = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 3;
        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        DemoTimeline timeline = ProbeInstall.Timeline(file, game);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        using DemoHost host = new(
            DemoCommandReader.ReadFile(path), (ushort)header.NetworkProtocol, ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf)
            {
                Install = () => facts,
                ClassModel = playerClass => game.Classes?.Model(playerClass),
                ClassScripts = () => game.ClassAnimation,
            });

        // Every `DynamicModels` slot the recording named, its first name and when.
        Dictionary<int, (int Tick, string Name)> dynamicSlots = [];
        foreach (PrecacheArrival arrival in timeline.Precached)
        {
            if (arrival.Table == ModelPrecache.DynamicTableName)
            {
                dynamicSlots.TryAdd(arrival.Index, (arrival.Tick, arrival.Name));
            }
        }

        output.WriteLine($"DynamicModels slots named: {dynamicSlots.Count}, highest {(dynamicSlots.Count > 0 ? dynamicSlots.Keys.Max() : -1)}");

        List<SceneProp> hosted = [];
        List<SceneProp> timed = [];
        Dictionary<string, int> off = [];
        Dictionary<string, int> printed = [];
        Dictionary<string, int> onlyHost = [];
        Dictionary<string, int> onlyTimeline = [];
        long compared = 0;
        int frames = 0;

        while (!host.Stopped && host.PlaybackTick < timeline.LastTick)
        {
            host.RunFrame(host.IntervalPerTick);
            host.RenderView(ViewGates.Drawn);
            int at = host.PlaybackTick;
            if (host.Frame is null || at % every != 0)
            {
                continue;
            }

            frames++;
            host.PropsInto(hosted);
            timeline.PropsAt(at, timed);
            Dictionary<int, SceneProp> byIndex = timed.ToDictionary(prop => prop.EntityIndex);

            foreach (SceneProp mine in hosted)
            {
                if (!byIndex.Remove(mine.EntityIndex, out SceneProp? theirs))
                {
                    onlyHost[mine.ClassName] = onlyHost.GetValueOrDefault(mine.ClassName) + 1;
                    continue;
                }

                compared++;
                foreach ((string name, object? a, object? b) in Fields(mine, theirs))
                {
                    if (Equals(a, b))
                    {
                        continue;
                    }

                    off[name] = off.GetValueOrDefault(name) + 1;
                    // Past the opening, where the signon's own stamps would fill every example.
                    if (at > 1000 && printed.GetValueOrDefault(name) < shown)
                    {
                        printed[name] = printed.GetValueOrDefault(name) + 1;
                        output.WriteLine($"  {name} at {at}, {mine.ClassName} {mine.EntityIndex}: host {a} timeline {b}");
                    }
                }
            }

            foreach (SceneProp left in byIndex.Values)
            {
                string key = $"{left.ClassName}, {Why(host, left, dynamicSlots)}";
                onlyTimeline[key] = onlyTimeline.GetValueOrDefault(key) + 1;
            }
        }

        output.WriteLine($"frames {frames}, props compared {compared}");
        foreach ((string name, int count) in off.OrderByDescending(pair => pair.Value))
        {
            output.WriteLine($"  {name}: {count} off");
        }

        output.WriteLine("drawn by the host only:");
        foreach ((string name, int count) in onlyHost.OrderByDescending(pair => pair.Value))
        {
            output.WriteLine($"  {name}: {count}");
        }

        output.WriteLine("drawn by the timeline only:");
        foreach ((string name, int count) in onlyTimeline.OrderByDescending(pair => pair.Value))
        {
            output.WriteLine($"  {name}: {count}");
        }
    }

    /// <summary>An attribute wire's entries, null as none: an empty wire and none draw alike.</summary>
    private static int Count(EconAttributeWire? wire) => wire is null ? 0 : wire.Local.Count + wire.NetworkedForDemos.Count;

    /// <summary>Why the host leaves out a prop the timeline draws: its entity as the host holds it.</summary>
    private static string Why(DemoHost host, SceneProp left, Dictionary<int, (int Tick, string Name)> dynamicSlots)
    {
        if (host.Entities?.Get(left.EntityIndex) is not { } entity)
        {
            return "no host entity";
        }

        if (entity.HasRenderHandle)
        {
            return entity.IsPlayer ? "player" : "drawn, filtered";
        }

        if (entity.IsDormant)
        {
            return "dormant";
        }

        if (entity.RenderMode == RenderModes.None)
        {
            return "kRenderNone";
        }

        if ((entity.Effects & ClientEntity.NoDrawEffect) != 0)
        {
            return "EF_NODRAW";
        }

        if (!string.IsNullOrEmpty(entity.ModelPath))
        {
            return "not in the render list";
        }

        EntityState? state = host.Table?.TryGet(left.EntityIndex, out EntityState? held) == true ? held : null;

        // The control for a dynamic index: whether the recording ever named its `DynamicModels` slot, and when.
        string dynamic = state?.ModelIndex() is < -1 and { } wire && ((-2 - wire) & 1) == 0 &&
            dynamicSlots.TryGetValue((-2 - wire) >> 1, out (int Tick, string Name) named)
            ? $", slot named {named.Name} at {named.Tick}"
            : string.Empty;
        return $"no model (#{left.EntityIndex}, timeline {left.ModelPath}, item {left.ItemDefinitionIndex}, wire {state?.ModelIndex()}, world {state?.WorldModelIndex()}, held {state?.ClassName}, host {entity.ClassName} {entity.ModelPath ?? "null"}{dynamic})";
    }

    /// <summary>The fields compared, each as the host's and the timeline's value; a position as within half a unit.</summary>
    private static IEnumerable<(string Name, object? Host, object? Timeline)> Fields(SceneProp host, SceneProp timeline)
    {
        ScenePose a = host.Pose;
        ScenePose b = timeline.Pose;
        float moved = MathF.Max(MathF.Abs(a.X - b.X), MathF.Max(MathF.Abs(a.Y - b.Y), MathF.Abs(a.Z - b.Z)));

        yield return ("model", host.ModelPath, timeline.ModelPath);
        yield return ("kind", host.Kind, timeline.Kind);
        yield return ("class", host.ClassName, timeline.ClassName);
        yield return ("serial", host.SerialNumber, timeline.SerialNumber);
        yield return ("attached to", host.AttachedTo, timeline.AttachedTo);
        yield return ("attachment", host.AttachmentPoint, timeline.AttachmentPoint);
        yield return ("owner", host.OwnedBy, timeline.OwnedBy);
        yield return ("bone merged", host.BoneMerged, timeline.BoneMerged);
        yield return ("item", host.ItemDefinitionIndex, timeline.ItemDefinitionIndex);
        yield return ("disguise", host.OfDisguise, timeline.OfDisguise);
        yield return ("recorder's team", host.OfRecordersTeam, timeline.OfRecordersTeam);
        yield return ("team", host.TeamNumber, timeline.TeamNumber);
        yield return ("econ", Count(host.Econ), Count(timeline.Econ));
        yield return ("item team", host.ItemTeam, timeline.ItemTeam);
        yield return ("associated", host.WeaponAssociatedWith, timeline.WeaponAssociatedWith);
        yield return ("taunt", host.RepurposedForTaunt, timeline.RepurposedForTaunt);
        yield return ("fast cull", host.BoneMergeFastCull, timeline.BoneMergeFastCull);
        yield return ("received", host.Received, timeline.Received);
        yield return ("effects received", host.EffectsReceived, timeline.EffectsReceived);
        yield return ("extra wearable", host.ExtraWearable, timeline.ExtraWearable);
        yield return ("no ik", host.NoIk, timeline.NoIk);
        yield return ("tf wearable", host.TfWearable, timeline.TfWearable);
        yield return ("vision", host.Vision, timeline.Vision);
        yield return ("weapon state", host.WeaponState, timeline.WeaponState);
        yield return ("position > 0.5", moved > 0.5f, false);
        yield return ("sequence", a.Sequence, b.Sequence);
        yield return ("skin", a.Skin, b.Skin);
        yield return ("body", a.Body, b.Body);
        yield return ("render mode", a.RenderMode, b.RenderMode);
        yield return ("render alpha", a.RenderAlpha, b.RenderAlpha);
        yield return ("effects", a.Effects, b.Effects);
        yield return ("scale", a.Scale, b.Scale);
        // A client-side-animated track's cycle is the renderer's to advance, so only a received one is comparable.
        yield return ("cycle > 0.05", !timeline.ClientSideAnimated && MathF.Abs(a.Cycle - b.Cycle) > 0.05f, false);
        yield return ("chamber", a.Chamber, b.Chamber);
        yield return ("sprite", a.Sprite, b.Sprite);
    }
}
