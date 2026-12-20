using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// The host's players (<see cref="DemoHost.PlayersInto"/>, <see cref="DemoHost.DormantPlayersInto"/>) against the timeline's
/// frame at each tick the host lands on, one tick a frame (D283 group G): which players each holds, and per field of the
/// player and his detail how often the two disagree on a player both hold. It asserts nothing (D38).
/// </summary>
/// <remarks>
/// Every public property is compared by reflection, a list by its elements, so a field added later is compared without an
/// edit here. The ones each side computes per frame by its own machine (the place, the angles, the speed, the pose) are
/// left out, as are the host's pose and the timeline's gestures, which only one side carries. The control is the count of
/// players compared: a field that disagrees everywhere is a wrong reading, one compared nowhere is no reading.
/// </remarks>
public sealed class HostPlayersProbe : IProbe
{
    /// <summary>The fields each side derives per frame by its own machine, or carries alone.</summary>
    private static readonly HashSet<string> Skipped = new(StringComparer.Ordinal)
    {
        "X", "Y", "Z", "Yaw", "EyeYaw", "EyePitch", "AimYaw", "Speed", "MoveX", "MoveY", "HostPose", "Gestures",
        "JumpActivity", "Detail", "EqualityContract", "BurningFor", "ViewAngles", "Velocity", "GroundEntity",
    };

    /// <inheritdoc/>
    public string Name => "host-players";

    /// <inheritdoc/>
    public string Summary => "the host's players against the timeline's frame at each landed tick: host-players <demo> [every, default 1] [shown, default 3]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("host-players <demo> [every] [shown]");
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

        List<ScenePlayer> hosted = [];
        List<SceneDormantPlayer> dormant = [];
        Dictionary<string, int> off = [];
        Dictionary<string, int> printed = [];
        int onlyHost = 0;
        int onlyTimeline = 0;
        int dormantOff = 0;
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
            host.PlayersInto(hosted);
            host.DormantPlayersInto(dormant);
            Dictionary<int, ScenePlayer> byIndex = timeline.PlayersAt(at).ToDictionary(player => player.EntityIndex);

            foreach (ScenePlayer mine in hosted)
            {
                if (!byIndex.Remove(mine.EntityIndex, out ScenePlayer theirs))
                {
                    onlyHost++;
                    Show(output, printed, shown, at, "only the host", $"{mine.EntityIndex}");
                    continue;
                }

                compared++;
                foreach ((string name, object? a, object? b) in Fields(mine, theirs))
                {
                    if (!Same(a, b))
                    {
                        off[name] = off.GetValueOrDefault(name) + 1;
                        Show(output, printed, shown, at, name, $"{mine.EntityIndex}: host {Text(a)} timeline {Text(b)}");
                    }
                }
            }

            foreach (ScenePlayer left in byIndex.Values)
            {
                onlyTimeline++;
                Show(output, printed, shown, at, "only the timeline", $"{left.EntityIndex}");
            }

            IReadOnlyList<SceneDormantPlayer> timedDormant = timeline.DormantPlayersAt(at);
            if (!dormant.Select(player => player.EntityIndex).SequenceEqual(timedDormant.Select(player => player.EntityIndex)))
            {
                dormantOff++;
                Show(
                    output, printed, shown, at, "dormant set",
                    $"host [{string.Join(",", dormant.Select(player => player.EntityIndex))}] timeline [{string.Join(",", timedDormant.Select(player => player.EntityIndex))}]");
            }
        }

        output.WriteLine($"frames {frames}, players compared {compared}, only the host {onlyHost}, only the timeline {onlyTimeline}, dormant sets off {dormantOff}");
        foreach ((string name, int count) in off.OrderByDescending(pair => pair.Value))
        {
            output.WriteLine($"  {name}: {count} off");
        }
    }

    private static void Show(TextWriter output, Dictionary<string, int> printed, int shown, int at, string name, string what)
    {
        // Past the opening, where the signon's own stamps would fill every example.
        if (at > 1000 && printed.GetValueOrDefault(name) < shown)
        {
            printed[name] = printed.GetValueOrDefault(name) + 1;
            output.WriteLine($"  {name} at {at}, {what}");
        }
    }

    /// <summary>Every compared property of the player, then of his detail, each as the host's and the timeline's value.</summary>
    private static IEnumerable<(string Name, object? Host, object? Timeline)> Fields(ScenePlayer host, ScenePlayer timeline)
    {
        foreach (PropertyInfo property in typeof(ScenePlayer).GetProperties(BindingFlags.Public | BindingFlags.Instance)
                     .Where(property => !Skipped.Contains(property.Name)))
        {
            yield return (property.Name, property.GetValue(host), property.GetValue(timeline));
        }

        yield return ("burning", host.BurningFor is null, timeline.BurningFor is null);
        yield return ("burning > 0.05 s", host.BurningFor is { } mine && timeline.BurningFor is { } theirs && MathF.Abs(mine - theirs) > 0.05f, false);

        foreach (PropertyInfo property in typeof(ScenePlayerDetail).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.Name != "EqualityContract")
            {
                yield return ("Detail." + property.Name, property.GetValue(host.Detail), property.GetValue(timeline.Detail));
            }
        }
    }

    /// <summary>Equal values, a list by its elements in order.</summary>
    private static bool Same(object? a, object? b) =>
        a is IEnumerable left and not string && b is IEnumerable right and not string
            ? left.Cast<object?>().SequenceEqual(right.Cast<object?>())
            : Equals(a, b);

    private static string Text(object? value) =>
        value is IEnumerable list and not string ? $"[{string.Join(", ", list.Cast<object?>())}]" : $"{value ?? "null"}";
}
