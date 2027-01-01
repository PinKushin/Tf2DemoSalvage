using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>
/// A Gas Passer's cloud flown as the server flew it, beside the place the server sent (B1396). The server puts the manager at the middle of its
/// points' bounds a tick at a time (`tf_weapon_jar_gas.cpp:500-519`), but seeds each point before its spawn tick is stored
/// (`CTFPointManager::AddPoint`), so its cloud is not the client's: the one checked here is ours, given the server's seeds.
/// </summary>
/// <remarks>The client's place for its points is the middle the server had already moved to, so only how far each has gone since is compared.</remarks>
public sealed class GasProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "gas";

    /// <inheritdoc/>
    public string Summary => "each Gas Passer's cloud flown from the server's seeds, how far its middle has gone against the server's: gas <demo>";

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

        Dictionary<int, (ClientGas Cloud, Vector3 First, Vector3 Sent)> clouds = [];
        Dictionary<int, Vector3> last = [];

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            if (host.Entities is not { } entities)
            {
                continue;
            }

            foreach (ClientEntity manager in entities.All)
            {
                if (manager.Gas is null || host.Table?.TryGet(manager.Index, out EntityState? state) != true || state?.Origin() is not { } origin)
                {
                    continue;
                }

                Vector3 sent = new(origin.X, origin.Y, origin.Z);
                float now = host.PlaybackTick * entities.IntervalPerTick;
                bool met = clouds.TryGetValue(manager.Index, out (ClientGas Cloud, Vector3 First, Vector3 Sent) cloud);

                if (!met)
                {
                    cloud = (Server(state, sent, now, entities.IntervalPerTick), default, sent);
                }

                cloud.Cloud.Think(entities, manager, now, entities.CameraTrace?.Invoke(host));

                if (!cloud.Cloud.Points.Any())
                {
                    continue;
                }

                Vector3 middle = (cloud.Cloud.Points.Aggregate(Vector3.Min) + cloud.Cloud.Points.Aggregate(Vector3.Max)) / 2f;

                if (!met)
                {
                    cloud.First = middle;
                    clouds[manager.Index] = cloud;
                }

                if (!last.TryGetValue(manager.Index, out Vector3 before) || before != sent)
                {
                    last[manager.Index] = sent;
                    Vector3 ours = middle - cloud.First, servers = sent - cloud.Sent;
                    output.WriteLine(string.Create(
                        CultureInfo.InvariantCulture, $"tick {host.PlaybackTick} entity {manager.Index}: gone {ours:0.0}, the server's {servers:0.0}, apart {Vector3.Distance(ours, servers):0.00}"));
                }
            }
        }
    }

    /// <summary>The cloud with the seeds the server gave it: no spawn tick in them, which is taken off the seed since ours adds it.</summary>
    private static ClientGas Server(EntityState state, Vector3 at, float now, float interval)
    {
        int next = state.Integer("DT_TFPointManager.m_unNextPointIndex") ?? 0;
        int seed = state.Integer("DT_TFPointManager.m_nRandomSeed") ?? 0;
        return new ClientGas(blue: false, at, seed - 1, next, [.. Enumerable.Repeat(1, next)], now, interval);
    }
}
