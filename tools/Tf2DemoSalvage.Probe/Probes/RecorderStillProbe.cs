using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>A point-of-view recorder's predicted speed against how far he goes: where prediction holds him still while he runs (B604, B1390).</summary>
public sealed class RecorderStillProbe : IProbe
{
    /// <summary>A frame is a tick, and 100 units a second is this far in one.</summary>
    private const float Running = 1.5f;

    /// <inheritdoc/>
    public string Name => "recorder-still";

    /// <inheritdoc/>
    public string Summary => "ticks a POV demo's living recorder goes over 100 u/s while his prediction says 0, and the mean gap between the two speeds: recorder-still <demo> [last tick]";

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
        Vector3? before = null;
        int running = 0;
        int still = 0;
        double apart = 0d;
        List<int> first = [];

        foreach ((DemoHost host, HostFrame _) in rig.Frames().TakeWhile(at => at.Host.PlaybackTick <= last))
        {
            if (host.Entities is not { } entities || entities.Get(entities.LocalPlayer) is not { LifeState: 0 } he || entities.LocalMotion is not { } motion)
            {
                before = null;
                continue;
            }

            Vector3 at = new(he.AbsOrigin.X, he.AbsOrigin.Y, he.AbsOrigin.Z);
            float went = before is { } was ? Vector3.Distance(at, was) : 0f;
            before = at;

            // A spawn or a teleporter is no running.
            if (went is < Running or > 60f)
            {
                continue;
            }

            float predicted = new Vector3(motion.Velocity.X, motion.Velocity.Y, motion.Velocity.Z).Length();
            running++;
            apart += Math.Abs((went / host.IntervalPerTick) - predicted);

            if (predicted < 1f)
            {
                still++;
                first.Add(host.PlaybackTick);
            }
        }

        output.WriteLine(string.Create(
            CultureInfo.InvariantCulture,
            $"{running} ticks over 100 u/s; prediction says 0 in {still}; the speeds are {apart / Math.Max(running, 1):F2} u/s apart; first at {string.Join(' ', first.Take(12))}"));
    }
}
