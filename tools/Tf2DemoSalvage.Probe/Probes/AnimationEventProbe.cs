using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which animation events a demo's host fires, and which sounds its entities make of them.</summary>
/// <remarks>
/// **The production path** (B275, D283 group G): the host's own walk (`C_BaseAnimating::DoAnimationEvents`) and the
/// <see cref="ClientFrameSounds"/> the viewer hangs on its list, one tick a frame from the demo's start, since the walk is
/// stateful. With no map installed no footstep finds ground, which the first line says.
/// </remarks>
public sealed class AnimationEventProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "animevents";

    /// <inheritdoc/>
    public string Summary => "animation events a demo's host fires and the sounds they make, and each time one id was fired: animevents <demo> [toTick] [id]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("animevents <demo> [toTick] [id]");
            return;
        }

        if (ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game)
        {
            output.WriteLine("The game could not be found.");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        int to = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        byte[]? map = ProbeInstall.Map(DemoHeader.Parse(file).MapName) is { } mapPath ? File.ReadAllBytes(mapPath) : null;
        ClientSoundWorld world = new(
            SoundScriptCatalog.Load(archives.Read).Entries,
            map is null ? null : MapLevel.Read(map, NullLogger.Instance),
            map is null ? null : ImpactDecals.Load(map, archives, game.Surfaces),
            game.Surfaces);
        ClientFrameSounds sounds = new(() => world);

        Dictionary<string, int> fired = [];
        Dictionary<string, int> by = [];
        int frames = 0;
        int withEvents = 0;

        // The weapon in hand names the player's sequence; the demo is only what lists the demo's weapons.
        IPlayerAppearance appearance = DemoAppearance.Ensure(
            DemoAppearance.None, demo: null, game, NullLogger.Instance);

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(
            file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp(), sounds: sounds, players: (game, appearance)))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            frames++;

            // The control: entities on a sequence that HAS events, which a run firing none would still count.
            withEvents += host.Entities?.All.Count(static entity => entity.Model?.SequenceEvents?.Invoke(Math.Max(0, entity.Sequence)).Count > 0) ?? 0;

            foreach ((ClientEntity entity, StudioEvent one) in host.Entities?.FiredEvents ?? [])
            {
                Count(fired, string.Create(CultureInfo.InvariantCulture, $"{one.Id} '{one.Options}'"));
                Count(by, string.Create(CultureInfo.InvariantCulture, $"{one.Id} on {Kind(entity)}"));

                // Where to look for one of them: each time it was fired, and where by; a view model's is seen by its owner.
                if (arguments.Count > 2 && one.Id == int.Parse(arguments[2], CultureInfo.InvariantCulture))
                {
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick} {Kind(entity)} {entity.ViewModelOwner ?? entity.Index} class {entity.PlayerClass} at {entity.Origin[0]:F0} {entity.Origin[1]:F0} {entity.Origin[2]:F0} yaw {entity.EyeAngles[1]:F0}: '{one.Options}'"));
                }
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileName(path)}: {frames} frames, {withEvents} entity frames on a sequence that has events, " +
            $"{fired.Values.Sum()} events fired, {sounds.Made.Count} sounds made; {(map is null ? "no map, so no ground" : "map loaded")}"));

        Dictionary<string, int> made = [];
        foreach (SceneSound sound in sounds.Made)
        {
            Count(made, sound.Name);
        }

        List(output, "events by id and who fired them", by);
        List(output, "events by id and options", fired);
        List(output, "sounds made", made);

        if (withEvents == 0 || fired.Count == 0)
        {
            output.WriteLine("error: control failed: no event to fire, so a count of sounds proves nothing.");
            Environment.ExitCode = 1;
        }
    }

    private static string Kind(ClientEntity entity)
    {
        if (entity.IsPlayer)
        {
            return "a player";
        }

        return entity.IsViewModel ? "a view model" : "another entity";
    }

    private static void Count(Dictionary<string, int> counts, string key) => counts[key] = counts.GetValueOrDefault(key) + 1;

    private static void List(TextWriter output, string title, Dictionary<string, int> counts)
    {
        output.WriteLine(title);
        foreach ((string key, int count) in counts.OrderByDescending(static entry => entry.Value).Take(20))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {count,7}  {key}"));
        }
    }
}
