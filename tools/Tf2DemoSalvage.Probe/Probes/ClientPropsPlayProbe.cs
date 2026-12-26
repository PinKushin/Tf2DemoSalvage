using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>A demo played with its map's loose props: when they lie still, what strikes them, how far they go and what a frame of it costs (B1037).</summary>
public sealed class ClientPropsPlayProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "client-props-play";

    /// <inheritdoc/>
    public string Summary => "a demo's loose props as they settle and are struck: client-props-play <demo> [last tick] [list | x<count>, that many of the map's first, asleep in the air]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine(Summary);
            return;
        }

        int last = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        if (arguments.Count > 2 && arguments[2].StartsWith('x'))
        {
            int count = int.Parse(arguments[2][1..], CultureInfo.InvariantCulture);
            ClientPropSpawn first = rig.PhysicsLevel.Spawns[0];
            rig.PhysicsLevel = rig.PhysicsLevel with
            {
                Spawns =
                [
                    .. Enumerable.Range(0, count).Select(at => first with
                    {
                        SpawnFlags = first.SpawnFlags | MapClientProps.StartAsleep,
                        Origin = new Vector3((40f * (at % 100)) - 2000f, (40f * (at / 100)) - 2000f, 2000f),
                    }),
                ],
            };
        }

        Stopwatch making = Stopwatch.StartNew();
        _ = rig.PhysicsLevel.Environment((float)SceneMath.Tf2TickInterval);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{rig.PhysicsLevel.Spawns.Length} kept; an environment takes {making.Elapsed.TotalMilliseconds:F1} ms to make"));

        bool moving = false;
        int since = 0;
        int moved = 0;
        int frames = 0;
        int struck = 0;
        int heard = 0;
        IReadOnlyList<LooseProp> before = [];
        IReadOnlyList<LooseProp> lately = [];

        DemoHost? played = null;
        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(at => at.Host.PlaybackTick <= last))
        {
            played = host;
            ClientProps props = ClientProps.Of(host)!;
            frames++;
            moved += props.Moving ? 1 : 0;

            foreach (ShotImpact impact in rig.Shots.Impacts.Skip(struck).Where(static impact => impact.Solid is { } solid && ClientProps.Is(solid.Entity)))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture, $"tick {host.PlaybackTick}: prop {impact.Solid!.Value.Entity - ClientProps.FirstEntityIndex} struck by {impact.Shooter}, damage type 0x{impact.DamageType:x}, at {impact.End}"));
            }

            struck = rig.Shots.Impacts.Count;
            heard += rig.Physics.Impacts.Count;

            if (frames == 100)
            {
                Stopwatch taken = Stopwatch.StartNew();
                List<SceneProp> scene = [];
                props.Fill(scene, host.CurTime);
                scene.Clear();
                taken.Restart();
                props.Fill(scene, host.CurTime);
                double fill = taken.Elapsed.TotalMilliseconds;
                _ = host.Checkpoint();
                taken.Restart();
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                _ = host.Checkpoint();
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {host.PlaybackTick}: {props.Count} there of {rig.PhysicsLevel.Spawns.Length}; handed to the scene in {fill:F3} ms; a second snapshot with nothing between in {taken.Elapsed.TotalMilliseconds:F1} ms, {(GC.GetAllocatedBytesForCurrentThread() - allocated) / 1e6:F1} MB"));
            }

            if (props.Moving && host.PlaybackTick % 1000 == 0)
            {
                IReadOnlyList<LooseProp> was = lately;
                lately = props.Props;
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {host.PlaybackTick}: still moving {string.Join(' ', lately.Where(now => was.Any(then => then.Number == now.Number && (then.Origin != now.Origin || then.Orientation != now.Orientation))).Select(static one => $"{one.Number}@{one.Origin}"))}"));
            }

            if (props.Moving == moving && frames > 1)
            {
                continue;
            }

            if (props.Moving)
            {
                since = host.PlaybackTick;
                before = [.. props.Props];
            }
            else
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"ticks {since}..{host.PlaybackTick}: moved, then all still; farthest {Farthest(before, props.Props):F1} units; lowest {props.Props.Min(static prop => prop.Origin.Z):F0}"));
            }

            moving = props.Moving;
        }

        if (played is not null)
        {
            // A host resumed has taken none, so its first is a whole one (B1064).
            using DemoHost resumed = DemoHost.FromCheckpoint(played.Checkpoint());
            long whole = GC.GetAllocatedBytesForCurrentThread();
            DemoHost first = resumed.Checkpoint();
            whole = GC.GetAllocatedBytesForCurrentThread() - whole;
            long alone = GC.GetAllocatedBytesForCurrentThread();
            _ = StateCopy.Of(rig.Physics, played.Shared());
            alone = GC.GetAllocatedBytesForCurrentThread() - alone;
            Dictionary<Type, long> kinds = [];
            HashSet<object> kept = new(ReferenceEqualityComparer.Instance);
            long keeps = first.Footprint(kept, kinds);
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"a whole copy of the client allocates {whole / 1e6:F2} MB and keeps {keeps / 1e6:F2} in {kept.Count} objects; that of its physics alone allocates {alone / 1e6:F2}"));
            foreach ((Type type, long bytes) in kinds.OrderByDescending(static pair => pair.Value).Take(14))
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    {bytes / 1e3,8:F0} kB {type}"));
            }
        }

        Dictionary<Type, long> byType = [];
        ClientPhysics copied = StateCopy.Of(rig.Physics, new HashSet<object>(ReferenceEqualityComparer.Instance) { rig.PhysicsLevel });
        HashSet<object> seen = new(ReferenceEqualityComparer.Instance);
        long held = StateCopy.Footprint(copied, StateCopy.Reachable(rig.Physics), seen, byType);
        Dictionary<Type, int> counts = seen.GroupBy(static one => one.GetType()).ToDictionary(static of => of.Key, static of => of.Count());
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"a copy of the physics alone has {held / 1e6:F2} MB of its own:"));
        foreach ((Type type, long bytes) in byType.OrderByDescending(static pair => pair.Value).Take(16))
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    {bytes / 1e3,8:F0} kB in {counts[type],6} {type}"));
        }

        output.WriteLine($"{frames} frames, {moved} with something moving, {heard} knocks heard; still moving at the end: {moving}");

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"physics: {rig.Physics.Steps} steps of {rig.Physics.SteppingTicks * 1000d / Stopwatch.Frequency / Math.Max(1, rig.Physics.Steps):F2} ms, {rig.Physics.Corpses.Count} dead and their pieces at the end"));

        foreach (LooseProp prop in arguments.Count > 2 && !arguments[2].StartsWith('x') ? rig.Physics.Props.Props : [])
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture, $"  {prop.Number} {prop.Model} from {prop.Spawn.Origin} to {prop.Origin}, {Vector3.Distance(prop.Spawn.Origin, prop.Origin):F1} away"));
        }
    }

    private static float Farthest(IReadOnlyList<LooseProp> before, IReadOnlyList<LooseProp> after) =>
        after.Select(prop => before.FirstOrDefault(one => one.Number == prop.Number) is { } was ? Vector3.Distance(was.Origin, prop.Origin) : 0f)
            .DefaultIfEmpty(0f).Max();
}
