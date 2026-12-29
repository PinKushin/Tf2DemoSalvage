using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Where the demo player's host holds one entity, frame by frame, beside what the demo last said of it (B1212).</summary>
/// <remarks>The drawn place is <see cref="ClientEntity.AbsOrigin"/> after the frame's interpolation. The control is the entity's class, printed with each line.</remarks>
public sealed class HeldPathProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "held-path";

    /// <inheritdoc/>
    public string Summary => "where the host holds an entity each tick, and the demo's last word: held-path <demo> <entity> <from> <to>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 4 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int entity = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int from = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[3], CultureInfo.InvariantCulture);

        foreach ((DemoHost host, HostFrame _) in HostTicks.Frames(path, ProbeInstall.Game(output)))
        {
            int tick = host.PlaybackTick;

            if (tick > to)
            {
                break;
            }

            if (tick < from || host.Entities?.Get(entity) is not { } held)
            {
                continue;
            }

            string told = host.Table?.TryGet(entity, out EntityState? state) == true ? $"{state.Vector("m_vecOrigin")}" : "gone";

            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"{tick} {held.ClassName} at {held.AbsOrigin} angles {held.AbsAngles} told {told} simulated {held.SimulationTime:0.0000} thrown {held.ProjectileSpawnTime:0.0000} now {host.CurTime:0.0000}"));
        }
    }
}
