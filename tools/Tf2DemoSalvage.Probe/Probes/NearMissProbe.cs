using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Which arrows and Dragon's Fury shots pass the recorder close by, and which of them whoosh (B1034).</summary>
/// <remarks>The count of such projectiles in the demo is the control: none passing means little where none flew.</remarks>
public sealed class NearMissProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "near-misses";

    /// <inheritdoc/>
    public string Summary => "projectiles that pass the recorder close by, and whether each is heard: near-misses <demo> [toTick] [ticksPerFrame]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count == 0 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine("near-misses <demo> [toTick] [ticksPerFrame]");
            return;
        }

        int last = arguments.Count > 1 ? int.Parse(arguments[1], CultureInfo.InvariantCulture) : int.MaxValue;
        float step = arguments.Count > 2 ? float.Parse(arguments[2], CultureInfo.InvariantCulture) : 1f;
        HashSet<ClientEntity> flown = new(ReferenceEqualityComparer.Instance);

        foreach ((DemoHost host, HostFrame _) in rig.Frames(_ => step))
        {
            if (host.Entities is not { } list)
            {
                continue;
            }

            foreach (ClientEntity entity in list.All)
            {
                if (!entity.IsDormant && entity.ClassName is "CTFProjectile_Arrow" or "CTFProjectile_HealingBolt" or "CTFProjectile_BallOfFire")
                {
                    flown.Add(entity);
                }
            }

            foreach (NearMiss miss in list.NearMisses)
            {
                bool heard = list.OwnSounds.Any(own => own.Script == miss.Sound);
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {host.PlaybackTick}: {miss.Sound} entity {miss.Projectile} of {miss.Owner} at {miss.From.X:F0} {miss.From.Y:F0} {miss.From.Z:F0} {(heard ? "HEARD" : "stopped by what is ahead")}"));
            }

            if (host.PlaybackTick >= last)
            {
                break;
            }
        }

        output.WriteLine($"{flown.Count} arrows, bolts and fireballs seen (the control)");
    }
}
