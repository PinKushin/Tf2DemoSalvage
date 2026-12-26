using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading;

using Microsoft.Extensions.Logging.Abstractions;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What a copy of a map's whole physics environment costs, its loose props in it (B1037): the time, the bytes, and which types hold them.</summary>
public sealed class PhysicsCopyProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "physics-copy";

    /// <inheritdoc/>
    public string Summary => "what copying a map's physics environment costs: physics-copy <map name>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || ProbeInstall.Folder(output) is not { } folder)
        {
            output.WriteLine(Summary);
            return;
        }

        // Deep: the copier follows every chain by recursion.
        Thread deep = new(() => Measure(output, folder, arguments[0]), 1 << 29);
        deep.Start();
        deep.Join();
    }

    private static void Measure(TextWriter output, string folder, string name)
    {
        byte[] map = File.ReadAllBytes(Path.Combine(folder, "maps", name + ".bsp"));
        GameContent game = GameContent.Open(folder, NullLoggerFactory.Instance);
        IvpMapWorld.Collide collide = IvpMapWorld.CollideOf(map, game, NullLogger.Instance);
        ClientPhysicsLevel loose = ClientPhysicsLevel.Of(map, collide, game.Archives.Read, game.Surfaces, conVar: null, NullLogger.Instance);
        IvpRagdollWorld world = Fresh();
        IvpRagdollWorld second = Fresh();

        foreach (ClientPropSpawn spawn in loose.Spawns)
        {
            if (loose.Model(spawn.Model)?.Body is { } body)
            {
                IvpRagdoll.CreateLoose(world, body, spawn.Origin, Quaternion.Identity);
            }
        }

        GC.KeepAlive(second);
        IvpRagdollWorld Fresh()
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch making = Stopwatch.StartNew();
            IvpRagdollWorld made = loose.Environment((float)SceneMath.Tf2TickInterval);
            double took = making.Elapsed.TotalMilliseconds;
            double allocated = (GC.GetAllocatedBytesForCurrentThread() - before) / 1e6;
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{name}, an environment for a client made in {took:F1} ms, allocating {allocated:F1} MB"));
            return made;
        }

        HashSet<object> share = StateCopy.Reachable(collide);
        share.UnionWith(StateCopy.Reachable(game.Surfaces));

        foreach (int ticks in new[] { 0, 30, 300, 300 })
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            Stopwatch stepping = Stopwatch.StartNew();
            for (int tick = 0; tick < ticks; tick++)
            {
                world.Simulate((float)SceneMath.Tf2TickInterval);
            }

            double stepped = stepping.Elapsed.TotalMilliseconds;
            double garbage = (GC.GetAllocatedBytesForCurrentThread() - before) / 1e3 / Math.Max(1, ticks);
            before = GC.GetAllocatedBytesForCurrentThread();
            _ = StateCopy.Of(world, share);
            double copying = (GC.GetAllocatedBytesForCurrentThread() - before) / 1e6;
            Dictionary<Type, long> byType = [];
            long bytes = StateCopy.Footprint(world, share, new HashSet<object>(ReferenceEqualityComparer.Instance), byType);

            double best = double.MaxValue;
            for (int turn = 0; turn < 5; turn++)
            {
                Stopwatch taken = Stopwatch.StartNew();
                _ = StateCopy.Of(world, share);
                best = Math.Min(best, taken.Elapsed.TotalMilliseconds);
            }

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{name}, {loose.Spawns.Length} props, {ticks} more ticks in {stepped:F1} ms, {garbage:F1} kB allocated each: {bytes / 1e6:F2} MB, copied in {best:F1} ms at best, allocating {copying:F2} MB"));

            foreach ((Type type, long held) in byType.OrderByDescending(static one => one.Value).Take(12))
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"    {held / 1e3,9:F0} kB {type}"));
            }
        }
    }
}
