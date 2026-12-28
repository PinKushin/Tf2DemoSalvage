using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Audio;
using Tf2DemoSalvage.Content.Bsp;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Presentation;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Where a real map's trains are heard from (B1028), and what a jump's walk over every impact so far costs (B783).</summary>
/// <remarks>
/// The place before is the entity's as any other brush model's, its bounds' middle and radius. The jump before is the same landing with no
/// sound made, since nothing was dealt at one; both through production's own <see cref="SoundPresenter.Update"/>, warm.
/// </remarks>
public sealed class SoundPlacesProbe : IProbe
{
    private const int Looks = 8;

    private const int Landings = 25;

    /// <inheritdoc/>
    public string Name => "sound-places";

    /// <inheritdoc/>
    public string Summary => "where a map's trains are heard from by the nearest player, and what a jump to a tick costs the sounds: sound-places <demo> <toTick>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine("sound-places <demo> <toTick>");
            return;
        }

        int last = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int next = last / Looks;
        int heard = 0;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            // What a train is told to play, for whoever wants to hear it.
            for (; heard < host.Sounds.Count; heard++)
            {
                SceneSound sound = host.Sounds[heard];
                if (host.Entities?.Get(sound.EntityIndex) is { ClassName: "CFuncTrackTrain" } train)
                {
                    (float x, float y, float z) = train.AbsOrigin;
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture,
                        $"tick {host.PlaybackTick} train {train.Index} {(sound.IsStop ? "stops" : "plays")} {sound.Name} channel {sound.Channel} at {x:F0} {y:F0} {z:F0}"));
                }
            }

            if (host.PlaybackTick >= next)
            {
                Trains(output, host, rig.BrushModels);
                next += last / Looks;
            }

            if (host.PlaybackTick >= last)
            {
                Jump(output, host, rig.Scripts);
                break;
            }
        }
    }

    private static void Trains(TextWriter output, DemoHost host, IReadOnlyList<BspModel> brushes)
    {
        List<ClientEntity> players = [.. host.Entities!.All.Where(static one => one is { IsPlayer: true, IsDormant: false, LifeState: 0 })];

        foreach (ClientEntity train in host.Entities.All.Where(static one => one.ClassName == "CFuncTrackTrain"))
        {
            (float x, float y, float z) = train.AbsOrigin;
            (float X, float Y, float Z) middle = SoundOrigins.Of(new ScenePose { X = x, Y = y, Z = z }, train.ModelPath, brushes);
            float radius = BspModels.IndexOf(train.ModelPath) is >= 0 and int index && index < brushes.Count ? SoundOrigins.BrushRadius(brushes[index]) : 0f;

            if (players.MinBy(player => Distance(player.AbsOrigin, middle)) is not { } ears)
            {
                continue;
            }

            (float X, float Y, float Z, float Radius) now = SoundOrigins.OfTrain(train, ears.AbsOrigin);
            (float X, float Y, float Z) size = train.Collision is { } box
                ? (box.Maxs.X - box.Mins.X, box.Maxs.Y - box.Mins.Y, box.Maxs.Z - box.Mins.Z)
                : default;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"tick {host.PlaybackTick} train {train.Index} {train.ModelPath} dormant {train.IsDormant} box {size.X:F0} {size.Y:F0} {size.Z:F0}: " +
                $"before ({middle.X:F0} {middle.Y:F0} {middle.Z:F0}) radius {radius:F0}, now ({now.X:F0} {now.Y:F0} {now.Z:F0}) radius {now.Radius:F0}; " +
                $"player {ears.Index} is {Distance(ears.AbsOrigin, middle):F0} from the one and {Distance(ears.AbsOrigin, (now.X, now.Y, now.Z)):F0} from the other"));
        }
    }

    private static void Jump(TextWriter output, DemoHost host, SoundScriptCatalog scripts)
    {
        HostReads reads = HostReads.Of(host)!.Value;
        IReadOnlyList<SceneSound> made = reads.Made ?? [];
        (float X, float Y, float Z) ears = host.Entities!.All.First(static one => one is { IsPlayer: true, IsDormant: false }).AbsOrigin;
        int gated = made.Count(static sound => sound.AudibleWithin > 0f);
        int near = made.Count(sound => sound.AudibleWithin > 0f && SoundPresenter.InRange(sound, ears));

        // The first are the compiler's.
        _ = Land(reads);
        _ = Land(reads with { Made = [] });
        double[] with = [.. Enumerable.Range(0, Landings).Select(_ => Land(reads)).Order()];
        double[] without = [.. Enumerable.Range(0, Landings).Select(_ => Land(reads with { Made = [] })).Order()];

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"a jump to {host.PlaybackTick}: {made.Count} sounds made so far, {gated} impacts, {near} of them near; " +
            $"median {with[Landings / 2]:F3} ms, worst {with[^1]:F3}; with none made {without[Landings / 2]:F3} ms, worst {without[^1]:F3}"));

        double Land(HostReads heard)
        {
            using AudioOutput sink = AudioOutput.InMemory(NullLogger.Instance);
            SoundPresenter presenter = new(
                new SoundscapeSystem(new ActiveLoops(), static _ => null, NullLogger.Instance), new ActiveLoops(), static _ => null, NullLogger.Instance)
            {
                Scripts = scripts,
                DemoOpen = true,
            };
            long began = Stopwatch.GetTimestamp();
            presenter.Update(sink, host.PlaybackTick, ears, (0f, -1f, 0f), now: 0d, host: heard);
            return Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        }
    }

    private static float Distance((float X, float Y, float Z) one, (float X, float Y, float Z) other) =>
        MathF.Sqrt(((one.X - other.X) * (one.X - other.X)) + ((one.Y - other.Y) * (one.Y - other.Y)) + ((one.Z - other.Z) * (one.Z - other.Z)));
}
