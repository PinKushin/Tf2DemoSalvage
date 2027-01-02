using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>What the client animates an entity by, frame by frame: its sequence, where in it, how fast, and by whose clock.</summary>
public sealed class EntityAnimationProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "entityanim";

    /// <inheritdoc/>
    public string Summary => "an entity's sequence, cycle, rate and clock a frame: entityanim <demo> <server class> [most frames=200]";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 2 || DemoCorpus.Find(arguments[0], output) is not { } path || OwnShotsRig.Open(File.ReadAllBytes(path), output) is not { } rig)
        {
            output.WriteLine(Summary);
            return;
        }

        int most = arguments.Count > 2 ? int.Parse(arguments[2], CultureInfo.InvariantCulture) : 200;

        foreach ((DemoHost host, HostFrame _) in rig.Frames())
        {
            foreach (ClientEntity entity in (host.Entities?.All ?? Enumerable.Empty<ClientEntity>()).Where(one => one.ClassName == arguments[1]))
            {
                output.WriteLine(string.Create(
                    CultureInfo.InvariantCulture,
                    $"tick {host.PlaybackTick} entity {entity.Index}: sequence {entity.Sequence} cycle {entity.Cycle[0]:0.000} rate {entity.PlaybackRate:0.00} client {entity.ClientSideAnimation} anim time {entity.AnimTime:0.000} now {host.CurTime:0.000} drawn {entity.HasRenderHandle} render mode {entity.RenderMode} alpha {entity.RenderAlpha} model {Path.GetFileName(entity.LoadedModelPath)} cycles a second {entity.Model?.SequenceCycleRate?.Invoke(entity.Sequence, entity.PoseParameters):0.00}"));

                if (--most == 0)
                {
                    return;
                }
            }
        }
    }
}
