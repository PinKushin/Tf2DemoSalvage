using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Content.Assets;
using Tf2DemoSalvage.Core.Container;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Presentation;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// How long D284's walk ahead takes to play a whole demo, alone: the cost a seek far ahead waits on (D292), and what the
/// scene's checkpoint pass would add to if it posed on the walk's frames (D293, group G step 2b).
/// </summary>
public sealed class WalkTimeProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "walk-time";

    /// <inheritdoc/>
    public string Summary => "seconds D284's walk ahead takes to play a whole demo, its ticks, and the HUD carry's share, or what one snapshot at a tick costs: walk-time <demo> [tick] [physics, with the map's]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        bool simulates = arguments.Count > 0 && arguments[^1] == "physics";
        arguments = simulates ? [.. arguments.SkipLast(1)] : arguments;
        int? from = arguments.Count > 1 && int.TryParse(arguments[1], CultureInfo.InvariantCulture, out int tick) ? tick : null;

        if (arguments.Count == 0 || (arguments.Count > 1 && from is null) || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine("walk-time <demo> [tick] [physics]");
            return;
        }

        byte[] file = File.ReadAllBytes(path);
        GameContent game = ProbeInstall.Game(output);
        StudioModelFacts facts = ProbeInstall.LevelFacts(file, game);
        DemoHeader header = DemoHeader.Parse(file);

        TimeSpan heard = TimeSpan.Zero;
        int frames = 0;
        ClientPhysicsLevel? level = null;
        if (simulates && ProbeInstall.Map(header.MapName) is { } mapPath)
        {
            byte[] map = File.ReadAllBytes(mapPath);
            level = ClientPhysicsLevel.Of(
                map, IvpMapWorld.CollideOf(map, game, NullLogger.Instance), game.Archives.Read, game.Surfaces, conVar: null, NullLogger.Instance);
        }

        using DemoPlayback playback = new(
            DemoCommandReader.ReadFile(path),
            (ushort)header.NetworkProtocol,
            ProbeInstall.Interp(),
            _ => new ClientEntityList(_ => false, facts.FactsOf) { Physics = simulates ? new ClientPhysics(() => level) : null },
            SnapshotSpacing.ForMachine(header.PlaybackTimeSeconds),
            hud: () => new TimedHud(new HudCarry(() => game.Weapons.Items), took =>
            {
                heard += took;
                frames++;
            }));

        if (from is { } start)
        {
            CopyCost(output, playback, start);
            return;
        }

        long heldBefore = Held();
        (TimeSpan pausedBefore, long allocatedBefore) = (GC.GetTotalPauseDuration(), GC.GetTotalAllocatedBytes());
        Stopwatch walked = Stopwatch.StartNew();
        playback.WalkAhead().Wait();
        walked.Stop();

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"walk: {walked.Elapsed.TotalSeconds:F1} s for a demo of {header.PlaybackTicks} ticks; of it the HUD's carry {heard.TotalSeconds:F2} s over {frames} frames, {heard.TotalMicroseconds / Math.Max(frames, 1):F1} microseconds each"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  collections paused {(GC.GetTotalPauseDuration() - pausedBefore).TotalSeconds:F1} s; {(GC.GetTotalAllocatedBytes() - allocatedBefore) / 1073741824d:F1} GB allocated, {GC.GetTotalMemory(false) / 1048576d:F0} MB held; snapshots {playback.SnapshotSeconds:F1} s apart at the end"));
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"  {playback.WalkSnapshots} snapshots; after a full collection the walk keeps {(Held() - heldBefore) / 1e6:F0} MB more than before it{(level is null ? string.Empty : $", with {level.Spawns.Length} loose props")}"));
        GC.KeepAlive(level);

        // The rule keeps production from forcing a collection; what is kept is this probe's answer.
#pragma warning disable S1215
        static long Held() => GC.GetTotalMemory(forceFullCollection: true);
