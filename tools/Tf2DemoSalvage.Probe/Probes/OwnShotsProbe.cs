using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;
using Tf2DemoSalvage.Scene.Prediction;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a point-of-view demo carries of its recorder's own shots, and what the client makes of them, by weapon (B945).</summary>
/// <remarks>
/// **The server's own count is the control**: `m_flLastFireTime` (`DT_LocalTFWeaponData`, sent to the weapon's owner) moves
/// once a shot, whatever anything here predicts, so a weapon with shots and nothing made is a hole and not a quiet weapon.
/// Runs the viewer's own prediction, shots, sounds and shells on one host, a tick a frame.
/// </remarks>
public sealed class OwnShotsProbe : IProbe
{
    /// <summary>How long after a predicted hit the server's blood may arrive: his latency and the interpolation window, in ticks.</summary>
    private const int RoundTrip = 25;

    /// <inheritdoc/>
    public string Name => "ownshots";

    /// <inheritdoc/>
    public string Summary => "the recorder's own shots by weapon, carried by the demo and made by the client: ownshots <pov demo> [toTick] [sounds]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        if (ProbeInstall.Game(output) is not { Archives: { IsEmpty: false } archives } game ||
            ProbeInstall.Map(DemoHeader.Parse(file).MapName) is not { } mapPath)
        {
            output.WriteLine("The game or the map could not be found.");
            return;
        }

        int to = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        IPlayerAppearance appearance = DemoAppearance.Ensure(DemoAppearance.None, demo: null, game, NullLogger.Instance);
        LoadedMap map = LoadedMap.Read(
            File.ReadAllBytes(mapPath), game, null, ItemLookAhead.Collect(file), 0, NullLoggerFactory.Instance, mapPath);
        AttributeHooks? hooks = game.Weapons.Items is { } schema ? new AttributeHooks(schema) : null;
        TfWeaponData scripts = new(one => game.HudArchives.Read(one));
        scripts.Precache();

        ClientSoundWorld world = new(SoundScriptCatalog.Load(archives.Read).Entries, map.Level, map.ImpactDecals, game.Surfaces)
        {
            WeaponSound = game.WeaponSound,
            Items = game.Weapons.Items,
        };
        ClientFrameSounds sounds = new(() => world);
        ClientShots shots = new(() => map.Shots, () => appearance);
        OwnPrediction prediction = new(
            new RecorderPrediction(() => map.Level)
            {
                Hooks = () => hooks,
                GroundSurface = trace => map.ImpactDecals is { } decals ? game.Surfaces?.GetSurfaceData(decals.SurfacePropOfTrace(trace)) : null,
            },
            new TfWeaponPrediction(scripts, hooks, game.Weapons.Items));

        Dictionary<string, Row> rows = [];
        Dictionary<int, float> fired = [];
        SortedDictionary<string, int> carriedSounds = new(StringComparer.Ordinal);
        SortedDictionary<string, int> madeSounds = new(StringComparer.Ordinal);
        (int Tracer, int Impact, int Shot, int Flash, int Sent, int Made, int Blood) at = default;
        List<(int Shot, int Tick, int Struck, Vector3 At)> hits = [];
        List<(int Tick, int Entity, (float X, float Y, float Z) At)> blood = [];
        int frames = 0;
        int landings = 0;

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(
            file, ProbeInstall.LevelFacts(file, game), ProbeInstall.Interp(), shots, sounds: sounds,
            players: (game, appearance), prediction: prediction))
        {
            if (host.PlaybackTick > to)
            {
                break;
            }

            if (host.Entities is not { } list || list.Get(list.LocalPlayer) is not { } recorder)
            {
                continue;
            }

            frames++;
            Row held = RowOf(rows, list.Get(recorder.ActiveWeapon ?? ClientEntity.NoParent)?.ClassName);

            foreach (ClientEntity weapon in list.All)
            {
                if (weapon.IsTfWeapon && weapon.WeaponOwner == recorder.Index && weapon.Item is { } item)
                {
                    if (fired.TryGetValue(weapon.Index, out float last) && item.LastFireTime > last)
                    {
                        RowOf(rows, weapon.ClassName).Shots++;
                    }

                    fired[weapon.Index] = item.LastFireTime;
                }
            }

            for (IReadOnlyList<SceneShot> all = host.Effects.Shots.All; at.Shot < all.Count; at.Shot++)
            {
                held.Bullets += all[at.Shot].Shooter == recorder.Index ? 1 : 0;
            }

            for (; at.Tracer < shots.Tracers.Count; at.Tracer++)
            {
                held.Tracers += shots.Tracers[at.Tracer].Shooter == recorder.Index ? 1 : 0;
            }

            for (; at.Impact < shots.Impacts.Count; at.Impact++)
            {
                if (shots.Impacts[at.Impact] is { FromServer: false } one && one.Shooter == recorder.Index)
                {
                    held.Impacts++;
                    if (one.Struck is { } struck && list.Get(struck) is { } victim && victim.Team != recorder.Team)
                    {
                        hits.Add((one.Shot, one.Tick, struck, new Vector3(one.End.X, one.End.Y, one.End.Z)));
                    }
                }
            }

            for (IReadOnlyList<SceneBlood> all = host.Effects.Blood.All; at.Blood < all.Count; at.Blood++)
            {
                blood.Add((all[at.Blood].Tick, all[at.Blood].Entity, all[at.Blood].Origin));
            }

            for (IReadOnlyList<SceneMuzzleFlash> all = host.MuzzleFlashes.All; at.Flash < all.Count; at.Flash++)
            {
                held.Flashes += all[at.Flash].Viewmodel is not null && all[at.Flash].Owner == recorder.Index ? 1 : 0;
            }

            for (; at.Sent < host.Sounds.Count; at.Sent++)
            {
                Heard(host.Sounds[at.Sent], recorder.Index, held, ref held.Carried, carriedSounds);
            }

            for (; at.Made < sounds.Made.Count; at.Made++)
            {
                Heard(sounds.Made[at.Made], recorder.Index, held, ref held.Made, madeSounds);
            }

            foreach (OwnSound own in list.OwnSounds)
            {
                RowOf(rows, list.Get(own.Weapon)?.ClassName).Ticks.Add(host.PlaybackTick);
            }

            landings += list.Landings.Count;
            held.Shells += list.FiredEvents.Count(static one => one.Event.Id == 6002 && one.Entity.IsViewModel);
        }

        output.WriteLine($"{Path.GetFileName(path)}: {frames} frames with the recorder in them, {landings} predicted landings");
        output.WriteLine("weapon                          shots | demo: bullets sounds | client: sounds tracers impacts flashes shells");
        foreach ((string name, Row row) in rows.OrderByDescending(static one => one.Value.Shots))
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{name,-30} {row.Shots,6} | {row.Bullets,13} {row.Carried,6} | {row.Made,14} {row.Tracers,7} {row.Impacts,7} {row.Flashes,7} {row.Shells,6}"));
        }

        // Where to look for one: the first ticks his client sounded each weapon.
        foreach ((string name, Row row) in rows.Where(static one => one.Value.Ticks.Count > 0))
        {
            output.WriteLine($"{name} sounded at {string.Join(' ', row.Ticks.Take(40))}");
        }

        // The server's own say on where they went: an enemy a bullet of his struck here bleeds there within the round trip.
        List<IGrouping<(int Shot, int Struck), (int Shot, int Tick, int Struck, Vector3 At)>> struckBy = [.. hits.GroupBy(static hit => (hit.Shot, hit.Struck))];
        int bled = struckBy.Count(one => blood.Any(drop => drop.Entity == one.Key.Struck && drop.Tick - one.First().Tick is >= 0 and <= RoundTrip));
        int never = struckBy.Count(one => blood.Any(drop => drop.Entity == one.Key.Struck && drop.Tick - one.First().Tick is >= -RoundTrip - 100 and <= -100));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"shots that struck an enemy: {struckBy.Count}; he bled within {RoundTrip} ticks after: {bled}; in as long a stretch 100 ticks before (chance): {never}"));

        if (arguments.Count > 2)
        {
            List(output, "the recorder's sounds the demo carries", carriedSounds);
            List(output, "the recorder's sounds the client makes", madeSounds);
        }

        if (rows.Values.Sum(static row => row.Shots) == 0)
        {
            output.WriteLine("error: control failed: no m_flLastFireTime moved, so a count of what is made proves nothing.");
            Environment.ExitCode = 1;
        }
    }

    private static void Heard(SceneSound sound, int recorder, Row held, ref int count, SortedDictionary<string, int> names)
    {
        if (sound.EntityIndex == recorder && !sound.IsStop)
        {
            count++;
            string name = $"{held.Name}: {sound.Script ?? sound.Name}";
            names[name] = names.GetValueOrDefault(name) + 1;
        }
    }

    private static void List(TextWriter output, string title, SortedDictionary<string, int> names)
    {
        output.WriteLine($"{title}:");
        foreach ((string name, int count) in names)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {count,6} {name}"));
        }
    }

    private static Row RowOf(Dictionary<string, Row> rows, string? weapon)
    {
        string name = weapon ?? "none";
        if (!rows.TryGetValue(name, out Row? row))
        {
            rows[name] = row = new Row { Name = name };
        }

        return row;
    }

    /// <summary>One weapon class's counts, each while it was the one held but for <see cref="Shots"/>, which is its own.</summary>
    private sealed class Row
    {
        public required string Name { get; init; }

        public List<int> Ticks { get; } = [];

        public int Shots;
        public int Bullets;
        public int Carried;
        public int Made;
        public int Tracers;
        public int Impacts;
        public int Flashes;
        public int Shells;
    }
}
