using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Animation.Animating;
using Tf2DemoSalvage.Core.Container;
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
        byte[] file = File.ReadAllBytes(demo);
        if (OwnShotsRig.Open(file, output) is not { } rig)
        {
            return;
        }

        // The rig's host has no player's view of its own: this is what one would answer it with (`DemoHost.Viewpoint`).
        DemoPreRead read = DemoPreRead.Read(file);
        DemoPlayer view = new(read, read.Interpolation(ProbeInstall.Interp()));
        SortedSet<int> deaths = [];
        Dictionary<int, bool> limp = [];
        Dictionary<int, Queue<string>> walked = [];
        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(at => at.Host.PlaybackTick <= died + ticks))
        {
            if (host.PlaybackTick < died && host.PlaybackTick >= died - 12)
            {
                output.WriteLine($"  {host.PlaybackTick - died}: before{Eye(view.InterpolateViewpoint(host.DrawnTick))}");
            }

            // The dead man himself, whose own movement the corpse starts with (B1093): where he was drawn on each of the ticks before.
            foreach (ClientEntity player in host.Entities?.All.Where(one => one.IsPlayer && host.PlaybackTick > died - 60) ?? [])
            {
                walked.TryAdd(player.Index, new());
                (float x, float y, float z) = player.AbsOrigin;
                walked[player.Index].Enqueue(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{host.PlaybackTick}: ({x:0.0} {y:0.0} {z:0.0}) flags {player.Flags:x}, sequence {player.Sequence} at {player.Cycle[0]:0.000}, eyes {player.EyeAngles[0]:0.0} {player.EyeAngles[1]:0.0}, pose parameters {string.Join(" ", player.PoseParameters.Take(8).Select(static value => value.ToString("0.00", CultureInfo.InvariantCulture)))}"));
                if (walked[player.Index].Count > 60)
                {
                    walked[player.Index].Dequeue();
                }
            }

            foreach (SceneRagdoll dead in host.Corpses.All.Where(dead => dead.FirstTick == died && host.PlaybackTick == died && dead.PlayerIndex is not null))
            {
                output.WriteLine($"  player {dead.PlayerIndex} moved {dead.Motion}, sent {dead.Velocity}, pushed {dead.Force} at bone {dead.ForceBone}, {ProbeInstall.Interp()}");
                output.WriteLine($"  he was at\n    {string.Join("\n    ", walked[dead.PlayerIndex!.Value])}");
            }

            deaths.UnionWith(rig.Physics.Corpses.Bodies.Values.Where(static body => body.Corpse >= 0).Select(static body => body.Died));

            foreach (CorpseBody body in rig.Physics.Corpses.Bodies.Values.Where(body => body.Died == died))
            {
                bool now = body.Ragdoll is not null;
                if (limp.TryGetValue(body.Entity, out bool was) && was == now && (host.PlaybackTick - died) % every != 0)
                {
                    continue;
                }

                limp[body.Entity] = now;
                output.WriteLine($"  +{host.PlaybackTick - died}: {body.Entity} {(body.Ragdoll is { } ragdoll ? Where(ragdoll) : "animated")}{Eye(view.InterpolateViewpoint(host.DrawnTick))}");
            }
        }

        if (limp.Count == 0)
        {
            output.WriteLine($"No corpse died at tick {died}; those before {died + ticks}: {string.Join(' ', deaths)}");
        }
    }

    /// <summary>The recorder's eye, for whoever wants to find the body in a picture.</summary>
    private static string Eye(RecordedView? view) => view is not { } eye ? string.Empty : string.Create(
        CultureInfo.InvariantCulture,
        $", eye ({eye.Origin.X:0.0} {eye.Origin.Y:0.0} {eye.Origin.Z:0.0}) looking {eye.Angles.Pitch:0.00} {eye.Angles.Yaw:0.00}");

    private static string Where(IvpRagdoll ragdoll)
    {
        (Vector3 Position, Quaternion Orientation)[] state = ragdoll.State();
        return string.Create(
            CultureInfo.InvariantCulture,
            $"root ({state[0].Position.X:0.0} {state[0].Position.Y:0.0} {state[0].Position.Z:0.0}), contacts {ragdoll.Contacts}{(ragdoll.AnyAwake ? string.Empty : ", asleep")}, body heights {string.Join(" ", state.Select(static one => one.Position.Z.ToString("0", CultureInfo.InvariantCulture)))}");
    }
}