#pragma warning restore S1215
    }

    /// <summary>What one snapshot at a tick costs: its time over forty, its bytes, and the types that hold them.</summary>
    private static void CopyCost(TextWriter output, DemoPlayback playback, int tick)
    {
        while (playback.WalkFrame() && playback.WalkedTick < tick)
        {
            // Each call runs one frame of the walk.
        }

        DemoHost host = playback.Walker!;
        Stopwatch shares = Stopwatch.StartNew();
        int shared = 0;

        for (int run = 0; run < 40; run++)
        {
            shared = host.Shared().Count;
        }

        shares.Stop();
        long allocated = 0;
        int taken = playback.WalkedTick;
        Stopwatch copies = new();

        for (int run = 0; run < 40; run++)
        {
            // Five seconds of play between them, as a walk's have: a second copy at once finds every bag frozen already.
            for (double played = 0; played < 5; played += host.IntervalPerTick)
            {
                host.RunFrame(host.IntervalPerTick);
            }

            long before = GC.GetAllocatedBytesForCurrentThread();
            copies.Start();
            host.Checkpoint();
            copies.Stop();
            allocated += GC.GetAllocatedBytesForCurrentThread() - before;
        }

        allocated /= 40;
        Dictionary<Type, long> byType = [];
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        // Against the one before it, five seconds on: what each more of them keeps (B1064).
        long before5 = host.Checkpoint().Footprint(seen);
        for (double played = 0; played < 5; played += host.IntervalPerTick)
        {
            host.RunFrame(host.IntervalPerTick);
        }

        seen.TrimExcess();
        HashSet<object> earlier = new(seen, ReferenceEqualityComparer.Instance);
        long bytes = host.Checkpoint().Footprint(seen, byType);
        seen.ExceptWith(earlier);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"the snapshot before it, with the whole one it is taken against: {before5 / 1048576d:F1} MB"));

        // What a seek waits for as it lands, on the thread that draws.
        DemoHost kept = host.Checkpoint();
        List<double> landings = [];
        for (int run = 0; run < 20; run++)
        {
            Stopwatch landing = Stopwatch.StartNew();
            using DemoHost resumed = DemoHost.FromCheckpoint(kept);
            landings.Add(landing.Elapsed.TotalMilliseconds);
        }

        landings.Sort();
        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"resumed from one, twenty times: {landings[10]:F1} ms in the middle, {landings[0]:F1} at best, {landings[^1]:F1} at worst"));

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"snapshot, forty from tick {taken} five seconds apart: {copies.Elapsed.TotalMilliseconds / 40:F1} ms, of it the set of what it shares ({shared} objects) {shares.Elapsed.TotalMilliseconds / 40:F1} ms; {allocated / 1048576d:F1} MB allocated; one at tick {host.PlaybackTick} holds {bytes / 1048576d:F1} MB in {seen.Count} objects"));

        Dictionary<Type, int> counts = seen.GroupBy(static held => held.GetType()).ToDictionary(static of => of.Key, static of => of.Count());

        foreach ((Type type, long held) in byType.OrderByDescending(pair => pair.Value).Take(20))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {held / 1024d,8:F0} KB {counts[type],7}  {type}"));
        }

        Dictionary<Type, (long Objects, long Elements)> created = [];
        StateCopy.Of(host, host.Shared(), prior: null, out _, created, freeze: true);
        output.WriteLine($"  copied, {created.Values.Sum(static made => made.Objects)} objects:");

        foreach ((Type type, (long objects, long elements)) in created.OrderByDescending(pair => pair.Value.Objects).Take(30))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {objects,7} of {elements,8} elements  {type}"));
        }

        output.WriteLine("  most of:");

        foreach ((Type type, int count) in counts.OrderByDescending(pair => pair.Value).Take(20))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {byType[type] / 1024d,8:F0} KB {count,7}  {type}"));
        }

        // What each of the host's own fields reaches first, so what grows with the demo is named.
        seen.Clear();
        List<(string Field, long Bytes, int Objects)> owners = [];

#pragma warning disable S3011 // A probe over the host's own fields, as the copy itself reads them.
        foreach (System.Reflection.FieldInfo field in typeof(DemoHost).GetFields(
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
#pragma warning restore S3011
        {
            if (field.GetValue(host) is { } value and not ValueType)
            {
                int already = seen.Count;
                owners.Add((field.Name, StateCopy.Footprint(value, host.Shared(), seen), seen.Count - already));
            }
        }

        output.WriteLine("  by field, first owner wins:");

        foreach ((string field, long held, int objects) in owners.OrderByDescending(owner => owner.Objects).Take(20))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {held / 1024d,8:F0} KB {objects,7}  {field}"));
        }
    }

    /// <summary>The HUD's carry with the time it takes, as the walk calls it.</summary>
    /// <param name="carry">The carry production gives a host.</param>
    /// <param name="heard">Told each call's time: a delegate, which a checkpoint's copy of the host shares.</param>
    private sealed class TimedHud(HudCarry carry, Action<TimeSpan> heard) : IHostHud
    {
        /// <inheritdoc/>
        public void HearFrame(DemoHost host)
        {
            long began = Stopwatch.GetTimestamp();

            carry.HearFrame(host);
            heard(Stopwatch.GetElapsedTime(began));
        }
    }
}
