using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

using Tf2DemoSalvage.Core.Scene;
using Tf2DemoSalvage.Core.Tests;

namespace Tf2DemoSalvage.Probe.Probes;

/// <summary>Every blast a demo's client fires, as the host keeps it (<see cref="ExplosionFeed"/>).</summary>
public sealed class ExplosionsProbe : IProbe
{
    /// <inheritdoc/>
    public string Name => "explosions";

    /// <inheritdoc/>
    public string Summary => "the blasts a demo fires, with place and weapon, after the effects its server starts in the same ticks: explosions <demo> <fromTick> <toTick>";

    /// <inheritdoc/>
    public void Run(TextWriter output, IReadOnlyList<string> arguments)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(arguments);

        if (arguments.Count < 3 || DemoCorpus.Find(arguments[0], output) is not { } path)
        {
            output.WriteLine(Summary);
            return;
        }

        int from = int.Parse(arguments[1], CultureInfo.InvariantCulture);
        int to = int.Parse(arguments[2], CultureInfo.InvariantCulture);
        DemoHost host = ProbeInstall.Play(File.ReadAllBytes(path), output).At(to);
        IReadOnlyList<SceneExplosion> blasts = host.Effects.Explosions.All;
        int shown = 0;

        // What the server starts beside a blast, a jumper's trail for one.
        foreach (SceneEffectDispatch effect in host.Effects.TfParticleEffects.All)
        {
            if (effect.Tick >= from && effect.Tick <= to)
            {
                output.WriteLine(effect);
            }
        }

        foreach (SceneExplosion blast in blasts)
        {
            if (blast.Tick >= from && blast.Tick <= to)
            {
                shown++;
                output.WriteLine(blast);
            }
        }

        output.WriteLine($"{shown} of {blasts.Count} blasts");
    }
}
