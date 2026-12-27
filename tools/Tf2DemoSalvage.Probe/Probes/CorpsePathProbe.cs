using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;
using Tf2DemoSalvage.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>One corpse of a demo from its death on: when it becomes a ragdoll, and where its bodies are each tick (B978).</summary>
/// <remarks>
/// Through a host playing the demo, with every other corpse and the map's loose props in the one environment. **The control** is a corpse with no
/// death animation: a ragdoll at its own death tick.
/// </remarks>
public sealed class CorpsePathProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "corpse-path";

    /// <inheritdoc/>
    public string Summary => "one corpse's bodies and contacts tick by tick through the production path: corpse-path <demo> <deathTick> [ticks] [every]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } demo)
        {
            output.WriteLine(Summary);
            return;
        }

        int died = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int ticks = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 300;
        int every = arguments.Count > 3 ? int.Parse(arguments[3], CultureInfo.InvariantCulture) : 10;
        if (OwnShotsRig.Open(File.ReadAllBytes(demo), output) is not { } rig)
        {
            return;
        }

        SortedSet<int> deaths = [];
        Dictionary<int, bool> limp = [];
        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(at => at.Host.PlaybackTick <= died + ticks))
        {
            deaths.UnionWith(rig.Physics.Corpses.Bodies.Values.Where(static body => body.Corpse >= 0).Select(static body => body.Died));

            foreach (CorpseBody body in rig.Physics.Corpses.Bodies.Values.Where(body => body.Died == died))
            {
                bool now = body.Ragdoll is not null;
                if (limp.TryGetValue(body.Entity, out bool was) && was == now && (host.PlaybackTick - died) % every != 0)
                {
                    continue;
                }

                limp[body.Entity] = now;
                output.WriteLine($"  +{host.PlaybackTick - died}: {body.Entity} {(body.Ragdoll is { } ragdoll ? Where(ragdoll) : "animated")}");
            }
        }

        if (limp.Count == 0)
        {
            output.WriteLine($"No corpse died at tick {died}; those before {died + ticks}: {string.Join(' ', deaths)}");
        }
    }

    private static string Where(IvpRagdoll ragdoll)
    {
        (Vector3 Position, Quaternion Orientation)[] state = ragdoll.State();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"root ({state[0].Position.X:0.0} {state[0].Position.Y:0.0} {state[0].Position.Z:0.0}), contacts {ragdoll.Contacts}{(ragdoll.AnyAwake ? string.Empty : ", asleep")}, body heights {string.Join(" ", state.Select(static one => one.Position.Z.ToString("0", CultureInfo.InvariantCulture)))}");
    }
}
